// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Domain.Products;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Aftory.Infrastructure.Products;
using Microsoft.AspNetCore.Mvc;

namespace Aftory.Api.Endpoints;

/// <summary>SBOM import, revisions and components of a release (FR-012/013, PSCP-011).</summary>
internal static class SbomEndpoints
{
    public sealed record IssueDto(string Path, string Message);

    public sealed record SbomImportDto(Guid Id, Guid ReleaseId, string Status, string DocumentSha256, long Size, DateTimeOffset CreatedAt,
        DateTimeOffset? CompletedAt, Guid JobId, string JobState, string? JobError, Guid? RevisionId, int? Revision, IReadOnlyList<IssueDto> Errors);

    public sealed record SbomRevisionDto(Guid Id, Guid ReleaseId, int Revision, string Format, string SpecVersion, string DocumentSha256,
        string? SerialNumber, int? BomVersion, string? SubjectName, string? SubjectVersion, DateTimeOffset? GeneratedAt, int ComponentCount,
        DateTimeOffset ImportedAt, bool Current);

    public sealed record ComponentDto(int Ordinal, string? BomRef, string Type, string? Group, string Name, string? Version, string? Purl);

    public sealed record ComponentPage(IReadOnlyList<ComponentDto> Items, ProductEndpoints.PageInfo Page);

    private static readonly Role[] Writers = [Role.Administrator, Role.SecurityManager, Role.Operator];

    /// <summary>Taking the raw document out is an export: not for viewers by default (docs/07 §1, PSCP-050).</summary>
    private static readonly Role[] Exporters = [Role.Administrator, Role.SecurityManager, Role.Operator];

    public static IEndpointRouteBuilder MapSbomEndpoints(this IEndpointRouteBuilder app)
    {
        var limit = app.ServiceProvider.GetRequiredService<StorageOptions>().MaxDocumentBytes;

        app.MapPost("/api/v1/releases/{releaseId:guid}/sbom-imports", async (Guid releaseId, HttpRequest request, MemberContext member, SbomImports imports, CancellationToken ct) =>
            {
                var type = request.ContentType?.Split(';')[0].Trim().ToLowerInvariant();
                if (type is not (SbomImports.MediaType or "application/json"))
                {
                    return TypedResults.Problem(statusCode: 415, title: "Unsupported media type",
                        detail: $"Send CycloneDX JSON as {SbomImports.MediaType} or application/json.");
                }

                var document = await ReadAsync(request.Body, limit, ct);
                if (document is null)
                {
                    return TypedResults.Problem(statusCode: 413, title: "Payload too large", detail: $"An SBOM can be at most {limit} bytes.");
                }

                var result = await imports.SubmitAsync(releaseId, document.Value, member.UserId, ct);
                return result.Outcome switch
                {
                    SbomSubmitOutcome.NotFound => Problems.NotFound(),
                    SbomSubmitOutcome.Invalid => TypedResults.ValidationProblem(result.Issues!.GroupBy(i => i.Path).ToDictionary(g => g.Key, g => g.Select(i => i.Message).ToArray())),
                    SbomSubmitOutcome.Unchanged => TypedResults.Ok(ToDto(result.Revision!, current: true)),
                    _ => TypedResults.Accepted($"/api/v1/jobs/{result.Job!.Id}", PlatformEndpoints.ToDto(result.Job)),
                };
            })
            .WithName("ImportSbom").WithTags("Products").RequireTenant(Writers)
            .WithMetadata(new RequestSizeLimitAttribute(limit + 1));

        app.MapGet("/api/v1/releases/{releaseId:guid}/sbom-imports", async (Guid releaseId, SbomImports imports, CancellationToken ct) =>
                await imports.ImportsAsync(releaseId, ct) is { } list
                    ? TypedResults.Ok(new { items = list.Select(ToDto).ToList() })
                    : Problems.NotFound())
            .WithName("ListSbomImports").WithTags("Products").RequireTenant(Roles.All);

        app.MapGet("/api/v1/releases/{releaseId:guid}/sbom-revisions", async (Guid releaseId, SbomImports imports, CancellationToken ct) =>
                await imports.RevisionsAsync(releaseId, ct) is { } list
                    ? TypedResults.Ok(new { items = list.Select((r, i) => ToDto(r, current: i == 0)).ToList() })
                    : Problems.NotFound())
            .WithName("ListSbomRevisions").WithTags("Products").RequireTenant(Roles.All);

        app.MapGet("/api/v1/sbom-revisions/{revisionId:guid}/components", async (Guid revisionId, string? q, string? cursor, int? limit, SbomImports imports, CancellationToken ct) =>
            {
                var take = limit ?? 100;
                if (take is < 1 or > 500)
                {
                    return Problems.Validation("limit", "Between 1 and 500.");
                }

                var after = 0;
                if (cursor is not null && (Cursor.Decode(cursor, 1) is not [var ordinal] || !int.TryParse(ordinal, out after)))
                {
                    return Problems.Validation("cursor", "Invalid cursor.");
                }

                if (q is { Length: > 200 })
                {
                    return Problems.Validation("q", "At most 200 characters.");
                }

                if (await imports.FindRevisionAsync(revisionId, ct) is null)
                {
                    return Problems.NotFound();
                }

                var (items, total, more) = await imports.ComponentsAsync(revisionId, q, after, take, ct);
                var next = more && items.Count > 0 ? Cursor.Encode(items[^1].Ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture)) : null;
                return TypedResults.Ok(new ComponentPage(
                    items.Select(c => new ComponentDto(c.Ordinal, c.BomRef, c.Type, c.Group, c.Name, c.Version, c.Purl)).ToList(),
                    new ProductEndpoints.PageInfo(total, next)));
            })
            .WithName("ListSbomComponents").WithTags("Products").RequireTenant(Roles.All);

