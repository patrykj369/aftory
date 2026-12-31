// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Aftory.Domain.Identity;

namespace Aftory.Domain.Notifications;

/// <summary>What the receiving end expects: Aftory's own signed JSON, a Slack incoming webhook or a Teams workflow.</summary>
public enum WebhookFormat
{
    Generic = 1,
    Slack = 2,
    Teams = 3,
}

/// <summary>What an endpoint is told about (PSCP-086, docs/55 §2).</summary>
public enum WebhookTopic
{
    /// <summary>Conditions that need someone: silent sources, failing synchronisations, jobs out of attempts, CRA deadlines.</summary>
    Alerts = 1,

    /// <summary>Fixed or not-affected results whose evidence expires within the overview's horizon (7 days).</summary>
    EvidenceExpiring = 2,

    /// <summary>A new fleet report, campaign report or customer evidence pack.</summary>
    Reports = 3,

    /// <summary>Security alerts of advisory monitoring (PSCP-091) that an alert rule sends to webhooks.</summary>
    Vulnerabilities = 4,

    /// <summary>A known issue was approved, or came back after its campaign was closed (docs/114 §8). Ids only.</summary>
    KnownIssues = 5,
}

public enum WebhookDeliveryStatus
{
    Queued = 1,
    Delivered = 2,

    /// <summary>The last attempt failed; the worker tries again with a growing delay.</summary>
    Retrying = 3,

    /// <summary>No more attempts: out of attempts, refused by the receiver (4xx) or the host is no longer allowed. Retry by hand.</summary>
    Failed = 4,

    /// <summary>The endpoint was switched off before the delivery went out.</summary>
    Skipped = 5,
}

/// <summary>
/// One address the organisation's administrator chose to notify (PSCP-086). The URL and the signing secret are stored
/// only encrypted: a Slack or Teams webhook URL is itself a credential.
/// </summary>
public sealed class WebhookEndpoint : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public required string Name { get; set; }
    public required string UrlProtected { get; set; }

    /// <summary>Scheme, host and port only; the path and query (often the credential) are never shown again.</summary>
    public required string UrlHint { get; set; }

    /// <summary>Host and port the URL points to, for the operator's allow-list check on every delivery.</summary>
    public required string Host { get; set; }

    public int Port { get; set; }
    public WebhookFormat Format { get; set; }

    /// <summary>"en" or "pl": the language of the text in Slack and Teams messages.</summary>
    public required string Language { get; set; }

    /// <summary>Subscribed topics in wire spelling (alerts, evidence_expiring, reports).</summary>
    public string[] Topics { get; set; } = [];

    public required string SecretProtected { get; set; }
    public bool Enabled { get; set; } = true;
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
    public DateTimeOffset SecretRotatedAt { get; set; }
}

/// <summary>One message to one endpoint, with its attempts. The payload holds no names, hosts or vulnerability details.</summary>
public sealed class WebhookDelivery : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid EndpointId { get; init; }
    public required string EventType { get; init; }

    /// <summary>The event (<see cref="WebhookEvent"/>) as JSON; rendered for the endpoint's format at sending time.</summary>
    public required string Payload { get; init; }

    public WebhookDeliveryStatus Status { get; set; } = WebhookDeliveryStatus.Queued;
    public int Attempts { get; set; }
    public DateTimeOffset? LastAttemptAt { get; set; }
    public int? LastStatusCode { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? DeliveredAt { get; set; }
}

/// <summary>
/// A condition the notification sweep has already announced, so it is told once when it appears and, for conditions,
/// once when it clears. Not evidence: rows come and go with the condition.
/// </summary>
public sealed class WebhookSignal : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public required string Topic { get; init; }
    public required string Key { get; init; }
    public DateTimeOffset RaisedAt { get; init; }
    public DateTimeOffset? ClearedAt { get; set; }
}

/// <summary>Wire names, shared by the API, the payload and the database.</summary>
public static class WebhookWire
{
    public static string Topic(WebhookTopic topic) => topic switch
    {
        WebhookTopic.Alerts => "alerts",
        WebhookTopic.EvidenceExpiring => "evidence_expiring",
        WebhookTopic.Reports => "reports",
        WebhookTopic.Vulnerabilities => "vulnerabilities",
        WebhookTopic.KnownIssues => "known_issues",
        _ => throw new ArgumentOutOfRangeException(nameof(topic)),
    };

