// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.InstalledBase;

public enum CustomerStatus
{
    Active = 1,
    Archived = 2,
}

/// <summary>
/// Lifecycle of an installation or a node (FR-024). A withdrawal without evidence stays
/// <see cref="WithdrawalPending"/> and the unit stays in campaign scope; only a decommission backed
/// by evidence takes it out. Nothing is ever deleted.
/// </summary>
public enum UnitStatus
{
    Active = 1,
    WithdrawalPending = 2,
    Decommissioned = 3,
}

public enum InstallationEnvironment
{
    Production = 1,
    Staging = 2,
    Test = 3,
    Other = 4,
}

public enum NodeType
{
    Server = 1,
    Vm = 2,
    Container = 3,
    Workstation = 4,
    Other = 5,
}

public enum TopologySource
{
    CustomerConfirmation = 1,
    OperatorInventory = 2,
    Integration = 3,
}

/// <summary>A customer of the producer (FR-020). The name may be a pseudonym; matching uses only the external id.</summary>
public sealed class Customer : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public required string ExternalId { get; init; }
    public required string Name { get; set; }
    public string? CrmRef { get; set; }
    public CustomerStatus Status { get; set; } = CustomerStatus.Active;
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset? ArchivedAt { get; set; }
}

/// <summary>One deployment of one product at one customer (FR-020). Customer and product never change.</summary>
public sealed class Installation : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public required string ExternalId { get; init; }
    public Guid CustomerId { get; init; }
    public Guid ProductId { get; init; }
    public InstallationEnvironment Environment { get; set; }
    /// <summary>A reference to the person or team owning the update process, not a personal profile.</summary>
    public string? ProcessOwnerRef { get; set; }
    /// <summary>The product's update channel (docs/42); null means the lifecycle policy's default channel.</summary>
    public string? Channel { get; set; }
    public UnitStatus Status { get; set; } = UnitStatus.Active;
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset StatusChangedAt { get; set; }

    /// <summary>Only a decommission backed by evidence takes an installation out of scope (FR-024).</summary>
    public bool InScope => Status != UnitStatus.Decommissioned;
}

/// <summary>
/// One machine, VM or container of an installation (FR-021). Its identity never changes and evidence
/// for one node never counts for another.
/// </summary>
public sealed class Node : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid InstallationId { get; init; }
    /// <summary>Unique within the installation.</summary>
    public required string ExternalId { get; init; }
    public NodeType Type { get; set; }
    public string? Role { get; set; }

    // The version a person says runs here (PSCP-163). It is a declaration, never evidence: no evaluation reads it, and every
    // change of it stays in InstalledBaseEvent.
    /// <summary>The declared version as a registered release of the installation's product; excludes <see cref="DeclaredVersion"/>.</summary>
    public Guid? DeclaredReleaseId { get; set; }
    /// <summary>The declared version in the person's words, when no registered release fits.</summary>
    public string? DeclaredVersion { get; set; }
    /// <summary>The day the declared version was installed, when known.</summary>
    public DateOnly? DeclaredInstalledOn { get; set; }
    public DateTimeOffset? DeclaredAt { get; set; }
    public Guid? DeclaredBy { get; set; }

    public UnitStatus Status { get; set; } = UnitStatus.Active;
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset StatusChangedAt { get; set; }

    public bool InScope => Status != UnitStatus.Decommissioned;
}

/// <summary>
/// An explicit confirmation of which nodes an installation has (FR-022): who said so, when, and
/// until when it holds. Immutable; a new confirmation is a new revision.
/// </summary>
public sealed class TopologyObservation : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid InstallationId { get; init; }
    public int Revision { get; init; }
    public TopologySource Source { get; init; }
    public DateTimeOffset ConfirmedAt { get; init; }
    public DateTimeOffset? ValidUntil { get; init; }
    public string? Note { get; init; }
    public DateTimeOffset RecordedAt { get; init; }
    public Guid? RecordedBy { get; init; }
    public List<TopologyObservationNode> Nodes { get; init; } = [];
}

public sealed class TopologyObservationNode : ITenantOwned
{
    public Guid TenantId { get; init; }
    public Guid ObservationId { get; init; }
    public Guid NodeId { get; init; }
}

/// <summary>
/// Append-only history of customers, installations and nodes (FR-024): what changed, why, and on
/// what evidence. The audit log records the same actions for security; this is the business record.
/// </summary>
public sealed class InstalledBaseEvent : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    /// <summary>customer, installation or node.</summary>
    public required string SubjectType { get; init; }
    public Guid SubjectId { get; init; }
    /// <summary>The installation the subject belongs to (itself for an installation); null for a customer.</summary>
    public Guid? InstallationId { get; init; }
    /// <summary>created, updated, archived, reactivated, withdrawal_requested, decommissioned, reinstated, topology_confirmed, version_declared.</summary>
    public required string Kind { get; init; }
    public string? Reason { get; init; }
    public string? Evidence { get; init; }
    /// <summary>JSON object of changed fields: {"field": {"from": .., "to": ..}}.</summary>
    public string? Changes { get; init; }
    public DateTimeOffset OccurredAt { get; init; }
    public Guid? ActorId { get; init; }
}

public enum InstallationImportStatus
{
    /// <summary>Validated and waiting for a decision; nothing is written to the installed base.</summary>
    Previewed = 1,
    /// <summary>Commit accepted; the job is applying it.</summary>
    Committing = 2,
    Committed = 3,
    /// <summary>The data changed after the preview and the import no longer validates; nothing was written.</summary>
    Failed = 4,
}

/// <summary>
/// One CSV import (FR-023): the original files (raw storage, by SHA-256), the preview with every
/// row error and planned change, and, after commit, the report of what was written.
/// </summary>
public sealed class InstallationImport : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public InstallationImportStatus Status { get; set; }
    public string? CustomersSha256 { get; init; }
    public string? InstallationsSha256 { get; init; }
    public string? NodesSha256 { get; init; }
    public string? EnvironmentSha256 { get; init; }
    /// <summary>JSON: {"new": n, "unchanged": n, "changed": n, "rejected": n}.</summary>
    public required string Counts { get; set; }
    public int ErrorCount { get; set; }
    /// <summary>JSON array of row errors (first 1000).</summary>
    public required string Errors { get; set; }
    /// <summary>JSON array of planned changes (first 500).</summary>
    public required string Changes { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    /// <summary>The CRM/ITSM source that sent the files (PSCP-064); null for an upload by a person.</summary>
    public Guid? SourceId { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
    public Guid? JobId { get; set; }
    public Guid? CommittedBy { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}
