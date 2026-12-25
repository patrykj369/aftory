// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Alerts;

namespace Aftory.UnitTests;

/// <summary>When an alert is due (PSCP-148, docs/102 §2).</summary>
public sealed class DeadlinesTests
{
    private static readonly DateTimeOffset Raised = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
    private static readonly ResponseTarget[] Targets = [new(AlertPriority.Immediate, 4, 24, 168), new(AlertPriority.High, 24, null, null)];

    private static SecurityAlert Alert(AlertPriority priority = AlertPriority.Immediate, AlertState state = AlertState.New, double handedOverAfter = 0) => new()
    {
        VulnerabilityId = "CVE-2026-0001",
        Priority = priority,
        State = state,
        RaisedAt = Raised,
        ClockFrom = Raised,
        WaitingSince = Raised.AddHours(handedOverAfter),
    };

    private static string Of(SecurityAlert alert, double hours, bool assessed = false) =>
        string.Join(" ", Deadlines.Of(alert, Targets, assessed, Raised.AddHours(hours)).Select(d => $"{d.Step}:{(d.DueAt - Raised).TotalHours}:{d.State}"));

    [Theory]
    [InlineData(1, "Acknowledge:4:OnTime Assess:24:OnTime Close:168:OnTime")]
    [InlineData(3, "Acknowledge:4:Near Assess:24:OnTime Close:168:OnTime")]
    [InlineData(4, "Acknowledge:4:Missed Assess:24:OnTime Close:168:OnTime")]
    [InlineData(18, "Acknowledge:4:Missed Assess:24:Near Close:168:OnTime")]
    [InlineData(200, "Acknowledge:4:Missed Assess:24:Missed Close:168:Missed")]
    public void Each_step_is_on_time_then_near_in_the_last_quarter_then_missed(double hours, string expected) => Assert.Equal(expected, Of(Alert(), hours));

    [Fact]
    public void A_step_that_is_done_no_longer_counts_and_an_alert_that_is_closed_has_no_deadlines()
    {
        Assert.Equal("Acknowledge:4:Done Assess:24:Done Close:168:Near", Of(Alert(state: AlertState.Acknowledged), 160, assessed: true));
        Assert.Empty(Of(Alert(state: AlertState.Resolved), 200));
    }

    [Fact]
    public void A_handover_gives_the_new_team_time_to_acknowledge_but_does_not_move_the_other_deadlines() =>
        Assert.Equal("Acknowledge:14:OnTime Assess:24:OnTime Close:168:OnTime", Of(Alert(handedOverAfter: 10), 11));

    [Fact]
    public void Only_what_the_organisation_set_is_measured()
    {
        Assert.Equal("Acknowledge:24:OnTime", Of(Alert(AlertPriority.High), 1));
        Assert.Empty(Of(Alert(AlertPriority.Normal), 1000));
    }
}
