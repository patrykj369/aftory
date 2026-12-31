// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Environments;
using Aftory.Domain.Identity;
using Aftory.Domain.Time;
using Aftory.Domain.Upgrades;
using Aftory.Infrastructure.Environments;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Upgrades;

// Input as it arrives: everything nullable, so that every gap is named.
public sealed record NeedInput(IReadOnlyList<ComponentRangeInput>? AnyOf, string? Role);

public sealed record ProductNeedInput(Guid? ProductId, IReadOnlyList<Guid>? ReleaseIds);

public sealed record RequirementsInput(Guid? ReleaseId, bool? Complete, IReadOnlyList<NeedInput?>? Needs, IReadOnlyList<ProductNeedInput?>? Products);

public sealed record TransitionInput(Guid? FromReleaseId, Guid? ToReleaseId, TransitionRule? Rule, SchemaMigration? SchemaMigration, Reversibility? Reversible, string? Note);

public sealed record UpgradePolicyInput(IReadOnlyList<RequirementsInput?>? Releases, IReadOnlyList<TransitionInput?>? Transitions, string? Note);

/// <summary>The latest revision of a policy (null: none yet) with the needs of products the reader may not see left out of it and counted.</summary>
public sealed record UpgradePolicyView(UpgradePolicy? Policy, IReadOnlyDictionary<Guid, string> Products, IReadOnlyDictionary<Guid, int> HiddenNeeds, string? ApprovedByName);

/// <summary>
/// What releases need and which transitions the producer allows (FR-114, FR-115, PSCP-184, docs/115 §5), in append-only
/// revisions like the release lifecycle. Support, long-term channels and end of support are not repeated here.
/// </summary>
public sealed class UpgradePolicies(AftoryDbContext db, ITenantScope scope, AuditLog audit, IClock clock)
{
    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("Upgrade policies used outside a tenant scope.");

    public Task<UpgradePolicy?> LatestAsync(Guid productId, CancellationToken ct) =>
        db.UpgradePolicies.AsNoTracking().Where(p => p.ProductId == productId).OrderByDescending(p => p.Revision).FirstOrDefaultAsync(ct);

    public async Task<UpgradePolicyView?> GetAsync(Guid productId, int? revision, CancellationToken ct)
    {
        if (!await db.Products.AnyAsync(p => p.Id == productId, ct))
        {
            return null;
        }

        var policy = revision is null ? await LatestAsync(productId, ct)
            : await db.UpgradePolicies.AsNoTracking().SingleOrDefaultAsync(p => p.ProductId == productId && p.Revision == revision, ct);
        if (policy is null)
        {
            return revision is null ? new(null, new Dictionary<Guid, string>(), new Dictionary<Guid, int>(), null) : null;
        }

        var visible = await VisibleAsync(policy.Releases.SelectMany(r => r.Products).Select(p => p.ProductId), ct);
        return new(policy, visible,
            policy.Releases.Where(r => r.Products.Any(p => !visible.ContainsKey(p.ProductId))).ToDictionary(r => r.ReleaseId, r => r.Products.Count(p => !visible.ContainsKey(p.ProductId))),
            policy.CreatedBy is { } person ? (await db.NamesAsync([person], ct)).GetValueOrDefault(person) : null);
    }

    /// <summary>Revisions without their content, newest first.</summary>
    public async Task<IReadOnlyList<(int Revision, string? Note, DateTimeOffset CreatedAt, string? CreatedByName)>> RevisionsAsync(Guid productId, CancellationToken ct)
    {
        var rows = await db.UpgradePolicies.AsNoTracking().Where(p => p.ProductId == productId).OrderByDescending(p => p.Revision)
            .Select(p => new { p.Revision, p.Note, p.CreatedAt, p.CreatedBy }).Take(200).ToListAsync(ct);
        var people = await db.NamesAsync(rows.Select(r => r.CreatedBy), ct);
        return [.. rows.Select(r => (r.Revision, r.Note, r.CreatedAt, r.CreatedBy is { } p ? people.GetValueOrDefault(p) : null))];
    }

    internal async Task<IReadOnlyDictionary<Guid, string>> VisibleAsync(IEnumerable<Guid> productIds, CancellationToken ct)
    {
        var ids = productIds.Distinct().ToList();
        return ids.Count == 0 ? new Dictionary<Guid, string>() : await db.Products.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
    }

