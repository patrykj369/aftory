// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aftory.Domain.Campaigns;
using Aftory.Domain.Planning;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Campaigns;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Planning;

public sealed record CompanyCampaign(Guid Id, string Title, SubjectRef Subject, string? VulnerabilityIdentifier, Guid ProductId, string ProductName,
    DateTimeOffset? DueAt, int Gaps);

/// <summary>A gap of one campaign; <c>ExclusionReasons</c> says why no check covers it when none does.</summary>
public sealed record CompanyGap(Guid Id, Guid CampaignId, Guid InstallationId, string InstallationExternalId, string? NodeExternalId, string Reason,
    string Resolution, bool Coverable, IReadOnlyList<string> ExclusionReasons);

/// <summary>
/// Something a person can do. <c>CampaignId</c> is set only for reviewing assessments: that answers one vulnerability,
/// while looking at a server answers every campaign that waits for it. <c>TaskKey</c> is the candidate id that the
/// plan of a single campaign uses for the same work, so the two never create the same task twice.
/// </summary>
public sealed record CompanyCheck(string Id, string TaskKey, Guid ActionId, string ActionName, int ActionRevision, string ActionType, string OwnerRef,
    Guid? InstallationId, string? InstallationExternalId, Guid? CampaignId, int Minutes, int? WaitHours, bool RequiresCustomerContact,
    IReadOnlyList<Guid> GapIds);

/// <summary>The best selection for a time budget; <c>CheckIds</c> in the order that covers most first.</summary>
public sealed record CompanyPoint(int BudgetMinutes, int Minutes, int Covered, string Mode, IReadOnlyList<string> CheckIds);

public sealed record CompanyPlanView(IReadOnlyList<CompanyCampaign> Campaigns, IReadOnlyList<CompanyGap> Gaps, IReadOnlyList<CompanyCheck> Checks,
    IReadOnlyList<CompanyPoint> Points, int StepMinutes, string InputDigest, int MoreCampaigns, DateTimeOffset EvaluatedAt);

public sealed record CompanyApproval(CompanyPlan Plan, IReadOnlyList<CampaignTask> Tasks, int Created, int Reused);

/// <summary>
/// The gap planner across every running campaign (PSCP-143, docs/99): the same gaps, catalogue and solver as the plan of
/// one campaign (docs/05 §5), but a check that answers several campaigns is paid for once. It answers for a whole range of
/// time budgets at once, so a person can move the time and see what it buys. Nothing here changes a state of evidence.
/// </summary>
public sealed class CompanyPlanner(AftoryDbContext db, CampaignService campaigns, ActionCatalog catalog, AuditLog audit, TenantScope scope, IClock clock)
{
    /// <summary>Campaigns due first are taken; the answer says how many were left out.</summary>
    public const int MaxCampaigns = 50;
    private const int MaxPoints = 40;
    private static readonly int[] Steps = [5, 10, 15, 30, 60, 120, 240, 480, 960, 1920, 4800, 9600, 48_000];
    /// <summary>All budgets together stay within a few seconds even when every search runs out of time.</summary>
    private static readonly SolverOptions PerPoint = new(TimeLimit: TimeSpan.FromMilliseconds(60));

    internal sealed record PlannedSite(GapSite Gap, Guid CampaignId);

