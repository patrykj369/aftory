// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Evidence;
using Aftory.Domain.Findings;

namespace Aftory.Infrastructure.Evidence;

/// <summary>
/// One accepted observation of a node, as the engine needs it. <c>ChangeType</c> is the type of a change event, or
/// "deployment" for a succeeded pipeline deployment, otherwise null. <c>Trusted</c> means the source is active now and
/// still has the node in scope (T-EV-09: lost trust drops its observations).
/// </summary>
public sealed record EngineObservation(
    Guid Id,
    string Kind,
    DateTimeOffset ObservedAt,
    DateTimeOffset ReceivedAt,
    DateTimeOffset? ProcessStartedAt,
    Guid? ReleaseId,
    EvidenceQuality? Quality,
    string? ChangeType,
    bool Trusted);

public sealed record NodeEngineResult(
    NodeEvidenceState State,
    Guid? ReleaseId,
    DateTimeOffset? ValidUntil,
    IReadOnlyList<string> Reasons,
    IReadOnlyList<Guid> Inputs);

/// <summary>The state of one vulnerability on one node (docs/05 §4.1, the operational axis).</summary>
public enum OperationalState
{
    Affected = 1,
    Fixed,
    NotAffected,
    Pending,
    Stale,
    Conflict,
    Unknown,
    OutOfScope,
}

/// <summary>
/// Node engine v1 (docs/05 §4.3, FR-044–046). Deterministic: the same observations, policy and time give the same
/// result. It never resolves contradictions by last-write-wins and never lets an unclear order end in a confirmed state.
/// </summary>
public static class NodeEngine
{
    public const string Algorithm = "node-engine-v1";

    public static NodeEngineResult Evaluate(IReadOnlyList<EngineObservation> observations, Domain.Evidence.EvidencePolicy policy, bool decommissioned,
        DateTimeOffset now)
    {
        if (decommissioned)
        {
            return new(NodeEvidenceState.Decommissioned, null, null, [NodeEvaluationReasons.NodeDecommissioned], []);
        }

        var notes = observations.Any(o => !o.Trusted) ? new[] { NodeEvaluationReasons.UntrustedObservationsIgnored } : [];
        var trusted = observations.Where(o => o.Trusted).ToList();
        // A signed offline report reaches the engine only when the policy lets signed reports count (NodeEvaluator, PSCP-062).
        var runtime = trusted.Where(o => o.Kind is EvidenceKinds.Runtime or EvidenceKinds.OfflineRuntime && o.Quality is not null)
            .OrderByDescending(o => o.ObservedAt).ThenByDescending(o => o.ReceivedAt).ThenByDescending(o => o.Id).ToList();
        if (runtime.Count == 0)
        {
            return new(NodeEvidenceState.Missing, null, null, [NodeEvaluationReasons.NoRuntimeObservation, .. notes], []);
        }

        var validity = TimeSpan.FromHours(policy.RuntimeValidityHours);
        var tolerance = TimeSpan.FromSeconds(policy.FutureToleranceSeconds);
        var latest = runtime[0];
        var validUntil = latest.ObservedAt + validity;

        // Step 2: the newest change must lie clearly before the newest observation. Within the clock tolerance the order is
        // not documented, and an unclear order never ends in a confirmed state (FR-044).
        var change = trusted.Where(o => o.ChangeType is not null).OrderByDescending(o => o.ObservedAt).ThenByDescending(o => o.Id).FirstOrDefault();
        if (change is not null && change.ObservedAt > latest.ObservedAt - tolerance)
        {
            var reason = change.ObservedAt > latest.ObservedAt + tolerance ? NodeEvaluationReasons.ChangeAfterObservation : NodeEvaluationReasons.OrderAmbiguous;
            return new(NodeEvidenceState.Invalidated, latest.ReleaseId, null, [reason, .. notes], [latest.Id, change.Id]);
        }

        // Step 3: an expired observation proves nothing about now (FR-046).
        if (validUntil <= now)
        {
            return new(NodeEvidenceState.Stale, latest.ReleaseId, validUntil, [NodeEvaluationReasons.ObservationExpired, .. notes], [latest.Id]);
        }

        // Step 4: contradicting trusted observations close to the newest one, not separated by a restart or a change.
        var window = TimeSpan.FromMinutes(policy.ConflictWindowMinutes);
        var contradicting = runtime.Skip(1)
            .Where(o => latest.ObservedAt - o.ObservedAt <= window && o.ObservedAt + validity > now)
            .Where(o => change is null || o.ObservedAt > change.ObservedAt)
            .Where(o => o.ReleaseId != latest.ReleaseId)
            .Where(o => !SeparatedByRestart(o, latest))
            .ToList();
        if (contradicting.Count > 0)
        {
            return new(NodeEvidenceState.Conflict, null, validUntil, [NodeEvaluationReasons.ContradictingObservations, .. notes],
                [latest.Id, .. contradicting.Select(o => o.Id)]);
        }

        // Step 5: the newest observation decides, by its quality.
        return latest.Quality switch
        {
            EvidenceQuality.VerifiedObservation => new(NodeEvidenceState.VerifiedObservation, latest.ReleaseId, validUntil,
                [NodeEvaluationReasons.CurrentVerifiedObservation, .. notes], [latest.Id]),
            EvidenceQuality.ReviewRequired => new(NodeEvidenceState.ReviewRequired, latest.ReleaseId, validUntil,
                [NodeEvaluationReasons.FileChangedUnderProcess, .. notes], [latest.Id]),
            _ => new(NodeEvidenceState.Unverified, null, validUntil, [NodeEvaluationReasons.ReleaseNotRecognised, .. notes], [latest.Id]),
        };
    }

