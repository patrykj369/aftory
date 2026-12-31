// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Campaigns;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Campaigns;
using Aftory.Infrastructure.KnownIssues;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Reporting;
using Aftory.Infrastructure.Reports;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Api.Endpoints;

/// <summary>Campaign reports, stored evaluations and the overview (FR-065, PSCP-035).</summary>
internal static class ReportEndpoints
{
    /// <summary>
    /// Creating a report freezes a snapshot: operator, Security Manager or administrator. Taking an existing report out is
    /// open to every member, a viewer included, since it holds nothing the viewer cannot already read (owner decision
    /// 2026-12-09, docs/47 §6). Every export is audited (T-SEC-04).
    /// </summary>
    private static readonly Role[] Exporters = [Role.Administrator, Role.SecurityManager, Role.Operator];

    private const Role ReportHandlers = Role.Administrator | Role.SecurityManager;

    /// <summary>Sandboxed: no script, no request, no form, no navigation; only the inline print stylesheet.</summary>
    internal const string HtmlPolicy = "sandbox; default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'; form-action 'none'";

    public sealed record ReportDto(Guid Id, Guid CampaignId, string CampaignStatus, int ScopeRevision, int PolicyRevision, DateTimeOffset EvaluatedAt,
        int Installations, string Sha256, DateTimeOffset CreatedAt, Guid? CreatedBy);

    public sealed record ReportListDto(IReadOnlyList<ReportDto> Items);

    public sealed record EvaluationScopeDto(string VulnerabilityId, Guid InstallationId);

    public sealed record EvaluationReasonDto(string Code);

    public sealed record EvaluationInputsDto(IReadOnlyList<Guid> EvidenceIds, IReadOnlyList<Guid> AssessmentIds, IReadOnlyList<Guid> ReleaseIds);

    public sealed record EvaluationDto(Guid Id, EvaluationScopeDto Scope, string State, IReadOnlyList<EvaluationReasonDto> Reasons,
        EvaluationInputsDto Inputs, int PolicyRevision, DateTimeOffset EvaluatedAt, DateTimeOffset? ValidUntil, Guid ReportId, Guid CampaignId);

    /// <summary>What waits beside each menu entry; null when the person may not see that part.</summary>
    public sealed record WaitingDto(Waiting Alerts, Waiting Campaigns, Waiting? Reports, Waiting Cra);

    public sealed record OverviewDto(IReadOnlyList<OverviewCampaign> Campaigns, bool Truncated, int ClosedCampaigns, IReadOnlyDictionary<string, int> Totals,
        IReadOnlyList<ExpiringResult> Expiring, IReadOnlyList<SourceAttention>? Sources, OverviewJobsDto? Jobs, DateTimeOffset EvaluatedAt,
        IReadOnlyList<ReviewRequest> IssueReviews, IReadOnlyList<WaitingIssue> IssuesWaiting);

    public sealed record OverviewJobsDto(int Failing, int DeadLettered);

