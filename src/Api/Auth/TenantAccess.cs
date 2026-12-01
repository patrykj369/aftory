// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;
using Aftory.Api.Http;
using Aftory.Infrastructure.Identity;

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
        builder.AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            var failure = await EnterAsync(http, required);
            return failure ?? await next(ctx);
        });
        return builder;
    }

    private static async Task<IResult?> EnterAsync(HttpContext http, Role required)
    {
        if (http.User.UserId() is not { } userId)
        {
            return TypedResults.Unauthorized();
        }

        var identity = http.RequestServices.GetRequiredService<IdentityService>();
        var memberships = await identity.ActiveMembershipsAsync(userId, http.RequestAborted);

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

        if ((selected.Roles & required) == 0)
        {
            return Problems.Forbidden("Your role in this organisation does not allow this operation.");
        }

        http.RequestServices.GetRequiredService<TenantScope>().Enter(selected.TenantId);
        http.RequestServices.GetRequiredService<MemberContext>().Set(selected.TenantId, userId, selected.Roles);
        return null;
    }
}
