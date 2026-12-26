// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.RegularExpressions;
using Aftory.Domain.Identity;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Aftory.Infrastructure.Identity;

public enum IdentityError
{
    None,
    NotFound,
    InvalidInvitation,
    AlreadyMember,
    LastAdministrator,
    InvalidRoles,
    Conflict,
    ManagedByIdpMapping,
}

public sealed record Result<T>(T? Value, IdentityError Error)
{
    public bool Ok => Error == IdentityError.None;
}

public static class Result
{
    public static Result<T> Success<T>(T value) => new(value, IdentityError.None);
    public static Result<T> Fail<T>(IdentityError error) => new(default, error);
}

public sealed record MembershipView(Guid TenantId, string TenantSlug, string TenantName, Role Roles);

public sealed record MemberView(Guid UserId, string? DisplayName, string? Email, Role Roles, MembershipStatus Status,
    DateTimeOffset CreatedAt, DateTimeOffset? RevokedAt, MembershipSource Source, string Issuer, DateTimeOffset? LockedUntil);

public sealed record IssuedInvitation(Guid Id, Guid TenantId, string Token, Role Roles, DateTimeOffset ExpiresAt);

public sealed record InvitationView(Guid Id, Role Roles, string? Note, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt,
    DateTimeOffset? AcceptedAt);

