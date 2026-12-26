// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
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

/// <summary>SCA findings of a release and the scanner reports they come from (FR-030, PSCP-014).</summary>
internal static class FindingEndpoints
{
    public sealed record ScannerDto(string Name, string? Version, string? Database);

    public sealed record FindingImportDto(Guid Id, Guid ReleaseId, string SourceImportId, string Format, string Status, string DocumentSha256, long Size,
        ScannerDto? Scanner, DateTimeOffset? ScannedAt, Guid? SbomRevisionId, FindingImportCounts? Counts, IReadOnlyList<SbomEndpoints.IssueDto> Errors,
        DateTimeOffset CreatedAt, DateTimeOffset? CompletedAt, Guid JobId, string JobState, string? JobError);

    public sealed record FindingDto(Guid Id, string VulnerabilityId, IReadOnlyList<string> Aliases, string Severity, string Scanner,
        ComponentDto Component, string? AdvisoryUrl, string? SourceFindingId, DateTimeOffset FirstSeenAt, DateTimeOffset LastSeenAt,
        DateTimeOffset? NotReportedSince, int Observations, bool? InCurrentSbom);

    public sealed record ComponentDto(string Name, string Version, string? Purl);

    public sealed record FindingPage(IReadOnlyList<FindingDto> Items, FindingSummary Summary, ProductEndpoints.PageInfo Page);

    private static readonly Role[] Writers = [Role.Administrator, Role.SecurityManager, Role.Operator];

