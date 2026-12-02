// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.Campaigns;

/// <summary>Workflow status of a campaign (docs/05 §4.1): never a security state. Closing and reopening come with PSCP-034.</summary>
public enum CampaignStatus
{
    Open = 1,
    VerifiedClosed = 2,
    ClosedWithExceptions = 3,
    Reopened = 4,
}

/// <summary>
/// Coordination of the fix and its verification for one vulnerability of one product (FR-060). The scope is remembered
/// as revisions; the security state of each installation is always computed by the evidence engine, never stored here.
/// </summary>
public sealed class Campaign : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid ProductId { get; init; }
    public Guid VulnerabilityId { get; init; }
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
