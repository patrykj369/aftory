// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Claims;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Aftory.Api.Auth;

/// <summary>Settings under "Authentication:Oidc". Secrets come from the environment, never appsettings.</summary>
internal sealed class OidcSettings
{
    public string? Authority { get; set; }
    /// <summary>Optional back-channel metadata URL when the API reaches the provider under another host name (Compose).</summary>
    public string? MetadataAddress { get; set; }
    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }
    public bool RequireHttpsMetadata { get; set; } = true;

    /// <summary>
    /// ID token claim holding the user's groups, for organisations that map IdP groups to roles (PSCP-080, docs/17 §2b).
    /// Keycloak and Entra ID use "groups"; the provider must be set to put it in the ID token.
    /// </summary>
    public string GroupsClaim { get; set; } = "groups";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(Authority) && !string.IsNullOrWhiteSpace(ClientId);
}

/// <summary>
/// Backend-for-frontend authentication (docs/06 §1, FR-002): the browser holds only an opaque,
/// HttpOnly session cookie; OIDC tokens never reach JavaScript and are not stored. The local
/// user is keyed by issuer + subject. Tenant access is not in the cookie at all: it is read from
/// the membership table on every request, so revocation needs no session expiry.
/// </summary>
internal static class AuthenticationSetup
{
    public const string CookieScheme = "aftory";

    /// <summary>Personal API tokens (PSCP-087): <c>Authorization: Bearer aft_pat_…</c>.</summary>
    public const string ApiTokenScheme = "aftory-token";

    /// <summary>Picks the token scheme for a personal token and the session cookie otherwise.</summary>
    private const string SelectorScheme = "aftory-select";
    public const string SessionCookieName = "__Host-aftory";
    public const string CsrfItem = "aftory.csrf";

    /// <summary>Only in sessions of a local account (PSCP-155): the account's stamp, which a new password changes.</summary>
    public const string StampClaim = "aftory.stamp";
    public const string CsrfHeaderName = "X-CSRF-TOKEN";
    public const string CallbackPath = "/api/v1/auth/callback";
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromHours(8);
    public static readonly TimeSpan AbsoluteTimeout = TimeSpan.FromHours(12);

    public static IServiceCollection AddAftoryAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var oidc = configuration.GetSection("Authentication:Oidc").Get<OidcSettings>() ?? new OidcSettings();
        services.AddSingleton(oidc);

        // Session cookies are encrypted with data-protection keys kept in PostgreSQL (registered with the infrastructure,
        // AddAftoryInfrastructure). For a pilot, keys must additionally be encrypted at rest (docs/16 §7).

        var auth = services.AddAuthentication(options =>
        {
            options.DefaultScheme = SelectorScheme;
            options.DefaultChallengeScheme = SelectorScheme;
            options.DefaultSignInScheme = CookieScheme;
            options.DefaultSignOutScheme = CookieScheme;
        });

        // Only a bearer value that is meant to be a personal token goes to the token scheme. Any other bearer (a source
        // credential) stays with the cookie scheme and so authenticates no one on a user route.
        auth.AddPolicyScheme(SelectorScheme, null, options => options.ForwardDefaultSelector = ctx =>
        {
            var header = ctx.Request.Headers.Authorization.ToString();
            return header.StartsWith("Bearer ", StringComparison.Ordinal) && ApiTokenRules.IsPersonalToken(header["Bearer ".Length..].Trim())
                ? ApiTokenScheme
                : CookieScheme;
        });
        auth.AddScheme<AuthenticationSchemeOptions, ApiTokenAuthenticationHandler>(ApiTokenScheme, null);

