// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Text.Json;
using Aftory.Domain.Evidence;
using Aftory.Domain.Findings;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Products;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Campaigns;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Questions;

/// <summary>
/// Answers the questions of the catalogue from the organisation's own records (PSCP-097, FR-097–098, docs/75). It reads
/// through the services the screens use (exposure, fleet, campaign closure, stored reports) inside the caller's tenant
/// scope, writes nothing, and never takes SQL, a filter expression or free text. A unit without a decided state is
/// counted as undecided and shown first after the matches, never dropped (docs/05). Works the same with AI off.
/// </summary>
public sealed class DataQuestions(AftoryDbContext db, Exposure exposure, FleetEvaluator fleet, NodeEvaluator nodes, CampaignClosure closure,
    JoinedVulnerabilities joined, IClock clock)
{
    public const int MaxInstallations = 2000;
    public const int MaxVulnerabilities = 20;
    public const int MaxReleases = 500;
    public const int MaxFindings = 5000;

    /// <summary>Rows returned at most; <see cref="DataAnswer.TotalRows"/> says how many there are.</summary>
    public const int MaxRows = 100;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web);

    /// <summary>The fields each question needs and may take. A field outside both is refused, not ignored.</summary>
    private static readonly Dictionary<string, (string[] Needs, string[] Takes)> Fields = new(StringComparer.Ordinal)
    {
        [DataQuestionKeys.AffectedCustomers] = ([], ["productId", "customerId", "vulnerabilityId"]),
        [DataQuestionKeys.InstallationState] = (["installationId", "vulnerabilityId"], []),
        [DataQuestionKeys.StaleEvidence] = ([], ["productId", "customerId", "installationId"]),
        [DataQuestionKeys.FleetBacklog] = ([], ["productId", "customerId"]),
        [DataQuestionKeys.ReleaseAssessments] = (["productId", "vulnerabilityId"], []),
        [DataQuestionKeys.CampaignBlockers] = (["campaignId"], []),
        [DataQuestionKeys.ReportReview] = (["reportKind", "reportId"], []),
    };

    /// <summary>The first problem with a question and its scope, or null when it can be asked.</summary>
    public static (string Field, string Message)? Problem(string? question, DataQuestionScope scope)
    {
        if (question is null || !Fields.TryGetValue(question, out var fields))
        {
            return ("question", "Not a question Aftory answers.");
        }

        var given = new Dictionary<string, bool>
        {
            ["productId"] = scope.ProductId is not null,
            ["customerId"] = scope.CustomerId is not null,
            ["installationId"] = scope.InstallationId is not null,
            ["vulnerabilityId"] = scope.VulnerabilityId is not null,
            ["campaignId"] = scope.CampaignId is not null,
            ["reportKind"] = scope.ReportKind is not null,
            ["reportId"] = scope.ReportId is not null,
        };
        foreach (var name in fields.Needs)
        {
            if (!given[name])
            {
                return (name, "This question needs it.");
            }
        }

        foreach (var (name, present) in given)
        {
            if (present && !fields.Needs.Contains(name) && !fields.Takes.Contains(name))
            {
                return (name, "This question does not take it.");
            }
        }

        if (scope.VulnerabilityId is { Length: 0 or > 100 })
        {
            return ("vulnerabilityId", "1 to 100 characters.");
        }

        return scope.ReportKind is not null && !DataReportKinds.All.Contains(scope.ReportKind) ? ("reportKind", "Not a report Aftory reads.") : null;
    }

    public async Task<DataQuestionResult> AnswerAsync(string? question, DataQuestionScope scope, CancellationToken ct)
    {
        if (Problem(question, scope) is { } problem)
        {
            return DataQuestionResult.Invalid(problem.Field, problem.Message);
        }

        // Every record named must be the organisation's own; another organisation's looks the same as one that never was.
        var named = new List<DataRecord>();
        if (scope.ProductId is { } productId)
        {
            if (await db.Products.AsNoTracking().Where(p => p.Id == productId).Select(p => p.Name).SingleOrDefaultAsync(ct) is not { } name)
            {
                return DataQuestionResult.Missing;
            }

            named.Add(Record("product", productId, name));
        }

        if (scope.CustomerId is { } customerId)
        {
            if (await db.Customers.AsNoTracking().Where(c => c.Id == customerId).Select(c => c.Name).SingleOrDefaultAsync(ct) is not { } name)
            {
                return DataQuestionResult.Missing;
            }

            named.Add(Record("customer", customerId, name));
        }

        if (scope.InstallationId is { } installationId)
        {
            if (await db.Installations.AsNoTracking().Where(i => i.Id == installationId).Select(i => i.ExternalId).SingleOrDefaultAsync(ct) is not { } name)
            {
                return DataQuestionResult.Missing;
            }

            named.Add(Record("installation", installationId, name));
        }

        Vulnerability? vulnerability = null;
        if (scope.VulnerabilityId is { } identifier)
        {
            vulnerability = await db.Vulnerabilities.AsNoTracking().SingleOrDefaultAsync(v => v.Identifier == identifier, ct);
            if (vulnerability is null)
            {
                return DataQuestionResult.Missing;
            }

            named.Add(Vulnerable(vulnerability.Identifier));
        }

        return question switch
        {
            DataQuestionKeys.AffectedCustomers => new(await AffectedAsync(scope, vulnerability, named, ct)),
            DataQuestionKeys.InstallationState => new(await InstallationAsync(scope.InstallationId!.Value, vulnerability!, named, ct)),
            DataQuestionKeys.StaleEvidence => new(await StaleAsync(scope, named, ct)),
            DataQuestionKeys.FleetBacklog => new(await BacklogAsync(scope, named, ct)),
            DataQuestionKeys.ReleaseAssessments => new(await ReleasesAsync(scope.ProductId!.Value, vulnerability!, named, ct)),
            DataQuestionKeys.CampaignBlockers => await CampaignAsync(scope.CampaignId!.Value, ct) is { } a ? new(a) : DataQuestionResult.Missing,
            _ => await ReportAsync(scope.ReportKind!, scope.ReportId!.Value, ct) is { } a ? new(a) : DataQuestionResult.Missing,
        };
    }

    // ---------------------------------------------------------------- which customers run an affected release

    private async Task<DataAnswer> AffectedAsync(DataQuestionScope scope, Vulnerability? vulnerability, List<DataRecord> named, CancellationToken ct)
    {
        var limits = new List<DataLimit>();
        var ids = await exposure.InstallationsInScopeAsync(scope.ProductId, scope.CustomerId, MaxInstallations + 1, ct);
        if (ids.Count > MaxInstallations)
        {
            ids = [.. ids.Take(MaxInstallations)];
            limits.Add(new(DataLimits.ScopeTruncated, MaxInstallations));
        }

        // Without a vulnerability: every one a person assessed as affecting a release of the products in scope.
        var vulnerabilities = new Dictionary<Guid, string>();
        if (vulnerability is not null)
        {
            vulnerabilities[vulnerability.Id] = vulnerability.Identifier;
        }
        else
        {
            // Identifiers a person joined count once, under the primary one.
            var candidates = await db.Assessments.AsNoTracking()
                .Where(a => a.Status == AssessmentStatus.Approved && a.Outcome == AssessmentOutcome.Affected
                    && db.Releases.Any(r => r.Id == a.ReleaseId && (scope.ProductId == null || r.ProductId == scope.ProductId)
                        && db.Installations.Any(i => i.ProductId == r.ProductId && (scope.CustomerId == null || i.CustomerId == scope.CustomerId))))
                .Select(a => a.VulnerabilityId).Distinct().ToListAsync(ct);
            var primaries = (await joined.GroupsAsync(candidates, ct)).Values.Select(g => g.PrimaryId).Distinct().ToList();
            var affected = await db.Vulnerabilities.AsNoTracking().Where(v => primaries.Contains(v.Id))
                .Select(v => new { v.Id, v.Identifier }).OrderByDescending(v => v.Identifier).ToListAsync(ct);
            if (affected.Count > MaxVulnerabilities)
            {
                limits.Add(new(DataLimits.VulnerabilitiesTruncated, affected.Count - MaxVulnerabilities));
            }

            vulnerabilities = affected.Take(MaxVulnerabilities).ToDictionary(v => v.Id, v => v.Identifier);
        }

        if (vulnerabilities.Count == 0 || ids.Count == 0)
        {
            if (vulnerabilities.Count == 0)
            {
                limits.Add(new(DataLimits.NoAffectedAssessment));
            }

            return NoData(DataQuestionKeys.AffectedCustomers, "installations", named, limits, InstallationAggregator.Algorithm);
        }

        var evaluated = await exposure.EvaluateAsync(vulnerabilities.Keys, ids, ct);
        var running = evaluated.Values.First().SelectMany(e => e.Nodes).Select(n => n.Evidence.Result.ReleaseId).OfType<Guid>().Distinct().ToList();
        var productIds = evaluated.Values.First().Select(e => e.Installation.Installation.ProductId).Distinct().ToList();
        var labels = await LabelsAsync(running, ct);
        var vulnerabilityIds = vulnerabilities.Keys.ToList();
        // A release a person assessed as fixed is named as the way out; it says nothing about what runs anywhere.
        var candidateReleases = await db.Releases.AsNoTracking().Where(r => productIds.Contains(r.ProductId))
            .Select(r => new { r.Id, r.ProductId, r.ExternalId, r.VersionLabel, r.RegisteredAt }).ToDictionaryAsync(r => r.Id, ct);
        var fixes = (await joined.AssessmentsAsync(vulnerabilityIds, null, ct))
            .Where(a => a.Value.Outcome == AssessmentOutcome.Fixed && candidateReleases.ContainsKey(a.Key.ReleaseId))
            .Select(a => (a.Key.VulnerabilityId, Release: candidateReleases[a.Key.ReleaseId]))
            .GroupBy(x => (x.VulnerabilityId, x.Release.ProductId)).ToDictionary(g => g.Key, g => g.Select(x => x.Release).OrderByDescending(r => r.RegisteredAt).First());

        // Reported by a scanner for a release that runs somewhere, but no person has assessed it yet: outside this answer.
        if (vulnerability is null)
        {
            var reported = await db.Findings.AsNoTracking().Where(f => running.Contains(f.ReleaseId) && f.NotReportedSince == null)
                .Select(f => new { f.VulnerabilityId, f.ReleaseId }).Distinct().ToListAsync(ct);
            var groups = await joined.GroupsAsync([.. reported.Select(f => f.VulnerabilityId)], ct);
            var decided = await joined.AssessmentsAsync([.. groups.Keys], running, ct);
            var open = reported.Where(f => decided.GetValueOrDefault((f.VulnerabilityId, f.ReleaseId))?.Outcome is null)
                .Select(f => groups[f.VulnerabilityId].PrimaryId).Distinct().Count();
            if (open > 0)
            {
                limits.Add(new(DataLimits.UnassessedVulnerabilities, open));
            }
        }

        var rows = new List<DataRow>();
        int found = 0, undecided = 0, clear = 0;
        var customers = new HashSet<Guid>();
        var breakdown = new Dictionary<string, int>();
        foreach (var unit in evaluated.SelectMany(e => e.Value.Select(x => (Vulnerability: e.Key, Exposure: x)))
            .GroupBy(x => x.Exposure.Installation.Installation.Id)
            .OrderBy(g => g.First().Exposure.Installation.CustomerName, StringComparer.Ordinal)
            .ThenBy(g => g.First().Exposure.Installation.Installation.ExternalId, StringComparer.Ordinal))
        {
            var open = unit.Where(x => x.Exposure.Result.State is not (InstallationState.Fixed or InstallationState.NotAffected)).ToList();
            var affected = open.Where(x => x.Exposure.Result.State == InstallationState.Affected).ToList();
            var worst = (affected.Count > 0 ? affected : open.Count > 0 ? open : unit.ToList())
                .OrderBy(x => Array.IndexOf(ImpactView.Order, x.Exposure.Result.State)).First().Exposure.Result.State;
            Count(breakdown, W(worst));
            if (affected.Count > 0)
            {
                found++;
                customers.Add(affected[0].Exposure.Installation.Installation.CustomerId);
                rows.AddRange(affected.OrderBy(x => vulnerabilities[x.Vulnerability], StringComparer.Ordinal).Select(x => Row(x.Exposure, x.Vulnerability, DataStandings.Found)));
            }
            else if (open.Count > 0)
            {
                undecided++;
                var worstOpen = open.OrderBy(x => Array.IndexOf(ImpactView.Order, x.Exposure.Result.State)).First();
                rows.Add(Row(worstOpen.Exposure, worstOpen.Vulnerability, DataStandings.Undecided));
            }
            else
            {
                clear++;
            }
        }

        DataRow Row(InstallationExposure e, Guid vulnerabilityId, string standing)
        {
            var i = e.Installation;
            var affectedNodes = e.Nodes.Where(n => n.Verdict.State == OperationalState.Affected).ToList();
            var fix = fixes.GetValueOrDefault((vulnerabilityId, i.Installation.ProductId));
            return new(DataRefs.For("exposure", i.Installation.Id.ToString("N"), vulnerabilityId.ToString("N")), standing,
                [Record("installation", i.Installation.Id, i.Installation.ExternalId), Record("customer", i.Installation.CustomerId, i.CustomerName),
                    Vulnerable(vulnerabilities[vulnerabilityId])],
                new Dictionary<string, string?>
                {
                    ["customer"] = i.CustomerName,
                    ["installation"] = i.Installation.ExternalId,
                    ["product"] = i.ProductName,
                    ["environment"] = W(i.Installation.Environment),
                    ["vulnerability"] = vulnerabilities[vulnerabilityId],
                    ["state"] = W(e.Result.State),
                    ["reason"] = e.Result.Reason,
                    ["release"] = Join(affectedNodes.Select(n => n.Evidence.Result.ReleaseId).OfType<Guid>().Distinct().Select(r => labels.GetValueOrDefault(r))),
                    ["fixedRelease"] = fix is null ? null : $"{fix.ExternalId} ({fix.VersionLabel})",
                });
        }

        var first = evaluated.Values.First()[0];
        return Build(DataQuestionKeys.AffectedCustomers, "installations", found, undecided, clear, breakdown, named,
            new Dictionary<string, string?> { ["customersFound"] = N(customers.Count), ["vulnerabilities"] = N(vulnerabilities.Count) }, rows, limits,
            InstallationAggregator.Algorithm, first.PolicyRevision, first.EvaluatedAt);
    }

    // ---------------------------------------------------------------- why is this installation in this state

    private async Task<DataAnswer> InstallationAsync(Guid installationId, Vulnerability vulnerability, List<DataRecord> named, CancellationToken ct)
    {
        var e = (await exposure.EvaluateAsync(vulnerability.Id, [installationId], ct))[0];
        var labels = await LabelsAsync(e.Nodes.Select(n => n.Evidence.Result.ReleaseId).OfType<Guid>(), ct);
        var gaps = e.Result.Gaps.ToLookup(g => g.NodeId);
        var rows = new List<DataRow>();
        int found = 0, undecided = 0, clear = 0;
        var breakdown = new Dictionary<string, int>();
        foreach (var n in e.Nodes.Where(n => n.Verdict.State != OperationalState.OutOfScope))
        {
            var standing = n.Verdict.State switch
            {
                OperationalState.Affected => DataStandings.Found,
                OperationalState.Fixed or OperationalState.NotAffected => DataStandings.Clear,
                _ => DataStandings.Undecided,
            };
            found += standing == DataStandings.Found ? 1 : 0;
            undecided += standing == DataStandings.Undecided ? 1 : 0;
            clear += standing == DataStandings.Clear ? 1 : 0;
            Count(breakdown, W(n.Verdict.State));
            var gap = gaps[n.NodeId].FirstOrDefault(g => g.Reason != GapReasons.TopologyIncomplete);
            var records = new List<DataRecord> { Record("installation", installationId, e.Installation.Installation.ExternalId) };
            if (n.Evidence.Result.Inputs.Count > 0)
            {
                records.Add(Record("evidence", n.Evidence.Result.Inputs[0], n.ExternalId));
            }

            rows.Add(new(DataRefs.For("node", n.NodeId.ToString("N"), vulnerability.Id.ToString("N")), standing, records, new Dictionary<string, string?>
            {
                ["node"] = n.ExternalId,
                ["state"] = W(n.Verdict.State),
                ["reason"] = n.Verdict.Reason,
                ["evidence"] = W(n.Evidence.Result.State),
                ["release"] = n.Evidence.Result.ReleaseId is { } r ? labels.GetValueOrDefault(r) : null,
                ["validUntil"] = Time(n.Evidence.Result.ValidUntil),
                ["resolution"] = gap?.Resolution,
            }));
        }

        // An unconfirmed node list blocks a confirmed state even when every known node is decided (FR-022).
        foreach (var gap in e.Result.Gaps.Where(g => g.NodeId is null || g.Reason == GapReasons.TopologyIncomplete))
        {
            rows.Add(new(DataRefs.For("gap", gap.Id.ToString("N")), DataStandings.Undecided,
                [Record("installation", installationId, e.Installation.Installation.ExternalId)], new Dictionary<string, string?>
                {
                    ["node"] = e.Nodes.FirstOrDefault(n => n.NodeId == gap.NodeId)?.ExternalId,
                    ["reason"] = gap.Reason,
                    ["resolution"] = gap.Resolution,
                }));
        }

        var facts = new Dictionary<string, string?>
        {
            ["state"] = W(e.Result.State),
            ["reason"] = e.Result.Reason,
            ["topology"] = W(e.Installation.Topology.State),
            ["customer"] = e.Installation.CustomerName,
            ["product"] = e.Installation.ProductName,
        };
        var answer = Build(DataQuestionKeys.InstallationState, "nodes", found, undecided, clear, breakdown, named, facts, rows, [],
            InstallationAggregator.Algorithm, e.PolicyRevision, e.EvaluatedAt);
        // The installation's own state decides: with every known node settled it can still be partial or unknown.
        return answer.Outcome is DataOutcomes.None or DataOutcomes.NoData
            && e.Result.State is not (InstallationState.Fixed or InstallationState.NotAffected or InstallationState.OutOfScope)
            ? answer with { Outcome = DataOutcomes.Undecided }
            : answer;
    }

    // ---------------------------------------------------------------- which evidence is out of date

    private async Task<DataAnswer> StaleAsync(DataQuestionScope scope, List<DataRecord> named, CancellationToken ct)
    {
        var limits = new List<DataLimit>();
        var installations = await db.Installations.AsNoTracking()
            .Where(i => i.Status != UnitStatus.Decommissioned && (scope.ProductId == null || i.ProductId == scope.ProductId)
                && (scope.CustomerId == null || i.CustomerId == scope.CustomerId) && (scope.InstallationId == null || i.Id == scope.InstallationId))
            .OrderBy(i => i.ExternalId).ThenBy(i => i.Id)
            .Join(db.Customers, i => i.CustomerId, c => c.Id, (i, c) => new { i.Id, i.ExternalId, i.CustomerId, Customer = c.Name })
            .Take(MaxInstallations + 1).ToListAsync(ct);
        if (installations.Count > MaxInstallations)
        {
            installations.RemoveAt(MaxInstallations);
            limits.Add(new(DataLimits.ScopeTruncated, MaxInstallations));
        }

        var byId = installations.ToDictionary(i => i.Id);
        var ids = byId.Keys.ToList();
        var inScope = await db.Nodes.AsNoTracking().Where(n => ids.Contains(n.InstallationId) && n.Status != UnitStatus.Decommissioned)
            .Select(n => new { n.Id, n.InstallationId, n.ExternalId }).ToListAsync(ct);
        var current = new Dictionary<Guid, NodeEvidence>();
        foreach (var chunk in inScope.Select(n => n.Id).Chunk(1000))
        {
            foreach (var (id, evidence) in await nodes.CurrentAsync(chunk, ct))
            {
                current[id] = evidence;
            }
        }

        if (current.Count == 0)
        {
            return NoData(DataQuestionKeys.StaleEvidence, "nodes", named, limits, NodeEngine.Algorithm);
        }

        var open = inScope.Where(n => current[n.Id].Result.State != NodeEvidenceState.VerifiedObservation).ToList();
        var inputIds = open.Select(n => current[n.Id].Result.Inputs).Where(i => i.Count > 0).Select(i => i[0]).ToList();
        var observedAt = await db.Observations.AsNoTracking().Where(o => inputIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.ObservedAt, ct);
        int found = 0, undecided = 0;
        var rows = new List<(DateTimeOffset? Order, DataRow Row)>();
        foreach (var n in open)
        {
            var r = current[n.Id].Result;
            var outdated = r.State is NodeEvidenceState.Stale or NodeEvidenceState.Invalidated;
            found += outdated ? 1 : 0;
            undecided += outdated ? 0 : 1;
            var i = byId[n.InstallationId];
            var records = new List<DataRecord> { Record("installation", i.Id, i.ExternalId), Record("customer", i.CustomerId, i.Customer) };
            DateTimeOffset? at = null;
            if (r.Inputs.Count > 0)
            {
                records.Add(Record("evidence", r.Inputs[0], n.ExternalId));
                at = observedAt.TryGetValue(r.Inputs[0], out var o) ? o : null;
            }

            rows.Add((at, new(DataRefs.For("evidence", n.Id.ToString("N")), outdated ? DataStandings.Found : DataStandings.Undecided, records,
                new Dictionary<string, string?>
                {
                    ["customer"] = i.Customer,
                    ["installation"] = i.ExternalId,
                    ["node"] = n.ExternalId,
                    ["evidence"] = W(r.State),
                    ["reason"] = Join(r.Reasons),
                    ["observedAt"] = Time(at),
                    ["validUntil"] = Time(r.ValidUntil),
                })));
        }

        var breakdown = new Dictionary<string, int>();
        foreach (var e in current.Values)
        {
            Count(breakdown, W(e.Result.State));
        }

        var any = current.Values.First();
        return Build(DataQuestionKeys.StaleEvidence, "nodes", found, undecided, current.Count - open.Count, breakdown, named,
            new Dictionary<string, string?> { ["installations"] = N(installations.Count) },
            [.. rows.OrderBy(r => r.Order ?? DateTimeOffset.MaxValue).ThenBy(r => r.Row.Cells["installation"], StringComparer.Ordinal)
                .ThenBy(r => r.Row.Cells["node"], StringComparer.Ordinal).Select(r => r.Row)],
            limits, NodeEngine.Algorithm, any.PolicyRevision, any.EvaluatedAt);
    }

    // ---------------------------------------------------------------- which installations are behind the release policy

    private async Task<DataAnswer> BacklogAsync(DataQuestionScope scope, List<DataRecord> named, CancellationToken ct)
    {
        var summary = await fleet.SummaryAsync(new FleetFilter(scope.ProductId, scope.CustomerId), ct);
        var limits = summary.Truncated ? new List<DataLimit> { new(DataLimits.ScopeTruncated, summary.Installations) } : [];
        if (summary.Installations == 0)
        {
            return NoData(DataQuestionKeys.FleetBacklog, "installations", named, limits, FleetRules.Algorithm);
        }

        var backlog = summary.Items.Where(i => FleetRollup.InBacklog(i.Result)).OrderBy(i => FleetRollup.Urgency(i.Result)).ToList();
        var open = summary.Items.Where(i => !FleetRollup.InBacklog(i.Result)
            && (i.Result.Freshness != Freshness.Fresh || i.Result.Update == UpdateState.Unknown || i.Result.Support == SupportState.Unknown)).ToList();
        var shown = backlog.Concat(open).ToList();
        var ids = shown.Select(i => i.InstallationId).ToList();
        var names = await db.Installations.AsNoTracking().Where(i => ids.Contains(i.Id))
            .Join(db.Customers, i => i.CustomerId, c => c.Id, (i, c) => new { i.Id, i.ExternalId, Customer = c.Name }).ToDictionaryAsync(x => x.Id, ct);
        var productIds = shown.Select(i => i.ProductId).Distinct().ToList();
        var products = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var labels = await LabelsAsync(shown.Select(i => FleetRollup.RecommendedRelease(i.Result)).OfType<Guid>(), ct);
        var breakdown = new Dictionary<string, int>();
        foreach (var i in summary.Items)
        {
            Count(breakdown, W(i.Result.Update));
        }

        var rows = shown.Select((i, index) =>
        {
            var n = names[i.InstallationId];
            var r = i.Result;
            return new DataRow(DataRefs.For("fleet", i.InstallationId.ToString("N")), index < backlog.Count ? DataStandings.Found : DataStandings.Undecided,
                [Record("installation", i.InstallationId, n.ExternalId), Record("customer", i.CustomerId, n.Customer)], new Dictionary<string, string?>
                {
                    ["customer"] = n.Customer,
                    ["installation"] = n.ExternalId,
                    ["product"] = products.GetValueOrDefault(i.ProductId),
                    ["channel"] = i.Channel,
                    ["update"] = W(r.Update),
                    ["support"] = W(r.Support),
                    ["freshness"] = W(r.Freshness),
                    ["dueAt"] = Time(FleetRollup.UpdateDeadline(r)),
                    ["recommendedRelease"] = FleetRollup.RecommendedRelease(r) is { } id ? labels.GetValueOrDefault(id) : null,
                });
        }).ToList();
        return Build(DataQuestionKeys.FleetBacklog, "installations", backlog.Count, open.Count, summary.Installations - shown.Count, breakdown, named,
            new Dictionary<string, string?> { ["nodesInScope"] = N(summary.NodesInScope), ["nodesFresh"] = N(summary.NodesFresh) }, rows, limits,
            FleetRules.Algorithm, summary.EvidencePolicyRevision, summary.EvaluatedAt);
    }

    // ---------------------------------------------------------------- how a product's releases are assessed

    private async Task<DataAnswer> ReleasesAsync(Guid productId, Vulnerability vulnerability, List<DataRecord> named, CancellationToken ct)
    {
        var limits = new List<DataLimit>();
        var releases = await db.Releases.AsNoTracking().Where(r => r.ProductId == productId).OrderByDescending(r => r.RegisteredAt).ThenByDescending(r => r.Id)
            .Select(r => new { r.Id, r.ExternalId, r.VersionLabel }).Take(MaxReleases + 1).ToListAsync(ct);
        if (releases.Count > MaxReleases)
        {
            releases.RemoveAt(MaxReleases);
            limits.Add(new(DataLimits.ScopeTruncated, MaxReleases));
        }

        if (releases.Count == 0)
        {
            return NoData(DataQuestionKeys.ReleaseAssessments, "releases", named, limits, "assessments-v1");
        }

        var ids = releases.Select(r => r.Id).ToList();
        var same = (await joined.GroupAsync(vulnerability.Id, ct)).Ids;
        var counting = await joined.AssessmentsAsync(vulnerability.Id, ids, ct);
        var drafts = (await db.Assessments.AsNoTracking().Where(a => ids.Contains(a.ReleaseId) && same.Contains(a.VulnerabilityId) && a.Status == AssessmentStatus.Draft)
            .Select(a => a.ReleaseId).Distinct().ToListAsync(ct)).ToHashSet();
        var reported = (await db.Findings.AsNoTracking().Where(f => ids.Contains(f.ReleaseId) && same.Contains(f.VulnerabilityId) && f.NotReportedSince == null)
            .Select(f => f.ReleaseId).Distinct().ToListAsync(ct)).ToHashSet();
        int found = 0, undecided = 0, clear = 0;
        var breakdown = new Dictionary<string, int>();
        var rows = new List<DataRow>();
        foreach (var r in releases)
        {
            var (assessment, standing) = Assessed(counting.GetValueOrDefault(r.Id), drafts.Contains(r.Id));
            found += standing == DataStandings.Found ? 1 : 0;
            undecided += standing == DataStandings.Undecided ? 1 : 0;
            clear += standing == DataStandings.Clear ? 1 : 0;
            Count(breakdown, assessment);
            rows.Add(new(DataRefs.For("release", r.Id.ToString("N"), vulnerability.Id.ToString("N")), standing, [Record("release", r.Id, r.ExternalId)],
                new Dictionary<string, string?>
                {
                    ["release"] = r.ExternalId,
                    ["version"] = r.VersionLabel,
                    ["assessment"] = assessment,
                    ["reportedByScanner"] = reported.Contains(r.Id) ? "yes" : "no",
                }));
        }

        return Build(DataQuestionKeys.ReleaseAssessments, "releases", found, undecided, clear, breakdown, named, new Dictionary<string, string?>(),
            rows, limits, "assessments-v1", null, clock.UtcNow);
    }

    /// <summary>What the assessments of one release say: only an approved one decides (docs/05 §4.3).</summary>
    private static (string Assessment, string Standing) Assessed(EffectiveAssessment? assessment, bool draft) => assessment switch
    {
        { Outcome: { } outcome } => (W(outcome), outcome switch
        {
            AssessmentOutcome.Affected => DataStandings.Found,
            AssessmentOutcome.Fixed or AssessmentOutcome.NotAffected => DataStandings.Clear,
            _ => DataStandings.Undecided,
        }),
        { ReviewRequired: true } => ("review_required", DataStandings.Undecided),
        _ => (draft ? "draft" : "not_assessed", DataStandings.Undecided),
    };

    // ---------------------------------------------------------------- what blocks closing a campaign

    private async Task<DataAnswer?> CampaignAsync(Guid campaignId, CancellationToken ct)
    {
        if (await closure.CheckAsync(campaignId, ct) is not { } checkedNow)
        {
            return null;
        }

        var (view, check, _) = checkedNow;
        var limits = new List<DataLimit>();
        if (view.NewInstallations.Count > 0)
        {
            limits.Add(new(DataLimits.NewInstallations, view.NewInstallations.Count));
        }

        var units = check.Units.ToDictionary(u => u.InstallationId);
        int found = 0, undecided = 0;
        var breakdown = new Dictionary<string, int>();
        var rows = new List<DataRow>();
        foreach (var e in view.Exposure)
        {
            var unit = units[e.Installation.Installation.Id];
            Count(breakdown, unit.State);
            if (unit.Verdict != ClosureVerdicts.Blocking)
            {
                continue;
            }

            var affected = e.Result.State == InstallationState.Affected;
            found += affected ? 1 : 0;
            undecided += affected ? 0 : 1;
            rows.Add(Row(e, affected ? DataStandings.Found : DataStandings.Undecided, unit.Verdict));
        }

        // They block closing until a person takes them into the scope or out of it, but are not part of the scope yet.
        rows.AddRange(view.NewInstallations.Select(e => Row(e, DataStandings.Undecided, "new_installation")));

        DataRow Row(InstallationExposure e, string standing, string verdict)
        {
            var i = e.Installation;
            return new(DataRefs.For("campaign", campaignId.ToString("N"), i.Installation.Id.ToString("N")), standing,
                [Record("installation", i.Installation.Id, i.Installation.ExternalId), Record("customer", i.Installation.CustomerId, i.CustomerName)],
                new Dictionary<string, string?>
                {
                    ["customer"] = i.CustomerName,
                    ["installation"] = i.Installation.ExternalId,
                    ["environment"] = W(i.Installation.Environment),
                    ["state"] = W(e.Result.State),
                    ["reason"] = e.Result.Reason,
                    ["verdict"] = verdict,
                });
        }

        var c = view.Campaign;
        List<DataRecord> named = [Record("campaign", c.Id, c.Title), Record("product", c.ProductId, view.ProductName), About(view.Subject.Ref)];
        var facts = new Dictionary<string, string?>
        {
            ["status"] = W(c.Status),
            ["closure"] = check.Result is { } result ? W(result) : "blocked",
            ["exceptions"] = N(check.Units.Count(u => u.Verdict == ClosureVerdicts.Exception)),
            ["openTasks"] = N(view.Tasks.Count(t => t.Status is Domain.Campaigns.CampaignTaskStatus.Open or Domain.Campaigns.CampaignTaskStatus.InProgress)),
            ["targetRelease"] = view.TargetRelease is { } target ? $"{target.ExternalId} ({target.VersionLabel})" : null,
            ["dueAt"] = Time(c.DueAt),
        };
        var answer = Build(DataQuestionKeys.CampaignBlockers, "installations", found, undecided, view.Exposure.Count - found - undecided, breakdown, named, facts,
            rows, limits, InstallationAggregator.Algorithm, check.PolicyRevision, check.EvaluatedAt);
        return answer.Outcome is DataOutcomes.None or DataOutcomes.NoData && view.NewInstallations.Count > 0 ? answer with { Outcome = DataOutcomes.Undecided } : answer;
    }

    // ---------------------------------------------------------------- what a stored report or an imported scan says

    private Task<DataAnswer?> ReportAsync(string kind, Guid id, CancellationToken ct) => kind switch
    {
        DataReportKinds.Campaign => CampaignReportAsync(id, ct),
        DataReportKinds.Fleet => FleetReportAsync(id, ct),
        _ => FindingImportAsync(id, ct),
    };

    private async Task<DataAnswer?> CampaignReportAsync(Guid id, CancellationToken ct)
    {
        if (await db.CampaignReports.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, ct) is not { } report)
        {
            return null;
        }

        var title = await db.Campaigns.AsNoTracking().Where(c => c.Id == report.CampaignId).Select(c => c.Title).SingleAsync(ct);
        List<DataRecord> named = [Record("campaign_report", id, report.ContentSha256[..12]), Record("campaign", report.CampaignId, title)];
        if (!Intact(report.Content, report.ContentSha256))
        {
            return NoData(DataQuestionKeys.ReportReview, "installations", named, [new(DataLimits.IntegrityFailed)], "report-v1") with { AsOf = report.EvaluatedAt };
        }

        var d = JsonSerializer.Deserialize<ReportDocument>(report.Content, Json)!;
        named.Add(d.Campaign.KnownIssue is { } issue ? Record("known_issue", issue.Id, issue.ExternalId) : Vulnerable(d.Campaign.Identifier));
        int found = 0, undecided = 0;
        var breakdown = new Dictionary<string, int>();
        var rows = new List<DataRow>();
        foreach (var i in d.Installations)
        {
            Count(breakdown, i.State);
            if (i.State is "fixed" or "not_affected")
            {
                continue;
            }

            var affected = i.State == "affected";
            found += affected ? 1 : 0;
            undecided += affected ? 0 : 1;
            rows.Add(new(DataRefs.For("report", id.ToString("N"), i.InstallationId.ToString("N")), affected ? DataStandings.Found : DataStandings.Undecided,
                [Record("installation", i.InstallationId, i.ExternalId)], new Dictionary<string, string?>
                {
                    ["customer"] = i.CustomerName,
                    ["installation"] = i.ExternalId,
                    ["state"] = i.State,
                    ["reason"] = i.Reason,
                    ["verdict"] = i.Verdict,
                }));
        }

        return Build(DataQuestionKeys.ReportReview, "installations", found, undecided, d.Installations.Count - rows.Count, breakdown, named,
            new Dictionary<string, string?>
            {
                ["reportKind"] = DataReportKinds.Campaign,
                ["status"] = d.Campaign.Status,
                ["closure"] = d.Closure.Result ?? "blocked",
                ["exceptions"] = N(d.Closure.Excepted),
                ["gaps"] = N(d.Uncertainty.Gaps),
                ["sha256"] = report.ContentSha256,
            }, rows, [new(DataLimits.Snapshot)], d.Basis.Algorithm, report.PolicyRevision, report.EvaluatedAt);
    }

    private async Task<DataAnswer?> FleetReportAsync(Guid id, CancellationToken ct)
    {
        if (await db.FleetReports.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, ct) is not { } report)
        {
            return null;
        }

        List<DataRecord> named = [Record("fleet_report", id, report.ContentSha256[..12])];
        if (!Intact(report.Content, report.ContentSha256))
        {
            return NoData(DataQuestionKeys.ReportReview, "installations", named, [new(DataLimits.IntegrityFailed)], "report-v1") with { AsOf = report.EvaluatedAt };
        }

        var d = JsonSerializer.Deserialize<FleetReportDocument>(report.Content, Json)!;
        var limits = new List<DataLimit> { new(DataLimits.Snapshot) };
        if (d.Basis.Truncated)
        {
            limits.Add(new(DataLimits.ScopeTruncated, d.Totals.Installations));
        }

        var backlog = d.Backlog.Select(r => r.InstallationId).ToHashSet();
        var open = d.Installations.Where(r => !backlog.Contains(r.InstallationId) && (r.Freshness != "fresh" || r.Update == "unknown" || r.Support == "unknown")).ToList();
        var rows = d.Backlog.Select(r => (Row: r, Standing: DataStandings.Found)).Concat(open.Select(r => (Row: r, Standing: DataStandings.Undecided)))
            .Select(x => new DataRow(DataRefs.For("report", id.ToString("N"), x.Row.InstallationId.ToString("N")), x.Standing,
                [Record("installation", x.Row.InstallationId, x.Row.ExternalId)], new Dictionary<string, string?>
                {
                    ["customer"] = x.Row.Customer,
                    ["installation"] = x.Row.ExternalId,
                    ["product"] = x.Row.Product,
                    ["update"] = x.Row.Update,
                    ["support"] = x.Row.Support,
                    ["freshness"] = x.Row.Freshness,
                    ["dueAt"] = Time(x.Row.UpdateDeadline),
                    ["recommendedRelease"] = x.Row.RecommendedRelease,
                })).ToList();
        return Build(DataQuestionKeys.ReportReview, "installations", d.Backlog.Count, open.Count, d.Installations.Count - rows.Count,
            d.Totals.Update.Where(u => u.Value > 0).ToDictionary(u => u.Key, u => u.Value), named, new Dictionary<string, string?>
            {
                ["reportKind"] = DataReportKinds.Fleet,
                ["nodesInScope"] = N(d.Totals.NodesInScope),
                ["nodesFresh"] = N(d.Totals.NodesFresh),
                ["sha256"] = report.ContentSha256,
            }, rows, limits, d.Basis.Algorithm, report.EvidencePolicyRevision, report.EvaluatedAt);
    }

    /// <summary>
    /// An imported scanner report set against the assessments: a finding is not an assessment, so what no person has
    /// assessed is undecided. Names in it come from the scanner's file and are untrusted text.
    /// </summary>
    private async Task<DataAnswer?> FindingImportAsync(Guid id, CancellationToken ct)
    {
        if (await db.FindingImports.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id, ct) is not { } import)
        {
            return null;
        }

        var release = await db.Releases.AsNoTracking().Where(r => r.Id == import.ReleaseId).Select(r => r.ExternalId).SingleAsync(ct);
        List<DataRecord> named = [Record("finding_import", id, import.DocumentSha256[..12]), Record("release", import.ReleaseId, release)];
        var asOf = import.ScannedAt ?? import.CompletedAt ?? import.CreatedAt;
        if (import.Status != FindingImportStatus.Accepted)
        {
            return NoData(DataQuestionKeys.ReportReview, "vulnerabilities", named, [new(DataLimits.ImportNotAccepted)], "findings-v1") with { AsOf = asOf };
        }

        var limits = new List<DataLimit> { new(DataLimits.Snapshot) };
        var reported = await db.FindingObservations.AsNoTracking().Where(o => o.ImportId == id)
            .Join(db.Findings, o => o.FindingId, f => f.Id, (o, f) => new { o.Severity, o.Position, f.VulnerabilityId, f.ComponentName, f.ComponentVersion })
            .Join(db.Vulnerabilities, x => x.VulnerabilityId, v => v.Id, (x, v) => new { x.Severity, x.Position, v.Id, v.Identifier, x.ComponentName, x.ComponentVersion })
            .OrderBy(x => x.Position).Take(MaxFindings + 1).ToListAsync(ct);
        if (reported.Count > MaxFindings)
        {
            reported.RemoveAt(MaxFindings);
            limits.Add(new(DataLimits.ScopeTruncated, MaxFindings));
        }

        var ids = reported.Select(r => r.Id).Distinct().ToList();
        var counting = await joined.AssessmentsAsync(ids, [import.ReleaseId], ct);
        var drafts = (await db.Assessments.AsNoTracking().Where(a => a.ReleaseId == import.ReleaseId && ids.Contains(a.VulnerabilityId) && a.Status == AssessmentStatus.Draft)
            .Select(a => a.VulnerabilityId).Distinct().ToListAsync(ct)).ToHashSet();
        int found = 0, undecided = 0, clear = 0;
        var breakdown = new Dictionary<string, int>();
        var rows = new List<DataRow>();
        foreach (var g in reported.GroupBy(r => r.Id).OrderBy(g => g.Min(x => x.Severity)).ThenBy(g => g.First().Identifier, StringComparer.Ordinal))
        {
            var first = g.OrderBy(x => x.Severity).First();
            var (assessment, standing) = Assessed(counting.GetValueOrDefault((g.Key, import.ReleaseId)), drafts.Contains(g.Key));
            found += standing == DataStandings.Found ? 1 : 0;
            undecided += standing == DataStandings.Undecided ? 1 : 0;
            clear += standing == DataStandings.Clear ? 1 : 0;
            Count(breakdown, W(first.Severity));
            rows.Add(new(DataRefs.For("finding", id.ToString("N"), g.Key.ToString("N")), standing,
                [Record("release", import.ReleaseId, release), Vulnerable(first.Identifier)], new Dictionary<string, string?>
                {
                    ["vulnerability"] = first.Identifier,
                    ["severity"] = W(first.Severity),
                    ["component"] = Join(g.Select(x => x.ComponentName).Distinct(StringComparer.Ordinal).Take(3)),
                    ["componentVersion"] = Join(g.Select(x => x.ComponentVersion).Distinct(StringComparer.Ordinal).Take(3)),
                    ["assessment"] = assessment,
                }));
        }

        return Build(DataQuestionKeys.ReportReview, "vulnerabilities", found, undecided, clear, breakdown, named, new Dictionary<string, string?>
        {
            ["reportKind"] = DataReportKinds.Findings,
            ["scanner"] = import.ScannerName,
            ["scannerVersion"] = import.ScannerVersion,
            ["sha256"] = import.DocumentSha256,
        }, rows, limits, "findings-v1", null, asOf);
    }

    // ---------------------------------------------------------------- shared

    private DataAnswer NoData(string question, string unit, IReadOnlyList<DataRecord> named, IReadOnlyList<DataLimit> limits, string algorithm) =>
        new(question, DataOutcomes.NoData, unit, 0, 0, 0, 0, new Dictionary<string, int>(), named, new Dictionary<string, string?>(), 0, [], limits, algorithm,
            null, clock.UtcNow);

    private static DataAnswer Build(string question, string unit, int found, int undecided, int clear, Dictionary<string, int> breakdown,
        IReadOnlyList<DataRecord> named, IReadOnlyDictionary<string, string?> facts, List<DataRow> rows, IReadOnlyList<DataLimit> limits, string algorithm,
        int? policyRevision, DateTimeOffset asOf)
    {
        var inScope = found + undecided + clear;
        var outcome = inScope == 0 ? DataOutcomes.NoData : found > 0 ? DataOutcomes.Found : undecided > 0 ? DataOutcomes.Undecided : DataOutcomes.None;
        // Matches first, then what is undecided, then what is settled; within each, the order the question gave them.
        var ordered = rows.OrderBy(r => r.Standing switch { DataStandings.Found => 0, DataStandings.Undecided => 1, _ => 2 }).ToList();
        return new(question, outcome, unit, inScope, found, undecided, clear,
            breakdown.OrderBy(b => b.Key, StringComparer.Ordinal).ToDictionary(b => b.Key, b => b.Value), named, facts, ordered.Count, [.. ordered.Take(MaxRows)],
            limits, algorithm, policyRevision, asOf);
    }

    private async Task<Dictionary<Guid, string>> LabelsAsync(IEnumerable<Guid> releaseIds, CancellationToken ct)
    {
        var ids = releaseIds.Distinct().ToList();
        return await db.Releases.AsNoTracking().Where(r => ids.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => $"{r.ExternalId} ({r.VersionLabel})", ct);
    }

    private static bool Intact(string content, string sha256) => string.Equals(CampaignReports.Sha256(content), sha256, StringComparison.Ordinal);

    private static DataRecord Record(string kind, Guid id, string name) => new(kind, id.ToString(), name);

    private static DataRecord About(Campaigns.SubjectRef subject) =>
        subject.Kind == "vulnerability" ? Vulnerable(subject.Identifier) : Record("known_issue", subject.Id, subject.Identifier);

    private static DataRecord Vulnerable(string identifier) => new("vulnerability", identifier, identifier);

    private static void Count(Dictionary<string, int> counts, string key) => counts[key] = counts.GetValueOrDefault(key) + 1;

    private static string? Join(IEnumerable<string?> values) => string.Join(", ", values.Where(v => !string.IsNullOrEmpty(v))) is { Length: > 0 } s ? s : null;

    private static string W<T>(T value) where T : struct, Enum => SnakeEnumPublic.ToWire(value);

    private static string N(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string? Time(DateTimeOffset? t) => t?.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
}
