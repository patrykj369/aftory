// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using Aftory.Domain.Advisories;
using Aftory.Domain.Identity;

namespace Aftory.Domain.Alerts;

/// <summary>How fast someone must look (PSCP-091, docs/69 §2). Lower is more urgent.</summary>
public enum AlertPriority
{
    /// <summary>24/7: critical severity, CVSS 9.0 or more, or known to be exploited (KEV), with a possible impact.</summary>
    Immediate = 1,

    /// <summary>High severity, CVSS 7.0 or more, or an EPSS percentile of 0.95 or more.</summary>
    High = 2,

    Normal = 3,
}

public enum AlertState
{
    New = 1,

    /// <summary>A person took it: the alert stays open until the matches behind it are dealt with.</summary>
    Acknowledged = 2,

    /// <summary>No open match is left, or a person closed it with a reason. A significant change opens it again.</summary>
    Resolved = 3,
}

public enum AlertChannel
{
    InApp = 1,
    Webhook = 2,
    Email = 3,
    Sms = 4,
}

public enum AlertDeliveryStatus
{
    Queued = 1,

    /// <summary>The receiving system took the message (HTTP 2xx, SMTP accepted, shown in the app). Not "read".</summary>
    Sent = 2,

    Retrying = 3,
    Failed = 4,

    /// <summary>Not sent: the channel is not set up on this installation or the person has no confirmed address for it.</summary>
    Unavailable = 5,

    /// <summary>Waiting for the end of the rule's quiet hours (never for an immediate alert).</summary>
    Deferred = 6,

    /// <summary>Not needed any more: the alert was acknowledged, resolved or revised before it went out.</summary>
    Cancelled = 7,

    /// <summary>Not sent: the person's access is limited to products this alert is not about (PSCP-149). Kept, so the history says who was left out.</summary>
    OutsideProducts = 8,
}

/// <summary>
/// Who hears about what (FR-083): an organisation administrator's routing rule. Products (none = all), the least urgent
/// priority it covers, people by role or by name, channels, a fallback for a channel that cannot deliver, an optional
/// escalation when nobody acknowledges, and optional quiet hours that never hold back an immediate alert.
/// </summary>
public sealed class AlertRule : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public required string Name { get; set; }
    public bool Enabled { get; set; } = true;
    public Guid[] ProductIds { get; set; } = [];

    /// <summary>The least urgent priority the rule sends: Immediate covers only immediate alerts, Normal covers all.</summary>
    public AlertPriority MinPriority { get; set; } = AlertPriority.Immediate;

    /// <summary>Role names (administrator, security-manager, operator, viewer): every active member holding one.</summary>
    public string[] Roles { get; set; } = [];

    public Guid[] UserIds { get; set; } = [];

    /// <summary>Channel wire names (in_app, webhook, email, sms).</summary>
    public string[] Channels { get; set; } = [];

    /// <summary>Where a person's message goes when an email or SMS cannot be sent (in_app or email); null: nowhere else.</summary>
    public string? Fallback { get; set; }

    /// <summary>Teams it tells, next to roles and named people (PSCP-146).</summary>
    public Guid[] TeamIds { get; set; } = [];

    /// <summary>Also the team that answers for the alert: the owner of its product, or the one it was handed over to.</summary>
    public bool ResponsibleTeam { get; set; }

    public TeamReach Reach { get; set; } = TeamReach.OnCall;

    /// <summary>What happens while nobody acknowledges, step by step (PSCP-147), the soonest first.</summary>
    public IReadOnlyList<EscalationStep> Escalation { get; set; } = [];

    /// <summary>Quiet hours ("22:00", "07:00") in <see cref="TimeZone"/>; email and SMS of non-immediate alerts wait.</summary>
    public string? QuietFrom { get; set; }

    public string? QuietTo { get; set; }
    public string TimeZone { get; set; } = "UTC";
    public int Revision { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
}

/// <summary>
/// One step of an escalation: after so many minutes without acknowledgement, counted from the alert, these people hear
/// about it on the channels of the rule.
/// </summary>
public sealed record EscalationStep(int AfterMinutes, string[] Roles, Guid[] UserIds, Guid[] TeamIds, bool ResponsibleTeam, TeamReach Reach);