        app.MapGet("/api/v1/sbom-revisions/{revisionId:guid}/document", async (Guid revisionId, MemberContext member, SbomImports imports, AuditLog audit, CancellationToken ct) =>
            {
                var revision = await imports.FindRevisionAsync(revisionId, ct);
                var stream = revision is null ? null : await imports.OpenDocumentAsync(revisionId, ct);
                if (stream is null)
                {
                    return Problems.NotFound();
                }

                // SBOMs reveal a customer's exact dependencies (docs/07, T-SEC-04): every copy taken out is on record.
                await audit.AppendAsync("sbom.downloaded", member.TenantId, Domain.Platform.AuditOutcome.Succeeded, "sbom_revision", revisionId.ToString(), ct: ct);
                return TypedResults.Stream(stream, SbomImports.MediaType, $"sbom-r{revision!.Revision}-{revision.DocumentSha256[..12]}.cdx.json");
            })
            .WithName("DownloadSbom").WithTags("Products").RequireTenant(Exporters);

        return app;
    }

    /// <summary>Reads at most <paramref name="limit"/> bytes; null when the body is larger.</summary>
    internal static async Task<ReadOnlyMemory<byte>?> ReadAsync(Stream body, long limit, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await body.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > limit)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static SbomImportDto ToDto(SbomImportView v) =>
        new(v.Import.Id, v.Import.ReleaseId, SnakeEnumPublic.ToWire(v.Import.Status), v.Import.DocumentSha256, v.Import.Size, v.Import.CreatedAt,
            v.Import.CompletedAt, v.Import.JobId, SnakeEnumPublic.ToWire(v.JobState), v.JobError, v.Import.RevisionId, v.Revision,
            v.Import.Errors is null ? [] : JsonSerializer.Deserialize<List<IssueDto>>(v.Import.Errors, JsonSerializerOptions.Web) ?? []);

    internal static SbomRevisionDto ToDto(SbomRevision r, bool current) =>
        new(r.Id, r.ReleaseId, r.Revision, r.Format, r.SpecVersion, r.DocumentSha256, r.SerialNumber, r.BomVersion, r.SubjectName, r.SubjectVersion,
            r.GeneratedAt, r.ComponentCount, r.ImportedAt, current);
}
