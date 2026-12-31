// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Text;
using Aftory.Domain.Environments;
using Aftory.Domain.Findings;
using Aftory.Domain.KnownIssues;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Products;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.KnownIssues;

public sealed record IssueReleaseRef(Guid Id, string ExternalId, string VersionLabel);

/// <summary>
/// One installation as the issue concerns it: the group, why, and what it stands on. <c>Declared</c> are versions people
/// entered by hand, shown as a hint where evidence is missing; they never change the group.
/// </summary>
public sealed record IssueInstallation(KnownIssueView Issue, InstallationExposure Exposure, IssueGroup Group, string Reason, IReadOnlyList<IssueReleaseRef> Releases,
    IReadOnlyList<int> AssessmentRevisions, DateTimeOffset? ObservedAt, IReadOnlyList<string> Declared, IReadOnlyList<ConditionFinding> Conditions);

public sealed record IssueCounts(IReadOnlyDictionary<IssueGroup, int> Installations, IReadOnlyDictionary<IssueGroup, int> Customers,
    IReadOnlyDictionary<IssueGroup, int> Nodes)
{
    public static IssueCounts Of(IReadOnlyCollection<(Guid CustomerId, IssueGroup Group, int Nodes)> rows) => new(
        KnownIssueScope.Order.ToDictionary(g => g, g => rows.Count(r => r.Group == g)),
        ByCustomer(rows),
        KnownIssueScope.Order.ToDictionary(g => g, g => rows.Where(r => r.Group == g).Sum(r => r.Nodes)));

    private static Dictionary<IssueGroup, int> ByCustomer(IReadOnlyCollection<(Guid CustomerId, IssueGroup Group, int Nodes)> rows)
    {
        var worst = rows.GroupBy(r => r.CustomerId).Select(c => KnownIssueScope.Worst(c.Select(r => r.Group))).ToList();
        return KnownIssueScope.Order.ToDictionary(g => g, g => worst.Count(w => w == g));
    }
}

/// <summary>Every installation of the product in exactly one group, the most urgent first.</summary>
public sealed record KnownIssueImpactView(KnownIssueView Issue, IReadOnlyList<IssueInstallation> Rows, IssueCounts Counts, bool Truncated,
    int PolicyRevision, DateTimeOffset EvaluatedAt);

/// <summary>
/// Whom a known issue concerns (FR-107, PSCP-177, docs/114 §5): the evidence engine decides what runs where, the approved
/// assessments say which releases have the fault, and <see cref="KnownIssueScope"/> names the group. Computed at read time.
/// </summary>
public sealed class KnownIssueImpact(AftoryDbContext db, Exposure exposure, KnownIssueRegistry issues, EvidencePolicies policies, IssueConditionEvaluator conditions, IClock clock)
{
    /// <summary>Installations evaluated by one answer; the rest is reported as truncated.</summary>
    public const int MaxInstallations = 2000;

    /// <summary>The impact of an approved issue; null when there is none to show (unknown, draft or withdrawn).</summary>
    public async Task<KnownIssueImpactView?> ForAsync(Guid issueId, Guid? customerId, CancellationToken ct) =>
        await issues.FindAsync(issueId, ct) is { Issue.Status: KnownIssueStatus.Approved } issue ? await ForAsync(issue, customerId, null, ct) : null;

    private async Task<KnownIssueImpactView> ForAsync(KnownIssueView issue, Guid? customerId, Guid? installationId, CancellationToken ct)
    {
        // Also the decommissioned ones: the four groups add up to every installation of the product.
        var ids = await db.Installations.AsNoTracking().Where(i => i.ProductId == issue.Issue.ProductId && (customerId == null || i.CustomerId == customerId)
                && (installationId == null || i.Id == installationId))
            .OrderBy(i => i.Status == Domain.InstalledBase.UnitStatus.Decommissioned).ThenBy(i => i.ExternalId).ThenBy(i => i.Id)
            .Select(i => i.Id).Take(MaxInstallations + 1).ToListAsync(ct);
        var evaluated = await exposure.EvaluateAsync(Subject.KnownIssue(issue.Issue.Id), [.. ids.Take(MaxInstallations)], ct);
        var rows = await RowsAsync([.. evaluated.Select(e => (issue, e))], ct);
        var policy = await policies.CurrentAsync(ct);
        return new(issue, rows, IssueCounts.Of([.. rows.Select(r => (r.Exposure.Installation.Installation.CustomerId, r.Group, r.Exposure.Installation.NodesInScope))]),
            ids.Count > MaxInstallations, policy.Revision, evaluated.Count > 0 ? evaluated[0].EvaluatedAt : clock.UtcNow);
    }