/// <summary>
/// One vulnerability in one product of one organisation: the advisory matches behind it, how urgent it is and who took
/// it. One logical alert per advisory and product; a significant change (new, more urgent, newly in KEV, wider, open
/// again) is a new revision and the only thing that notifies anyone.
/// </summary>
public sealed class SecurityAlert : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid AdvisoryId { get; init; }
    public Guid ProductId { get; init; }

    /// <summary>The identifier scanners use (the single CVE alias, else the advisory id).</summary>
    public required string VulnerabilityId { get; set; }

    public AlertPriority Priority { get; set; }

    /// <summary>Why this priority, as codes (cvss_critical, severity_critical, kev, cvss_high, severity_high, epss_high).</summary>
    public string[] PriorityReasons { get; set; } = [];

    public AlertState State { get; set; } = AlertState.New;
    public int Revision { get; set; } = 1;
    public int Releases { get; set; }
    public int Matched { get; set; }
    public int Candidates { get; set; }
    public bool Kev { get; set; }
    public DateTimeOffset RaisedAt { get; init; }

    /// <summary>When the current revision was raised.</summary>
    public DateTimeOffset RevisedAt { get; set; }

    /// <summary>The response times count from here: raised, opened again or made more urgent (PSCP-148).</summary>
    public DateTimeOffset ClockFrom { get; set; }

    /// <summary>The time to acknowledge counts from here: the same, or the last handover.</summary>
    public DateTimeOffset WaitingSince { get; set; }

    public DateTimeOffset EvaluatedAt { get; set; }
    public Guid? OwnerId { get; set; }

    /// <summary>The team that answers for it: the owner of the product when it was raised, until somebody hands it over.</summary>
    public Guid? TeamId { get; set; }

    public DateTimeOffset? AcknowledgedAt { get; set; }
    public Guid? AcknowledgedBy { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public Guid? ResolvedBy { get; set; }
    public string? ResolvedReason { get; set; }
}

/// <summary>The alert's history, append-only: raised, revised, acknowledged, owner, handed_over, escalated, deadline_near, deadline_missed, resolved, reopened.</summary>
public sealed class SecurityAlertEvent : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid AlertId { get; init; }
    public DateTimeOffset At { get; init; }
    public required string Kind { get; init; }
    public int Revision { get; init; }
    public AlertPriority Priority { get; init; }
    public string[] Reasons { get; init; } = [];
    public int Releases { get; init; }
    public Guid? Actor { get; init; }

    /// <summary>The team that answered for the alert from this event on.</summary>
    public Guid? TeamId { get; init; }

    public string? Note { get; init; }
}

