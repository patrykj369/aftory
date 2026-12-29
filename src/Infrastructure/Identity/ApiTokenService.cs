// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Identity;

public enum ApiTokenError
{
    None,
    NotFound,
    InvalidName,
    InvalidLifetime,
    InvalidScope,
    AssistantOff,
    TooMany,
}

public sealed record ApiTokenResult<T>(T? Value, ApiTokenError Error)
{
    public bool Ok => Error == ApiTokenError.None;
}

/// <summary>A token as its owner and the organisation's administrators see it; never the token itself.</summary>
public sealed record ApiTokenView(Guid Id, Guid UserId, string? OwnerName, string Name, string Prefix, string Scope, DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt, DateTimeOffset? LastUsedAt, DateTimeOffset? RevokedAt, string? RevokedReason, bool Active);

/// <summary>A new token: <see cref="Token"/> is in this answer only.</summary>
public sealed record IssuedApiToken(ApiTokenView View, string Token);

/// <summary>Who a valid bearer token speaks for. The roles are not here: they are read from the membership on every request.</summary>
public sealed record ApiTokenIdentity(Guid TokenId, Guid TenantId, Guid UserId, string Scope, string Prefix);

public enum ApiTokenAuthFailure
{
    Malformed,
    Unknown,
    Revoked,
    Expired,
}

public sealed record ApiTokenAuthResult(ApiTokenIdentity? Identity, ApiTokenAuthFailure? Failure);

/// <summary>
/// Personal API tokens (PSCP-087, docs/56). Issuing, listing and revoking run in the request's tenant scope. The bearer
/// lookup runs before the tenant is known, so it is the one cross-tenant read here, by the SHA-256 of the token only.
/// </summary>
public sealed class ApiTokenService(AftoryDbContext db, TenantScope scope, AuditLog audit, IClock clock)
{
    /// <summary>Last-use stamps are written at most this often; the audit records every use regardless.</summary>
    private static readonly TimeSpan TouchInterval = TimeSpan.FromMinutes(1);

    /// <summary>The caller's own tokens, or with <paramref name="everyone"/> every token in the organisation (administrators).</summary>
    public async Task<IReadOnlyList<ApiTokenView>> ListAsync(Guid userId, bool everyone, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var rows = await db.ApiTokens.AsNoTracking()
            .Where(t => everyone || t.UserId == userId)
            .GroupJoin(db.Users, t => t.UserId, u => u.Id, (t, users) => new { t, users })
            .SelectMany(x => x.users.DefaultIfEmpty(), (x, u) => new { x.t, Owner = u == null ? null : u.DisplayName ?? u.Email })
            .OrderByDescending(x => x.t.CreatedAt).ThenBy(x => x.t.Id)
            .Take(500)
            .ToListAsync(ct);
        return [.. rows.Select(r => ToView(r.t, r.Owner, now))];
    }

