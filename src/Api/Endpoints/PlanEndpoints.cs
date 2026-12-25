// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using System.Text.Json.Serialization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Domain.Planning;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Planning;

namespace Aftory.Api.Endpoints;

/// <summary>Verification plans of a campaign: computed as a job, explained, and marked stale when inputs change (FR-052/053, PSCP-032).</summary>
internal static class PlanEndpoints
{
    private static readonly Role[] Writers = [Role.Administrator, Role.SecurityManager, Role.Operator];

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record PlanRequestDto(int? MinutesBudget, bool? AllowCustomerContact, bool? AllowOfflineReports);

    public sealed record PlanDto(Guid Id, Guid CampaignId, string Status, int? MinutesBudget, bool AllowCustomerContact, bool AllowOfflineReports,
        Guid? JobId, string? Algorithm, string? Mode, string? HeuristicReason, int? ExpectedMinutes, int? CoveredGaps, int? TotalGaps,
        string? InputDigest, long? ElapsedMs, string? Failure, bool? Stale, DateTimeOffset CreatedAt, Guid? CreatedBy, DateTimeOffset? ComputedAt,
        DateTimeOffset? ApprovedAt, Guid? ApprovedBy, JsonElement? Snapshot, JsonElement? Result);

    public sealed record ApprovalDto(PlanDto Plan, IReadOnlyList<CampaignEndpoints.TaskDto> Tasks, int Created, int Reused);

    public sealed record PlanAccepted(PlanDto Plan, PlatformEndpoints.JobDto Job);

    public sealed record PlanListDto(IReadOnlyList<PlanDto> Items);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record CompanyApprovalRequest(int? MinutesBudget, bool? AllowCustomerContact, bool? AllowOfflineReports, string? InputDigest);

    public sealed record CompanyApprovalDto(Guid PlanId, IReadOnlyList<CampaignEndpoints.TaskDto> Tasks, int Created, int Reused);

    public static IEndpointRouteBuilder MapPlanEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/campaigns/{campaignId:guid}/plans", async (Guid campaignId, PlanRequestDto input, MemberContext member, PlanService plans,
                CancellationToken ct) =>
            {
                var request = new PlanRequest(input.MinutesBudget, input.AllowCustomerContact ?? false, input.AllowOfflineReports ?? false);
                var (outcome, plan, job, detail) = await plans.RequestAsync(campaignId, request, member.UserId, ct);
                return outcome switch
                {
                    PlanOutcome.NotFound => Problems.NotFound(),
                    PlanOutcome.Invalid => Problems.Validation("minutesBudget", detail!),
                    _ => TypedResults.Accepted($"/api/v1/plans/{plan!.Id}", new PlanAccepted(ToDto(plan, null, full: false), PlatformEndpoints.ToDto(job!))),
                };
            })
            .WithName("ComputePlan").WithTags("Planner").RequireTenant(Writers);

        app.MapGet("/api/v1/campaigns/{campaignId:guid}/plans", async Task<IResult> (Guid campaignId, PlanService plans, CancellationToken ct) =>
            await plans.ListAsync(campaignId, ct) is { } list
                ? TypedResults.Ok(new PlanListDto([.. list.Select(p => ToDto(p, null, full: false))]))
                : Problems.NotFound())
            .WithName("ListCampaignPlans").WithTags("Planner").RequireTenant(Roles.All);

        app.MapGet("/api/v1/plans/{planId:guid}", async (Guid planId, PlanService plans, CancellationToken ct) =>
            {
                var plan = await plans.FindAsync(planId, ct);
                return plan is null ? Problems.NotFound() : TypedResults.Ok(ToDto(plan, await plans.IsStaleAsync(plan, ct), full: true));
            })
            .WithName("GetPlan").WithTags("Planner").RequireTenant(Roles.All);

        app.MapPost("/api/v1/plans/{planId:guid}/approve", async (Guid planId, MemberContext member, PlanService plans, CancellationToken ct) =>
            {
                var (outcome, approval) = await plans.ApproveAsync(planId, member.UserId, ct);
                return outcome switch
                {
                    PlanOutcome.NotFound => Problems.NotFound(),
                    PlanOutcome.NotReady => Problems.Conflict("The plan is not computed yet or its computation failed."),
                    PlanOutcome.Stale => Problems.Conflict("The plan is stale: gaps, actions or constraints changed. Compute a new plan and review it."),
                    _ => TypedResults.Ok(new ApprovalDto(ToDto(approval!.Plan, false, full: false),
                        [.. approval.Tasks.Select(CampaignEndpoints.ToDto)], approval.Created, approval.Reused)),
                };
            })
            .WithName("ApprovePlan").WithTags("Planner").RequireTenant(Writers);

        app.MapGet("/api/v1/planner", async (bool? allowCustomerContact, bool? allowOfflineReports, CompanyPlanner planner, CancellationToken ct) =>
                TypedResults.Ok(await planner.FindAsync(allowCustomerContact ?? false, allowOfflineReports ?? false, ct)))
            .WithName("GetCompanyPlanner").WithTags("Planner").RequireTenant(Roles.All);

        app.MapPost("/api/v1/planner/approve", async (CompanyApprovalRequest input, MemberContext member, CompanyPlanner planner, CancellationToken ct) =>
            {
                if (input.MinutesBudget is not (>= 0 and <= PlanService.MaxBudgetMinutes) || input.InputDigest is null)
                {
                    return Problems.Validation(input.InputDigest is null ? "inputDigest" : "minutesBudget",
                        input.InputDigest is null ? "The digest of the plan you looked at." : $"Between 0 and {PlanService.MaxBudgetMinutes}.");
                }

                var (outcome, approval) = await planner.ApproveAsync(input.MinutesBudget.Value, input.AllowCustomerContact ?? false,
                    input.AllowOfflineReports ?? false, input.InputDigest, member.UserId, ct);
                return outcome switch
                {
                    PlanOutcome.Stale => Problems.Conflict("Gaps, actions or constraints changed since you looked. Look at the plan again."),
                    PlanOutcome.NotReady => Problems.Conflict("No check fits this time budget."),
                    _ => TypedResults.Ok(new CompanyApprovalDto(approval!.Plan.Id, [.. approval.Tasks.Select(CampaignEndpoints.ToDto)], approval.Created, approval.Reused)),
                };
            })
            .WithName("ApproveCompanyPlan").WithTags("Planner").RequireTenant(Writers);

        return app;
    }

    private static PlanDto ToDto(CampaignPlan p, bool? stale, bool full) =>
        new(p.Id, p.CampaignId, SnakeEnumPublic.ToWire(p.Status), p.BudgetMinutes, p.AllowCustomerContact, p.AllowOfflineReports, p.JobId, p.Algorithm,
            p.Mode, p.HeuristicReason, p.ExpectedMinutes, p.CoveredGaps, p.TotalGaps, p.InputDigest, p.ElapsedMs, p.Failure, stale, p.CreatedAt,
            p.CreatedBy, p.ComputedAt, p.ApprovedAt, p.ApprovedBy, full ? Element(p.Snapshot) : null, full ? Element(p.Result) : null);

    private static JsonElement? Element(string? json) => json is null ? null : JsonDocument.Parse(json).RootElement.Clone();
}