    /// <summary>
    /// Step 6: the state of one vulnerability on the node, from the node's evidence and the release's approved assessment.
    /// Only a verified observation with an approved assessment gives fixed or not affected; a vulnerable release
    /// recognised by its artifacts is affected even when a file changed under the process.
    /// </summary>
    public static (OperationalState State, string Reason) Operational(NodeEngineResult node, EffectiveAssessment? assessment) =>
        node.State == NodeEvidenceState.VerifiedObservation && assessment is { Disagree: true }
            ? (OperationalState.Unknown, "assessments_disagree")
            : Operational(node, assessment?.Outcome);

    /// <summary>The same for the outcome that counts, whatever the number of identifiers behind it.</summary>
    public static (OperationalState State, string Reason) Operational(NodeEngineResult node, AssessmentOutcome? approvedOutcome) => node.State switch
    {
        NodeEvidenceState.VerifiedObservation => approvedOutcome switch
        {
            AssessmentOutcome.Fixed => (OperationalState.Fixed, "assessment_fixed"),
            AssessmentOutcome.NotAffected => (OperationalState.NotAffected, "assessment_not_affected"),
            AssessmentOutcome.Affected => (OperationalState.Affected, "assessment_affected"),
            AssessmentOutcome.Unknown => (OperationalState.Unknown, "assessment_unknown"),
            _ => (OperationalState.Unknown, "no_approved_assessment"),
        },
        NodeEvidenceState.ReviewRequired => approvedOutcome == AssessmentOutcome.Affected
            ? (OperationalState.Affected, "assessment_affected")
            : (OperationalState.Pending, "evidence_needs_review"),
        NodeEvidenceState.Invalidated => (OperationalState.Pending, "evidence_invalidated"),
        NodeEvidenceState.Stale => (OperationalState.Stale, "evidence_stale"),
        NodeEvidenceState.Conflict => (OperationalState.Conflict, "evidence_conflict"),
        NodeEvidenceState.Decommissioned => (OperationalState.OutOfScope, "node_decommissioned"),
        NodeEvidenceState.Missing => (OperationalState.Unknown, "no_runtime_observation"),
        _ => (OperationalState.Unknown, "release_not_recognised"),
    };

    /// <summary>
    /// The result <see cref="Evaluate"/> gives at <paramref name="now"/> for the same observations and policy, derived from
    /// a result recorded earlier, or null when that cannot be known without the observations (PSCP-065). Time changes a
    /// recorded result in one way only that can be derived: the newest observation expires at <c>ValidUntil</c> and the
    /// node turns stale (FR-046). A conflict can also end when its older observations expire, and an unrecognised
    /// observation turns stale with a release the record does not keep; both are left to <see cref="Evaluate"/>.
    /// The caller guarantees that nothing else changed since the record: no new observation, trust, scope or policy.
    /// </summary>
    public static NodeEngineResult? Project(NodeEngineResult recorded, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(recorded);
        switch (recorded.State)
        {
            case NodeEvidenceState.Missing or NodeEvidenceState.Invalidated or NodeEvidenceState.Stale or NodeEvidenceState.Decommissioned:
                return recorded;
            case NodeEvidenceState.VerifiedObservation or NodeEvidenceState.ReviewRequired or NodeEvidenceState.Unverified
                when recorded.ValidUntil is { } until && until > now:
                return recorded;
            case NodeEvidenceState.VerifiedObservation or NodeEvidenceState.ReviewRequired
                when recorded.ValidUntil is { } until && recorded.Inputs.Count > 0:
                var notes = recorded.Reasons.Contains(NodeEvaluationReasons.UntrustedObservationsIgnored)
                    ? new[] { NodeEvaluationReasons.UntrustedObservationsIgnored } : [];
                return new(NodeEvidenceState.Stale, recorded.ReleaseId, until, [NodeEvaluationReasons.ObservationExpired, .. notes], [recorded.Inputs[0]]);
            default:
                return null;
        }
    }

    /// <summary>
    /// How early a reported processStartedAt may be: on Linux the kernel's boot time has whole seconds (docs/39), so a
    /// process can be reported up to one second before it really started.
    /// </summary>
    public static readonly TimeSpan ProcessStartResolution = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The older observation came before the process of the newest one started: a restart lies between them. Within the
    /// resolution of the start time this holds only for an observation of another, earlier started process, so a restart
    /// right after a heartbeat (found by the lab E2E, PSCP-044) is a restart and not a 60-minute conflict, while two
    /// processes running side by side still disagree.
    /// </summary>
    private static bool SeparatedByRestart(EngineObservation older, EngineObservation latest) =>
        latest.ProcessStartedAt is { } started && (started > older.ObservedAt
            || (older.ProcessStartedAt is { } before && before < started && started + ProcessStartResolution > older.ObservedAt));
}
