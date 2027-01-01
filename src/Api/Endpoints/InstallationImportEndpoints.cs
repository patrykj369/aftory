// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using System.Text.Json;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Evidence;
using Aftory.Domain.Identity;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Platform;
using Aftory.Infrastructure.InstalledBase;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Aftory.Infrastructure.Reports;
using Microsoft.AspNetCore.Mvc;

namespace Aftory.Api.Endpoints;

/// <summary>CSV or Excel import of the installed base with preview, commit and report (FR-023, PSCP-013).</summary>
internal static class InstallationImportEndpoints
{
    public sealed record FilesDto(bool Customers, bool Installations, bool Nodes, bool Environment);

    public sealed record ImportDto(Guid Id, string Status, FilesDto Files, ImportCounts Rows, int ErrorCount, IReadOnlyList<CsvError> Errors,
        IReadOnlyList<PlannedChange> Changes, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, DateTimeOffset? CompletedAt, Guid? JobId, Guid? SourceId);

    public sealed record CommitAccepted(ImportDto Import, PlatformEndpoints.JobDto Job);

    private static readonly Role[] Writers = [Role.Administrator, Role.SecurityManager, Role.Operator];

    public static IEndpointRouteBuilder MapInstallationImportEndpoints(this IEndpointRouteBuilder app)
    {
        var maxFile = CsvSpec.V1.Format.MaxBytes;

        app.MapPost("/api/v1/installation-imports", async (HttpRequest request, MemberContext member, InstallationImports imports, CancellationToken ct) =>
            {
                var (files, refusal) = await ReadFilesAsync(request, ct);
                if (refusal is not null)
                {
                    return refusal;
                }

                var import = await imports.PreviewAsync(files!, member.UserId, ct);
                return TypedResults.Created($"/api/v1/installation-imports/{import.Id}", ToDto(import, imports));
            })
            .WithName("PreviewInstallationImport").WithTags("Installed base").RequireTenant(Writers)
            .WithMetadata(new RequestSizeLimitAttribute((4 * maxFile) + (64 * 1024)));

        // A CRM, ITSM or CMDB sends the same files (PSCP-064, docs/62). The import is a preview like any upload: a person
        // commits it, unless an administrator set the source to apply previews without errors. Matching stays by external id.
        app.MapPost("/api/v1/integration/installed-base", async (HttpRequest request, SourceContext context, AftoryDbContext db, InstallationImports imports,
                AuditLog audit, CancellationToken ct) =>
            {
                var source = context.Source!;
                if (source.Status != SourceStatus.Active || !source.AllowedKinds.Contains(EvidenceKinds.InstalledBase))
                {
                    audit.Add("installed_base.denied", source.TenantId, AuditOutcome.Denied, "source", source.Id.ToString(),
                        new { status = source.Status.ToString() });
                    await db.SaveChangesAsync(ct);
                    return Problems.Forbidden(source.Status != SourceStatus.Active
                        ? "This source is not active; an administrator has to activate it."
                        : "This source may not send the installed base (allowed kind 'installed-base').");
                }

                var (files, refusal) = await ReadFilesAsync(request, ct);
                if (refusal is not null)
                {
                    return refusal;
                }

                if (await imports.SameFromSourceAsync(source.Id, files!, ct) is { } same)
                {
                    return TypedResults.Ok(ToDto(same, imports));
                }

                var import = await imports.PreviewAsync(files!, null, ct, source.Id);
                if (source.ApplyInstalledBase && import.ErrorCount == 0)
                {
                    var commit = await imports.CommitAsync(import.Id, null, ct);
                    import = commit.Import ?? import;
                }

                return TypedResults.Created($"/api/v1/installation-imports/{import.Id}", ToDto(import, imports));
            })
            .WithName("IntegrationInstalledBase").WithTags("Installed base").RequireSource()
            .WithMetadata(new RequestSizeLimitAttribute((4 * maxFile) + (64 * 1024)));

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

        app.MapGet("/api/v1/installation-imports/templates/{file}", (string file, string? lang) =>
            {
                var workbook = file.EndsWith(".xlsx", StringComparison.Ordinal);
                var name = workbook ? file[..^5] : file.EndsWith(".csv", StringComparison.Ordinal) ? file[..^4] : file;
                if (!CsvSpec.V1.Files.TryGetValue(name, out var spec))
                {
                    return Problems.NotFound();
                }

                if (workbook)
                {
                    return ReportWords.Parse(lang) is { } language
                        ? TypedResults.File(Workbooks.Template(name, spec, CsvSpec.V1.Format.MaxRows, language), Workbooks.ContentType, $"{name}.xlsx")
                        : Problems.Validation("lang", "One of en, pl.");
                }

                var header = string.Join(',', spec.Columns.Select(c => c.Name)) + "\r\n";
                return TypedResults.File(Encoding.UTF8.GetBytes(header), "text/csv; charset=utf-8", $"{name}.csv");
            })
            .WithName("GetCsvTemplate").WithTags("Installed base").RequireTenant(Roles.All).WithinProducts();

        return app;
    }