    /// <summary>Every running campaign, or only the one named; the same rules, settings and selections either way (PSCP-172).</summary>
    public async Task<CompanyPlanView> FindAsync(bool allowContact, bool allowOffline, Guid? campaignId, CancellationToken ct)
    {
        var running = await db.Campaigns.AsNoTracking()
            .Where(c => (c.Status == CampaignStatus.Open || c.Status == CampaignStatus.Reopened) && (campaignId == null || c.Id == campaignId))
            .OrderBy(c => c.DueAt == null).ThenBy(c => c.DueAt).ThenBy(c => c.Id).Select(c => c.Id).ToListAsync(ct);
        var sites = new List<PlannedSite>();
        var listed = new List<CompanyCampaign>();
        foreach (var id in running.Take(MaxCampaigns))
        {
            if (await campaigns.FindAsync(id, ct) is not { } view)
            {
                continue;
            }

            var own = ActionCatalog.Sites(view).ToList();
            sites.AddRange(own.Select(g => new PlannedSite(g, id)));
            listed.Add(new CompanyCampaign(id, view.Campaign.Title, view.Subject.Ref, view.Subject.VulnerabilityId, view.Campaign.ProductId, view.ProductName, view.Campaign.DueAt, own.Count));
        }

        var (gaps, checks, points, step) = await PlanAsync(sites, allowContact, allowOffline, ct);
        return new CompanyPlanView(listed, gaps, checks, points, step, Digest(gaps, checks, allowContact, allowOffline), Math.Max(0, running.Count - MaxCampaigns),
            clock.UtcNow);
    }

    /// <summary>Checks and selections for any set of gaps; the key says which gaps belong to one vulnerability.</summary>
    internal async Task<(List<CompanyGap> Gaps, List<CompanyCheck> Checks, IReadOnlyList<CompanyPoint> Points, int Step)> PlanAsync(
        IReadOnlyList<PlannedSite> sites, bool allowContact, bool allowOffline, CancellationToken ct)
    {
        var inputs = await catalog.InputsAsync(ct);
        var checks = new List<CompanyCheck>();
        var why = new Dictionary<Guid, SortedSet<string>>();
        // Reviewing an assessment answers one vulnerability, so it is paid for in each campaign; looking at a server is not.
        Add(sites.Where(s => !IsReview(s)).Select(s => s.Gap), null);
        foreach (var group in sites.Where(IsReview).GroupBy(s => s.CampaignId))
        {
            Add(group.Select(s => s.Gap), group.Key);
        }

        var coverable = checks.SelectMany(c => c.GapIds).ToHashSet();
        var gaps = sites.Select(s => new CompanyGap(s.Gap.Gap.Id, s.CampaignId, s.Gap.InstallationId, s.Gap.InstallationExternalId, s.Gap.NodeExternalId,
                s.Gap.Gap.Reason, s.Gap.Gap.Resolution, coverable.Contains(s.Gap.Gap.Id),
                coverable.Contains(s.Gap.Gap.Id) ? [] : [.. why.GetValueOrDefault(s.Gap.Gap.Id) ?? []]))
            .OrderBy(g => g.InstallationExternalId, StringComparer.Ordinal).ThenBy(g => g.NodeExternalId, StringComparer.Ordinal).ThenBy(g => g.Id).ToList();
        var (points, step) = Solve(checks, [.. gaps.Select(g => g.Id)]);
        return (gaps, checks, points, step);

        static bool IsReview(PlannedSite s) => s.Gap.Gap.Resolution is GapResolutions.ApproveAssessment or GapResolutions.ReviseAssessment;

        void Add(IEnumerable<GapSite> of, Guid? campaign)
        {
            var result = CoverageBuilder.Build([.. of], inputs.Actions, inputs.Constraints, inputs.ActiveSources);
            var names = result.Gaps.GroupBy(g => g.InstallationId).ToDictionary(g => g.Key, g => g.First().InstallationExternalId);
            var byId = inputs.Actions.ToDictionary(a => a.Id);
            foreach (var e in result.Exclusions)
            {
                Exclude(e.GapIds, e.Reason);
            }

            foreach (var c in result.Candidates)
            {
                var a = byId[c.ActionId];
                if (a.RequiresCustomerContact && !allowContact)
                {
                    Exclude(c.GapIds, PlanExclusionReasons.CustomerContactNotAllowed);
                }
                else if (a.OfflineReport && !allowOffline)
                {
                    Exclude(c.GapIds, PlanExclusionReasons.OfflineReportNotAllowed);
                }
                else
                {
                    checks.Add(new CompanyCheck(campaign is { } k ? $"{c.Id}@{k:N}" : c.Id, c.Id, a.Id, a.Name, a.Revision,
                        JsonNamingPolicy.SnakeCaseLower.ConvertName(a.Type.ToString()), a.OwnerRef, c.InstallationId,
                        c.InstallationId is { } i ? names[i] : null, campaign, c.Minutes, a.WaitHours, a.RequiresCustomerContact, c.GapIds));
                }
            }
        }

        void Exclude(IEnumerable<Guid> gapIds, string reason)
        {
            foreach (var g in gapIds)
            {
                (why.TryGetValue(g, out var set) ? set : why[g] = new SortedSet<string>(StringComparer.Ordinal)).Add(reason);
            }
        }
    }

