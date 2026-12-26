// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Domain.Platform;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Platform;
using Microsoft.AspNetCore.Authentication;

namespace Aftory.Api.Endpoints;

/// <summary>Current user, tenant members and invitations (FR-001–003, docs/07 §1).</summary>
internal static class MembershipEndpoints
{
    /// <summary>SignedInWith: "provider", "password" (an account in Aftory, PSCP-155) or "domain" (PSCP-156), so the page can offer to
    /// change the password or to link the domain. DomainAccount: the domain account an account in Aftory is linked to.</summary>
    public sealed record UserDto(Guid Id, string? DisplayName, string? Email, string SignedInWith, string? DomainAccount);

    public sealed record LimitProductDto(Guid Id, string Name);

    /// <summary>Products: the only ones the member may see (PSCP-149); null: all of them.</summary>
    public sealed record MembershipDto(Guid TenantId, string Slug, string Name, IReadOnlyList<string> Roles, IReadOnlyList<LimitProductDto>? Products);

    public sealed record MeDto(UserDto User, IReadOnlyList<MembershipDto> Memberships);

    public sealed record MemberDto(Guid UserId, string? DisplayName, string? Email, IReadOnlyList<string> Roles, string Status,
        DateTimeOffset JoinedAt, DateTimeOffset? RevokedAt, string Source, string SignsInWith, DateTimeOffset? LockedUntil, string? Login, IReadOnlyList<Guid>? ProductIds);

    public sealed record MemberPage(IReadOnlyList<MemberDto> Items);

    public sealed record RolesInput(IReadOnlyList<string>? Roles);

    /// <summary>ProductIds: null lifts the limit; an empty list is refused, because it could mean either.</summary>
    public sealed record ProductsInput(IReadOnlyList<Guid>? ProductIds);

    /// <summary>Login: left out, the e-mail address is the login. Language: of the e-mail, "pl" or "en".</summary>
    public sealed record InvitationInput(string? FirstName, string? LastName, string? Email, string? Login, IReadOnlyList<string>? Roles, string? Note, int? ExpiresInDays, string? Language,
        IReadOnlyList<Guid>? ProductIds);

    public sealed record LinkInput(string? Language);

    public sealed record InvitedPersonDto(string FirstName, string LastName, string Email, string Login);

    /// <summary>What became of the e-mail with the link: sent (taken by the mail server), failed or off, and why.</summary>
    public sealed record MailDto(string Status, string? Address, string? Reason);

    public sealed record IssuedInvitationDto(Guid Id, string Token, InvitedPersonDto? Person, IReadOnlyList<string> Roles, DateTimeOffset ExpiresAt, bool HasAccount, MailDto Mail,
        IReadOnlyList<Guid>? ProductIds);

    public sealed record InvitationDto(Guid Id, InvitedPersonDto? Person, IReadOnlyList<string> Roles, string? Note, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, bool Expired,
        IReadOnlyList<Guid>? ProductIds);

    public sealed record OpenInvitationDto(string Organisation, InvitedPersonDto? Person, bool HasAccount);

    public sealed record InvitationPage(IReadOnlyList<InvitationDto> Items);

    public sealed record AcceptInput(string? Token);

    private static string SignsInWith(string issuer) => issuer switch
    {
        LocalAccount.Issuer => "password",
        LocalAccount.DomainIssuer => "domain",
        _ => "provider",
    };

