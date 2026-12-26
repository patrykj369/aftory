// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Alerts;
using Aftory.Infrastructure.Notifications;

namespace Aftory.Infrastructure.Alerts;

/// <summary>
/// Email and SMS for security alerts (PSCP-091, docs/69 §4). Both go through gateways the installation's operator sets
/// up (an SMTP relay, an organisation's SMS gateway over HTTPS); an organisation may use a mailbox of its own instead of the
/// relay (PSCP-158). Aftory brings no provider and opens no account. Without a gateway the channel is unavailable and says so.
/// </summary>
public sealed class AlertOptions
{
    public SmtpOptions Smtp { get; init; } = new();
    public SmsOptions Sms { get; init; } = new();

    /// <summary>"en" or "pl": the language of emails and SMS.</summary>
    public string Language { get; init; } = "en";

    /// <summary>Attempts per email or SMS before it fails and the rule's fallback takes over.</summary>
    public int MaxAttempts { get; init; } = 6;

    public int TimeoutSeconds { get; init; } = 15;

    /// <summary>Minutes a confirmation code for an address stays valid.</summary>
    public int CodeMinutes { get; init; } = 15;

    public bool EmailAvailable => !string.IsNullOrWhiteSpace(Smtp.Host) && !string.IsNullOrWhiteSpace(Smtp.From);

    public bool SmsAvailable => Uri.TryCreate(Sms.Url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps;
}

public sealed class SmtpOptions
{
    public string Host { get; init; } = "";
    public int Port { get; init; } = 587;

    /// <summary>STARTTLS before anything is sent; off only for a relay inside the operator's network.</summary>
    public bool StartTls { get; init; } = true;

    public string UserName { get; init; } = "";
    public string Password { get; init; } = "";
    public string From { get; init; } = "";
}

public sealed class SmsOptions
{
    /// <summary>The organisation's SMS gateway (https only). Aftory POSTs JSON <c>{"to": "+48…", "text": "…"}</c>.</summary>
    public string Url { get; init; } = "";

    /// <summary>The Authorization header value the gateway expects (for example "Bearer …"). Never logged.</summary>
    public string Authorization { get; init; } = "";
}

/// <summary>The SMS gateway's HTTP handler; tests replace it with a fake gateway. No redirects are followed.</summary>
public sealed class AlertTransport : IDisposable
{
    public AlertTransport() : this(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(10) })
    {
    }

    public AlertTransport(HttpMessageHandler handler) => Handler = handler;

    public HttpMessageHandler Handler { get; }

    public void Dispose() => Handler.Dispose();
}

/// <summary>Why a message did not go out, and whether trying again can help.</summary>
public sealed class AlertSendException(string message, bool retry) : Exception(message)
{
    public bool Retry { get; } = retry;
}

/// <summary>Sends one email or SMS. Only the gateway's status is kept, never what it answered.</summary>
public sealed class AlertSender(AlertOptions options, AlertTransport transport, OrganisationMail mail)
{
    /// <summary>Whether a channel can deliver. <paramref name="person"/>: outside any organisation, for messages about their own address.</summary>
    public async Task<bool> AvailableAsync(AlertChannel channel, CancellationToken ct, Guid? person = null) => channel switch
    {
        AlertChannel.Email => await MailboxAsync(person, ct) is not null,
        AlertChannel.Sms => options.SmsAvailable,
        _ => true,
    };

    public async Task SendAsync(AlertChannel channel, string address, AlertMessage message, CancellationToken ct, Guid? person = null)
    {
        switch (channel)
        {
            case AlertChannel.Email:
                await EmailAsync(address, message, person, ct);
                break;
            case AlertChannel.Sms:
                await SmsAsync(address, message.Text, ct);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(channel));
        }
    }

    private Task<Mailbox?> MailboxAsync(Guid? person, CancellationToken ct) => person is { } id ? mail.ForPersonAsync(id, ct) : mail.CurrentAsync(ct);

    private async Task EmailAsync(string address, AlertMessage message, Guid? person, CancellationToken ct)
    {
        if (await MailboxAsync(person, ct) is not { } mailbox)
        {
            throw new AlertSendException("No mailbox is set up, neither for the organisation nor for this installation.", false);
        }

        try
        {
            await Smtp.SendAsync(mailbox, address, message.Subject, message.Body, options.TimeoutSeconds, null, ct);
        }
        catch (MailSendException ex)
        {
            // An alert that may have left is sent again: twice is better than not at all.
            throw new AlertSendException(ex.Message, ex.Failure != SendFailure.Permanent);
        }
    }

    private async Task SmsAsync(string number, string text, CancellationToken ct)
    {
        if (!options.SmsAvailable)
        {
            throw new AlertSendException("No SMS gateway is set up on this installation (Alerts:Sms:Url).", false);
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, options.Sms.Url)
        {
            Content = new StringContent(new JsonObject { ["to"] = number, ["text"] = text }.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.UserAgent.ParseAdd("Aftory-Alerts/1");
        if (options.Sms.Authorization.Length > 0)
        {
            request.Headers.TryAddWithoutValidation("Authorization", options.Sms.Authorization);
        }

        try
        {
            using var client = new HttpClient(transport.Handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds) };
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.IsSuccessStatusCode)
            {
                return;
            }

            var status = (int)response.StatusCode;
            var retry = status >= 500 || response.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests;
            throw new AlertSendException(status is >= 300 and < 400 ? $"HTTP {status}: redirects are not followed." : $"HTTP {status}.", retry);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new AlertSendException(ex is TaskCanceledException ? $"No answer within {options.TimeoutSeconds} s." : $"Not reachable: {Short(ex.Message)}", true);
        }
    }

    private static string Short(string text) => text.Length <= 200 ? text : text[..200];
}

