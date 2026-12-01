// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.InstalledBase;

namespace Aftory.UnitTests;

/// <summary>FR-022: only a current, complete confirmation lets a fix be confirmed for the installation.</summary>
public class TopologyScopeTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid A = Guid.NewGuid();
    private static readonly Guid B = Guid.NewGuid();
    private static readonly Guid C = Guid.NewGuid();

    [Fact]
    public void Without_any_confirmation_every_node_is_missing()
    {
        var result = TopologyScope.Evaluate(null, null, [A, B], Now);

        Assert.Equal(TopologyState.Unconfirmed, result.State);
        Assert.True(result.BlocksFixConfirmation);
        Assert.Equal([A, B], result.MissingNodeIds);
    }

    [Fact]
    public void A_confirmation_covering_every_node_in_scope_is_confirmed()
    {
        var result = TopologyScope.Evaluate([B, A], Now.AddDays(30), [A, B], Now);

        Assert.Equal(TopologyState.Confirmed, result.State);
        Assert.False(result.BlocksFixConfirmation);
        Assert.Empty(result.MissingNodeIds);
    }

    [Fact]
    public void A_confirmation_without_validity_does_not_lapse()
    {
        Assert.Equal(TopologyState.Confirmed, TopologyScope.Evaluate([A], null, [A], Now.AddYears(5)).State);
    }

    [Fact]
    public void A_node_added_after_the_confirmation_makes_it_incomplete()
    {
        var result = TopologyScope.Evaluate([A, B], null, [A, B, C], Now);

        Assert.Equal(TopologyState.Incomplete, result.State);
        Assert.True(result.BlocksFixConfirmation);
        Assert.Equal([C], result.MissingNodeIds);
    }

    [Fact]
    public void A_decommissioned_node_does_not_break_the_confirmed_scope()
    {
        var result = TopologyScope.Evaluate([A, B], null, [A], Now);

        Assert.Equal(TopologyState.Confirmed, result.State);
        Assert.Equal([B], result.RemovedNodeIds);
    }

    [Fact]
    public void Validity_ending_exactly_now_is_expired()
    {
        var result = TopologyScope.Evaluate([A], Now, [A], Now);

        Assert.Equal(TopologyState.Expired, result.State);
        Assert.True(result.BlocksFixConfirmation);
    }

    [Fact]
    public void Expiry_wins_over_incompleteness_and_still_reports_missing_nodes()
    {
        var result = TopologyScope.Evaluate([A], Now.AddMinutes(-1), [A, B], Now);

        Assert.Equal(TopologyState.Expired, result.State);
        Assert.Equal([B], result.MissingNodeIds);
    }

    [Fact]
    public void An_installation_with_no_nodes_left_has_nothing_confirmed()
    {
        Assert.Equal(TopologyState.Incomplete, TopologyScope.Evaluate([A], null, [], Now).State);
    }
}
