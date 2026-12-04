// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using Aftory.Domain.Evidence;
using Aftory.Domain.Identity;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Products;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Products;

// Input as it arrives on the wire: every field nullable, so validation can name each gap (docs/42).
public sealed record LifecycleReleaseInput(Guid? ReleaseId, DateTimeOffset? SupportUntil);

public sealed record LifecycleChannelInput(string? Name, bool? IsDefault, IReadOnlyList<LifecycleReleaseInput>? Releases, Guid? RecommendedReleaseId,
    IReadOnlyList<Guid>? AllowedReleaseIds, DateTimeOffset? UpdateDeadline);

public sealed record LifecycleExceptionInput(Guid? InstallationId, Guid? ReleaseId, DateTimeOffset? Until, string? Reason);

public sealed record LifecyclePolicyInput(DateTimeOffset? EffectiveFrom, IReadOnlyList<LifecycleChannelInput>? Channels,
    IReadOnlyList<LifecycleExceptionInput>? Exceptions, string? Note);

public enum LifecycleOutcome
{
    Created,
    NotFound,
    Invalid,
    Conflict,
}

public sealed record LifecyclePolicyResult(LifecycleOutcome Outcome, ReleaseLifecyclePolicy? Policy, int LatestRevision,
    IReadOnlyDictionary<string, string>? Errors = null);

/// <summary>All revisions of a product's policy, newest first, and the one in effect at the time asked.</summary>
public sealed record LifecyclePolicyHistory(ReleaseLifecyclePolicy? InEffect, IReadOnlyList<ReleaseLifecyclePolicy> Revisions)
{
    public int LatestRevision => Revisions.Count > 0 ? Revisions[0].Revision : 0;
}

public sealed record LifecycleReleaseRef(Guid Id, string ExternalId, string VersionLabel);

public sealed record ReleaseLifecycleRow(LifecycleReleaseRef Release, IReadOnlyList<LifecycleVerdict> Channels);

public sealed record ProductLifecycle(LifecyclePolicyHistory Policy, IReadOnlyList<string> Channels, IReadOnlyList<ReleaseLifecycleRow> Releases,
    DateTimeOffset EvaluatedAt);

public sealed record NodeLifecycle(Guid NodeId, string NodeExternalId, NodeEvidenceState Evidence, LifecycleReleaseRef? Release, LifecycleVerdict Verdict);

public sealed record InstallationLifecycle(Guid InstallationId, Guid ProductId, string? Channel, SupportState Support, UpdateState Update,
    int? PolicyRevision, IReadOnlyList<NodeLifecycle> Nodes, DateTimeOffset EvaluatedAt);

/// <summary>
/// Release lifecycle policies and their evaluation (FR-025/027, PSCP-046, docs/42). Revisions are append-only and
/// audited; reads evaluate again at the time asked, so a deadline or an end of support that passed is visible without
/// any background job. Releases are named by registry id only, never by version text.
/// </summary>
public sealed class ReleaseLifecycle(AftoryDbContext db, ITenantScope scope, AuditLog audit, Outbox outbox, IClock clock, NodeEvaluator evaluator)
{
    internal const int MaxChannels = 20;
    internal const int MaxReleasesPerChannel = 500;
    internal const int MaxExceptions = 500;
    private static readonly TimeSpan MaxScheduleAhead = TimeSpan.FromDays(366 * 2);
    private static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(5);

    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("Release lifecycle used outside a tenant scope.");

    public async Task<LifecyclePolicyHistory?> HistoryAsync(Guid productId, DateTimeOffset at, CancellationToken ct)
    {
        if (!await db.Products.AnyAsync(p => p.Id == productId, ct))
        {
            return null;
        }

        var revisions = await db.ReleaseLifecyclePolicies.AsNoTracking().Where(p => p.ProductId == productId)
            .OrderByDescending(p => p.Revision).ToListAsync(ct);
        return new(LifecycleRules.InEffect(revisions, at), revisions);
    }

