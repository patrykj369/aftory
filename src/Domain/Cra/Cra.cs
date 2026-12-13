// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.Cra;

/// <summary>How the manufacturer learnt that a vulnerability is actively exploited (CRA art. 14; docs/54).</summary>
public enum AwarenessSource
{
    CustomerReport = 1,
    KevCatalogue = 2,
    ThreatIntelligence = 3,
    Authority = 4,
    Researcher = 5,
    InternalMonitoring = 6,
    Other = 7,
}

/// <summary>A step the manufacturer took, recorded after the fact. Aftory sends nothing to ENISA or a CSIRT.</summary>
public enum CraStepType
{
    /// <summary>Early warning submitted (CRA art. 14(2)(a), 24 hours from awareness).</summary>
    EarlyWarningSent = 1,

    /// <summary>Vulnerability notification submitted (art. 14(2)(b), 72 hours from awareness).</summary>
    NotificationSent = 2,

    /// <summary>A corrective or mitigating measure became available; starts the 14-day final report clock.</summary>
    CorrectiveMeasureAvailable = 3,

    /// <summary>Final report submitted (art. 14(2)(c), 14 days after the corrective measure).</summary>
    FinalReportSent = 4,

    /// <summary>Impacted users were informed (art. 14(8)); no fixed deadline, recorded with its time.</summary>
    UsersInformed = 5,

    /// <summary>The time of awareness was wrong; the clocks follow the newest correction, the trail keeps both.</summary>
    AwarenessCorrected = 6,

    Note = 7,

    /// <summary>The case ends; nothing can be added afterwards.</summary>
    Closed = 8,
}

public enum CraClosure
{
    /// <summary>All three reports were submitted.</summary>
    Completed = 1,

    /// <summary>On a closer look the vulnerability was not actively exploited; no report was due.</summary>
    NotActivelyExploited = 2,
}

/// <summary>
/// One actively exploited vulnerability the manufacturer became aware of (PSCP-085, docs/54). Append-only: what was
/// known when the case was opened never changes, corrections are steps.
/// </summary>
public sealed class CraCase : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid VulnerabilityId { get; init; }
    public Guid? ProductId { get; init; }
    /// <summary>When the manufacturer became aware, as a person stated it.</summary>
    public DateTimeOffset AwareAt { get; init; }
    public AwarenessSource AwarenessSource { get; init; }
    public string? AwarenessNote { get; init; }
    public DateTimeOffset OpenedAt { get; init; }
    public Guid? OpenedBy { get; init; }
}

public sealed class CraStep : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid CaseId { get; init; }
    public CraStepType Type { get; init; }
    /// <summary>When it happened (a report submitted, a fix released); never later than when it was recorded.</summary>
    public DateTimeOffset OccurredAt { get; init; }
    /// <summary>A reference such as the reporting platform's case number; never the report's content.</summary>
    public string? Reference { get; init; }
    /// <summary>For an early warning: EU Member States where the product is made available (ISO 3166-1 alpha-2).</summary>
    public string[] MemberStates { get; init; } = [];
    public Guid? ReleaseId { get; init; }
    public CraClosure? Closure { get; init; }
    public string? Note { get; init; }
    public DateTimeOffset RecordedAt { get; init; }
    public Guid? RecordedBy { get; init; }
}

public enum StageState
{
    /// <summary>Not done, the deadline is ahead.</summary>
    Due = 1,
    Overdue = 2,
    DoneOnTime = 3,
    DoneLate = 4,

    /// <summary>The final report clock starts only when a corrective measure is available.</summary>
    WaitingForCorrective = 5,

    /// <summary>Closed as not actively exploited before the step was done.</summary>
    NotRequired = 6,
}

public sealed record StageClock(DateTimeOffset? DueAt, DateTimeOffset? DoneAt, StageState State);

public sealed record CraClock(DateTimeOffset AwareAt, StageClock EarlyWarning, StageClock Notification, StageClock FinalReport,
    DateTimeOffset? CorrectiveAt, DateTimeOffset? UsersInformedAt, CraClosure? Closure, DateTimeOffset? ClosedAt, DateTimeOffset? NextDueAt)
{
    public bool IsOpen => Closure is null;
}

/// <summary>
/// The three deadlines of CRA art. 14(2) for an actively exploited vulnerability, computed the same way every time from
/// the case, its steps and the time now: early warning 24 hours and notification 72 hours after awareness, final report
/// 14 days after a corrective or mitigating measure is available. The first step of each type counts; later ones stay
/// in the trail.
/// </summary>
public static class CraDeadlines
{
    public static readonly TimeSpan EarlyWarning = TimeSpan.FromHours(24);
    public static readonly TimeSpan Notification = TimeSpan.FromHours(72);
    public static readonly TimeSpan FinalReport = TimeSpan.FromDays(14);

    public static CraClock Compute(CraCase c, IEnumerable<CraStep> steps, DateTimeOffset now)
    {
        var ordered = steps.OrderBy(s => s.RecordedAt).ThenBy(s => s.Id).ToList();
        var aware = ordered.LastOrDefault(s => s.Type == CraStepType.AwarenessCorrected)?.OccurredAt ?? c.AwareAt;
        DateTimeOffset? First(CraStepType type) => ordered.Where(s => s.Type == type).Select(s => (DateTimeOffset?)s.OccurredAt).Min();
        var closed = ordered.FirstOrDefault(s => s.Type == CraStepType.Closed);
        var notRequired = closed?.Closure == CraClosure.NotActivelyExploited;
        var corrective = First(CraStepType.CorrectiveMeasureAvailable);

        StageClock Stage(DateTimeOffset? due, DateTimeOffset? done)
        {
            if (done is { } d)
            {
                return new(due, d, due is null || d <= due ? StageState.DoneOnTime : StageState.DoneLate);
            }

            if (notRequired)
            {
                return new(due, null, StageState.NotRequired);
            }

            if (due is null)
            {
                return new(null, null, StageState.WaitingForCorrective);
            }

            return new(due, null, now > due ? StageState.Overdue : StageState.Due);
        }

        var early = Stage(aware + EarlyWarning, First(CraStepType.EarlyWarningSent));
        var notification = Stage(aware + Notification, First(CraStepType.NotificationSent));
        var final = Stage(corrective + FinalReport, First(CraStepType.FinalReportSent));
        var next = new[] { early, notification, final }.Where(s => s.State is StageState.Due or StageState.Overdue).Select(s => s.DueAt).Min();
        return new(aware, early, notification, final, corrective, First(CraStepType.UsersInformed), closed?.Closure, closed?.OccurredAt,
            closed is null ? next : null);
    }

    /// <summary>The 27 EU Member States as ISO 3166-1 alpha-2 codes (Greece as EL, as EU documents write it, and GR accepted).</summary>
    public static readonly IReadOnlySet<string> MemberStates = new HashSet<string>(StringComparer.Ordinal)
    {
        "AT", "BE", "BG", "HR", "CY", "CZ", "DK", "EE", "FI", "FR", "DE", "EL", "GR", "HU", "IE", "IT", "LV", "LT", "LU", "MT", "NL", "PL", "PT", "RO",
        "SK", "SI", "ES", "SE",
    };
}
