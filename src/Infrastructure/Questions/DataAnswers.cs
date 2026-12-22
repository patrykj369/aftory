// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using System.Text;

namespace Aftory.Infrastructure.Questions;

/// <summary>The fixed catalogue of questions Aftory answers from its own records (PSCP-097, docs/75 §2).</summary>
public static class DataQuestionKeys
{
    public const string AffectedCustomers = "affected_customers";
    public const string InstallationState = "installation_state";
    public const string StaleEvidence = "stale_evidence";
    public const string FleetBacklog = "fleet_backlog";
    public const string ReleaseAssessments = "release_assessments";
    public const string CampaignBlockers = "campaign_blockers";
    public const string ReportReview = "report_review";

    public static readonly string[] All =
        [AffectedCustomers, InstallationState, StaleEvidence, FleetBacklog, ReleaseAssessments, CampaignBlockers, ReportReview];
}

public static class DataReportKinds
{
    public const string Campaign = "campaign_report";
    public const string Fleet = "fleet_report";
    public const string Findings = "finding_import";

    public static readonly string[] All = [Campaign, Fleet, Findings];
}

/// <summary>What a question is about. Which fields a question needs or takes is fixed per question; others are refused.</summary>
public sealed record DataQuestionScope(Guid? ProductId = null, Guid? CustomerId = null, Guid? InstallationId = null, string? VulnerabilityId = null,
    Guid? CampaignId = null, string? ReportKind = null, Guid? ReportId = null);

/// <summary>A record an answer rests on; the screen turns it into a link to that record's page.</summary>
public sealed record DataRecord(string Kind, string Id, string Name);

public static class DataOutcomes
{
    /// <summary>Records match the question.</summary>
    public const string Found = "found";
    /// <summary>Nothing matches, and every unit in scope is decided.</summary>
    public const string None = "none";
    /// <summary>Nothing matches so far, but some units are undecided: never read as "none".</summary>
    public const string Undecided = "undecided";
    /// <summary>There is nothing in scope to answer from.</summary>
    public const string NoData = "no_data";
}

public static class DataStandings
{
    public const string Found = "found";
    public const string Undecided = "undecided";
    public const string Clear = "clear";
}

public static class DataLimits
{
    public const string ScopeTruncated = "scope_truncated";
    public const string VulnerabilitiesTruncated = "vulnerabilities_truncated";
    public const string NoAffectedAssessment = "no_affected_assessment";
    public const string UnassessedVulnerabilities = "unassessed_vulnerabilities";
    public const string NewInstallations = "new_installations";
    public const string Snapshot = "snapshot";
    public const string IntegrityFailed = "integrity_failed";
    public const string ImportNotAccepted = "import_not_accepted";
}

/// <summary>Something the answer does not cover, by code, with a count where there is one.</summary>
public sealed record DataLimit(string Code, int? Count = null);

/// <summary>
/// One row of an answer. <see cref="Ref"/> is derived from the record, so it stays the same when other rows come or go.
/// The first of <see cref="Records"/> is the record the row is about.
/// </summary>
public sealed record DataRow(string Ref, string Standing, IReadOnlyList<DataRecord> Records, IReadOnlyDictionary<string, string?> Cells);

/// <summary>
/// The answer to one question, worked out by rules: how many units are in scope, how many match, how many are undecided
/// and how many are settled (the three always add up to the scope), the rows, the time and revision they hold for, and
/// what the answer does not cover.
/// </summary>
public sealed record DataAnswer(
    string Question,
    string Outcome,
    string Unit,
    int InScope,
    int Found,
    int Undecided,
    int Clear,
    IReadOnlyDictionary<string, int> Breakdown,
    IReadOnlyList<DataRecord> Scope,
    IReadOnlyDictionary<string, string?> Facts,
    int TotalRows,
    IReadOnlyList<DataRow> Rows,
    IReadOnlyList<DataLimit> Limits,
    string Algorithm,
    int? PolicyRevision,
    DateTimeOffset AsOf);

/// <summary>An answer, or the field that is missing or wrong, or a record that is not there for this organisation.</summary>
public sealed record DataQuestionResult(DataAnswer? Answer, bool NotFound = false, string? Field = null, string? Message = null)
{
    public static DataQuestionResult Missing { get; } = new(null, NotFound: true);

    public static DataQuestionResult Invalid(string field, string message) => new(null, Field: field, Message: message);
}

public static class DataRefs
{
    /// <summary>
    /// A short id of letters only, from the record's own id: stable between reads, so a citation can never move to
    /// another record, and free of digits, so it cannot pass for a number in an answer.
    /// </summary>
    public static string For(string kind, params string?[] parts)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{kind}|{string.Join('|', parts)}"));
        return "row-" + string.Concat(hash.Take(8).Select(b => (char)('a' + (b % 26))));
    }
}
