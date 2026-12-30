// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Findings;
using Aftory.Domain.Identity;

namespace Aftory.Domain.Campaigns;

/// <summary>Workflow status of a campaign (docs/05 §4.1): never a security state. Closing and reopening come with PSCP-034.</summary>
public enum CampaignStatus
{
    Open = 1,
    VerifiedClosed = 2,
    ClosedWithExceptions = 3,
    Reopened = 4,

    /// <summary>Closed with every installation taken out of the scope, so nothing was verified (docs/35 §3).</summary>
    ClosedWithoutScope = 5,
}

/// <summary>
/// Coordination of the fix and its verification for one vulnerability or one known issue of one product (FR-060, FR-108). The scope is remembered
/// as revisions; the security state of each installation is always computed by the evidence engine, never stored here.
/// </summary>
public sealed class Campaign : ITenantOwned
{
    public const int MaxTitleLength = 200;

    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid ProductId { get; init; }
    /// <summary>What it is about: exactly one of the two is set, which the database checks (ADR-047).</summary>
    public Guid? VulnerabilityId { get; init; }
    public Guid? KnownIssueId { get; init; }
    public Subject Subject => KnownIssueId is { } issue ? Subject.KnownIssue(issue) : Subject.Vulnerability(VulnerabilityId!.Value);
    public required string Title { get; set; }
    public required string OwnerRef { get; set; }
    /// <summary>The release that carries the fix; it must have an approved fixed or not affected assessment. May come later.</summary>
    public Guid? TargetReleaseId { get; set; }
    public DateTimeOffset? DueAt { get; set; }
    public CampaignStatus Status { get; set; } = CampaignStatus.Open;
    /// <summary>Raised by every change of scope; also the concurrency token for scope changes.</summary>
    public int ScopeRevision { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public enum CampaignInstallationStatus
{
    Included = 1,
    /// <summary>Taken out of the campaign by a person, with a reason; stays listed and reported (FR-060).</summary>
    Excluded = 2,
}

/// <summary>Why an installation entered the scope.</summary>
public static class InclusionReasons
{
    public const string InitialScope = "initial_scope";
    public const string AddedByUser = "added_by_user";
}

/// <summary>Reasons the system writes itself; a person's reason is free text.</summary>
public static class ExclusionReasons
{
    /// <summary>A release with the fault runs there, but confirmed data say that the fault cannot occur (docs/114 §6).</summary>
    public const string ConditionNotMet = "condition_not_met";

    /// <summary>The same installation, back in the scope: the data changed, grew old or their source lost its trust.</summary>
    public const string ConditionNoLongerExcludes = "condition_no_longer_excludes";
}

/// <summary>One installation's place in a campaign. Installations of the product with no row are signalled as new.</summary>
public sealed class CampaignInstallation : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid CampaignId { get; init; }
    public Guid InstallationId { get; init; }
    public CampaignInstallationStatus Status { get; set; }
    public required string InclusionReason { get; set; }
    public DateTimeOffset IncludedAt { get; set; }
    public int IncludedInRevision { get; set; }
    public DateTimeOffset? ExcludedAt { get; set; }
    public string? ExclusionReason { get; set; }

    /// <summary>The release this installation goes to, before the one of the campaign (ADR-049). It proves nothing; only evidence closes.</summary>
    public Guid? TargetReleaseId { get; set; }
}

/// <summary>Append-only history of scope changes: which installations, which revision, who and why.</summary>
public sealed class CampaignScopeEvent : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid CampaignId { get; init; }
    public int Revision { get; init; }
    /// <summary>created, included or excluded.</summary>
    public required string Action { get; init; }
    public List<Guid> InstallationIds { get; init; } = [];
    public string? Reason { get; init; }
    public Guid? ActorId { get; init; }
    public DateTimeOffset OccurredAt { get; init; }
}

public enum CampaignTaskType
{
    Analysis = 1,
    Contact = 2,
    /// <summary>The update itself happens outside Aftory (ADR-010).</summary>
    Update = 3,
    Verification = 4,
}

public enum CampaignTaskStatus
{
    Open = 1,
    InProgress = 2,
    Done = 3,
    Failed = 4,
    Cancelled = 5,
}

/// <summary>
/// A unit of work in a campaign (FR-061). Finishing a task is never evidence: only an observation changes the state of
/// an installation. Done, failed and cancelled are final; a retry is a new task.
/// </summary>
public sealed class CampaignTask : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid CampaignId { get; init; }
    public Guid? InstallationId { get; init; }
    public CampaignTaskType Type { get; init; }
    public required string Title { get; set; }
    public string? OwnerRef { get; set; }
    public DateTimeOffset? DueAt { get; set; }
    public CampaignTaskStatus Status { get; set; } = CampaignTaskStatus.Open;
    public string? Result { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    /// <summary>The approved plan that created this task, if any (FR-054).</summary>
    public Guid? PlanId { get; init; }
    /// <summary>The plan step (candidate id: action, or action/installation) this task carries out; unique among open tasks.</summary>
    public string? PlanCandidateId { get; init; }

    public static bool IsFinal(CampaignTaskStatus status) => status is CampaignTaskStatus.Done or CampaignTaskStatus.Failed or CampaignTaskStatus.Cancelled;
}