    public static IEndpointRouteBuilder MapReportEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/campaigns/{campaignId:guid}/reports", async (Guid campaignId, CampaignService campaigns, CampaignReports reports,
                CancellationToken ct) =>
            await campaigns.FindAsync(campaignId, ct) is null
                ? Problems.NotFound()
                : TypedResults.Ok(new ReportListDto([.. (await reports.ListAsync(campaignId, ct)).Select(ToDto)])))
            .WithName("ListCampaignReports").WithTags("Campaigns").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/campaigns/{campaignId:guid}/reports", async (Guid campaignId, MemberContext member, CampaignReports reports,
                CancellationToken ct) =>
            await reports.CreateAsync(campaignId, member.UserId, ct) is { } report
                ? TypedResults.Created($"/api/v1/campaign-reports/{report.Id}", ToDto(report))
                : Problems.NotFound())
            .WithName("CreateCampaignReport").WithTags("Campaigns").RequireTenant(Exporters).WithinProducts();

        app.MapGet("/api/v1/campaign-reports/{reportId:guid}", async (Guid reportId, CampaignReports reports, CancellationToken ct) =>
                await reports.FindAsync(reportId, ct) is { } report ? TypedResults.Ok(ToDto(report)) : Problems.NotFound())
            .WithName("GetCampaignReport").WithTags("Campaigns").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/campaign-reports/{reportId:guid}/export", async (Guid reportId, string? format, string? lang, HttpContext http, CampaignReports reports,
                CancellationToken ct) =>
            {
                ReportFormat? parsed = format switch { "json" => ReportFormat.Json, "csv" => ReportFormat.Csv, "html" => ReportFormat.Html, _ => null };
                if (parsed is null)
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["format"] = ["One of json, csv, html."] });
                }

                if (ReportWords.Parse(lang) is not { } language)
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["lang"] = ["One of en, pl."] });
                }

                if (await reports.FindAsync(reportId, ct) is not { } report)
                {
                    return Problems.NotFound();
                }

                if (await reports.ExportAsync(report, parsed.Value, language, ct) is not { } file)
                {
                    return TypedResults.Problem(statusCode: 500, title: "Report integrity check failed",
                        detail: "The stored report no longer matches its SHA-256 and is not handed out. The attempt is audited.");
                }

                if (parsed == ReportFormat.Html)
                {
                    http.Response.Headers.ContentSecurityPolicy = HtmlPolicy;
                }

                http.Response.Headers["X-Aftory-Report-Sha256"] = report.ContentSha256;
                return TypedResults.File(file.Content, file.ContentType, file.FileName);
            })
            .WithName("ExportCampaignReport").WithTags("Campaigns").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/evaluations/{evaluationId:guid}", async (Guid evaluationId, CampaignReports reports, AftoryDbContext db, CancellationToken ct) =>
            {
                if (await reports.EvaluationAsync(evaluationId, ct) is not { } e)
                {
                    return Problems.NotFound();
                }

                var vulnerability = await db.Vulnerabilities.AsNoTracking().Where(v => v.Id == e.VulnerabilityId).Select(v => v.Identifier).SingleAsync(ct);
                return TypedResults.Ok(new EvaluationDto(e.Id, new EvaluationScopeDto(vulnerability, e.InstallationId), e.State, [new EvaluationReasonDto(e.Reason)],
                    new EvaluationInputsDto(e.InputObservationIds, e.AssessmentIds, e.ReleaseIds), e.PolicyRevision, e.EvaluatedAt, e.ValidUntil, e.ReportId,
                    e.CampaignId));
            })
            .WithName("GetEvaluation").WithTags("Evidence").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/overview", async (Overview overview, CancellationToken ct) =>
            {
                var o = await overview.GetAsync(ct);
                return TypedResults.Ok(new OverviewDto(o.Campaigns, o.Truncated, o.ClosedCampaigns, o.Totals, o.Expiring, o.Sources,
                    o.Sources is null ? null : new OverviewJobsDto(o.FailingJobs, o.DeadLetteredJobs), o.EvaluatedAt, o.IssueReviews, o.IssuesWaiting));
            })
            .WithName("GetOverview").WithTags("Campaigns").RequireTenant(Roles.All).WithinProducts();

        // Reports of vulnerabilities belong to those who handle them (docs/47), so the others get no number for them;
        // nor does somebody limited to products, because a report comes in before anybody knows its product (docs/104).
        app.MapGet("/api/v1/waiting", async (WaitingCounts counts, MemberContext member, CancellationToken ct) =>
            {
                var w = await counts.GetAsync(ct);
                return TypedResults.Ok(new WaitingDto(w.Alerts, w.Campaigns, (member.Roles & ReportHandlers) != 0 && member.Products is null ? w.Reports : null, w.Cra));
            })
            .WithName("GetWaiting").WithTags("Campaigns").RequireTenant(Roles.All).WithinProducts();

        return app;
    }

    private static ReportDto ToDto(CampaignReport r) => new(r.Id, r.CampaignId, SnakeEnumPublic.ToWire(r.CampaignStatus), r.ScopeRevision, r.PolicyRevision,
        r.EvaluatedAt, r.Installations, r.ContentSha256, r.CreatedAt, r.CreatedBy);
}
