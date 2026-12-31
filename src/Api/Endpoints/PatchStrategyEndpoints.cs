// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Campaigns;
using Aftory.Infrastructure.Reports;
using Aftory.Infrastructure.Strategies;

namespace Aftory.Api.Endpoints;

/// <summary>Where to release a fix and whom it reaches: comparisons, decisions and their tasks (FR-122 to FR-130, docs/116).</summary>
internal static class PatchStrategyEndpoints
{
    public sealed record TasksBody(bool? Backports, List<Guid>? InstallationIds, string? Lang, string? PreviewSha256);

    // DataChanged null: the reader sees other products than the author did, so Aftory cannot tell.
    public sealed record SummaryDto(Guid Id, Guid ProductId, string ProductName, SubjectRef Subject, string Title, string InputSha256, string Sha256, bool? DataChanged, DateTimeOffset CreatedAt,
        string? CreatedByName);

    public sealed record DecisionDto(Guid Id, Guid ComparisonId, string? ComparisonTitle, Guid CampaignId, string StrategyKey, string? StrategyName, string? Template, string Reason, bool WasRecommended,
        Guid? ReplacesId, DateTimeOffset CreatedAt, string? CreatedByName);

    public sealed record ComparisonDto(SummaryDto Summary, PatchDocument Document, IReadOnlyList<DecisionDto> Decisions, Guid? RunningCampaignId);

    public sealed record ApprovedDto(DecisionDto Decision, Guid CampaignId, bool CampaignCreated, int TargetsSet, int Waiting, int OutsideCampaign);

    private static readonly Role[] Writers = [Role.Administrator, Role.SecurityManager, Role.Operator];

    private static readonly Role[] Approvers = [Role.Administrator, Role.SecurityManager];

    public static IEndpointRouteBuilder MapPatchStrategyEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/patch-strategies/preview", async (PatchRequest body, HttpResponse response, PatchStrategyService strategies, CancellationToken ct) =>
                Revisions.Answer(response, await strategies.PreviewAsync(body, ct), TypedResults.Ok))
            .WithName("PreviewPatchStrategies").WithTags("Patch strategies").RequireTenant(Writers).WithinProducts();

        app.MapPost("/api/v1/patch-strategies", async (PatchRequest body, HttpResponse response, MemberContext member, PatchStrategyService strategies, CancellationToken ct) =>
                Revisions.Answer(response, await strategies.SaveAsync(body, member.UserId, ct), v => TypedResults.Created($"/api/v1/patch-strategies/{v.Summary.Comparison.Id}", ToDto(v))))
            .WithName("SavePatchComparison").WithTags("Patch strategies").RequireTenant(Writers).WithinProducts();

        app.MapGet("/api/v1/patch-strategies", async (Guid? productId, string? vulnerabilityId, Guid? knownIssueId, PatchStrategyService strategies, CancellationToken ct) =>
                TypedResults.Ok((await strategies.ListAsync(productId, vulnerabilityId, knownIssueId, ct)).Select(ToDto).ToList()))
            .WithName("ListPatchComparisons").WithTags("Patch strategies").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/patch-strategies/{comparisonId:guid}", async (Guid comparisonId, PatchStrategyService strategies, CancellationToken ct) =>
                await strategies.FindAsync(comparisonId, ct) is { } v ? TypedResults.Ok(ToDto(v)) : Problems.NotFound())
            .WithName("GetPatchComparison").WithTags("Patch strategies").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/patch-strategies/{comparisonId:guid}/export", async (Guid comparisonId, string? format, string? lang, HttpResponse response, PatchStrategyService strategies,
                CancellationToken ct) =>
            {
                if (format is not ("json" or "csv" or "html" or "pdf"))
                {
                    return Problems.Validation("format", "One of json, csv, html, pdf.");
                }

                if (ReportWords.Parse(lang) is not { } language)
                {
                    return Problems.Validation("lang", "One of en, pl.");
                }

                if (await strategies.ShaAsync(comparisonId, ct) is not { } sha256)
                {
                    return Problems.NotFound();
                }

                if (await strategies.ExportAsync(comparisonId, format, language, ct) is not { } file)
                {
                    return TypedResults.Problem(statusCode: 500, title: "Comparison integrity check failed",
                        detail: "The stored comparison no longer matches its SHA-256 and is not handed out. The attempt is audited.");
                }

                if (format == "html")
                {
                    response.Headers.ContentSecurityPolicy = ReportEndpoints.HtmlPolicy;
                }

                response.Headers["X-Aftory-Report-Sha256"] = sha256;
                return TypedResults.File(file.Content, file.ContentType, file.FileName);
            })
            .WithName("ExportPatchComparison").WithTags("Patch strategies").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/patch-strategies/{comparisonId:guid}/approve", async (Guid comparisonId, PatchApproval body, HttpResponse response, MemberContext member, PatchStrategyService strategies,
                CancellationToken ct) =>
                Revisions.Answer(response, await strategies.ApproveAsync(comparisonId, body, member.UserId, ct), a => TypedResults.Ok(new ApprovedDto(ToDto(a.Decision), a.CampaignId, a.CampaignCreated, a.TargetsSet, a.Waiting, a.OutsideCampaign))))
            .WithName("ApprovePatchStrategy").WithTags("Patch strategies").RequireTenant(Approvers).WithinProducts();

        app.MapGet("/api/v1/campaigns/{campaignId:guid}/patch-decisions", async (Guid campaignId, PatchStrategyService strategies, CancellationToken ct) =>
                await strategies.ForCampaignAsync(campaignId, ct) is { } list ? TypedResults.Ok(list.Select(ToDto).ToList()) : Problems.NotFound())
            .WithName("ListPatchDecisions").WithTags("Patch strategies").RequireTenant(Roles.All).WithinProducts();

        // Without previewSha256 nothing is saved: the answer is the list that a second call confirms.
        app.MapPost("/api/v1/patch-decisions/{decisionId:guid}/tasks", async (Guid decisionId, TasksBody body, HttpResponse response, MemberContext member, PatchStrategyService strategies,
                CancellationToken ct) =>
                ReportWords.Parse(body.Lang) is not { } language ? Problems.Validation("lang", "One of en, pl.")
                    : Revisions.Answer(response, await strategies.TasksAsync(decisionId, body.Backports == true, body.InstallationIds, language, body.PreviewSha256, member.UserId, ct), TypedResults.Ok))
            .WithName("AddPatchDecisionTasks").WithTags("Patch strategies").RequireTenant(Writers).WithinProducts();

        return app;
    }

    private static SummaryDto ToDto(PatchComparisonSummary s) => new(s.Comparison.Id, s.Comparison.ProductId, s.ProductName, s.Subject, s.Comparison.Title, s.Comparison.InputSha256, s.Comparison.Sha256,
        s.DataChanged, s.Comparison.CreatedAt, s.CreatedByName);

    private static DecisionDto ToDto(PatchDecisionView d) => new(d.Decision.Id, d.Decision.ComparisonId, d.ComparisonTitle, d.Decision.CampaignId, d.Decision.StrategyKey, d.StrategyName, d.Template,
        d.Decision.Reason, d.Decision.WasRecommended, d.Decision.ReplacesId, d.Decision.CreatedAt, d.CreatedByName);

    private static ComparisonDto ToDto(PatchComparisonView v) => new(ToDto(v.Summary), v.Document, [.. v.Decisions.Select(ToDto)], v.RunningCampaignId);
}
