// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Cra;

namespace Aftory.UnitTests;

/// <summary>
/// CRA art. 14(2) and 14(4) deadlines (PSCP-085, PSCP-101, docs/54): 24 h and 72 h from awareness; the final report 14 days
/// from the corrective measure for a vulnerability, one month from the notification for a severe incident.
/// </summary>
public class CraDeadlinesTests
{
    private static readonly DateTimeOffset Aware = new(2026, 12, 1, 9, 30, 0, TimeSpan.Zero);
    private static readonly CraCase Case = new() { Id = Guid.NewGuid(), AwareAt = Aware, AwarenessSource = AwarenessSource.CustomerReport };
    private static int order;

    private static CraStep Step(CraStepType type, DateTimeOffset at, CraClosure? closure = null) =>
        new() { Id = Guid.NewGuid(), CaseId = Case.Id, Type = type, OccurredAt = at, Closure = closure, RecordedAt = Aware.AddSeconds(++order) };

    [Fact]
    public void A_new_case_has_two_running_clocks_and_waits_for_a_fix_for_the_third()
    {
        var clock = CraDeadlines.Compute(Case, [], Aware.AddHours(1));

        Assert.Equal((Aware.AddHours(24), StageState.Due), (clock.EarlyWarning.DueAt!.Value, clock.EarlyWarning.State));
        Assert.Equal((Aware.AddHours(72), StageState.Due), (clock.Notification.DueAt!.Value, clock.Notification.State));
        Assert.Equal((null, StageState.WaitingForCorrective), (clock.FinalReport.DueAt, clock.FinalReport.State));
        Assert.Equal(Aware.AddHours(24), clock.NextDueAt);
        Assert.True(clock.IsOpen);
    }

    [Fact]
    public void A_missed_deadline_is_overdue_and_a_late_report_stays_late()
    {
        var late = CraDeadlines.Compute(Case, [], Aware.AddHours(25));
        Assert.Equal(StageState.Overdue, late.EarlyWarning.State);
        Assert.Equal(StageState.Due, late.Notification.State);

        var after = CraDeadlines.Compute(Case, [Step(CraStepType.EarlyWarningSent, Aware.AddHours(30))], Aware.AddDays(30));
        Assert.Equal((StageState.DoneLate, Aware.AddHours(30)), (after.EarlyWarning.State, after.EarlyWarning.DoneAt!.Value));
        Assert.Equal(StageState.Overdue, after.Notification.State);
    }

    [Fact]
    public void The_final_report_is_due_14_days_after_the_first_corrective_measure()
    {
        var fix = Aware.AddDays(3);
        var steps = new[]
        {
            Step(CraStepType.EarlyWarningSent, Aware.AddHours(20)),
            Step(CraStepType.NotificationSent, Aware.AddHours(70)),
            Step(CraStepType.CorrectiveMeasureAvailable, fix),
            Step(CraStepType.CorrectiveMeasureAvailable, fix.AddDays(2)),
        };

        var clock = CraDeadlines.Compute(Case, steps, fix.AddDays(1));
        Assert.Equal((StageState.DoneOnTime, StageState.DoneOnTime), (clock.EarlyWarning.State, clock.Notification.State));
        Assert.Equal((fix.AddDays(14), StageState.Due), (clock.FinalReport.DueAt!.Value, clock.FinalReport.State));
        Assert.Equal(fix.AddDays(14), clock.NextDueAt);

        var done = CraDeadlines.Compute(Case, [.. steps, Step(CraStepType.FinalReportSent, fix.AddDays(14)),
            Step(CraStepType.Closed, fix.AddDays(15), CraClosure.Completed)], fix.AddDays(40));
        Assert.Equal(StageState.DoneOnTime, done.FinalReport.State);
        Assert.Equal((false, CraClosure.Completed, (DateTimeOffset?)null), (done.IsOpen, done.Closure, done.NextDueAt));
    }

    [Fact]
    public void A_corrected_awareness_moves_the_clocks_and_the_newest_correction_wins()
    {
        var steps = new[]
        {
            Step(CraStepType.AwarenessCorrected, Aware.AddHours(-10)),
            Step(CraStepType.AwarenessCorrected, Aware.AddHours(-5)),
        };

        var clock = CraDeadlines.Compute(Case, steps, Aware);
        Assert.Equal(Aware.AddHours(-5), clock.AwareAt);
        Assert.Equal(Aware.AddHours(19), clock.EarlyWarning.DueAt);
    }

