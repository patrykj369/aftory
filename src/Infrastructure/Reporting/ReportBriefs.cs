// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Text.Json;
using Aftory.Infrastructure.Campaigns;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Questions;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Reporting;

/// <summary>What a brief can be about: two stored reports, and two views read as they are now.</summary>
public static class BriefSubjects
{
    public const string CampaignReport = "campaign_report";
    public const string FleetReport = "fleet_report";
    public const string Vulnerability = "vulnerability";
    public const string EvidenceGaps = "evidence_gaps";

    public static readonly string[] All = [CampaignReport, FleetReport, Vulnerability, EvidenceGaps];
}

/// <summary>Who a brief is for. It decides which facts are shown and in what order, never what a fact says.</summary>
public static class BriefAudiences
{
    public const string Management = "management";
    public const string Operator = "operator";
    public const string Technical = "technical";

    public static readonly string[] All = [Management, Operator, Technical];
}

public sealed record BriefScope(string? Subject, string? Audience, Guid? ReportId = null, string? VulnerabilityId = null, Guid? ProductId = null, Guid? CustomerId = null);

/// <summary>
/// One fact of a report: a code the screen words, and its values as text. <see cref="Id"/> is what a narrative cites; it
/// is free of digits, so it cannot pass for a number in an answer.
/// </summary>
public sealed record BriefFact(string Id, string Code, IReadOnlyDictionary<string, string> Values);

/// <summary>
/// The rules' own summary of a report (PSCP-098, FR-099, docs/76 §2): the same with AI on, off or failing. Every number
/// and date comes from one snapshot; for a stored report from its bytes, checked against <see cref="Sha256"/>.
/// </summary>
public sealed record ReportBrief(string Subject, string Audience, string Outcome, string Unit, int InScope, int Found, int Undecided, int Settled,
    IReadOnlyList<DataRecord> Scope, IReadOnlyList<BriefFact> Facts, IReadOnlyList<DataRow> Rows, int TotalRows, IReadOnlyList<DataLimit> Limits,
    string Algorithm, int? PolicyRevision, DateTimeOffset AsOf, bool Snapshot, string? Sha256);

public sealed record BriefResult(ReportBrief? Brief, bool NotFound = false, string? Field = null, string? Message = null);

