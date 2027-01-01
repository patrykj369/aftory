// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json.Serialization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Domain.TechnicalFiles;
using Aftory.Infrastructure.Communications;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Aftory.Infrastructure.TechnicalFiles;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aftory.Api.Endpoints;

/// <summary>
/// Technical documentation and readiness of a release (PSCP-102, docs/83). Every member reads and takes packages out;
/// Administrator, Security Manager and Operator add documents and create packages; only Administrator and Security
/// Manager state that a point does not apply or withdraw a document.
/// </summary>
internal static class TechnicalFileEndpoints
{
    private static readonly Role[] Writers = [Role.Administrator, Role.SecurityManager, Role.Operator];
    private static readonly string[] Fields = ["documentId", "form", "kind", "scope", "title", "note", "date", "url"];

    public sealed record ItemDto(string Code, string Reference, string State, string Reason, int? Count, int? Exploited, DateTimeOffset? Date, IReadOnlyList<Guid> Documents);

    public sealed record VersionDto(Guid Id, int Version, string Form, string Title, string? FileName, long? FileSize, string? Sha256, string? Url, string? Note, DateOnly? DocumentDate,
        DateTimeOffset CreatedAt, string? CreatedByName);

    public sealed record DocumentDto(Guid Id, string Kind, string Scope, VersionDto Current, IReadOnlyList<VersionDto> Versions);

    public sealed record PackageDto(Guid Id, int Number, string Language, int Files, long Size, int Missing, int Attention, string ManifestSha256, DateTimeOffset CreatedAt,
        string? CreatedByName);

    public sealed record OverviewDto(Guid ReleaseId, DateTimeOffset EvaluatedAt, IReadOnlyList<ItemDto> Items, IReadOnlyList<DocumentDto> Documents, IReadOnlyList<PackageDto> Packages,
        long MaxFileBytes, IReadOnlyList<string> FileTypes);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record PackageBody(string? Language);