    public async Task<Change<UpgradePolicyView>> ReviseAsync(Guid productId, int expectedRevision, UpgradePolicyInput input, Guid? actor, CancellationToken ct)
    {
        if (!await db.Products.AnyAsync(p => p.Id == productId, ct))
        {
            return Change.NotFound<UpgradePolicyView>();
        }

        var latest = await LatestAsync(productId, ct);
        if ((latest?.Revision ?? 0) != expectedRevision)
        {
            return Change.Stale<UpgradePolicyView>(latest?.Revision ?? 0);
        }

        var (policy, errors) = await BuildAsync(productId, input, latest, actor, ct);
        if (policy is null)
        {
            return Change.Invalid<UpgradePolicyView>(errors);
        }

        db.UpgradePolicies.Add(policy);
        audit.Add("upgrade_policy.revised", Tenant, objectType: "product", objectId: productId.ToString(), details: new
        {
            policy.Revision,
            releases = policy.Releases.Count,
            complete = policy.Releases.Count(r => r.Complete),
            allowed = policy.Transitions.Count(t => t.Rule == TransitionRule.Allowed),
            forbidden = policy.Transitions.Count(t => t.Rule == TransitionRule.Forbidden),
        });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            return Change.Stale<UpgradePolicyView>((await LatestAsync(productId, ct))?.Revision ?? 0);
        }

