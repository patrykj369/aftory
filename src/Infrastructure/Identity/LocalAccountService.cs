// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Aftory.Infrastructure.Identity;

/// <summary>Settings under "Authentication:Local".</summary>
public sealed class LocalAccountOptions
{
    /// <summary>
    /// Whether people may have an account with a password here. By default only when no identity provider is configured: a
    /// company that has one usually wants every sign-in to go through it.
    /// </summary>
    public bool Enabled { get; init; }

    /// <summary>Attempts to sign in, register or set a password from one address in a minute.</summary>
    public int AttemptsPerAddressPerMinute { get; init; } = 30;

    public static LocalAccountOptions From(IConfiguration configuration)
    {
        var section = configuration.GetSection("Authentication:Local");
        var provider = !string.IsNullOrWhiteSpace(configuration["Authentication:Oidc:Authority"]) && !string.IsNullOrWhiteSpace(configuration["Authentication:Oidc:ClientId"]);
        // Compose passes an unset variable as an empty string, which means the default as well.
        return new LocalAccountOptions
        {
            Enabled = string.IsNullOrWhiteSpace(section["Enabled"]) ? !provider : section.GetValue<bool>("Enabled"),
            AttemptsPerAddressPerMinute = Math.Max(1, section.GetValue("AttemptsPerAddressPerMinute", 30)),
        };
    }
}

public enum LocalAccountError
{
    None,
    Disabled,
    InvalidLogin,
    InvalidName,
    PasswordTooShort,
    PasswordTooLong,
    PasswordGuessable,
    InvalidInvitation,
    LoginTaken,
    WrongPassword,
    InvalidLink,
    NotFound,
    OtherOrganisation,
    DomainRefused,
    DomainUnavailable,
    DomainAccountTaken,
}

/// <summary>Someone who has just proved who they are, for a new session.</summary>
public sealed record LocalSignIn(Guid UserId, string? DisplayName, Guid Stamp);

public sealed record LocalResult<T>(T? Value, LocalAccountError Error)
{
    public bool Ok => Error == LocalAccountError.None;
}

public sealed record IssuedPasswordReset(Guid UserId, string Token, DateTimeOffset ExpiresAt);

