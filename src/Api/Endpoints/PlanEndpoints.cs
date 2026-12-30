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
    public sealed record CompanyApprovalRequest(int? MinutesBudget, bool? AllowCustomerContact, bool? AllowOfflineReports, string? InputDigest, Guid? CampaignId);

    public sealed record CompanyApprovalDto(Guid PlanId, IReadOnlyList<CampaignEndpoints.TaskDto> Tasks, int Created, int Reused);

    public sealed record DrillComponentsDto(IReadOnlyList<DrillComponent> Items);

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
            .WithName("ComputePlan").WithTags("Planner").RequireTenant(Writers).WithinProducts();

        app.MapGet("/api/v1/campaigns/{campaignId:guid}/plans", async Task<IResult> (Guid campaignId, PlanService plans, CancellationToken ct) =>
            await plans.ListAsync(campaignId, ct) is { } list
                ? TypedResults.Ok(new PlanListDto([.. list.Select(p => ToDto(p, null, full: false))]))
                : Problems.NotFound())
            .WithName("ListCampaignPlans").WithTags("Planner").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/plans/{planId:guid}", async (Guid planId, PlanService plans, CancellationToken ct) =>
            {
                var plan = await plans.FindAsync(planId, ct);
                return plan is null ? Problems.NotFound() : TypedResults.Ok(ToDto(plan, await plans.IsStaleAsync(plan, ct), full: true));
            })
            .WithName("GetPlan").WithTags("Planner").RequireTenant(Roles.All).WithinProducts();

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
            .WithName("ApprovePlan").WithTags("Planner").RequireTenant(Writers).WithinProducts();

        app.MapGet("/api/v1/planner", async (bool? allowCustomerContact, bool? allowOfflineReports, Guid? campaignId, CompanyPlanner planner,
                CancellationToken ct) => TypedResults.Ok(await planner.FindAsync(allowCustomerContact ?? false, allowOfflineReports ?? false, campaignId, ct)))
            .WithName("GetCompanyPlanner").WithTags("Planner").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/planner/approve", async (CompanyApprovalRequest input, MemberContext member, CompanyPlanner planner, CancellationToken ct) =>
            {
                if (input.MinutesBudget is not (>= 0 and <= PlanService.MaxBudgetMinutes) || input.InputDigest is null)
                {
                    return Problems.Validation(input.InputDigest is null ? "inputDigest" : "minutesBudget",
                        input.InputDigest is null ? "The digest of the plan you looked at." : $"Between 0 and {PlanService.MaxBudgetMinutes}.");
                }

                // The plan of the whole organisation is not for somebody limited to products; one campaign they see is (docs/104).
                if (input.CampaignId is null && member.Products is not null)
                {
                    return Problems.Forbidden("Your access is limited to chosen products. Approve the plan of one campaign.");
                }

                var (outcome, approval) = await planner.ApproveAsync(input.MinutesBudget.Value, input.AllowCustomerContact ?? false,
                    input.AllowOfflineReports ?? false, input.InputDigest, input.CampaignId, member.UserId, ct);
                return outcome switch
                {
                    PlanOutcome.Stale => Problems.Conflict("Gaps, actions or constraints changed since you looked. Look at the plan again."),
                    PlanOutcome.NotReady => Problems.Conflict("No check fits this time budget."),
                    _ => TypedResults.Ok(new CompanyApprovalDto(approval!.Plan.Id, [.. approval.Tasks.Select(CampaignEndpoints.ToDto)], approval.Created, approval.Reused)),
                };
            })
            .WithName("ApproveCompanyPlan").WithTags("Planner").RequireTenant(Writers).WithinProducts();

        app.MapGet("/api/v1/drill/components", async (string? search, Drills drills, CancellationToken ct) =>
                search is { Length: > 200 } ? Problems.Validation("search", "At most 200 characters.")
                    : TypedResults.Ok(new DrillComponentsDto(await drills.ComponentsAsync(search, 50, ct))))
            .WithName("ListDrillComponents").WithTags("Planner").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/drill", async (string? ecosystem, string? name, string? introduced, string? fixedIn, bool? allowCustomerContact,
                bool? allowOfflineReports, Drills drills, CancellationToken ct) =>
            {
                var question = new DrillQuestion(ecosystem?.Trim() ?? "", name?.Trim() ?? "", Text(introduced), Text(fixedIn));
                if (!Aftory.Domain.Advisories.PackageUrl.KnownEcosystems.Contains(question.Ecosystem))
                {
                    return Problems.Validation("ecosystem", $"One of {string.Join(", ", Aftory.Domain.Advisories.PackageUrl.KnownEcosystems.Order())}.");
                }

                if (question.Name.Length is 0 or > 200)
                {
                    return Problems.Validation("name", "The name of a component, up to 200 characters.");
                }

                foreach (var (field, version) in new[] { ("introduced", question.Introduced), ("fixedIn", question.Fixed) })
                {
                    if (version is null)
                    {
                        continue;
                    }

                    // Ecosystems without an implemented order cannot take a range (docs/68 §3); the whole component can still be drilled.
                    if (version.Length > 100 || Aftory.Domain.Advisories.PackageVersions.Compare("ECOSYSTEM", question.Ecosystem, version, version) is null)
                    {
                        return Problems.Validation(field, "Not a version this ecosystem can compare. Leave it empty to take every version.");
                    }
                }

                return TypedResults.Ok(await drills.RunAsync(question, allowCustomerContact ?? false, allowOfflineReports ?? false, ct));
            })
            .WithName("RunDrill").WithTags("Planner").RequireTenant(Roles.All).WithinProducts();

        return app;
    }

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static PlanDto ToDto(CampaignPlan p, bool? stale, bool full) =>
        new(p.Id, p.CampaignId, SnakeEnumPublic.ToWire(p.Status), p.BudgetMinutes, p.AllowCustomerContact, p.AllowOfflineReports, p.JobId, p.Algorithm,
            p.Mode, p.HeuristicReason, p.ExpectedMinutes, p.CoveredGaps, p.TotalGaps, p.InputDigest, p.ElapsedMs, p.Failure, stale, p.CreatedAt,
            p.CreatedBy, p.ComputedAt, p.ApprovedAt, p.ApprovedBy, full ? Element(p.Snapshot) : null, full ? Element(p.Result) : null);

    private static JsonElement? Element(string? json) => json is null ? null : JsonDocument.Parse(json).RootElement.Clone();
}
