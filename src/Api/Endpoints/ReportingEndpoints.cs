// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Reporting;

namespace Aftory.Api.Endpoints;

/// <summary>
/// Summaries of reports, proposed remediation steps and material for CRA reports, all worked out by rules (PSCP-098,
/// docs/76). Reads like the reports and lists they rest on, so every member may ask, also with AI off; only the wording by
/// a model goes through the AI gateway. Nothing here writes, sends or starts anything.
/// </summary>
internal static class ReportingEndpoints
{
    public static IEndpointRouteBuilder MapReportingEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/report-briefs/{subject}", async (string subject, string? audience, Guid? reportId, string? vulnerabilityId, Guid? productId, Guid? customerId,
                ReportBriefs briefs, CancellationToken ct) =>
            {
                var result = await briefs.ReadAsync(new BriefScope(subject, audience ?? BriefAudiences.Management, reportId, vulnerabilityId, productId, customerId), ct);
                return result switch
                {
                    { Brief: { } brief } => Results.Ok(brief),
                    { NotFound: true } or { Field: "subject" } => Problems.NotFound(),
                    _ => Problems.Validation(result.Field ?? "subject", result.Message ?? "Invalid."),
                };
            })
            .WithName("GetReportBrief").WithTags("Reports").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/campaigns/{campaignId:guid}/remediation-advice", async (Guid campaignId, RemediationAdvisor advisor, CancellationToken ct) =>
                await advisor.ForCampaignAsync(campaignId, ct) is { } advice ? Results.Ok(advice) : Problems.NotFound())
            .WithName("GetCampaignRemediationAdvice").WithTags("Campaigns").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/remediation-advice", async (string? vulnerabilityId, Guid? productId, RemediationAdvisor advisor, CancellationToken ct) =>
                vulnerabilityId is not { Length: > 0 and <= 100 } ? Problems.Validation("vulnerabilityId", "Required, at most 100 characters.")
                : await advisor.ForVulnerabilityAsync(vulnerabilityId, productId, ct) is { } advice ? Results.Ok(advice) : Problems.NotFound())
            .WithName("GetRemediationAdvice").WithTags("Vulnerabilities").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/cra-cases/{caseId:guid}/report-material/{stage}", async (Guid caseId, string stage, CraDrafts drafts, CancellationToken ct) =>
                CraDraftStages.All.Contains(stage) && await drafts.ReadAsync(caseId, stage, ct) is { } draft ? Results.Ok(draft) : Problems.NotFound())
            .WithName("GetCraReportMaterial").WithTags("CRA").RequireTenant(Roles.All).WithinProducts();

        return app;
    }
}