/// <summary>
/// Users, memberships and invitations (FR-001–003). Tenant-scoped operations run inside the
/// request's <see cref="TenantScope"/>, so the query filter limits them to the verified tenant;
/// the cross-tenant reads here are only the user's own memberships and the invitation lookup by
/// token hash, both explicit.
/// </summary>
public sealed partial class IdentityService(AftoryDbContext db, TenantScope scope, IClock clock, AuditLog audit, AuditContext auditContext,
    IdpRoleMappingService idpMapping, ILogger<IdentityService> logger)
{
    public static readonly TimeSpan DefaultInvitationLifetime = TimeSpan.FromDays(7);
    public static readonly TimeSpan MaxInvitationLifetime = TimeSpan.FromDays(30);

    /// <summary>Finds or creates the local user for a verified OIDC identity (issuer + subject), with no groups claim.</summary>
    public Task<User> SignInAsync(string issuer, string subject, string? email, string? displayName, CancellationToken ct) =>
        SignInAsync(issuer, subject, email, displayName, null, ct);

    /// <summary>
    /// Finds or creates the local user for a verified OIDC identity (issuer + subject), keeps the groups from the ID
    /// token's groups claim and applies every organisation's IdP group mapping to the user (PSCP-080). Null groups means
    /// the token carried no groups claim: mapped memberships are then revoked (fail closed).
    /// </summary>
    public async Task<User> SignInAsync(string issuer, string subject, string? email, string? displayName, IEnumerable<string>? groups, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var user = await db.Users.SingleOrDefaultAsync(u => u.Issuer == issuer && u.Subject == subject, ct);
        if (user is null)
        {
            user = new User { Id = Guid.CreateVersion7(), Issuer = issuer, Subject = subject, CreatedAt = now };
            db.Users.Add(user);
        }

        user.Email = Truncate(email, 320);
        user.DisplayName = Truncate(displayName, 200);
        user.LastSeenAt = now;
        user.IdpGroups = IdpRoleMappings.NormaliseGroups(groups);
        auditContext.Set(AuditContext.User, user.Id.ToString(), auditContext.CorrelationId);
        audit.Add("user.signed_in", null, objectType: "user", objectId: user.Id.ToString());
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException) when (db.Entry(user).State == EntityState.Added)
        {
            // Two first logins of the same identity raced; the other one created the row.
            db.ChangeTracker.Clear();
            user = await db.Users.SingleAsync(u => u.Issuer == issuer && u.Subject == subject, ct);
        }

        await idpMapping.SyncAtSignInAsync(user, ct);

        LogSignIn(logger, user.Id);
        return user;
    }

    public Task<User?> FindUserAsync(Guid userId, CancellationToken ct) =>
        db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct);

    /// <summary>The user's active memberships across tenants. Deliberately cross-tenant: it lists only the caller's own rows.</summary>
    public async Task<IReadOnlyList<MembershipView>> ActiveMembershipsAsync(Guid userId, CancellationToken ct)
    {
        using var crossTenant = scope.CrossTenant();
        return await db.Memberships.IgnoreQueryFilters().AsNoTracking()
            .Where(m => m.UserId == userId && m.Status == MembershipStatus.Active)
            .Join(db.Tenants, m => m.TenantId, t => t.Id, (m, t) => new { t.Id, t.Slug, t.Name, m.Roles })
            .OrderBy(v => v.Name).ThenBy(v => v.Id)
            .Select(v => new MembershipView(v.Id, v.Slug, v.Name, v.Roles))
            .ToListAsync(ct);
    }

    /// <summary>Whether the person belongs, or ever belonged, to any organisation. Deliberately cross-tenant; the answer is only yes or no.</summary>
    internal async Task<bool> WasEverMemberAsync(Guid userId, CancellationToken ct)
    {
        using var crossTenant = scope.CrossTenant();
        return await db.Memberships.IgnoreQueryFilters().AnyAsync(m => m.UserId == userId, ct);
    }

    /// <summary>The domain account a person's own account is linked to (PSCP-156); null when it is not.</summary>
    public Task<string?> DomainAccountAsync(Guid userId, CancellationToken ct) =>
        db.LocalAccounts.Where(a => a.UserId == userId).Select(a => a.DomainAccount).SingleOrDefaultAsync(ct);

    public async Task<IReadOnlyList<MemberView>> MembersAsync(CancellationToken ct) =>
        await db.Memberships.AsNoTracking()
            .Join(db.Users, m => m.UserId, u => u.Id, (m, u) => new { m, u })
            .OrderBy(x => x.m.Status).ThenBy(x => x.u.DisplayName).ThenBy(x => x.u.Id)
            .GroupJoin(db.LocalAccounts, x => x.u.Id, a => a.UserId, (x, a) => new { x.m, x.u, a })
            .SelectMany(x => x.a.DefaultIfEmpty(), (x, a) => new MemberView(x.u.Id, x.u.DisplayName, x.u.Email, x.m.Roles, x.m.Status, x.m.CreatedAt, x.m.RevokedAt,
                x.m.Source, x.u.Issuer, a == null ? null : a.LockedUntil))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<InvitationView>> PendingInvitationsAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        return await db.Invitations.AsNoTracking()
            .Where(i => i.AcceptedAt == null && i.ExpiresAt > now)
            .OrderByDescending(i => i.CreatedAt)
            .Select(i => new InvitationView(i.Id, i.Roles, i.Note, i.CreatedAt, i.ExpiresAt, i.AcceptedAt))
            .ToListAsync(ct);
    }

    /// <summary>Platform-operator command: a new tenant with a single administrator invitation, no data access for the operator.</summary>
    public async Task<Result<IssuedInvitation>> CreateTenantAsync(string slug, string name, CancellationToken ct)
    {
        if (!SlugPattern().IsMatch(slug) || string.IsNullOrWhiteSpace(name) || name.Length > 200)
        {
            return Result.Fail<IssuedInvitation>(IdentityError.InvalidRoles);
        }

        if (await db.Tenants.AnyAsync(t => t.Slug == slug, ct))
        {
            return Result.Fail<IssuedInvitation>(IdentityError.Conflict);
        }

        // The new organisation has no scope yet: its first rows (invitation, audit) are written cross-tenant.
        using var crossTenant = scope.CrossTenant();
        var tenant = new Tenant { Id = Guid.CreateVersion7(), Slug = slug, Name = name.Trim(), CreatedAt = clock.UtcNow };
        db.Tenants.Add(tenant);
        var issued = AddInvitation(tenant.Id, Role.Administrator, "Initial administrator", null, DefaultInvitationLifetime);
        audit.Add("tenant.created", tenant.Id, objectType: "tenant", objectId: tenant.Id.ToString(), details: new { slug });
        audit.Add("invitation.created", tenant.Id, objectType: "invitation", objectId: issued.Id.ToString(), details: new { roles = Roles.Names(Role.Administrator) });
        await db.SaveChangesAsync(ct);
        LogTenantCreated(logger, tenant.Id, slug);
        return Result.Success<IssuedInvitation>(issued);
    }

    public async Task<Result<IssuedInvitation>> InviteAsync(Guid tenantId, Guid invitedBy, Role roles, string? note, TimeSpan? lifetime, CancellationToken ct)
    {
        var life = lifetime ?? DefaultInvitationLifetime;
        if (!Roles.IsValid(roles) || life <= TimeSpan.Zero || life > MaxInvitationLifetime || note is { Length: > 200 })
        {
            return Result.Fail<IssuedInvitation>(IdentityError.InvalidRoles);
        }

        var issued = AddInvitation(tenantId, roles, note, invitedBy, life);
        audit.Add("invitation.created", tenantId, objectType: "invitation", objectId: issued.Id.ToString(),
            details: new { roles = Roles.Names(roles), expiresAt = issued.ExpiresAt });
        await db.SaveChangesAsync(ct);
        LogInvited(logger, tenantId, issued.Id, invitedBy, roles);
        return Result.Success<IssuedInvitation>(issued);
    }

    /// <summary>Whether a token opens an invitation right now. Changes nothing; the answer is the same for unknown, used and expired ones.</summary>
    public async Task<bool> InvitationIsOpenAsync(string token, CancellationToken ct)
    {
        if (!InvitationTokens.LooksValid(token))
        {
            return false;
        }

        var hash = InvitationTokens.Hash(token);
        var now = clock.UtcNow;
        using var crossTenant = scope.CrossTenant();
        return await db.Invitations.IgnoreQueryFilters().AnyAsync(i => i.TokenHash == hash && i.AcceptedAt == null && i.ExpiresAt > now, ct);
    }

    /// <summary>
    /// Accepts an invitation for the signed-in user. Single use: the invitation is claimed with a
    /// conditional update, so two concurrent accepts cannot both succeed. Unknown, used and
    /// expired tokens give the same answer.
    /// </summary>
    public async Task<Result<MembershipView>> AcceptInvitationAsync(Guid userId, string token, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var result = await ClaimInvitationAsync(userId, token, ct);
        if (result.Ok)
        {
            await tx.CommitAsync(ct);
        }

        return result;
    }

    /// <summary>The same inside the caller's transaction, which the caller commits only when this succeeded (a new local account, PSCP-155).</summary>
    internal async Task<Result<MembershipView>> ClaimInvitationAsync(Guid userId, string token, CancellationToken ct)
    {
        if (!InvitationTokens.LooksValid(token))
        {
            return Result.Fail<MembershipView>(IdentityError.InvalidInvitation);
        }

        var hash = InvitationTokens.Hash(token);
        var now = clock.UtcNow;
        // The tenant is learned from the invitation row itself, so this flow cannot start inside a tenant scope.
        using var crossTenant = scope.CrossTenant();

        // Lookup by token hash is the one place a tenant is learned from the request; the token
        // itself is the server-issued proof, and the tenant comes from the stored row.
        var invitation = await db.Invitations.IgnoreQueryFilters().AsNoTracking()
            .SingleOrDefaultAsync(i => i.TokenHash == hash && i.AcceptedAt == null && i.ExpiresAt > now, ct);
        if (invitation is null)
        {
            return Result.Fail<MembershipView>(IdentityError.InvalidInvitation);
        }

        var existing = await db.Memberships.IgnoreQueryFilters()
            .SingleOrDefaultAsync(m => m.TenantId == invitation.TenantId && m.UserId == userId, ct);
        if (existing is { Status: MembershipStatus.Active })
        {
            return Result.Fail<MembershipView>(IdentityError.AlreadyMember);
        }

        var claimed = await db.Invitations.IgnoreQueryFilters()
            .Where(i => i.Id == invitation.Id && i.AcceptedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.AcceptedAt, now).SetProperty(i => i.AcceptedBy, userId), ct);
        if (claimed != 1)
        {
            return Result.Fail<MembershipView>(IdentityError.InvalidInvitation);
        }

        if (existing is null)
        {
            db.Memberships.Add(new Membership
            {
                TenantId = invitation.TenantId,
                UserId = userId,
                Roles = invitation.Roles,
                Status = MembershipStatus.Active,
                CreatedAt = now,
            });
        }
        else
        {
            // A revoked member invited again starts over with the invitation's roles, as an invited member.
            existing.Roles = invitation.Roles;
            existing.Source = MembershipSource.Invitation;
            existing.Status = MembershipStatus.Active;
            existing.RevokedAt = null;
            existing.RevokedBy = null;
        }

        audit.Add("invitation.accepted", invitation.TenantId, objectType: "membership", objectId: userId.ToString(),
            details: new { invitationId = invitation.Id, roles = Roles.Names(invitation.Roles), rejoined = existing is not null });
        await db.SaveChangesAsync(ct);
        // A password link from the person's previous organisation must not open the one they are joining (PSCP-155).
        await db.LocalAccounts.Where(a => a.UserId == userId && a.ResetTokenHash != null)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.ResetTokenHash, (string?)null).SetProperty(a => a.ResetExpiresAt, (DateTimeOffset?)null), ct);
        LogAccepted(logger, invitation.TenantId, invitation.Id, userId);

        var tenant = await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == invitation.TenantId, ct);
        return Result.Success<MembershipView>(new MembershipView(tenant.Id, tenant.Slug, tenant.Name, invitation.Roles));
    }

    public async Task<Result<MemberView>> ChangeRolesAsync(Guid tenantId, Guid actor, Guid userId, Role roles, CancellationToken ct)
    {
        if (!Roles.IsValid(roles))
        {
            return Result.Fail<MemberView>(IdentityError.InvalidRoles);
        }

        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var membership = await db.Memberships.SingleOrDefaultAsync(m => m.UserId == userId && m.Status == MembershipStatus.Active, ct);
        if (membership is null)
        {
            return Result.Fail<MemberView>(IdentityError.NotFound);
        }

        // Roles of a mapped member come from the IdP groups; a manual change would be undone at the next sign-in.
        if (membership.Source == MembershipSource.IdpMapping)
        {
            return Result.Fail<MemberView>(IdentityError.ManagedByIdpMapping);
        }

        if (membership.Roles.HasFlag(Role.Administrator) && !roles.HasFlag(Role.Administrator) && await IsLastAdministratorAsync(userId, ct))
        {
            return Result.Fail<MemberView>(IdentityError.LastAdministrator);
        }

        var before = membership.Roles;
        membership.Roles = roles;
        audit.Add("membership.roles_changed", tenantId, objectType: "membership", objectId: userId.ToString(),
            details: new { before = Roles.Names(before), after = Roles.Names(roles) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        LogRolesChanged(logger, tenantId, userId, actor, before, roles);
        return Result.Success<MemberView>(await MemberAsync(userId, ct));
    }

    /// <summary>
    /// Revokes a membership. Access ends on the member's next request, because every request
    /// re-reads the membership; no session needs to expire first.
    /// </summary>
    public async Task<Result<MemberView>> RevokeAsync(Guid tenantId, Guid actor, Guid userId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var membership = await db.Memberships.SingleOrDefaultAsync(m => m.UserId == userId && m.Status == MembershipStatus.Active, ct);
        if (membership is null)
        {
            return Result.Fail<MemberView>(IdentityError.NotFound);
        }

        if (membership.Roles.HasFlag(Role.Administrator) && await IsLastAdministratorAsync(userId, ct))
        {
            return Result.Fail<MemberView>(IdentityError.LastAdministrator);
        }

        // An administrator's revocation outlasts the IdP groups: the membership stops being mapped, so no sign-in or
        // mapping change brings it back. Only a new invitation does (docs/17 §2b).
        var wasMapped = membership.Source == MembershipSource.IdpMapping;
        membership.Status = MembershipStatus.Revoked;
        membership.RevokedAt = clock.UtcNow;
        membership.RevokedBy = actor;
        membership.Source = MembershipSource.Invitation;
        audit.Add("membership.revoked", tenantId, objectType: "membership", objectId: userId.ToString(),
            details: new { roles = Roles.Names(membership.Roles), wasMapped });
        await ApiTokenService.RevokeForMembershipAsync(db, audit, tenantId, userId, clock.UtcNow, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        LogRevoked(logger, tenantId, userId, actor);
        return Result.Success<MemberView>(await MemberAsync(userId, ct));
    }

    private Task<bool> IsLastAdministratorAsync(Guid userId, CancellationToken ct) =>
        db.Memberships.AllAsync(m => m.UserId == userId || m.Status != MembershipStatus.Active || (m.Roles & Role.Administrator) == 0, ct);

    private async Task<MemberView> MemberAsync(Guid userId, CancellationToken ct) =>
        (await MembersAsync(ct)).Single(m => m.UserId == userId);

    private IssuedInvitation AddInvitation(Guid tenantId, Role roles, string? note, Guid? createdBy, TimeSpan lifetime)
    {
        var token = InvitationTokens.Create();
        var now = clock.UtcNow;
        var invitation = new Invitation
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            TokenHash = InvitationTokens.Hash(token),
            Roles = roles,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            CreatedBy = createdBy,
            CreatedAt = now,
            ExpiresAt = now + lifetime,
        };
        db.Invitations.Add(invitation);
        return new IssuedInvitation(invitation.Id, tenantId, token, roles, invitation.ExpiresAt);
    }

    private static string? Truncate(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Length <= max ? value : value[..max];

    [GeneratedRegex("^[a-z0-9](?:[a-z0-9-]{0,62}[a-z0-9])?$")]
    private static partial Regex SlugPattern();

    // Security log lines carry identifiers only, never tokens, emails or names (docs/07 §4).
    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId} signed in")]
    private static partial void LogSignIn(ILogger logger, Guid userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Tenant {TenantId} ({Slug}) created with an administrator invitation")]
    private static partial void LogTenantCreated(ILogger logger, Guid tenantId, string slug);

    [LoggerMessage(Level = LogLevel.Information, Message = "Tenant {TenantId}: invitation {InvitationId} issued by {Actor} for roles {Roles}")]
    private static partial void LogInvited(ILogger logger, Guid tenantId, Guid invitationId, Guid actor, Role roles);

    [LoggerMessage(Level = LogLevel.Information, Message = "Tenant {TenantId}: invitation {InvitationId} accepted by {UserId}")]
    private static partial void LogAccepted(ILogger logger, Guid tenantId, Guid invitationId, Guid userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Tenant {TenantId}: roles of {UserId} changed by {Actor} from {Before} to {After}")]
    private static partial void LogRolesChanged(ILogger logger, Guid tenantId, Guid userId, Guid actor, Role before, Role after);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Tenant {TenantId}: membership of {UserId} revoked by {Actor}")]
    private static partial void LogRevoked(ILogger logger, Guid tenantId, Guid userId, Guid actor);
}
