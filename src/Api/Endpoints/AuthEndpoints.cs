// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Api.Auth;
using Aftory.Api.Http;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;

namespace Aftory.Api.Endpoints;

internal static class AuthEndpoints
{
    public sealed record CsrfToken(string Token);

    public sealed record LogoutResult(string? EndSessionUrl);

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/auth/login", (string? returnUrl, OidcSettings oidc) =>
            {
                if (!oidc.IsConfigured)
                {
                    return TypedResults.Problem(statusCode: 503, title: "Login unavailable",
                        detail: "No OIDC provider is configured (Authentication__Oidc__Authority).");
                }

                var properties = new AuthenticationProperties { RedirectUri = SafeReturnUrl(returnUrl) };
                return Results.Challenge(properties, [OpenIdConnectDefaults.AuthenticationScheme]);
            })
            .WithName("Login").WithTags("Auth").AllowAnonymous();

        app.MapPost("/api/v1/auth/logout", async (HttpContext http, OidcSettings oidc, IOptionsMonitor<OpenIdConnectOptions> options) =>
            {
                // Someone who signed in with a password has no session at the identity provider to end.
                var local = http.User.HasClaim(c => c.Type == AuthenticationSetup.StampClaim);
                await http.SignOutAsync(AuthenticationSetup.CookieScheme);
                return TypedResults.Ok(new LogoutResult(local ? null : await EndSessionUrlAsync(http, oidc, options)));
            })
            .WithName("Logout").WithTags("Auth").AllowAnonymous();

        // The token belongs to this session, so the SPA fetches it again after every login.
        app.MapGet("/api/v1/auth/csrf", async (HttpContext http) =>
            {
                var session = await http.AuthenticateAsync(AuthenticationSetup.CookieScheme);
                return CsrfMiddleware.SessionToken(session.Properties) is { } token
                    ? Results.Ok(new CsrfToken(token))
                    : Results.Unauthorized();
            })
            .WithName("GetCsrfToken").WithTags("Auth").RequireAuthorization();

        return app;
    }

    /// <summary>Only local paths: an absolute or protocol-relative URL would be an open redirect.</summary>
    internal static string SafeReturnUrl(string? returnUrl) =>
        returnUrl is { Length: > 0 and <= 2000 } && returnUrl[0] == '/'
        && !returnUrl.StartsWith("//", StringComparison.Ordinal) && !returnUrl.StartsWith("/\\", StringComparison.Ordinal)
        && !returnUrl.Any(char.IsControl)
            ? returnUrl
            : "/";

    /// <summary>
    /// RP-initiated logout: without it the provider session would sign the user straight back in.
    /// Null when no provider is configured or it publishes no end-session endpoint.
    /// </summary>
    private static async Task<string?> EndSessionUrlAsync(HttpContext http, OidcSettings oidc, IOptionsMonitor<OpenIdConnectOptions> options)
    {
        if (!oidc.IsConfigured)
        {
            return null;
        }

        var o = options.Get(OpenIdConnectDefaults.AuthenticationScheme);
        try
        {
            var configuration = await o.ConfigurationManager!.GetConfigurationAsync(http.RequestAborted);
            if (string.IsNullOrEmpty(configuration.EndSessionEndpoint))
            {
                return null;
            }

            var back = $"{http.Request.Scheme}://{http.Request.Host}/";
            return $"{configuration.EndSessionEndpoint}?client_id={Uri.EscapeDataString(o.ClientId!)}&post_logout_redirect_uri={Uri.EscapeDataString(back)}";
        }
        catch (InvalidOperationException)
        {
            return null; // Provider unreachable: the local session is gone anyway.
        }
    }
}
