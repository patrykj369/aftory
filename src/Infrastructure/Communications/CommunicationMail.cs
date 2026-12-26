// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Infrastructure.Alerts;
using Aftory.Infrastructure.Notifications;

namespace Aftory.Infrastructure.Communications;

/// <summary>
/// Security notices to customers (PSCP-092, docs/70). Emails go through the same SMTP relay of the operator as alert
/// emails (<c>Alerts:Smtp</c>); a notice may use its own sender and reply-to address.
/// </summary>
public sealed class CommunicationOptions
{
    /// <summary>Sender of notices; empty means the alerts sender (<c>Alerts:Smtp:From</c>).</summary>
    public string From { get; init; } = "";

    /// <summary>Where customers' answers go (Reply-To and the "Questions" line of the template). Optional.</summary>
    public string ReplyTo { get; init; } = "";

    /// <summary>Attempts per email while the relay answers "try later" or cannot be reached.</summary>
    public int MaxAttempts { get; init; } = 6;

    /// <summary>Days a person's confirmation of a contact stays current; an older one is not written to.</summary>
    public int ContactValidityDays { get; init; } = 365;

    /// <summary>Installations of a product a notice can cover; a larger product cannot be approved (nobody is left out silently).</summary>
    public int MaxInstallations { get; init; } = 2000;
}

/// <summary>
/// Sends one notice to one contact, with a stable Message-ID per delivery. The operator's sender and answer address go with
/// the operator's mail server; an organisation with a mailbox of its own (PSCP-158) writes from that one.
/// </summary>
public sealed class NoticeMailer(OrganisationMail mail, AlertOptions alerts, CommunicationOptions options)
{
    public async Task<string?> SenderAsync(CancellationToken ct) => (await MailboxAsync(ct))?.From;

    public async Task<bool> AvailableAsync(CancellationToken ct) => await MailboxAsync(ct) is not null;

    /// <summary>Where customers' answers go, as the notice says it.</summary>
    public async Task<string?> ReplyToAsync(CancellationToken ct) => await MailboxAsync(ct) is { } box ? box.ReplyTo : Clean(options.ReplyTo);

    public async Task SendAsync(string address, string subject, string body, string messageId, CancellationToken ct)
    {
        var mailbox = await MailboxAsync(ct)
            ?? throw new MailSendException("no_mailbox", "No mailbox is set up, neither for the organisation nor for this installation.", SendFailure.Permanent);
        await Smtp.SendAsync(mailbox, address, subject, body, alerts.TimeoutSeconds, $"<{messageId}@aftory.notice>", ct);
    }

    private async Task<Mailbox?> MailboxAsync(CancellationToken ct)
    {
        if (await mail.CurrentAsync(ct) is { OfOrganisation: true } own)
        {
            return own;
        }

        // The operator may name a sender for notices alone.
        var sender = Clean(options.From) ?? Clean(alerts.Smtp.From);
        return string.IsNullOrWhiteSpace(alerts.Smtp.Host) || sender is null
            ? null
            : new Mailbox(alerts.Smtp.Host, alerts.Smtp.Port, alerts.Smtp.StartTls, alerts.Smtp.UserName, alerts.Smtp.Password, sender, null, Clean(options.ReplyTo), false);
    }

    private static string? Clean(string value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