    public static IEndpointRouteBuilder MapFindingEndpoints(this IEndpointRouteBuilder app)
    {
        var limit = app.ServiceProvider.GetRequiredService<StorageOptions>().MaxDocumentBytes;

        app.MapPost("/api/v1/releases/{releaseId:guid}/finding-imports", async (Guid releaseId, string? format, string? importId, HttpRequest request,
                MemberContext member, FindingImports imports, CancellationToken ct) =>
            {
                // PSCP-088: ?format= names a native scanner report; without it the body is findings import v1.
                if (!ScannerReports.Formats.TryGetValue(format ?? "aftory", out var reportFormat))
                {
                    return Problems.Validation("format", $"One of: {string.Join(", ", ScannerReports.Formats.Keys)}.");
                }

                if (importId is not null && reportFormat == FindingReportFormat.Aftory)
                {
                    return Problems.Validation("importId", "Findings import v1 carries its own importId; the parameter is for native scanner reports.");
                }

                var mediaType = request.ContentType?.Split(';')[0].Trim().ToLowerInvariant();
                if (mediaType != FindingImports.MediaType && !(reportFormat == FindingReportFormat.Sarif && mediaType == "application/sarif+json"))
                {
                    return TypedResults.Problem(statusCode: 415, title: "Unsupported media type",
                        detail: "Send the report as application/json (SARIF also as application/sarif+json).");
                }

                var document = await SbomEndpoints.ReadAsync(request.Body, limit, ct);
                if (document is null)
                {
                    return TypedResults.Problem(statusCode: 413, title: "Payload too large", detail: $"A findings import can be at most {limit} bytes.");
                }

                var result = await imports.SubmitAsync(releaseId, document.Value, reportFormat, importId, member.UserId, ct);
                return result.Outcome switch
                {
                    FindingSubmitOutcome.NotFound => Problems.NotFound(),
                    FindingSubmitOutcome.Invalid => TypedResults.ValidationProblem(result.Issues!.GroupBy(i => i.Path).ToDictionary(g => g.Key, g => g.Select(i => i.Message).ToArray())),
                    FindingSubmitOutcome.Conflict => Problems.Conflict(
                        $"The import id \"{result.Import!.Import.SourceImportId}\" was already used for another report. Use a new import id for a new scan."),
                    FindingSubmitOutcome.Duplicate => TypedResults.Ok(ToDto(result.Import!)),
                    _ => TypedResults.Accepted($"/api/v1/finding-imports/{result.Import!.Import.Id}", ToDto(result.Import)),
                };
            })
            .WithName("ImportFindings").WithTags("Findings and assessments").RequireTenant(Writers).WithinProducts()
            .WithMetadata(new RequestSizeLimitAttribute(limit + 1));

        app.MapGet("/api/v1/releases/{releaseId:guid}/finding-imports", async (Guid releaseId, FindingImports imports, CancellationToken ct) =>
                await imports.ImportsAsync(releaseId, ct) is { } list ? TypedResults.Ok(new { items = list.Select(ToDto).ToList() }) : Problems.NotFound())
            .WithName("ListFindingImports").WithTags("Findings and assessments").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/finding-imports/{importId:guid}", async (Guid importId, FindingImports imports, CancellationToken ct) =>
                await imports.FindImportAsync(importId, ct) is { } view ? TypedResults.Ok(ToDto(view)) : Problems.NotFound())
            .WithName("GetFindingImport").WithTags("Findings and assessments").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/finding-imports/{importId:guid}/document", async (Guid importId, MemberContext member, FindingImports imports, AuditLog audit,
                CancellationToken ct) =>
            {
                if (await imports.OpenDocumentAsync(importId, ct) is not { } opened)
                {
                    return Problems.NotFound();
                }

                var (import, stream) = opened;

                // Scanner reports list a customer's exact dependencies and weaknesses: every copy taken out is on record.
                await audit.AppendAsync("findings.downloaded", member.TenantId, Domain.Platform.AuditOutcome.Succeeded, "finding_import", importId.ToString(), ct: ct);
                return TypedResults.Stream(stream, FindingImports.MediaType, $"findings-{import.DocumentSha256[..12]}.json");
            })
            .WithName("DownloadFindingImport").WithTags("Findings and assessments").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/releases/{releaseId:guid}/findings", async (Guid releaseId, string? severity, string? state, string? q, string? cursor, int? limit,
                FindingImports imports, CancellationToken ct) =>
            {
                var take = limit ?? 100;
                if (take is < 1 or > 500)
                {
                    return Problems.Validation("limit", "Between 1 and 500.");
                }

                var skip = 0;
                if (cursor is not null && (Cursor.Decode(cursor, 1) is not [var offset] || !int.TryParse(offset, CultureInfo.InvariantCulture, out skip) || skip < 0))
                {
                    return Problems.Validation("cursor", "Invalid cursor.");
                }

                Severity? bySeverity = null;
                if (severity is not null)
                {
                    if (!Enum.GetValues<Severity>().Any(s => SnakeEnumPublic.ToWire(s) == severity))
                    {
                        return Problems.Validation("severity", "One of critical, high, medium, low, unknown, none.");
                    }

                    bySeverity = Enum.GetValues<Severity>().Single(s => SnakeEnumPublic.ToWire(s) == severity);
                }

                FindingState? byState = state switch
                {
                    "reported" => FindingState.Reported,
                    "not_reported" => FindingState.NotReported,
                    _ => null,
                };
                if (state is not null && byState is null)
                {
                    return Problems.Validation("state", "One of reported, not_reported.");
                }

                if (q is { Length: > 200 })
                {
                    return Problems.Validation("q", "At most 200 characters.");
                }

                if (await imports.FindingsAsync(releaseId, bySeverity, byState, q, skip, take, ct) is not { } found)
                {
                    return Problems.NotFound();
                }

                var (items, summary, filtered) = found;

                var next = skip + items.Count < filtered ? Cursor.Encode((skip + items.Count).ToString(CultureInfo.InvariantCulture)) : null;
                return TypedResults.Ok(new FindingPage(items.Select(ToDto).ToList(), summary, new ProductEndpoints.PageInfo(filtered, next)));
            })
            .WithName("ListFindings").WithTags("Findings and assessments").RequireTenant(Roles.All).WithinProducts();

        return app;
    }

    private static FindingImportDto ToDto(FindingImportView v)
    {
        var i = v.Import;
        return new(i.Id, i.ReleaseId, i.SourceImportId, SnakeEnumPublic.ToWire(i.Format), SnakeEnumPublic.ToWire(i.Status), i.DocumentSha256, i.Size,
            i.ScannerName is null ? null : new ScannerDto(i.ScannerName, i.ScannerVersion, i.ScannerDatabase), i.ScannedAt, i.SbomRevisionId,
            i.Counts is null ? null : JsonSerializer.Deserialize<FindingImportCounts>(i.Counts, JsonSerializerOptions.Web),
            i.Errors is null ? [] : JsonSerializer.Deserialize<List<SbomEndpoints.IssueDto>>(i.Errors, JsonSerializerOptions.Web) ?? [],
            i.CreatedAt, i.CompletedAt, i.JobId, SnakeEnumPublic.ToWire(v.JobState), v.JobError);
    }

    private static FindingDto ToDto(FindingView v)
    {
        var f = v.Finding;
        return new(f.Id, v.VulnerabilityIdentifier, f.Aliases, SnakeEnumPublic.ToWire(f.Severity), f.Scanner,
            new ComponentDto(f.ComponentName, f.ComponentVersion, f.ComponentPurl), f.AdvisoryUrl, f.SourceFindingId, f.FirstSeenAt, f.LastSeenAt,
            f.NotReportedSince, v.Observations, v.InCurrentSbom);
    }
}
