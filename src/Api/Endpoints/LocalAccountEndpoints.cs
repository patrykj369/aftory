// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net;
using System.Threading.RateLimiting;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication;

namespace Aftory.Api.Endpoints;

/// <summary>
/// Limits password attempts per client address in this process. The lock on the account itself is in the database; this one
/// stops an address that tries many logins, and bounds the work that hashing makes.
/// </summary>
internal sealed class PasswordAttemptLimiter(LocalAccountOptions options) : IDisposable
{
    private readonly PartitionedRateLimiter<string> _attempts = PartitionedRateLimiter.Create<string, string>(key =>
        RateLimitPartition.GetSlidingWindowLimiter(key, _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = options.AttemptsPerAddressPerMinute,
            Window = TimeSpan.FromMinutes(1),
            SegmentsPerWindow = 6,
            QueueLimit = 0,
            AutoReplenishment = true,
        }));

    public bool Admits(IPAddress? address)
    {
        using var lease = _attempts.AttemptAcquire(PublicFormLimiter.Key(address));
        return lease.IsAcquired;
    }

    public void Dispose() => _attempts.Dispose();
}

/// <summary>Signing in with an account kept in Aftory (PSCP-155, docs/105). Off when the instance leaves sign-in to an identity provider.</summary>
internal static class LocalAccountEndpoints
{
    /// <summary>Which ways to sign in the page offers. Says nothing about people.</summary>
    public sealed record SignInMethodsDto(bool Provider, bool Password, bool Domain, int PasswordMinLength);

    public sealed record SignInInput(string? Login, string? Password, string? PasswordAsTyped);

    public sealed record LinkDomainInput(string? CurrentPassword, string? Login, string? Password);

    /// <summary>DisplayName and Login (an e-mail address) count only when the invitation names nobody.</summary>
    public sealed record RegisterInput(string? Token, string? DisplayName, string? Login, string? Password);

    public sealed record ChangePasswordInput(string? CurrentPassword, string? NewPassword);

    public sealed record ResetPasswordInput(string? Token, string? NewPassword);

    public sealed record PasswordLinkDto(Guid UserId, string Token, DateTimeOffset ExpiresAt, MembershipEndpoints.MailDto Mail);

    public sealed record InvitationTokenInput(string? Token);