    public static WebhookTopic? ParseTopic(string? value) => value switch
    {
        "alerts" => WebhookTopic.Alerts,
        "evidence_expiring" => WebhookTopic.EvidenceExpiring,
        "reports" => WebhookTopic.Reports,
        "vulnerabilities" => WebhookTopic.Vulnerabilities,
        "known_issues" => WebhookTopic.KnownIssues,
        _ => null,
    };

    public static WebhookFormat? ParseFormat(string? value) => value switch
    {
        "generic" => WebhookFormat.Generic,
        "slack" => WebhookFormat.Slack,
        "teams" => WebhookFormat.Teams,
        _ => null,
    };

    public static string Format(WebhookFormat format) => format switch
    {
        WebhookFormat.Generic => "generic",
        WebhookFormat.Slack => "slack",
        WebhookFormat.Teams => "teams",
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };

    public static readonly string[] Languages = ["en", "pl"];
}

/// <summary>A URL the operator allows, split into what the allow-list and the screen need.</summary>
public sealed record WebhookTarget(Uri Url, string Host, int Port, string Hint);

/// <summary>
/// Where a webhook may point (SSRF, docs/47 §3). The installation's operator lists the hosts (<c>Webhooks:AllowedHosts</c>),
/// as for Dependency-Track: an organisation administrator cannot make the server call its database, the cloud metadata
/// address or another internal service. An entry is <c>host</c>, <c>host:port</c> or <c>*.domain</c> (with an optional
/// port); without a port only the scheme's default port is allowed. Plain http only when the operator allows it.
/// </summary>
public static class WebhookUrls
{
    public const int MaxLength = 2000;

