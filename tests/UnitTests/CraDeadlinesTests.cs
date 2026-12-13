// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Cra;

namespace Aftory.UnitTests;

/// <summary>CRA art. 14(2) deadlines (PSCP-085, docs/54): 24 h and 72 h from awareness, 14 days from the corrective measure.</summary>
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

    [Fact]
    public void The_same_inputs_give_the_same_clock_whatever_the_order()
    {
        var steps = new[] { Step(CraStepType.NotificationSent, Aware.AddHours(50)), Step(CraStepType.EarlyWarningSent, Aware.AddHours(10)) };
        Assert.Equal(CraDeadlines.Compute(Case, steps, Aware.AddDays(2)), CraDeadlines.Compute(Case, steps.Reverse(), Aware.AddDays(2)));
    }
}
