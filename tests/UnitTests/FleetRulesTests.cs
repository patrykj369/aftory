// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Evidence;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Products;

namespace Aftory.UnitTests;

/// <summary>Fleet rules (FR-026/028, T-FLEET-02/03, docs/43): gaps are never consistency, mixes are rollouts only by policy.</summary>
public class FleetRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Old = Guid.NewGuid();
    private static readonly Guid New = Guid.NewGuid();
    private static readonly Guid Stray = Guid.NewGuid();
    private static readonly Guid Installation = Guid.NewGuid();

    private static FleetNodeInput Node(NodeEvidenceState state, Guid? release = null, int validHours = 10) =>
        new(Guid.NewGuid(), state, release, state == NodeEvidenceState.VerifiedObservation ? Now.AddHours(validHours) : null);

    private static FleetNodeInput Verified(Guid release, int validHours = 10) => Node(NodeEvidenceState.VerifiedObservation, release, validHours);

    private static ReleaseLifecyclePolicy Policy(DateTimeOffset? deadline, IReadOnlyList<Guid>? allowed = null) => new()
    {
        Revision = 2,
        EffectiveFrom = Now.AddDays(-10),
        Channels = [new("stable", true, [new(Old, null), new(New, null), new(Stray, Now.AddDays(-1))], New, allowed ?? [], deadline)],
    };

    [Fact]
    public void No_nodes_in_scope_is_missing_and_incomplete_never_consistent()
    {
        var r = FleetRules.Evaluate([], Policy(null), null, Installation, Now);
        Assert.Equal((Freshness.Missing, Consistency.Incomplete, SupportState.Unknown), (r.Freshness, r.Consistency, r.Support));
        Assert.Equal([FleetReasons.NoNodesInScope], r.Reasons);
        Assert.Equal(0, r.NodesInScope);
    }

    [Fact]
    public void All_nodes_on_one_verified_release_are_fresh_and_consistent_until_the_first_observation_expires()
    {
        var r = FleetRules.Evaluate([Verified(New, 5), Verified(New, 2)], Policy(null), null, Installation, Now);
        Assert.Equal((Freshness.Fresh, Consistency.Consistent), (r.Freshness, r.Consistency));
        Assert.Equal([FleetReasons.AllNodesFresh, FleetReasons.SingleRelease], r.Reasons);
        Assert.Equal(2, r.Releases[New]);
        Assert.Equal(Now.AddHours(2), r.ValidUntil);
        Assert.Equal((SupportState.Supported, UpdateState.Current), (r.Support, r.Update));
    }

    [Theory]
    [InlineData(NodeEvidenceState.Stale, Freshness.Stale, FleetReasons.NodeStale)]
    [InlineData(NodeEvidenceState.Missing, Freshness.Missing, FleetReasons.NodeMissing)]
    [InlineData(NodeEvidenceState.Conflict, Freshness.Conflict, FleetReasons.NodeConflict)]
    [InlineData(NodeEvidenceState.ReviewRequired, Freshness.Unverified, FleetReasons.NodeUnverified)]
    [InlineData(NodeEvidenceState.Invalidated, Freshness.Unverified, FleetReasons.NodeUnverified)]
    [InlineData(NodeEvidenceState.Unverified, Freshness.Unverified, FleetReasons.NodeUnverified)]
    public void One_node_without_current_evidence_makes_the_installation_incomplete_and_names_the_gap(NodeEvidenceState state, Freshness freshness, string reason)
    {
        var r = FleetRules.Evaluate([Verified(New), Node(state, New)], Policy(null), null, Installation, Now);
        Assert.Equal((freshness, Consistency.Incomplete), (r.Freshness, r.Consistency));
        Assert.Contains(reason, r.Reasons);
        Assert.Contains(FleetReasons.NodesUnknown, r.Reasons);
        Assert.Equal((2, 1), (r.NodesInScope, r.NodesFresh));
        // The release of a node that is not verified is never counted.
        Assert.Equal(1, r.Releases[New]);
        Assert.Equal(SupportState.Unknown, r.Support);
    }

    [Fact]
    public void The_worst_gap_decides_freshness()
    {
        var r = FleetRules.Evaluate([Node(NodeEvidenceState.Stale), Node(NodeEvidenceState.Missing), Node(NodeEvidenceState.Conflict)], null, null, Installation, Now);
        Assert.Equal(Freshness.Missing, r.Freshness);
        Assert.Equal([FleetReasons.NodeMissing, FleetReasons.NodeConflict, FleetReasons.NodeStale, FleetReasons.NodesUnknown], r.Reasons);
        Assert.Null(r.ValidUntil);
    }

    [Fact]
    public void A_mix_is_a_rollout_only_within_a_policy_with_a_deadline_that_has_not_passed()
    {
        var nodes = new[] { Verified(New), Verified(Old) };
        var rollout = FleetRules.Evaluate(nodes, Policy(Now.AddDays(7)), null, Installation, Now);
        Assert.Equal(Consistency.Rollout, rollout.Consistency);
        Assert.Contains(FleetReasons.RolloutWithinPolicy, rollout.Reasons);
        Assert.Equal(UpdateState.UpdateDue, rollout.Update);

        var late = FleetRules.Evaluate(nodes, Policy(Now.AddDays(-1)), null, Installation, Now);
        Assert.Equal(Consistency.Divergent, late.Consistency);
        Assert.Contains(FleetReasons.RolloutDeadlinePassed, late.Reasons);

        var open = FleetRules.Evaluate(nodes, Policy(null), null, Installation, Now);
        Assert.Equal(Consistency.Divergent, open.Consistency);
        Assert.Contains(FleetReasons.RolloutWithoutDeadline, open.Reasons);

        var noPolicy = FleetRules.Evaluate(nodes, null, null, Installation, Now);
        Assert.Equal(Consistency.Divergent, noPolicy.Consistency);
        Assert.Contains(FleetReasons.MixedWithoutPolicy, noPolicy.Reasons);
    }

    [Fact]
    public void An_allowed_release_next_to_the_recommended_one_is_a_rollout_even_without_a_deadline()
    {
        var r = FleetRules.Evaluate([Verified(New), Verified(Old)], Policy(null, allowed: [Old]), null, Installation, Now);
        Assert.Equal(Consistency.Rollout, r.Consistency);
    }

    [Fact]
    public void A_mix_without_any_node_on_the_recommended_release_or_with_a_release_outside_the_channel_diverges()
    {
        var noTarget = FleetRules.Evaluate([Verified(Old), Verified(Stray)], Policy(Now.AddDays(7)), null, Installation, Now);
        Assert.Equal(Consistency.Divergent, noTarget.Consistency);
        Assert.Contains(FleetReasons.NoNodeOnRecommended, noTarget.Reasons);

        var outside = FleetRules.Evaluate([Verified(New), Verified(Guid.NewGuid())], Policy(Now.AddDays(7)), null, Installation, Now);
        Assert.Equal(Consistency.Divergent, outside.Consistency);
        Assert.Contains(FleetReasons.MixedOutsidePolicy, outside.Reasons);

        var otherChannel = FleetRules.Evaluate([Verified(New), Verified(Old)], Policy(Now.AddDays(7)), "lts", Installation, Now);
        Assert.Equal(Consistency.Divergent, otherChannel.Consistency);
    }

    [Fact]
    public void A_divergence_among_known_nodes_is_not_hidden_by_an_unknown_node_and_an_allowed_mix_with_a_gap_stays_incomplete()
    {
        var divergent = FleetRules.Evaluate([Verified(New), Verified(Old), Node(NodeEvidenceState.Missing)], null, null, Installation, Now);
        Assert.Equal((Freshness.Missing, Consistency.Divergent), (divergent.Freshness, divergent.Consistency));

        var partial = FleetRules.Evaluate([Verified(New), Verified(Old), Node(NodeEvidenceState.Stale)], Policy(Now.AddDays(7)), null, Installation, Now);
        Assert.Equal(Consistency.Incomplete, partial.Consistency);
        Assert.Contains(FleetReasons.RolloutWithinPolicy, partial.Reasons);
    }

    [Fact]
    public void The_result_carries_no_vulnerability()
    {
        Assert.DoesNotContain(typeof(FleetResult).GetProperties(), p => p.Name.Contains("Vulnerab", StringComparison.OrdinalIgnoreCase)
            || p.Name.Contains("Cve", StringComparison.OrdinalIgnoreCase) || p.Name.Contains("Fixed", StringComparison.OrdinalIgnoreCase));
    }
}
