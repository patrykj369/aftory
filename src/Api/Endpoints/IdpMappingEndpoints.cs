// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Identity;

namespace Aftory.Api.Endpoints;

/// <summary>IdP group mapping of an organisation (PSCP-080, docs/17 §2b).</summary>
internal static class IdpMappingEndpoints
{
    public sealed record RuleDto(string Group, IReadOnlyList<string> Roles, IReadOnlyList<Guid>? ProductIds);

    /// <summary>Source: whose groups the rules name: "provider", "domain" (Windows, PSCP-156) or "none".</summary>
    public sealed record MappingDto(int Revision, string? Issuer, string Source, string GroupsClaim, IReadOnlyList<RuleDto> Rules,
        DateTimeOffset? UpdatedAt, Guid? UpdatedBy, string? UpdatedByName);

    public sealed record RuleInput(string? Group, IReadOnlyList<string>? Roles, IReadOnlyList<Guid>? ProductIds);

    public sealed record MappingInput(IReadOnlyList<RuleInput?>? Rules);

    public sealed record SavedDto(MappingDto Mapping, int Granted, int Changed, int Revoked);

    public static IEndpointRouteBuilder MapIdpMappingEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/tenant/idp-role-mapping", async (HttpResponse response, MemberContext member, IdpRoleMappingService mappings, OidcSettings oidc, CancellationToken ct) =>
            {
                var view = await mappings.CurrentAsync(member.UserId, ct);
                response.Headers.ETag = Tag(view.Current?.Revision ?? 0);
                return TypedResults.Ok(ToDto(view.Current, view.TargetIssuer, view.UpdatedByName, oidc));
            })
            .WithName("GetIdpRoleMapping").WithTags("Identity").RequireTenant(Role.Administrator, Role.SecurityManager);

        app.MapPut("/api/v1/tenant/idp-role-mapping", async (MappingInput input, HttpRequest request, HttpResponse response, MemberContext member,
                IdpRoleMappingService mappings, OidcSettings oidc, CancellationToken ct) =>
            {
                if (IfMatch(request) is not { } expected)
                {
                    return TypedResults.Problem(statusCode: 428, title: "Precondition required",
                        detail: "Send If-Match with the mapping revision you are changing (\"0\" when there is none).");
                }

                if (input.Rules is null)
                {
                    return Problems.Validation("rules", "Give the full list of rules; an empty list switches the mapping off.");
                }

                var rules = new List<IdpRoleRule>(input.Rules.Count);
                for (var i = 0; i < input.Rules.Count; i++)
                {
                    var rule = input.Rules[i];
                    if (rule is null || !Roles.TryParse(rule.Roles, out var roles))
                    {
                        return Problems.Validation($"rules[{i}].roles", "Give at least one of: administrator, security-manager, operator, viewer.");
                    }

                    rules.Add(new IdpRoleRule(rule.Group ?? "", roles, rule.ProductIds));
                }

                var result = await mappings.ReviseAsync(member.TenantId, member.UserId, expected, rules, ct);
                response.Headers.ETag = Tag(result.LatestRevision);
                return result.Outcome switch
                {
                    IdpMappingOutcome.Invalid => TypedResults.ValidationProblem(result.Errors!.ToDictionary(e => e.Key, e => new[] { e.Value })),
                    IdpMappingOutcome.Conflict => TypedResults.Problem(statusCode: 412, title: "Precondition failed",
                        detail: $"The mapping changed meanwhile; the latest revision is {result.LatestRevision.ToString(CultureInfo.InvariantCulture)}."),
                    IdpMappingOutcome.NoProvider => Problems.Conflict("no_provider", "Nothing here knows groups: sign in through the identity provider, or have the operator set up the Windows domain."),
                    IdpMappingOutcome.LastAdministrator => Problems.Conflict("This mapping would leave the organisation without an active administrator."),
                    _ => (IResult)TypedResults.Ok(new SavedDto(ToDto(result.Mapping, result.Mapping!.Issuer, null, oidc), result.Granted, result.Changed, result.Revoked)),
                };
            })
            .WithName("ReviseIdpRoleMapping").WithTags("Identity").RequireTenant(Role.Administrator);

        return app;
    }

    private static MappingDto ToDto(IdpRoleMapping? m, string? target, string? byName, OidcSettings oidc) =>
        new(m?.Revision ?? 0, m?.Issuer, target switch { null => "none", LocalAccount.DomainIssuer => "domain", _ => "provider" }, oidc.GroupsClaim, m?.Rules.Select(r => new RuleDto(r.Group, Roles.Names(r.Roles), r.ProductIds)).ToList() ?? [],
            m?.CreatedAt, m?.CreatedBy, byName);

    private static string Tag(int revision) => $"\"{revision.ToString(CultureInfo.InvariantCulture)}\"";

    private static int? IfMatch(HttpRequest request)
    {
        var value = request.Headers.IfMatch.ToString().Trim();
        if (value.StartsWith("W/", StringComparison.Ordinal))
        {
            value = value[2..];
        }

        return int.TryParse(value.Trim('"'), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;
    }
}