/// <summary>
/// What an email or SMS says. Like a webhook (docs/55 §2): the priority, the kind of change, a count and the link; no
/// product, customer or release names, versions or vulnerability identifiers. The details need a sign-in.
/// </summary>
public sealed record AlertMessage(string Subject, string Body, string Text)
{
    public static AlertMessage ForAlert(string language, AlertPriority priority, string change, int releases, string? link, bool escalation)
    {
        var pl = language == "pl";
        var p = (priority, pl) switch
        {
            (AlertPriority.Immediate, true) => "natychmiastowy",
            (AlertPriority.High, true) => "wysoki",
            (_, true) => "zwykły",
            (AlertPriority.Immediate, false) => "immediate",
            (AlertPriority.High, false) => "high",
            _ => "normal",
        };
        var what = (change, pl) switch
        {
            ("priority_raised", true) => "Podatność stała się pilniejsza",
            ("kev_added", true) => "Podatność trafiła do katalogu KEV",
            ("scope_widened", true) => "Podatność dotyczy kolejnych wydań",
            ("handed_over", true) => "Zespół przekazał Ci alert",
            ("deadline_near", true) => "Zbliża się termin alertu, za który odpowiadasz",
            ("deadline_missed", true) => "Minął termin alertu, za który odpowiadasz",
            ("reopened", true) => "Zamknięty alert otworzył się ponownie",
            (_, true) => "Nowa podatność może dotyczyć produktu",
            ("priority_raised", false) => "A vulnerability became more urgent",
            ("kev_added", false) => "A vulnerability was added to the KEV catalogue",
            ("scope_widened", false) => "A vulnerability affects more releases",
            ("handed_over", false) => "A team handed an alert over to you",
            ("deadline_near", false) => "The deadline of an alert you answer for is near",
            ("deadline_missed", false) => "The deadline of an alert you answer for has passed",
            ("reopened", false) => "A resolved alert opened again",
            _ => "A new vulnerability may affect a product",
        };
        var count = releases.ToString(CultureInfo.InvariantCulture);
        var esc = escalation ? (pl ? " Nikt jeszcze go nie potwierdził." : " Nobody has acknowledged it yet.") : "";
        var line = pl ? $"{what} (wydania: {count}).{esc}" : $"{what} ({count} releases).{esc}";
        var subject = pl ? $"Aftory: alert bezpieczeństwa, priorytet {p}" : $"Aftory: {p} security alert";
        var open = link is null
            ? pl ? "Szczegóły po zalogowaniu w Aftory." : "Sign in to Aftory for the details."
            : pl ? $"Szczegóły po zalogowaniu: {link}" : $"Details after signing in: {link}";
        var body = $"{line}\n\n{open}\n\n" + (pl
            ? "Ta wiadomość nie zawiera nazw produktów, klientów ani identyfikatorów podatności. Potwierdź alert w Aftory."
            : "This message holds no product, customer or vulnerability names. Acknowledge the alert in Aftory.");
        var sms = pl ? $"Aftory: alert {p}. {line} {link}" : $"Aftory: {p} alert. {line} {link}";
        return new(subject, body, sms.Trim());
    }

    public static AlertMessage ForCode(string language, string code, int minutes) => language == "pl"
        ? new("Aftory: kod potwierdzający", $"Twój kod do potwierdzenia adresu dla alertów Aftory: {code}\n\nKod jest ważny {minutes} min. Jeśli to nie Ty, zignoruj tę wiadomość.",
            $"Aftory: kod {code} (ważny {minutes} min)")
        : new("Aftory: confirmation code", $"Your code to confirm this address for Aftory alerts: {code}\n\nIt is valid for {minutes} minutes. If this was not you, ignore this message.",
            $"Aftory: code {code} (valid {minutes} min)");

    public static AlertMessage ForTest(string language) => language == "pl"
        ? new("Aftory: wiadomość testowa", "Wiadomość testowa z Aftory: ten kanał alertów działa.", "Aftory: wiadomość testowa, kanał działa.")
        : new("Aftory: test message", "Test message from Aftory: this alert channel works.", "Aftory: test message, the channel works.");
}