/// <summary>
/// Accounts with a password kept in Aftory (PSCP-155, docs/105): created only from an invitation, locked for a while after
/// wrong passwords, and given a new password through a one-time link from an administrator. The answer to a failed
/// sign-in never says whether the login exists or is locked.
/// </summary>
public sealed partial class LocalAccountService(AftoryDbContext db, IClock clock, AuditLog audit, AuditContext auditContext,
    IdentityService identity, IdpRoleMappingService mapping, PasswordHashing hashing, LocalAccountOptions options, DomainDirectory domain, ILogger<LocalAccountService> logger)
{
    public static readonly TimeSpan ResetLifetime = TimeSpan.FromHours(24);

    public bool Enabled => options.Enabled;

    /// <summary>Checks a login and a password kept here. Null for every kind of failure.</summary>
    private async Task<LocalSignIn?> SignInAsync(string? login, string? password, CancellationToken ct)
    {
        if (!options.Enabled || password is not { Length: > 0 and <= PasswordRules.MaxLength * 2 })
        {
            return null;
        }

        var account = await FindAccountAsync(login, ct);
        // The attempt is counted before the password is looked at, so attempts sent at once cannot slip past the lock.
        var admitted = account is not null && await CountAttemptAsync(account.UserId, ct);
        var (matches, outdated) = await hashing.VerifyAsync(admitted ? account!.PasswordHash : null, password, ct);
        if (account is null || !admitted || !matches)
        {
            await audit.AppendAsync("user.sign_in_failed", null, AuditOutcome.Denied, objectType: account is null ? null : "user", objectId: account?.UserId.ToString(),
                details: new { method = "password", reason = account is null ? "unknown_login" : admitted ? "wrong_password" : "locked" }, ct: ct);
            LogFailed(logger, account?.UserId);
            return null;
        }

        var rehashed = outdated ? await hashing.HashAsync(password, ct) : account.PasswordHash;
        await db.LocalAccounts.Where(a => a.UserId == account.UserId).ExecuteUpdateAsync(s => s
            .SetProperty(a => a.FailedAttempts, 0).SetProperty(a => a.LockedUntil, (DateTimeOffset?)null).SetProperty(a => a.PasswordHash, rehashed), ct);
        return await SignedInAsync(account.UserId, account.Stamp, ct);
    }

    /// <summary>The account a login names. An e-mail address also finds the account it belongs to, when it is the only one.</summary>
    private async Task<LocalAccount?> FindAccountAsync(string? login, CancellationToken ct)
    {
        if (LocalAccount.NormaliseLogin(login) is not { } name)
        {
            return null;
        }

        if (await db.LocalAccounts.AsNoTracking().SingleOrDefaultAsync(a => a.Login == name, ct) is { } account)
        {
            return account;
        }

        var byAddress = name.Contains('@', StringComparison.Ordinal)
            ? await db.LocalAccounts.AsNoTracking().Where(a => db.Users.Any(u => u.Id == a.UserId && u.Email == name)).Take(2).ToListAsync(ct)
            : [];
        return byAddress is [var only] ? only : null;
    }

    /// <summary>
    /// A new person: the invitation, the account and the membership are one change, or nothing is. An invitation that names a
    /// person decides who they are here (PSCP-159); what the form says about it does not count. Only the first administrator
    /// of an organisation, whom the operator did not name, gives <paramref name="displayName"/> and <paramref name="address"/>.
    /// </summary>
    public async Task<LocalResult<LocalSignIn>> RegisterAsync(string? token, string? displayName, string? address, string? password, CancellationToken ct)
    {
        if (!options.Enabled)
        {
            return Fail<LocalSignIn>(LocalAccountError.Disabled);
        }

        // The invitation comes first: without a valid one nobody learns anything about people here.
        if (await identity.OpenInvitationAsync(token, ct) is not { } invitation)
        {
            await audit.AppendAsync("invitation.rejected", null, AuditOutcome.Denied, details: new { reason = nameof(LocalAccountError.InvalidInvitation) }, ct: ct);
            return Fail<LocalSignIn>(LocalAccountError.InvalidInvitation);
        }

        var name = invitation.Person?.DisplayName ?? displayName?.Trim();
        if (name is not { Length: > 0 and <= 200 } || name.Any(char.IsControl))
        {
            return Fail<LocalSignIn>(LocalAccountError.InvalidName);
        }

        if ((invitation.Person?.Email ?? LocalAccount.NormaliseEmail(address)) is not { } email)
        {
            return Fail<LocalSignIn>(LocalAccountError.InvalidLogin);
        }

        var login = invitation.Person?.Login ?? email;
        if (Problem(password, login, email, name) is { } problem)
        {
            return Fail<LocalSignIn>(problem);
        }

        if (await db.LocalAccounts.AnyAsync(a => a.Login == login, ct))
        {
            return Fail<LocalSignIn>(LocalAccountError.LoginTaken);
        }

        var hash = await hashing.HashAsync(password!, ct);
        var now = clock.UtcNow;
        var id = Guid.CreateVersion7();
        var account = new LocalAccount { UserId = id, Login = login, PasswordHash = hash, Stamp = Guid.NewGuid(), CreatedAt = now, PasswordChangedAt = now };
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Users.Add(new User { Id = id, Issuer = LocalAccount.Issuer, Subject = id.ToString(), Email = email, DisplayName = name, CreatedAt = now, LastSeenAt = now });
        db.LocalAccounts.Add(account);
        auditContext.Set(AuditContext.User, id.ToString(), auditContext.CorrelationId);
        audit.Add("account.created", null, objectType: "user", objectId: id.ToString());
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Two registrations with the same login raced; the other one has it.
            db.ChangeTracker.Clear();
            return Fail<LocalSignIn>(LocalAccountError.LoginTaken);
        }

        var joined = await identity.ClaimInvitationAsync(id, token!, ct);
        if (!joined.Ok)
        {
            // Someone else used the invitation meanwhile: the account goes with it.
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            return Fail<LocalSignIn>(LocalAccountError.InvalidInvitation);
        }

        await tx.CommitAsync(ct);
        LogCreated(logger, id);
        return Done(await SignedInAsync(id, account.Stamp, ct));
    }

    /// <summary>
    /// The signed-in person sets a new password. Every other session of theirs ends. For an account linked to the domain
    /// this is the way back: the current password is the domain's, and the link ends.
    /// </summary>
    public async Task<LocalResult<LocalSignIn>> ChangePasswordAsync(Guid userId, string? current, string? password, CancellationToken ct)
    {
        var account = options.Enabled ? await db.LocalAccounts.AsNoTracking().SingleOrDefaultAsync(a => a.UserId == userId, ct) : null;
        if (account is null || (account.PasswordHash is null && account.DomainAccount is null))
        {
            return Fail<LocalSignIn>(LocalAccountError.NotFound);
        }

        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId, ct);
        if (Problem(password, account.Login, user.DisplayName) is { } problem)
        {
            return Fail<LocalSignIn>(problem);
        }

        if (!await ConfirmCurrentAsync(account, current, ct))
        {
            await audit.AppendAsync("account.password_change_refused", null, AuditOutcome.Denied, objectType: "user", objectId: userId.ToString(), ct: ct);
            return Fail<LocalSignIn>(LocalAccountError.WrongPassword);
        }

        var stamp = await SetPasswordAsync(userId, password!, byLink: false, ct);
        return Done(new LocalSignIn(userId, user.DisplayName ?? user.Email, stamp));
    }

    /// <summary>
    /// A one-time link for a member's new password. Refused when the person also belongs to another organisation: its
    /// administrator could otherwise open an account that reaches data of a company they have nothing to do with.
    /// </summary>
    public async Task<LocalResult<IssuedPasswordReset>> IssueResetAsync(Guid tenantId, Guid userId, CancellationToken ct)
    {
        if (!options.Enabled || !await db.Memberships.AnyAsync(m => m.UserId == userId && m.Status == MembershipStatus.Active, ct)
            || !await db.LocalAccounts.AnyAsync(a => a.UserId == userId && a.PasswordHash != null, ct))
        {
            return Fail<IssuedPasswordReset>(LocalAccountError.NotFound);
        }

        if ((await identity.ActiveMembershipsAsync(userId, ct)).Any(m => m.TenantId != tenantId))
        {
            return Fail<IssuedPasswordReset>(LocalAccountError.OtherOrganisation);
        }

        return Done(await IssueAsync(userId, tenantId, ct));
    }

    /// <summary>
    /// The same for the platform operator, who runs the server: for a lost last administrator, a person in several
    /// organisations, or an account whose domain is gone. Using the link ends the link to the domain.
    /// </summary>
    public async Task<LocalResult<IssuedPasswordReset>> IssueResetAsync(string? login, CancellationToken ct)
    {
        return await FindAccountAsync(login, ct) is { } account ? Done(await IssueAsync(account.UserId, null, ct)) : Fail<IssuedPasswordReset>(LocalAccountError.NotFound);
    }

    /// <summary>Sets a password through a one-time link, unlocks the account and signs the person in.</summary>
    public async Task<LocalResult<LocalSignIn>> ResetPasswordAsync(string? token, string? password, CancellationToken ct)
    {
        if (!options.Enabled)
        {
            return Fail<LocalSignIn>(LocalAccountError.Disabled);
        }

        var hash = InvitationTokens.LooksValid(token) ? InvitationTokens.Hash(token!) : null;
        var now = clock.UtcNow;
        var account = hash is null ? null : await db.LocalAccounts.AsNoTracking().SingleOrDefaultAsync(a => a.ResetTokenHash == hash && a.ResetExpiresAt > now, ct);
        if (account is null)
        {
            await audit.AppendAsync("account.password_link_rejected", null, AuditOutcome.Denied, ct: ct);
            return Fail<LocalSignIn>(LocalAccountError.InvalidLink);
        }

        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == account.UserId, ct);
        if (Problem(password, account.Login, user.DisplayName) is { } problem)
        {
            return Fail<LocalSignIn>(problem);
        }

        // Claimed by a conditional update: the link works once even when it is opened twice at the same moment.
        var claimed = await db.LocalAccounts.Where(a => a.UserId == account.UserId && a.ResetTokenHash == hash)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.ResetTokenHash, (string?)null).SetProperty(a => a.ResetExpiresAt, (DateTimeOffset?)null), ct);
        if (claimed != 1)
        {
            return Fail<LocalSignIn>(LocalAccountError.InvalidLink);
        }

        auditContext.Set(AuditContext.User, account.UserId.ToString(), auditContext.CorrelationId);
        var stamp = await SetPasswordAsync(account.UserId, password!, byLink: true, ct);
        return Done(await SignedInAsync(account.UserId, stamp, ct));
    }

    /// <summary>Whether a session that began with this stamp still holds: same password or link since, and this way to sign in still allowed.</summary>
    public Task<bool> SessionHoldsAsync(Guid userId, Guid stamp, CancellationToken ct)
    {
        var (local, windows) = (options.Enabled, domain.Enabled);
        return stamp == DomainOnly
            ? db.Users.AnyAsync(u => windows && u.Id == userId && u.Issuer == LocalAccount.DomainIssuer, ct)
            : db.LocalAccounts.AnyAsync(a => a.UserId == userId && a.Stamp == stamp && (a.PasswordHash != null ? local : windows), ct);
    }

    private async Task<Guid> SetPasswordAsync(Guid userId, string password, bool byLink, CancellationToken ct)
    {
        var hash = await hashing.HashAsync(password, ct);
        var stamp = Guid.NewGuid();
        var now = clock.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LocalAccounts.Where(a => a.UserId == userId).ExecuteUpdateAsync(s => s
            .SetProperty(a => a.PasswordHash, hash).SetProperty(a => a.DomainAccount, (string?)null).SetProperty(a => a.Stamp, stamp).SetProperty(a => a.PasswordChangedAt, now)
            .SetProperty(a => a.FailedAttempts, 0).SetProperty(a => a.LockedUntil, (DateTimeOffset?)null)
            .SetProperty(a => a.ResetTokenHash, (string?)null).SetProperty(a => a.ResetExpiresAt, (DateTimeOffset?)null), ct);
        audit.Add(byLink ? "account.password_reset" : "account.password_changed", null, objectType: "user", objectId: userId.ToString());
        await db.SaveChangesAsync(ct);
        await UnlinkDomainAsync(userId, ct);
        await tx.CommitAsync(ct);
        LogPassword(logger, userId, byLink);
        return stamp;
    }

    private async Task<IssuedPasswordReset> IssueAsync(Guid userId, Guid? tenantId, CancellationToken ct)
    {
        var token = InvitationTokens.Create();
        var hash = InvitationTokens.Hash(token);
        DateTimeOffset? expires = clock.UtcNow + ResetLifetime;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LocalAccounts.Where(a => a.UserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.ResetTokenHash, hash).SetProperty(a => a.ResetExpiresAt, expires), ct);
        audit.Add("account.password_link_issued", tenantId, objectType: "user", objectId: userId.ToString(), details: new { expiresAt = expires });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new IssuedPasswordReset(userId, token, expires.Value);
    }

    /// <summary>Counts an attempt unless the account is locked. The next one waits when there were too many; success clears the count.</summary>
    private async Task<bool> CountAttemptAsync(Guid userId, CancellationToken ct)
    {
        var now = clock.UtcNow;
        const int first = LocalAccount.FailuresBeforeWaiting;
        DateTimeOffset? Until(int failures) => now + LocalAccount.WaitAfter(failures);
        DateTimeOffset? none = null, one = Until(first), two = Until(first + 1), three = Until(first + 2), four = Until(first + 3), longest = now + LocalAccount.LongestWait;
        // One statement, so of many attempts sent at once each sees the lock that the one before it set.
        return await db.LocalAccounts
            .Where(a => a.UserId == userId && (a.LockedUntil == null || a.LockedUntil <= now) && a.FailedAttempts < LocalAccount.FailuresBeforeDisabled)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.FailedAttempts, a => a.FailedAttempts + 1)
                .SetProperty(a => a.LockedUntil, a => a.FailedAttempts + 1 < first ? none
                    : a.FailedAttempts + 1 == first ? one
                    : a.FailedAttempts + 1 == first + 1 ? two
                    : a.FailedAttempts + 1 == first + 2 ? three
                    : a.FailedAttempts + 1 == first + 3 ? four
                    : longest), ct) == 1;
    }

    private async Task<LocalSignIn> SignedInAsync(Guid userId, Guid stamp, CancellationToken ct)
    {
        var user = await db.Users.SingleAsync(u => u.Id == userId, ct);
        user.LastSeenAt = clock.UtcNow;
        auditContext.Set(AuditContext.User, userId.ToString(), auditContext.CorrelationId);
        audit.Add("user.signed_in", null, objectType: "user", objectId: userId.ToString(), details: new { method = "password" });
        await db.SaveChangesAsync(ct);
        return new LocalSignIn(userId, user.DisplayName ?? user.Email, stamp);
    }

    private static LocalAccountError? Problem(string? password, params string?[] personal) => PasswordRules.Check(password, personal) switch
    {
        null => null,
        PasswordProblem.TooShort => LocalAccountError.PasswordTooShort,
        PasswordProblem.TooLong => LocalAccountError.PasswordTooLong,
        _ => LocalAccountError.PasswordGuessable,
    };

    private static LocalResult<T> Done<T>(T value) => new(value, LocalAccountError.None);

    private static LocalResult<T> Fail<T>(LocalAccountError error) => new(default, error);

    // Identifiers only: a login is an e-mail address and stays out of the log (docs/07 §4).
    [LoggerMessage(Level = LogLevel.Warning, Message = "Sign-in with a password refused (user {UserId})")]
    private static partial void LogFailed(ILogger logger, Guid? userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Local account {UserId} created from an invitation")]
    private static partial void LogCreated(ILogger logger, Guid userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Local account {UserId}: new password (by link: {ByLink})")]
    private static partial void LogPassword(ILogger logger, Guid userId, bool byLink);
}
