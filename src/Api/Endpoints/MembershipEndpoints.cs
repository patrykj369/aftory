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

    public sealed record MembershipDto(Guid TenantId, string Slug, string Name, IReadOnlyList<string> Roles);

    public sealed record MeDto(UserDto User, IReadOnlyList<MembershipDto> Memberships);

    public sealed record MemberDto(Guid UserId, string? DisplayName, string? Email, IReadOnlyList<string> Roles, string Status,
        DateTimeOffset JoinedAt, DateTimeOffset? RevokedAt, string Source, string SignsInWith, DateTimeOffset? LockedUntil);

    public sealed record MemberPage(IReadOnlyList<MemberDto> Items);

    public sealed record RolesInput(IReadOnlyList<string>? Roles);

    public sealed record InvitationInput(IReadOnlyList<string>? Roles, string? Note, int? ExpiresInDays);

    public sealed record IssuedInvitationDto(Guid Id, string Token, IReadOnlyList<string> Roles, DateTimeOffset ExpiresAt);

    public sealed record InvitationDto(Guid Id, IReadOnlyList<string> Roles, string? Note, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt);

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
                return TypedResults.Ok(new MeDto(new UserDto(user.Id, user.DisplayName, user.Email,
                        SignsInWith(user.Issuer), user.Issuer == LocalAccount.DomainIssuer ? await identity.DomainAccountAsync(userId, ct) : null),
                    memberships.Select(m => new MembershipDto(m.TenantId, m.TenantSlug, m.TenantName, Roles.Names(m.Roles))).ToList()));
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
                    IdentityError.None => TypedResults.Ok(ToDto(result.Value!)),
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

        app.MapPost("/api/v1/tenant/members/{userId:guid}/revoke", async (Guid userId, MemberContext member, IdentityService identity, CancellationToken ct) =>
                ToResponse(await identity.RevokeAsync(member.TenantId, member.UserId, userId, ct)))
            .WithName("RevokeMembership").WithTags("Identity").RequireTenant(Role.Administrator);

        app.MapGet("/api/v1/tenant/invitations", async (IdentityService identity, CancellationToken ct) =>
                TypedResults.Ok(new InvitationPage((await identity.PendingInvitationsAsync(ct))
                    .Select(i => new InvitationDto(i.Id, Roles.Names(i.Roles), i.Note, i.CreatedAt, i.ExpiresAt)).ToList())))
            .WithName("ListInvitations").WithTags("Identity").RequireTenant(Role.Administrator, Role.SecurityManager);

        app.MapPost("/api/v1/tenant/invitations", async (InvitationInput input, MemberContext member, IdentityService identity, CancellationToken ct) =>
            {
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
                var result = await identity.InviteAsync(member.TenantId, member.UserId, roles, input.Note, lifetime, ct);
                var issued = result.Value!;
                // The token is returned once and never stored in clear.
                return TypedResults.Created($"/api/v1/tenant/invitations/{issued.Id}",
                    new IssuedInvitationDto(issued.Id, issued.Token, Roles.Names(issued.Roles), issued.ExpiresAt));
            })
            .WithName("CreateInvitation").WithTags("Identity").RequireTenant(Role.Administrator);

        return app;
    }

    private static IResult ToResponse(Result<MemberView> result) => result.Error switch
    {
        IdentityError.None => TypedResults.Ok(ToDto(result.Value!)),
        IdentityError.NotFound => Problems.NotFound(),
        IdentityError.LastAdministrator => Problems.Conflict("An organisation must keep at least one active administrator."),
        IdentityError.ManagedByIdpMapping => Problems.Conflict("This member's roles come from the IdP group mapping; change the groups or the mapping."),
        _ => Problems.BadRequest("The request is invalid."),
    };

    private static MemberDto ToDto(MemberView m) =>
        new(m.UserId, m.DisplayName, m.Email, Roles.Names(m.Roles), m.Status == MembershipStatus.Active ? "active" : "revoked", m.CreatedAt, m.RevokedAt,
            m.Source == MembershipSource.IdpMapping ? "idp-mapping" : "invitation", SignsInWith(m.Issuer),
            m.LockedUntil > DateTimeOffset.UtcNow ? m.LockedUntil : null);

    private static MembershipDto ToDto(MembershipView m) => new(m.TenantId, m.TenantSlug, m.TenantName, Roles.Names(m.Roles));
}
