// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aftory.Domain.Campaigns;
using Aftory.Domain.Planning;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Planning;

/// <summary>Why a gap stays open in a plan; every one is stated, never hidden (FR-052).</summary>
public static class UncoveredReasons
{
    /// <summary>No action in the catalogue covers it, or every one is excluded by the catalogue or a constraint.</summary>
    public const string NoCandidate = "no_candidate";
    /// <summary>Only actions the plan settings ruled out (customer contact, offline report) could cover it.</summary>
    public const string ExcludedByPlanSettings = "excluded_by_plan_settings";
    /// <summary>An action could cover it, but not within the minute budget together with better choices.</summary>
    public const string OverBudget = "over_budget";
}

public static class PlanExclusionReasons
{
    public const string CustomerContactNotAllowed = "customer_contact_not_allowed";
    public const string OfflineReportNotAllowed = "offline_report_not_allowed";
}

public sealed record PlanRequest(int? BudgetMinutes, bool AllowCustomerContact, bool AllowOfflineReports);

public sealed record PlanGap(Guid Id, Guid InstallationId, string InstallationExternalId, string? NodeExternalId, string Reason, string Resolution);

public sealed record PlanCandidate(string Id, Guid ActionId, string ActionName, int ActionRevision, string ActionType, string OwnerRef, Guid? InstallationId,
    int Minutes, int? WaitHours, bool RequiresCustomerContact, bool OfflineReport, IReadOnlyList<Guid> GapIds);

public sealed record PlanExclusion(Guid ActionId, string ActionName, Guid? InstallationId, string Reason, IReadOnlyList<Guid> GapIds);

/// <summary>The frozen input of a plan: what the solver saw, with costs as they were (docs/33).</summary>
public sealed record PlanSnapshot(string VulnerabilityIdentifier, long PolicyRevision, DateTimeOffset EvaluatedAt, IReadOnlyList<PlanGap> Gaps,
    IReadOnlyList<PlanCandidate> Candidates, IReadOnlyList<PlanExclusion> Exclusions);

public sealed record PlanStep(int Order, string CandidateId, Guid ActionId, string ActionName, Guid? InstallationId, int Minutes, int? WaitHours,
    IReadOnlyList<Guid> NewGapIds, IReadOnlyList<string> AlternativeCandidateIds);

public sealed record PlanUncovered(Guid GapId, string Reason, IReadOnlyList<string> ExclusionReasons);

public sealed record PlanResult(IReadOnlyList<PlanStep> Steps, IReadOnlyList<PlanUncovered> Uncovered, long Nodes);

public enum PlanOutcome
{
    Ok = 1,
    NotFound,
    Invalid,
    NotReady,
    Stale,
}

/// <summary>An approved plan with the open tasks that carry out its steps: created now, or already there from an earlier approval.</summary>
public sealed record PlanApproval(CampaignPlan Plan, IReadOnlyList<CampaignTask> Tasks, int Created, int Reused);

/// <summary>
/// Plans for a campaign (FR-052/053, docs/33): a request freezes nothing yet and queues the computation; the job
/// takes the current coverage, applies the plan settings, solves and stores input, digest and explanation together.
/// A plan whose input digest no longer matches the current coverage is stale (FR-055); it is never rewritten.
/// </summary>
public sealed class PlanService(AftoryDbContext db, ActionCatalog catalog, JobScheduler jobs, AuditLog audit, IClock clock)
{
    public const string JobType = "plan.compute";
    public const int MaxBudgetMinutes = 1_000_000;