public enum CommunicationChannel
{
    Email = 1,
    Phone,
    Ticket,
    Meeting,
    Other,
}

/// <summary>
/// A record that someone talked to a customer about an installation (FR-062). Append-only. Aftory sends nothing itself,
/// and a record never confirms an update: only evidence does.
/// </summary>
public sealed class CampaignCommunication : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid CampaignId { get; init; }
    public Guid InstallationId { get; init; }
    public CommunicationChannel Channel { get; init; }
    /// <summary>A reference to the recipient (a role, a CRM contact id), not personal data.</summary>
    public string? RecipientRef { get; init; }
    public DateTimeOffset OccurredAt { get; init; }
    public required string Outcome { get; init; }
    public DateTimeOffset RecordedAt { get; init; }
    public Guid? RecordedBy { get; init; }
}

/// <summary>
/// An accepted risk for one installation in a campaign (FR-063): an administrative decision with a reason and an expiry,
/// reported apart from verified closure. It never changes the technical state of the installation.
/// </summary>
public sealed class CampaignWaiver : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid CampaignId { get; init; }
    public Guid InstallationId { get; init; }
    public required string Reason { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
    public DateTimeOffset GrantedAt { get; init; }
    public Guid? GrantedBy { get; init; }
    public DateTimeOffset? RevokedAt { get; set; }
    public Guid? RevokedBy { get; set; }
    public string? RevocationReason { get; set; }

    public bool InForceAt(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;
}

/// <summary>
/// Append-only history of a campaign's workflow status: each close and reopen with who (or the system), why, and a snapshot
/// of every installation's evaluated state at that moment (FR-063/064). The snapshot is what was known then, not a current state.
/// </summary>
public sealed class CampaignStatusEvent : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid CampaignId { get; init; }
    public CampaignStatus Status { get; init; }
    public CampaignStatus PreviousStatus { get; init; }
    public required string Reason { get; init; }
    /// <summary>Machine-readable reasons for a system reopen, for example installation_not_resolved or exception_expired.</summary>
    public List<string> Causes { get; init; } = [];
    public required string Snapshot { get; init; }
    public int ScopeRevision { get; init; }
    public int PolicyRevision { get; init; }
    public Guid? ActorId { get; init; }
    public DateTimeOffset OccurredAt { get; init; }
}

/// <summary>
/// A campaign report (FR-065): what the evidence showed for the campaign at one moment, frozen. The content is stored
/// byte for byte as it was generated, with its SHA-256, and every export is rendered from it, so CSV, JSON and HTML
/// of one report always agree and never pick up later evidence. Append-only.
/// </summary>
public sealed class CampaignReport : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid CampaignId { get; init; }
    public CampaignStatus CampaignStatus { get; init; }
    public int ScopeRevision { get; init; }
    public int PolicyRevision { get; init; }
    public DateTimeOffset EvaluatedAt { get; init; }
    public int Installations { get; init; }
    /// <summary>The report document as UTF-8 JSON text, exactly as generated (not jsonb, which would reorder it).</summary>
    public required string Content { get; init; }
    public required string ContentSha256 { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
}

/// <summary>
/// The stored evaluation of one installation in a report, addressable by id (GET /evaluations/{id}). Results are
/// otherwise computed at read time; this is the copy someone took out. Append-only.
/// </summary>
public sealed class ReportEvaluation : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid ReportId { get; init; }
    public Guid CampaignId { get; init; }
    public Guid InstallationId { get; init; }
    /// <summary>The subject of the campaign: one of the two is set.</summary>
    public Guid? VulnerabilityId { get; init; }
    public Guid? KnownIssueId { get; init; }
    public required string State { get; init; }
    public required string Reason { get; init; }
    public DateTimeOffset? ValidUntil { get; init; }
    public List<Guid> InputObservationIds { get; init; } = [];
    public List<Guid> AssessmentIds { get; init; } = [];
    public List<Guid> ReleaseIds { get; init; } = [];
    public int PolicyRevision { get; init; }
    public DateTimeOffset EvaluatedAt { get; init; }
}

/// <summary>
/// A customer evidence pack (PSCP-084): every campaign that reaches the customer's installations, frozen at one moment
/// with what was in scope, what was verified, when and by which evidence. Same rules as a campaign report: stored as the
/// exact JSON bytes with their SHA-256, append-only, renderings made from the stored bytes only.
/// </summary>
public sealed class CustomerEvidencePack : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid CustomerId { get; init; }
    public int Campaigns { get; init; }
    public int Installations { get; init; }
    public required string Content { get; init; }
    public required string ContentSha256 { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
}
