// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Aftory.Infrastructure.Identity;

public enum IdpMappingOutcome
{
    Saved,
    Invalid,
    Conflict,
    LastAdministrator,

    /// <summary>The administrator has a password in Aftory, and nothing here knows groups.</summary>
    NoProvider,
}

/// <summary>TargetIssuer: whose groups a mapping saved by this administrator would be about; null when nothing knows groups for them.</summary>
public sealed record IdpMappingView(IdpRoleMapping? Current, string? UpdatedByName, string? TargetIssuer);

public sealed record IdpMappingResult(IdpMappingOutcome Outcome, int LatestRevision, IdpRoleMapping? Mapping = null,
    IReadOnlyDictionary<string, string>? Errors = null, int Granted = 0, int Changed = 0, int Revoked = 0);

/// <summary>
/// IdP group mapping (PSCP-080, docs/17 §2b): an organisation's administrator maps groups from the identity provider's
/// groups claim to Aftory roles. A mapped membership follows the user's groups: it is granted, changed or revoked at
/// each sign-in and at once when the mapping changes. Invited members are never touched. No mapping, no access.
/// </summary>
public sealed partial class IdpRoleMappingService(AftoryDbContext db, TenantScope scope, IClock clock, AuditLog audit, DomainOptions domain, ILogger<IdpRoleMappingService> logger)
{
    private enum Change
    {
        None,
        Granted,
        AccessChanged,
        Revoked,
    }

    /// <summary>The mapping in force in the request's organisation; null Current when none was ever saved.</summary>
    public async Task<IdpMappingView> CurrentAsync(Guid reader, CancellationToken ct)
    {
        var current = await LatestAsync(ct);
        string? by = null;
        if (current is not null)
        {
            by = await db.Users.AsNoTracking().Where(u => u.Id == current.CreatedBy).Select(u => u.DisplayName ?? u.Email).SingleOrDefaultAsync(ct);
        }

        return new IdpMappingView(current, by, await TargetIssuerAsync(reader, current, ct));
    }

    /// <summary>
    /// The mapping trusts the identity provider the administrator signed in with: a group of the same name from another
    /// issuer gives nothing. An administrator with a password in Aftory has none: the mapping keeps the provider it had,
    /// or follows the Windows domain that the operator set up (PSCP-156).
    /// </summary>
    private async Task<string?> TargetIssuerAsync(Guid actor, IdpRoleMapping? latest, CancellationToken ct)
    {
        var own = await db.Users.Where(u => u.Id == actor).Select(u => u.Issuer).SingleAsync(ct);
        return own != LocalAccount.Issuer ? own : latest?.Issuer ?? (domain.Enabled ? LocalAccount.DomainIssuer : null);
    }