    private Guid Tenant => db.CurrentTenantId;

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web);

    public async Task<(PlanOutcome Outcome, CampaignPlan? Plan, Job? Job, string? Detail)> RequestAsync(Guid campaignId, PlanRequest request, Guid? actor,
        CancellationToken ct)
    {
        if (request.BudgetMinutes is < 0 or > MaxBudgetMinutes)
        {
            return (PlanOutcome.Invalid, null, null, $"Between 0 and {MaxBudgetMinutes}, or omitted for no budget.");
        }

        if (!await db.Campaigns.AnyAsync(c => c.Id == campaignId, ct))
        {
            return (PlanOutcome.NotFound, null, null, null);
        }

        var plan = new CampaignPlan
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            CampaignId = campaignId,
            BudgetMinutes = request.BudgetMinutes,
            AllowCustomerContact = request.AllowCustomerContact,
            AllowOfflineReports = request.AllowOfflineReports,
            CreatedAt = clock.UtcNow,
            CreatedBy = actor,
        };
        var job = await jobs.EnqueueAsync(Tenant, JobType, new { planId = plan.Id }, ct: ct);
        plan.JobId = job.Id;
        db.CampaignPlans.Add(plan);
        audit.Add("plan.requested", Tenant, objectType: "campaign_plan", objectId: plan.Id.ToString(),
            details: new { campaignId, request.BudgetMinutes, request.AllowCustomerContact, request.AllowOfflineReports });
        await db.SaveChangesAsync(ct);
        return (PlanOutcome.Ok, plan, job, null);
    }

    /// <summary>Plans of one campaign, newest first; null when the campaign is not in this organisation.</summary>
    public async Task<List<CampaignPlan>?> ListAsync(Guid campaignId, CancellationToken ct) =>
        await db.Campaigns.AsNoTracking().AnyAsync(c => c.Id == campaignId, ct)
            ? await db.CampaignPlans.AsNoTracking().Where(p => p.CampaignId == campaignId).OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id).ToListAsync(ct)
            : null;

    public Task<CampaignPlan?> FindAsync(Guid planId, CancellationToken ct) =>
        db.CampaignPlans.AsNoTracking().SingleOrDefaultAsync(p => p.Id == planId, ct);

    /// <summary>True when the current coverage under the plan's settings differs from what the plan was computed on.</summary>
    public async Task<bool?> IsStaleAsync(CampaignPlan plan, CancellationToken ct)
    {
        if (plan.Status != PlanStatus.Ready || plan.InputDigest is null)
        {
            return null;
        }

        var coverage = await catalog.CoverageAsync(plan.CampaignId, ct);
        return coverage is null || Problem.From(coverage, plan.AllowCustomerContact, plan.AllowOfflineReports).Digest != plan.InputDigest;
    }

    /// <summary>Runs the computation of a queued plan. Idempotent: a plan that is no longer computing is left as it is.</summary>
    public async Task ComputeAsync(Guid planId, CancellationToken ct)
    {
        var plan = await db.CampaignPlans.SingleAsync(p => p.Id == planId, ct);
        if (plan.Status != PlanStatus.Computing)
        {
            return;
        }

        var coverage = await catalog.CoverageAsync(plan.CampaignId, ct);
        if (coverage is null)
        {
            plan.Status = PlanStatus.Failed;
            plan.Failure = "The campaign no longer exists.";
            plan.ComputedAt = clock.UtcNow;
            await db.SaveChangesAsync(ct);
            return;
        }

        var problem = Problem.From(coverage, plan.AllowCustomerContact, plan.AllowOfflineReports);
        var clockStart = Stopwatch.StartNew();
        var solved = PlanSolver.Solve(problem.Items, [.. problem.Snapshot.Gaps.Select(g => g.Id)], plan.BudgetMinutes);
        clockStart.Stop();

        plan.Status = PlanStatus.Ready;
        plan.Algorithm = PlanSolver.Algorithm;
        plan.Mode = solved.Mode == SolverMode.Optimal ? "optimal" : "heuristic";
        plan.HeuristicReason = solved.HeuristicReason;
        plan.ExpectedMinutes = solved.Minutes;
        plan.CoveredGaps = solved.Covered;
        plan.TotalGaps = problem.Snapshot.Gaps.Count;
        plan.InputDigest = problem.Digest;
        plan.Snapshot = JsonSerializer.Serialize(problem.Snapshot, Json);
        plan.Result = JsonSerializer.Serialize(Explain(problem, solved), Json);
        plan.ElapsedMs = clockStart.ElapsedMilliseconds;
        plan.ComputedAt = clock.UtcNow;
        Platform.AftoryMetrics.Plan(plan.Mode, plan.HeuristicReason, plan.ElapsedMs.Value);
        audit.Add("plan.computed", plan.TenantId, objectType: "campaign_plan", objectId: plan.Id.ToString(),
            details: new { plan.Mode, plan.CoveredGaps, plan.TotalGaps, plan.ExpectedMinutes, plan.InputDigest });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Approves a ready, current plan and creates one task per step (FR-054). A step that already has an open task in the
    /// campaign, from this plan or an identical earlier one, reuses it; approving again creates nothing. A stale plan
    /// is refused: it needs a new computation and review first (FR-055). Tasks never change any evidence state.
    /// </summary>
    public async Task<(PlanOutcome Outcome, PlanApproval? Approval)> ApproveAsync(Guid planId, Guid? actor, CancellationToken ct)
    {
        var campaignId = await db.CampaignPlans.Where(p => p.Id == planId).Select(p => (Guid?)p.CampaignId).SingleOrDefaultAsync(ct);
        if (campaignId is null)
        {
            return (PlanOutcome.NotFound, null);
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // One approval at a time per campaign, so two approvals cannot both create the same step's task.
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM aftory.campaigns WHERE id = {campaignId} FOR UPDATE", ct);
        var plan = await db.CampaignPlans.SingleAsync(p => p.Id == planId, ct);
        if (plan.Status != PlanStatus.Ready || plan.Result is null || plan.Snapshot is null)
        {
            return (PlanOutcome.NotReady, null);
        }

        var result = JsonSerializer.Deserialize<PlanResult>(plan.Result, Json)!;
        var snapshot = JsonSerializer.Deserialize<PlanSnapshot>(plan.Snapshot, Json)!;
        var stepIds = result.Steps.Select(s => s.CandidateId).ToList();
        var open = await db.CampaignTasks.Where(t => t.CampaignId == plan.CampaignId && t.PlanCandidateId != null && stepIds.Contains(t.PlanCandidateId)
                && (t.Status == CampaignTaskStatus.Open || t.Status == CampaignTaskStatus.InProgress))
            .ToDictionaryAsync(t => t.PlanCandidateId!, StringComparer.Ordinal, ct);
        if (plan.ApprovedAt is not null)
        {
            return (PlanOutcome.Ok, new PlanApproval(plan, [.. stepIds.Where(open.ContainsKey).Select(id => open[id])], 0, open.Count));
        }

        if (await IsStaleAsync(plan, ct) != false)
        {
            return (PlanOutcome.Stale, null);
        }

        var now = clock.UtcNow;
        var candidates = snapshot.Candidates.ToDictionary(c => c.Id, StringComparer.Ordinal);
        var installations = snapshot.Gaps.GroupBy(g => g.InstallationId).ToDictionary(g => g.Key, g => g.First().InstallationExternalId);
        var tasks = new List<CampaignTask>();
        var created = 0;
        foreach (var step in result.Steps)
        {
            if (open.TryGetValue(step.CandidateId, out var existing))
            {
                tasks.Add(existing);
                continue;
            }

            var c = candidates[step.CandidateId];
            var where = c.InstallationId is { } i && installations.TryGetValue(i, out var externalId) ? $" · {externalId}" : "";
            var title = $"{c.ActionName}{where}";
            var task = new CampaignTask
            {
                Id = Guid.CreateVersion7(),
                TenantId = plan.TenantId,
                CampaignId = plan.CampaignId,
                InstallationId = c.InstallationId,
                Type = c.RequiresCustomerContact ? CampaignTaskType.Contact : CampaignTaskType.Verification,
                Title = title.Length <= 200 ? title : title[..200],
                OwnerRef = c.OwnerRef,
                CreatedAt = now,
                CreatedBy = actor,
                UpdatedAt = now,
                PlanId = plan.Id,
                PlanCandidateId = c.Id,
            };
            db.CampaignTasks.Add(task);
            tasks.Add(task);
            created++;
        }

        plan.ApprovedAt = now;
        plan.ApprovedBy = actor;
        audit.Add("plan.approved", plan.TenantId, objectType: "campaign_plan", objectId: plan.Id.ToString(),
            details: new { plan.CampaignId, created, reused = tasks.Count - created, plan.InputDigest });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (PlanOutcome.Ok, new PlanApproval(plan, tasks, created, tasks.Count - created));
    }

    private static PlanResult Explain(Problem problem, SolverResult solved)
    {
        var candidates = problem.Snapshot.Candidates.ToDictionary(c => c.Id, StringComparer.Ordinal);
        var chosen = solved.Steps.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var steps = solved.Steps.Select((s, i) =>
        {
            var c = candidates[s.Id];
            // Other candidates that would also have covered this step's new gaps: shows the choice was not the only one.
            var alternatives = problem.Snapshot.Candidates.Where(o => !chosen.Contains(o.Id) && o.GapIds.Intersect(s.NewGapIds).Any())
                .Select(o => o.Id).Order(StringComparer.Ordinal).ToList();
            return new PlanStep(i + 1, c.Id, c.ActionId, c.ActionName, c.InstallationId, c.Minutes, c.WaitHours, s.NewGapIds, alternatives);
        }).ToList();

        var uncovered = solved.UncoveredGapIds.Select(g =>
        {
            var reasons = problem.Snapshot.Exclusions.Where(e => e.GapIds.Contains(g)).Select(e => e.Reason).Distinct().Order(StringComparer.Ordinal).ToList();
            var reason = problem.Snapshot.Candidates.Any(c => c.GapIds.Contains(g)) ? UncoveredReasons.OverBudget
                : reasons.Any(r => r is PlanExclusionReasons.CustomerContactNotAllowed or PlanExclusionReasons.OfflineReportNotAllowed)
                    ? UncoveredReasons.ExcludedByPlanSettings
                    : UncoveredReasons.NoCandidate;
            return new PlanUncovered(g, reason, reasons);
        }).ToList();
        return new PlanResult(steps, uncovered, solved.Nodes);
    }

    /// <summary>The solver input under the plan settings, its snapshot and a digest of everything that decides the result.</summary>
    internal sealed record Problem(PlanSnapshot Snapshot, IReadOnlyList<SolverItem> Items, string Digest)
    {
        public static Problem From(CampaignCoverage coverage, bool allowContact, bool allowOffline)
        {
            var result = coverage.Result;
            var actions = coverage.Actions;
            var gaps = result.Gaps.Select(g => new PlanGap(g.Gap.Id, g.InstallationId, g.InstallationExternalId, g.NodeExternalId, g.Gap.Reason, g.Gap.Resolution))
                .ToList();
            var candidates = new List<PlanCandidate>();
            var exclusions = result.Exclusions.Select(e => new PlanExclusion(e.ActionId, actions[e.ActionId].Name, e.InstallationId, e.Reason, e.GapIds)).ToList();
            foreach (var c in result.Candidates)
            {
                var a = actions[c.ActionId];
                var reason = a.RequiresCustomerContact && !allowContact ? PlanExclusionReasons.CustomerContactNotAllowed
                    : a.OfflineReport && !allowOffline ? PlanExclusionReasons.OfflineReportNotAllowed
                    : null;
                if (reason is not null)
                {
                    exclusions.Add(new PlanExclusion(a.Id, a.Name, c.InstallationId, reason, c.GapIds));
                    continue;
                }

                candidates.Add(new PlanCandidate(c.Id, a.Id, a.Name, a.Revision, SnakeWire(a.Type), a.OwnerRef, c.InstallationId, c.Minutes, a.WaitHours,
                    a.RequiresCustomerContact, a.OfflineReport, c.GapIds));
            }

            var snapshot = new PlanSnapshot(coverage.VulnerabilityIdentifier, coverage.PolicyRevision, coverage.EvaluatedAt, gaps, candidates, exclusions);
            var items = candidates.Select(c => new SolverItem(c.Id, c.Minutes, c.GapIds)).ToList();
            // Timestamps and names stay out of the digest: only what can change the plan makes it stale.
            var decisive = new
            {
                gaps = gaps.Select(g => new { g.Id, g.Resolution }).OrderBy(g => g.Id),
                candidates = candidates.Select(c => new { c.Id, c.ActionRevision, c.Minutes, gapIds = c.GapIds.Order() }).OrderBy(c => c.Id, StringComparer.Ordinal),
                exclusions = exclusions.Select(e => new { e.ActionId, e.InstallationId, e.Reason, gapIds = e.GapIds.Order() })
                    .OrderBy(e => e.ActionId).ThenBy(e => e.InstallationId).ThenBy(e => e.Reason, StringComparer.Ordinal),
                allowContact,
                allowOffline,
            };
            var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(decisive, Json))));
            return new Problem(snapshot, items, digest);
        }

        private static string SnakeWire(ActionType type) => JsonNamingPolicy.SnakeCaseLower.ConvertName(type.ToString());
    }
}

public sealed class PlanComputeHandler(PlanService plans) : IJobHandler
{
    public string Type => PlanService.JobType;

    public Task HandleAsync(Job job, CancellationToken ct) =>
        plans.ComputeAsync(JsonDocument.Parse(job.Payload).RootElement.GetProperty("planId").GetGuid(), ct);
}
