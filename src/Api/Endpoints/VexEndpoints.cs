// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Findings;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Microsoft.AspNetCore.Mvc;

namespace Aftory.Api.Endpoints;

/// <summary>
/// VEX import and export per release (PSCP-061, FR-035). An imported statement becomes at most a draft assessment that a
/// Security Manager has to approve; it never closes anything by itself. Export contains approved assessments only.
/// </summary>
internal static class VexEndpoints
{
    private static readonly Role[] Writers = [Role.Administrator, Role.SecurityManager, Role.Operator];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>What one statement leads to (preview) or led to (import).</summary>
    /// <param name="Index">Position of the statement in the document, from 0.</param>
    /// <param name="VulnerabilityId">The vulnerability as the document names it.</param>
    /// <param name="Status">The status as the document wrote it.</param>
    /// <param name="Outcome">The assessment outcome it maps to.</param>
    /// <param name="Result">draft_created, unchanged, open_draft, ambiguous, invalid or changed_meanwhile.</param>
    /// <param name="Revision">The draft written, or the latest revision the release already had.</param>
    /// <param name="Problem">Why nothing was written, when that is the case.</param>
    public sealed record VexItemDto(int Index, string? VulnerabilityId, string? Status, string? Outcome, string Result, int? Revision, string? Problem);

    /// <summary>A document read but not imported (dry run).</summary>
    public sealed record VexPreviewDto(string Format, string? DocumentId, string? Author, DateTimeOffset? IssuedAt, int Statements, IReadOnlyList<VexItemDto> Items);

    /// <summary>One imported VEX document with its per-statement results.</summary>
    public sealed record VexImportDto(Guid Id, Guid ReleaseId, string Format, string FileName, string DocumentSha256, long Size, string? DocumentId,
        string? Author, DateTimeOffset? IssuedAt, int Statements, int DraftsCreated, IReadOnlyList<VexItemDto> Items, DateTimeOffset ImportedAt,
        Guid? ImportedBy);

    public static IEndpointRouteBuilder MapVexEndpoints(this IEndpointRouteBuilder app)
    {
        var limit = app.ServiceProvider.GetRequiredService<StorageOptions>().MaxDocumentBytes;

        app.MapPost("/api/v1/releases/{releaseId:guid}/vex", async (Guid releaseId, HttpRequest request, string? fileName, bool? dryRun,
                MemberContext member, VexService vex, CancellationToken ct) =>
            {
                if (MediaType(request) is not (VexDocuments.OpenVexMediaType or VexDocuments.CycloneDxMediaType or "application/ld+json"))
                {
                    return TypedResults.Problem(statusCode: 415, title: "Unsupported media type",
                        detail: "Send an OpenVEX or CycloneDX VEX document as application/json.");
                }

                var document = await SbomEndpoints.ReadAsync(request.Body, limit, ct);
                if (document is null)
                {
                    return TypedResults.Problem(statusCode: 413, title: "Payload too large", detail: $"A document can be at most {limit} bytes.");
                }

                if (document.Value.Length == 0)
                {
                    return Problems.Validation("file", "Empty upload.");
                }

                var preview = dryRun == true;
                var result = await vex.ImportAsync(releaseId, document.Value, fileName ?? "vex.json", preview, member.UserId, ct);
                return result.Outcome switch
                {
                    VexImportOutcome.NotFound => Problems.NotFound(),
                    VexImportOutcome.Invalid => TypedResults.ValidationProblem(
                        result.Issues!.GroupBy(i => i.Path).ToDictionary(g => g.Key, g => g.Select(i => i.Message).ToArray())),
                    VexImportOutcome.Previewed => TypedResults.Ok(new VexPreviewDto(SnakeEnumPublic.ToWire(result.Document!.Format), result.Document.DocumentId,
                        result.Document.Author, result.Document.IssuedAt, result.Document.Statements.Count, [.. result.Items!.Select(ToDto)])),
                    _ => TypedResults.Created($"/api/v1/vex-imports/{result.Import!.Id}/document", ToDto(result.Import)),
                };
            })
            .WithName("ImportVex").WithTags("Findings and assessments").RequireTenant(Writers).WithinProducts()
            .WithMetadata(new RequestSizeLimitAttribute(limit + 1));

        app.MapGet("/api/v1/releases/{releaseId:guid}/vex", async (Guid releaseId, string? format, VexService vex, CancellationToken ct) =>
            {
                VexFormat? chosen = format switch
                {
                    null or "openvex" => VexFormat.Openvex,
                    "cyclonedx" => VexFormat.Cyclonedx,
                    _ => null,
                };
                if (chosen is not { } f)
                {
                    return Problems.Validation("format", "One of openvex, cyclonedx.");
                }

                return await vex.ExportAsync(releaseId, f, ct) is { } export
                    ? TypedResults.File(export.Document, f == VexFormat.Cyclonedx ? VexDocuments.CycloneDxMediaType : VexDocuments.OpenVexMediaType,
                        export.FileName)
                    : Problems.NotFound();
            })
            .WithName("ExportVex").WithTags("Findings and assessments").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/releases/{releaseId:guid}/vex/imports", async (Guid releaseId, VexService vex, CancellationToken ct) =>
                await vex.HistoryAsync(releaseId, ct) is { } items
                    ? TypedResults.Ok(new { items = items.Select(ToDto).ToList() })
                    : Problems.NotFound())
            .WithName("ListVexImports").WithTags("Findings and assessments").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/vex-imports/{importId:guid}/document", async (Guid importId, VexService vex, CancellationToken ct) =>
                await vex.OpenAsync(importId, ct) is { } opened
                    ? TypedResults.Stream(opened.Document,
                        opened.Import.Format == VexFormat.Cyclonedx ? VexDocuments.CycloneDxMediaType : VexDocuments.OpenVexMediaType, opened.Import.FileName)
                    : Problems.NotFound())
            .WithName("DownloadVexImport").WithTags("Findings and assessments").RequireTenant(Roles.All).WithinProducts();

        return app;
    }

    private static VexItemDto ToDto(VexItem i) =>
        new(i.Index, i.VulnerabilityId, i.Status, i.Outcome is { } o ? SnakeEnumPublic.ToWire(o) : null, SnakeEnumPublic.ToWire(i.Result), i.Revision, i.Problem);

    private static VexImportDto ToDto(VexImport i) =>
        new(i.Id, i.ReleaseId, SnakeEnumPublic.ToWire(i.Format), i.FileName, i.DocumentSha256, i.Size, i.DocumentId, i.Author, i.IssuedAt, i.Statements,
            i.DraftsCreated, JsonSerializer.Deserialize<List<VexItemDto>>(i.Results, Json) ?? [], i.ImportedAt, i.ImportedBy);

    private static string? MediaType(HttpRequest request) => request.ContentType?.Split(';')[0].Trim().ToLowerInvariant();
}
