// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Environments;
using Aftory.Domain.Findings;
using Aftory.Domain.Identity;

namespace Aftory.Domain.KnownIssues;

// Known issues of a product (FR-105–112, docs/114, ADR-047): faults that are not vulnerabilities. They have their own tables, so
// nothing about them can reach VEX, CSAF, CRA cases or the answers to customers' scans. What an issue means for an installation is
// decided by the same evidence engine as for a vulnerability.

public enum KnownIssueCategory
{
    Regression = 1,
    Performance = 2,
    Integration = 3,
    Functional = 4,
    Migration = 5,
    DataIntegrity = 6,
}

/// <summary>Chosen by a person; an issue has no CVSS score.</summary>
public enum KnownIssueSeverity
{
    Critical = 1,
    High = 2,
    Medium = 3,
    Low = 4,
}

public enum KnownIssueStatus
{
    /// <summary>No revision was approved yet: shown to the organisation, has no effect anywhere else.</summary>
    Draft = 1,
    Approved = 2,
    /// <summary>Taken back with a reason: entered by mistake, or it turned out not to be a fault.</summary>
    Withdrawn = 3,
}

public enum WorkaroundState
{
    /// <summary>Nobody has said yet; an empty field is never read as "there is none".</summary>
    Unknown = 1,
    None = 2,
    Available = 3,
}

public enum IssueReferenceSystem
{
    Jira = 1,
    AzureDevops = 2,
    Other = 3,
}

/// <summary>
/// A fault of one product. The row carries the identity and where the issue stands; what it says is in
/// <see cref="KnownIssueRevision"/>. The approved revision is the one that counts, so an edit changes nothing until it is approved.
/// </summary>
public sealed class KnownIssue : ITenantOwned
{
    public const int MaxExternalIdLength = 60;

    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    /// <summary>One product. The same fault in two products is two related issues.</summary>
    public Guid ProductId { get; init; }
    /// <summary>The producer's own number, unique in the product, such as KI-2041.</summary>
    public required string ExternalId { get; init; }
    public KnownIssueStatus Status { get; set; } = KnownIssueStatus.Draft;
    /// <summary>The newest revision; also what an edit must name (If-Match).</summary>
    public int Revision { get; set; }
    public int? ApprovedRevision { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? WithdrawnAt { get; set; }
    public Guid? WithdrawnBy { get; set; }
    public string? WithdrawnReason { get; set; }

    /// <summary>The revision that says what the issue is now: the approved one, or the draft while nothing was approved.</summary>
    public int CountingRevision => ApprovedRevision ?? Revision;
}

/// <summary>What an issue said at one time. The content is never rewritten; only the approval is added, once.</summary>
public sealed class KnownIssueRevision : ITenantOwned
{
    public const int MaxTitleLength = 200;
    public const int MaxTextLength = 4000;
    public const int MaxConditionNoteLength = 1000;
    public const int MaxComponents = 20;
    public const int MaxRelated = 20;

    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid IssueId { get; init; }
    public int Number { get; init; }
    public KnownIssueCategory Category { get; init; }
    public KnownIssueSeverity Severity { get; init; }
    public required string Title { get; init; }
    /// <summary>What a customer sees when it happens. Plain text.</summary>
    public required string Symptoms { get; init; }
    /// <summary>Internal: never in a notice, the customer view or a webhook.</summary>
    public string? BusinessImpact { get; init; }
    public WorkaroundState Workaround { get; init; }
    public string? WorkaroundText { get; init; }
    /// <summary>Libraries as package URLs without a version; they only suggest releases to assess.</summary>
    public List<string> ComponentPurls { get; init; } = [];
    public List<Guid> RelatedIssueIds { get; init; } = [];
    /// <summary>When the fault occurs only under conditions Aftory cannot decide: an installation is then "may be concerned".</summary>
    public string? ConditionNote { get; init; }

