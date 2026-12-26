// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;
using Aftory.Domain.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Aftory.Infrastructure.Identity;

/// <summary>The Windows domain's part (PSCP-156): signing in with a domain password, and linking an account in Aftory to it.</summary>
public sealed partial class LocalAccountService
{
    /// <summary>Marks the session of a domain account that has no row in local_accounts, so no password stamp either.</summary>
    private static readonly Guid DomainOnly = Guid.Empty;

    public bool DomainEnabled => domain.Enabled;

    /// <summary>
    /// The one door for both kinds of account. A login with a password kept here is checked here and never sent anywhere;
    /// everything else is asked of the domain, when there is one.
    /// </summary>
    public async Task<LocalResult<LocalSignIn>> SignInAsync(string? login, string? password, string? passwordAsTyped, CancellationToken ct)
    {
        if (domain.Enabled)
        {
            var account = await FindAccountAsync(login, ct);
            if (account?.PasswordHash is null || !options.Enabled)
            {
                var linked = account?.DomainAccount is null ? null : account;
                return await SignInWithDomainAsync(linked?.DomainAccount ?? login, linked, passwordAsTyped ?? password, ct);
            }
        }

        return await SignInAsync(login, password, ct) is { } signIn ? Done(signIn) : Fail<LocalSignIn>(LocalAccountError.WrongPassword);
    }

    /// <summary>
    /// From now on the account signs in with its domain password: the one kept here is removed, so leaving the company
    /// closes Aftory as well. Needs both passwords, so an open session alone cannot hand the account to somebody else.
    /// </summary>
    public async Task<LocalResult<LocalSignIn>> LinkDomainAsync(Guid userId, string? currentPassword, string? domainLogin, string? domainPassword, CancellationToken ct)
    {
        var account = await db.LocalAccounts.AsNoTracking().SingleOrDefaultAsync(a => a.UserId == userId, ct);
        if (!options.Enabled || !domain.Enabled || account?.PasswordHash is null)
        {
            return Fail<LocalSignIn>(LocalAccountError.NotFound);
        }

        if (!await ConfirmCurrentAsync(account, currentPassword, ct))
        {
            await audit.AppendAsync("account.domain_link_refused", null, AuditOutcome.Denied, "user", userId.ToString(), new { reason = "wrong_password" }, ct: ct);
            return Fail<LocalSignIn>(LocalAccountError.WrongPassword);
        }

        var check = await domain.CheckAsync(domainLogin, domainPassword, ct);
        if (check.Person is not { } person)
        {
            await audit.AppendAsync("account.domain_link_refused", null, AuditOutcome.Denied, "user", userId.ToString(), new { reason = Reason(check.Answer) }, ct: ct);
            return Fail<LocalSignIn>(check.Answer == DomainAnswer.Unavailable ? LocalAccountError.DomainUnavailable : LocalAccountError.DomainRefused);
        }

        var subject = person.Id.ToString();
        var stamp = Guid.NewGuid();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var other = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Issuer == LocalAccount.DomainIssuer && u.Subject == subject, ct);
        if (other is not null)
        {
            // Trying the domain login once before linking leaves a person without any organisation; that one makes way.
            // Anybody who was ever a member stays: their work is signed with that account.
            if (await identity.WasEverMemberAsync(other.Id, ct) || await db.LocalAccounts.AnyAsync(a => a.UserId == other.Id, ct))
            {
                return Fail<LocalSignIn>(LocalAccountError.DomainAccountTaken);
            }

            await db.Users.Where(u => u.Id == other.Id).ExecuteDeleteAsync(ct);
        }

