// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Evidence;
using Aftory.Domain.Findings;
using Aftory.Infrastructure.Evidence;

namespace Aftory.UnitTests;

/// <summary>Node engine v1 (docs/05 §4.3, FR-044–046, T-EV-04/07–09).</summary>
public class NodeEngineTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly EvidencePolicy Policy = EvidencePolicies.Default(Guid.NewGuid()); // 24 h, 300 s, 60 min
    private static readonly Guid B101 = Guid.NewGuid();
    private static readonly Guid B102 = Guid.NewGuid();

    private static EngineObservation Runtime(TimeSpan ago, Guid? release, EvidenceQuality quality = EvidenceQuality.VerifiedObservation,
        TimeSpan? startedAgo = null, bool trusted = true) =>
        new(Guid.NewGuid(), EvidenceKinds.Runtime, Now - ago, Now - ago, Now - (startedAgo ?? ago + TimeSpan.FromHours(1)), release, quality, null, trusted);

    private static EngineObservation Change(TimeSpan ago, string type = "deployment", string kind = EvidenceKinds.Change) =>
        new(Guid.NewGuid(), kind, Now - ago, Now - ago, null, null, EvidenceQuality.NotEvidence, type, true);

    private static NodeEngineResult Evaluate(params EngineObservation[] observations) => NodeEngine.Evaluate(observations, Policy, false, Now);

    private static TimeSpan Min(double m) => TimeSpan.FromMinutes(m);

    [Fact]
    public void A_current_verified_observation_names_the_release_and_holds_for_the_policy_validity()
    {
        var o = Runtime(Min(10), B102);

        var r = Evaluate(o);

        Assert.Equal((NodeEvidenceState.VerifiedObservation, B102, Now - Min(10) + TimeSpan.FromHours(24)), (r.State, r.ReleaseId, r.ValidUntil));
        Assert.Equal([o.Id], r.Inputs);
    }

    [Fact]
    public void No_runtime_observation_is_a_gap_and_downloads_or_declarations_do_not_fill_it()
    {
        var r = Evaluate(Change(Min(5), "deployment"),
            new EngineObservation(Guid.NewGuid(), EvidenceKinds.Manual, Now, Now, null, null, EvidenceQuality.NotEvidence, null, true));

        Assert.Equal(NodeEvidenceState.Missing, r.State);
        Assert.Equal([NodeEvaluationReasons.NoRuntimeObservation], r.Reasons);
    }

    [Theory]
    [InlineData(23.9, NodeEvidenceState.VerifiedObservation)]
    [InlineData(24, NodeEvidenceState.Stale)]
    [InlineData(48, NodeEvidenceState.Stale)]
    public void An_observation_older_than_the_validity_is_stale_whatever_was_recorded(double hoursAgo, NodeEvidenceState expected)
    {
        // T-EV-07: the read computes again, so no worker is needed for an expired observation to stop counting.
        Assert.Equal(expected, Evaluate(Runtime(TimeSpan.FromHours(hoursAgo), B102)).State);
    }

    [Fact]
    public void A_deployment_or_rollback_after_the_observation_invalidates_it_until_a_new_measurement()
    {
        var measured = Runtime(Min(30), B102);
        var rollback = Change(Min(10), "rollback");
        var remeasured = Runtime(Min(5), B101);

        var after = Evaluate(measured, rollback);
        var again = Evaluate(measured, rollback, remeasured);

        // T-EV-08
        Assert.Equal((NodeEvidenceState.Invalidated, NodeEvaluationReasons.ChangeAfterObservation), (after.State, after.Reasons[0]));
        Assert.Equal([measured.Id, rollback.Id], after.Inputs);
        Assert.Equal((NodeEvidenceState.VerifiedObservation, B101), (again.State, again.ReleaseId));
    }

    [Fact]
    public void A_succeeded_pipeline_deployment_counts_as_a_change()
    {
        var r = Evaluate(Runtime(Min(30), B102), Change(Min(10), "deployment", EvidenceKinds.Pipeline));

        Assert.Equal(NodeEvidenceState.Invalidated, r.State);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-299)] // change 299 s before the observation: inside the clock tolerance
    [InlineData(299)]
    public void A_change_too_close_to_the_observation_makes_the_order_ambiguous_and_never_verified(int changeSecondsAfter)
    {
        var observed = Runtime(Min(30), B102);
        var change = Change(Min(30) - TimeSpan.FromSeconds(changeSecondsAfter));

        var r = Evaluate(observed, change);

        Assert.Equal(NodeEvidenceState.Invalidated, r.State);
        Assert.Equal(NodeEvaluationReasons.OrderAmbiguous, r.Reasons[0]);
    }

    [Fact]
    public void A_change_clearly_before_the_observation_does_not_matter()
    {
        Assert.Equal(NodeEvidenceState.VerifiedObservation, Evaluate(Change(Min(40)), Runtime(Min(30), B102)).State);
    }

    [Fact]
    public void Contradicting_observations_in_the_window_without_a_restart_are_a_conflict_not_last_write_wins()
    {
        // T-EV-04: two trusted sources disagree, the same process was running for both.
        var older = Runtime(Min(20), B101, startedAgo: TimeSpan.FromHours(3));
        var newer = Runtime(Min(10), B102, startedAgo: TimeSpan.FromHours(3));

        var r = Evaluate(older, newer);

        Assert.Equal(NodeEvidenceState.Conflict, r.State);
        Assert.Null(r.ReleaseId);
        Assert.Equal([newer.Id, older.Id], r.Inputs);
    }

    [Fact]
    public void A_restart_between_two_observations_orders_them()
    {
        var older = Runtime(Min(20), B101, startedAgo: TimeSpan.FromHours(3));
        var newer = Runtime(Min(10), B102, startedAgo: Min(15));

        Assert.Equal((NodeEvidenceState.VerifiedObservation, B102), (Evaluate(older, newer).State, Evaluate(older, newer).ReleaseId));
    }

    [Fact]
    public void A_restart_right_after_a_heartbeat_is_a_restart_although_the_start_time_reads_up_to_a_second_early()
    {
        // PSCP-044 lab E2E: the old process's last heartbeat, then a restart 0.3 s later; Linux reports the new start 0.8 s early.
        var heartbeat = Runtime(Min(10), B101, startedAgo: TimeSpan.FromHours(3));
        var restarted = Runtime(Min(9), B102, startedAgo: Min(10) + TimeSpan.FromSeconds(0.5));

        Assert.Equal((NodeEvidenceState.VerifiedObservation, B102), (Evaluate(heartbeat, restarted).State, Evaluate(heartbeat, restarted).ReleaseId));
    }

    [Fact]
    public void Within_the_start_time_resolution_the_same_process_or_one_running_beside_still_disagrees()
    {
        // The same process said b101 just after the reported start: no restart lies between, so this stays a conflict.
        var same = Runtime(Min(10), B101, startedAgo: Min(10) + TimeSpan.FromSeconds(0.5));
        var newer = Runtime(Min(9), B102, startedAgo: Min(10) + TimeSpan.FromSeconds(0.5));
        Assert.Equal(NodeEvidenceState.Conflict, Evaluate(same, newer).State);

        // An earlier started process observed 1.5 s after the new start runs beside it: a conflict, as before.
        var beside = Runtime(Min(10) - TimeSpan.FromSeconds(1.5), B101, startedAgo: TimeSpan.FromHours(3));
        var started = Runtime(Min(9), B102, startedAgo: Min(10));
        Assert.Equal(NodeEvidenceState.Conflict, Evaluate(beside, started).State);
    }

    [Fact]
    public void Disagreement_outside_the_conflict_window_is_history_not_conflict()
    {
        var r = Evaluate(Runtime(TimeSpan.FromHours(3), B101, startedAgo: TimeSpan.FromHours(5)), Runtime(Min(10), B102, startedAgo: TimeSpan.FromHours(5)));

        Assert.Equal(NodeEvidenceState.VerifiedObservation, r.State);
    }

    [Fact]
    public void A_newer_unrecognised_or_swapped_observation_hides_an_older_verified_one()
    {
        var verified = Runtime(TimeSpan.FromHours(2), B102);

        Assert.Equal(NodeEvidenceState.Unverified, Evaluate(verified, Runtime(Min(5), null, EvidenceQuality.Unverified, startedAgo: Min(30))).State);
        Assert.Equal((NodeEvidenceState.ReviewRequired, B102),
            (Evaluate(verified, Runtime(Min(5), B102, EvidenceQuality.ReviewRequired)).State, Evaluate(verified, Runtime(Min(5), B102, EvidenceQuality.ReviewRequired)).ReleaseId));
    }

    [Fact]
    public void Observations_from_a_source_that_lost_trust_are_ignored_and_the_result_says_so()
    {
        // T-EV-09
        var r = Evaluate(Runtime(Min(10), B102, trusted: false));

        Assert.Equal(NodeEvidenceState.Missing, r.State);
        Assert.Contains(NodeEvaluationReasons.UntrustedObservationsIgnored, r.Reasons);
    }

    [Fact]
    public void A_decommissioned_node_is_out_of_scope()
    {
        var r = NodeEngine.Evaluate([Runtime(Min(10), B102)], Policy, true, Now);

        Assert.Equal(NodeEvidenceState.Decommissioned, r.State);
        Assert.Equal(OperationalState.OutOfScope, NodeEngine.Operational(r, AssessmentOutcome.Affected).State);
    }

    [Theory]
    [InlineData(AssessmentOutcome.Fixed, OperationalState.Fixed)]
    [InlineData(AssessmentOutcome.NotAffected, OperationalState.NotAffected)]
    [InlineData(AssessmentOutcome.Affected, OperationalState.Affected)]
    [InlineData(AssessmentOutcome.Unknown, OperationalState.Unknown)]
    [InlineData(null, OperationalState.Unknown)]
    public void A_verified_node_takes_the_approved_assessment_of_its_release(AssessmentOutcome? outcome, OperationalState expected)
    {
        Assert.Equal(expected, NodeEngine.Operational(Evaluate(Runtime(Min(10), B102)), outcome).State);
    }

    [Fact]
    public void Fixed_needs_verified_evidence_but_a_vulnerable_release_shows_through_a_review()
    {
        var review = Evaluate(Runtime(Min(10), B101, EvidenceQuality.ReviewRequired));
        var stale = Evaluate(Runtime(TimeSpan.FromHours(30), B102));
        var invalidated = Evaluate(Runtime(Min(30), B102), Change(Min(10), "rollback"));

        Assert.Equal(OperationalState.Affected, NodeEngine.Operational(review, AssessmentOutcome.Affected).State);
        Assert.Equal(OperationalState.Pending, NodeEngine.Operational(review, AssessmentOutcome.Fixed).State);
        Assert.Equal(OperationalState.Stale, NodeEngine.Operational(stale, AssessmentOutcome.Fixed).State);
        Assert.Equal(OperationalState.Pending, NodeEngine.Operational(invalidated, AssessmentOutcome.Fixed).State);
    }

    [Fact]
    public void The_result_is_deterministic_for_the_same_inputs_in_any_order()
    {
        var a = Runtime(Min(20), B101, startedAgo: TimeSpan.FromHours(3));
        var b = Runtime(Min(10), B102, startedAgo: TimeSpan.FromHours(3));
        var c = Change(TimeSpan.FromHours(2));

        Assert.Equal(Evaluate(a, b, c), Evaluate(c, b, a), new ResultComparer());
    }

    private sealed class ResultComparer : IEqualityComparer<NodeEngineResult>
    {
        public bool Equals(NodeEngineResult? x, NodeEngineResult? y) =>
            x!.State == y!.State && x.ReleaseId == y.ReleaseId && x.ValidUntil == y.ValidUntil && x.Reasons.SequenceEqual(y.Reasons) && x.Inputs.SequenceEqual(y.Inputs);

        public int GetHashCode(NodeEngineResult obj) => obj.State.GetHashCode();
    }
}