    public static IEndpointRouteBuilder MapTechnicalFileEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/releases/{releaseId:guid}/technical-file", async (Guid releaseId, TechnicalFileService files, CancellationToken ct) =>
                await files.OverviewAsync(releaseId, ct) is { } overview ? TypedResults.Ok(ToDto(overview, files)) : Problems.NotFound())
            .WithName("GetTechnicalFile").WithTags("Technical documentation").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/releases/{releaseId:guid}/technical-documents", async (Guid releaseId, HttpRequest request, MemberContext member, TechnicalFileService files,
                CancellationToken ct) =>
            {
                if (!request.HasFormContentType)
                {
                    return TypedResults.Problem(statusCode: 415, title: "Unsupported media type", detail: "Send multipart/form-data.");
                }

                IFormCollection form;
                try
                {
                    form = await request.ReadFormAsync(ct);
                }
                catch (Exception e) when (e is InvalidDataException or IOException and not BadHttpRequestException)
                {
                    return Problems.BadRequest("The form could not be read.");
                }

                if (form.Keys.FirstOrDefault(k => !Fields.Contains(k)) is { } unknown)
                {
                    return Problems.Validation(unknown, "Unknown field.");
                }

                if (form.Keys.FirstOrDefault(k => form[k].Count > 1) is { } repeated)
                {
                    return Problems.Validation(repeated, "The field may be given once.");
                }

                if (form.Files.Count > 1 || form.Files.Any(f => f.Name != "file"))
                {
                    return Problems.Validation("file", "At most one file, in the field \"file\".");
                }

                Guid? documentId = null;
                if (Value(form, "documentId") is { } text)
                {
                    if (!Guid.TryParse(text, out var parsed))
                    {
                        return Problems.Validation("documentId", "Not an id.");
                    }

                    documentId = parsed;
                }

                var file = form.Files.Count == 1 ? form.Files[0] : null;
                await using var content = file?.OpenReadStream();
                var input = new TechnicalDocumentInput(documentId, Value(form, "form"), Value(form, "kind"), Value(form, "scope"), Value(form, "title"), Value(form, "note"),
                    Value(form, "date"), Value(form, "url"), file?.FileName, content);
                var mayDecide = (member.Roles & (Role.Administrator | Role.SecurityManager)) != 0;
                var result = await files.AddAsync(releaseId, input, mayDecide, member.UserId, ct);
                return result.Outcome == NoticeOutcome.Ok
                    ? TypedResults.Created($"/api/v1/releases/{releaseId}/technical-file", ToDto((await files.OverviewAsync(releaseId, ct))!, files))
                    : Refuse(result);
            })
            .WithName("AddTechnicalDocument").WithTags("Technical documentation").RequireTenant(Writers).WithinProducts();

        app.MapGet("/api/v1/technical-documents/{technicalDocumentId:guid}/file", async (Guid technicalDocumentId, HttpContext http, TechnicalFileService files,
                CancellationToken ct) =>
            {
                try
                {
                    if (await files.OpenAsync(technicalDocumentId, ct) is not { } file)
                    {
                        return Problems.NotFound();
                    }

                    http.Response.Headers["X-Aftory-Document-Sha256"] = file.Sha256;
                    return TypedResults.Stream(file.Content, "application/octet-stream", file.FileName);
                }
                catch (DocumentIntegrityException)
                {
                    return Damaged();
                }
            })
            .WithName("GetTechnicalDocumentFile").WithTags("Technical documentation").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/releases/{releaseId:guid}/technical-files", async (Guid releaseId, PackageBody body, MemberContext member, TechnicalFileService files,
                CancellationToken ct) =>
            {
                var result = await files.CreatePackageAsync(releaseId, body.Language, member.UserId, ct);
                return result is { Outcome: NoticeOutcome.Ok, Value: { } file }
                    ? TypedResults.Created($"/api/v1/technical-files/{file.Id}/download", ToDto(file, null))
                    : Refuse(result);
            })
            .WithName("CreateTechnicalFile").WithTags("Technical documentation").RequireTenant(Writers).WithinProducts();

        app.MapGet("/api/v1/technical-files/{technicalFileId:guid}/download", async (Guid technicalFileId, TechnicalFileService files, CancellationToken ct) =>
            {
                try
                {
                    return await files.DownloadAsync(technicalFileId, ct) is { } download
                        ? TypedResults.Stream(download.Content, "application/zip", download.FileName)
                        : Problems.NotFound();
                }
                catch (DocumentIntegrityException)
                {
                    return Damaged();
                }
            })
            .WithName("DownloadTechnicalFile").WithTags("Technical documentation").RequireTenant(Roles.All).WithinProducts();

        return app;
    }

    private static string? Value(IFormCollection form, string name) => string.IsNullOrWhiteSpace(form[name]) ? null : form[name].ToString();

    private static ProblemHttpResult Damaged() => TypedResults.Problem(statusCode: 500, title: "Integrity check failed",
        detail: "A stored file is missing or no longer matches its SHA-256, so it is not handed out.");

    private static IResult Refuse<T>(NoticeResult<T> result) => result.Outcome switch
    {
        NoticeOutcome.NotFound => Problems.NotFound(),
        NoticeOutcome.Invalid => Problems.Validation(result.Field ?? "body", result.Detail ?? "Invalid."),
        NoticeOutcome.Forbidden => Problems.Forbidden(result.Detail ?? "Not allowed."),
        _ => Problems.Conflict(result.Detail ?? "Conflict."),
    };

    private static OverviewDto ToDto(TechnicalFileOverview o, TechnicalFileService files)
    {
        VersionDto Version(TechnicalDocument d) => new(d.Id, d.Version, SnakeEnumPublic.ToWire(d.Form), d.Title, d.FileName, d.FileSize, d.FileSha256, d.Url, d.Note, d.DocumentDate, d.CreatedAt,
            Name(d.CreatedBy, o.Names));
        return new(o.ReleaseId, o.EvaluatedAt,
            [.. o.Items.Select(i => new ItemDto(i.Code, i.Reference, SnakeEnumPublic.ToWire(i.State), i.Reason, i.Count, i.Exploited, i.Date, i.Documents ?? []))],
            [.. o.Documents.Select(d => new DocumentDto(d.Current.DocumentId, SnakeEnumPublic.ToWire(d.Current.Kind), d.Current.ReleaseId is null ? "product" : "release", Version(d.Current),
                [.. d.Versions.Select(Version)]))],
            [.. o.Packages.Select(p => ToDto(p, o.Names))], files.MaxFileBytes, TechnicalDocuments.Extensions);
    }

    private static PackageDto ToDto(TechnicalFile f, IReadOnlyDictionary<Guid, string>? names) =>
        new(f.Id, f.Number, f.Language, f.Files, f.Size, f.Missing, f.Attention, f.ManifestSha256, f.CreatedAt, Name(f.CreatedBy, names));

    private static string? Name(Guid? user, IReadOnlyDictionary<Guid, string>? names) => user is { } id ? names?.GetValueOrDefault(id) : null;
}
