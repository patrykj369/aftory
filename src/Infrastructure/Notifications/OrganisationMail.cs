// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;
using Aftory.Domain.Notifications;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Alerts;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Notifications;

/// <summary>What the operator decides about organisations' mailboxes (section <c>Mail</c>, docs/106 §3).</summary>
public sealed class MailOptions
{
    /// <summary>
    /// Mail servers an administrator may enter, separated by commas or spaces: <c>smtp.firma.pl, *.example.com</c>. Empty: any,
    /// on the ports mail servers use. <c>host:port</c> also opens another port.
    /// </summary>
    public string AllowedHosts { get; init; } = "";

    public bool Allows(string host, int port)
    {
        var entries = WebhookUrls.ParseAllowList(AllowedHosts);
        return OrganisationMailbox.Ports.Contains(port) && (entries.Count == 0 || entries.Any(e => e == host || (e.StartsWith("*.", StringComparison.Ordinal) && host.EndsWith(e[1..], StringComparison.Ordinal))))
            || entries.Contains(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{host}:{port}"));
    }
}

public sealed record MailboxInput(string? Host, int? Port, bool? StartTls, string? UserName, string? Password, string? FromAddress, string? FromName, string? ReplyTo);

/// <summary>Field: what in the form is wrong. Code: why the mail server did not take the test message.</summary>
public sealed record MailboxSaved(OrganisationMailbox? Mailbox, string? Field = null, string? Detail = null, string? Code = null);

/// <summary>
/// Where an organisation's messages leave from (PSCP-158, docs/106): its own mailbox, or the mail server the operator set up
/// for the whole installation. Every email Aftory sends asks here.
/// </summary>
public sealed class OrganisationMail(AftoryDbContext db, ITenantScope scope, IdentityService identity, AlertOptions alerts, MailOptions options, IDataProtectionProvider protection, AuditLog audit, IClock clock)
{
    private const string Purpose = "Aftory.Mailbox.Password.v1";

    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("Mailbox settings used outside a tenant scope.");

    /// <summary>The installation's mail server; null when the operator set none.</summary>
    public Mailbox? Installation => alerts.EmailAvailable
        ? new Mailbox(alerts.Smtp.Host, alerts.Smtp.Port, alerts.Smtp.StartTls, alerts.Smtp.UserName, alerts.Smtp.Password, alerts.Smtp.From, null, null, false)
        : null;

    public Task<OrganisationMailbox?> SettingsAsync(CancellationToken ct) => db.OrganisationMailboxes.AsNoTracking().SingleOrDefaultAsync(ct);

    /// <summary>The mailbox of the organisation in scope. Null: this organisation cannot send email.</summary>
    public async Task<Mailbox?> CurrentAsync(CancellationToken ct) =>
        scope.TenantId is not null && await SettingsAsync(ct) is { } own ? Open(own) : Installation;

    /// <summary>
    /// For messages to a person about themselves, outside any organisation (confirming an address for alerts): the mailbox of
    /// an organisation they belong to, otherwise the installation's.
    /// </summary>
    public async Task<Mailbox?> ForPersonAsync(Guid userId, CancellationToken ct)
    {
        if (scope.TenantId is not null)
        {
            return await CurrentAsync(ct);
        }

        var organisations = (await identity.ActiveMembershipsAsync(userId, ct)).Select(m => m.TenantId).ToList();
        using var crossTenant = ((TenantScope)scope).CrossTenant();
        var own = await db.OrganisationMailboxes.IgnoreQueryFilters().AsNoTracking().Where(m => organisations.Contains(m.TenantId)).OrderBy(m => m.TenantId).FirstOrDefaultAsync(ct);
        return own is null ? Installation : Open(own);
    }

