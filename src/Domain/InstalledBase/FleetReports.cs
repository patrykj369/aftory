// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.InstalledBase;

public enum ReportCadence
{
    Daily = 1,
    Weekly,
    Monthly,
}

/// <summary>
/// When and for which scope a fleet report snapshot is made (FR-029, docs/05 §8 ReportSchedule, PSCP-049). Runs in the
/// local worker; nothing is sent anywhere. Edits are revisions guarded by <c>If-Match</c>; a schedule is switched off,
/// never deleted, so the reports it made keep their origin.
/// </summary>
public sealed class FleetReportSchedule : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public required string Name { get; set; }
    public Guid? ProductId { get; set; }
    public Guid? CustomerId { get; set; }
    public ReportCadence Cadence { get; set; }
    public TimeOnly TimeOfDay { get; set; }
    /// <summary>ISO day of week, 1 = Monday … 7 = Sunday; weekly only.</summary>
    public int? DayOfWeek { get; set; }
    /// <summary>1–28, so every month has the day; monthly only.</summary>
    public int? DayOfMonth { get; set; }
    /// <summary>IANA time zone the time of day is read in.</summary>
    public required string TimeZone { get; set; }
    public bool Active { get; set; }
    /// <summary>The next due run in UTC; null while switched off.</summary>
    public DateTimeOffset? NextRunAt { get; set; }
    public int Revision { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// A fleet report snapshot (docs/05 §8 ReportSnapshot). Append-only: the document is stored as text with its SHA-256, and
/// the headline counts are kept in columns so the history can be listed without opening every document.
/// </summary>
public sealed class FleetReport : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid? ScheduleId { get; init; }
    /// <summary>The run the schedule was due for; a late worker shows as <see cref="CreatedAt"/> after it.</summary>
    public DateTimeOffset? ScheduledFor { get; init; }
    public Guid? ProductId { get; init; }
    public Guid? CustomerId { get; init; }
    /// <summary><c>schedule</c> or <c>manual</c>.</summary>
    public required string Trigger { get; init; }
    public int Installations { get; init; }
    public bool Truncated { get; init; }
    public int NodesInScope { get; init; }
    public int NodesFresh { get; init; }
    public int NotFresh { get; init; }
    public int UpdateOverdue { get; init; }
    public int UpdateDue { get; init; }
    public int UpdateUnknown { get; init; }
    public int SupportEol { get; init; }
    public int Divergent { get; init; }
    public int EvidencePolicyRevision { get; init; }
    public DateTimeOffset EvaluatedAt { get; init; }
    public required string Content { get; init; }
    public required string ContentSha256 { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
}

/// <summary>Calendar rules of report schedules. Pure and clock-free: the caller passes the instant to start from.</summary>
public static class ReportCadenceRules
{
    public const int MaxNameLength = 100;

    /// <summary>
    /// The first run strictly after <paramref name="after"/>. The time of day is local to <paramref name="zone"/>: a time
    /// skipped by a daylight-saving change runs at the first valid minute after it, a repeated one at its first occurrence.
    /// </summary>
    /// <param name="cadence">Daily, weekly or monthly.</param>
    /// <param name="time">Local time of day.</param>
    /// <param name="dayOfWeek">ISO day of week for weekly runs.</param>
    /// <param name="dayOfMonth">Day of month (1–28) for monthly runs.</param>
    /// <param name="zone">Time zone the time is read in.</param>
    /// <param name="after">The instant the next run must follow.</param>
    public static DateTimeOffset NextRun(ReportCadence cadence, TimeOnly time, int? dayOfWeek, int? dayOfMonth, TimeZoneInfo zone, DateTimeOffset after)
    {
        var start = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(after, zone).DateTime).AddDays(-1);
        for (var d = 0; d < 400; d++)
        {
            var date = start.AddDays(d);
            var matches = cadence switch
            {
                ReportCadence.Daily => true,
                ReportCadence.Weekly => IsoDay(date) == dayOfWeek,
                _ => date.Day == dayOfMonth,
            };
            if (!matches)
            {
                continue;
            }

            var run = ToUtc(date.ToDateTime(time), zone);
            if (run > after)
            {
                return run;
            }
        }

        throw new ArgumentException("The schedule never runs.", nameof(cadence));
    }

    /// <summary>The first invalid field of a schedule definition, or null.</summary>
    /// <param name="name">Display name.</param>
    /// <param name="cadence">Daily, weekly or monthly.</param>
    /// <param name="dayOfWeek">ISO day of week; weekly only.</param>
    /// <param name="dayOfMonth">Day of month; monthly only.</param>
    /// <param name="timeZone">IANA time zone id.</param>
    public static (string Field, string Message)? Validate(string? name, ReportCadence cadence, int? dayOfWeek, int? dayOfMonth, string? timeZone)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > MaxNameLength)
        {
            return ("name", $"Required, at most {MaxNameLength} characters.");
        }

        if (cadence == ReportCadence.Weekly ? dayOfWeek is not (>= 1 and <= 7) : dayOfWeek is not null)
        {
            return ("dayOfWeek", "1 (Monday) to 7 (Sunday) for a weekly schedule, and only then.");
        }

        if (cadence == ReportCadence.Monthly ? dayOfMonth is not (>= 1 and <= 28) : dayOfMonth is not null)
        {
            return ("dayOfMonth", "1 to 28 for a monthly schedule, and only then.");
        }

        return FindZone(timeZone) is null ? ("timeZone", "An IANA time zone such as Europe/Warsaw.") : null;
    }

    public static TimeZoneInfo? FindZone(string? id) =>
        !string.IsNullOrWhiteSpace(id) && id.Length <= 64 && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : null;

    private static int IsoDay(DateOnly date) => date.DayOfWeek == System.DayOfWeek.Sunday ? 7 : (int)date.DayOfWeek;

    private static DateTimeOffset ToUtc(DateTime local, TimeZoneInfo zone)
    {
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(1);
        }

        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }
}
