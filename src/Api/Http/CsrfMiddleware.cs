// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using System.Text;
using Aftory.Api.Auth;
using Aftory.Domain.Platform;
using Aftory.Infrastructure.Platform;
using Microsoft.AspNetCore.Authentication;

namespace Aftory.Api.Http;

/// <summary>
/// CSRF protection for cookie sessions (T-SEC-07), synchronizer-token pattern. Each session ticket
/// holds a random secret (see <see cref="AuthenticationSetup.InitialiseSession"/>); the SPA reads
/// it from GET /api/v1/auth/csrf and sends it as X-CSRF-TOKEN on every state-changing request. A
/// cross-site page can make the browser send the cookie but cannot read the token. Requests
/// without a valid session are not cookie-authenticated, so they are left to authorization
/// (401). SameSite=Lax on the session cookie is a second layer, not the only one.
/// </summary>
internal sealed class CsrfMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method)
            && !HttpMethods.IsOptions(context.Request.Method) && !HttpMethods.IsTrace(context.Request.Method)
            && context.Request.Cookies.ContainsKey(AuthenticationSetup.SessionCookieName))
        {
            var session = await context.AuthenticateAsync(AuthenticationSetup.CookieScheme);
            if (session.Succeeded && !Matches(SessionToken(session.Properties), context.Request.Headers[AuthenticationSetup.CsrfHeaderName]))
            {
                await context.RequestServices.GetRequiredService<AuditLog>().AppendAsync("security.csrf_rejected", null, AuditOutcome.Denied,
                    details: new { method = context.Request.Method, path = context.Request.Path.Value }, ct: context.RequestAborted);
                await Problems.Forbidden("Missing or invalid CSRF token.").ExecuteAsync(context);
                return;
            }
        }

        await next(context);
    }

    public static string? SessionToken(AuthenticationProperties? properties) =>
        properties?.Items.TryGetValue(AuthenticationSetup.CsrfItem, out var token) == true ? token : null;

    private static bool Matches(string? expected, string? actual) =>
        expected is not null && actual is not null
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(actual));
}
