// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Claims;
using System.Text.Encodings.Web;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Domain.Platform;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Platform;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Aftory.Api.Auth;

/// <summary>
/// Personal API tokens (PSCP-087, docs/56) as an authentication scheme: a request with <c>Authorization: Bearer aft_pat_…</c>
/// is the token's owner, for reading only, in the token's organisation only. Source credentials (<c>aft_src_</c>) never
/// reach this scheme and a personal token never reaches the integration routes, which check their own bearer.
/// </summary>
internal sealed class ApiTokenAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string TokenIdClaim = "aftory:api_token";
    public const string TenantClaim = "aftory:api_token_tenant";
    public const string ScopeClaim = "aftory:api_token_scope";
    public const string PrefixClaim = "aftory:api_token_prefix";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.Ordinal))
        {
            return AuthenticateResult.NoResult();
        }

        var result = await Context.RequestServices.GetRequiredService<ApiTokenService>().AuthenticateAsync(header["Bearer ".Length..].Trim(),
            Context.RequestAborted);
        if (result.Identity is not { } token)
        {
            return AuthenticateResult.Fail("Invalid, expired or revoked API token.");
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, token.UserId.ToString()),
            new(TokenIdClaim, token.TokenId.ToString()),
            new(TenantClaim, token.TenantId.ToString()),
            new(ScopeClaim, token.Scope),
            new(PrefixClaim, token.Prefix),
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name, ClaimTypes.Name, ClaimTypes.Role));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = "Bearer";
        return Task.CompletedTask;
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }
}

internal static class ApiTokenPrincipal
{
    /// <summary>The token a request was authenticated with, or null for a browser session.</summary>
    public static ApiTokenIdentity? ApiToken(this ClaimsPrincipal principal) =>
        principal.Identity is { IsAuthenticated: true, AuthenticationType: AuthenticationSetup.ApiTokenScheme }
        && Guid.TryParse(principal.FindFirstValue(ApiTokenAuthenticationHandler.TokenIdClaim), out var id)
        && Guid.TryParse(principal.FindFirstValue(ApiTokenAuthenticationHandler.TenantClaim), out var tenant)
        && principal.UserId() is { } user
            ? new ApiTokenIdentity(id, tenant, user, principal.FindFirstValue(ApiTokenAuthenticationHandler.ScopeClaim) ?? "",
                principal.FindFirstValue(ApiTokenAuthenticationHandler.PrefixClaim) ?? "")
            : null;
}

/// <summary>Marks a route a personal API token may never reach, although it reads: managing tokens needs a person.</summary>
public sealed record SessionRequiredMetadata;

/// <summary>Marks the one route of a token for an AI assistant (PSCP-168, docs/111). It answers nobody else, neither a session nor a token for scripts.</summary>
public sealed record AssistantRouteMetadata;

/// <summary>
/// The read-only rule (PSCP-087): a token reaches only organisation routes that read (GET), and none marked
/// <see cref="SessionRequiredMetadata"/>. A token for an AI assistant (PSCP-168) reaches only the route with
/// <see cref="AssistantRouteMetadata"/>, whose questions are all reads. Everything else answers 403 before the endpoint runs, recorded in the audit.
/// </summary>
internal sealed class ApiTokenGuardMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.User.ApiToken() is { } token && RequiresSignIn(context) && !Admits(context, token.Scope))
        {
            context.RequestServices.GetRequiredService<TenantScope>().Enter(token.TenantId);
            await context.RequestServices.GetRequiredService<AuditLog>().AppendAsync("access.denied", token.TenantId, AuditOutcome.Denied,
                objectType: "api_token", objectId: token.TokenId.ToString(),
                details: new { reason = token.Scope == ApiTokenRules.AssistantScope ? "api_token_assistant_only" : "api_token_read_only", method = context.Request.Method, route = RouteOf(context), prefix = token.Prefix },
                ct: context.RequestAborted);
            await Problems.Forbidden(token.Scope == ApiTokenRules.AssistantScope
                ? "This key only answers the questions of an AI assistant."
                : "An API token can only read organisation data. Sign in to change anything or to manage tokens.").ExecuteAsync(context);
            return;
        }

        await next(context);
    }

    /// <summary>
    /// Routes open to anyone stay open, and integration routes check their own bearer (401 for a personal token); the
    /// rule is about routes for signed-in people.
    /// </summary>
    private static bool RequiresSignIn(HttpContext context) =>
        context.GetEndpoint()?.Metadata.GetOrderedMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>().Count > 0
        && context.GetEndpoint()?.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>() is null;

    internal static bool Admits(HttpContext context, string scope)
    {
        var endpoint = context.GetEndpoint();
        return endpoint is not null && (scope == ApiTokenRules.AssistantScope
            ? endpoint.Metadata.GetMetadata<AssistantRouteMetadata>() is not null
            : ApiTokenScopes.Reachable(context.Request.Method.ToUpperInvariant(), endpoint));
    }

    internal static string RouteOf(HttpContext context) =>
        (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? context.Request.Path.Value ?? "?";
}

internal static class ApiTokenScopes
{
    /// <summary>For the route review: whether a token can reach a route at all (the role check still applies).</summary>
    public static bool Reachable(string method, Endpoint endpoint) =>
        method is "GET" or "HEAD"
        && endpoint.Metadata.GetMetadata<TenantRolesMetadata>() is not null
        && endpoint.Metadata.GetMetadata<SessionRequiredMetadata>() is null;
}