/// <summary>
/// Builds briefs for the existing reports (fleet, campaign) and views (vulnerability, evidence gaps). It counts nothing
/// itself: the figures are those of <see cref="DataQuestions"/> and of the stored document, under the caller's tenant scope.
/// </summary>
public sealed class ReportBriefs(AftoryDbContext db, DataQuestions questions)
{
    public const int MaxRows = 10;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web);

    /// <summary>The facts each reader gets, in order. A code outside a reader's list is left out of that brief only.</summary>
    private static readonly Dictionary<string, string[]> Order = new(StringComparer.Ordinal)
    {
        [BriefAudiences.Management] = ["scope", "found", "undecided", "settled", "customers", "closure", "due", "deadline", "support_ended", "exceptions", "as_of"],
        [BriefAudiences.Operator] =
            ["scope", "found", "undecided", "closure", "new_installations", "tasks", "due", "deadline", "target_release", "gap_reason", "nodes", "exceptions", "as_of"],
        [BriefAudiences.Technical] =
            ["scope", "found", "undecided", "settled", "state", "nodes", "gap_reason", "adoption", "target_release", "evidence", "releases", "unassessed", "basis", "as_of"],
    };

    /// <summary>The first problem with a scope, or null when a brief can be made for it.</summary>
    public static (string Field, string Message)? Problem(BriefScope s)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (s.Subject is null || !BriefSubjects.All.Contains(s.Subject))
        {
            return ("subject", "Not a report Aftory summarises.");
        }

        if (s.Audience is null || !BriefAudiences.All.Contains(s.Audience))
        {
            return ("audience", $"One of {string.Join(", ", BriefAudiences.All)}.");
        }

        var stored = s.Subject is BriefSubjects.CampaignReport or BriefSubjects.FleetReport;
        if (stored != s.ReportId is not null)
        {
            return ("reportId", stored ? "This summary needs it." : "This summary does not take it.");
        }

        if (s.Subject == BriefSubjects.Vulnerability != s.VulnerabilityId is not null)
        {
            return ("vulnerabilityId", s.Subject == BriefSubjects.Vulnerability ? "This summary needs it." : "This summary does not take it.");
        }

        if (s.VulnerabilityId is { Length: 0 or > 100 })
        {
            return ("vulnerabilityId", "1 to 100 characters.");
        }

        return stored && s.ProductId is not null ? ("productId", "This summary does not take it.")
            : stored && s.CustomerId is not null ? ("customerId", "This summary does not take it.") : null;
    }

    public async Task<BriefResult> ReadAsync(BriefScope scope, CancellationToken ct)
    {
        if (Problem(scope) is { } problem)
        {
            return new(null, Field: problem.Field, Message: problem.Message);
        }

        var (question, asked) = scope.Subject switch
        {
            BriefSubjects.CampaignReport => (DataQuestionKeys.ReportReview, new DataQuestionScope(ReportKind: DataReportKinds.Campaign, ReportId: scope.ReportId)),
            BriefSubjects.FleetReport => (DataQuestionKeys.ReportReview, new DataQuestionScope(ReportKind: DataReportKinds.Fleet, ReportId: scope.ReportId)),
            BriefSubjects.Vulnerability => (DataQuestionKeys.AffectedCustomers, new DataQuestionScope(scope.ProductId, scope.CustomerId, VulnerabilityId: scope.VulnerabilityId)),
            _ => (DataQuestionKeys.StaleEvidence, new DataQuestionScope(scope.ProductId, scope.CustomerId)),
        };
        var result = await questions.AnswerAsync(question, asked, ct);
        if (result.Answer is not { } a)
        {
            return new(null, NotFound: true);
        }

        var facts = Counts(a);
        if (a.Outcome != DataOutcomes.NoData)
        {
            facts.AddRange(scope.Subject switch
            {
                BriefSubjects.CampaignReport => Campaign(JsonSerializer.Deserialize<ReportDocument>(
                    await db.CampaignReports.AsNoTracking().Where(r => r.Id == scope.ReportId).Select(r => r.Content).SingleAsync(ct), Json)!),
                BriefSubjects.FleetReport => Fleet(JsonSerializer.Deserialize<FleetReportDocument>(
                    await db.FleetReports.AsNoTracking().Where(r => r.Id == scope.ReportId).Select(r => r.Content).SingleAsync(ct), Json)!),
                BriefSubjects.Vulnerability => await ReleasesAsync(scope, ct),
                _ => [],
            });
        }

        facts.Add(new("basis", "basis", V(("algorithm", a.Algorithm), ("policy", a.PolicyRevision is { } p ? N(p) : null))));
        facts.Add(new("as-of", "as_of", V(("at", Time(a.AsOf)))));
        return new(Select(scope, a, facts));
    }

    /// <summary>The reader's facts in the reader's order; rows only for the people who work on them.</summary>
    internal static ReportBrief Select(BriefScope scope, DataAnswer a, IReadOnlyList<BriefFact> facts)
    {
        var order = Order[scope.Audience!];
        List<DataRow> rows = scope.Audience == BriefAudiences.Management ? [] : [.. a.Rows.Where(r => r.Standing != DataStandings.Clear).Take(MaxRows)];
        return new(scope.Subject!, scope.Audience!, a.Outcome, a.Unit, a.InScope, a.Found, a.Undecided, a.Clear, a.Scope,
            a.Outcome == DataOutcomes.NoData ? [] : [.. facts.Where(f => order.Contains(f.Code)).OrderBy(f => Array.IndexOf(order, f.Code))],
            rows, a.TotalRows, a.Limits, a.Algorithm, a.PolicyRevision, a.AsOf, scope.ReportId is not null, a.Facts.GetValueOrDefault("sha256"));
    }

    private static List<BriefFact> Counts(DataAnswer a)
    {
        var facts = new List<BriefFact>
        {
            new("scope", "scope", V(("count", N(a.InScope)), ("unit", a.Unit))),
            new("matching", "found", V(("count", N(a.Found)), ("of", N(a.InScope)), ("unit", a.Unit))),
            new("undecided", "undecided", V(("count", N(a.Undecided)), ("of", N(a.InScope)), ("unit", a.Unit))),
            new("settled", "settled", V(("count", N(a.Clear)), ("of", N(a.InScope)), ("unit", a.Unit))),
        };
        facts.AddRange(a.Breakdown.Where(b => b.Value > 0).Select(b => new BriefFact($"state-{Key(b.Key)}", "state", V(("state", b.Key), ("count", N(b.Value)), ("unit", a.Unit)))));
        if (a.Facts.GetValueOrDefault("customersFound") is { } customers)
        {
            facts.Add(new("customers", "customers", V(("count", customers))));
        }

        if (a.Limits.FirstOrDefault(l => l.Code == DataLimits.UnassessedVulnerabilities) is { Count: { } n })
        {
            facts.Add(new("unassessed", "unassessed", V(("count", N(n)))));
        }

        return facts;
    }

    private static List<BriefFact> Campaign(ReportDocument d)
    {
        var open = d.Tasks.Where(t => t.Status is "open" or "in_progress").ToList();
        var facts = new List<BriefFact>
        {
            new("closure", "closure", V(("result", d.Closure.Result ?? "blocked"), ("blocking", N(d.Closure.Blocking)))),
            new("new-installations", "new_installations", V(("count", N(d.Uncertainty.NewInstallations)))),
            new("tasks", "tasks", V(("open", N(open.Count)), ("overdue", N(open.Count(t => t.DueAt < d.Basis.EvaluatedAt))))),
            new("evidence", "evidence", V(("count", N(d.Evidence.Count)), ("oldest", d.Evidence.Count > 0 ? Time(d.Evidence.Min(e => e.ObservedAt)) : null))),
        };
        if (d.Closure.Excepted > 0)
        {
            facts.Add(new("exceptions", "exceptions", V(("count", N(d.Closure.Excepted)),
                ("until", d.Exceptions.Where(x => x.InForce).Select(x => (DateTimeOffset?)x.ExpiresAt).Min() is { } first ? Time(first) : null))));
        }

        if (d.Campaign.DueAt is { } due)
        {
            facts.Add(new("due", "due", V(("at", Time(due)), ("passed", due < d.Basis.EvaluatedAt ? "yes" : "no"))));
        }

        facts.Add(new("target-release", "target_release", V(("release", d.Campaign.TargetRelease))));
        facts.AddRange(Reasons(d.Uncertainty.GapReasons));
        return facts;
    }

    private static List<BriefFact> Fleet(FleetReportDocument d)
    {
        var facts = new List<BriefFact>
        {
            new("nodes", "nodes", V(("fresh", N(d.Totals.NodesFresh)), ("of", N(d.Totals.NodesInScope)))),
            new("support-ended", "support_ended", V(("count", N(d.Totals.Support.GetValueOrDefault("eol"))), ("of", N(d.Totals.Installations)))),
        };
        if (d.Backlog.Select(r => r.UpdateDeadline).OfType<DateTimeOffset>().Order().Select(x => (DateTimeOffset?)x).FirstOrDefault() is { } first)
        {
            facts.Add(new("deadline", "deadline", V(("at", Time(first)), ("passed", first < d.Basis.EvaluatedAt ? "yes" : "no"))));
        }

        facts.AddRange(d.Adoption.Take(5).Select((x, i) => new BriefFact($"adoption-{(char)('a' + i)}", "adoption", V(("product", x.Product), ("known", N(x.NodesKnown)),
            ("of", N(x.NodesInScope)), ("release", x.RecommendedRelease), ("onRelease", N(x.Releases.Where(r => r.Recommended).Sum(r => r.Nodes)))))));
        facts.AddRange(Reasons(d.Uncertainty.GapReasons));
        return facts;
    }

    private async Task<List<BriefFact>> ReleasesAsync(BriefScope scope, CancellationToken ct)
    {
        if (scope.ProductId is null
            || (await questions.AnswerAsync(DataQuestionKeys.ReleaseAssessments, new(scope.ProductId, VulnerabilityId: scope.VulnerabilityId), ct)).Answer is not { InScope: > 0 } r)
        {
            return [];
        }

        return [new("releases", "releases", V(("affected", N(r.Found)), ("undecided", N(r.Undecided)), ("of", N(r.InScope))))];
    }

    private static IEnumerable<BriefFact> Reasons(IReadOnlyDictionary<string, int> reasons) => reasons.OrderByDescending(r => r.Value)
        .ThenBy(r => r.Key, StringComparer.Ordinal).Take(6).Select(r => new BriefFact($"gap-{Key(r.Key)}", "gap_reason", V(("reason", r.Key), ("count", N(r.Value)))));

    /// <summary>The values that exist: a fact without one is worded without it, never with an empty place.</summary>
    private static Dictionary<string, string> V(params (string Name, string? Value)[] values) =>
        values.Where(v => v.Value is not null).ToDictionary(v => v.Name, v => v.Value!, StringComparer.Ordinal);

    private static string Key(string code) => string.Concat(code.Select(c => char.IsAsciiLetter(c) ? char.ToLowerInvariant(c) : '-')).Trim('-');

    private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static string Time(DateTimeOffset t) => t.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
}
