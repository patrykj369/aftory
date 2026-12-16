// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.Evidence;

/// <summary>
/// What the ingest decided about an observation when it arrived. Pending is reserved for checks that run later
/// (PSCP-022 manifest recognition); rejected events are refused before anything is stored, so no row carries it today.
/// </summary>
public enum EvidenceValidation
{
    Pending = 1,
    Accepted,
    Quarantined,
    Rejected,
}

/// <summary>Why an observation went to quarantine, in wire spelling (docs/26).</summary>
public static class QuarantineReasons
{
    /// <summary>Neither a mapping of the source nor the registry knows the installation and node.</summary>
    public const string NodeUnknown = "node_unknown";
    /// <summary>The source's mapping points at a node of another installation than the event names.</summary>
    public const string IdentityMismatch = "identity_mismatch";
    /// <summary>The node is decommissioned; only a change event may still talk about it.</summary>
    public const string NodeDecommissioned = "node_decommissioned";
    /// <summary>observedAt is later than receivedAt plus the policy's future tolerance.</summary>
    public const string ObservedInFuture = "observed_in_future";
    /// <summary>processStartedAt is after observedAt: the clock or the measurement is wrong.</summary>
    public const string ProcessStartAfterObservation = "process_start_after_observation";
    /// <summary>A runtime observation by a method the evidence policy does not list.</summary>
    public const string MethodNotInPolicy = "method_not_in_policy";
}

/// <summary>
/// One observation or change as an integration sent it (FR-041). Append-only: nothing here is ever updated, a
/// correction is a new event. The tenant, source, receivedAt and the validation result come from the server; the
/// payload is kept canonically so a retry can be compared byte for byte (FR-070).
/// </summary>
public sealed class Observation : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid SourceId { get; init; }
    public required string EventId { get; init; }
    /// <summary>SHA-256 of the canonical JSON of the request body (idempotency, FR-070).</summary>
    public required string ContentHash { get; init; }
    public required string Kind { get; init; }
    public required string InstallationExternalId { get; init; }
    public required string NodeExternalId { get; init; }
    /// <summary>Resolved by <c>SourceDirectory</c>; null when the identifiers are unknown.</summary>
    public Guid? InstallationId { get; init; }
    public Guid? NodeId { get; init; }
    /// <summary>"identity" (the source's mapping) or "registry" (external ids of the installed base).</summary>
    public string? ResolvedVia { get; init; }
    public DateTimeOffset ObservedAt { get; init; }
    public DateTimeOffset ReceivedAt { get; init; }
    public DateTimeOffset? ProcessStartedAt { get; init; }
    public string? Method { get; init; }
    public string? ClaimedReleaseExternalId { get; init; }
    public EvidenceValidation Validation { get; init; }
    public List<string> ValidationReasons { get; init; } = [];
    /// <summary>The source's trust revision and the policy revision the event was judged under.</summary>
    public int SourceTrustRevision { get; init; }
    public int PolicyRevision { get; init; }
    /// <summary>The source credential that sent the event; null for a signed offline report (then <see cref="OfflineKeyId"/> is set).</summary>
    public Guid? CredentialId { get; init; }
    /// <summary>The registered key whose signature on the offline report was verified (FR-047, PSCP-062).</summary>
    public Guid? OfflineKeyId { get; init; }
    /// <summary>The member who uploaded the signed offline report; the key, not this person, vouches for the measurement.</summary>
    public Guid? SubmittedBy { get; init; }
    /// <summary>Canonical JSON of the request body as received.</summary>
    public required string Payload { get; init; }
    /// <summary>
    /// Set on the accepted copy an administrator made of a quarantined observation after fixing what put it there
    /// (a node mapping, the evidence policy; FR-074, docs/40). The quarantined original stays as it was.
    /// </summary>
    public Guid? RecheckOf { get; init; }
}
