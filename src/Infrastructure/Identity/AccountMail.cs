// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Platform;
using Aftory.Infrastructure.Alerts;
using Aftory.Infrastructure.Notifications;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Identity;

/// <summary>
/// What became of the email with a one-time link. Status: sent (the mail server took it, which is not "read"), failed or
/// off. Reason: the code of the failure, or no_mailbox, no_address (the person has none) and no_public_url for off.
/// </summary>
public sealed record AccountMailResult(string Status, string? Address, string? Reason);

/// <summary>
/// Sends invitations and password links by email when the organisation can send email (PSCP-158, docs/106). It happens
/// while the administrator waits, because the link exists only in that one request: Aftory stores its hash, so a message
/// that did not go out is told at once and the administrator passes the link on, as without a mailbox.
/// </summary>
public sealed class AccountMail(AftoryDbContext db, OrganisationMail mail, WebhookOptions links, AlertOptions alerts, LocalAccountOptions accounts, AuditLog audit)
{
    public async Task<AccountMailResult> InviteAsync(IssuedInvitation issued, string? invitedBy, string? language, CancellationToken ct)
    {
        if (issued.Person is not { } person)
        {
            return new("off", null, "no_address");
        }

        // With a domain alone, or a provider alone, there is no password to set here.
        var entry = !accounts.Enabled ? MailTexts.Entry.CompanySignIn : issued.HasAccount ? MailTexts.Entry.ExistingAccount : MailTexts.Entry.NewPassword;
        return await SendAsync(person.Email, $"/invite#token={issued.Token}", (organisation, link) =>
            MailTexts.Invitation(mail.Language(language), organisation, person, invitedBy, entry, link, issued.ExpiresAt), "invitation.mailed", issued.TenantId, "invitation", issued.Id, ct);
    }

    public async Task<AccountMailResult> PasswordLinkAsync(Guid tenantId, IssuedPasswordReset issued, string? language, CancellationToken ct)
    {
        var address = await db.Users.Where(u => u.Id == issued.UserId).Select(u => u.Email).SingleAsync(ct);
        return address is null
            ? new("off", null, "no_address")
            : await SendAsync(address, $"/new-password#token={issued.Token}", (organisation, link) => MailTexts.PasswordLink(mail.Language(language), organisation, link, issued.ExpiresAt),
                "account.password_link_mailed", tenantId, "user", issued.UserId, ct);
    }

    private async Task<AccountMailResult> SendAsync(string address, string path, Func<string, string, MailText> write, string action, Guid tenantId, string objectType, Guid objectId, CancellationToken ct)
    {
        if (await mail.CurrentAsync(ct) is not { } mailbox)
        {
            return new("off", address, "no_mailbox");
        }

        // Only the address the operator set: one taken from the request could be somebody else's.
        if (links.Link(path) is not { } link)
        {
            return new("off", address, "no_public_url");
        }

        var organisation = await db.Tenants.Where(t => t.Id == tenantId).Select(t => t.Name).SingleAsync(ct);
        var text = write(organisation, link);
        try
        {
            await Smtp.SendAsync(mailbox, address, text.Subject, text.Body, alerts.TimeoutSeconds, null, ct);
        }
        catch (MailSendException ex)
        {
            await audit.AppendAsync(action, tenantId, AuditOutcome.Failed, objectType, objectId.ToString(), new { ex.Code }, ct);
            return new("failed", address, ex.Code);
        }

        await audit.AppendAsync(action, tenantId, AuditOutcome.Succeeded, objectType, objectId.ToString(), ct: ct);
        return new("sent", address, null);
    }
}
