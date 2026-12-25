// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Evidence;
using Aftory.Domain.InstalledBase;
using Aftory.Infrastructure.Evidence;

namespace Aftory.UnitTests;

/// <summary>Installation aggregation and atomic gaps (docs/05 §4.4, FR-033, FR-050, T-EV-05/06).</summary>
public class InstallationAggregatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Vulnerability = Guid.NewGuid();
    private static readonly Guid Installation = Guid.NewGuid();
    private static readonly Guid Release = Guid.NewGuid();

    private static NodeVerdict Node(OperationalState state, string reason, DateTimeOffset? validUntil = null, Guid? id = null)
    {
        var evidence = new NodeEngineResult(NodeEvidenceState.VerifiedObservation, Release, validUntil ?? Now.AddHours(20), [], [Guid.NewGuid()]);
        return new NodeVerdict(id ?? Guid.NewGuid(), evidence, state, reason, null);
    }

    private static NodeVerdict Fixed(DateTimeOffset? validUntil = null) => Node(OperationalState.Fixed, "assessment_fixed", validUntil);

    private static NodeVerdict NotAffected() => Node(OperationalState.NotAffected, "assessment_not_affected");

    private static NodeVerdict Missing() => Node(OperationalState.Unknown, "no_runtime_observation");

    private static TopologyAssessment Confirmed => new(TopologyState.Confirmed, [], []);

    private static InstallationResult Aggregate(TopologyAssessment topology, params NodeVerdict[] nodes) =>
        InstallationAggregator.Aggregate(Vulnerability, Installation, false, topology, null, nodes);

    [Fact]
    public void T_EV_06_every_node_fixed_with_a_confirmed_scope_is_fixed_with_inputs_and_the_earliest_validity()
    {
        var early = Fixed(Now.AddHours(3));
        var result = Aggregate(Confirmed, Fixed(), early, NotAffected());

        Assert.Equal(InstallationState.Fixed, result.State);
        Assert.Equal(Now.AddHours(3), result.ValidUntil);
        Assert.Equal(3, result.Inputs.Count);
        Assert.Empty(result.Gaps);
    }

    [Fact]
    public void The_scope_validity_bounds_the_result_when_it_lapses_first()
    {
        var result = InstallationAggregator.Aggregate(Vulnerability, Installation, false, Confirmed, Now.AddHours(1), [Fixed()]);

        Assert.Equal(Now.AddHours(1), result.ValidUntil);
    }

    [Fact]
    public void Only_not_affected_nodes_give_not_affected()
    {
        Assert.Equal(InstallationState.NotAffected, Aggregate(Confirmed, NotAffected(), NotAffected()).State);
    }

    [Fact]
    public void T_EV_05_an_affected_node_makes_the_installation_affected_and_the_other_gaps_stay_visible()
    {
        var silent = Missing();
        var result = Aggregate(new TopologyAssessment(TopologyState.Expired, [], []),
            Node(OperationalState.Affected, "assessment_affected"), silent, Fixed());

        Assert.Equal(InstallationState.Affected, result.State);
        Assert.Null(result.ValidUntil);
        Assert.Collection(result.Gaps.OrderBy(g => g.Reason, StringComparer.Ordinal),
            g => Assert.Equal((silent.NodeId, GapReasons.RuntimeObservationMissing, GapResolutions.MeasureRuntime), (g.NodeId, g.Reason, g.Resolution)),
            g => Assert.Equal(((Guid?)null, GapReasons.TopologyExpired, GapResolutions.ConfirmTopology), (g.NodeId, g.Reason, g.Resolution)));
    }

    [Fact]
    public void T_EV_05_an_incomplete_scope_is_partial_even_when_every_known_node_is_fixed()
    {
        var unlisted = Guid.NewGuid();
        var result = Aggregate(new TopologyAssessment(TopologyState.Incomplete, [unlisted], []), Fixed(), Fixed());

        Assert.Equal(InstallationState.Partial, result.State);
        Assert.Equal(GapReasons.TopologyIncomplete, result.Reason);
        var gap = Assert.Single(result.Gaps);
        Assert.Equal((unlisted, GapReasons.TopologyIncomplete), (gap.NodeId, gap.Reason));
    }

    [Theory]
    [InlineData(TopologyState.Unconfirmed, GapReasons.TopologyUnconfirmed)]
    [InlineData(TopologyState.Expired, GapReasons.TopologyExpired)]
    public void An_unconfirmed_or_expired_scope_is_partial_with_one_topology_gap(TopologyState state, string reason)
    {
        var result = Aggregate(new TopologyAssessment(state, [], []), Fixed());

        Assert.Equal(InstallationState.Partial, result.State);
        var gap = Assert.Single(result.Gaps);
        Assert.Null(gap.NodeId);
        Assert.Equal(reason, gap.Reason);
    }

    [Fact]
    public void T_EV_05_a_node_without_data_is_never_covered_by_the_others()
    {
        var result = Aggregate(Confirmed, Fixed(), Fixed(), Missing());

        Assert.Equal(InstallationState.Unknown, result.State);
        Assert.Equal("node_unknown", result.Reason);
        Assert.Single(result.Gaps);
    }

    [Fact]
    public void Unresolved_nodes_rank_conflict_over_unknown_over_stale_over_pending()
    {
        var pending = Node(OperationalState.Pending, "evidence_invalidated");
        var stale = Node(OperationalState.Stale, "evidence_stale");
        var conflict = Node(OperationalState.Conflict, "evidence_conflict");

        Assert.Equal(InstallationState.Conflict, Aggregate(Confirmed, pending, stale, Missing(), conflict).State);
        Assert.Equal(InstallationState.Unknown, Aggregate(Confirmed, pending, stale, Missing()).State);
        Assert.Equal(InstallationState.Stale, Aggregate(Confirmed, pending, stale, Fixed()).State);
        Assert.Equal(InstallationState.Pending, Aggregate(Confirmed, pending, Fixed()).State);
    }

    [Fact]
    public void No_node_in_scope_is_never_read_as_fixed()
    {
        var result = Aggregate(new TopologyAssessment(TopologyState.Incomplete, [], []),
            Node(OperationalState.OutOfScope, "node_decommissioned"));

        Assert.Equal(InstallationState.Partial, result.State);
        var gap = Assert.Single(result.Gaps);
        Assert.Null(gap.NodeId);
    }

    [Fact]
    public void A_decommissioned_installation_is_out_of_scope_without_gaps()
    {
        var result = InstallationAggregator.Aggregate(Vulnerability, Installation, true, new TopologyAssessment(TopologyState.Unconfirmed, [], []), null,
            [Missing()]);

        Assert.Equal(InstallationState.OutOfScope, result.State);
        Assert.Empty(result.Gaps);
    }

    [Theory]
    [InlineData(OperationalState.Unknown, "no_runtime_observation", GapReasons.RuntimeObservationMissing, GapResolutions.MeasureRuntime)]
    [InlineData(OperationalState.Unknown, "release_not_recognised", GapReasons.ReleaseNotRecognised, GapResolutions.RegisterOrIdentifyRelease)]
    [InlineData(OperationalState.Stale, "evidence_stale", GapReasons.ObservationStale, GapResolutions.MeasureRuntime)]
    [InlineData(OperationalState.Pending, "evidence_invalidated", GapReasons.ObservationInvalidated, GapResolutions.MeasureRuntime)]
    [InlineData(OperationalState.Conflict, "evidence_conflict", GapReasons.EvidenceConflict, GapResolutions.MeasureRuntime)]
    [InlineData(OperationalState.Pending, "evidence_needs_review", GapReasons.EvidenceNeedsReview, GapResolutions.RestartAndMeasure)]
    [InlineData(OperationalState.Unknown, "no_approved_assessment", GapReasons.AssessmentMissing, GapResolutions.ApproveAssessment)]
    [InlineData(OperationalState.Unknown, "assessment_unknown", GapReasons.AssessmentUnknown, GapResolutions.ReviseAssessment)]
    [InlineData(OperationalState.Unknown, "assessments_disagree", GapReasons.AssessmentsDisagree, GapResolutions.ReviseAssessment)]
    public void Each_unresolved_node_reason_gives_one_gap_with_a_resolution(OperationalState state, string reason, string gapReason, string resolution)
    {
        var gap = InstallationAggregator.NodeGap(Vulnerability, Installation, Node(state, reason));

        Assert.NotNull(gap);
        Assert.Equal((gapReason, resolution), (gap.Reason, gap.Resolution));
        // The release is named only where the gap is about its assessment.
        Assert.Equal(gapReason is GapReasons.AssessmentMissing or GapReasons.AssessmentUnknown or GapReasons.AssessmentsDisagree, gap.ReleaseId == Release);
    }

    [Theory]
    [InlineData(OperationalState.Affected)]
    [InlineData(OperationalState.Fixed)]
    [InlineData(OperationalState.NotAffected)]
    [InlineData(OperationalState.OutOfScope)]
    public void Decided_nodes_leave_no_gap(OperationalState state)
    {
        Assert.Null(InstallationAggregator.NodeGap(Vulnerability, Installation, Node(state, "x")));
    }

    [Fact]
    public void Gap_ids_are_stable_for_the_same_gap_and_differ_otherwise()
    {
        var node = Guid.NewGuid();
        var id = InstallationAggregator.GapId(Vulnerability, Installation, node, GapReasons.ObservationStale);

        Assert.Equal(id, InstallationAggregator.GapId(Vulnerability, Installation, node, GapReasons.ObservationStale));
        Assert.NotEqual(id, InstallationAggregator.GapId(Vulnerability, Installation, node, GapReasons.EvidenceConflict));
        Assert.NotEqual(id, InstallationAggregator.GapId(Guid.NewGuid(), Installation, node, GapReasons.ObservationStale));
        Assert.NotEqual(id, InstallationAggregator.GapId(Vulnerability, Installation, null, GapReasons.ObservationStale));
        Assert.Equal(8, id.Version);
    }

    [Fact]
    public void The_same_inputs_give_the_same_result_in_any_order()
    {
        var a = Missing();
        var b = Node(OperationalState.Stale, "evidence_stale");
        var first = Aggregate(Confirmed, a, b);
        var second = Aggregate(Confirmed, b, a);

        Assert.Equal(first.State, second.State);
        Assert.Equal(first.Gaps, second.Gaps);
    }
}