    /// <summary>The CSV or Excel files of a multipart request, or the refusal: same rules for a person's upload and a CRM's.</summary>
    private static async Task<(Dictionary<string, byte[]>? Files, IResult? Refusal)> ReadFilesAsync(HttpRequest request, CancellationToken ct)
    {
        var maxFile = CsvSpec.V1.Format.MaxBytes;
        if (!request.HasFormContentType)
        {
            return (null, TypedResults.Problem(statusCode: 415, title: "Unsupported media type",
                detail: "Send multipart/form-data with the files customers, installations, nodes and/or environment."));
        }

        IFormCollection form;
        try
        {
            form = await request.ReadFormAsync(ct);
        }
        catch (Exception e) when (e is InvalidDataException or IOException and not BadHttpRequestException)
        {
            return (null, Problems.BadRequest("The form could not be read."));
        }

        var unknown = form.Files.Select(f => f.Name).Concat(form.Keys).Where(n => !CsvSpec.FileNames.Contains(n)).Distinct().ToList();
        if (unknown.Count > 0)
        {
            return (null, Problems.Validation(unknown[0], "Only the files customers, installations, nodes and environment are accepted."));
        }

        if (form.Files.Count == 0)
        {
            return (null, Problems.Validation("files", "Upload at least one of customers, installations, nodes, environment."));
        }

        if (form.Files.GroupBy(f => f.Name).Any(g => g.Count() > 1))
        {
            return (null, Problems.Validation("files", "Each file may be uploaded once."));
        }

        var files = new Dictionary<string, byte[]>();
        foreach (var file in form.Files)
        {
            if (file.Length > maxFile)
            {
                return (null, TypedResults.Problem(statusCode: 413, title: "Payload too large", detail: $"{file.Name}: a file can be at most {maxFile} bytes."));
            }

            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, ct);
            files[file.Name] = buffer.ToArray();
        }

        return (files, null);
    }

    private static string Status(InstallationImport i, InstallationImports imports) =>
        imports.IsExpired(i) ? "expired" : SnakeEnumPublic.ToWire(i.Status);

    private static ImportDto ToDto(InstallationImport i, InstallationImports imports, bool summary = false) =>
        new(i.Id, Status(i, imports), new FilesDto(i.CustomersSha256 is not null, i.InstallationsSha256 is not null, i.NodesSha256 is not null, i.EnvironmentSha256 is not null),
            JsonSerializer.Deserialize<ImportCounts>(i.Counts, JsonSerializerOptions.Web)!, i.ErrorCount,
            summary ? [] : JsonSerializer.Deserialize<List<CsvError>>(i.Errors, JsonSerializerOptions.Web) ?? [],
            summary ? [] : JsonSerializer.Deserialize<List<PlannedChange>>(i.Changes, JsonSerializerOptions.Web) ?? [],
            i.CreatedAt, i.ExpiresAt, i.CompletedAt, i.JobId, i.SourceId);
}