        var groups = IdpRoleMappings.NormaliseGroups(person.Groups);
        await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s
            .SetProperty(u => u.Issuer, LocalAccount.DomainIssuer).SetProperty(u => u.Subject, subject).SetProperty(u => u.IdpGroups, groups), ct);
        await db.LocalAccounts.Where(a => a.UserId == userId).ExecuteUpdateAsync(s => s
            .SetProperty(a => a.PasswordHash, (string?)null).SetProperty(a => a.DomainAccount, person.Account).SetProperty(a => a.Stamp, stamp)
            .SetProperty(a => a.FailedAttempts, 0).SetProperty(a => a.LockedUntil, (DateTimeOffset?)null)
            .SetProperty(a => a.ResetTokenHash, (string?)null).SetProperty(a => a.ResetExpiresAt, (DateTimeOffset?)null), ct);
        audit.Add("account.domain_linked", null, objectType: "user", objectId: userId.ToString());
        await db.SaveChangesAsync(ct);
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId, ct);
        await mapping.SyncAtSignInAsync(user, ct);
        await tx.CommitAsync(ct);
        LogLinked(logger, userId);
        return Done(new LocalSignIn(userId, user.DisplayName ?? user.Email, stamp));
    }

    private async Task<LocalResult<LocalSignIn>> SignInWithDomainAsync(string? login, LocalAccount? account, string? password, CancellationToken ct)
    {
        var check = await domain.CheckAsync(login, password, ct);
        if (check.Person is { } person && (account is null || await IsLinkedAsync(account.UserId, person.Id, ct)))
        {
            var known = account ?? await db.Users.Where(u => u.Issuer == LocalAccount.DomainIssuer && u.Subject == person.Id.ToString())
                .Join(db.LocalAccounts, u => u.Id, a => a.UserId, (_, a) => a).AsNoTracking().SingleOrDefaultAsync(ct);
            // A domain without an address for the person must not take away the one the invitation gave.
            var address = person.Email ?? (known is null ? null : await db.Users.Where(u => u.Id == known.UserId).Select(u => u.Email).SingleAsync(ct));
            var user = await identity.SignInAsync(LocalAccount.DomainIssuer, person.Id.ToString(), address, person.DisplayName ?? person.Account, person.Groups, ct);
            if (known is not null && known.DomainAccount != person.Account)
            {
                // Renamed in the domain: signing in with the e-mail address has to send the new name.
                await db.LocalAccounts.Where(a => a.UserId == known.UserId).ExecuteUpdateAsync(s => s.SetProperty(a => a.DomainAccount, person.Account), ct);
            }

            return Done(new LocalSignIn(user.Id, user.DisplayName, known?.Stamp ?? DomainOnly));
        }

        var reason = check.Person is null ? Reason(check.Answer) : "other_person";
        await audit.AppendAsync("user.sign_in_failed", null, AuditOutcome.Denied, objectType: account is null ? null : "user", objectId: account?.UserId.ToString(),
            details: new { method = "domain", reason }, ct: ct);
        LogFailed(logger, account?.UserId);
        return Fail<LocalSignIn>(check.Answer == DomainAnswer.Unavailable ? LocalAccountError.DomainUnavailable : LocalAccountError.WrongPassword);
    }

    /// <summary>A short name can be given to somebody else in the domain later; the account stays with the person it was linked to.</summary>
    private Task<bool> IsLinkedAsync(Guid userId, Guid domainId, CancellationToken ct)
    {
        var subject = domainId.ToString();
        return db.Users.AnyAsync(u => u.Id == userId && u.Issuer == LocalAccount.DomainIssuer && u.Subject == subject, ct);
    }

    /// <summary>The password the person signs in with now: the domain's for a linked account, otherwise the one kept here.</summary>
    private async Task<bool> ConfirmCurrentAsync(LocalAccount account, string? password, CancellationToken ct)
    {
        if (account.PasswordHash is null)
        {
            return account.DomainAccount is { } name && (await domain.CheckAsync(name, password, ct)).Person is { } person && await IsLinkedAsync(account.UserId, person.Id, ct);
        }

        // Guessing the current password through a borrowed session counts like guessing it at the door.
        var admitted = await CountAttemptAsync(account.UserId, ct);
        return (await hashing.VerifyAsync(admitted ? account.PasswordHash : null, password ?? "", ct)).Matches && admitted;
    }

    /// <summary>A password of its own ends the link to the domain, with the groups and the access they gave.</summary>
    private async Task UnlinkDomainAsync(Guid userId, CancellationToken ct)
    {
        var subject = userId.ToString();
        var unlinked = await db.Users.Where(u => u.Id == userId && u.Issuer == LocalAccount.DomainIssuer).ExecuteUpdateAsync(s => s
            .SetProperty(u => u.Issuer, LocalAccount.Issuer).SetProperty(u => u.Subject, subject).SetProperty(u => u.IdpGroups, Array.Empty<string>()), ct);
        if (unlinked == 1)
        {
            audit.Add("account.domain_unlinked", null, objectType: "user", objectId: subject);
            await db.SaveChangesAsync(ct);
            await mapping.SyncAtSignInAsync(await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId, ct), ct);
        }
    }

    private static string Reason(DomainAnswer answer) => answer switch
    {
        DomainAnswer.Waiting => "locked",
        DomainAnswer.Unavailable => "domain_unavailable",
        _ => "wrong_password",
    };

    [LoggerMessage(Level = LogLevel.Information, Message = "Local account {UserId} linked to a domain account")]
    private static partial void LogLinked(ILogger logger, Guid userId);
}