        auth.AddCookie(CookieScheme, options =>
        {
            options.Cookie.Name = SessionCookieName;
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.Path = "/";
            options.ExpireTimeSpan = IdleTimeout;
            options.SlidingExpiration = true;
            options.Events = new CookieAuthenticationEvents
            {
                // An API never redirects to a login page; the SPA decides what to show.
                OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; },
                OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; },
                OnValidatePrincipal = async ctx =>
                {
                    // Sliding expiry must not keep a session alive forever.
                    if (ctx.Properties.IssuedUtc is { } issued && DateTimeOffset.UtcNow - issued > AbsoluteTimeout)
                    {
                        ctx.RejectPrincipal();
                        return;
                    }

                    // A new password ends the sessions that began with the old one.
                    if (ctx.Principal?.FindFirstValue(StampClaim) is { } stamp
                        && !(Guid.TryParse(stamp, out var value) && ctx.Principal.UserId() is { } userId
                            && await ctx.HttpContext.RequestServices.GetRequiredService<LocalAccountService>().SessionHoldsAsync(userId, value, ctx.HttpContext.RequestAborted)))
                    {
                        ctx.RejectPrincipal();
                    }
                },
            };
        });

        if (oidc.IsConfigured)
        {
            auth.AddOpenIdConnect(OpenIdConnectDefaults.AuthenticationScheme, options =>
            {
                options.SignInScheme = CookieScheme;
                options.Authority = oidc.Authority;
                if (!string.IsNullOrWhiteSpace(oidc.MetadataAddress))
                {
                    options.MetadataAddress = oidc.MetadataAddress;
                }

                options.RequireHttpsMetadata = oidc.RequireHttpsMetadata;
                options.ClientId = oidc.ClientId;
                options.ClientSecret = oidc.ClientSecret;
                options.ResponseType = OpenIdConnectResponseType.Code;
                options.ResponseMode = OpenIdConnectResponseMode.Query;
                options.UsePkce = true;
                options.CallbackPath = CallbackPath;
                options.SaveTokens = false;
                options.MapInboundClaims = false;
                options.GetClaimsFromUserInfoEndpoint = false;
                options.Scope.Clear();
                options.Scope.Add("openid");
                options.Scope.Add("profile");
                options.Scope.Add("email");
                options.NonceCookie.SecurePolicy = CookieSecurePolicy.Always;
                options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.Always;
                // Issuer, audience, signature, lifetime and nonce are validated by the handler (T-SEC-07).
                options.TokenValidationParameters.ValidateIssuer = true;
                options.TokenValidationParameters.ValidateAudience = true;
                options.Events = new OpenIdConnectEvents
                {
                    OnTokenValidated = ReplacePrincipalWithLocalUserAsync,
                    OnRemoteFailure = ctx =>
                    {
                        ctx.Response.Redirect("/?login=failed");
                        ctx.HandleResponse();
                        return Task.CompletedTask;
                    },
                };
            });
        }

        services.AddAuthorization();
        services.AddScoped<MemberContext>();
        services.AddScoped<SourceContext>();
        return services;
    }

    /// <summary>
    /// The session keeps only the local user id and a display name. Provider tokens and roles from the IdP are dropped:
    /// roles are per tenant and live in Aftory (docs/07 §1). Groups are handed to the identity service, which keeps them
    /// on the user and applies the organisations' group mappings (PSCP-080); they never enter the session.
    /// </summary>
    private static async Task ReplacePrincipalWithLocalUserAsync(TokenValidatedContext ctx)
    {
        var token = ctx.SecurityToken;
        var subject = token.Subject;
        if (string.IsNullOrEmpty(subject) || string.IsNullOrEmpty(token.Issuer))
        {
            ctx.Fail("The ID token has no subject or issuer.");
            return;
        }

        // MapInboundClaims is off, so the principal carries the ID token's claim names as issued.
        var claims = ctx.Principal;
        var email = claims?.FindFirstValue("email");
        var name = claims?.FindFirstValue("name") ?? claims?.FindFirstValue("preferred_username");

        var settings = ctx.HttpContext.RequestServices.GetRequiredService<OidcSettings>();
        var groups = GroupsFrom(claims, settings.GroupsClaim);

        var identity = ctx.HttpContext.RequestServices.GetRequiredService<IdentityService>();
        var user = await identity.SignInAsync(token.Issuer, subject, email, name, groups, ctx.HttpContext.RequestAborted);
        ctx.Principal = CreatePrincipal(user.Id, user.DisplayName ?? user.Email);
        InitialiseSession(ctx.Properties!);
    }

    /// <summary>
    /// Values of the groups claim. A JSON array in the token arrives as one claim per value (inbound mapping is off);
    /// null when the token has no such claim, which the mapping treats as no groups.
    /// </summary>
    internal static IReadOnlyList<string>? GroupsFrom(ClaimsPrincipal? principal, string claim)
    {
        if (principal is null || string.IsNullOrWhiteSpace(claim))
        {
            return null;
        }

        var values = principal.FindAll(claim).Select(c => c.Value).ToList();
        return values.Count == 0 ? null : values;
    }

    /// <summary>
    /// A new session gets its own CSRF secret, stored inside the encrypted session ticket. It is
    /// therefore bound to this login, not just to the user, and changes with every sign-in.
    /// </summary>
    public static void InitialiseSession(AuthenticationProperties properties)
    {
        properties.IssuedUtc ??= DateTimeOffset.UtcNow;
        properties.IsPersistent = false;
        properties.Items[CsrfItem] = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
    }

    public static ClaimsPrincipal CreatePrincipal(Guid userId, string? displayName, Guid? stamp = null)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId.ToString()) };
        if (!string.IsNullOrEmpty(displayName))
        {
            claims.Add(new Claim(ClaimTypes.Name, displayName));
        }

        if (stamp is { } value)
        {
            claims.Add(new Claim(StampClaim, value.ToString()));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, CookieScheme, ClaimTypes.Name, ClaimTypes.Role));
    }

    public static Guid? UserId(this ClaimsPrincipal principal) =>
        principal.Identity?.IsAuthenticated == true
        && Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

}
