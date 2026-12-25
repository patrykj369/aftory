// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Alerts;

namespace Aftory.UnitTests;

/// <summary>When a flow starts (PSCP-150, docs/103 §2).</summary>
public sealed class FlowRulesTests
{
    private static readonly Guid Product = Guid.NewGuid();
    private static readonly Guid Team = Guid.NewGuid();

    private static bool Starts(AlertFlow flow, string kind = "raised", AlertPriority priority = AlertPriority.High, bool kev = false, Guid? team = null) =>
        FlowRules.Matches(flow, kind, priority, kev, Product, team);

    [Fact]
    public void Every_condition_has_to_hold_and_one_that_is_not_set_covers_everything()
    {
        AlertFlow Flow() => new() { Name = "x", Triggers = ["raised", "kev_added"] };
        Assert.True(Starts(Flow()));
        Assert.False(Starts(Flow(), "resolved"));

        var urgent = Flow();
        urgent.MinPriority = AlertPriority.Immediate;
        Assert.False(Starts(urgent));
        Assert.True(Starts(urgent, priority: AlertPriority.Immediate));

        var exploited = Flow();
        exploited.OnlyKev = true;
        Assert.False(Starts(exploited));
        Assert.True(Starts(exploited, "kev_added", kev: true));

        var other = Flow();
        other.ProductIds = [Guid.NewGuid()];
        Assert.False(Starts(other));
        other.ProductIds = [Product];
        Assert.True(Starts(other));

        var theirs = Flow();
        theirs.TeamIds = [Team];
        Assert.False(Starts(theirs));
        Assert.True(Starts(theirs, team: Team));
    }

    [Fact]
    public void A_handover_starts_no_flow_so_flows_cannot_go_round_in_circles() => Assert.DoesNotContain("handed_over", FlowRules.Triggers);
}
