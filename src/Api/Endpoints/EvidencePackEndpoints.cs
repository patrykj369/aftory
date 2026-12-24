// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Campaigns;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Campaigns;
using Aftory.Infrastructure.Reports;

namespace Aftory.Api.Endpoints;

/// <summary>Customer evidence packs: one snapshot per customer in JSON, CSV, HTML and PDF (PSCP-084, docs/53).</summary>
internal static class EvidencePackEndpoints
{
    /// <summary>Same split as campaign reports (docs/47 §6): creating freezes a snapshot, taking one out is open to every member.</summary>
    private static readonly Role[] Exporters = [Role.Administrator, Role.SecurityManager, Role.Operator];

    public sealed record EvidencePackDto(Guid Id, Guid CustomerId, int Campaigns, int Installations, string Sha256, DateTimeOffset CreatedAt,
        Guid? CreatedBy);

    public sealed record EvidencePackListDto(IReadOnlyList<EvidencePackDto> Items);

    public static IEndpointRouteBuilder MapEvidencePackEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/customers/{customerId:guid}/evidence-packs", async (Guid customerId, EvidencePacks packs, CancellationToken ct) =>
                await packs.CustomerExistsAsync(customerId, ct)
                    ? TypedResults.Ok(new EvidencePackListDto([.. (await packs.ListAsync(customerId, ct)).Select(ToDto)]))
                    : Problems.NotFound())
            .WithName("ListEvidencePacks").WithTags("Installed base").RequireTenant(Roles.All);

        app.MapPost("/api/v1/customers/{customerId:guid}/evidence-packs", async (Guid customerId, MemberContext member, EvidencePacks packs,
                CancellationToken ct) =>
            await packs.CreateAsync(customerId, member.UserId, ct) is { } pack
                ? TypedResults.Created($"/api/v1/evidence-packs/{pack.Id}", ToDto(pack))
                : Problems.NotFound())
            .WithName("CreateEvidencePack").WithTags("Installed base").RequireTenant(Exporters);

        app.MapGet("/api/v1/evidence-packs/{packId:guid}", async (Guid packId, EvidencePacks packs, CancellationToken ct) =>
                await packs.FindAsync(packId, ct) is { } pack ? TypedResults.Ok(ToDto(pack)) : Problems.NotFound())
            .WithName("GetEvidencePack").WithTags("Installed base").RequireTenant(Roles.All);

        app.MapGet("/api/v1/evidence-packs/{packId:guid}/export", async (Guid packId, string? format, string? lang, HttpContext http, EvidencePacks packs,
                CancellationToken ct) =>
            {
                PackFormat? parsed = format switch
                {
                    "json" => PackFormat.Json,
                    "csv" => PackFormat.Csv,
                    "html" => PackFormat.Html,
                    "pdf" => PackFormat.Pdf,
                    _ => null,
                };
                if (parsed is null)
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["format"] = ["One of json, csv, html, pdf."] });
                }

                if (ReportWords.Parse(lang) is not { } language)
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["lang"] = ["One of en, pl."] });
                }

                if (await packs.FindAsync(packId, ct) is not { } pack)
                {
                    return Problems.NotFound();
                }

                if (await packs.ExportAsync(pack, parsed.Value, language, ct) is not { } file)
                {
                    return TypedResults.Problem(statusCode: 500, title: "Evidence pack integrity check failed",
                        detail: "The stored pack no longer matches its SHA-256 and is not handed out. The attempt is audited.");
                }

                if (parsed == PackFormat.Html)
                {
                    http.Response.Headers.ContentSecurityPolicy = ReportEndpoints.HtmlPolicy;
                }

                http.Response.Headers["X-Aftory-Report-Sha256"] = pack.ContentSha256;
                return TypedResults.File(file.Content, file.ContentType, file.FileName);
            })
            .WithName("ExportEvidencePack").WithTags("Installed base").RequireTenant(Roles.All);

        return app;
    }

    private static EvidencePackDto ToDto(CustomerEvidencePack p) =>
        new(p.Id, p.CustomerId, p.Campaigns, p.Installations, p.ContentSha256, p.CreatedAt, p.CreatedBy);
}
