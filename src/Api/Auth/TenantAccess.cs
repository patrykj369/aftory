// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Domain.Platform;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Npgsql;

namespace Aftory.Api.Auth;

/// <summary>
/// Resolves the tenant of a request from the caller's verified, active membership (FR-001,
/// T-SEC-01). The optional X-Aftory-Tenant header only selects among the caller's own tenants:
/// naming any other tenant answers 404, exactly like a tenant that does not exist. The check runs
/// on every request, so a revoked membership or a removed role takes effect immediately.
/// </summary>
internal static class TenantAccess
{
    public const string TenantHeader = "X-Aftory-Tenant";

    /// <summary>Requires a tenant membership holding at least one of <paramref name="anyOf"/>.</summary>
    public static TBuilder RequireTenant<TBuilder>(this TBuilder builder, params Role[] anyOf)
        where TBuilder : IEndpointConventionBuilder
    {
        var required = anyOf.Aggregate(Role.None, (acc, r) => acc | r);
        if (required == Role.None)
        {
            throw new ArgumentException("At least one role is required.", nameof(anyOf));
        }

        builder.RequireAuthorization();
        builder.WithMetadata(new TenantRolesMetadata(required));
        builder.AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            if (await EnterAsync(http, required) is { } failure)
            {
                return failure;
            }

            try
            {
                return await next(ctx);
            }
            catch (Exception e) when (http.RequestServices.GetRequiredService<MemberContext>().Products is not null && RefusedByProductPolicy(e))
            {
                // The last barrier held: something let a write through to the database that the member's products do not cover.
                http.RequestServices.GetRequiredService<AftoryDbContext>().ChangeTracker.Clear();
                await DeniedAsync(http, http.RequestServices.GetRequiredService<MemberContext>().TenantId, "outside_products", new { });
                return Problems.Forbidden(OutsideProducts);
            }
        });
        return builder;
    }

    /// <summary>
    /// Opens the route to members limited to chosen products (PSCP-149): everything it reads and writes goes through the
    /// limited queries. A route without it answers 403 to them, so a new route is closed until somebody thought about it.
    /// </summary>
    public static TBuilder WithinProducts<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder => builder.WithMetadata(new WithinProductsMetadata());

    private const string OutsideProducts = "Your access in this organisation is limited to chosen products, and this belongs to the whole organisation.";

    private static bool RefusedByProductPolicy(Exception e) =>
        (e as PostgresException ?? e.InnerException as PostgresException) is { SqlState: PostgresErrorCodes.InsufficientPrivilege } refused
        && refused.MessageText.Contains("row-level security", StringComparison.Ordinal);

    private static async Task<IResult?> EnterAsync(HttpContext http, Role required)
    {
        if (http.User.UserId() is not { } userId)
        {
            return TypedResults.Unauthorized();
        }

        var identity = http.RequestServices.GetRequiredService<IdentityService>();
        var memberships = await identity.ActiveMembershipsAsync(userId, http.RequestAborted);

        // A personal API token (PSCP-087) belongs to one organisation: it sees only that membership, whatever the header says.
        var token = http.User.ApiToken();
        if (token is not null)
        {
            memberships = [.. memberships.Where(m => m.TenantId == token.TenantId)];
        }

        MembershipView? selected;
        var header = http.Request.Headers[TenantHeader];
        if (header.Count > 0)
        {
            if (header.Count > 1 || !Guid.TryParse(header[0], out var requested))
            {
                return Problems.BadRequest($"{TenantHeader} must be a single tenant id.");
            }

            selected = memberships.FirstOrDefault(m => m.TenantId == requested);
            if (selected is null)
            {
                // Recorded without a tenant: the caller learns nothing, the platform log keeps the attempt.
                await DeniedAsync(http, null, "not_a_member", new { requestedTenant = requested });
                return Problems.NotFound();
            }
        }
        else if (memberships.Count == 1)
        {
            selected = memberships[0];
        }
        else if (memberships.Count == 0)
        {
            return Problems.Forbidden("You have no active membership in any organisation.");
        }
        else
        {
            return Problems.BadRequest($"You belong to several organisations; select one with {TenantHeader}.");
        }

        // A verified member from here on: the scope is the organisation, also for the record of a refusal below.
        http.RequestServices.GetRequiredService<TenantScope>().Enter(selected.TenantId);
        if ((selected.Roles & required) == 0)
        {
            await DeniedAsync(http, selected.TenantId, "missing_role", new { required = Roles.Names(required), held = Roles.Names(selected.Roles) });
            return Problems.Forbidden("Your role in this organisation does not allow this operation.");
        }

        if (selected.Products is not null && http.GetEndpoint()?.Metadata.GetMetadata<WithinProductsMetadata>() is null)
        {
            await DeniedAsync(http, selected.TenantId, "limited_to_products", new { });
            return Problems.Forbidden(OutsideProducts);
        }

        http.RequestServices.GetRequiredService<TenantScope>().LimitTo(selected.Products);
        http.RequestServices.GetRequiredService<MemberContext>().Set(selected.TenantId, userId, selected.Roles, selected.Products);
        if (token is not null)
        {
            await http.RequestServices.GetRequiredService<ApiTokenService>().RecordUseAsync(token, http.Request.Method,
                ApiTokenGuardMiddleware.RouteOf(http), http.RequestAborted);
        }

        return null;
    }

    private static Task DeniedAsync(HttpContext http, Guid? tenantId, string reason, object details) =>
        http.RequestServices.GetRequiredService<AuditLog>().AppendAsync("access.denied", tenantId, AuditOutcome.Denied,
            objectType: "endpoint", objectId: $"{http.Request.Method} {(http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "?"}",
            details: new { reason, details }, ct: http.RequestAborted);
}

/// <summary>
/// The roles an endpoint admits, kept as metadata so the route review (docs/47, PSCP-050) reads them from the running
/// application instead of from a list that could drift.
/// </summary>
public sealed record TenantRolesMetadata(Role Required);

/// <summary>The route admits members limited to chosen products (PSCP-149); part of the same route review.</summary>
public sealed record WithinProductsMetadata;
