// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Domain.Products;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Aftory.Infrastructure.Products;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Api.Endpoints;

/// <summary>Product Registry: products, releases and their manifests (FR-010/011, PSCP-010).</summary>
internal static class ProductEndpoints
{
    // Unknown fields are refused rather than ignored, like every Aftory contract.
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ProductInput(string? ExternalId, string? Name);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ProductUpdate(string? Name);

    public sealed record ProductDto(Guid Id, string ExternalId, string Name, bool Archived, DateTimeOffset CreatedAt,
        DateTimeOffset? ArchivedAt, int ReleaseCount, DateTimeOffset? LatestReleaseAt);

    public sealed record PageInfo(int Total, string? NextCursor);

    public sealed record ProductPage(IReadOnlyList<ProductDto> Items, PageInfo Page);

    public sealed record ArtifactDto(string Name, Guid? Mvid, string Algorithm, string Digest, IReadOnlyList<string> Components);

    public sealed record ReleaseDto(Guid Id, Guid ProductId, string ReleaseExternalId, string VersionLabel, string ManifestDigest,
        DateTimeOffset RegisteredAt, DateTimeOffset? PublishedAt, string? Identity, int ArtifactCount, IReadOnlyList<ArtifactDto>? Artifacts);

    public sealed record ReleasePage(IReadOnlyList<ReleaseDto> Items, PageInfo Page);

    private static readonly Role[] Writers = [Role.Administrator, Role.SecurityManager, Role.Operator];

    /// <summary>5000 artifacts with names and MVIDs stay well under this.</summary>
    internal const long ManifestSizeLimit = 2 * 1024 * 1024;