        return Change.Done((await GetAsync(productId, null, ct))!);
    }

    /// <summary>The next revision as it would be saved, or what is wrong with it. Nothing is written, so a simulation uses it too.</summary>
    public async Task<(UpgradePolicy? Policy, Dictionary<string, string> Errors)> BuildAsync(Guid productId, UpgradePolicyInput input, UpgradePolicy? latest, Guid? actor, CancellationToken ct)
    {
        var errors = new Dictionary<string, string>();
        var own = (await db.Releases.AsNoTracking().Where(r => r.ProductId == productId).Select(r => r.Id).ToListAsync(ct)).ToHashSet();
        var resolver = await ComponentRangeResolver.ReadAsync(db, ct);
        var releases = await RequirementsAsync(productId, input.Releases ?? [], latest, own, resolver, errors, ct);
        var transitions = Transitions(input.Transitions ?? [], own, errors);
        if (input.Note is { Length: > UpgradePolicy.MaxNoteLength })
        {
            errors["note"] = "At most 1000 characters.";
        }

        return errors.Count > 0 ? (null, errors) : (new UpgradePolicy
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            ProductId = productId,
            Revision = (latest?.Revision ?? 0) + 1,
            Releases = releases,
            Transitions = transitions,
            Note = Text(input.Note),
            CreatedAt = clock.UtcNow,
            CreatedBy = actor,
        }, errors);
    }

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static List<ReleaseTransition> Transitions(IReadOnlyList<TransitionInput?> given, HashSet<Guid> own, Dictionary<string, string> errors)
    {
        var transitions = new List<ReleaseTransition>();
        if (given.Count > UpgradePolicy.MaxTransitions)
        {
            errors["transitions"] = $"At most {UpgradePolicy.MaxTransitions} transitions.";
            return transitions;
        }

        var pairs = new HashSet<(Guid, Guid)>();
        foreach (var (t, i) in given.Select((t, i) => (t, i)))
        {
            var at = $"transitions[{i}]";
            if (t?.FromReleaseId is not { } from || !own.Contains(from))
            {
                errors[$"{at}.fromReleaseId"] = "A registered release of this product.";
                continue;
            }

            if (t.ToReleaseId is not { } to || !own.Contains(to))
            {
                errors[$"{at}.toReleaseId"] = "A registered release of this product.";
                continue;
            }

            if (from == to)
            {
                errors[$"{at}.toReleaseId"] = "A release cannot be replaced by itself.";
            }
            else if (!pairs.Add((from, to)))
            {
                errors[$"{at}.toReleaseId"] = "Each pair of releases once.";
            }

            if (t.Rule is null)
            {
                errors[$"{at}.rule"] = "One of allowed, forbidden.";
            }

            if (t.Note is { Length: > ReleaseTransition.MaxNoteLength })
            {
                errors[$"{at}.note"] = "At most 2000 characters.";
            }

            transitions.Add(new(from, to, t.Rule ?? TransitionRule.Forbidden, t.SchemaMigration ?? SchemaMigration.Unknown, t.Reversible ?? Reversibility.Unknown, Text(t.Note)));
        }

        return [.. transitions.OrderBy(t => t.FromReleaseId).ThenBy(t => t.ToReleaseId)];
    }

    private async Task<List<ReleaseRequirements>> RequirementsAsync(Guid productId, IReadOnlyList<RequirementsInput?> given, UpgradePolicy? latest, HashSet<Guid> own,
        ComponentRangeResolver resolver, Dictionary<string, string> errors, CancellationToken ct)
    {
        var wanted = given.SelectMany(g => g?.Products ?? []).Select(p => p?.ProductId).OfType<Guid>().ToList();
        var visible = await VisibleAsync(wanted.Concat((latest?.Releases ?? []).SelectMany(r => r.Products).Select(p => p.ProductId)), ct);
        var others = (await db.Releases.AsNoTracking().Where(r => wanted.Contains(r.ProductId)).Select(r => new { r.Id, r.ProductId }).ToListAsync(ct)).Select(r => (r.ProductId, r.Id)).ToHashSet();
        // Needs of products this person does not see were not shown to them, so they stay as they were.
        var kept = (latest?.Releases ?? []).ToDictionary(r => r.ReleaseId, r => r.Products.Where(p => !visible.ContainsKey(p.ProductId)).ToList());
        var stored = (latest?.Releases ?? []).ToDictionary(r => r.ReleaseId, r => r.Needs.SelectMany(n => n.AnyOf).ToList());
        var releases = new List<ReleaseRequirements>();
        var seen = new HashSet<Guid>();
        foreach (var (r, i) in given.Select((r, i) => (r, i)))
        {
            var at = $"releases[{i}]";
            if (r?.ReleaseId is not { } id || !own.Contains(id))
            {
                errors[$"{at}.releaseId"] = "A registered release of this product.";
                continue;
            }

            if (!seen.Add(id))
            {
                errors[$"{at}.releaseId"] = "Each release once.";
                continue;
            }

            var needs = new List<ReleaseNeed>();
            if (r.Needs is { Count: > UpgradePolicy.MaxNeeds })
            {
                errors[$"{at}.needs"] = $"At most {UpgradePolicy.MaxNeeds} requirements.";
            }
            else
            {
                foreach (var (n, j) in (r.Needs ?? []).Select((n, j) => (n, j)))
                {
                    var need = $"{at}.needs[{j}]";
                    if (n?.AnyOf is not { Count: >= 1 and <= UpgradePolicy.MaxAlternatives } alternatives)
                    {
                        errors[$"{need}.anyOf"] = $"Between 1 and {UpgradePolicy.MaxAlternatives} alternatives.";
                        continue;
                    }

                    if (n.Role is { Length: > 64 })
                    {
                        errors[$"{need}.role"] = "At most 64 characters.";
                    }

                    needs.Add(new([.. alternatives.Select((a, k) => resolver.Resolve(a, $"{need}.anyOf[{k}]", errors, stored.GetValueOrDefault(id))).OfType<ComponentRange>()], Text(n.Role)));
                }
            }

            var products = new List<ProductNeed>(kept.GetValueOrDefault(id) ?? []);
            if (r.Products is { Count: > UpgradePolicy.MaxProductNeeds })
            {
                errors[$"{at}.products"] = $"At most {UpgradePolicy.MaxProductNeeds} products.";
            }
            else
            {
                foreach (var (p, j) in (r.Products ?? []).Select((p, j) => (p, j)))
                {
                    var need = $"{at}.products[{j}]";
                    if (p?.ProductId is not { } other || other == productId || !visible.ContainsKey(other))
                    {
                        errors[$"{need}.productId"] = "Another product of this organisation.";
                    }
                    else if (products.Any(x => x.ProductId == other))
                    {
                        errors[$"{need}.productId"] = "Each product once.";
                    }
                    else if (p.ReleaseIds is not { Count: > 0 } list || list.Any(x => !others.Contains((other, x))))
                    {
                        errors[$"{need}.releaseIds"] = "At least one release of that product.";
                    }
                    else
                    {
                        products.Add(new(other, [.. list.Distinct().Order()]));
                    }
                }
            }

            releases.Add(new(id, r.Complete == true, needs, products));
        }

        // The same for a release this person left out entirely.
        releases.AddRange(kept.Where(k => k.Value.Count > 0 && !seen.Contains(k.Key)).Select(k => new ReleaseRequirements(k.Key, false, [], k.Value)));
        return [.. releases.OrderBy(r => r.ReleaseId)];
    }
}