    public async Task<ApiTokenResult<IssuedApiToken>> CreateAsync(Guid tenantId, Guid userId, string? name, int? lifetimeDays, string? scopeName,
        CancellationToken ct)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > ApiTokenRules.MaxNameLength || trimmed.Any(char.IsControl))
        {
            return Fail<IssuedApiToken>(ApiTokenError.InvalidName);
        }

        var days = lifetimeDays ?? ApiTokenRules.DefaultLifetimeDays;
        if (!ApiTokenRules.LifetimeDays.Contains(days))
        {
            return Fail<IssuedApiToken>(ApiTokenError.InvalidLifetime);
        }

        var tokenScope = scopeName ?? ApiTokenRules.ReadScope;
        if (!ApiTokenRules.Scopes.Contains(tokenScope))
        {
            return Fail<IssuedApiToken>(ApiTokenError.InvalidScope);
        }

        if (tokenScope == ApiTokenRules.AssistantScope
            && (await db.AssistantAccesses.AsNoTracking().SingleOrDefaultAsync(ct))?.Mode is null or Domain.Ai.AssistantMode.Off)
        {
            return Fail<IssuedApiToken>(ApiTokenError.AssistantOff);
        }

        var now = clock.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var active = await db.ApiTokens.CountAsync(t => t.UserId == userId && t.RevokedAt == null && t.ExpiresAt > now, ct);
        if (active >= ApiTokenRules.MaxActivePerMember)
        {
            return Fail<IssuedApiToken>(ApiTokenError.TooMany);
        }

        var token = ApiTokenRules.Create();
        var entity = new ApiToken
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            UserId = userId,
            Name = trimmed,
            TokenHash = ApiTokenRules.Hash(token),
            Prefix = ApiTokenRules.PrefixOf(token),
            Scope = tokenScope,
            CreatedAt = now,
            ExpiresAt = now.AddDays(days),
        };
        db.ApiTokens.Add(entity);
        audit.Add("api_token.created", tenantId, objectType: "api_token", objectId: entity.Id.ToString(),
            details: new { name = entity.Name, prefix = entity.Prefix, scope = entity.Scope, expiresAt = entity.ExpiresAt });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        var owner = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.DisplayName ?? u.Email).SingleOrDefaultAsync(ct);
        return new ApiTokenResult<IssuedApiToken>(new IssuedApiToken(ToView(entity, owner, now), token), ApiTokenError.None);
    }

    /// <summary>The owner revokes their own token; an administrator any token of the organisation. Revoking twice is a no-op.</summary>
    public async Task<ApiTokenResult<ApiTokenView>> RevokeAsync(Guid tenantId, Guid tokenId, Guid actor, bool isAdministrator, CancellationToken ct)
    {
        var token = await db.ApiTokens.SingleOrDefaultAsync(t => t.Id == tokenId, ct);
        if (token is null || (token.UserId != actor && !isAdministrator))
        {
            // Someone else's token is not even confirmed to exist.
            return Fail<ApiTokenView>(ApiTokenError.NotFound);
        }

        var now = clock.UtcNow;
        if (token.RevokedAt is null)
        {
            token.RevokedAt = now;
            token.RevokedBy = actor;
            token.RevokedReason = token.UserId == actor ? "owner" : "administrator";
            audit.Add("api_token.revoked", tenantId, objectType: "api_token", objectId: token.Id.ToString(),
                details: new { prefix = token.Prefix, owner = token.UserId, reason = token.RevokedReason });
            await db.SaveChangesAsync(ct);
        }

        var owner = await db.Users.AsNoTracking().Where(u => u.Id == token.UserId).Select(u => u.DisplayName ?? u.Email).SingleOrDefaultAsync(ct);
        return new ApiTokenResult<ApiTokenView>(ToView(token, owner, now), ApiTokenError.None);
    }

    /// <summary>
    /// Joins the caller's unit of work: the member's tokens in <paramref name="tenantId"/> stop working with the membership,
    /// and stay revoked if the person is invited again.
    /// </summary>
    public static async Task RevokeForMembershipAsync(AftoryDbContext db, AuditLog audit, Guid tenantId, Guid userId, DateTimeOffset now,
        CancellationToken ct)
    {
        var tokens = await db.ApiTokens.IgnoreQueryFilters()
            .Where(t => t.TenantId == tenantId && t.UserId == userId && t.RevokedAt == null)
            .ToListAsync(ct);
        foreach (var token in tokens)
        {
            token.RevokedAt = now;
            token.RevokedReason = "membership_revoked";
            audit.Add("api_token.revoked", tenantId, objectType: "api_token", objectId: token.Id.ToString(),
                details: new { prefix = token.Prefix, owner = userId, reason = token.RevokedReason });
        }
    }

    /// <summary>Checks a bearer token. A refusal is recorded without the token, with its prefix when the token is known.</summary>
    public async Task<ApiTokenAuthResult> AuthenticateAsync(string? bearer, CancellationToken ct)
    {
        if (!ApiTokenRules.LooksValid(bearer))
        {
            return await DenyAsync(null, ApiTokenAuthFailure.Malformed, ct);
        }

        var hash = ApiTokenRules.Hash(bearer!);
        ApiToken? token;
        using (scope.CrossTenant())
        {
            token = await db.ApiTokens.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(t => t.TokenHash == hash, ct);
        }

        if (token is null)
        {
            return await DenyAsync(null, ApiTokenAuthFailure.Unknown, ct);
        }

        var now = clock.UtcNow;
        ApiTokenAuthFailure? failure = token.RevokedAt is not null ? ApiTokenAuthFailure.Revoked
            : token.ExpiresAt <= now ? ApiTokenAuthFailure.Expired
            : null;
        if (failure is { } f)
        {
            return await DenyAsync(token, f, ct);
        }

        return new ApiTokenAuthResult(new ApiTokenIdentity(token.Id, token.TenantId, token.UserId, token.Scope, token.Prefix), null);
    }

    /// <summary>
    /// Records one admitted use (every one, PSCP-087 AC) in the token's organisation, which the request has entered.
    /// </summary>
    public async Task RecordUseAsync(ApiTokenIdentity identity, string method, string route, CancellationToken ct)
    {
        var now = clock.UtcNow;
        audit.Add("api_token.used", identity.TenantId, objectType: "api_token", objectId: identity.TokenId.ToString(),
            details: new { prefix = identity.Prefix, method, route });
        await db.SaveChangesAsync(ct);
        // A plain UPDATE: a lost stamp is harmless, the audit row above is the record.
        await db.ApiTokens.Where(t => t.Id == identity.TokenId && (t.LastUsedAt == null || t.LastUsedAt < now - TouchInterval))
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.LastUsedAt, now), ct);
    }

    private async Task<ApiTokenAuthResult> DenyAsync(ApiToken? token, ApiTokenAuthFailure failure, CancellationToken ct)
    {
        if (token is null)
        {
            await audit.AppendAsync("api_token.denied", null, AuditOutcome.Denied,
                details: new { reason = Persistence.Configurations.SnakeEnumPublic.ToWire(failure) }, ct: ct);
        }
        else
        {
            // The token's organisation is known, so its administrators see the refusal; the row is written in that scope.
            scope.Enter(token.TenantId);
            await audit.AppendAsync("api_token.denied", token.TenantId, AuditOutcome.Denied, objectType: "api_token", objectId: token.Id.ToString(),
                details: new { reason = Persistence.Configurations.SnakeEnumPublic.ToWire(failure), prefix = token.Prefix }, ct: ct);
        }

        return new ApiTokenAuthResult(null, failure);
    }

    private static ApiTokenView ToView(ApiToken t, string? owner, DateTimeOffset now) =>
        new(t.Id, t.UserId, owner, t.Name, t.Prefix, t.Scope, t.CreatedAt, t.ExpiresAt, t.LastUsedAt, t.RevokedAt, t.RevokedReason, t.IsActive(now));

    private static ApiTokenResult<T> Fail<T>(ApiTokenError error) => new(default, error);
}
