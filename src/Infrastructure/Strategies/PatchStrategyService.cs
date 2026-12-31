// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aftory.Domain.Campaigns;
using Aftory.Domain.Environments;
using Aftory.Domain.Evidence;
using Aftory.Domain.Findings;
using Aftory.Domain.Identity;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.KnownIssues;
using Aftory.Domain.Platform;
using Aftory.Domain.Products;
using Aftory.Domain.Strategies;
using Aftory.Domain.Time;
using Aftory.Domain.Upgrades;
using Aftory.Infrastructure.Campaigns;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.KnownIssues;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Aftory.Infrastructure.Products;
using Aftory.Infrastructure.Reports;
using Aftory.Infrastructure.Upgrades;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Strategies;

/// <summary>
/// Where to release a fix and whom it reaches (FR-122 to FR-130, PSCP-189 to PSCP-192, docs/116). Reads the installed base,
/// the lifecycle and the upgrade policy, lets <see cref="PatchStrategies"/> compare, keeps comparisons and decisions, and
/// connects a decision with the campaign. It never executes anything and never closes anything.
/// </summary>
public sealed class PatchStrategyService(AftoryDbContext db, UpgradeEvaluator upgrades, UpgradePolicies upgradePolicies, Exposure exposure, KnownIssueImpact impact, JoinedVulnerabilities joined,
    CampaignService campaigns, CampaignTaskDrafts drafts, ITenantScope scope, AuditLog audit, IClock clock)
{
    public const int MaxListed = 50;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("Patch strategies used outside a tenant scope.");

    /// <summary>Nothing is saved, not even an audit entry: the answer goes back to the person who asked.</summary>
    public async Task<Change<PatchDocument>> PreviewAsync(PatchRequest request, CancellationToken ct)
    {
        var asked = await AskAsync(request, ct);
        return asked.Value is { } a ? Change.Done(a.Document) : asked.As<Asked, PatchDocument>();
    }

    public async Task<Change<PatchComparisonView>> SaveAsync(PatchRequest request, Guid? actor, CancellationToken ct)
    {
        var asked = await AskAsync(request, ct);
        if (asked.Value is not { } a)
        {
            return asked.As<Asked, PatchComparisonView>();
        }

        if (a.Document.Strategies.Count < PatchStrategies.MinStrategies)
        {
            return Change.Conflict<PatchComparisonView>("A comparison needs at least two strategies.", "one_strategy");
        }

        var text = JsonSerializer.Serialize(a.Document, Json);
        var comparison = new PatchComparison
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            ProductId = a.Document.Product.Id,
            VulnerabilityId = a.Subject.Kind == SubjectKind.Vulnerability ? a.Subject.Id : null,
            KnownIssueId = a.Subject.Kind == SubjectKind.KnownIssue ? a.Subject.Id : null,
            Title = a.Document.Title,
            Request = JsonSerializer.Serialize(a.Document.Request, Json),
            Document = text,
            Sha256 = Sha(text),
            InputSha256 = a.Document.InputSha256,
            RelatedProducts = a.RelatedProducts,
            OutsideAccess = a.HiddenProducts,
            CreatedAt = clock.UtcNow,
            CreatedBy = actor,
        };
        db.PatchComparisons.Add(comparison);
        audit.Add("patch_comparison.saved", Tenant, objectType: "patch_comparison", objectId: comparison.Id.ToString(),
            details: new { comparison.ProductId, subject = SnakeEnumPublic.ToWire(a.Subject.Kind), subjectId = a.Subject.Id, strategies = a.Document.Strategies.Count, a.Document.Verdict, comparison.Sha256 });
        await db.SaveChangesAsync(ct);
        return Change.Done((await FindAsync(comparison.Id, ct))!);
    }

    public async Task<IReadOnlyList<PatchComparisonSummary>> ListAsync(Guid? productId, string? vulnerabilityId, Guid? knownIssueId, CancellationToken ct)
    {
        var vulnerability = vulnerabilityId is null ? null : await joined.PrimaryAsync(vulnerabilityId, ct);
        if (vulnerabilityId is not null && vulnerability is null)
        {
            return [];
        }

        var same = vulnerability is null ? [] : (await joined.GroupAsync(vulnerability.Id, ct)).Ids;
        var rows = await db.PatchComparisons.AsNoTracking().Where(c => (productId == null || c.ProductId == productId) && (knownIssueId == null || c.KnownIssueId == knownIssueId)
                && (vulnerability == null || (c.VulnerabilityId != null && same.Contains(c.VulnerabilityId.Value))))
            .OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id).Take(MaxListed).ToListAsync(ct);
        // One that stands on a product this person may not see is not opened (ReadableAsync), so it is not listed by its title either.
        var visible = await VisibleAsync(rows, ct);
        return await SummariesAsync([.. rows.Where(r => r.RelatedProducts.All(visible.Contains))], ct);
    }

    private async Task<IReadOnlySet<Guid>> VisibleAsync(IEnumerable<PatchComparison> rows, CancellationToken ct)
    {
        var related = rows.SelectMany(r => r.RelatedProducts).Distinct().ToList();
        return related.Count == 0 ? new HashSet<Guid>() : (await db.Products.AsNoTracking().Where(p => related.Contains(p.Id)).Select(p => p.Id).ToListAsync(ct)).ToHashSet();
    }

    /// <summary>Null when there is no such comparison, or it stands on a product this person may not see.</summary>
    public async Task<PatchComparisonView?> FindAsync(Guid comparisonId, CancellationToken ct)
    {
        if (await ReadableAsync(comparisonId, ct) is not { } row || Read(row) is not { } document)
        {
            return null;
        }

        var decisions = await (await DecidedAboutAsync(row, ct)).OrderByDescending(d => d.CreatedAt).ThenByDescending(d => d.Id).Take(MaxListed).ToListAsync(ct);
        return await SummariesAsync([row], ct) is not [var summary, ..] ? null : new(summary, document, await DecisionsAsync(decisions, ct), await RunningAsync(row.ProductId, SubjectOf(row), ct));
    }

    /// <summary>Every decision about the subject of a comparison, under any identifier of the same vulnerability (ADR-038).</summary>
    private async Task<IQueryable<PatchDecision>> DecidedAboutAsync(PatchComparison row, CancellationToken ct)
    {
        var same = row.VulnerabilityId is { } v ? (await joined.GroupAsync(v, ct)).Ids : [];
        return db.PatchDecisions.AsNoTracking().Where(d => db.PatchComparisons.Any(c => c.Id == d.ComparisonId && c.ProductId == row.ProductId && c.KnownIssueId == row.KnownIssueId
            && (row.VulnerabilityId == null || (c.VulnerabilityId != null && same.Contains(c.VulnerabilityId.Value)))));
    }

    /// <summary>What was decided for a campaign, the decision in force first.</summary>
    public async Task<IReadOnlyList<PatchDecisionView>?> ForCampaignAsync(Guid campaignId, CancellationToken ct) => !await db.Campaigns.AnyAsync(c => c.Id == campaignId, ct) ? null
        : await DecisionsAsync(await db.PatchDecisions.AsNoTracking().Where(d => d.CampaignId == campaignId).OrderByDescending(d => d.CreatedAt).ThenByDescending(d => d.Id).Take(MaxListed).ToListAsync(ct), ct);

    private async Task<PatchComparison?> ReadableAsync(Guid comparisonId, CancellationToken ct) =>
        await db.PatchComparisons.AsNoTracking().SingleOrDefaultAsync(c => c.Id == comparisonId, ct) is { } row
            && await db.Products.CountAsync(p => row.RelatedProducts.Contains(p.Id), ct) == row.RelatedProducts.Count ? row : null;

    private static Subject SubjectOf(PatchComparison c) => c.KnownIssueId is { } issue ? Subject.KnownIssue(issue) : Subject.Vulnerability(c.VulnerabilityId!.Value);

    private static PatchDocument? Read(PatchComparison c) => Sha(c.Document) == c.Sha256 ? JsonSerializer.Deserialize<PatchDocument>(c.Document, Json) : null;

    private static string Sha(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>The campaign about the subject; one about another identifier of the same vulnerability counts (ADR-038).</summary>
    private async Task<Guid?> RunningAsync(Guid productId, Subject subject, CancellationToken ct)
    {
        var running = db.Campaigns.AsNoTracking().Where(c => c.ProductId == productId && (c.Status == CampaignStatus.Open || c.Status == CampaignStatus.Reopened));
        if (subject.Kind == SubjectKind.KnownIssue)
        {
            running = running.Where(c => c.KnownIssueId == subject.Id);
        }
        else
        {
            var same = (await joined.GroupAsync(subject.Id, ct)).Ids;
            running = running.Where(c => c.VulnerabilityId != null && same.Contains(c.VulnerabilityId.Value));
        }

        return await running.OrderBy(c => c.CreatedAt).Select(c => (Guid?)c.Id).FirstOrDefaultAsync(ct);
    }

    private async Task<IReadOnlyList<PatchComparisonSummary>> SummariesAsync(IReadOnlyList<PatchComparison> rows, CancellationToken ct)
    {
        var subjects = await db.SubjectNamesAsync(rows.Select(SubjectOf), ct);
        var products = rows.Select(r => r.ProductId).Distinct().ToList();
        var names = await db.Products.AsNoTracking().Where(p => products.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var people = await db.NamesAsync(rows.Select(r => r.CreatedBy), ct);
        var result = new List<PatchComparisonSummary>();
        var memo = new Memo();
        foreach (var row in rows)
        {
            // A subject this person may no longer read, such as a vulnerability whose record left their products, hides the comparison.
            if (subjects.GetValueOrDefault(SubjectOf(row)) is not { } subject)
            {
                continue;
            }

            // Asked again with the same request. A question that cannot be asked any more is one whose data changed.
            var now = (await AskAsync(JsonSerializer.Deserialize<PatchRequest>(row.Request, Json)!, ct, memo)).Value;
            bool? changed = now?.Document.InputSha256 == row.InputSha256 ? false : now is { HiddenProducts: true } || row.OutsideAccess ? null : true;
            result.Add(new(row, subject.Ref, names[row.ProductId], row.CreatedBy is { } who ? people.GetValueOrDefault(who) : null, changed));
        }

        return result;
    }

    private async Task<IReadOnlyList<PatchDecisionView>> DecisionsAsync(IReadOnlyList<PatchDecision> decisions, CancellationToken ct)
    {
        var ids = decisions.Select(d => d.ComparisonId).Distinct().ToList();
        var comparisons = await db.PatchComparisons.AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        var people = await db.NamesAsync(decisions.Select(d => d.CreatedBy), ct);
        var visible = await VisibleAsync(comparisons.Values, ct);
        return [.. decisions.Select(d =>
        {
            // Words people wrote in a comparison may name a product this person does not see; the decision itself stays visible.
            var comparison = comparisons[d.ComparisonId];
            var readable = comparison.RelatedProducts.All(visible.Contains);
            var strategy = Read(comparison)?.Strategies.FirstOrDefault(s => s.Key == d.StrategyKey);
            return new PatchDecisionView(d, readable ? strategy?.Name : null, strategy?.Template, d.CreatedBy is { } who ? people.GetValueOrDefault(who) : null, readable ? comparison.Title : null);
        })];
    }

    // ---- the question ------------------------------------------------------------------------------------------------

    private sealed record Asked(PatchDocument Document, PatchInput Input, PatchResult Result, Subject Subject, IReadOnlyDictionary<string, FixTargetView?> Targets, List<Guid> RelatedProducts, bool HiddenProducts);

    private static readonly string[] Assumptions = ["no_calendar", "only_described_transitions", "effort_from_people"];

    /// <summary>What a list of comparisons about one subject asks for again and again: whom it concerns and which ways there are.</summary>
    private sealed class Memo
    {
        public Dictionary<(Guid Product, Subject Subject), (IReadOnlyList<InstallationExposure> Rows, bool Truncated)> Scopes { get; } = [];
        public Dictionary<string, (IReadOnlyDictionary<(Guid Installation, Guid Target), UpgradeResult> Results, bool Hidden)> Ways { get; } = new(StringComparer.Ordinal);
    }

    private async Task<Change<Asked>> AskAsync(PatchRequest request, CancellationToken ct, Memo? memo = null)
    {
        if (request.ProductId is not { } productId || await db.Products.AsNoTracking().SingleOrDefaultAsync(p => p.Id == productId, ct) is not { } product)
        {
            return Change.Invalid<Asked>("productId", "Not a product of this organisation.");
        }

        var (subject, refusal) = await SubjectAsync(productId, request, ct);
        if (subject is not { } about)
        {
            return refusal!;
        }

        var now = clock.UtcNow;
        var lifecycle = LifecycleRules.InEffect(await db.ReleaseLifecyclePolicies.AsNoTracking().Where(p => p.ProductId == productId).ToListAsync(ct), now);
        if (lifecycle is null || lifecycle.Channels.Count == 0)
        {
            return Change.Conflict<Asked>("The product has no channels yet. Write its release lifecycle first: a strategy says what happens in each channel.", "no_branches");
        }

        var releases = (await db.Releases.AsNoTracking().Where(r => r.ProductId == productId).Select(r => new { r.Id, r.ExternalId, r.VersionLabel, r.RegisteredAt }).ToListAsync(ct)).ToDictionary(r => r.Id);
        var labelled = await UpgradeReleaseRef.ReadAsync(db, db.Releases.Where(r => r.ProductId == productId), ct);
        UpgradeReleaseRef Ref(Guid id) => labelled[id];
        var decided = await exposure.DecidedAsync(about.Subject, [.. releases.Keys], ct);
        var errors = new Dictionary<string, string>();
        var numbers = Numbers.Read(request, [.. lifecycle.Channels.Select(c => c.Name)], errors);

        // Branches: the channels of the lifecycle.
        var given = (request.Branches ?? []).OfType<PatchBranchInput>().Where(b => b.Name is not null).GroupBy(b => b.Name!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var policy = await upgradePolicies.LatestAsync(productId, ct);
        var resolver = await ComponentsAsync(ct);
        var branches = new List<(LifecycleChannel Channel, List<Guid> Newest, FixTargetView? Target, Guid? TargetId, PatchBranchInput? Input)>();
        foreach (var channel in lifecycle.Channels)
        {
            var index = (request.Branches ?? []).ToList().FindIndex(b => b?.Name == channel.Name);
            var listed = channel.Releases.Select(r => r.ReleaseId).Where(releases.ContainsKey).OrderByDescending(r => releases[r].RegisteredAt).ThenBy(r => releases[r].ExternalId, StringComparer.Ordinal).ToList();
            var input = given.GetValueOrDefault(channel.Name);
            var (target, id) = Target(channel.Name, listed, input, $"branches[{index}]");
            branches.Add((channel, listed, target, id, input));
        }

        (FixTargetView? View, Guid? Id) Target(string name, List<Guid> listed, PatchBranchInput? input, string at)
        {
            bool Good(Guid r) => decided.GetValueOrDefault(r)?.Outcome is AssessmentOutcome.Fixed or AssessmentOutcome.NotAffected;
            if (input?.ReleaseId is { } chosen)
            {
                if (!releases.ContainsKey(chosen) || !Good(chosen))
                {
                    errors[$"{at}.releaseId"] = "A release of this product with an approved decision that it has the fix or never had the problem.";
                    return (null, null);
                }

                return (new(chosen, labelled[chosen].VersionLabel, false, null, false), chosen);
            }

            // A registered release with the fix comes before a planned one, also when the question was written before it was registered. "Not affected" counts only for the newest release of the branch.
            var fix = listed.Where(r => decided.GetValueOrDefault(r)?.Outcome == AssessmentOutcome.Fixed).Concat(listed.Take(1).Where(Good)).Select(r => (Guid?)r).FirstOrDefault();
            if (fix is { } have)
            {
                return (new(have, labelled[have].VersionLabel, false, null, false), have);
            }

            var planned = input?.Planned;
            if (planned?.BasedOnReleaseId is { } wanted && !releases.ContainsKey(wanted))
            {
                errors[$"{at}.planned.basedOnReleaseId"] = "A registered release of this product.";
                return (null, null);
            }

            if (planned?.Label is { Length: > 100 })
            {
                errors[$"{at}.planned.label"] = "At most 100 characters.";
                return (null, null);
            }

            if ((planned?.BasedOnReleaseId ?? listed.Select(r => (Guid?)r).FirstOrDefault()) is not { } based)
            {
                return (null, null);
            }

            var label = string.IsNullOrWhiteSpace(planned?.Label) ? $"{releases[based].VersionLabel}+fix" : planned.Label.Trim();
            // The number stands for the assumption and leads to no record.
            var id = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"planned {productId} {name} {based} {label}")).AsSpan(0, 16));
            return (new(null, label, true, Ref(based), planned is null), id);
        }

        var possible = branches.Where(b => b.Input?.Fix != FixPossibility.NotPossible).ToList();
        var lts = request.LtsBranch is { } named ? Text(named) : lifecycle.Channels.Select(c => c.Name).FirstOrDefault(n => n.Contains("lts", StringComparison.OrdinalIgnoreCase));
        if (request.LtsBranch is { Length: > 0 } && lifecycle.Channels.All(c => c.Name != lts))
        {
            errors["ltsBranch"] = "A channel of the release lifecycle.";
        }

        if (Text(request.NewestBranch) is { } main && lifecycle.Channels.All(c => c.Name != main))
        {
            errors["newestBranch"] = "A channel of the release lifecycle.";
        }

        bool Supported(LifecycleChannel c) => c.Releases.Any(r => r.SupportUntil is null || r.SupportUntil > now);
        // The date of the last release alone would point at an older line right after a backport, so the default channel of the
        // lifecycle comes first, never the one with long support while there is another; and a person can say otherwise.
        string? NewestOf(IEnumerable<(LifecycleChannel Channel, List<Guid> Newest, FixTargetView? Target, Guid? TargetId, PatchBranchInput? Input)> of) =>
            of.Where(b => b.Newest.Count > 0).OrderByDescending(b => b.Channel.Name == Text(request.NewestBranch)).ThenByDescending(b => Supported(b.Channel)).ThenByDescending(b => b.Channel.Name != lts)
                .ThenByDescending(b => b.Channel.IsDefault).ThenByDescending(b => releases[b.Newest[0]].RegisteredAt).Select(b => b.Channel.Name).FirstOrDefault();
        var newest = NewestOf(branches);
        var newestPossible = possible.Any(b => b.Channel.Name == newest) ? newest : NewestOf(possible);
        var patch = branches.Select(b => new PatchBranch(b.Channel.Name, b.Channel.Name == newest, Supported(b.Channel), b.Input?.Fix ?? FixPossibility.Unknown, b.TargetId, b.Target?.Planned == true,
            b.Input?.MaintenanceMonths)).ToList();
        var (strategies, names, notBuilt) = request.Strategies is { Count: > 0 } mine ? Written(mine, patch, errors) : Templates(request, patch, newestPossible, lts, errors);
        var augmented = Augment(productId, policy, branches.Select(b => (b.Target, b.TargetId, b.Input?.Planned, $"branches[{(request.Branches ?? []).ToList().FindIndex(x => x?.Name == b.Channel.Name)}]")), resolver, releases.ContainsKey, errors);
        if (errors.Count > 0)
        {
            return Change.Invalid<Asked>(errors);
        }

        // Scope: installations that still need the fix, or where nobody can tell.
        if (memo is null || !memo.Scopes.TryGetValue((productId, about.Subject), out var scoped))
        {
            scoped = await ScopeAsync(productId, about.Subject, ct);
            memo?.Scopes.Add((productId, about.Subject), scoped);
        }

        var (affected, truncated) = scoped;
        var campaign = await RunningAsync(productId, about.Subject, ct);
        var leftOut = campaign is null ? [] : (await db.CampaignInstallations.AsNoTracking().Where(s => s.CampaignId == campaign && s.Status == CampaignInstallationStatus.Excluded).Select(s => s.InstallationId).ToListAsync(ct)).ToHashSet();
        var inScope = affected.Where(e => !leftOut.Contains(e.Installation.Installation.Id)).ToList();
        var installations = inScope.Select(e => Installation(e, lifecycle, decided)).ToList();
        var targets = patch.Select(b => b.FixTarget).OfType<Guid>().Distinct().ToList();
        // The rest of what decides about the ways is the same for one subject within one request.
        var way = memo is null ? "" : $"{productId} {about.Subject.Id} {new UpgradeRules(augmented).Sha256} {string.Join(' ', targets.Order())}";
        if (memo is null || !memo.Ways.TryGetValue(way, out var known))
        {
            known = await upgrades.WaysAsync(productId, augmented, targets, [.. installations.Select(i => i.Id)], ct);
            memo?.Ways.Add(way, known);
        }

        var (ways, hidden) = known;
        var deadline = request.Deadline?.ToUniversalTime() ?? (campaign is null || request.NoDeadline == true ? null : await db.Campaigns.AsNoTracking().Where(c => c.Id == campaign).Select(c => c.DueAt).SingleAsync(ct));
        var asked = new PatchInput(patch, installations, Ways(installations, ways), strategies, numbers.Estimates, numbers.WeeklyHours, request.StartsOn ?? DateOnly.FromDateTime(now.UtcDateTime), deadline,
            request.UndecidedLimitPercent ?? PatchStrategies.DefaultUndecidedLimitPercent);
        var result = PatchStrategies.Compare(asked);

        var title = string.IsNullOrWhiteSpace(request.Title) ? $"{about.Identifier} · {product.Name}" : request.Title.Trim();
        var stored = request with
        {
            Title = title.Length <= PatchComparison.MaxTitleLength ? title : title[..PatchComparison.MaxTitleLength],
            StartsOn = asked.StartsOn,
            Deadline = deadline,
            UndecidedLimitPercent = asked.UndecidedLimitPercent,
            Strategies = [.. strategies.Select(s => new PatchStrategyInput(s.Key, names[s.Key].Name, [.. s.Branches.Select(b => new BranchPlanInput(b.Branch, b.Action, b.MoveTo, b.Reason))]))],
        };
        var perBranch = installations.SelectMany(i => i.Starts.Select(s => s.Branch).OfType<string>().Distinct()).CountBy(b => b).ToDictionary(StringComparer.Ordinal);
        var labels = branches.Where(b => b.TargetId is not null).DistinctBy(b => b.TargetId).ToDictionary(b => b.TargetId!.Value, b => b.Target!.Label);
        var planned = patch.Where(b => b.Planned).Select(b => b.FixTarget).OfType<Guid>().ToHashSet();
        var shown = inScope.ToDictionary(e => e.Installation.Installation.Id, e => e.Installation);
        var document = new PatchDocument(1, now, PatchStrategies.Algorithm, new(product.Id, product.ExternalId, product.Name), about.Ref, stored.Title!, asked.StartsOn, deadline, asked.UndecidedLimitPercent,
            lifecycle.Revision, policy?.Revision,
            new(installations.Count, installations.Count(i => i.Production), installations.Select(i => i.CustomerId).Distinct().Count(), affected.Count - inScope.Count, truncated,
                [.. installations.Select(i => i.Id).Order()]),
            [.. branches.Select(b => new PatchBranchView(b.Channel.Name, b.Channel.Name == newest, b.Channel.Name == lts, Supported(b.Channel),
                b.Channel.Releases.Count == 0 || b.Channel.Releases.Any(r => r.SupportUntil is null) ? null : b.Channel.Releases.Max(r => r.SupportUntil), [.. b.Newest.Select(Ref)],
                perBranch.GetValueOrDefault(b.Channel.Name), SnakeEnumPublic.ToWire(b.Input?.Fix ?? FixPossibility.Unknown), Text(b.Input?.FixNote), b.Target))],
            [.. result.Strategies.Select(s => View(s, names[s.Key], strategies.Single(x => x.Key == s.Key), result, shown, labels, installations.Count(i => i.Production), planned))],
            notBuilt, SnakeEnumPublic.ToWire(result.Verdict), result.Recommended, [.. result.Missing.Select(SnakeEnumPublic.ToWire)],
            [.. result.Comparisons.Select(c => new AspectView(c.Key, c.Other, SnakeEnumPublic.ToWire(c.Aspect), SnakeEnumPublic.ToWire(c.Answer)))],
            [.. Assumptions, .. branches.Any(b => b.Target?.Planned == true) ? ["planned_release"] : Array.Empty<string>()], stored, Digest(about.Subject, productId, asked, ways));
        var related = (augmented?.Releases ?? []).SelectMany(r => r.Products).Select(p => p.ProductId).Distinct().ToList();
        // Only products this person sees are named by anything in the answer.
        related = await db.Products.AsNoTracking().Where(p => related.Contains(p.Id)).Select(p => p.Id).ToListAsync(ct);
        return Change.Done(new Asked(document, asked, result, about.Subject, branches.ToDictionary(b => b.Channel.Name, b => b.Target, StringComparer.Ordinal), related, hidden));
    }

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private async Task<Environments.ComponentRangeResolver> ComponentsAsync(CancellationToken ct) => await Environments.ComponentRangeResolver.ReadAsync(db, ct);

    private async Task<(CampaignSubject? Subject, Change<Asked>? Refusal)> SubjectAsync(Guid productId, PatchRequest request, CancellationToken ct)
    {
        if (request.KnownIssueId is { } issueId && request.VulnerabilityId is null)
        {
            var issue = await db.KnownIssues.AsNoTracking().SingleOrDefaultAsync(i => i.Id == issueId, ct);
            return issue is null || issue.ProductId != productId ? (null, Change.Invalid<Asked>("knownIssueId", "Not a known issue of this product."))
                : issue.Status != KnownIssueStatus.Approved ? (null, Change.Conflict<Asked>("Approve the known issue first: a strategy needs approved content and assessments.", "known_issue_not_approved"))
                : ((await db.SubjectNamesAsync([Subject.KnownIssue(issueId)], ct))[Subject.KnownIssue(issueId)], null);
        }

        // Without a finding, a decision, a match or a campaign in this product there is nothing to compare, and nothing is known.
        return request is { VulnerabilityId: { } identifier, KnownIssueId: null } && await joined.PrimaryAsync(identifier, ct) is { } vulnerability
            && (await joined.ProductsAsync(vulnerability.Id, ct)).Contains(productId)
            ? (new(SubjectKind.Vulnerability, vulnerability.Id, vulnerability.Identifier, null), null)
            : (null, Change.Invalid<Asked>("vulnerabilityId", "Name one vulnerability known in this product, or one known issue."));
    }

    private async Task<(IReadOnlyList<InstallationExposure> Rows, bool Truncated)> ScopeAsync(Guid productId, Subject subject, CancellationToken ct)
    {
        if (subject.Kind == SubjectKind.KnownIssue)
        {
            // Where a condition surely does not hold, the fault cannot occur and no fix is due.
            var view = (await impact.ForAsync(subject.Id, null, ct))!;
            return ([.. view.Rows.Where(r => r.Group != IssueGroup.OutOfScope).Select(r => r.Exposure)], view.Truncated);
        }

        var ids = await db.Installations.AsNoTracking().Where(i => i.ProductId == productId && i.Status != UnitStatus.Decommissioned).OrderBy(i => i.ExternalId).ThenBy(i => i.Id).Select(i => i.Id)
            .Take(UpgradeEvaluator.MaxInstallations + 1).ToListAsync(ct);
        var rows = await exposure.EvaluateAsync(subject, [.. ids.Take(UpgradeEvaluator.MaxInstallations)], ct);
        return ([.. rows.Where(r => r.Result.State is not (InstallationState.Fixed or InstallationState.NotAffected or InstallationState.OutOfScope))], ids.Count > UpgradeEvaluator.MaxInstallations);
    }

    private static PatchInstallation Installation(InstallationExposure e, ReleaseLifecyclePolicy lifecycle, IReadOnlyDictionary<Guid, EffectiveAssessment> decided)
    {
        var installation = e.Installation.Installation;
        var own = lifecycle.Channels.FirstOrDefault(c => installation.Channel is { } name ? c.Name == name : c.IsDefault);
        // The channel of the installation, and when that one does not list the release, the first that does.
        string? Branch(Guid release) => (own?.Releases.Any(r => r.ReleaseId == release) == true ? own : lifecycle.Channels.FirstOrDefault(c => c.Releases.Any(r => r.ReleaseId == release)))?.Name;
        var runs = e.Nodes.Select(n => n.Evidence.Result.State == NodeEvidenceState.VerifiedObservation ? n.Evidence.Result.ReleaseId : null).ToList();
        return new(installation.Id, installation.CustomerId, installation.Environment == InstallationEnvironment.Production, e.Installation.Topology.BlocksFixConfirmation || runs.Count == 0 || runs.Contains(null),
            [.. runs.OfType<Guid>().Distinct().Order().Where(r => decided.GetValueOrDefault(r)?.Outcome is not (AssessmentOutcome.Fixed or AssessmentOutcome.NotAffected))
                .Select(r => new PatchStart(r, Branch(r), decided.GetValueOrDefault(r)?.Outcome == AssessmentOutcome.Affected))]);
    }

    private static Dictionary<(Guid, Guid, Guid), PatchWay> Ways(IReadOnlyList<PatchInstallation> installations, IReadOnlyDictionary<(Guid Installation, Guid Target), UpgradeResult> results)
    {
        var ways = new Dictionary<(Guid, Guid, Guid), PatchWay>();
        var starts = installations.ToDictionary(i => i.Id, i => i.Starts.Select(s => s.ReleaseId).ToHashSet());
        foreach (var ((installation, target), result) in results)
        {
            foreach (var path in result.Paths.Where(p => starts[installation].Contains(p.FromReleaseId)))
            {
                ways[(installation, path.FromReleaseId, target)] = new(path.Outcome, path.NoPath, path.Basis,
                    path.Steps.SelectMany(s => s.Needs).Where(n => n.Status == NeedStatus.Undecided).Select(n => n.Gap).DefaultIfEmpty(EnvironmentGap.None).First());
            }
        }

        return ways;
    }

    /// <summary>The upgrade policy with the planned releases in it. They take over the requirements and the transitions of the release they are based on.</summary>
    private static UpgradePolicy? Augment(Guid productId, UpgradePolicy? policy, IEnumerable<(FixTargetView? Target, Guid? Id, PlannedReleaseInput? Input, string At)> branches,
        Environments.ComponentRangeResolver resolver, Func<Guid, bool> registered, Dictionary<string, string> errors)
    {
        var releases = (policy?.Releases ?? []).ToList();
        var transitions = (policy?.Transitions ?? []).ToList();
        foreach (var (target, id, input, at) in branches.Where(b => b.Target is { Planned: true }).DistinctBy(b => b.Id))
        {
            var based = target!.BasedOn!.Id;
            var like = policy?.Releases.FirstOrDefault(r => r.ReleaseId == based);
            var needs = input?.Needs is null ? like?.Needs ?? [] : [.. input.Needs.Select((n, i) => new ReleaseNeed(
                [.. (n?.AnyOf ?? []).Select((a, k) => resolver.Resolve(a, $"{at}.planned.needs[{i}].anyOf[{k}]", errors)).OfType<ComponentRange>()], Text(n?.Role)))];
            if (input?.Needs is { } own && (own.Count > UpgradePolicy.MaxNeeds || own.Any(n => n?.AnyOf is not { Count: >= 1 and <= UpgradePolicy.MaxAlternatives })))
            {
                errors[$"{at}.planned.needs"] = $"At most {UpgradePolicy.MaxNeeds} requirements, each with 1 to {UpgradePolicy.MaxAlternatives} alternatives.";
            }

            releases.Add(new(id!.Value, input?.Complete ?? like?.Complete ?? false, needs, like?.Products ?? []));
            if (input?.FromReleaseIds is { } from)
            {
                if (from.Any(f => !registered(f)))
                {
                    errors[$"{at}.planned.fromReleaseIds"] = "Registered releases of this product.";
                }

                transitions.AddRange(from.Distinct().Select(f => new ReleaseTransition(f, id.Value, TransitionRule.Allowed, SchemaMigration.Unknown, Reversibility.Unknown, null)));
                continue;
            }

            transitions.AddRange((policy?.Transitions ?? []).Where(t => t.ToReleaseId == based).Select(t => t with { ToReleaseId = id.Value }));
            transitions.Add(new(based, id.Value, TransitionRule.Allowed, SchemaMigration.Unknown, Reversibility.Unknown, null));
        }

        return releases.Count == 0 && transitions.Count == 0 ? policy : new UpgradePolicy { ProductId = productId, Revision = policy?.Revision ?? 0, Releases = releases, Transitions = transitions };
    }

    /// <summary>Everything the answer stands on, without names and times of reading: the same data give the same mark in any order.</summary>
    private static string Digest(Subject subject, Guid productId, PatchInput input, IReadOnlyDictionary<(Guid Installation, Guid Target), UpgradeResult> ways)
    {
        static string N(decimal d) => d.ToString("0.############", CultureInfo.InvariantCulture);
        var lines = new List<string> { PatchStrategies.Algorithm, $"product {productId}", $"subject {subject.Kind} {subject.Id}", $"starts {input.StartsOn:yyyy-MM-dd}",
            $"deadline {input.Deadline?.ToUniversalTime():yyyy-MM-ddTHH:mm:ssZ}", $"limit {input.UndecidedLimitPercent}" };
        lines.AddRange(input.Branches.Select(b => $"branch {b.Name} {b.Newest} {b.Supported} {b.Fix} {b.FixTarget} {b.Planned} {b.MaintenanceMonths}"));
        lines.AddRange(input.Installations.Select(i => $"installation {i.Id} {i.CustomerId} {i.Production} {i.ReleaseUnknown} {string.Join(' ', i.Starts.Select(s => $"{s.ReleaseId}:{s.Branch}:{s.Assessed}").Order(StringComparer.Ordinal))}"));
        lines.AddRange(ways.Select(w => $"way {w.Key.Installation} {w.Key.Target} {w.Value.InputSha256}"));
        lines.AddRange(input.Strategies.Select(s => $"strategy {s.Key} {string.Join(' ', s.Branches.Select(b => $"{b.Branch}:{b.Action}:{b.MoveTo}").Order(StringComparer.Ordinal))}"));
        lines.AddRange(input.Estimates.Select(e => $"estimate {e.Key.Item} {e.Key.Branch} {N(e.Value.From)} {N(e.Value.To)}"));
        lines.AddRange(input.WeeklyHours.Select(h => $"capacity {h.Key} {N(h.Value)}"));
        return Sha(string.Join('\n', lines.Order(StringComparer.Ordinal)));
    }

    // ---- strategies --------------------------------------------------------------------------------------------------

    private static (List<PatchStrategy>, Dictionary<string, (string? Name, string? Template)>, List<TemplateNotBuilt>) Written(IReadOnlyList<PatchStrategyInput?> given, List<PatchBranch> branches,
        Dictionary<string, string> errors)
    {
        var strategies = new List<PatchStrategy>();
        var names = new Dictionary<string, (string?, string?)>(StringComparer.Ordinal);
        if (given.Count is < PatchStrategies.MinStrategies or > PatchStrategies.MaxStrategies)
        {
            errors["strategies"] = $"Between {PatchStrategies.MinStrategies} and {PatchStrategies.MaxStrategies} strategies.";
            return (strategies, names, []);
        }

        var known = branches.ToDictionary(b => b.Name, StringComparer.Ordinal);
        foreach (var (s, i) in given.Select((s, i) => (s, i)))
        {
            var key = Text(s?.Key) ?? $"s{(i + 1).ToString(CultureInfo.InvariantCulture)}";
            if (key.Length > 40 || names.ContainsKey(key))
            {
                errors[$"strategies[{i}].key"] = "At most 40 characters, each key once.";
                continue;
            }

            if (s?.Name is { Length: > 120 })
            {
                errors[$"strategies[{i}].name"] = "At most 120 characters.";
            }

            var plans = (s?.Branches ?? []).OfType<BranchPlanInput>().ToList();
            var fixedHere = plans.Where(p => p.Action == BranchAction.FixHere).Select(p => p.Branch).ToHashSet();
            if (plans.Count != branches.Count || plans.Select(p => p.Branch).Distinct().Count() != branches.Count || plans.Any(p => p.Branch is null || !known.ContainsKey(p.Branch)))
            {
                errors[$"strategies[{i}].branches"] = "Each channel of the release lifecycle once.";
                continue;
            }

            foreach (var (p, j) in plans.Select((p, j) => (p, j)))
            {
                var at = $"strategies[{i}].branches[{j}]";
                var error = p.Action switch
                {
                    null => ("action", "One of fix_here, move_to, not_covered."),
                    BranchAction.FixHere when known[p.Branch!].Fix == FixPossibility.NotPossible => ("action", "The fix cannot be made in this channel, as you said."),
                    BranchAction.FixHere when known[p.Branch!].FixTarget is null => ("action", "The channel lists no release a fix could be based on."),
                    BranchAction.MoveTo when p.MoveTo is null || p.MoveTo == p.Branch || !fixedHere.Contains(p.MoveTo) => ("moveTo", "Another channel that gets the fix in this strategy."),
                    BranchAction.NotCovered when Text(p.Reason) is null => ("reason", "Say why this channel gets no fix."),
                    _ when p.Reason is { Length: > 1000 } => ("reason", "At most 1000 characters."),
                    _ => default((string Field, string Text)?),
                };
                if (error is { } e)
                {
                    errors[$"{at}.{e.Field}"] = e.Text;
                }
            }

            names[key] = (Text(s?.Name), Template.All.Contains(key) ? key : null);
            strategies.Add(new(key, [.. plans.Select(p => new BranchPlan(p.Branch!, p.Action ?? BranchAction.NotCovered, p.Action == BranchAction.MoveTo ? p.MoveTo : null, Text(p.Reason)))]));
        }

        return (strategies, names, []);
    }

    internal static class Template
    {
        public const string Newest = "newest_only", NewestAndLts = "newest_and_lts", EverySupported = "every_supported", Chosen = "chosen_branches";
        public static readonly string[] All = [Newest, NewestAndLts, EverySupported, Chosen];
    }

    private static (List<PatchStrategy>, Dictionary<string, (string? Name, string? Template)>, List<TemplateNotBuilt>) Templates(PatchRequest request, List<PatchBranch> branches, string? newest, string? lts,
        Dictionary<string, string> errors)
    {
        var strategies = new List<PatchStrategy>();
        var missing = new List<TemplateNotBuilt>();
        var known = branches.ToDictionary(b => b.Name, StringComparer.Ordinal);
        foreach (var (name, i) in (request.BackportBranches ?? []).Select((n, i) => (n, i)))
        {
            if (!known.ContainsKey(name))
            {
                errors[$"backportBranches[{i}]"] = "A channel of the release lifecycle.";
            }
        }

        void Build(string key, IEnumerable<string>? fixedIn, string? unless)
        {
            if (newest is null || unless is not null || fixedIn is null)
            {
                missing.Add(new(key, newest is null ? "no_branch_with_a_fix" : unless!, null));
                return;
            }

            var chosen = fixedIn.Append(newest).ToHashSet(StringComparer.Ordinal);
            var plan = new PatchStrategy(key, [.. branches.Select(b => chosen.Contains(b.Name) ? new BranchPlan(b.Name, BranchAction.FixHere, null, null) : new BranchPlan(b.Name, BranchAction.MoveTo, newest, null))]);
            if (strategies.FirstOrDefault(s => s.Branches.SequenceEqual(plan.Branches)) is { } same)
            {
                missing.Add(new(key, "same", same.Key));
                return;
            }

            strategies.Add(plan);
        }

        bool Possible(string name) => known.TryGetValue(name, out var b) && b.Fix != FixPossibility.NotPossible && b.FixTarget is not null;
        Build(Template.Newest, [], null);
        Build(Template.NewestAndLts, lts is null ? null : [lts], lts is null ? "no_lts_channel" : !Possible(lts) ? "fix_not_possible" : null);
        Build(Template.EverySupported, branches.Where(b => b.Supported && Possible(b.Name)).Select(b => b.Name), null);
        var backports = (request.BackportBranches ?? []).Where(Possible).ToList();
        Build(Template.Chosen, backports, backports.Count > 0 ? null : request.BackportBranches is { Count: > 0 } ? "fix_not_possible" : "no_channels_chosen");
        return (strategies, strategies.ToDictionary(s => s.Key, s => ((string?)null, (string?)s.Key), StringComparer.Ordinal), missing);
    }

    private static EffortView View(EffortSum s) => new(s.From, s.To, [.. s.Missing.Select(m => new EffortKeyView(SnakeEnumPublic.ToWire(m.Item), m.Branch))]);

    private static StrategyView View(StrategyResult s, (string? Name, string? Template) named, PatchStrategy plan, PatchResult result, Dictionary<Guid, InstalledBase.InstallationView> installations,
        Dictionary<Guid, string> labels, int production, HashSet<Guid> planned) => new(s.Key, named.Name, named.Template,
            [.. plan.Branches.Select(b => new BranchPlanView(b.Branch, SnakeEnumPublic.ToWire(b.Action), b.MoveTo, b.Reason))],
            Enum.GetValues<CoverageGroup>().Reverse().ToDictionary(SnakeEnumPublic.ToWire, g => s.Installations.Count(i => i.Group == g)), s.Covered, s.CoveredProduction, s.CoveredCustomers, s.CoveredDeclared,
            s.Installations.Count(i => i.Group == CoverageGroup.NeedsEnvironment), View(s.Engineering), View(s.Maintenance), View(s.Rollout), View(s.Service), View(s.Total),
            new(s.Time.WeeksFrom, s.Time.WeeksTo, [.. s.Time.MissingCapacity.Select(SnakeEnumPublic.ToWire)], SnakeEnumPublic.ToWire(s.Time.Deadline)), s.FixedBranches, result.Dominated.Contains(s.Key),
            production - s.CoveredProduction,
            [.. s.Installations.Where(i => i.Group is not (CoverageGroup.CoveredInBranch or CoverageGroup.CoveredByMove)).Select(i => (i, v: installations[i.InstallationId]))
                .OrderBy(x => x.i.Group).ThenBy(x => x.v.CustomerName, StringComparer.Ordinal).ThenBy(x => x.v.Installation.ExternalId, StringComparer.Ordinal)
                .Select(x => new OpenInstallation(x.i.InstallationId, x.v.Installation.ExternalId, x.v.CustomerName, x.v.Installation.Environment == InstallationEnvironment.Production,
                    SnakeEnumPublic.ToWire(x.i.Group), SnakeEnumPublic.ToWire(x.i.Reason), x.i.Gap == EnvironmentGap.None ? null : SnakeEnumPublic.ToWire(x.i.Gap), x.i.Branch,
                    x.i.TargetReleaseId is { } t ? labels.GetValueOrDefault(t) : null))],
            [.. s.Installations.Where(i => i.TargetReleaseId is not null && Reaches(i.Group)).GroupBy(i => i.TargetReleaseId!.Value).OrderBy(g => labels[g.Key], StringComparer.Ordinal)
                .Select(g => new ReachedByRelease(planned.Contains(g.Key) ? null : g.Key, labels[g.Key], planned.Contains(g.Key), [.. g.Select(i => i.InstallationId).Order()]))]);

    /// <summary>The strategy takes the installation to a release, right away or after its environment changed.</summary>
    private static bool Reaches(CoverageGroup group) => group is not (CoverageGroup.NotCovered or CoverageGroup.Undecided);

    // ---- the decision ------------------------------------------------------------------------------------------------

    /// <summary>
    /// Works everything out again and accepts the decision only for the data the person saw. It joins the running campaign
    /// about the subject or creates the first one; an installation without the fix stays open there.
    /// </summary>
    public async Task<Change<PatchApproved>> ApproveAsync(Guid comparisonId, PatchApproval approval, Guid? actor, CancellationToken ct)
    {
        if (await ReadableAsync(comparisonId, ct) is not { } row)
        {
            return Change.NotFound<PatchApproved>();
        }

        if (Text(approval.Reason) is not { Length: <= PatchDecision.MaxReasonLength } reason)
        {
            return Change.Invalid<PatchApproved>("reason", "Say why, in at most 2000 characters.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // One decision about a product at a time, so no second campaign and no second decision slips in between.
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"patch-decision:" + row.ProductId}, 0))", ct);
        var asked = await AskAsync(JsonSerializer.Deserialize<PatchRequest>(row.Request, Json)!, ct);
        if (asked.Value is not { } now)
        {
            return asked.Outcome == ChangeOutcome.Invalid ? Change.Conflict<PatchApproved>("The data changed since the comparison was made. Compare again.", "data_changed") : asked.As<Asked, PatchApproved>();
        }

        if (now.Document.InputSha256 != row.InputSha256 || approval.InputSha256 != row.InputSha256)
        {
            return Change.Conflict<PatchApproved>("The data changed since the comparison was made. Compare again.", "data_changed");
        }

        if (now.Result.Strategies.FirstOrDefault(s => s.Key == approval.StrategyKey) is not { } strategy)
        {
            return Change.Invalid<PatchApproved>("strategyKey", "A strategy of this comparison.");
        }

        var latest = await (await DecidedAboutAsync(row, ct)).OrderByDescending(d => d.CreatedAt).ThenByDescending(d => d.Id).Select(d => (Guid?)d.Id).FirstOrDefaultAsync(ct);
        if (latest != approval.ReplacesDecisionId)
        {
            return Change.Conflict<PatchApproved>("Somebody decided about this meanwhile. Look at that decision first.", "decision_changed");
        }

        var campaignId = await RunningAsync(row.ProductId, now.Subject, ct);
        var created = campaignId is null;
        if (campaignId is null)
        {
            if (Text(approval.CampaignOwnerRef) is not { Length: <= 200 } owner)
            {
                return Change.Conflict<PatchApproved>("No campaign about this is running. Say who will lead it, and it starts with this decision.", "campaign_needed");
            }

            if (approval.CampaignTitle is { Length: > Campaign.MaxTitleLength })
            {
                return Change.Invalid<PatchApproved>("campaignTitle", "At most 200 characters.");
            }

            var result = await campaigns.CreateAsync(new(row.ProductId, now.Subject.Kind == SubjectKind.Vulnerability ? now.Document.Subject.Identifier : null, approval.CampaignTitle, owner, now.Input.Deadline, null, null,
                now.Subject.Kind == SubjectKind.KnownIssue ? now.Subject.Id : null), actor, ct);
            if (result.Value is not { } campaign)
            {
                return Change.Conflict<PatchApproved>(result.Detail ?? "The campaign could not be created.", "campaign_not_created");
            }

            campaignId = campaign.Id;
        }

        // Nobody closes the campaign or changes its scope between the check and the targets.
        if ((await drafts.LockAsync(campaignId, row.ProductId, ct)).Value is null)
        {
            return Change.Conflict<PatchApproved>("The data changed since the comparison was made. Compare again.", "data_changed");
        }

        // Only a registered release with an approved decision can be a target; a planned one comes later, by hand.
        var planned = now.Input.Branches.Where(b => b.Planned).Select(b => b.FixTarget).ToHashSet();
        var reached = strategy.Installations.Where(i => i.TargetReleaseId is not null && Reaches(i.Group)).ToDictionary(i => i.InstallationId, i => i.TargetReleaseId);
        var (set, waiting) = (0, 0);
        foreach (var member in await db.CampaignInstallations.Where(s => s.CampaignId == campaignId).ToListAsync(ct))
        {
            // Targets of the decision that is replaced do not outlive it, also at an installation taken out of the campaign meanwhile.
            var target = member.Status == CampaignInstallationStatus.Included && reached.Remove(member.InstallationId, out var to) ? to : null;
            var later = planned.Contains(target);
            set += target is null || later ? 0 : 1;
            waiting += target is not null && later ? 1 : 0;
            member.TargetReleaseId = later ? null : target;
        }

        var decision = new PatchDecision
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            ProductId = row.ProductId,
            ComparisonId = comparisonId,
            CampaignId = campaignId.Value,
            StrategyKey = strategy.Key,
            Reason = reason,
            WasRecommended = now.Result.Recommended == strategy.Key,
            ReplacesId = latest,
            CreatedAt = clock.UtcNow,
            CreatedBy = actor,
        };
        db.PatchDecisions.Add(decision);
        audit.Add("patch_strategy.approved", Tenant, objectType: "patch_decision", objectId: decision.Id.ToString(),
            details: new { comparisonId, campaignId, campaignCreated = created, decision.StrategyKey, decision.WasRecommended, replaces = latest, targets = set, waiting, outsideCampaign = reached.Count, row.InputSha256 });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            return Change.Conflict<PatchApproved>("Somebody decided about this meanwhile. Look at that decision first.", "decision_changed");
        }

        await tx.CommitAsync(ct);
        return Change.Done(new PatchApproved((await DecisionsAsync([decision], ct))[0], campaignId.Value, created, set, waiting, reached.Count));
    }

    /// <summary>
    /// Tasks out of the decision in force: one "analysis" per channel whose fix is still to be made and one "update" per
    /// installation of the choice of a person. First the list, then the same list confirmed.
    /// </summary>
    public async Task<Change<TaskDraftPreview>> TasksAsync(Guid decisionId, bool backports, IReadOnlyList<Guid>? installationIds, string language, string? confirmed, Guid? actor, CancellationToken ct)
    {
        if (await db.PatchDecisions.AsNoTracking().SingleOrDefaultAsync(d => d.Id == decisionId, ct) is not { } decision || await ReadableAsync(decision.ComparisonId, ct) is not { } row || Read(row) is not { } document)
        {
            return Change.NotFound<TaskDraftPreview>();
        }

        if (await db.PatchDecisions.AnyAsync(d => d.ReplacesId == decisionId, ct))
        {
            return Change.Conflict<TaskDraftPreview>("A newer decision replaced this one.", "decision_replaced");
        }

        var wanted = (installationIds ?? []).Distinct().ToList();
        if ((!backports && wanted.Count == 0) || wanted.Count > CampaignTaskDrafts.MaxTasks)
        {
            return Change.Invalid<TaskDraftPreview>("installationIds", $"The channels to fix, or between 1 and {CampaignTaskDrafts.MaxTasks} installations.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var locked = await drafts.LockAsync(decision.CampaignId, decision.ProductId, ct);
        if (locked.Value is not { } campaign)
        {
            return locked.As<Campaign, TaskDraftPreview>();
        }

        var words = new ReportWords(language);
        var strategy = document.Strategies.Single(s => s.Key == decision.StrategyKey);
        var goes = strategy.Reached.SelectMany(r => r.InstallationIds.Select(i => (Installation: i, To: r))).ToDictionary(x => x.Installation, x => x.To);
        var names = await db.CampaignInstallations.AsNoTracking().Where(s => s.CampaignId == campaign.Id && wanted.Contains(s.InstallationId))
            .Join(db.Installations.AsNoTracking(), s => s.InstallationId, i => i.Id, (s, i) => new { i.Id, i.ExternalId, s.TargetReleaseId }).ToDictionaryAsync(i => i.Id, ct);
        if (wanted.FindIndex(i => !names.ContainsKey(i) || !goes.ContainsKey(i)) is >= 0 and var wrong)
        {
            return Change.Invalid<TaskDraftPreview>($"installationIds[{wrong}]", "An installation that gets the fix under this strategy.");
        }

        var releaseIds = names.Values.Select(n => n.TargetReleaseId).OfType<Guid>().Distinct().ToList();
        var labels = await ReleaseLabels.ReadAsync(db, releaseIds, ct);
        var tasks = new List<TaskDraft>();
        var fixedHere = strategy.Branches.Where(b => b.Action == SnakeEnumPublic.ToWire(BranchAction.FixHere)).Select(b => b.Branch).ToHashSet(StringComparer.Ordinal);
        var planned = document.Branches.Where(b => fixedHere.Contains(b.Name) && b.Target is { Planned: true }).ToList();
        if (backports)
        {
            tasks.AddRange(planned.Select(b => new TaskDraft($"patch/branch/{Sha(b.Name)[..32]}", CampaignTaskType.Analysis,
                words.T($"Release the fix in the channel {b.Name} as {b.Target!.Label}, based on {b.Target.BasedOn!.VersionLabel}",
                    $"Wydać poprawkę w kanale {b.Name} jako {b.Target.Label}, na podstawie {b.Target.BasedOn.VersionLabel}"), null, null)));
        }

        tasks.AddRange(wanted.Select(i => names[i]).OrderBy(n => n.ExternalId, StringComparer.Ordinal).Select(n =>
        {
            // The target the installation has now, set by the decision or later by a person; before a planned release is registered,
            // the one this strategy takes it to. The release of the whole campaign would be a wrong answer here.
            var to = goes[n.Id];
            var release = n.TargetReleaseId ?? to.ReleaseId;
            var target = n.TargetReleaseId is { } t ? labels[t] : to.Label;
            var mark = release is { } id ? $"{id:N}" : Sha(to.Label)[..32];
            return new TaskDraft($"patch/{n.Id:N}/{mark}", CampaignTaskType.Update, words.T($"Update to {target} · {n.ExternalId}", $"Aktualizacja do {target} · {n.ExternalId}"), n.Id, n.ExternalId);
        }));
        if (tasks.Count == 0)
        {
            return Change.Conflict<TaskDraftPreview>("Every channel of this strategy already has a release with the fix.", "nothing_to_make");
        }

        var added = await drafts.AddAsync(campaign, "patch_decision", decisionId, tasks, confirmed, actor, ct);
        if (added.Value is not null && confirmed is not null)
        {
            await tx.CommitAsync(ct);
        }

        return added;
    }

    // ---- export ------------------------------------------------------------------------------------------------------

    /// <summary>The checksum of a comparison this person may read, also when the content no longer matches it.</summary>
    public async Task<string?> ShaAsync(Guid comparisonId, CancellationToken ct) => (await ReadableAsync(comparisonId, ct))?.Sha256;

    /// <summary>The stored comparison in another form. Null after a failed integrity check, which is audited.</summary>
    public async Task<PlanFile?> ExportAsync(Guid comparisonId, string format, string language, CancellationToken ct)
    {
        var row = await db.PatchComparisons.AsNoTracking().SingleAsync(c => c.Id == comparisonId, ct);
        var document = Read(row);
        audit.Add("patch_comparison.exported", Tenant, document is null ? AuditOutcome.Failed : AuditOutcome.Succeeded, "patch_comparison", comparisonId.ToString(), new { format, language, row.Sha256 });
        await db.SaveChangesAsync(ct);
        return document is null ? null : PatchExports.File(document, row, format, new ReportWords(language));
    }

    // ---- numbers -----------------------------------------------------------------------------------------------------

    /// <summary>Estimates and capacity as people wrote them, checked. An empty field is unknown; nothing is filled in.</summary>
    private sealed record Numbers(IReadOnlyDictionary<EffortKey, EffortRange> Estimates, IReadOnlyDictionary<EffortTeam, decimal> WeeklyHours)
    {
        private const decimal MaxHours = 1_000_000;

        public static Numbers Read(PatchRequest request, HashSet<string> channels, Dictionary<string, string> errors)
        {
            var estimates = new Dictionary<EffortKey, EffortRange>();
            void Estimate(EffortKey key, EstimateInput? e, string at)
            {
                if (e is null || (e.From is null && e.To is null))
                {
                    return;
                }

                var (from, to) = (e.From ?? e.To!.Value, e.To ?? e.From!.Value);
                if (from < 0 || to < from || to > MaxHours)
                {
                    errors[at] = "Hours from 0 up, the first number not above the second.";
                }
                else if (Text(e.Source) is not { Length: <= 200 } source)
                {
                    errors[$"{at}.source"] = "Say where the estimate comes from, in at most 200 characters.";
                }
                else
                {
                    estimates[key] = new(from, to, source, e.Date);
                }
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (b, i) in (request.Branches ?? []).Select((b, i) => (b, i)))
            {
                var at = $"branches[{i}]";
                if (b?.Name is not { } name || !channels.Contains(name) || !seen.Add(name))
                {
                    errors[$"{at}.name"] = "A channel of the release lifecycle, each once.";
                    continue;
                }

                if (b.FixNote is { Length: > 1000 })
                {
                    errors[$"{at}.fixNote"] = "At most 1000 characters.";
                }

                if (b.MaintenanceMonths is < 0 or > 240)
                {
                    errors[$"{at}.maintenanceMonths"] = "Between 0 and 240 months.";
                }

                Estimate(new(EffortItem.Development, name), b.Development, $"{at}.development");
                Estimate(new(EffortItem.Testing, name), b.Testing, $"{at}.testing");
                Estimate(new(EffortItem.Release, name), b.Release, $"{at}.release");
                Estimate(new(EffortItem.Maintenance, name), b.Maintenance, $"{at}.maintenance");
            }

            Estimate(new(EffortItem.RolloutDirect), request.Costs?.RolloutDirect, "costs.rolloutDirect");
            Estimate(new(EffortItem.RolloutViaIntermediate), request.Costs?.RolloutViaIntermediate, "costs.rolloutViaIntermediate");
            Estimate(new(EffortItem.RolloutWithEnvironment), request.Costs?.RolloutWithEnvironment, "costs.rolloutWithEnvironment");
            Estimate(new(EffortItem.CustomerService), request.Costs?.CustomerService, "costs.customerService");
            var hours = new Dictionary<EffortTeam, decimal>();
            void Capacity(EffortTeam team, decimal? value, string at)
            {
                if (value is <= 0 or > 100_000)
                {
                    errors[at] = "Hours a week above 0. Leave it empty when it is not known.";
                }
                else if (value is { } known)
                {
                    hours[team] = known;
                }
            }

            Capacity(EffortTeam.Development, request.Capacity?.Development, "capacity.development");
            Capacity(EffortTeam.Testing, request.Capacity?.Testing, "capacity.testing");
            Capacity(EffortTeam.Rollout, request.Capacity?.Rollout, "capacity.rollout");
            Capacity(EffortTeam.Service, request.Capacity?.Service, "capacity.service");
            if (request.UndecidedLimitPercent is < 0 or > 100)
            {
                errors["undecidedLimitPercent"] = "Between 0 and 100.";
            }

            if (request.Title is { Length: > PatchComparison.MaxTitleLength })
            {
                errors["title"] = "At most 200 characters.";
            }

            return new(estimates, hours);
        }
    }
}