    public static IEndpointRouteBuilder MapLocalAccountEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/auth/methods", (OidcSettings oidc, LocalAccountOptions local, DomainOptions domain) =>
                TypedResults.Ok(new SignInMethodsDto(oidc.IsConfigured, local.Enabled, domain.Enabled, PasswordRules.MinLength)))
            .WithName("ListSignInMethods").WithTags("Auth").AllowAnonymous();

        app.MapPost("/api/v1/auth/password/sign-in", async (SignInInput input, HttpContext http, LocalAccountService accounts, CancellationToken ct) =>
            {
                var signIn = await accounts.SignInAsync(input.Login, input.Password, input.PasswordAsTyped, ct);
                if (signIn.Error == LocalAccountError.WrongPassword)
                {
                    // One answer for a wrong password, an unknown login and a locked account.
                    return TypedResults.Problem(statusCode: 401, title: "Sign-in failed", detail: "The login or password is wrong, or the account is locked for a while.");
                }

                return await StartedAsync(http, signIn);
            })
            .WithName("SignInWithPassword").WithTags("Auth").AllowAnonymous().LimitPasswordAttempts();

        app.MapPost("/api/v1/auth/invitation", async (InvitationTokenInput input, IdentityService identity, LocalAccountOptions local, CancellationToken ct) =>
                // Whoever holds the link sees who it is for; without a valid one there is nothing to see.
                await identity.OpenInvitationAsync(input.Token, ct) is { } open
                    ? TypedResults.Ok(new MembershipEndpoints.OpenInvitationDto(open.Organisation, MembershipEndpoints.ToDto(open.Person), open.HasAccount && local.Enabled))
                    : ToProblem(LocalAccountError.InvalidInvitation))
            .WithName("OpenInvitation").WithTags("Auth").AllowAnonymous().LimitPasswordAttempts();

        app.MapPost("/api/v1/auth/password/register", async (RegisterInput input, HttpContext http, LocalAccountService accounts, CancellationToken ct) =>
                await StartedAsync(http, await accounts.RegisterAsync(input.Token, input.DisplayName, input.Login, input.Password, ct)))
            .WithName("RegisterWithInvitation").WithTags("Auth").AllowAnonymous().LimitPasswordAttempts();

        app.MapPost("/api/v1/auth/password/reset", async (ResetPasswordInput input, HttpContext http, LocalAccountService accounts, CancellationToken ct) =>
                await StartedAsync(http, await accounts.ResetPasswordAsync(input.Token, input.NewPassword, ct)))
            .WithName("ResetPassword").WithTags("Auth").AllowAnonymous().LimitPasswordAttempts();

        app.MapPost("/api/v1/me/password", async (ChangePasswordInput input, HttpContext http, LocalAccountService accounts, CancellationToken ct) =>
                await StartedAsync(http, await accounts.ChangePasswordAsync(http.User.UserId()!.Value, input.CurrentPassword, input.NewPassword, ct)))
            .WithName("ChangePassword").WithTags("Identity").RequireAuthorization().LimitPasswordAttempts();

        app.MapPost("/api/v1/me/domain", async (LinkDomainInput input, HttpContext http, LocalAccountService accounts, CancellationToken ct) =>
                await StartedAsync(http, await accounts.LinkDomainAsync(http.User.UserId()!.Value, input.CurrentPassword, input.Login, input.Password, ct)))
            .WithName("LinkDomainAccount").WithTags("Identity").RequireAuthorization().LimitPasswordAttempts();

        app.MapPost("/api/v1/tenant/members/{userId:guid}/password-link", async (Guid userId, MembershipEndpoints.LinkInput? input, MemberContext member, LocalAccountService accounts, AccountMail mail,
                CancellationToken ct) =>
            {
                var result = await accounts.IssueResetAsync(member.TenantId, userId, ct);
                return result.Ok
                    ? TypedResults.Ok(new PasswordLinkDto(result.Value!.UserId, result.Value.Token, result.Value.ExpiresAt,
                        MembershipEndpoints.ToDto(await mail.PasswordLinkAsync(member.TenantId, result.Value, input?.Language, ct))))
                    : ToProblem(result.Error);
            })
            .WithName("IssuePasswordLink").WithTags("Identity").RequireTenant(Role.Administrator);

        return app;
    }

    private static async Task<IResult> StartedAsync(HttpContext http, LocalResult<LocalSignIn> result)
    {
        if (!result.Ok)
        {
            return ToProblem(result.Error);
        }

        await StartSessionAsync(http, result.Value!);
        return Results.NoContent();
    }

    private static Task StartSessionAsync(HttpContext http, LocalSignIn signIn)
    {
        var properties = new AuthenticationProperties();
        AuthenticationSetup.InitialiseSession(properties);
        return http.SignInAsync(AuthenticationSetup.CookieScheme, AuthenticationSetup.CreatePrincipal(signIn.UserId, signIn.DisplayName, signIn.Stamp), properties);
    }

    private static IResult ToProblem(LocalAccountError error) => error switch
    {
        LocalAccountError.InvalidLogin => Problems.Validation("login", "Give an e-mail address."),
        LocalAccountError.InvalidName => Problems.Validation("displayName", "Between 1 and 200 characters."),
        LocalAccountError.PasswordTooShort => Problems.Validation("password", string.Create(CultureInfo.InvariantCulture, $"At least {PasswordRules.MinLength} characters.")),
        LocalAccountError.PasswordTooLong => Problems.Validation("password", string.Create(CultureInfo.InvariantCulture, $"At most {PasswordRules.MaxLength} characters.")),
        LocalAccountError.PasswordGuessable => Problems.Validation("password", "Too easy to guess: a common word, a row of keys, or your own name or address."),
        LocalAccountError.InvalidInvitation => Problems.BadRequest("The invitation is invalid, already used or expired."),
        LocalAccountError.InvalidLink => Problems.BadRequest("The link is invalid, already used or expired."),
        LocalAccountError.LoginTaken => Problems.Conflict("login_taken", "There is already an account with this login. Sign in to accept the invitation."),
        LocalAccountError.WrongPassword => Problems.Conflict("wrong_password", "The current password is wrong, or the account is locked for a while."),
        LocalAccountError.OtherOrganisation => Problems.Conflict("other_organisation", "This person also belongs to another organisation, so only whoever runs the server can issue the link."),
        LocalAccountError.DomainRefused => Problems.Conflict("domain_refused", "The domain does not accept this login and password, or it was tried too often lately."),
        LocalAccountError.DomainAccountTaken => Problems.Conflict("domain_taken", "Another account in Aftory already uses this domain account."),
        LocalAccountError.DomainUnavailable => TypedResults.Problem(statusCode: 503, title: "Domain unavailable", detail: "No domain controller answered. The password was not checked."),
        LocalAccountError.Disabled => Problems.Conflict("disabled", "This installation signs people in through an identity provider only."),
        _ => Problems.NotFound(),
    };

    private static RouteHandlerBuilder LimitPasswordAttempts(this RouteHandlerBuilder route) => route.AddEndpointFilter(async (ctx, next) =>
    {
        var http = ctx.HttpContext;
        if (http.RequestServices.GetRequiredService<PasswordAttemptLimiter>().Admits(http.Connection.RemoteIpAddress))
        {
            return await next(ctx);
        }

        http.Response.Headers.RetryAfter = "60";
        return TypedResults.Problem(statusCode: 429, title: "Too many attempts", detail: "Wait a minute and try again.");
    });
}
