// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Search;

namespace Aftory.Api.Endpoints;

/// <summary>One search over the records of the organisation (PSCP-139). Every member may read what it finds.</summary>
internal static class SearchEndpoints
{
    public sealed record FoundDto(string Id, string Title, IReadOnlyList<string> Context);

    public sealed record FoundGroupDto(string Kind, int Total, IReadOnlyList<FoundDto> Items);

    public sealed record SearchDto(string Query, IReadOnlyList<FoundGroupDto> Groups);

    public static IEndpointRouteBuilder MapSearchEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/search", async (string? q, RecordSearch search, CancellationToken ct) =>
            {
                var text = q?.Trim() ?? "";
                if (text.Length is < RecordSearch.MinLength or > RecordSearch.MaxLength)
                {
                    return Problems.Validation("q", $"Between {RecordSearch.MinLength} and {RecordSearch.MaxLength} characters.");
                }

                var groups = await search.FindAsync(text, ct);
                return TypedResults.Ok(new SearchDto(text,
                    [.. groups.Select(g => new FoundGroupDto(SnakeEnumPublic.ToWire(g.Kind), g.Total, [.. g.Items.Select(i => new FoundDto(i.Id, i.Title, i.Context))]))]));
            })
            .WithName("Search").WithTags("Search").RequireTenant(Roles.All).WithinProducts();

        return app;
    }
}