/// <summary>
/// One message of one alert revision to one person (or one webhook) on one channel and stage. The unique key is the
/// de-duplication: two rules naming the same person and channel give one message. Sent means the receiving system
/// accepted it; acknowledging is a separate act on the alert.
/// </summary>
public sealed class AlertDelivery : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid AlertId { get; init; }
    public int Revision { get; init; }

    /// <summary>"initial", "escalation" (its first step) or "escalation_2" and on, "near_…" or "missed_…" with the step of a deadline.</summary>
    public required string Stage { get; init; }

    public AlertChannel Channel { get; init; }
    public Guid? UserId { get; init; }
    public Guid? WebhookEndpointId { get; init; }
    public Guid? WebhookDeliveryId { get; set; }
    public Guid? RuleId { get; init; }

    /// <summary>The delivery this one replaces when that one could not be sent.</summary>
    public Guid? FallbackFor { get; init; }

    public AlertDeliveryStatus Status { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? NotBefore { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public string? LastError { get; set; }
}

/// <summary>A person's own channels in one organisation: the ones they allow (in-app always works).</summary>
public sealed class AlertPreference : ITenantOwned
{
    public Guid TenantId { get; init; }
    public Guid UserId { get; init; }
    public string[] Channels { get; set; } = [];
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// A person's email address or phone number for alerts, confirmed with a code sent to it. Belongs to the person, not
/// an organisation; stored encrypted, shown only as a hint.
/// </summary>
public sealed class AlertContact
{
    public Guid UserId { get; init; }
    public AlertChannel Channel { get; init; }
    public required string AddressProtected { get; set; }
    public required string Hint { get; set; }
    public DateTimeOffset? VerifiedAt { get; set; }
    public string? CodeHash { get; set; }
    public DateTimeOffset? CodeExpiresAt { get; set; }
    public int CodeAttempts { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Wire spelling shared by the API, the rules and the database.</summary>
public static class AlertWire
{
    public static string Channel(AlertChannel c) => c switch
    {
        AlertChannel.InApp => "in_app",
        AlertChannel.Webhook => "webhook",
        AlertChannel.Email => "email",
        AlertChannel.Sms => "sms",
        _ => throw new ArgumentOutOfRangeException(nameof(c)),
    };

    public static AlertChannel? ParseChannel(string? value) => value switch
    {
        "in_app" => AlertChannel.InApp,
        "webhook" => AlertChannel.Webhook,
        "email" => AlertChannel.Email,
        "sms" => AlertChannel.Sms,
        _ => null,
    };

    public static string Priority(AlertPriority p) => p switch
    {
        AlertPriority.Immediate => "immediate",
        AlertPriority.High => "high",
        AlertPriority.Normal => "normal",
        _ => throw new ArgumentOutOfRangeException(nameof(p)),
    };

    public static AlertPriority? ParsePriority(string? value) => value switch
    {
        "immediate" => AlertPriority.Immediate,
        "high" => AlertPriority.High,
        "normal" => AlertPriority.Normal,
        _ => null,
    };
}

/// <summary>What the priority of an alert rests on: the advisory's own data and the organisation's loaded KEV/EPSS files.</summary>
public sealed record AlertFacts(AdvisorySeverity Severity, double? CvssScore, bool Kev, double? EpssPercentile);

/// <summary>
/// The fixed priority policy (docs/69 §2). CVSS is the source's technical score, taken only when the advisory gives a
/// vector; a missing score is not "low". KEV and EPSS order the work; they never decide whether a release is affected.
/// </summary>
public static class AlertPolicy
{
    public static (AlertPriority Priority, string[] Reasons) Evaluate(AlertFacts f)
    {
        var immediate = new List<string>();
        if (f.CvssScore is >= 9.0)
        {
            immediate.Add("cvss_critical");
        }

        if (f.Severity == AdvisorySeverity.Critical)
        {
            immediate.Add("severity_critical");
        }

        if (f.Kev)
        {
            immediate.Add("kev");
        }

        if (immediate.Count > 0)
        {
            return (AlertPriority.Immediate, [.. immediate]);
        }

        var high = new List<string>();
        if (f.CvssScore is >= 7.0)
        {
            high.Add("cvss_high");
        }

        if (f.Severity == AdvisorySeverity.High)
        {
            high.Add("severity_high");
        }

        if (f.EpssPercentile is >= 0.95)
        {
            high.Add("epss_high");
        }

        return high.Count > 0 ? (AlertPriority.High, [.. high]) : (AlertPriority.Normal, f.CvssScore is null && f.Severity == AdvisorySeverity.Unknown ? ["no_score"] : []);
    }

    /// <summary>
    /// Whether the change from the previous revision is worth telling people: a new alert, more urgent, newly in KEV,
    /// more releases, or open again after it was resolved. Less urgent or fewer releases updates the alert quietly.
    /// </summary>
    public static string? Change(SecurityAlert? before, AlertPriority priority, bool kev, int releases)
    {
        if (before is null)
        {
            return "raised";
        }

        if (before.State == AlertState.Resolved)
        {
            return "reopened";
        }

        if (priority < before.Priority)
        {
            return "priority_raised";
        }

        if (kev && !before.Kev)
        {
            return "kev_added";
        }

        return releases > before.Releases ? "scope_widened" : null;
    }

    /// <summary>Whether a rule covers the alert: enabled, its product (or every product) and urgent enough.</summary>
    public static bool Covers(AlertRule rule, Guid productId, AlertPriority priority) =>
        rule.Enabled && (rule.ProductIds.Length == 0 || rule.ProductIds.Contains(productId)) && priority <= rule.MinPriority;

    /// <summary>
    /// The end of the quiet window that holds <paramref name="now"/>, or null when it is not quiet (or the window is not
    /// set). A window across midnight ("22:00" to "07:00") works; an unknown time zone counts as UTC.
    /// </summary>
    public static DateTimeOffset? QuietUntil(AlertRule rule, DateTimeOffset now)
    {
        if (!TryTime(rule.QuietFrom, out var from) || !TryTime(rule.QuietTo, out var to) || from == to)
        {
            return null;
        }

        var zone = Zone(rule.TimeZone) ?? TimeZoneInfo.Utc;
        var local = TimeZoneInfo.ConvertTime(now, zone);
        var time = TimeOnly.FromDateTime(local.DateTime);
        var inside = from < to ? time >= from && time < to : time >= from || time < to;
        if (!inside)
        {
            return null;
        }

        var endDate = DateOnly.FromDateTime(local.DateTime);
        if (from > to && time >= from)
        {
            endDate = endDate.AddDays(1);
        }

        var endLocal = endDate.ToDateTime(to);
        return new DateTimeOffset(endLocal, zone.GetUtcOffset(endLocal)).ToUniversalTime();
    }

    public static bool TryTime(string? value, out TimeOnly time) =>
        TimeOnly.TryParseExact(value ?? "", "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    public static TimeZoneInfo? Zone(string? id)
    {
        try
        {
            return string.IsNullOrWhiteSpace(id) ? null : TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return null;
        }
    }
}
