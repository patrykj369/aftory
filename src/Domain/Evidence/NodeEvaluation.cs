// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.Evidence;

/// <summary>What Aftory knows about the software running on one node (docs/05 §4.1, the evidence axis).</summary>
public enum NodeEvidenceState
{
    /// <summary>A current, verified runtime observation names the running release.</summary>
    VerifiedObservation = 1,
    /// <summary>The release is recognised, but a file changed under the process: someone has to look.</summary>
    ReviewRequired,
    /// <summary>The newest runtime observation does not identify a release.</summary>
    Unverified,
    /// <summary>The newest runtime observation is older than the policy's validity.</summary>
    Stale,
    /// <summary>Trusted observations in the conflict window disagree and no restart or change orders them.</summary>
    Conflict,
    /// <summary>A deployment, rollback or configuration change came after (or too close to) the newest observation.</summary>
    Invalidated,
    /// <summary>No usable runtime observation at all: a gap, never a result.</summary>
    Missing,
    /// <summary>The node is decommissioned and out of scope.</summary>
    Decommissioned,
}

/// <summary>Reasons behind a node evaluation, in wire spelling (docs/28).</summary>
public static class NodeEvaluationReasons
{
    public const string CurrentVerifiedObservation = "current_verified_observation";
    public const string FileChangedUnderProcess = "file_changed_under_process";
    public const string ReleaseNotRecognised = "release_not_recognised";
    public const string ObservationExpired = "observation_expired";
    public const string ContradictingObservations = "contradicting_observations";
    public const string ChangeAfterObservation = "change_after_observation";
    public const string OrderAmbiguous = "order_ambiguous";
    public const string NoRuntimeObservation = "no_runtime_observation";
    public const string UntrustedObservationsIgnored = "untrusted_observations_ignored";
    public const string NodeDecommissioned = "node_decommissioned";
}

/// <summary>
/// A recorded evaluation of one node (docs/05 §4.3 step 7): result, the observations it rests on, the policy revision,
/// the algorithm, what triggered it and until when it holds. Append-only; a new evaluation is written only when the
/// result changes. Reads never trust a stored row alone: the current state is computed again at read time (FR-046).
/// </summary>
public sealed class NodeEvaluation : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid NodeId { get; init; }
    public required string Algorithm { get; init; }
    public int PolicyRevision { get; init; }
    public NodeEvidenceState State { get; init; }
    public Guid? ReleaseId { get; init; }
    public DateTimeOffset? ValidUntil { get; init; }
    public List<string> Reasons { get; init; } = [];
    public List<Guid> InputObservationIds { get; init; } = [];
    public required string Trigger { get; init; }
    public DateTimeOffset EvaluatedAt { get; init; }
}