    public async Task<LifecyclePolicyResult> ReviseAsync(Guid productId, int expectedRevision, LifecyclePolicyInput input, Guid? actor, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var history = await HistoryAsync(productId, now, ct);
        if (history is null)
        {
            return new(LifecycleOutcome.NotFound, null, 0);
        }

        var latest = history.Revisions.Count > 0 ? history.Revisions[0] : null;
        var (policy, errors) = await ValidateAsync(productId, input, latest, now, ct);
        if (errors.Count > 0)
        {
            return new(LifecycleOutcome.Invalid, null, history.LatestRevision, errors);
        }

        if (history.LatestRevision != expectedRevision)
        {
            return new(LifecycleOutcome.Conflict, null, history.LatestRevision);
        }

        var revision = new ReleaseLifecyclePolicy
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            ProductId = productId,
            Revision = history.LatestRevision + 1,
            EffectiveFrom = policy!.EffectiveFrom,
            Channels = policy.Channels,
            Exceptions = policy.Exceptions,
            Note = policy.Note,
            CreatedAt = now,
            CreatedBy = actor,
        };
        db.ReleaseLifecyclePolicies.Add(revision);
        audit.Add("release_lifecycle_policy.revised", Tenant, objectType: "product", objectId: productId.ToString(),
            details: new
            {
                revision.Revision,
                previousRevision = latest?.Revision,
                revision.EffectiveFrom,
                channels = new { from = latest?.Channels.Select(c => c.Name), to = revision.Channels.Select(c => c.Name) },
                exceptions = new { from = latest?.Exceptions.Count ?? 0, to = revision.Exceptions.Count },
            });
        outbox.Add("lifecycle_policy.changed", Tenant, new { productId, policyId = revision.Id, revision.Revision, revision.EffectiveFrom });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            var current = await HistoryAsync(productId, now, ct);
            return new(LifecycleOutcome.Conflict, null, current?.LatestRevision ?? 0);
        }

        return new(LifecycleOutcome.Created, revision, revision.Revision);
    }

    /// <summary>Every registered release of the product on every channel of the policy in effect at <paramref name="at"/>.</summary>
    public async Task<ProductLifecycle?> ProductAsync(Guid productId, DateTimeOffset at, CancellationToken ct)
    {
        var history = await HistoryAsync(productId, at, ct);
        if (history is null)
        {
            return null;
        }

        var releases = await db.Releases.AsNoTracking().Where(r => r.ProductId == productId)
            .OrderByDescending(r => r.RegisteredAt).ThenByDescending(r => r.Id)
            .Select(r => new LifecycleReleaseRef(r.Id, r.ExternalId, r.VersionLabel)).Take(200).ToListAsync(ct);
        var policy = history.InEffect;
        IReadOnlyList<string?> channels = policy is null ? [null] : policy.Channels.Select(c => (string?)c.Name).ToList();
        var rows = releases.Select(r => new ReleaseLifecycleRow(r,
            channels.Select(c => LifecycleRules.Evaluate(policy, c, r.Id, null, at)).ToList())).ToList();
        return new(history, policy?.Channels.Select(c => c.Name).ToList() ?? [], rows, at);
    }

    /// <summary>
    /// Each node in scope with the release its evidence names, judged on the installation's channel. Only a verified
    /// observation names a release; every other evidence state leaves the release, and so the verdict, unknown.
    /// </summary>
    public async Task<InstallationLifecycle?> InstallationAsync(Guid installationId, DateTimeOffset at, CancellationToken ct)
    {
        var installation = await db.Installations.AsNoTracking().SingleOrDefaultAsync(i => i.Id == installationId, ct);
        if (installation is null)
        {
            return null;
        }

        var revisions = await db.ReleaseLifecyclePolicies.AsNoTracking().Where(p => p.ProductId == installation.ProductId).ToListAsync(ct);
        var policy = LifecycleRules.InEffect(revisions, at);
        var nodes = await db.Nodes.AsNoTracking().Where(n => n.InstallationId == installationId && n.Status != UnitStatus.Decommissioned)
            .OrderBy(n => n.ExternalId).ToListAsync(ct);
        var evidence = await evaluator.CurrentAsync(nodes.Select(n => n.Id).ToList(), ct);
        var releaseIds = evidence.Values.Where(e => e.Result.State == NodeEvidenceState.VerifiedObservation && e.Result.ReleaseId is not null)
            .Select(e => e.Result.ReleaseId!.Value).Distinct().ToList();
        var releases = await db.Releases.AsNoTracking().Where(r => releaseIds.Contains(r.Id))
            .Select(r => new LifecycleReleaseRef(r.Id, r.ExternalId, r.VersionLabel)).ToDictionaryAsync(r => r.Id, ct);

        var results = new List<NodeLifecycle>();
        foreach (var node in nodes)
        {
            var state = evidence.TryGetValue(node.Id, out var e) ? e.Result.State : NodeEvidenceState.Missing;
            var release = state == NodeEvidenceState.VerifiedObservation && e?.Result.ReleaseId is { } id ? releases.GetValueOrDefault(id) : null;
            results.Add(new(node.Id, node.ExternalId, state, release, LifecycleRules.Evaluate(policy, installation.Channel, release?.Id, installation.Id, at)));
        }

        // Without nodes in scope nothing is known about what runs there.
        var support = results.Count == 0 ? SupportState.Unknown : results.Select(r => r.Verdict.Support).Aggregate(LifecycleRules.Worse);
        var update = results.Count == 0 ? UpdateState.Unknown : results.Select(r => r.Verdict.Update).Aggregate(LifecycleRules.Worse);
        return new(installation.Id, installation.ProductId, installation.Channel, support, update, policy?.Revision, results, at);
    }

    private async Task<(ReleaseLifecyclePolicy? Policy, Dictionary<string, string> Errors)> ValidateAsync(Guid productId, LifecyclePolicyInput input,
        ReleaseLifecyclePolicy? latest, DateTimeOffset now, CancellationToken ct)
    {
        var errors = new Dictionary<string, string>();
        var effectiveFrom = input.EffectiveFrom ?? now;
        if (effectiveFrom < now - ClockSkew)
        {
            errors["effectiveFrom"] = "Cannot be in the past: a revision never rewrites what applied before.";
        }
        else if (effectiveFrom > now + MaxScheduleAhead)
        {
            errors["effectiveFrom"] = "At most two years ahead.";
        }
        else if (latest is not null && effectiveFrom < latest.EffectiveFrom)
        {
            errors["effectiveFrom"] = $"Not before revision {latest.Revision.ToString(CultureInfo.InvariantCulture)} takes effect ({latest.EffectiveFrom:O}).";
        }

        if (input.Note is { Length: > 1000 })
        {
            errors["note"] = "At most 1000 characters.";
        }

        var productReleases = (await db.Releases.AsNoTracking().Where(r => r.ProductId == productId).Select(r => r.Id).ToListAsync(ct)).ToHashSet();
        var channels = new List<LifecycleChannel>();
        var inputs = input.Channels ?? [];
        if (inputs.Count is < 1 or > MaxChannels)
        {
            errors["channels"] = $"1–{MaxChannels.ToString(CultureInfo.InvariantCulture)} channels.";
        }
        else if (inputs.Count(c => c?.IsDefault == true) != 1)
        {
            errors["channels"] = "Exactly one channel is the default (installations without a channel follow it).";
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < inputs.Count && i < MaxChannels; i++)
        {
            var c = inputs[i];
            var at = $"channels[{i.ToString(CultureInfo.InvariantCulture)}]";
            if (c is null)
            {
                errors[at] = "Required.";
                continue;
            }

            if (!LifecycleRules.IsChannelName(c.Name))
            {
                errors[$"{at}.name"] = "1–32 characters: lower case letters, digits and -, starting with a letter.";
            }
            else if (!names.Add(c.Name!))
            {
                errors[$"{at}.name"] = "Each channel name once.";
            }

            var releases = new List<LifecycleRelease>();
            var listed = new HashSet<Guid>();
            var given = c.Releases ?? [];
            if (given.Count > MaxReleasesPerChannel)
            {
                errors[$"{at}.releases"] = $"At most {MaxReleasesPerChannel.ToString(CultureInfo.InvariantCulture)} releases.";
            }

            for (var j = 0; j < given.Count && j < MaxReleasesPerChannel; j++)
            {
                var r = given[j];
                var rat = $"{at}.releases[{j.ToString(CultureInfo.InvariantCulture)}]";
                if (r?.ReleaseId is not { } id || !productReleases.Contains(id))
                {
                    errors[$"{rat}.releaseId"] = "A registered release of this product.";
                }
                else if (!listed.Add(id))
                {
                    errors[$"{rat}.releaseId"] = "Each release once per channel.";
                }
                else
                {
                    releases.Add(new(id, r.SupportUntil));
                }
            }

            if (c.RecommendedReleaseId is { } recommended && !listed.Contains(recommended))
            {
                errors[$"{at}.recommendedReleaseId"] = "Must be one of the channel's releases.";
            }
            else if (c.RecommendedReleaseId is { } rec && releases.First(r => r.ReleaseId == rec).SupportUntil is { } end && end <= effectiveFrom)
            {
                errors[$"{at}.recommendedReleaseId"] = "The recommended release must still be supported when the revision takes effect.";
            }

            var allowed = (c.AllowedReleaseIds ?? []).Distinct().ToList();
            if (allowed.Any(a => !listed.Contains(a)))
            {
                errors[$"{at}.allowedReleaseIds"] = "Each must be one of the channel's releases.";
            }

            if (c.UpdateDeadline is not null && c.RecommendedReleaseId is null)
            {
                errors[$"{at}.updateDeadline"] = "A deadline needs a recommended release to update to.";
            }

            channels.Add(new(c.Name ?? "", c.IsDefault == true, releases, c.RecommendedReleaseId, allowed, c.UpdateDeadline));
        }

        var exceptions = new List<LifecycleExemption>();
        var givenExceptions = input.Exceptions ?? [];
        if (givenExceptions.Count > MaxExceptions)
        {
            errors["exceptions"] = $"At most {MaxExceptions.ToString(CultureInfo.InvariantCulture)} exceptions.";
        }
        else if (givenExceptions.Count > 0)
        {
            var installationIds = givenExceptions.Where(e => e?.InstallationId is not null).Select(e => e!.InstallationId!.Value).Distinct().ToList();
            var ofProduct = (await db.Installations.AsNoTracking().Where(i => installationIds.Contains(i.Id) && i.ProductId == productId)
                .Select(i => i.Id).ToListAsync(ct)).ToHashSet();
            var pairs = new HashSet<(Guid, Guid)>();
            for (var k = 0; k < givenExceptions.Count; k++)
            {
                var e = givenExceptions[k];
                var at = $"exceptions[{k.ToString(CultureInfo.InvariantCulture)}]";
                if (e?.InstallationId is not { } installation || !ofProduct.Contains(installation))
                {
                    errors[$"{at}.installationId"] = "An installation of this product.";
                    continue;
                }

                if (e.ReleaseId is not { } release || !productReleases.Contains(release))
                {
                    errors[$"{at}.releaseId"] = "A registered release of this product.";
                    continue;
                }

                if (e.Until is not { } until || until <= now)
                {
                    errors[$"{at}.until"] = "A date in the future: every exception ends.";
                    continue;
                }

                var reason = e.Reason?.Trim() ?? "";
                if (reason.Length is < 1 or > 500)
                {
                    errors[$"{at}.reason"] = "1–500 characters.";
                    continue;
                }

                if (!pairs.Add((installation, release)))
                {
                    errors[at] = "One exception per installation and release.";
                    continue;
                }

                exceptions.Add(new(installation, release, until, reason));
            }
        }

        var note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim();
        return errors.Count > 0
            ? (null, errors)
            : (new ReleaseLifecyclePolicy { EffectiveFrom = effectiveFrom, Channels = channels, Exceptions = exceptions, Note = note }, errors);
    }
}
