// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.Evidence;

/// <summary>What feeds observations into Aftory. Descriptive only: trust comes from scope, kinds and policy (FR-040).</summary>
public enum SourceType
{
    Collector = 1,
    Pipeline,
    Monitoring,
    Other,
}

/// <summary>
/// A new source is pending: it can prove who it is but nothing it sends counts. An administrator
/// activates it after naming its scope; suspended keeps credentials but refuses observations;
/// revoked is final.
/// </summary>
public enum SourceStatus
{
    Pending = 1,
    Active,
    Suspended,
    Revoked,
}

/// <summary>Observation kinds of the ingest contract (docs/06 §4), in their wire spelling.</summary>
public static class EvidenceKinds
{
    public const string Runtime = "runtime";
    public const string OfflineRuntime = "offline-runtime";
    public const string Pipeline = "pipeline";
    public const string Download = "download";
    public const string Manual = "manual";
    public const string Change = "change";

    /// <summary>
    /// Not evidence: customers, installations and nodes from a CRM, ITSM or CMDB (PSCP-064, docs/62). Never accepted as an
    /// ingest event; it only lets the source send the installed-base CSV files, which become an import preview.
    /// </summary>
    public const string InstalledBase = "installed-base";

    /// <summary>
    /// Not evidence of a release either: versions of what an installation runs on, for example from a CMDB (PSCP-182, docs/115 §4).
    /// Sent to its own route, never as an ingest event; it needs a scope of installations or servers like evidence does.
    /// </summary>
    public const string Environment = "environment";

    public static readonly IReadOnlyList<string> All = [Runtime, OfflineRuntime, Pipeline, Download, Manual, Change, InstalledBase, Environment];

    /// <summary>Kinds that describe nodes and so need a scope of installations or nodes.</summary>
    public static bool IsEvidence(string kind) => kind != InstalledBase && IsKnown(kind);

    public static bool IsKnown(string kind) => All.Contains(kind, StringComparer.Ordinal);
}

public sealed class Source : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public required string Name { get; set; }
    public SourceType Type { get; set; }
    public string? Description { get; set; }
    public SourceStatus Status { get; set; } = SourceStatus.Pending;
    /// <summary>Wire names from <see cref="EvidenceKinds"/>; empty means nothing is accepted.</summary>
    public List<string> AllowedKinds { get; set; } = [];
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset StatusChangedAt { get; set; }
    public Guid? StatusChangedBy { get; set; }
    public string? StatusReason { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }
    /// <summary>Raised on every change of scope, kinds or status; observations remember the revision they were judged under.</summary>
    public int TrustRevision { get; set; } = 1;
    /// <summary>
    /// With <see cref="EvidenceKinds.InstalledBase"/>: an import this source sends is committed at once when its preview has
    /// no errors. Off by default: a person reviews every preview (PSCP-064).
    /// </summary>
    public bool ApplyInstalledBase { get; set; }
}

/// <summary>One scope entry: a whole installation (every node of it) or a single node.</summary>
public sealed class SourceScopeEntry : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid SourceId { get; init; }
    public Guid InstallationId { get; init; }
    public Guid? NodeId { get; init; }
    public DateTimeOffset AddedAt { get; init; }
    public Guid? AddedBy { get; init; }
}

/// <summary>
/// The source's own name for a node (for example a host GUID from a collector) mapped to a registry node by an
/// administrator. A source never creates mappings itself. Removing one keeps the row for the record.
/// </summary>
public sealed class SourceNodeIdentity : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid SourceId { get; init; }
    public required string ExternalRef { get; init; }
    public Guid NodeId { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset? RemovedAt { get; set; }
    public Guid? RemovedBy { get; set; }
}

/// <summary>A bearer secret of a source. Only the SHA-256 of the token is stored; the token is shown once.</summary>
public sealed class SourceCredential : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid SourceId { get; init; }
    /// <summary>First characters of the token, so people can tell credentials apart.</summary>
    public required string Prefix { get; init; }
    public required string TokenHash { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public Guid? RevokedBy { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }

    public bool IsUsable(DateTimeOffset now) => RevokedAt is null && (ExpiresAt is null || ExpiresAt > now);
}

/// <summary>
/// Tenant-wide evidence policy, append-only by revision: how long a runtime observation stays valid, how far in the
/// future a timestamp may be, the window for conflicting observations and which runtime methods count (FR-040/044).
/// </summary>
public sealed class EvidencePolicy : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public int Revision { get; init; }
    public int RuntimeValidityHours { get; init; }
    public int FutureToleranceSeconds { get; init; }
    public int ConflictWindowMinutes { get; init; }
    public List<string> RuntimeMethods { get; init; } = [];
    /// <summary>
    /// Whether an offline-runtime report with a verified signature of a registered key may count like runtime evidence
    /// (FR-047, PSCP-062). Off by default: a signature proves who signed, not that the measurement is true.
    /// </summary>
    public bool SignedOfflineReports { get; init; }
    public string? Note { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }

    public static class Defaults
    {
        public const int RuntimeValidityHours = 24;
        public const int FutureToleranceSeconds = 300;
        public const int ConflictWindowMinutes = 60;
        public static readonly IReadOnlyList<string> RuntimeMethods = ["application-runtime-manifest-v1", "operator-process-memory-v1", "collector-sdk-in-process-v1"];
    }
}
