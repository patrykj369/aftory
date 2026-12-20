// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Mail;
using System.Net.Sockets;
using System.Text;
using Aftory.Infrastructure.Alerts;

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

/// <summary>How a failed email ends: try again later, refused for good, or not known whether it left (a person decides).</summary>
public enum SendFailure
{
    Retry = 1,
    Permanent = 2,
    Unknown = 3,
}

/// <summary>Why an email did not go out. The message carries the SMTP code only, never what the server said about the address.</summary>
public sealed class NoticeSendException(string message, SendFailure failure) : Exception(message)
{
    public SendFailure Failure { get; } = failure;
}

/// <summary>Sends one plain-text email to one address. No HTML, one recipient, a stable Message-ID per delivery.</summary>
public sealed class NoticeMailer(AlertOptions alerts, CommunicationOptions options)
{
    public string Sender => options.From.Length > 0 ? options.From : alerts.Smtp.From;

    public bool Available => !string.IsNullOrWhiteSpace(alerts.Smtp.Host) && !string.IsNullOrWhiteSpace(Sender);

    public async Task SendAsync(string address, string subject, string body, string messageId, CancellationToken ct)
    {
        if (!Available)
        {
            throw new NoticeSendException("No SMTP relay is set up on this installation (Alerts:Smtp).", SendFailure.Permanent);
        }

        var smtp = alerts.Smtp;
        using var mail = new MailMessage(Sender, address)
        {
            Subject = subject,
            Body = body,
            BodyEncoding = Encoding.UTF8,
            SubjectEncoding = Encoding.UTF8,
            IsBodyHtml = false,
        };
        mail.Headers.Add("Message-ID", $"<{messageId}@aftory.notice>");
        mail.Headers.Add("Auto-Submitted", "auto-generated");
        if (options.ReplyTo.Length > 0)
        {
            mail.ReplyToList.Add(options.ReplyTo);
        }

        using var client = new SmtpClient(smtp.Host, smtp.Port)
        {
            EnableSsl = smtp.StartTls,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            Timeout = alerts.TimeoutSeconds * 1000,
        };
        if (smtp.UserName.Length > 0)
        {
            client.Credentials = new NetworkCredential(smtp.UserName, smtp.Password);
        }

        try
        {
            await client.SendMailAsync(mail, ct);
        }
        catch (SmtpFailedRecipientException ex)
        {
            throw new NoticeSendException($"SMTP {(int)ex.StatusCode}: the relay refused the recipient.", Classify(ex.StatusCode));
        }
        catch (SmtpException ex) when (ex.StatusCode != SmtpStatusCode.GeneralFailure)
        {
            throw new NoticeSendException($"SMTP {(int)ex.StatusCode}.", Classify(ex.StatusCode));
        }
        catch (Exception ex) when (ex is SmtpException or IOException or SocketException or InvalidOperationException)
        {
            // Not reached the relay at all: safe to try again. Broken mid-way: the message may have left.
            throw Unreached(ex)
                ? new NoticeSendException("SMTP relay not reachable.", SendFailure.Retry)
                : new NoticeSendException("The connection to the SMTP relay broke during the transfer; the message may or may not have left.", SendFailure.Unknown);
        }
    }

    private static SendFailure Classify(SmtpStatusCode code) => (int)code is >= 400 and < 500 ? SendFailure.Retry : SendFailure.Permanent;

    private static bool Unreached(Exception ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
        {
            if (e is SocketException
                {
                    SocketErrorCode: SocketError.ConnectionRefused or SocketError.HostNotFound or SocketError.HostUnreachable
                or SocketError.NetworkUnreachable or SocketError.TryAgain
                })
            {
                return true;
            }
        }

        return false;
    }
}
