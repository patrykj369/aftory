// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Infrastructure.Evidence;

namespace Aftory.UnitTests;

/// <summary>Impact list ordering and CSV export safety (FR-034, PSCP-025).</summary>
public class ImpactViewTests
{
    [Theory]
    [InlineData("Hospital North", "Hospital North")]
    [InlineData("North, East", "\"North, East\"")]
    [InlineData("The \"big\" one", "\"The \"\"big\"\" one\"")]
    [InlineData("line\nbreak", "\"line\nbreak\"")]
    [InlineData("=HYPERLINK(\"x\")", "\"'=HYPERLINK(\"\"x\"\")\"")]
    [InlineData("+1", "'+1")]
    [InlineData("-1", "'-1")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("", "")]
    public void Cells_are_quoted_and_never_run_as_formulas(string value, string expected)
    {
        Assert.Equal(expected, ImpactView.Cell(value));
    }

    [Fact]
    public void Undecided_states_come_before_decided_ones()
    {
        var order = ImpactView.Order.ToList();

        Assert.Equal(InstallationState.Affected, order[0]);
        Assert.All([InstallationState.Conflict, InstallationState.Partial, InstallationState.Unknown, InstallationState.Stale, InstallationState.Pending],
            s => Assert.True(order.IndexOf(s) < order.IndexOf(InstallationState.Fixed)));
        Assert.Equal(Enum.GetValues<InstallationState>().Length, order.Distinct().Count());
    }

    [Fact]
    public void Totals_list_every_state_of_the_scope_even_when_empty()
    {
        var totals = ImpactView.Totals([]);

        Assert.Equal(["affected", "conflict", "partial", "unknown", "stale", "pending", "fixed", "not_affected"], totals.Keys);
        Assert.All(totals.Values, v => Assert.Equal(0, v));
    }
}
