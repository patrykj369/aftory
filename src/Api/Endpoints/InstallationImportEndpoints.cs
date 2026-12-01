// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using System.Text.Json;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Domain.InstalledBase;
using Aftory.Infrastructure.InstalledBase;
using Aftory.Infrastructure.Persistence.Configurations;
using Microsoft.AspNetCore.Mvc;

namespace Aftory.Api.Endpoints;

/// <summary>CSV import of the installed base with preview, commit and report (FR-023, PSCP-013).</summary>
internal static class InstallationImportEndpoints
{
    public sealed record FilesDto(bool Customers, bool Installations, bool Nodes);

    public sealed record ImportDto(Guid Id, string Status, FilesDto Files, ImportCounts Rows, int ErrorCount, IReadOnlyList<CsvError> Errors,
        IReadOnlyList<PlannedChange> Changes, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, DateTimeOffset? CompletedAt, Guid? JobId);

    public sealed record CommitAccepted(ImportDto Import, PlatformEndpoints.JobDto Job);

    private static readonly Role[] Writers = [Role.Administrator, Role.SecurityManager, Role.Operator];

    public static IEndpointRouteBuilder MapInstallationImportEndpoints(this IEndpointRouteBuilder app)
    {
        var maxFile = CsvSpec.V1.Format.MaxBytes;

        app.MapPost("/api/v1/installation-imports", async (HttpRequest request, MemberContext member, InstallationImports imports, CancellationToken ct) =>
            {
                if (!request.HasFormContentType)
                {
                    return TypedResults.Problem(statusCode: 415, title: "Unsupported media type",
                        detail: "Send multipart/form-data with the files customers, installations and/or nodes.");
                }

                var form = await request.ReadFormAsync(ct);
                var unknown = form.Files.Select(f => f.Name).Concat(form.Keys).Where(n => !CsvSpec.FileNames.Contains(n)).Distinct().ToList();
                if (unknown.Count > 0)
                {
                    return Problems.Validation(unknown[0], "Only the files customers, installations and nodes are accepted.");
                }

                if (form.Files.Count == 0)
                {
                    return Problems.Validation("files", "Upload at least one of customers, installations, nodes.");
                }

                if (form.Files.GroupBy(f => f.Name).Any(g => g.Count() > 1))
                {
                    return Problems.Validation("files", "Each file may be uploaded once.");
                }

                var files = new Dictionary<string, byte[]>();
                foreach (var file in form.Files)
                {
                    if (file.Length > maxFile)
                    {
                        return TypedResults.Problem(statusCode: 413, title: "Payload too large", detail: $"{file.Name}: a file can be at most {maxFile} bytes.");
                    }

                    using var buffer = new MemoryStream();
                    await file.CopyToAsync(buffer, ct);
                    files[file.Name] = buffer.ToArray();
                }

                var import = await imports.PreviewAsync(files, member.UserId, ct);
                return TypedResults.Created($"/api/v1/installation-imports/{import.Id}", ToDto(import, imports));
            })
            .WithName("PreviewInstallationImport").WithTags("Installed base").RequireTenant(Writers)
            .WithMetadata(new RequestSizeLimitAttribute((3 * maxFile) + (64 * 1024)));

        app.MapGet("/api/v1/installation-imports", async (InstallationImports imports, CancellationToken ct) =>
                TypedResults.Ok(new { items = (await imports.RecentAsync(ct)).Select(i => ToDto(i, imports, summary: true)).ToList() }))
            .WithName("ListInstallationImports").WithTags("Installed base").RequireTenant(Roles.All);

        app.MapGet("/api/v1/installation-imports/{importId:guid}", async (Guid importId, InstallationImports imports, CancellationToken ct) =>
                await imports.FindAsync(importId, ct) is { } import ? TypedResults.Ok(ToDto(import, imports)) : Problems.NotFound())
            .WithName("GetInstallationImport").WithTags("Installed base").RequireTenant(Roles.All);

        app.MapPost("/api/v1/installation-imports/{importId:guid}/commit", async (Guid importId, MemberContext member, InstallationImports imports, CancellationToken ct) =>
            {
                var result = await imports.CommitAsync(importId, member.UserId, ct);
                return result.Outcome switch
                {
                    CommitOutcome.NotFound => Problems.NotFound(),
                    CommitOutcome.HasErrors => Problems.Conflict("The preview has row errors. Fix the files and upload them again; nothing was written."),
                    CommitOutcome.Expired => Problems.Conflict("The preview has expired. Upload the files again to see the current changes."),
                    CommitOutcome.Finished => Problems.Conflict($"This import is already {Status(result.Import!, imports)}."),
                    _ => TypedResults.Accepted($"/api/v1/jobs/{result.Job!.Id}", new CommitAccepted(ToDto(result.Import!, imports), PlatformEndpoints.ToDto(result.Job))),
                };
            })
            .WithName("CommitInstallationImport").WithTags("Installed base").RequireTenant(Writers);

        app.MapGet("/api/v1/installation-imports/templates/{file}", (string file) =>
            {
                var name = file.EndsWith(".csv", StringComparison.Ordinal) ? file[..^4] : file;
                if (!CsvSpec.V1.Files.TryGetValue(name, out var spec))
                {
                    return Problems.NotFound();
                }

                var header = string.Join(',', spec.Columns.Select(c => c.Name)) + "\r\n";
                return TypedResults.File(Encoding.UTF8.GetBytes(header), "text/csv; charset=utf-8", $"{name}.csv");
            })
            .WithName("GetCsvTemplate").WithTags("Installed base").RequireTenant(Roles.All);

        return app;
    }

    private static string Status(InstallationImport i, InstallationImports imports) =>
        imports.IsExpired(i) ? "expired" : SnakeEnumPublic.ToWire(i.Status);

    private static ImportDto ToDto(InstallationImport i, InstallationImports imports, bool summary = false) =>
        new(i.Id, Status(i, imports), new FilesDto(i.CustomersSha256 is not null, i.InstallationsSha256 is not null, i.NodesSha256 is not null),
            JsonSerializer.Deserialize<ImportCounts>(i.Counts, JsonSerializerOptions.Web)!, i.ErrorCount,
            summary ? [] : JsonSerializer.Deserialize<List<CsvError>>(i.Errors, JsonSerializerOptions.Web) ?? [],
            summary ? [] : JsonSerializer.Deserialize<List<PlannedChange>>(i.Changes, JsonSerializerOptions.Web) ?? [],
            i.CreatedAt, i.ExpiresAt, i.CompletedAt, i.JobId);
}
