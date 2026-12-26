// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net;
using System.Net.Mail;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;

namespace Aftory.Infrastructure.Notifications;

/// <summary>A mail server and the address messages leave from. OfOrganisation: its own mailbox, not the installation's.</summary>
public sealed record Mailbox(string Host, int Port, bool StartTls, string UserName, string Password, string From, string? FromName, string? ReplyTo, bool OfOrganisation);

/// <summary>How a failed email ends: try again later, refused for good, or not known whether it left (a person decides).</summary>
public enum SendFailure
{
    Retry = 1,
    Permanent = 2,
    Unknown = 3,
}

/// <summary>
/// Why an email did not go out: a stable code for the screen and a sentence for the history. Both hold the SMTP status at
/// most, never what the server said about the address.
/// </summary>
public sealed class MailSendException(string code, string message, SendFailure failure) : Exception(message)
{
    public string Code { get; } = code;

    public SendFailure Failure { get; } = failure;
}

/// <summary>Sends one plain-text email to one address: the only place in Aftory that talks SMTP.</summary>
public static class Smtp
{
    public static async Task SendAsync(Mailbox box, string to, string subject, string body, int timeoutSeconds, string? messageId, CancellationToken ct)
    {
        using var mail = new MailMessage(new MailAddress(box.From, box.FromName, Encoding.UTF8), new MailAddress(to))
        {
            Subject = subject,
            Body = body,
            BodyEncoding = Encoding.UTF8,
            SubjectEncoding = Encoding.UTF8,
            IsBodyHtml = false,
        };
        mail.Headers.Add("Auto-Submitted", "auto-generated");
        if (messageId is not null)
        {
            mail.Headers.Add("Message-ID", messageId);
        }

        if (!string.IsNullOrWhiteSpace(box.ReplyTo))
        {
            mail.ReplyToList.Add(box.ReplyTo);
        }

        using var client = new SmtpClient(box.Host, box.Port) { EnableSsl = box.StartTls, DeliveryMethod = SmtpDeliveryMethod.Network };
        if (box.UserName.Length > 0)
        {
            client.Credentials = new NetworkCredential(box.UserName, box.Password);
        }

        // SmtpClient.Timeout does not count for asynchronous sends.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        try
        {
            await client.SendMailAsync(mail, limit.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new MailSendException("timeout", string.Create(CultureInfo.InvariantCulture, $"The mail server did not finish within {timeoutSeconds} s."), SendFailure.Unknown);
        }
        catch (Exception ex) when (ex is SmtpException or IOException or SocketException or InvalidOperationException or AuthenticationException)
        {
            throw Explain(ex, box);
        }
    }

    private static MailSendException Explain(Exception ex, Mailbox box)
    {
        if (ex is SmtpFailedRecipientException refused)
        {
            return new("recipient_refused", $"SMTP {(int)refused.StatusCode}: the relay refused the recipient.", ByStatus(refused.StatusCode));
        }

        if (Find<AuthenticationException>(ex) is not null)
        {
            return new("tls", "The mail server's certificate was not accepted.", SendFailure.Permanent);
        }

        if (Find<SocketException>(ex) is
            {
                SocketErrorCode: SocketError.ConnectionRefused or SocketError.HostNotFound or SocketError.NoData or SocketError.HostUnreachable
            or SocketError.NetworkUnreachable or SocketError.TryAgain or SocketError.TimedOut
            })
        {
            // Not reached the server at all: safe to try again.
            return new("unreachable", "SMTP relay not reachable.", SendFailure.Retry);
        }

        if (ex is SmtpException { StatusCode: not SmtpStatusCode.GeneralFailure } answered)
        {
            var status = (int)answered.StatusCode;
            // 530, 534, 535, 538: the server wants a sign-in, or did not accept this one.
            return new(status is 530 or 534 or 535 or 538 ? "auth" : "rejected", $"SMTP {status}.", ByStatus(answered.StatusCode));
        }

        return ex is SmtpException { InnerException: null } && box.StartTls
            ? new("tls", "The mail server does not offer STARTTLS.", SendFailure.Permanent)
            // Broken mid-way: the message may have left.
            : new("interrupted", "The connection to the SMTP relay broke during the transfer; the message may or may not have left.", SendFailure.Unknown);
    }

    private static SendFailure ByStatus(SmtpStatusCode code) => (int)code is >= 400 and < 500 ? SendFailure.Retry : SendFailure.Permanent;

    private static T? Find<T>(Exception ex)
        where T : Exception
    {
        for (var e = ex; e is not null; e = e.InnerException)
        {
            if (e is T found)
            {
                return found;
            }
        }

        return null;
    }
}