    public static IEndpointRouteBuilder MapProductEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/products", async (bool? includeArchived, string? q, string? cursor, int? limit, ProductRegistry registry, CancellationToken ct) =>
            {
                if (q is { Length: > 100 })
                {
                    return Problems.Validation("q", "At most 100 characters.");
                }

                if (Limit(limit) is not { } take)
                {
                    return Problems.Validation("limit", "Between 1 and 200.");
                }

                (string, Guid)? after = null;
                if (cursor is not null)
                {
                    if (Cursor.Decode(cursor, 2) is not [var name, var id] || !Guid.TryParse(id, out var guid))
                    {
                        return Problems.Validation("cursor", "Invalid cursor.");
                    }

                    after = (name, guid);
                }

                var page = await registry.ListAsync(includeArchived ?? false, q, after, take, ct);
                var last = page.Items.Count > 0 ? page.Items[^1] : null;
                var next = page.HasMore && last is not null ? Cursor.Encode(last.Product.Name, last.Product.Id.ToString()) : null;
                return TypedResults.Ok(new ProductPage(page.Items.Select(ToDto).ToList(), new PageInfo(page.Total, next)));
            })
            .WithName("ListProducts").WithTags("Products").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/products", async (ProductInput input, MemberContext member, ProductRegistry registry, CancellationToken ct) =>
            {
                var externalId = input.ExternalId ?? "";
                var name = input.Name?.Trim() ?? "";
                if (!ReleaseManifest.IsExternalId(externalId))
                {
                    return Problems.Validation("externalId", "1–128 characters: letters, digits and . _ : / -, starting with a letter or digit.");
                }

                if (name.Length is < 1 or > 200)
                {
                    return Problems.Validation("name", "1–200 characters.");
                }

                var result = await registry.CreateAsync(externalId, name, member.UserId, ct);
                return result.Outcome == RegistryOutcome.Created
                    ? TypedResults.Created($"/api/v1/products/{result.Value!.Id}", ToDto(new ProductView(result.Value, 0, null)))
                    : Problems.Conflict($"A product with the identifier '{externalId}' already exists.");
            })
            .WithName("CreateProduct").WithTags("Products").RequireTenant(Writers);

        app.MapGet("/api/v1/products/{productId:guid}", async (Guid productId, ProductRegistry registry, CancellationToken ct) =>
                await registry.FindAsync(productId, ct) is { } view ? TypedResults.Ok(ToDto(view)) : Problems.NotFound())
            .WithName("GetProduct").WithTags("Products").RequireTenant(Roles.All).WithinProducts();

        // Builds running at customers that match no registered release (PSCP-064, docs/62). Read-only; a person registers.
        app.MapGet("/api/v1/products/{productId:guid}/release-discovery", async (Guid productId, int? days, AftoryDbContext db, ReleaseDiscovery discovery,
                CancellationToken ct) =>
            {
                if (days is < 1 or > 90)
                {
                    return Problems.Validation("days", "1–90.");
                }

                if (!await db.Products.AnyAsync(p => p.Id == productId, ct))
                {
                    return Problems.NotFound();
                }

                return TypedResults.Ok(await discovery.DiscoverAsync(productId, days ?? 30, ct));
            })
            .WithName("DiscoverReleases").WithTags("Products").RequireTenant(Roles.All).WithinProducts();

        app.MapPatch("/api/v1/products/{productId:guid}", async (Guid productId, ProductUpdate input, ProductRegistry registry, CancellationToken ct) =>
            {
                var name = input.Name?.Trim() ?? "";
                if (name.Length is < 1 or > 200)
                {
                    return Problems.Validation("name", "1–200 characters.");
                }

                var result = await registry.RenameAsync(productId, name, ct);
                return await Answer(result, productId, registry, ct);
            })
            .WithName("UpdateProduct").WithTags("Products").RequireTenant(Writers).WithinProducts();

        app.MapPost("/api/v1/products/{productId:guid}/archive", async (Guid productId, MemberContext member, ProductRegistry registry, CancellationToken ct) =>
                await Answer(await registry.SetArchivedAsync(productId, true, member.UserId, ct), productId, registry, ct))
            .WithName("ArchiveProduct").WithTags("Products").RequireTenant(Writers).WithinProducts();

        app.MapPost("/api/v1/products/{productId:guid}/reactivate", async (Guid productId, MemberContext member, ProductRegistry registry, CancellationToken ct) =>
                await Answer(await registry.SetArchivedAsync(productId, false, member.UserId, ct), productId, registry, ct))
            .WithName("ReactivateProduct").WithTags("Products").RequireTenant(Writers).WithinProducts();

        app.MapGet("/api/v1/products/{productId:guid}/releases", async (Guid productId, string? cursor, int? limit, ProductRegistry registry, CancellationToken ct) =>
            {
                if (Limit(limit) is not { } take)
                {
                    return Problems.Validation("limit", "Between 1 and 200.");
                }

                (DateTimeOffset, Guid)? before = null;
                if (cursor is not null)
                {
                    if (Cursor.Decode(cursor, 2) is not [var at, var id] || !Guid.TryParse(id, out var guid)
                        || !DateTimeOffset.TryParseExact(at, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var when))
                    {
                        return Problems.Validation("cursor", "Invalid cursor.");
                    }

                    before = (when, guid);
                }

                var page = await registry.ListReleasesAsync(productId, before, take, ct);
                if (page is null)
                {
                    return Problems.NotFound();
                }

                var last = page.Items.Count > 0 ? page.Items[^1] : null;
                var next = page.HasMore && last is not null
                    ? Cursor.Encode(last.RegisteredAt.ToString("O", CultureInfo.InvariantCulture), last.Id.ToString())
                    : null;
                return TypedResults.Ok(new ReleasePage(page.Items.Select(r => ToDto(r, withArtifacts: false)).ToList(), new PageInfo(page.Total, next)));
            })
            .WithName("ListReleases").WithTags("Products").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/products/{productId:guid}/releases", async (Guid productId, JsonElement? sent, MemberContext member, ProductRegistry registry, CancellationToken ct) =>
            {
                // Optional only for the framework, which otherwise answers an empty body with a server error.
                if (sent is not { } body || StrictJson.IsBroken(body))
                {
                    return Problems.Validation("body", "Not valid JSON.");
                }

                var parsed = ReleaseManifest.Parse(body);
                if (parsed.Manifest is null)
                {
                    return TypedResults.ValidationProblem(parsed.Errors);
                }

                var result = await registry.RegisterReleaseAsync(productId, parsed.Manifest, member.UserId, ct);
                return result.Outcome switch
                {
                    RegistryOutcome.Created => TypedResults.Created($"/api/v1/releases/{result.Value!.Id}", ToDto(result.Value, withArtifacts: true)),
                    RegistryOutcome.Unchanged => TypedResults.Ok(ToDto(result.Value!, withArtifacts: true)),
                    RegistryOutcome.NotFound => Problems.NotFound(),
                    RegistryOutcome.ProductArchived => Problems.Conflict("The product is archived. Reactivate it before registering releases."),
                    RegistryOutcome.ManifestConflict => Problems.Conflict(
                        $"Release '{parsed.Manifest.ReleaseExternalId}' is already registered with a different manifest. A changed build needs a new release id."),
                    RegistryOutcome.DuplicateArtifactSet => Problems.Conflict(
                        $"The same artifacts are already registered as release '{result.Existing!.ExternalId}'. Each release needs its own build."),
                    _ => throw new InvalidOperationException($"Unexpected outcome {result.Outcome}."),
                };
            })
            .WithName("RegisterRelease").WithTags("Products").RequireTenant(Writers).WithinProducts()
            .WithMetadata(new RequestSizeLimitAttribute(ManifestSizeLimit));

        app.MapGet("/api/v1/releases/{releaseId:guid}", async (Guid releaseId, ProductRegistry registry, CancellationToken ct) =>
                await registry.FindReleaseAsync(releaseId, ct) is { } release ? TypedResults.Ok(ToDto(release, withArtifacts: true)) : Problems.NotFound())
            .WithName("GetRelease").WithTags("Products").RequireTenant(Roles.All).WithinProducts();

        return app;
    }

    private static int? Limit(int? limit) => (limit ?? 50) is var take and >= 1 and <= 200 ? take : null;

    private static async Task<IResult> Answer(RegistryResult<Product> result, Guid productId, ProductRegistry registry, CancellationToken ct) =>
        result.Outcome == RegistryOutcome.NotFound || await registry.FindAsync(productId, ct) is not { } view
            ? Problems.NotFound()
            : TypedResults.Ok(ToDto(view));

    private static ProductDto ToDto(ProductView v) =>
        new(v.Product.Id, v.Product.ExternalId, v.Product.Name, v.Product.Status == ProductStatus.Archived, v.Product.CreatedAt,
            v.Product.ArchivedAt, v.ReleaseCount, v.LatestReleaseAt);

    internal static ReleaseDto ToDto(Release r, bool withArtifacts) =>
        new(r.Id, r.ProductId, r.ExternalId, r.VersionLabel, r.ManifestDigest, r.RegisteredAt, r.PublishedAt, r.IdentityNote, r.Artifacts.Count,
            withArtifacts ? r.Artifacts.OrderBy(a => a.Name, StringComparer.Ordinal).Select(a => new ArtifactDto(a.Name, a.Mvid, a.Algorithm, a.Digest, a.Components)).ToList() : null);
}