    /// <summary>One selection per time budget, from nothing up to the cheapest way to cover all that can be covered.</summary>
    internal static (IReadOnlyList<CompanyPoint> Points, int Step) Solve(IReadOnlyList<CompanyCheck> checks, IReadOnlyList<Guid> gaps)
    {
        var items = checks.Select(c => new SolverItem(c.Id, c.Minutes, c.GapIds)).ToList();
        var whole = PlanSolver.Solve(items, gaps, null);
        var step = Steps.FirstOrDefault(s => whole.Minutes <= s * MaxPoints, Steps[^1]);
        var points = new List<CompanyPoint>();
        for (var budget = 0; budget < whole.Minutes; budget += step)
        {
            var solved = PlanSolver.Solve(items, gaps, budget, PerPoint);
            var point = Point(budget, solved);
            // A selection for less time still fits, so more time is never answered with less.
            points.Add(points.Count > 0 && points[^1].Covered >= point.Covered && (points[^1].Covered > point.Covered || points[^1].Minutes <= point.Minutes)
                ? points[^1] with { BudgetMinutes = budget }
                : point);
        }

        points.Add(Point((whole.Minutes + step - 1) / step * step, whole));
        return (points, step);

        static CompanyPoint Point(int budget, SolverResult r) =>
            new(budget, r.Minutes, r.Covered, r.Mode == SolverMode.Optimal ? "optimal" : "heuristic", [.. r.Steps.Select(s => s.Id)]);
    }

