// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Evidence;
using Aftory.Domain.Platform;
using Aftory.Domain.Products;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Aftory.Infrastructure.Products;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Api.Endpoints;

/// <summary>
/// The CI/CD side of the reference Azure DevOps contract (FR-072, PSCP-041). A build pipeline authenticates as an
/// evidence source and sends the release manifest and the SBOM, each on its own request; the deployment is an ingest
/// event of kind pipeline. None of them is a runtime observation: what runs is only ever decided from runtime evidence.
/// </summary>
internal static class PipelineEndpoints
{
    public static IEndpointRouteBuilder MapPipelineEndpoints(this IEndpointRouteBuilder app)
    {
        var sbomLimit = app.ServiceProvider.GetRequiredService<StorageOptions>().MaxDocumentBytes;

        app.MapPost("/api/v1/integration/products/{productExternalId}/releases", async (string productExternalId, HttpRequest request, SourceContext context,
                AftoryDbContext db, ProductRegistry registry, AuditLog audit, CancellationToken ct) =>
            {
                if (Denied(context.Source!, audit, "release_manifest", productExternalId) is { } denied)
                {
                    await db.SaveChangesAsync(ct);
                    return denied;
                }

                if (!IsJson(request))
                {
                    return UnsupportedMediaType("Send the release manifest as application/json.");
                }

                var body = await SbomEndpoints.ReadAsync(request.Body, ProductEndpoints.ManifestSizeLimit, ct);
                if (body is null)
                {
                    return TypedResults.Problem(statusCode: 413, title: "Payload too large",
                        detail: $"A release manifest can be at most {ProductEndpoints.ManifestSizeLimit} bytes.");
                }

                JsonElement json;
                try
                {
                    using var doc = JsonDocument.Parse(body.Value);
                    json = doc.RootElement.Clone();
                }
                catch (JsonException)
                {
                    return Problems.Validation("body", "Not valid JSON.");
                }

                var parsed = ReleaseManifest.Parse(json);
                if (parsed.Manifest is null)
                {
                    return TypedResults.ValidationProblem(parsed.Errors);
                }

                // A pipeline registers builds of a product someone already created; it never creates products.
                var productId = await db.Products.AsNoTracking().Where(p => p.ExternalId == productExternalId).Select(p => (Guid?)p.Id).SingleOrDefaultAsync(ct);
                if (productId is null)
                {
                    return Problems.NotFound();
                }

                var result = await registry.RegisterReleaseAsync(productId.Value, parsed.Manifest, null, ct);
                return result.Outcome switch
                {
                    RegistryOutcome.Created => TypedResults.Created($"/api/v1/releases/{result.Value!.Id}", ProductEndpoints.ToDto(result.Value, withArtifacts: false)),
                    RegistryOutcome.Unchanged => TypedResults.Ok(ProductEndpoints.ToDto(result.Value!, withArtifacts: false)),
                    RegistryOutcome.ProductArchived => Problems.Conflict("The product is archived."),
                    RegistryOutcome.ManifestConflict => Problems.Conflict(
                        $"Release '{parsed.Manifest.ReleaseExternalId}' is already registered with a different manifest. A changed build needs a new release id."),
                    RegistryOutcome.DuplicateArtifactSet => Problems.Conflict(
                        $"The same artifacts are already registered as release '{result.Existing!.ExternalId}'."),
                    _ => Problems.NotFound(),
                };
            })
            .WithName("PipelineRegisterRelease").WithTags("Pipeline").RequireSource()
            .WithMetadata(new RequestSizeLimitAttribute(ProductEndpoints.ManifestSizeLimit + 1));

        app.MapPost("/api/v1/integration/products/{productExternalId}/releases/{releaseExternalId}/sbom-imports", async (string productExternalId,
                string releaseExternalId, HttpRequest request, SourceContext context, AftoryDbContext db, SbomImports imports, AuditLog audit, CancellationToken ct) =>
            {
                if (Denied(context.Source!, audit, "sbom", $"{productExternalId}/{releaseExternalId}") is { } denied)
                {
                    await db.SaveChangesAsync(ct);
                    return denied;
                }

                var type = request.ContentType?.Split(';')[0].Trim().ToLowerInvariant();
                if (type is not (SbomImports.MediaType or "application/json"))
                {
                    return UnsupportedMediaType($"Send CycloneDX JSON as {SbomImports.MediaType} or application/json.");
                }

                var releaseId = await db.Releases.AsNoTracking()
                    .Where(r => r.ExternalId == releaseExternalId && db.Products.Any(p => p.Id == r.ProductId && p.ExternalId == productExternalId))
                    .Select(r => (Guid?)r.Id).SingleOrDefaultAsync(ct);
                if (releaseId is null)
                {
                    return Problems.NotFound();
                }

                var document = await SbomEndpoints.ReadAsync(request.Body, sbomLimit, ct);
                if (document is null)
                {
                    return TypedResults.Problem(statusCode: 413, title: "Payload too large", detail: $"An SBOM can be at most {sbomLimit} bytes.");
                }

                var result = await imports.SubmitAsync(releaseId.Value, document.Value, null, ct);
                return result.Outcome switch
                {
                    SbomSubmitOutcome.NotFound => Problems.NotFound(),
                    SbomSubmitOutcome.Invalid => TypedResults.ValidationProblem(
                        result.Issues!.GroupBy(i => i.Path).ToDictionary(g => g.Key, g => g.Select(i => i.Message).ToArray())),
                    SbomSubmitOutcome.Unchanged => TypedResults.Ok(SbomEndpoints.ToDto(result.Revision!, current: true)),
                    _ => TypedResults.Accepted($"/api/v1/jobs/{result.Job!.Id}", PlatformEndpoints.ToDto(result.Job)),
                };
            })
            .WithName("PipelineImportSbom").WithTags("Pipeline").RequireSource()
            .WithMetadata(new RequestSizeLimitAttribute(sbomLimit + 1));

        return app;
    }

    /// <summary>
    /// Only an active source that an administrator allowed to send pipeline evidence may describe builds. The refusal is
    /// audited, because a credential trying what it may not is worth seeing (T-SEC-02).
    /// </summary>
    private static IResult? Denied(Source source, AuditLog audit, string input, string target)
    {
        if (source.Status == SourceStatus.Active && source.AllowedKinds.Contains(EvidenceKinds.Pipeline))
        {
            return null;
        }

        audit.Add("pipeline.denied", source.TenantId, AuditOutcome.Denied, "source", source.Id.ToString(),
            new { input, target, status = source.Status.ToString() });
        return Problems.Forbidden(source.Status != SourceStatus.Active
            ? "This source is not active; an administrator has to activate it."
            : "This source may not send pipeline evidence (allowed kind 'pipeline').");
    }

    private static bool IsJson(HttpRequest request) => request.ContentType?.Split(';')[0].Trim().ToLowerInvariant() == "application/json";

    private static Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult UnsupportedMediaType(string detail) => TypedResults.Problem(statusCode: 415, title: "Unsupported media type", detail: detail);
}
