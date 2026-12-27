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
    InvalidProducts,
    Conflict,
    ManagedByIdpMapping,
    LoginTaken,
    AlreadyInvited,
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

/// <summary>Products: the only ones the member may see (PSCP-149); null: all of them.</summary>
public sealed record MembershipView(Guid TenantId, string TenantSlug, string TenantName, Role Roles, IReadOnlyList<Guid>? Products = null);

public sealed record MemberView(Guid UserId, string? DisplayName, string? Email, Role Roles, MembershipStatus Status,
    DateTimeOffset CreatedAt, DateTimeOffset? RevokedAt, MembershipSource Source, string Issuer, DateTimeOffset? LockedUntil, string? Login, IReadOnlyList<Guid>? Products = null);

/// <summary>HasAccount: somebody already signs in with this login, so the invited person joins with the password they have.</summary>
public sealed record IssuedInvitation(Guid Id, Guid TenantId, string Token, InvitedPerson? Person, Role Roles, DateTimeOffset ExpiresAt, bool HasAccount,
    IReadOnlyList<Guid>? Products = null);

public sealed record InvitationView(Guid Id, InvitedPerson? Person, Role Roles, string? Note, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, bool Expired,
    IReadOnlyList<Guid>? Products = null);

/// <summary>What the page behind an invitation link shows to whoever holds the link.</summary>
public sealed record OpenInvitation(string Organisation, InvitedPerson? Person, bool HasAccount);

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
        var rows = await db.Memberships.IgnoreQueryFilters().AsNoTracking()
            .Where(m => m.UserId == userId && m.Status == MembershipStatus.Active)
            .Join(db.Tenants, m => m.TenantId, t => t.Id, (m, t) => new
            {
                t.Id,
                t.Slug,
                t.Name,
                m.Roles,
                Products = db.MemberProducts.IgnoreQueryFilters().Where(p => p.TenantId == m.TenantId && p.UserId == m.UserId).Select(p => p.ProductId).ToList(),
            })
            .OrderBy(v => v.Name).ThenBy(v => v.Id)
            .ToListAsync(ct);
        return [.. rows.Select(v => new MembershipView(v.Id, v.Slug, v.Name, v.Roles, ProductLimits.Effective(v.Roles, v.Products)))];
    }

    /// <summary>
    /// Names of the products the caller's own memberships are limited to, by product (PSCP-149). Deliberately cross-tenant
    /// like the memberships themselves; it names only products from the caller's own limits.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, string>> LimitNamesAsync(IReadOnlyList<MembershipView> memberships, CancellationToken ct)
    {
        var ids = memberships.SelectMany(m => m.Products ?? []).ToArray();
        if (ids.Length == 0)
        {
            return new Dictionary<Guid, string>();
        }

        using var crossTenant = scope.CrossTenant();
        return await db.Products.IgnoreQueryFilters().AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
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

    public async Task<IReadOnlyList<MemberView>> MembersAsync(CancellationToken ct)
    {
        var members = await db.Memberships.AsNoTracking()
            .Join(db.Users, m => m.UserId, u => u.Id, (m, u) => new { m, u })
            .OrderBy(x => x.m.Status).ThenBy(x => x.u.DisplayName).ThenBy(x => x.u.Id)
            .GroupJoin(db.LocalAccounts, x => x.u.Id, a => a.UserId, (x, a) => new { x.m, x.u, a })
            .SelectMany(x => x.a.DefaultIfEmpty(), (x, a) => new MemberView(x.u.Id, x.u.DisplayName, x.u.Email, x.m.Roles, x.m.Status, x.m.CreatedAt, x.m.RevokedAt,
                x.m.Source, x.u.Issuer, a == null ? null : a.LockedUntil, a == null ? null : a.Login, null))
            .ToListAsync(ct);
        var limits = (await db.MemberProducts.AsNoTracking().ToListAsync(ct)).ToLookup(p => p.UserId, p => p.ProductId);
        return [.. members.Select(m => m with { Products = ProductLimits.Effective(m.Roles, [.. limits[m.UserId]]) })];
    }

    /// <summary>Invitations nobody has accepted. Expired ones stay on the list while they name a person: somebody still waits for a link.</summary>
    public async Task<IReadOnlyList<InvitationView>> PendingInvitationsAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var open = await db.Invitations.AsNoTracking()
            .Where(i => i.AcceptedAt == null && (i.ExpiresAt > now || i.Email != null))
            .OrderByDescending(i => i.CreatedAt).ToListAsync(ct);
        return [.. open.Select(i => new InvitationView(i.Id, i.Person, i.Roles, i.Note, i.CreatedAt, i.ExpiresAt, i.ExpiresAt <= now, i.ProductIds))];
    }

    /// <summary>
    /// Platform-operator command: a new tenant with a single administrator invitation, no data access for the operator. Without
    /// <paramref name="administrator"/> whoever opens the link introduces themselves.
    /// </summary>
    public async Task<Result<IssuedInvitation>> CreateTenantAsync(string slug, string name, InvitedPerson? administrator, CancellationToken ct)
    {
        if (!SlugPattern().IsMatch(slug) || string.IsNullOrWhiteSpace(name) || name.Length > 200 || name.Any(char.IsControl))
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
        var issued = AddInvitation(tenant.Id, administrator, Role.Administrator, "Initial administrator", null, DefaultInvitationLifetime, await HasAccountAsync(administrator, ct));
        audit.Add("tenant.created", tenant.Id, objectType: "tenant", objectId: tenant.Id.ToString(), details: new { slug });
        audit.Add("invitation.created", tenant.Id, objectType: "invitation", objectId: issued.Id.ToString(), details: new { roles = Roles.Names(Role.Administrator) });
        await db.SaveChangesAsync(ct);
        LogTenantCreated(logger, tenant.Id, slug);
        return Result.Success<IssuedInvitation>(issued);
    }

    public async Task<Result<IssuedInvitation>> InviteAsync(Guid tenantId, Guid invitedBy, InvitedPerson? person, Role roles, string? note, TimeSpan? lifetime, CancellationToken ct,
        IReadOnlyList<Guid>? products = null)
    {
        var life = lifetime ?? DefaultInvitationLifetime;
        if (!Roles.IsValid(roles) || life <= TimeSpan.Zero || life > MaxInvitationLifetime || note is { Length: > 200 })
        {
            return Result.Fail<IssuedInvitation>(IdentityError.InvalidRoles);
        }

        if (await ProductProblemAsync(roles, products, ct))
        {
            return Result.Fail<IssuedInvitation>(IdentityError.InvalidProducts);
        }

        if (person is not null)
        {
            // A login names one person. Somebody who has an account elsewhere on this installation, or belonged here before,
            // may be invited and joins with it; somebody who is a member already may not.
            if (await db.Memberships.Where(m => m.Status == MembershipStatus.Active).AnyAsync(m => db.LocalAccounts.Any(a => a.UserId == m.UserId && a.Login == person.Login), ct))
            {
                return Result.Fail<IssuedInvitation>(IdentityError.LoginTaken);
            }

            if (await db.Invitations.AnyAsync(i => i.AcceptedAt == null && i.Login == person.Login, ct))
            {
                return Result.Fail<IssuedInvitation>(IdentityError.AlreadyInvited);
            }
        }

        var issued = AddInvitation(tenantId, person, roles, note, invitedBy, life, await HasAccountAsync(person, ct), products);
        audit.Add("invitation.created", tenantId, objectType: "invitation", objectId: issued.Id.ToString(),
            details: new { roles = Roles.Names(roles), products = issued.Products, expiresAt = issued.ExpiresAt });
        await db.SaveChangesAsync(ct);
        LogInvited(logger, tenantId, issued.Id, invitedBy, roles);
        return Result.Success<IssuedInvitation>(issued);
    }

    /// <summary>A new link for an invitation nobody has accepted, valid as long as the first one was; the old link stops working.</summary>
    public async Task<Result<IssuedInvitation>> RenewInvitationAsync(Guid tenantId, Guid id, CancellationToken ct)
    {
        var token = InvitationTokens.Create();
        var hash = InvitationTokens.Hash(token);
        if (await db.Invitations.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id && i.AcceptedAt == null, ct) is not { } invitation)
        {
            return Result.Fail<IssuedInvitation>(IdentityError.NotFound);
        }

        var lifetime = invitation.ExpiresAt - invitation.CreatedAt;
        var now = clock.UtcNow;
        var expires = now + (lifetime < MaxInvitationLifetime ? lifetime : MaxInvitationLifetime);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Conditional: an invitation accepted at this very moment stays accepted.
        if (await db.Invitations.Where(i => i.Id == id && i.AcceptedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.TokenHash, hash).SetProperty(i => i.CreatedAt, now).SetProperty(i => i.ExpiresAt, expires), ct) != 1)
        {
            return Result.Fail<IssuedInvitation>(IdentityError.NotFound);
        }

        audit.Add("invitation.renewed", tenantId, objectType: "invitation", objectId: id.ToString(), details: new { expiresAt = expires });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result.Success<IssuedInvitation>(new IssuedInvitation(id, tenantId, token, invitation.Person, invitation.Roles, expires, await HasAccountAsync(invitation.Person, ct),
            invitation.ProductIds));
    }

    /// <summary>Takes an invitation back: its link stops working and the invited person's data is removed. The audit log keeps that it was there.</summary>
    public async Task<bool> WithdrawInvitationAsync(Guid tenantId, Guid id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await db.Invitations.Where(i => i.Id == id && i.AcceptedAt == null).ExecuteDeleteAsync(ct) != 1)
        {
            return false;
        }

        audit.Add("invitation.withdrawn", tenantId, objectType: "invitation", objectId: id.ToString());
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    /// <summary>What a token opens right now, or null. Changes nothing; the answer is the same for unknown, used and expired ones.</summary>
    public async Task<OpenInvitation?> OpenInvitationAsync(string? token, CancellationToken ct)
    {
        if (!InvitationTokens.LooksValid(token))
        {
            return null;
        }

        var hash = InvitationTokens.Hash(token!);
        var now = clock.UtcNow;
        using var crossTenant = scope.CrossTenant();
        var found = await db.Invitations.IgnoreQueryFilters().AsNoTracking().Where(i => i.TokenHash == hash && i.AcceptedAt == null && i.ExpiresAt > now)
            .Join(db.Tenants, i => i.TenantId, t => t.Id, (i, t) => new { Invitation = i, t.Name }).SingleOrDefaultAsync(ct);
        return found is null ? null : new OpenInvitation(found.Name, found.Invitation.Person, await HasAccountAsync(found.Invitation.Person, ct));
    }

    private async Task<bool> HasAccountAsync(InvitedPerson? person, CancellationToken ct) =>
        person is not null && await db.LocalAccounts.AnyAsync(a => a.Login == person.Login, ct);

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
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.AcceptedAt, now).SetProperty(i => i.AcceptedBy, userId)
                // Their account holds these from now on.
                .SetProperty(i => i.FirstName, (string?)null).SetProperty(i => i.LastName, (string?)null)
                .SetProperty(i => i.Email, (string?)null).SetProperty(i => i.Login, (string?)null), ct);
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

        // Whatever limit an earlier membership had is gone; the invitation says what holds now.
        await SetProductsAsync(db, invitation.TenantId, userId, ProductLimits.Effective(invitation.Roles, invitation.ProductIds), ct);
        audit.Add("invitation.accepted", invitation.TenantId, objectType: "membership", objectId: userId.ToString(),
            details: new { invitationId = invitation.Id, roles = Roles.Names(invitation.Roles), products = invitation.ProductIds, rejoined = existing is not null });
        await db.SaveChangesAsync(ct);
        // A password link from the person's previous organisation must not open the one they are joining (PSCP-155).
        await db.LocalAccounts.Where(a => a.UserId == userId && a.ResetTokenHash != null)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.ResetTokenHash, (string?)null).SetProperty(a => a.ResetExpiresAt, (DateTimeOffset?)null), ct);
        LogAccepted(logger, invitation.TenantId, invitation.Id, userId);

        var tenant = await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == invitation.TenantId, ct);
        return Result.Success<MembershipView>(new MembershipView(tenant.Id, tenant.Slug, tenant.Name, invitation.Roles,
            ProductLimits.Effective(invitation.Roles, invitation.ProductIds)));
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
        // An administrator has no limit, and gets none back later without somebody deciding it.
        var lifted = roles.HasFlag(Role.Administrator) ? await SetProductsAsync(db, tenantId, userId, null, ct) : null;
        audit.Add("membership.roles_changed", tenantId, objectType: "membership", objectId: userId.ToString(),
            details: new { before = Roles.Names(before), after = Roles.Names(roles), productLimitLifted = lifted });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        LogRolesChanged(logger, tenantId, userId, actor, before, roles);
        return Result.Success<MemberView>(await MemberAsync(userId, ct));
    }

    /// <summary>
    /// Limits a member to these products, or lifts the limit with null (PSCP-149). It holds from the member's next request,
    /// in open sessions and for their API tokens too, because every request reads it again.
    /// </summary>
    public async Task<Result<MemberView>> ChangeProductsAsync(Guid tenantId, Guid actor, Guid userId, IReadOnlyList<Guid>? products, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var membership = await db.Memberships.SingleOrDefaultAsync(m => m.UserId == userId && m.Status == MembershipStatus.Active, ct);
        if (membership is null)
        {
            return Result.Fail<MemberView>(IdentityError.NotFound);
        }

        if (membership.Source == MembershipSource.IdpMapping)
        {
            return Result.Fail<MemberView>(IdentityError.ManagedByIdpMapping);
        }

        if (await ProductProblemAsync(membership.Roles, products, ct))
        {
            return Result.Fail<MemberView>(IdentityError.InvalidProducts);
        }

        var before = await SetProductsAsync(db, tenantId, userId, products, ct);
        audit.Add("membership.products_changed", tenantId, objectType: "membership", objectId: userId.ToString(),
            details: new { before, after = products is null ? null : products.Distinct().Order() });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        LogProductsChanged(logger, tenantId, userId, actor, products?.Count);
        return Result.Success<MemberView>(await MemberAsync(userId, ct));
    }

    /// <summary>Whether the limit breaks a rule or names a product the organisation does not have.</summary>
    private async Task<bool> ProductProblemAsync(Role roles, IReadOnlyList<Guid>? products, CancellationToken ct)
    {
        if (products is null || ProductLimits.Problem(roles, products) is not null)
        {
            return products is not null;
        }

        var ids = products.Distinct().ToArray();
        return await db.Products.CountAsync(p => ids.Contains(p.Id), ct) != ids.Length;
    }

    /// <summary>Puts this limit in place of the member's old one, in the caller's unit of work, and returns the old one (null: none).</summary>
    internal static async Task<IReadOnlyList<Guid>?> SetProductsAsync(AftoryDbContext db, Guid tenantId, Guid userId, IReadOnlyList<Guid>? products, CancellationToken ct)
    {
        var rows = await db.MemberProducts.IgnoreQueryFilters().Where(p => p.TenantId == tenantId && p.UserId == userId).ToListAsync(ct);
        var wanted = (products ?? []).ToHashSet();
        db.MemberProducts.RemoveRange(rows.Where(r => !wanted.Contains(r.ProductId)));
        db.MemberProducts.AddRange(wanted.Except(rows.Select(r => r.ProductId)).Select(p => new MemberProduct { TenantId = tenantId, UserId = userId, ProductId = p }));
        return rows.Count == 0 ? null : [.. rows.Select(r => r.ProductId).Order()];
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

    private IssuedInvitation AddInvitation(Guid tenantId, InvitedPerson? person, Role roles, string? note, Guid? createdBy, TimeSpan lifetime, bool hasAccount,
        IReadOnlyList<Guid>? products = null)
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
            FirstName = person?.FirstName,
            LastName = person?.LastName,
            Email = person?.Email,
            Login = person?.Login,
            ProductIds = products is null ? null : [.. products.Distinct().Order()],
            CreatedBy = createdBy,
            CreatedAt = now,
            ExpiresAt = now + lifetime,
        };
        db.Invitations.Add(invitation);
        return new IssuedInvitation(invitation.Id, tenantId, token, person, roles, invitation.ExpiresAt, hasAccount, invitation.ProductIds);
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Tenant {TenantId}: {UserId} limited by {Actor} to {Products} product(s); none means all")]
    private static partial void LogProductsChanged(ILogger logger, Guid tenantId, Guid userId, Guid actor, int? products);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Tenant {TenantId}: membership of {UserId} revoked by {Actor}")]
    private static partial void LogRevoked(ILogger logger, Guid tenantId, Guid userId, Guid actor);
}