    private async Task<IReadOnlyList<IssueInstallation>> RowsAsync(IReadOnlyList<(KnownIssueView Issue, InstallationExposure Exposure)> pairs, CancellationToken ct)
    {
        var evaluated = pairs.Select(p => p.Exposure).ToList();
        var releaseIds = evaluated.SelectMany(e => e.Nodes).Select(n => n.Evidence.Result.ReleaseId).OfType<Guid>().Distinct().ToList();
        var releases = (await ReleaseLabels.ListAsync(db, db.Releases.Where(r => releaseIds.Contains(r.Id)), ct))
            .ToDictionary(r => r.Id, r => new IssueReleaseRef(r.Id, r.ExternalId, r.Name));
        var inputs = evaluated.SelectMany(e => e.Result.Inputs).Distinct().ToList();
        var observed = await db.Observations.AsNoTracking().Where(o => inputs.Contains(o.Id)).Select(o => new { o.Id, o.ObservedAt }).ToDictionaryAsync(o => o.Id, o => o.ObservedAt, ct);
        var installations = evaluated.Select(e => e.Installation.Installation.Id).Distinct().ToList();
        var entered = await db.Nodes.AsNoTracking().Where(n => installations.Contains(n.InstallationId) && n.DeclaredAt != null)
            .Select(n => new { n.InstallationId, n.DeclaredReleaseId, n.DeclaredVersion }).ToListAsync(ct);
        var named = await ReleaseLabels.ReadAsync(db, [.. entered.Select(n => n.DeclaredReleaseId).OfType<Guid>().Distinct()], ct);
        var declared = entered.Select(n => (n.InstallationId, Version: n.DeclaredReleaseId is { } r && named.TryGetValue(r, out var name) ? name : n.DeclaredVersion))
            .Where(d => d.Version != null).ToLookup(d => d.InstallationId, d => d.Version!);

        var judge = await conditions.ForAsync([.. pairs.Select(p => p.Issue.Counting).Distinct()], installations, ct);

        return [.. pairs.Select(p =>
            {
                var (issue, e) = p;
                var outcome = judge(issue.Counting, e.Installation.Installation.Id);
                var (group, reason) = KnownIssueScope.Of(e.Result.State, e.Result.Reason, outcome.Verdict);
                return new IssueInstallation(issue, e, group, reason,
                    [.. e.Nodes.Select(n => n.Evidence.Result.ReleaseId).OfType<Guid>().Distinct().Select(releases.GetValueOrDefault).OfType<IssueReleaseRef>()
                        .OrderBy(r => r.VersionLabel, StringComparer.Ordinal).ThenBy(r => r.Id)],
                    [.. e.Nodes.Select(n => n.Assessment?.Revision).OfType<int>().Distinct().Order()],
                    e.Result.Inputs.Select(i => observed.TryGetValue(i, out var at) ? at : (DateTimeOffset?)null).Max(),
                    group == IssueGroup.InsufficientData ? [.. declared[e.Installation.Installation.Id].Distinct().Order(StringComparer.Ordinal)] : [], outcome.Findings);
            })
            .OrderBy(r => r.Group).ThenBy(r => r.Exposure.Installation.CustomerName, StringComparer.Ordinal)
            .ThenBy(r => r.Exposure.Installation.Installation.ExternalId, StringComparer.Ordinal).ThenBy(r => r.Exposure.Installation.Installation.Id)];
    }

