// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.Cra;

/// <summary>What the case is about; the two have different final report clocks (CRA art. 14(2) and 14(4)).</summary>
public enum CraCaseKind
{
    /// <summary>An actively exploited vulnerability in the product (art. 14(1)).</summary>
    Vulnerability = 1,

    /// <summary>A severe incident having an impact on the security of the product (art. 14(3)).</summary>
    SevereIncident = 2,
}

/// <summary>Why a person holds the incident to be severe (CRA art. 14(5)). Aftory does not judge it.</summary>
public enum IncidentCriterion
{
    /// <summary>It affects, or can affect, how the product protects sensitive or important data or functions (point (a)).</summary>
    DataOrFunctions = 1,

    /// <summary>It led, or can lead, to malicious code in the product or in a user's systems (point (b)).</summary>
    MaliciousCode = 2,
}

/// <summary>How the manufacturer learnt of the exploitation or the incident (CRA art. 14; docs/54).</summary>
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
    /// <summary>Early warning submitted (CRA art. 14(2)(a) and 14(4)(a), 24 hours from awareness).</summary>
    EarlyWarningSent = 1,

    /// <summary>Vulnerability or incident notification submitted (art. 14(2)(b) and 14(4)(b), 72 hours from awareness).</summary>
    NotificationSent = 2,

    /// <summary>A corrective or mitigating measure became available; for a vulnerability it starts the final report clock.</summary>
    CorrectiveMeasureAvailable = 3,

    /// <summary>Final report submitted (art. 14(2)(c), 14 days after the corrective measure; art. 14(4)(c), one month after the notification).</summary>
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

    /// <summary>On a closer look the incident was not severe or did not affect the product's security; no report was due.</summary>
    NotSevere = 3,
}

/// <summary>
/// One actively exploited vulnerability (PSCP-085) or severe incident (PSCP-101) the manufacturer became aware of
/// (docs/54). Append-only: what was known when the case was opened never changes, corrections are steps.
/// </summary>
public sealed class CraCase : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public CraCaseKind Kind { get; init; } = CraCaseKind.Vulnerability;
    /// <summary>Set for a vulnerability, never for an incident.</summary>
    public Guid? VulnerabilityId { get; init; }
    /// <summary>A short name a person gave the incident; null for a vulnerability.</summary>
    public string? Title { get; init; }
    public IncidentCriterion? Criterion { get; init; }
    /// <summary>Whether unlawful or malicious acts are suspected, as known at opening; null when not known yet.</summary>
    public bool? MaliciousSuspected { get; init; }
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

    /// <summary>The final report clock of a vulnerability starts only when a corrective measure is available.</summary>
    WaitingForCorrective = 5,

    /// <summary>Closed as not actively exploited or not severe before the step was done.</summary>
    NotRequired = 6,

    /// <summary>The final report clock of an incident starts only when the incident notification is submitted.</summary>
    WaitingForNotification = 7,
}

public sealed record StageClock(DateTimeOffset? DueAt, DateTimeOffset? DoneAt, StageState State);

public sealed record CraClock(DateTimeOffset AwareAt, StageClock EarlyWarning, StageClock Notification, StageClock FinalReport,
    DateTimeOffset? CorrectiveAt, DateTimeOffset? UsersInformedAt, CraClosure? Closure, DateTimeOffset? ClosedAt, DateTimeOffset? NextDueAt)
{
    public bool IsOpen => Closure is null;
}

/// <summary>
/// The three deadlines of CRA art. 14(2) for an actively exploited vulnerability and art. 14(4) for a severe incident,
/// computed the same way every time from the case, its steps and the time now: early warning 24 hours and notification
/// 72 hours after awareness; the final report 14 days after a corrective or mitigating measure is available
/// (vulnerability) or one month after the notification was submitted (incident). The first step of each type counts;
/// later ones stay in the trail.
/// </summary>
public static class CraDeadlines
{
    public static readonly TimeSpan EarlyWarning = TimeSpan.FromHours(24);
    public static readonly TimeSpan Notification = TimeSpan.FromHours(72);
    public static readonly TimeSpan FinalReport = TimeSpan.FromDays(14);
    public const int IncidentFinalReportMonths = 1;

    public static CraClock Compute(CraCase c, IEnumerable<CraStep> steps, DateTimeOffset now)
    {
        var ordered = steps.OrderBy(s => s.RecordedAt).ThenBy(s => s.Id).ToList();
        var aware = ordered.LastOrDefault(s => s.Type == CraStepType.AwarenessCorrected)?.OccurredAt ?? c.AwareAt;
        DateTimeOffset? First(CraStepType type) => ordered.Where(s => s.Type == type).Select(s => (DateTimeOffset?)s.OccurredAt).Min();
        var closed = ordered.FirstOrDefault(s => s.Type == CraStepType.Closed);
        var notRequired = closed?.Closure is CraClosure.NotActivelyExploited or CraClosure.NotSevere;
        var incident = c.Kind == CraCaseKind.SevereIncident;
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
                return new(null, null, incident ? StageState.WaitingForNotification : StageState.WaitingForCorrective);
            }

            return new(due, null, now > due ? StageState.Overdue : StageState.Due);
        }

        var early = Stage(aware + EarlyWarning, First(CraStepType.EarlyWarningSent));
        var notification = Stage(aware + Notification, First(CraStepType.NotificationSent));
        var final = Stage(incident ? notification.DoneAt?.ToUniversalTime().AddMonths(IncidentFinalReportMonths) : corrective + FinalReport, First(CraStepType.FinalReportSent));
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