    public static IReadOnlyList<string> ParseAllowList(string? value) =>
        [.. (value ?? "").Split([',', ' ', ';', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Select(e => e.Trim().ToLowerInvariant()).Where(e => e.Length > 0).Distinct(StringComparer.Ordinal)];

    /// <summary>The target, or an error text for the field: not absolute, credentials in it, a fragment, a scheme not allowed.</summary>
    public static (WebhookTarget? Target, string? Error) Parse(string? url, bool allowHttp)
    {
        var text = url?.Trim() ?? "";
        if (text.Length == 0 || text.Length > MaxLength || !Uri.TryCreate(text, UriKind.Absolute, out var uri))
        {
            return (null, $"An absolute https URL of at most {MaxLength} characters.");
        }

        if (uri.Scheme != Uri.UriSchemeHttps && !(allowHttp && uri.Scheme == Uri.UriSchemeHttp))
        {
            return (null, allowHttp ? "Only http and https URLs." : "Only https URLs (plain http needs Webhooks:AllowHttp on this installation).");
        }

        if (uri.UserInfo.Length > 0 || uri.Fragment.Length > 0)
        {
            return (null, "No user name, password or fragment in the URL.");
        }

        var host = uri.IdnHost.ToLowerInvariant();
        var hint = uri.IsDefaultPort ? $"{uri.Scheme}://{host}/…" : $"{uri.Scheme}://{host}:{uri.Port.ToString(CultureInfo.InvariantCulture)}/…";
        return (new WebhookTarget(uri, host, uri.Port, hint), null);
    }

    public static bool IsAllowed(string host, int port, string scheme, IReadOnlyList<string> allowList)
    {
        var defaultPort = scheme == Uri.UriSchemeHttp ? 80 : 443;
        foreach (var entry in allowList)
        {
            var (pattern, entryPort) = SplitPort(entry);
            if ((entryPort ?? defaultPort) != port)
            {
                continue;
            }

            if (pattern.StartsWith("*.", StringComparison.Ordinal)
                ? host.EndsWith(pattern[1..], StringComparison.Ordinal) && host.Length > pattern.Length - 1
                : string.Equals(host, pattern, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static (string Host, int? Port) SplitPort(string entry)
    {
        var colon = entry.LastIndexOf(':');
        // An IPv6 literal ([::1]) keeps its colons inside the brackets.
        if (colon > 0 && colon > entry.LastIndexOf(']') && int.TryParse(entry[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var port))
        {
            return (entry[..colon], port);
        }

        return (entry, null);
    }
}

/// <summary>
/// The signature every delivery carries (docs/55 §3): HMAC-SHA256 with the endpoint's secret over
/// <c>{timestamp}.{body}</c>, hex, as <c>v1=…</c>. The timestamp in the signed text lets the receiver refuse an old
/// message replayed later; the delivery id lets it drop a retry it already handled.
/// </summary>
public static class WebhookSignature
{
    public const string Prefix = "whsec_";

    public static string NewSecret() => Prefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string Sign(string secret, long timestamp, string body)
    {
        var mac = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret),
            Encoding.UTF8.GetBytes($"{timestamp.ToString(CultureInfo.InvariantCulture)}.{body}"));
        return "v1=" + Convert.ToHexStringLower(mac);
    }

    /// <summary>What a receiver does; here for tests and as the reference for docs/55.</summary>
    public static bool Verify(string secret, long timestamp, string body, string? header, DateTimeOffset now, TimeSpan tolerance)
    {
        if (header is null || Math.Abs(now.ToUnixTimeSeconds() - timestamp) > tolerance.TotalSeconds)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Sign(secret, timestamp, body)), Encoding.ASCII.GetBytes(header));
    }
}

/// <summary>
/// An event as it is queued. <see cref="Data"/> carries only identifiers, codes, counts and times: no customer or product
/// names, no host names, no vulnerability identifiers. The receiver follows <see cref="LinkPath"/> into Aftory, where
/// the person signs in and sees the details their role allows.
/// </summary>
public sealed record WebhookEvent(string Type, DateTimeOffset OccurredAt, IReadOnlyDictionary<string, object?> Data, string LinkPath);

/// <summary>Alert codes the sweep raises per organisation (docs/55 §2).</summary>
public static class WebhookAlerts
{
    public const string SourceSilent = "source_silent";
    public const string SourceDegraded = "source_degraded";
    public const string SourceQuarantining = "source_quarantining";
    public const string DependencyTrackNeedsAction = "dependency_track_needs_action";
    public const string JobsDeadLettered = "jobs_dead_lettered";
    public const string CraDeadlineSoon = "cra_deadline_soon";
    public const string CraDeadlineMissed = "cra_deadline_missed";

    /// <summary>A new vulnerability report waits for a decision (PSCP-099).</summary>
    public const string ReportReceived = "vulnerability_report_received";
    public const string ReportAnswerOverdue = "vulnerability_report_overdue";
    public const string SecurityTxtExpiring = "security_txt_expiring";

    /// <summary>A reminder is told once and never "cleared": the CRA warning turns into a missed deadline or the step is done.</summary>
    public static bool IsReminder(string code) => code is CraDeadlineSoon or ReportReceived or SecurityTxtExpiring;

    public static string Severity(string code) => code is CraDeadlineMissed or JobsDeadLettered ? "critical" : "warning";
}

/// <summary>
/// The text of Slack and Teams messages, in the endpoint's language. Short, with the link; details stay in Aftory.
/// </summary>
public static class WebhookTexts
{
    public static string Title(WebhookEvent e, string language)
    {
        var pl = language == "pl";
        string Data(string key) => Convert.ToString(e.Data.GetValueOrDefault(key), CultureInfo.InvariantCulture) ?? "";
        return e.Type switch
        {
            "alert.raised" => AlertText(Data("code"), pl, Data("count"), Data("hours")),
            "alert.cleared" => (pl ? "Rozwiązane: " : "Resolved: ") + AlertText(Data("code"), pl, Data("count"), Data("hours")),
            "evidence.expiring" => pl
                ? $"Wyniki „naprawiona” lub „niepodatna”, które wygasają w ciągu 7 dni: {Data("expiring")} (nowe: {Data("new")}), najwcześniej {Date(e, "earliestValidUntil")}."
                : $"Fixed or not-affected results expiring within 7 days: {Data("expiring")} ({Data("new")} new), the first on {Date(e, "earliestValidUntil")}.",
            "report.created" => (Data("kind"), pl) switch
            {
                ("fleet_report", true) => Data("trigger") == "scheduled" ? "Gotowy jest nowy cykliczny raport o instalacjach." : "Gotowy jest nowy raport o instalacjach.",
                ("fleet_report", false) => Data("trigger") == "scheduled" ? "A new scheduled installation report is ready." : "A new installation report is ready.",
                ("campaign_report", true) => "Gotowy jest nowy raport kampanii.",
                ("campaign_report", false) => "A new campaign report is ready.",
                (_, true) => "Gotowy jest nowy pakiet dowodów dla klienta.",
                _ => "A new customer evidence pack is ready.",
            },
            "vulnerability.alert" => VulnerabilityText(Data("priority"), Data("change"), Data("releases"), Data("stage").StartsWith("escalation", StringComparison.Ordinal), pl),
            "known_issue.approved" => pl ? "Zatwierdzono znany problem albo zmianę jego treści." : "A known issue, or a change to what it says, was approved.",
            "known_issue.returned" => pl ? "Znany problem wrócił: jego kampania jest znowu otwarta." : "A known issue is back: its campaign is open again.",
            "webhook.test" => pl ? "Wiadomość testowa z Aftory: webhook działa." : "Test message from Aftory: the webhook works.",
            _ => e.Type,
        };
    }

    public static string OpenLabel(string language) => language == "pl" ? "Otwórz w Aftory" : "Open in Aftory";

    private static string Date(WebhookEvent e, string key) =>
        e.Data.GetValueOrDefault(key) is DateTimeOffset d ? d.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture)
        : Convert.ToString(e.Data.GetValueOrDefault(key), CultureInfo.InvariantCulture) ?? "";

    private static string VulnerabilityText(string priority, string change, string releases, bool escalation, bool pl)
    {
        var p = (priority, pl) switch
        {
            ("immediate", true) => "Natychmiastowy alert bezpieczeństwa",
            ("high", true) => "Alert bezpieczeństwa o wysokim priorytecie",
            (_, true) => "Alert bezpieczeństwa",
            ("immediate", false) => "Immediate security alert",
            ("high", false) => "High priority security alert",
            _ => "Security alert",
        };
        var what = (change, pl) switch
        {
            ("priority_raised", true) => "podatność stała się pilniejsza",
            ("kev_added", true) => "podatność trafiła do katalogu KEV",
            ("scope_widened", true) => "podatność dotyczy kolejnych wydań",
            ("handed_over", true) => "alert przekazano innemu zespołowi",
            ("deadline_near", true) => "zbliża się termin reakcji",
            ("deadline_missed", true) => "minął termin reakcji",
            ("reopened", true) => "zamknięty alert otworzył się ponownie",
            (_, true) => "nowa podatność może dotyczyć produktu",
            ("priority_raised", false) => "a vulnerability became more urgent",
            ("kev_added", false) => "a vulnerability was added to the KEV catalogue",
            ("scope_widened", false) => "a vulnerability affects more releases",
            ("handed_over", false) => "an alert was handed over to another team",
            ("deadline_near", false) => "a response deadline is near",
            ("deadline_missed", false) => "a response deadline has passed",
            ("reopened", false) => "a resolved alert opened again",
            _ => "a new vulnerability may affect a product",
        };
        var esc = escalation ? (pl ? " Nikt jeszcze go nie potwierdził." : " Nobody has acknowledged it yet.") : "";
        return pl ? $"{p}: {what} (wydania: {releases}).{esc}" : $"{p}: {what} ({releases} releases).{esc}";
    }

    private static string AlertText(string code, bool pl, string count, string hours) => code switch
    {
        WebhookAlerts.SourceSilent => pl ? "Źródło dowodów przestało przysyłać zdarzenia." : "An evidence source has stopped sending events.",
        WebhookAlerts.SourceDegraded => pl ? "Źródło dowodów przysyła zdarzenia, które są odrzucane." : "An evidence source sends events that are refused.",
        WebhookAlerts.SourceQuarantining => pl ? "Zdarzenia źródła dowodów trafiają do kwarantanny." : "Events of an evidence source go to quarantine.",
        WebhookAlerts.DependencyTrackNeedsAction => pl
            ? "Synchronizacja z Dependency-Track wymaga poprawki przez człowieka."
            : "A Dependency-Track synchronisation needs someone to fix it.",
        WebhookAlerts.JobsDeadLettered => pl
            ? $"Zadania w tle, które wyczerpały próby: {count}. Czekają na ponowienie ręczne."
            : $"Background jobs out of attempts: {count}. They wait for a manual retry.",
        WebhookAlerts.CraDeadlineSoon => pl
            ? $"Termin zgłoszenia CRA mija za mniej niż {hours} h."
            : $"A CRA reporting deadline is less than {hours} hours away.",
        WebhookAlerts.CraDeadlineMissed => pl
            ? "Termin zgłoszenia CRA minął, a krok nie jest zapisany."
            : "A CRA reporting deadline has passed and the step is not recorded.",
        WebhookAlerts.ReportReceived => pl
            ? "Przyszło nowe zgłoszenie podatności i czeka na decyzję."
            : "A new vulnerability report has arrived and waits for a decision.",
        WebhookAlerts.ReportAnswerOverdue => pl
            ? "Minął termin odpowiedzi na zgłoszenie podatności."
            : "The time to answer a vulnerability report has passed.",
        WebhookAlerts.SecurityTxtExpiring => pl
            ? "Plik security.txt traci ważność w ciągu 30 dni albo już ją stracił. Ustaw nową datę i opublikuj plik ponownie."
            : "The security.txt file expires within 30 days or has expired. Set a new date and publish the file again.",
        _ => code,
    };
}