    /// <summary>
    /// Creates the tasks of the selection for this budget. The person approves what they saw: when gaps, actions or
    /// constraints have changed since, nothing is created and they look again.
    /// </summary>
    public async Task<(PlanOutcome Outcome, CompanyApproval? Approval)> ApproveAsync(int budgetMinutes, bool allowContact, bool allowOffline, string digest,
        Guid? campaignId, Guid? actor, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // One approval at a time in the organisation, and none beside the approval of one campaign's plan.
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM aftory.campaigns WHERE tenant_id = {db.CurrentTenantId} AND status IN ('open', 'reopened') ORDER BY id FOR UPDATE", ct);
        var view = await FindAsync(allowContact, allowOffline, campaignId, ct);
        if (!string.Equals(view.InputDigest, digest, StringComparison.Ordinal))
        {
            return (PlanOutcome.Stale, null);
        }

        var point = view.Points.LastOrDefault(p => p.BudgetMinutes <= budgetMinutes) ?? view.Points[0];
        if (point.CheckIds.Count == 0)
        {
            return (PlanOutcome.NotReady, null);
        }

        var checks = view.Checks.ToDictionary(c => c.Id, StringComparer.Ordinal);
        var campaignOf = view.Gaps.ToDictionary(g => g.Id, g => g.CampaignId);
        var order = view.Campaigns.Select((c, i) => (c.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var chosen = point.CheckIds.Select(id => checks[id]).ToList();
        var keys = chosen.Select(c => c.TaskKey).ToList();
        var running = order.Keys.ToList();
        var open = await db.CampaignTasks.Where(t => running.Contains(t.CampaignId) && t.PlanCandidateId != null && keys.Contains(t.PlanCandidateId)
            && (t.Status == CampaignTaskStatus.Open || t.Status == CampaignTaskStatus.InProgress)).ToListAsync(ct);
        var now = clock.UtcNow;
        var tasks = new List<CampaignTask>();
        var created = 0;
        foreach (var check in chosen)
        {
            var answers = check.GapIds.Select(g => campaignOf[g]).Distinct().OrderBy(c => order[c]).ToList();
            if (open.FirstOrDefault(t => t.PlanCandidateId == check.TaskKey && answers.Contains(t.CampaignId)) is { } existing)
            {
                tasks.Add(existing);
                continue;
            }

            var title = check.InstallationExternalId is { } where ? $"{check.ActionName} · {where}" : check.ActionName;
            var task = new CampaignTask
            {
                Id = Guid.CreateVersion7(),
                TenantId = db.CurrentTenantId,
                // One piece of work is one task: it stands in the campaign that is due first.
                CampaignId = answers[0],
                InstallationId = check.InstallationId,
                Type = check.RequiresCustomerContact ? CampaignTaskType.Contact : CampaignTaskType.Verification,
                Title = title.Length <= 200 ? title : title[..200],
                OwnerRef = check.OwnerRef,
                CreatedAt = now,
                CreatedBy = actor,
                UpdatedAt = now,
                PlanCandidateId = check.TaskKey,
            };
            db.CampaignTasks.Add(task);
            tasks.Add(task);
            created++;
        }

        var plan = new CompanyPlan
        {
            Id = Guid.CreateVersion7(),
            TenantId = db.CurrentTenantId,
            BudgetMinutes = budgetMinutes,
            AllowCustomerContact = allowContact,
            AllowOfflineReports = allowOffline,
            Algorithm = PlanSolver.Algorithm,
            Mode = point.Mode,
            ExpectedMinutes = point.Minutes,
            CoveredGaps = point.Covered,
            TotalGaps = view.Gaps.Count,
            InputDigest = view.InputDigest,
            Snapshot = JsonSerializer.Serialize(new { view.EvaluatedAt, view.Campaigns, view.Gaps, view.Checks }, PlanService.Json),
            Result = JsonSerializer.Serialize(new { point.CheckIds, TaskIds = tasks.Select(t => t.Id) }, PlanService.Json),
            ApprovedAt = now,
            ApprovedBy = actor,
        };
        // The tasks go through the limit of the member; the record of what was approved belongs to the whole organisation and
        // a limited member can only write it, never read it back (docs/104 §4).
        await db.SaveChangesAsync(ct);
        using var whole = scope.WholeOrganisation();
        db.CompanyPlans.Add(plan);
        audit.Add("company_plan.approved", plan.TenantId, objectType: "company_plan", objectId: plan.Id.ToString(),
            details: new { campaignId, plan.BudgetMinutes, plan.ExpectedMinutes, plan.CoveredGaps, plan.TotalGaps, created, reused = tasks.Count - created, plan.InputDigest });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (PlanOutcome.Ok, new CompanyApproval(plan, tasks, created, tasks.Count - created));
    }

    /// <summary>Only what can change the selection: names and times stay out, as in the plan of one campaign.</summary>
    private static string Digest(IReadOnlyList<CompanyGap> gaps, IReadOnlyList<CompanyCheck> checks, bool allowContact, bool allowOffline)
    {
        var decisive = new
        {
            gaps = gaps.OrderBy(g => g.Id).Select(g => new { g.Id, g.CampaignId, g.Resolution, g.Coverable }),
            checks = checks.OrderBy(c => c.Id, StringComparer.Ordinal).Select(c => new { c.Id, c.ActionRevision, c.Minutes, gapIds = c.GapIds.Order() }),
            allowContact,
            allowOffline,
        };
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(decisive, PlanService.Json))));
    }
}
