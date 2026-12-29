// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json.Serialization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Identity;

namespace Aftory.Api.Endpoints;

/// <summary>
/// Personal API tokens (PSCP-087, docs/56). Every member may hold tokens for scripts that read what they may read; an
/// administrator also sees and revokes the organisation's tokens. Managing tokens needs a signed-in person: a token can
/// never list, create or revoke tokens.
/// </summary>
internal static class ApiTokenEndpoints
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record CreateApiTokenBody(string? Name, int? LifetimeDays, string? Scope);

    public sealed record ApiTokenDto(Guid Id, Guid OwnerId, string? OwnerName, bool Mine, string Name, string Prefix, string Scope, DateTimeOffset CreatedAt,
        DateTimeOffset ExpiresAt, DateTimeOffset? LastUsedAt, DateTimeOffset? RevokedAt, string? RevokedReason, bool Active);

    public sealed record ApiTokenListDto(IReadOnlyList<ApiTokenDto> Items, IReadOnlyList<int> LifetimeDays, int DefaultLifetimeDays,
        IReadOnlyList<string> Scopes, int MaxActive);

    /// <summary>The token itself is in this answer only.</summary>
    public sealed record IssuedApiTokenDto(ApiTokenDto ApiToken, string Token);

    public static IEndpointRouteBuilder MapApiTokenEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/api-tokens", async (bool? all, MemberContext member, ApiTokenService service, CancellationToken ct) =>
            {
                var everyone = all == true;
                if (everyone && !member.Roles.HasFlag(Role.Administrator))
                {
                    return Problems.Forbidden("Only an administrator sees the organisation's tokens.");
                }

                var items = await service.ListAsync(member.UserId, everyone, ct);
                return TypedResults.Ok(new ApiTokenListDto([.. items.Select(v => ToDto(v, member.UserId))], ApiTokenRules.LifetimeDays,
                    ApiTokenRules.DefaultLifetimeDays, ApiTokenRules.Scopes, ApiTokenRules.MaxActivePerMember));
            })
            .WithName("ListApiTokens").WithTags("Identity").RequireTenant(Roles.All).WithinProducts().WithMetadata(new SessionRequiredMetadata());

        app.MapPost("/api/v1/api-tokens", async (CreateApiTokenBody body, MemberContext member, ApiTokenService service, CancellationToken ct) =>
            {
                var result = await service.CreateAsync(member.TenantId, member.UserId, body.Name, body.LifetimeDays, body.Scope, ct);
                return result.Error switch
                {
                    ApiTokenError.None => TypedResults.Created($"/api/v1/api-tokens/{result.Value!.View.Id}",
                        new IssuedApiTokenDto(ToDto(result.Value.View, member.UserId), result.Value.Token)),
                    ApiTokenError.InvalidName => Problems.Validation("name", $"Give the token a name of 1 to {ApiTokenRules.MaxNameLength} characters."),
                    ApiTokenError.InvalidLifetime => Problems.Validation("lifetimeDays",
                        $"A token expires after one of: {string.Join(", ", ApiTokenRules.LifetimeDays)} days."),
                    ApiTokenError.InvalidScope => Problems.Validation("scope", $"One of {string.Join(", ", ApiTokenRules.Scopes)}."),
                    ApiTokenError.AssistantOff => Problems.Conflict("assistant_off", "An administrator has not turned on access for AI assistants in this organisation."),
                    _ => Problems.Conflict($"You already hold {ApiTokenRules.MaxActivePerMember} active tokens here; revoke one first."),
                };
            })
            .WithName("CreateApiToken").WithTags("Identity").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/api-tokens/{tokenId:guid}/revoke", async (Guid tokenId, MemberContext member, ApiTokenService service, CancellationToken ct) =>
            {
                var result = await service.RevokeAsync(member.TenantId, tokenId, member.UserId, member.Roles.HasFlag(Role.Administrator), ct);
                return result.Ok ? TypedResults.Ok(ToDto(result.Value!, member.UserId)) : Problems.NotFound();
            })
            .WithName("RevokeApiToken").WithTags("Identity").RequireTenant(Roles.All).WithinProducts();

        return app;
    }

    private static ApiTokenDto ToDto(ApiTokenView v, Guid caller) => new(v.Id, v.UserId, v.OwnerName, v.UserId == caller, v.Name, v.Prefix, v.Scope,
        v.CreatedAt, v.ExpiresAt, v.LastUsedAt, v.RevokedAt, v.RevokedReason, v.Active);
}