    /// <summary>Conditions Aftory can compare with the environment of an installation, joined by "and".</summary>
    public List<ComponentRange> Conditions { get; init; } = [];
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
}

/// <summary>
/// Whether one release has the fault, as a person decided it: the same outcomes and the same life as an assessment of a
/// vulnerability (docs/24). A release without an approved assessment is unknown and inherits nothing from an earlier one.
/// </summary>
public sealed class KnownIssueAssessment : ITenantOwned
{
    public const int MaxReasonLength = 2000;

    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid IssueId { get; init; }
    public Guid ReleaseId { get; init; }
    public int Revision { get; init; }
    public AssessmentOutcome Outcome { get; init; }
    public required string Reason { get; init; }
    public AssessmentStatus Status { get; set; } = AssessmentStatus.Draft;
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    /// <summary>Why a person asked for another look; until a new revision is approved the release counts as unknown.</summary>
    public string? ReviewReason { get; set; }
    public DateTimeOffset? ReviewRequiredAt { get; set; }
    public Guid? ReviewRequiredBy { get; set; }
    public DateTimeOffset? SupersededAt { get; set; }
}

/// <summary>Where the producer's programmers work on it. Aftory keeps the link, never opens it and never reads a status from it.</summary>
public sealed class KnownIssueReference : ITenantOwned
{
    public const int MaxPerIssue = 20;
    public const int MaxKeyLength = 100;
    public const int MaxUrlLength = 1000;

    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid IssueId { get; init; }
    public IssueReferenceSystem System { get; init; }
    public required string Key { get; init; }
    public required string Url { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset? RemovedAt { get; set; }
    public Guid? RemovedBy { get; set; }
}

public static class KnownIssueRules
{
    /// <summary>Only an absolute https address without credentials in it: it is opened from the app by people.</summary>
    public static bool IsReferenceUrl(string? url) =>
        url is { Length: > 0 and <= KnownIssueReference.MaxUrlLength } && Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps && uri.Host.Length > 0 && uri.UserInfo.Length == 0 && !url.Any(char.IsWhiteSpace) && !url.Any(char.IsControl);

    public static bool IsExternalId(string? id) =>
        id is { Length: > 0 and <= KnownIssue.MaxExternalIdLength } && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

    /// <summary>
    /// What counts for a release: the approved assessment, or nothing. A draft has no effect; one sent back to review leaves
    /// the release undecided. The revision is carried as the basis, in the shape the evidence engine reads.
    /// </summary>
    public static EffectiveAssessment Effective(KnownIssueAssessment? counting)
    {
        if (counting is not { Status: AssessmentStatus.Approved or AssessmentStatus.ReviewRequired })
        {
            return EffectiveAssessment.None;
        }

        var basis = new Assessment
        {
            Id = counting.Id,
            TenantId = counting.TenantId,
            ReleaseId = counting.ReleaseId,
            VulnerabilityId = counting.IssueId,
            Revision = counting.Revision,
            Outcome = counting.Outcome,
            Reason = counting.Reason,
            Status = counting.Status,
            CreatedAt = counting.CreatedAt,
            CreatedBy = counting.CreatedBy,
            ApprovedAt = counting.ApprovedAt,
            ApprovedBy = counting.ApprovedBy,
            ReviewRequiredAt = counting.ReviewRequiredAt,
        };
        return new(counting.Status == AssessmentStatus.Approved ? counting.Outcome : null, basis, false);
    }
}

public enum IssueStatementKind
{
    /// <summary>The customer reported the fault.</summary>
    OccurrenceReported = 1,
    /// <summary>The customer says that the problem is gone.</summary>
    ResolutionConfirmed = 2,
    /// <summary>The customer says that the problem is still there.</summary>
    StillOccurs = 3,
}

/// <summary>
/// What a customer said about one installation (docs/114 §7). It is kept as said and never edited; it changes neither the state
/// of the installation, nor an assessment, nor a campaign, because people can be wrong about what runs.
/// </summary>
public sealed class KnownIssueStatement : ITenantOwned
{
    public const int MaxSourceLength = 200;
    public const int MaxNoteLength = 1000;

    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid IssueId { get; init; }
    public Guid InstallationId { get; init; }
    public IssueStatementKind Kind { get; init; }
    public DateTimeOffset StatedAt { get; init; }
    /// <summary>Where it was said, such as a ticket number or a phone call.</summary>
    public required string Source { get; init; }
    public string? Note { get; init; }
    /// <summary>The releases confirmed to run there when the statement was written down; empty when that was not known.</summary>
    public List<Guid> ReleaseIds { get; init; } = [];
    public DateTimeOffset RecordedAt { get; init; }
    public Guid? RecordedBy { get; init; }
}
