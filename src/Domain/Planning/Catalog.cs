// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;
using Aftory.Domain.InstalledBase;

namespace Aftory.Domain.Planning;

/// <summary>What kind of work an action is (WF-04 step 2). The type suggests what it can resolve; the operator decides.</summary>
public enum ActionType
{
    MonitoringRead = 1,
    ApiBulkRead,
    RuntimeMeasurement,
    IdentityVerification,
    CustomerReport,
    TopologyConfirmation,
    AssessmentReview,
}

/// <summary>
/// Once: one cost for every matching gap, as a bulk monitoring read (docs/05 §5). PerInstallation: the cost is paid
/// for each installation whose gaps it covers.
/// </summary>
public enum ActionCostMode
{
    Once = 1,
    PerInstallation,
}

/// <summary>
/// A way to obtain missing information (FR-051). Coverage is an expectation, never a result: only evidence changes a
/// state. Costs are the operator's estimate in minutes of work; waiting for a customer is kept apart.
/// </summary>
public sealed class CatalogAction : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public required string Name { get; set; }
    public ActionType Type { get; set; }
    public required string OwnerRef { get; set; }
    /// <summary>Gap resolutions this action can provide (wire names, e.g. measure_runtime).</summary>
    public List<string> Resolutions { get; set; } = [];
    public ActionCostMode CostMode { get; set; }
    public int ExpectedMinutes { get; set; }
    /// <summary>Calendar time spent waiting for someone else; not part of the cost.</summary>
    public int? WaitHours { get; set; }
    /// <summary>The action means contacting the customer; a contact ban or a plan without contact excludes it.</summary>
    public bool RequiresCustomerContact { get; set; }
    /// <summary>The result comes as a report from outside the platform, not through an evidence source.</summary>
    public bool OfflineReport { get; set; }
    /// <summary>Evidence source the action relies on; unavailable while that source is not active.</summary>
    public Guid? SourceId { get; set; }
    /// <summary>Target selector: empty means any.</summary>
    public Guid? ProductId { get; set; }
    public Guid? CustomerId { get; set; }
    public InstallationEnvironment? Environment { get; set; }
    public bool Active { get; set; } = true;
    /// <summary>Raised by every change; plans keep the revision they used (FR-055). Concurrency token.</summary>
    public int Revision { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Append-only history of an action: what changed in each revision, cost changes included.</summary>
public sealed class CatalogActionRevision : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid ActionId { get; init; }
    public int Revision { get; init; }
    /// <summary>Field name to [old, new] as wire values; empty for the first revision.</summary>
    public required string Changes { get; init; }
    public int ExpectedMinutes { get; init; }
    public Guid? ActorId { get; init; }
    public DateTimeOffset OccurredAt { get; init; }
}

public enum ConstraintKind
{
    /// <summary>The customer (or one installation) must not be contacted.</summary>
    NoCustomerContact = 1,
    /// <summary>An action cannot be used for a customer or an installation.</summary>
    ActionUnavailable,
}

/// <summary>A planning constraint (FR-051/052). Removed constraints stay as history.</summary>
public sealed class PlanningConstraint : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public ConstraintKind Kind { get; init; }
    public Guid? CustomerId { get; init; }
    public Guid? InstallationId { get; init; }
    public Guid? ActionId { get; init; }
    public required string Reason { get; init; }
    public DateTimeOffset? ValidUntil { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset? RemovedAt { get; set; }
    public Guid? RemovedBy { get; set; }
    public string? RemovalReason { get; set; }

    public bool InForceAt(DateTimeOffset now) => RemovedAt is null && (ValidUntil is null || ValidUntil > now);
}

public enum PlanStatus
{
    Computing = 1,
    Ready,
    Failed,
}

/// <summary>
/// A computed plan for a campaign (FR-052/053): parameters, a snapshot of its inputs with a digest, and the
/// result with its explanation. Written once when computed; a newer input makes it stale, never rewritten (FR-055).
/// Approving it and creating tasks comes with PSCP-033; nothing here changes any state of evidence.
/// </summary>
public sealed class CampaignPlan : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid CampaignId { get; init; }
    public PlanStatus Status { get; set; } = PlanStatus.Computing;
    public int? BudgetMinutes { get; init; }
    public bool AllowCustomerContact { get; init; }
    public bool AllowOfflineReports { get; init; }
    public Guid? JobId { get; set; }
    public string? Algorithm { get; set; }
    /// <summary>optimal or heuristic; never optimal without a finished exact search.</summary>
    public string? Mode { get; set; }
    public string? HeuristicReason { get; set; }
    public int? ExpectedMinutes { get; set; }
    public int? CoveredGaps { get; set; }
    public int? TotalGaps { get; set; }
    /// <summary>SHA-256 of the coverage input; a different digest now means the plan is stale.</summary>
    public string? InputDigest { get; set; }
    public string? Snapshot { get; set; }
    public string? Result { get; set; }
    public long? ElapsedMs { get; set; }
    public string? Failure { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset? ComputedAt { get; set; }
    /// <summary>Set once when an operator approves the plan and its tasks are created (FR-054).</summary>
    public DateTimeOffset? ApprovedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
}

/// <summary>
/// An approved plan across all running campaigns (PSCP-143): what was asked, what the solver saw and which tasks it became.
/// Written once, at approval; append-only. It changes no state of evidence.
/// </summary>
public sealed class CompanyPlan : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public int BudgetMinutes { get; init; }
    public bool AllowCustomerContact { get; init; }
    public bool AllowOfflineReports { get; init; }
    public required string Algorithm { get; init; }
    /// <summary>optimal or heuristic; never optimal without a finished exact search.</summary>
    public required string Mode { get; init; }
    public int ExpectedMinutes { get; init; }
    public int CoveredGaps { get; init; }
    public int TotalGaps { get; init; }
    public required string InputDigest { get; init; }
    public required string Snapshot { get; init; }
    public required string Result { get; init; }
    public DateTimeOffset ApprovedAt { get; init; }
    public Guid? ApprovedBy { get; init; }
}
