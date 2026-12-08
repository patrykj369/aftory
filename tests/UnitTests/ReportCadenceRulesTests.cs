// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.InstalledBase;

namespace Aftory.UnitTests;

/// <summary>Report schedules (FR-029, PSCP-049, docs/45): local time of day, calendar days and daylight-saving changes.</summary>
public class ReportCadenceRulesTests
{
    private static readonly TimeZoneInfo Warsaw = ReportCadenceRules.FindZone("Europe/Warsaw")!;
    private static readonly TimeOnly Seven = new(7, 0);

    private static DateTimeOffset Utc(int y, int m, int d, int h, int min = 0) => new(y, m, d, h, min, 0, TimeSpan.Zero);

    [Fact]
    public void Daily_runs_at_the_local_time_today_if_still_ahead_otherwise_tomorrow()
    {
        // 07:00 in Warsaw in December is 06:00 UTC.
        Assert.Equal(Utc(2026, 12, 8, 6), ReportCadenceRules.NextRun(ReportCadence.Daily, Seven, null, null, Warsaw, Utc(2026, 12, 8, 5)));
        Assert.Equal(Utc(2026, 12, 9, 6), ReportCadenceRules.NextRun(ReportCadence.Daily, Seven, null, null, Warsaw, Utc(2026, 12, 8, 6)));
    }

    [Fact]
    public void Weekly_and_monthly_pick_the_named_day()
    {
        // 2026-12-08 is a Tuesday; ISO 1 is Monday.
        Assert.Equal(Utc(2026, 12, 14, 6), ReportCadenceRules.NextRun(ReportCadence.Weekly, Seven, 1, null, Warsaw, Utc(2026, 12, 8, 12)));
        Assert.Equal(Utc(2026, 12, 13, 6), ReportCadenceRules.NextRun(ReportCadence.Weekly, Seven, 7, null, Warsaw, Utc(2026, 12, 8, 12)));
        Assert.Equal(Utc(2027, 1, 1, 6), ReportCadenceRules.NextRun(ReportCadence.Monthly, Seven, null, 1, Warsaw, Utc(2026, 12, 8, 12)));
        Assert.Equal(Utc(2026, 12, 28, 6), ReportCadenceRules.NextRun(ReportCadence.Monthly, Seven, null, 28, Warsaw, Utc(2026, 12, 8, 12)));
    }

    [Fact]
    public void Daylight_saving_keeps_the_local_time_and_never_skips_or_repeats_a_run()
    {
        // Summer time: 07:00 in Warsaw is 05:00 UTC.
        Assert.Equal(Utc(2027, 3, 29, 5), ReportCadenceRules.NextRun(ReportCadence.Daily, Seven, null, null, Warsaw, Utc(2027, 3, 28, 12)));
        // 02:30 does not exist on 2027-03-28 in Warsaw: the run moves to 03:00 local (01:00 UTC).
        Assert.Equal(Utc(2027, 3, 28, 1), ReportCadenceRules.NextRun(ReportCadence.Daily, new TimeOnly(2, 30), null, null, Warsaw, Utc(2027, 3, 27, 12)));
        // 02:30 happens twice on 2027-10-31: the first occurrence (00:30 UTC) runs, the repeat does not.
        var first = ReportCadenceRules.NextRun(ReportCadence.Daily, new TimeOnly(2, 30), null, null, Warsaw, Utc(2027, 10, 30, 12));
        Assert.Equal(Utc(2027, 10, 31, 0, 30), first);
        Assert.Equal(Utc(2027, 11, 1, 1, 30), ReportCadenceRules.NextRun(ReportCadence.Daily, new TimeOnly(2, 30), null, null, Warsaw, first));
    }

    [Theory]
    [InlineData("", ReportCadence.Daily, null, null, "Europe/Warsaw", "name")]
    [InlineData("Weekly", ReportCadence.Weekly, null, null, "Europe/Warsaw", "dayOfWeek")]
    [InlineData("Weekly", ReportCadence.Weekly, 8, null, "Europe/Warsaw", "dayOfWeek")]
    [InlineData("Daily", ReportCadence.Daily, 1, null, "Europe/Warsaw", "dayOfWeek")]
    [InlineData("Monthly", ReportCadence.Monthly, null, 31, "Europe/Warsaw", "dayOfMonth")]
    [InlineData("Daily", ReportCadence.Daily, null, 3, "Europe/Warsaw", "dayOfMonth")]
    [InlineData("Daily", ReportCadence.Daily, null, null, "Mars/Olympus", "timeZone")]
    [InlineData("Daily", ReportCadence.Daily, null, null, null, "timeZone")]
    public void Invalid_definitions_name_the_field(string name, ReportCadence cadence, int? dow, int? dom, string? zone, string field) =>
        Assert.Equal(field, ReportCadenceRules.Validate(name, cadence, dow, dom, zone)?.Field);

    [Fact]
    public void A_valid_definition_passes() =>
        Assert.Null(ReportCadenceRules.Validate("Monday report", ReportCadence.Weekly, 1, null, "Europe/Warsaw"));
}