    [Fact]
    public void Closing_as_not_actively_exploited_makes_open_steps_not_required_but_keeps_what_was_done()
    {
        var clock = CraDeadlines.Compute(Case, [Step(CraStepType.EarlyWarningSent, Aware.AddHours(2)),
            Step(CraStepType.Closed, Aware.AddHours(30), CraClosure.NotActivelyExploited)], Aware.AddDays(10));

        Assert.Equal(StageState.DoneOnTime, clock.EarlyWarning.State);
        Assert.Equal((StageState.NotRequired, StageState.NotRequired), (clock.Notification.State, clock.FinalReport.State));
        Assert.Equal((Aware.AddHours(30), (DateTimeOffset?)null), (clock.ClosedAt!.Value, clock.NextDueAt));
    }

    private static readonly CraCase Incident = new()
    {
        Id = Guid.NewGuid(),
        Kind = CraCaseKind.SevereIncident,
        Title = "Build server access",
        Criterion = IncidentCriterion.MaliciousCode,
        AwareAt = Aware,
        AwarenessSource = AwarenessSource.InternalMonitoring,
    };

    [Fact]
    public void An_incident_final_report_waits_for_the_notification_and_not_for_a_fix()
    {
        var clock = CraDeadlines.Compute(Incident, [Step(CraStepType.CorrectiveMeasureAvailable, Aware.AddHours(5))], Aware.AddHours(6));

        Assert.Equal((Aware.AddHours(24), Aware.AddHours(72)), (clock.EarlyWarning.DueAt!.Value, clock.Notification.DueAt!.Value));
        Assert.Equal((null, StageState.WaitingForNotification), (clock.FinalReport.DueAt, clock.FinalReport.State));
        Assert.Equal(Aware.AddHours(5), clock.CorrectiveAt);
    }

    [Theory]
    [InlineData("2026-12-03T10:00:00Z", "2027-01-03T10:00:00Z")]
    [InlineData("2027-01-31T10:00:00Z", "2027-02-28T10:00:00Z")]
    [InlineData("2028-01-31T10:00:00Z", "2028-02-29T10:00:00Z")]
    public void An_incident_final_report_is_due_one_calendar_month_after_the_first_notification(string notified, string due)
    {
        var at = DateTimeOffset.Parse(notified, System.Globalization.CultureInfo.InvariantCulture);
        var expected = DateTimeOffset.Parse(due, System.Globalization.CultureInfo.InvariantCulture);
        var steps = new[] { Step(CraStepType.NotificationSent, at), Step(CraStepType.NotificationSent, at.AddDays(4)) };

        var clock = CraDeadlines.Compute(Incident, steps, at.AddDays(5));
        Assert.Equal((expected, StageState.Due), (clock.FinalReport.DueAt!.Value, clock.FinalReport.State));
        Assert.Equal(StageState.Overdue, CraDeadlines.Compute(Incident, steps, expected.AddMinutes(1)).FinalReport.State);
        Assert.Equal(StageState.DoneOnTime, CraDeadlines.Compute(Incident, [.. steps, Step(CraStepType.FinalReportSent, expected)], expected.AddDays(9)).FinalReport.State);
        Assert.Equal(StageState.DoneLate,
            CraDeadlines.Compute(Incident, [.. steps, Step(CraStepType.FinalReportSent, expected.AddSeconds(1))], expected.AddDays(9)).FinalReport.State);
    }

    [Fact]
    public void An_incident_closed_as_not_severe_needs_no_further_reports()
    {
        var clock = CraDeadlines.Compute(Incident, [Step(CraStepType.EarlyWarningSent, Aware.AddHours(3)),
            Step(CraStepType.Closed, Aware.AddHours(20), CraClosure.NotSevere)], Aware.AddDays(10));

        Assert.Equal((StageState.DoneOnTime, StageState.NotRequired, StageState.NotRequired), (clock.EarlyWarning.State, clock.Notification.State, clock.FinalReport.State));
        Assert.False(clock.IsOpen);
    }

    [Fact]
    public void The_same_inputs_give_the_same_clock_whatever_the_order()
    {
        var steps = new[] { Step(CraStepType.NotificationSent, Aware.AddHours(50)), Step(CraStepType.EarlyWarningSent, Aware.AddHours(10)) };
        Assert.Equal(CraDeadlines.Compute(Case, steps, Aware.AddDays(2)), CraDeadlines.Compute(Case, steps.Reverse(), Aware.AddDays(2)));
    }
}