    /// <summary>
    /// Saves the mailbox after it has sent a test message to <paramref name="testTo"/>: what is stored has worked once. The
    /// password may be left out while the server and the user stay the same, so nobody can have it sent to a server of theirs.
    /// </summary>
    public async Task<MailboxSaved> SaveAsync(MailboxInput input, string? testTo, string? language, Guid actor, CancellationToken ct)
    {
        var host = input.Host?.Trim().ToLowerInvariant() ?? "";
        if (host.Length is 0 or > 253 || Uri.CheckHostName(host) == UriHostNameType.Unknown)
        {
            return new(null, "host", "The name of the mail server, for example smtp.example.com.");
        }

        var port = input.Port ?? OrganisationMailbox.Ports[0];
        if (!options.Allows(host, port))
        {
            return port == 465
                ? new(null, "port", "Port 465 is not supported. The same server usually takes messages on 587.")
                : OrganisationMailbox.Ports.Contains(port)
                    ? new(null, "host", "The operator of this installation does not allow this mail server (Mail:AllowedHosts).")
                    : new(null, "port", "One of 587, 25, 2525.");
        }

        var user = input.UserName?.Trim() ?? "";
        if (user.Length > 254 || user.Any(char.IsControl))
        {
            return new(null, "userName", "At most 254 characters.");
        }

        var startTls = input.StartTls ?? true;
        if (!startTls && user.Length > 0)
        {
            return new(null, "startTls", "A password is sent over an encrypted connection only.");
        }

        if (LocalAccount.NormaliseEmail(input.FromAddress) is not { } from)
        {
            return new(null, "fromAddress", "An e-mail address.");
        }

        var name = Clean(input.FromName);
        if (name is { Length: > 100 } || name?.Any(char.IsControl) == true)
        {
            return new(null, "fromName", "At most 100 characters.");
        }

        var reply = Clean(input.ReplyTo) is { } given ? LocalAccount.NormaliseEmail(given) : null;
        if (reply is null && Clean(input.ReplyTo) is not null)
        {
            return new(null, "replyTo", "An e-mail address.");
        }

        if (LocalAccount.NormaliseEmail(testTo) is not { } to)
        {
            return new(null, "testTo", "An e-mail address for the test message.");
        }

        var stored = await db.OrganisationMailboxes.SingleOrDefaultAsync(ct);
        var password = input.Password ?? "";
        if (user.Length > 0 && password.Length == 0)
        {
            if (stored?.PasswordProtected is null || stored.Host != host || stored.Port != port || stored.UserName != user)
            {
                return new(null, "password", "The password of this mailbox.");
            }

            password = Open(stored).Password;
        }

        if (password.Length > 500)
        {
            return new(null, "password", "At most 500 characters.");
        }

        var mailbox = new Mailbox(host, port, startTls, user, user.Length > 0 ? password : "", from, name, reply, true);
        var message = MailTexts.Test(Language(language));
        try
        {
            await Smtp.SendAsync(mailbox, to, message.Subject, message.Body, alerts.TimeoutSeconds, null, ct);
        }
        catch (MailSendException ex)
        {
            await audit.AppendAsync("mailbox.refused", Tenant, AuditOutcome.Failed, "mailbox", Tenant.ToString(), new { host, port, ex.Code }, ct);
            return new(null, Detail: ex.Message, Code: ex.Code);
        }

        if (stored is null)
        {
            stored = new OrganisationMailbox { TenantId = Tenant, Host = host, FromAddress = from };
            db.OrganisationMailboxes.Add(stored);
        }

        stored.Host = host;
        stored.Port = port;
        stored.StartTls = startTls;
        stored.UserName = user.Length > 0 ? user : null;
        stored.PasswordProtected = user.Length > 0 ? protection.CreateProtector(Purpose).Protect(password) : null;
        stored.FromAddress = from;
        stored.FromName = name;
        stored.ReplyTo = reply;
        stored.UpdatedAt = clock.UtcNow;
        stored.UpdatedBy = actor;
        audit.Add("mailbox.saved", Tenant, objectType: "mailbox", objectId: Tenant.ToString(), details: new { host, port, startTls });
        await db.SaveChangesAsync(ct);
        return new(stored);
    }

    /// <summary>Back to the installation's mail server, or to no email at all.</summary>
    public async Task<bool> RemoveAsync(CancellationToken ct)
    {
        if (await db.OrganisationMailboxes.SingleOrDefaultAsync(ct) is not { } stored)
        {
            return false;
        }

        db.OrganisationMailboxes.Remove(stored);
        audit.Add("mailbox.removed", Tenant, objectType: "mailbox", objectId: Tenant.ToString());
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>"pl" or "en": what the person asked for, otherwise the installation's.</summary>
    public string Language(string? asked) => asked is "pl" or "en" ? asked : alerts.Language == "pl" ? "pl" : "en";

    private Mailbox Open(OrganisationMailbox m) => new(m.Host, m.Port, m.StartTls, m.UserName ?? "",
        m.PasswordProtected is { } sealedPassword ? protection.CreateProtector(Purpose).Unprotect(sealedPassword) : "", m.FromAddress, m.FromName, m.ReplyTo, true);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