    /// <summary>The four numbers for a page of the list. An issue is missing when it has none, or when its product has too many installations to read.</summary>
    public async Task<IReadOnlyDictionary<Guid, IssueCounts>> CountsAsync(IReadOnlyCollection<KnownIssueView> listed, CancellationToken ct)
    {
        var result = new Dictionary<Guid, IssueCounts>();
        foreach (var product in listed.Where(i => i.Issue.Status == KnownIssueStatus.Approved).GroupBy(i => i.Issue.ProductId))
        {
            var installations = await db.Installations.AsNoTracking().Where(i => i.ProductId == product.Key).OrderBy(i => i.Id).Select(i => i.Id)
                .Take(MaxInstallations + 1).ToListAsync(ct);
            if (installations.Count > MaxInstallations)
            {
                continue;
            }

            var states = await exposure.StatesAsync(SubjectKind.KnownIssue, [.. product.Select(i => i.Issue.Id)], installations, ct);
            var nodes = await db.Nodes.AsNoTracking().Where(n => installations.Contains(n.InstallationId) && n.Status != Domain.InstalledBase.UnitStatus.Decommissioned)
                .GroupBy(n => n.InstallationId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
            var judge = await conditions.ForAsync([.. product.Select(i => i.Counting)], installations, ct);
            foreach (var issue in product)
            {
                var state = states.States[issue.Issue.Id];
                result[issue.Issue.Id] = IssueCounts.Of([.. states.Installations.Select((i, at) =>
                    (i.CustomerId, KnownIssueScope.Of(state[at], "", judge(issue.Counting, i.Id).Verdict).Group, nodes.GetValueOrDefault(i.Id)))]);
            }
        }

        return result;
    }

    /// <summary>Approved issues that concern an installation or may concern it; the ones out of scope are left out. Null when there is no such installation.</summary>
    public async Task<IReadOnlyList<IssueInstallation>?> InstallationAsync(Guid installationId, CancellationToken ct)
    {
        var product = await db.Installations.AsNoTracking().Where(i => i.Id == installationId).Select(i => (Guid?)i.ProductId).SingleOrDefaultAsync(ct);
        if (product is not { } productId)
        {
            return null;
        }

        var approved = await issues.ListAsync(new KnownIssueFilter(productId, null, null, KnownIssueStatus.Approved, null), ct);
        var evaluated = await exposure.EvaluateAsync(SubjectKind.KnownIssue, [.. approved.Select(i => i.Issue.Id)], [installationId], ct);
        var rows = await RowsAsync([.. approved.SelectMany(i => evaluated[i.Issue.Id].Select(e => (i, e)))], ct);
        return [.. rows.Where(r => r.Group != IssueGroup.OutOfScope).OrderBy(r => r.Group).ThenBy(r => r.Issue.Counting.Severity)
            .ThenBy(r => r.Issue.Issue.ExternalId, StringComparer.Ordinal)];
    }

    /// <summary>Approved issues with a decision about a release that counts. Null when there is no such release.</summary>
    public async Task<IReadOnlyList<(KnownIssueView Issue, KnownIssueAssessment Assessment)>?> ReleaseAsync(Guid releaseId, CancellationToken ct)
    {
        var product = await db.Releases.AsNoTracking().Where(r => r.Id == releaseId).Select(r => (Guid?)r.ProductId).SingleOrDefaultAsync(ct);
        if (product is not { } productId)
        {
            return null;
        }

        var decided = await db.KnownIssueAssessments.AsNoTracking().Where(a => a.ReleaseId == releaseId
            && (a.Status == AssessmentStatus.Approved || a.Status == AssessmentStatus.ReviewRequired)).ToDictionaryAsync(a => a.IssueId, ct);
        var approved = await issues.ListAsync(new KnownIssueFilter(productId, null, null, KnownIssueStatus.Approved, null), ct);
        return [.. approved.Where(i => decided.ContainsKey(i.Issue.Id)).Select(i => (i, decided[i.Issue.Id]))
            .OrderBy(x => x.Item2.Outcome).ThenBy(x => x.i.Counting.Severity).ThenBy(x => x.i.Issue.ExternalId, StringComparer.Ordinal)];
    }

    public static readonly string[] CsvColumns =
    [
        "issue", "installation_external_id", "customer", "product", "environment", "group", "reason", "releases", "declared_versions", "observed_at",
        "valid_until", "conditions", "nodes_in_scope", "gaps", "input_observations", "assessment_revisions", "issue_revision", "policy_revision", "evaluated_at",
    ];

    public static string Csv(KnownIssueImpactView impact, IEnumerable<IssueInstallation> rows)
    {
        var csv = new StringBuilder();
        csv.Append(string.Join(',', CsvColumns)).Append("\r\n");
        foreach (var r in rows)
        {
            var i = r.Exposure.Installation;
            string[] cells =
            [
                impact.Issue.Issue.ExternalId, i.Installation.ExternalId, i.CustomerName, i.ProductName, SnakeEnumPublic.ToWire(i.Installation.Environment),
                SnakeEnumPublic.ToWire(r.Group), r.Reason, string.Join("; ", r.Releases.Select(x => x.VersionLabel)), string.Join("; ", r.Declared),
                ImpactView.Time(r.ObservedAt), ImpactView.Time(r.Exposure.Result.ValidUntil),
                string.Join("; ", r.Conditions.Select(c => $"{c.Condition.Key} {c.Condition.Range()}: {SnakeEnumPublic.ToWire(c.Result)}{(c.Gap == EnvironmentGap.None ? "" : " " + SnakeEnumPublic.ToWire(c.Gap))}")),
                i.NodesInScope.ToString(CultureInfo.InvariantCulture),
                string.Join(' ', r.Exposure.Result.Gaps.Select(g => g.Reason).Distinct()), string.Join(' ', r.Exposure.Result.Inputs),
                string.Join(' ', r.AssessmentRevisions.Select(n => n.ToString(CultureInfo.InvariantCulture))),
                impact.Issue.Counting.Number.ToString(CultureInfo.InvariantCulture), impact.PolicyRevision.ToString(CultureInfo.InvariantCulture),
                ImpactView.Time(impact.EvaluatedAt),
            ];
            csv.Append(string.Join(',', cells.Select(ImpactView.Cell))).Append("\r\n");
        }

        return csv.ToString();
    }
}
