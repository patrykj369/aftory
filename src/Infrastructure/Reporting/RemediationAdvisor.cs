// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Campaigns;
using Aftory.Domain.Findings;
using Aftory.Domain.Planning;
using Aftory.Domain.Reporting;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Advisories;
using Aftory.Infrastructure.Campaigns;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Planning;
using Aftory.Infrastructure.Questions;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Reporting;

/// <summary>One proposed step with the first records it concerns; <see cref="Total"/> says how many there are.</summary>
public sealed record AdviceStep(string Action, IReadOnlyList<string> Reasons, int? Count, string? Unit, IReadOnlyList<DataRecord> Records, int Total);

/// <summary>
/// What the rules propose for one vulnerability, in a product or a campaign: the counts behind it, the steps in order and
/// what the advice does not cover. Affected, undecided and settled always add up to the installations in scope.
/// </summary>
public sealed record RemediationAdvice(IReadOnlyList<DataRecord> Scope, int InScope, int Affected, int Undecided, int Settled, IReadOnlyList<AdviceStep> Steps,
    IReadOnlyList<DataLimit> Limits, string Algorithm, int? PolicyRevision, DateTimeOffset AsOf);

/// <summary>
/// The Remediation Advisor's rules side (PSCP-098, FR-100, docs/76 §4): reads the exposure, assessments, advisories and,
/// for a campaign, its scope, plan, tasks, contacts and exceptions under the caller's tenant scope, and proposes steps by
/// <see cref="RemediationRules"/>. It writes nothing and starts nothing; the planner, assessments and closing a campaign
/// stay independent of it. The same with AI off.
/// </summary>
public sealed class RemediationAdvisor(AftoryDbContext db, Exposure exposure, CampaignClosure closure, PlanService plans, JoinedVulnerabilities joined,
    IClock clock)
{
    public const int MaxInstallations = 2000;
    public const int MaxRecords = 5;

    public async Task<RemediationAdvice?> ForCampaignAsync(Guid campaignId, CancellationToken ct)
    {
        if (await closure.CheckAsync(campaignId, ct) is not { } now)
        {
            return null;
        }

        var (view, check, exceptions) = now;
        var c = view.Campaign;
        var plan = await db.CampaignPlans.AsNoTracking().Where(p => p.CampaignId == campaignId && p.Status == PlanStatus.Ready)
            .OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id).FirstOrDefaultAsync(ct);
        var contacted = (await db.CampaignCommunications.AsNoTracking().Where(m => m.CampaignId == campaignId).Select(m => m.InstallationId).Distinct()
            .ToListAsync(ct)).ToHashSet();
        var at = clock.UtcNow;
        var overdue = view.Tasks.Where(t => t.Status is CampaignTaskStatus.Open or CampaignTaskStatus.InProgress && t.DueAt < at).ToList();
        var ending = exceptions.Where(e => e.InForceAt(at) && e.ExpiresAt <= at.AddDays(RemediationRules.ExceptionNoticeDays)).ToList();
        var names = view.Exposure.ToDictionary(e => e.Installation.Installation.Id, e => e.Installation.Installation.ExternalId);
        var closed = CampaignClosure.IsClosed(c.Status);
        var campaign = Record("campaign", c.Id, c.Title);
        var steps = new Dictionary<string, IReadOnlyList<DataRecord>>
        {
            [RemediationActions.DecideNewInstallations] = [.. view.NewInstallations.Select(Named)],
            [RemediationActions.ContactCustomers] = [.. view.Exposure.Where(e => Affected(e) && !contacted.Contains(Id(e))).Select(Named)],
            [RemediationActions.ReviewExceptions] = [.. ending.Where(e => names.ContainsKey(e.InstallationId)).Select(e => Record("installation", e.InstallationId, names[e.InstallationId]))],
            [RemediationActions.ComputePlan] = [campaign],
            [RemediationActions.FinishOverdueTasks] = [campaign],
            [RemediationActions.ReviewClosure] = [campaign],
        };
        var situation = new RemediationSituation
        {
            InCampaign = true,
            CampaignClosed = closed,
            NewInstallations = view.NewInstallations.Count,
            FixedReleaseKnown = view.TargetRelease is not null,
            PlanReady = plan is not null,
            PlanOutOfDate = plan is not null && await plans.IsStaleAsync(plan, ct) == true,
            TasksOverdue = overdue.Count,
            NotContacted = steps[RemediationActions.ContactCustomers].Count,
            ExceptionsEnding = ending.Count,
            ClosureHolds = check.Holds,
        };
        return await BuildAsync(situation, view.Subject, view.Exposure, [c.ProductId],
            [campaign, Record("product", c.ProductId, view.ProductName), About(view.Subject)], steps, [], ct);
    }

    /// <summary>For one vulnerability, over every installation or those of one product; null when either is not this organisation's.</summary>
    public async Task<RemediationAdvice?> ForVulnerabilityAsync(string identifier, Guid? productId, CancellationToken ct)
    {
        var vulnerability = await db.Vulnerabilities.AsNoTracking().SingleOrDefaultAsync(v => v.Identifier == identifier, ct);
        if (vulnerability is null)
        {
            return null;
        }

        var scope = new List<DataRecord> { Vulnerable(vulnerability.Identifier) };
        if (productId is { } p)
        {
            if (await db.Products.AsNoTracking().Where(x => x.Id == p).Select(x => x.Name).SingleOrDefaultAsync(ct) is not { } name)
            {
                return null;
            }

            scope.Insert(0, Record("product", p, name));
        }

        var limits = new List<DataLimit>();
        var ids = await exposure.InstallationsInScopeAsync(productId, null, MaxInstallations + 1, ct);
        if (ids.Count > MaxInstallations)
        {
            ids = [.. ids.Take(MaxInstallations)];
            limits.Add(new(DataLimits.ScopeTruncated, MaxInstallations));
        }

        // Without a product only the products someone assessed or a scanner reported count: the rest of the fleet has no
        // stake in this vulnerability, and "undecided" for all of it would say nothing.
        var same = (await joined.GroupAsync(vulnerability.Id, ct)).Ids;
        var concerned = await db.Releases.AsNoTracking()
            .Where(r => (productId == null || r.ProductId == productId)
                && (db.Assessments.Any(a => a.ReleaseId == r.Id && same.Contains(a.VulnerabilityId))
                    || db.Findings.Any(f => f.ReleaseId == r.Id && same.Contains(f.VulnerabilityId))))
            .Select(r => r.ProductId).Distinct().ToListAsync(ct);
        var units = (await exposure.EvaluateAsync(vulnerability.Id, ids, ct))
            .Where(e => productId is not null || concerned.Contains(e.Installation.Installation.ProductId)).ToList();
        var affectedProducts = units.Where(Affected).Select(e => e.Installation.Installation.ProductId).Distinct().ToList();
        var running = await db.Campaigns.AsNoTracking()
            .Where(x => x.VulnerabilityId != null && same.Contains(x.VulnerabilityId.Value) && affectedProducts.Contains(x.ProductId)
                && x.Status != CampaignStatus.VerifiedClosed && x.Status != CampaignStatus.ClosedWithExceptions && x.Status != CampaignStatus.ClosedWithoutScope)
            .Select(x => x.ProductId).ToListAsync(ct);
        var without = units.Where(e => affectedProducts.Contains(e.Installation.Installation.ProductId) && !running.Contains(e.Installation.Installation.ProductId))
            .Select(e => Record("product", e.Installation.Installation.ProductId, e.Installation.ProductName)).Distinct().ToList();
        return await BuildAsync(new RemediationSituation { ProductsWithoutCampaign = without.Count },
            new CampaignSubject(SubjectKind.Vulnerability, vulnerability.Id, vulnerability.Identifier, null), units,
            productId is { } one ? [one] : concerned, scope, new Dictionary<string, IReadOnlyList<DataRecord>> { [RemediationActions.OpenCampaign] = without }, limits, ct);
    }

    private async Task<RemediationAdvice> BuildAsync(RemediationSituation situation, CampaignSubject subject, IReadOnlyList<InstallationExposure> units,
        IReadOnlyList<Guid> productIds, IReadOnlyList<DataRecord> scope, Dictionary<string, IReadOnlyList<DataRecord>> records, List<DataLimit> limits,
        CancellationToken ct)
    {
        var affected = units.Where(Affected).ToList();
        var settled = units.Count(e => e.Result.State is InstallationState.Fixed or InstallationState.NotAffected or InstallationState.OutOfScope);
        List<InstallationExposure> Needing(params string[] resolutions) => [.. units.Where(e => e.Result.Gaps.Any(g => resolutions.Contains(g.Resolution)))];
        var restart = Needing(GapResolutions.RestartAndMeasure);
        var measure = Needing(GapResolutions.MeasureRuntime).Except(restart).ToList();
        var release = Needing(GapResolutions.RegisterOrIdentifyRelease);
        var topology = Needing(GapResolutions.ConfirmTopology);

        // Releases to assess: the ones seen running, and the ones a scanner reported, in the products in scope.
        var seen = units.SelectMany(e => e.Nodes).Select(n => n.Evidence.Result.ReleaseId).OfType<Guid>().ToHashSet();
        // A known issue has no scanner, no advisory and no reporting duty: those questions are asked about a vulnerability only.
        IReadOnlyList<Guid> same = subject.Kind == SubjectKind.Vulnerability ? (await joined.GroupAsync(subject.Id, ct)).Ids : [];
        var reported = await db.Findings.AsNoTracking().Where(f => same.Contains(f.VulnerabilityId)).Select(f => f.ReleaseId).Distinct().ToListAsync(ct);
        seen.UnionWith(reported);
        var assessed = subject.Kind == SubjectKind.Vulnerability ? await joined.AssessmentsAsync(subject.Id, null, ct)
            : await exposure.DecidedAsync(subject.Subject, await db.Releases.Where(r => productIds.Contains(r.ProductId)).Select(r => r.Id).ToListAsync(ct), ct);
        seen.UnionWith(assessed.Keys);
        var releases = await db.Releases.AsNoTracking().Where(r => seen.Contains(r.Id) && productIds.Contains(r.ProductId))
            .OrderBy(r => r.ExternalId).Select(r => new { r.Id, r.ExternalId }).ToListAsync(ct);
        var notAssessed = releases.Where(r => !assessed.ContainsKey(r.Id)).ToList();
        var toReview = releases.Where(r => assessed.TryGetValue(r.Id, out var a) && !a.Decided).ToList();
        var fixedKnown = releases.Any(r => assessed.TryGetValue(r.Id, out var a) && a.Outcome == AssessmentOutcome.Fixed);

        // What the public sources say about it, by identifier or alias.
        var identifiers = await db.Vulnerabilities.AsNoTracking().Where(v => same.Contains(v.Id)).Select(v => v.Identifier).ToListAsync(ct);
        var advisories = await db.Advisories.AsNoTracking().Where(a => identifiers.Contains(a.Identifier) || a.Aliases.Any(x => identifiers.Contains(x)))
            .Select(a => new { a.Id, a.WithdrawnAt }).Take(20).ToListAsync(ct);
        var live = advisories.Where(a => a.WithdrawnAt is null).Select(a => a.Id).ToList();
        var ranges = live.Count == 0 ? []
            : await db.AdvisoryPackages.AsNoTracking().Where(p => live.Contains(p.AdvisoryId)).OrderBy(p => p.AdvisoryId).ThenBy(p => p.Ordinal)
                .Select(p => p.Ranges).Take(1000).ToListAsync(ct);
        var names = await db.Findings.AsNoTracking().Where(f => same.Contains(f.VulnerabilityId)).Select(f => f.Aliases).Take(200).ToListAsync(ct);
        var cves = names.SelectMany(a => a).Concat(identifiers).Where(a => a.StartsWith("CVE-", StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.Ordinal).ToList();

        situation = situation with
        {
            Affected = affected.Count,
            Undecided = units.Count - affected.Count - settled,
            AdvisoryApplies = subject.Kind == SubjectKind.Vulnerability,
            AdvisoryKnown = advisories.Count > 0,
            AdvisoryWithdrawn = advisories.Count > 0 && live.Count == 0,
            FixInSource = ranges.Any(r => OsvRecords.ReadRanges(r).Any(x => x.Events.Any(e => e.Kind == "fixed" && e.Version.Length > 0))),
            ReleasesNotAssessed = notAssessed.Count,
            ReleasesToReview = toReview.Count,
            FixedReleaseKnown = situation.FixedReleaseKnown || fixedKnown,
            NeedMeasurement = measure.Count,
            NeedRestart = restart.Count,
            NeedRelease = release.Count,
            NeedTopology = topology.Count,
            KnownExploited = await db.KevEntries.AsNoTracking().AnyAsync(k => cves.Contains(k.Cve), ct),
            ReportingCaseExists = await db.CraCases.AsNoTracking().AnyAsync(x => x.VulnerabilityId != null && same.Contains(x.VulnerabilityId.Value), ct),
        };
        records[RemediationActions.AssessReleases] = [.. notAssessed.Concat(toReview).Select(r => Record("release", r.Id, r.ExternalId))];
        records[RemediationActions.UpdateInstallations] = [.. affected.Select(Named)];
        records[RemediationActions.FindFixedRelease] = [.. scope.Where(r => r.Kind == "product")];
        records[RemediationActions.CollectRuntimeEvidence] = [.. measure.Concat(restart).Select(Named)];
        records[RemediationActions.IdentifyRelease] = [.. release.Select(Named)];
        records[RemediationActions.ConfirmTopology] = [.. topology.Select(Named)];
        records[RemediationActions.CheckAdvisory] = [About(subject)];
        records[RemediationActions.CheckReporting] = [About(subject)];

        var steps = RemediationRules.Propose(situation).Select(s =>
        {
            var own = records.GetValueOrDefault(s.Action) ?? [];
            return new AdviceStep(s.Action, s.Reasons, s.Count, s.Unit, [.. own.Take(MaxRecords)], own.Count);
        }).ToList();
        return new(scope, units.Count, situation.Affected, situation.Undecided, settled, steps, limits, RemediationRules.Algorithm,
            units.Count > 0 ? units[0].PolicyRevision : null, units.Count > 0 ? units[0].EvaluatedAt : clock.UtcNow);
    }

    private static bool Affected(InstallationExposure e) => e.Result.State == InstallationState.Affected;

    private static Guid Id(InstallationExposure e) => e.Installation.Installation.Id;

    private static DataRecord Named(InstallationExposure e) => Record("installation", Id(e), e.Installation.Installation.ExternalId);

    private static DataRecord Record(string kind, Guid id, string name) => new(kind, id.ToString(), name);

    private static DataRecord About(CampaignSubject subject) =>
        subject.Kind == SubjectKind.Vulnerability ? Vulnerable(subject.Identifier) : Record("known_issue", subject.Id, subject.Identifier);

    private static DataRecord Vulnerable(string identifier) => new("vulnerability", identifier, identifier);
}