    public static IEndpointRouteBuilder MapMembershipEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/me", async (HttpContext http, IdentityService identity, CancellationToken ct) =>
            {
                var userId = http.User.UserId()!.Value;
                var user = await identity.FindUserAsync(userId, ct);
                if (user is null)
                {
                    await http.SignOutAsync(AuthenticationSetup.CookieScheme);
                    return Results.Unauthorized();
                }

                var memberships = await identity.ActiveMembershipsAsync(userId, ct);
                var names = await identity.LimitNamesAsync(memberships, ct);
                return TypedResults.Ok(new MeDto(new UserDto(user.Id, user.DisplayName, user.Email,
                        SignsInWith(user.Issuer), user.Issuer == LocalAccount.DomainIssuer ? await identity.DomainAccountAsync(userId, ct) : null),
                    [.. memberships.Select(m => ToDto(m, names))]));
            })
            .WithName("GetMe").WithTags("Identity").RequireAuthorization();

        app.MapPost("/api/v1/invitations/accept", async (AcceptInput input, HttpContext http, IdentityService identity, AuditLog audit, CancellationToken ct) =>
            {
                var result = await identity.AcceptInvitationAsync(http.User.UserId()!.Value, input.Token ?? "", ct);
                if (!result.Ok)
                {
                    // Repeated failures from one user can mean token guessing; the token itself is never logged.
                    await audit.AppendAsync("invitation.rejected", null, AuditOutcome.Denied, details: new { reason = result.Error.ToString() }, ct: ct);
                }

                return result.Error switch
                {
                    IdentityError.None => TypedResults.Ok(ToDto(result.Value!, await identity.LimitNamesAsync([result.Value!], ct))),
                    IdentityError.AlreadyMember => Problems.Conflict("You are already a member of this organisation."),
                    _ => Problems.BadRequest("The invitation is invalid, already used or expired."),
                };
            })
            .WithName("AcceptInvitation").WithTags("Identity").RequireAuthorization();

        app.MapGet("/api/v1/tenant/members", async (IdentityService identity, CancellationToken ct) =>
                TypedResults.Ok(new MemberPage((await identity.MembersAsync(ct)).Select(ToDto).ToList())))
            .WithName("ListMembers").WithTags("Identity").RequireTenant(Role.Administrator, Role.SecurityManager);

        app.MapPut("/api/v1/tenant/members/{userId:guid}/roles", async (Guid userId, RolesInput input, MemberContext member, IdentityService identity, CancellationToken ct) =>
            {
                if (!Roles.TryParse(input.Roles, out var roles))
                {
                    return Problems.Validation("roles", "Give at least one of: administrator, security-manager, operator, viewer.");
                }

                return ToResponse(await identity.ChangeRolesAsync(member.TenantId, member.UserId, userId, roles, ct));
            })
            .WithName("ChangeMemberRoles").WithTags("Identity").RequireTenant(Role.Administrator);

        app.MapPut("/api/v1/tenant/members/{userId:guid}/products", async (Guid userId, ProductsInput input, MemberContext member, IdentityService identity, CancellationToken ct) =>
                ToResponse(await identity.ChangeProductsAsync(member.TenantId, member.UserId, userId, input.ProductIds, ct)))
            .WithName("ChangeMemberProducts").WithTags("Identity").RequireTenant(Role.Administrator);

        app.MapPost("/api/v1/tenant/members/{userId:guid}/revoke", async (Guid userId, MemberContext member, IdentityService identity, CancellationToken ct) =>
                ToResponse(await identity.RevokeAsync(member.TenantId, member.UserId, userId, ct)))
            .WithName("RevokeMembership").WithTags("Identity").RequireTenant(Role.Administrator);

        app.MapGet("/api/v1/tenant/invitations", async (IdentityService identity, CancellationToken ct) =>
                TypedResults.Ok(new InvitationPage((await identity.PendingInvitationsAsync(ct))
                    .Select(i => new InvitationDto(i.Id, ToDto(i.Person), Roles.Names(i.Roles), i.Note, i.CreatedAt, i.ExpiresAt, i.Expired, i.Products)).ToList())))
            .WithName("ListInvitations").WithTags("Identity").RequireTenant(Role.Administrator, Role.SecurityManager);

        app.MapPost("/api/v1/tenant/invitations", async (InvitationInput input, MemberContext member, IdentityService identity, AccountMail mail, CancellationToken ct) =>
            {
                var (person, wrong) = InvitedPerson.From(input.FirstName, input.LastName, input.Email, input.Login);
                if (person is null)
                {
                    return Problems.Validation(wrong!, wrong switch
                    {
                        "email" => "An e-mail address.",
                        "login" => "An e-mail address, or 2 to 64 letters without accents, digits, dots, hyphens and underscores, starting with a letter or digit.",
                        _ => $"Between 1 and {InvitedPerson.MaxNameLength} characters.",
                    });
                }

                if (!Roles.TryParse(input.Roles, out var roles))
                {
                    return Problems.Validation("roles", "Give at least one of: administrator, security-manager, operator, viewer.");
                }

                if (input.ExpiresInDays is < 1 or > 30)
                {
                    return Problems.Validation("expiresInDays", "Between 1 and 30 days.");
                }

                if (input.Note is { Length: > 200 })
                {
                    return Problems.Validation("note", "At most 200 characters.");
                }

                var lifetime = input.ExpiresInDays is { } days ? TimeSpan.FromDays(days) : (TimeSpan?)null;
                var result = await identity.InviteAsync(member.TenantId, member.UserId, person, roles, input.Note, lifetime, ct, input.ProductIds);
                return result.Ok
                    ? TypedResults.Created($"/api/v1/tenant/invitations/{result.Value!.Id}", await IssuedAsync(result.Value, member, input.Language, identity, mail, ct))
                    : ToProblem(result.Error);
            })
            .WithName("CreateInvitation").WithTags("Identity").RequireTenant(Role.Administrator);

        app.MapPost("/api/v1/tenant/invitations/{invitationId:guid}/renew", async (Guid invitationId, LinkInput input, MemberContext member, IdentityService identity, AccountMail mail,
                CancellationToken ct) =>
            {
                var result = await identity.RenewInvitationAsync(member.TenantId, invitationId, ct);
                return result.Ok ? TypedResults.Ok(await IssuedAsync(result.Value!, member, input.Language, identity, mail, ct)) : ToProblem(result.Error);
            })
            .WithName("RenewInvitation").WithTags("Identity").RequireTenant(Role.Administrator);

        app.MapDelete("/api/v1/tenant/invitations/{invitationId:guid}", async (Guid invitationId, MemberContext member, IdentityService identity, CancellationToken ct) =>
                await identity.WithdrawInvitationAsync(member.TenantId, invitationId, ct) ? Results.NoContent() : Problems.NotFound())
            .WithName("WithdrawInvitation").WithTags("Identity").RequireTenant(Role.Administrator);

        return app;
    }

    /// <summary>The token is returned once and never stored in clear; the e-mail with it goes out in the same request.</summary>
    private static async Task<IssuedInvitationDto> IssuedAsync(IssuedInvitation issued, MemberContext member, string? language, IdentityService identity, AccountMail mail, CancellationToken ct)
    {
        var inviter = await identity.FindUserAsync(member.UserId, ct);
        var sent = await mail.InviteAsync(issued, inviter?.DisplayName, language, ct);
        return new(issued.Id, issued.Token, ToDto(issued.Person), Roles.Names(issued.Roles), issued.ExpiresAt, issued.HasAccount, ToDto(sent), issued.Products);
    }

    private static IResult ToProblem(IdentityError error) => error switch
    {
        IdentityError.LoginTaken => Problems.Conflict("login_taken", "A member of this organisation already uses this login."),
        IdentityError.AlreadyInvited => Problems.Conflict("already_invited", "An invitation with this login is already waiting."),
        IdentityError.NotFound => Problems.NotFound(),
        IdentityError.InvalidProducts => InvalidProducts(),
        _ => Problems.BadRequest("The request is invalid."),
    };

    private static IResult InvalidProducts() => Problems.Validation("productIds",
        $"Between 1 and {ProductLimits.MaxProducts} products of this organisation, or null for all of them. An administrator always sees all products.");

    internal static MailDto ToDto(AccountMailResult r) => new(r.Status, r.Address, r.Reason);

    internal static InvitedPersonDto? ToDto(InvitedPerson? p) => p is null ? null : new(p.FirstName, p.LastName, p.Email, p.Login);

    private static IResult ToResponse(Result<MemberView> result) => result.Error switch
    {
        IdentityError.None => TypedResults.Ok(ToDto(result.Value!)),
        IdentityError.NotFound => Problems.NotFound(),
        IdentityError.InvalidProducts => InvalidProducts(),
        IdentityError.LastAdministrator => Problems.Conflict("An organisation must keep at least one active administrator."),
        IdentityError.ManagedByIdpMapping => Problems.Conflict("This member's roles and products come from the IdP group mapping; change the groups or the mapping."),
        _ => Problems.BadRequest("The request is invalid."),
    };

    private static MemberDto ToDto(MemberView m) =>
        new(m.UserId, m.DisplayName, m.Email, Roles.Names(m.Roles), m.Status == MembershipStatus.Active ? "active" : "revoked", m.CreatedAt, m.RevokedAt,
            m.Source == MembershipSource.IdpMapping ? "idp-mapping" : "invitation", SignsInWith(m.Issuer),
            m.LockedUntil > DateTimeOffset.UtcNow ? m.LockedUntil : null, m.Login, m.Products);

    private static MembershipDto ToDto(MembershipView m, IReadOnlyDictionary<Guid, string> names) => new(m.TenantId, m.TenantSlug, m.TenantName, Roles.Names(m.Roles),
        m.Products?.Where(names.ContainsKey).Select(p => new LimitProductDto(p, names[p])).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList());
}