    /// <summary>
    /// Saves a new revision (optimistic: <paramref name="expectedRevision"/> must be the latest, 0 for none) bound to the
    /// acting administrator's issuer, and applies it to the organisation's mapped members and to users of that issuer
    /// whose last sign-in carried a mapped group. Refused when the organisation would be left without an administrator.
    /// </summary>
    public async Task<IdpMappingResult> ReviseAsync(Guid tenantId, Guid actor, int expectedRevision, IReadOnlyList<IdpRoleRule> rules, CancellationToken ct)
    {
        var errors = IdpRoleMappings.Validate(rules);
        if (errors.Count > 0)
        {
            return new IdpMappingResult(IdpMappingOutcome.Invalid, expectedRevision, Errors: errors);
        }

        var named = rules.SelectMany(r => r.ProductIds ?? []).Distinct().ToArray();
        var known = (await db.Products.Where(p => named.Contains(p.Id)).Select(p => p.Id).ToListAsync(ct)).ToHashSet();
        if (known.Count != named.Length)
        {
            return new IdpMappingResult(IdpMappingOutcome.Invalid, expectedRevision, Errors: rules.Select((r, i) => (r, i))
                .Where(x => (x.r.ProductIds ?? []).Any(p => !known.Contains(p)))
                .ToDictionary(x => $"rules[{x.i}].productIds", _ => "Products of this organisation."));
        }

        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var latest = await LatestAsync(ct);
        var latestRevision = latest?.Revision ?? 0;
        if (latestRevision != expectedRevision)
        {
            return new IdpMappingResult(IdpMappingOutcome.Conflict, latestRevision);
        }

        if (await TargetIssuerAsync(actor, latest, ct) is not { } issuer)
        {
            return new IdpMappingResult(IdpMappingOutcome.NoProvider, latestRevision);
        }

        var mapping = new IdpRoleMapping
        {
            TenantId = tenantId,
            Revision = latestRevision + 1,
            Issuer = issuer,
            Rules = [.. rules],
            CreatedAt = clock.UtcNow,
            CreatedBy = actor,
        };
        db.IdpRoleMappings.Add(mapping);

        var memberships = await db.Memberships.ToListAsync(ct);
        var byUser = memberships.ToDictionary(m => m.UserId);
        var mappedGroups = rules.Select(r => r.Group).ToArray();
        var mappedUserIds = memberships.Where(m => m.Source == MembershipSource.IdpMapping).Select(m => m.UserId).ToArray();
        var candidates = await db.Users.AsNoTracking()
            .Where(u => mappedUserIds.Contains(u.Id) || (u.Issuer == issuer && u.IdpGroups.Any(g => mappedGroups.Contains(g))))
            .Select(u => new { u.Id, u.Issuer, u.IdpGroups })
            .ToListAsync(ct);

        int granted = 0, changed = 0, revoked = 0;
        foreach (var user in candidates.OrderBy(u => u.Id))
        {
            byUser.TryGetValue(user.Id, out var existing);
            var target = IdpRoleMappings.Resolve(mapping, user.Issuer, user.IdpGroups);
            switch (await ApplyAsync(tenantId, user.Id, existing, target, mapping.Revision, memberships, ct))
            {
                case Change.Granted: granted++; break;
                case Change.AccessChanged: changed++; break;
                case Change.Revoked:
                    revoked++;
                    await ApiTokenService.RevokeForMembershipAsync(db, audit, tenantId, user.Id, clock.UtcNow, ct);
                    break;
            }
        }

        if (!memberships.Any(m => m.Status == MembershipStatus.Active && m.Roles.HasFlag(Role.Administrator)))
        {
            db.ChangeTracker.Clear();
            return new IdpMappingResult(IdpMappingOutcome.LastAdministrator, latestRevision);
        }

        audit.Add("idp_mapping.changed", tenantId, objectType: "idp_mapping", objectId: mapping.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture),
            details: new
            {
                revision = mapping.Revision,
                issuer,
                before = latest?.Rules.Select(Wire).ToList(),
                after = mapping.Rules.Select(Wire).ToList(),
                granted,
                changed,
                revoked,
            });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        LogRevised(logger, tenantId, mapping.Revision, actor, granted, changed, revoked);
        return new IdpMappingResult(IdpMappingOutcome.Saved, mapping.Revision, mapping, null, granted, changed, revoked);
    }

    /// <summary>
    /// Applies every organisation's mapping to a user who has just signed in (called by <see cref="IdentityService"/>
    /// after it saved the user's groups) and saves. Deliberately cross-tenant: it reads only mappings of the user's issuer and the user's own
    /// memberships, and writes only the user's own memberships. A change that would leave an organisation without an
    /// administrator is not made; it is audited as denied instead.
    /// </summary>
    internal async Task SyncAtSignInAsync(User user, CancellationToken ct)
    {
        using var crossTenant = scope.CrossTenant();
        var own = await db.Memberships.IgnoreQueryFilters().Where(m => m.UserId == user.Id).ToListAsync(ct);
        var mappedTenants = own.Where(m => m.Source == MembershipSource.IdpMapping).Select(m => m.TenantId).ToArray();
        var issuer = user.Issuer;
        var tenants = await db.IdpRoleMappings.IgnoreQueryFilters().AsNoTracking()
            .Where(m => m.Issuer == issuer || mappedTenants.Contains(m.TenantId))
            .Select(m => m.TenantId).Distinct().ToListAsync(ct);
        var revisions = await db.IdpRoleMappings.IgnoreQueryFilters().AsNoTracking()
            .Where(m => tenants.Contains(m.TenantId))
            .GroupBy(m => m.TenantId).Select(g => new { TenantId = g.Key, Revision = g.Max(m => m.Revision) })
            .ToListAsync(ct);
        var latest = new List<IdpRoleMapping>();
        foreach (var r in revisions)
        {
            latest.Add(await db.IdpRoleMappings.IgnoreQueryFilters().AsNoTracking().SingleAsync(m => m.TenantId == r.TenantId && m.Revision == r.Revision, ct));
        }

        var mappings = latest.ToDictionary(m => m.TenantId);

        foreach (var tenantId in mappings.Keys.Union(mappedTenants).Order())
        {
            mappings.TryGetValue(tenantId, out var mapping);
            var existing = own.SingleOrDefault(m => m.TenantId == tenantId);
            var target = IdpRoleMappings.Resolve(mapping, issuer, user.IdpGroups);
            if (existing is { Status: MembershipStatus.Active, Source: MembershipSource.IdpMapping } && existing.Roles.HasFlag(Role.Administrator)
                && !target.Roles.HasFlag(Role.Administrator)
                && !await db.Memberships.IgnoreQueryFilters().AnyAsync(m => m.TenantId == tenantId && m.UserId != user.Id
                    && m.Status == MembershipStatus.Active && (m.Roles & Role.Administrator) != 0, ct))
            {
                audit.Add("membership.idp_sync_blocked", tenantId, AuditOutcome.Denied, "membership", user.Id.ToString(),
                    new { reason = "last_administrator", roles = Roles.Names(existing.Roles), mapped = Roles.Names(target.Roles), mappingRevision = mapping?.Revision });
                LogBlocked(logger, tenantId, user.Id);
                continue;
            }

            if (await ApplyAsync(tenantId, user.Id, existing, target, mapping?.Revision, null, ct) == Change.Revoked)
            {
                await ApiTokenService.RevokeForMembershipAsync(db, audit, tenantId, user.Id, clock.UtcNow, ct);
            }
        }

        // Saved inside the cross-tenant section: row-level security checks the written rows against it.
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            // A concurrent sign-in of the same user granted the membership first; its result stands, the next sign-in repeats.
            db.ChangeTracker.Clear();
        }
    }

    /// <summary>
    /// Brings one membership in line with the mapping. Invited memberships are left alone, whatever the groups say; a
    /// mapped one is granted, changed or revoked. New memberships are added to <paramref name="tracked"/> when given.
    /// </summary>
    private async Task<Change> ApplyAsync(Guid tenantId, Guid userId, Membership? existing, MappedAccess access, int? mappingRevision, List<Membership>? tracked,
        CancellationToken ct)
    {
        var (target, products) = access;
        var now = clock.UtcNow;
        if (existing is { Source: MembershipSource.Invitation })
        {
            return Change.None;
        }

        if (existing is null)
        {
            if (target == Role.None)
            {
                return Change.None;
            }

            var created = new Membership
            {
                TenantId = tenantId,
                UserId = userId,
                Roles = target,
                Status = MembershipStatus.Active,
                Source = MembershipSource.IdpMapping,
                CreatedAt = now,
            };
            db.Memberships.Add(created);
            tracked?.Add(created);
            await IdentityService.SetProductsAsync(db, tenantId, userId, products, ct);
            audit.Add("membership.idp_granted", tenantId, objectType: "membership", objectId: userId.ToString(),
                details: new { roles = Roles.Names(target), products, mappingRevision });
            return Change.Granted;
        }

        if (target == Role.None)
        {
            if (existing.Status != MembershipStatus.Active)
            {
                return Change.None;
            }

            existing.Status = MembershipStatus.Revoked;
            existing.RevokedAt = now;
            existing.RevokedBy = null;
            audit.Add("membership.idp_revoked", tenantId, objectType: "membership", objectId: userId.ToString(),
                details: new { roles = Roles.Names(existing.Roles), mappingRevision });
            return Change.Revoked;
        }

        var limitBefore = await IdentityService.SetProductsAsync(db, tenantId, userId, products, ct);
        if (existing.Status == MembershipStatus.Active && existing.Roles == target && ProductLimits.Same(limitBefore, products))
        {
            return Change.None;
        }

        var wasActive = existing.Status == MembershipStatus.Active;
        var before = existing.Roles;
        existing.Roles = target;
        existing.Status = MembershipStatus.Active;
        existing.RevokedAt = null;
        existing.RevokedBy = null;
        audit.Add(wasActive ? "membership.idp_roles_changed" : "membership.idp_granted", tenantId, objectType: "membership", objectId: userId.ToString(),
            details: wasActive
                ? new { before = Roles.Names(before), after = Roles.Names(target), productsBefore = limitBefore, products, mappingRevision }
                : (object)new { roles = Roles.Names(target), products, mappingRevision });
        return wasActive ? Change.AccessChanged : Change.Granted;
    }

    private Task<IdpRoleMapping?> LatestAsync(CancellationToken ct) =>
        db.IdpRoleMappings.AsNoTracking().OrderByDescending(m => m.Revision).FirstOrDefaultAsync(ct);

    private static object Wire(IdpRoleRule rule) => new { group = rule.Group, roles = Roles.Names(rule.Roles), products = rule.ProductIds };

    [LoggerMessage(Level = LogLevel.Information, Message = "Tenant {TenantId}: IdP group mapping revision {Revision} saved by {Actor} ({Granted} granted, {Changed} changed, {Revoked} revoked)")]
    private static partial void LogRevised(ILogger logger, Guid tenantId, int revision, Guid actor, int granted, int changed, int revoked);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Tenant {TenantId}: IdP group mapping would remove the last administrator {UserId}; kept")]
    private static partial void LogBlocked(ILogger logger, Guid tenantId, Guid userId);
}
