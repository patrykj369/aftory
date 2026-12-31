// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Campaigns;
using Aftory.Domain.Identity;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.KnownIssues;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Campaigns;

public sealed record OverviewCampaign(Guid Id, string Title, string Status, string ProductName, SubjectRef Subject, string? VulnerabilityId, int Installations,
    IReadOnlyDictionary<string, int> Totals, int Blocking, int NewInstallations, bool ReviewRequired, int OpenTasks, DateTimeOffset? DueAt,
    DateTimeOffset? NextExpiry);

public sealed record ExpiringResult(Guid CampaignId, SubjectRef Subject, string? VulnerabilityId, Guid InstallationId, string InstallationExternalId, string CustomerName,
    string State, DateTimeOffset ValidUntil);

public sealed record SourceAttention(Guid Id, string Name, string Status, string Issue, DateTimeOffset? LastSeenAt);

public sealed record OverviewResult(IReadOnlyList<OverviewCampaign> Campaigns, bool Truncated, int ClosedCampaigns,
    IReadOnlyDictionary<string, int> Totals, IReadOnlyList<ExpiringResult> Expiring, IReadOnlyList<SourceAttention>? Sources, int FailingJobs,
    int DeadLetteredJobs, DateTimeOffset EvaluatedAt, IReadOnlyList<ReviewRequest> IssueReviews, IReadOnlyList<WaitingIssue> IssuesWaiting);

/// <summary>
/// The start page (docs/04, docs/36): campaigns that need someone, ordered by urgency, with their live state counts,
/// results about to expire, sources that are silent or stopped, and failing jobs. Every number is computed now from
/// the evidence engine, like the campaign screen, never from a cached summary.
/// </summary>
public sealed class Overview(AftoryDbContext db, CampaignClosure closure, IntegrationHealth health, ITenantScope scope, KnownIssueStatements statements, KnownIssueRegistry issues,
    IClock clock)
{
    /// <summary>At most this many campaigns are evaluated for one overview; each one evaluates its whole scope.</summary>
    public const int MaxCampaigns = 25;

    public const int MaxReviews = 20;

    public static readonly TimeSpan ExpiryHorizon = TimeSpan.FromDays(7);

    public Task<OverviewResult> GetAsync(CancellationToken ct) => GetAsync(20, ct);

    /// <summary>The overview with up to <paramref name="expiringLimit"/> expiring results (the notification sweep wants all of them).</summary>
    public async Task<OverviewResult> GetAsync(int expiringLimit, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var all = await db.Campaigns.AsNoTracking().OrderByDescending(c => c.UpdatedAt).ThenByDescending(c => c.Id)
            .Select(c => new { c.Id, c.Status }).ToListAsync(ct);
        // Active campaigns first; closed ones are checked too, because a closed campaign whose closure lapsed needs someone.
        var candidates = all.Where(c => !CampaignClosure.IsClosed(c.Status)).Concat(all.Where(c => CampaignClosure.IsClosed(c.Status))).ToList();
        var openTasks = await db.CampaignTasks.AsNoTracking()
            .Where(t => t.Status == CampaignTaskStatus.Open || t.Status == CampaignTaskStatus.InProgress)
            .GroupBy(t => t.CampaignId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);

        var rows = new List<OverviewCampaign>();
        var expiring = new List<ExpiringResult>();
        var totals = new Dictionary<string, int>();
        foreach (var candidate in candidates.Take(MaxCampaigns))
        {
            if (await closure.CheckAsync(candidate.Id, ct) is not { } found)
            {
                continue;
            }

            var (view, check, _) = found;

            var closed = CampaignClosure.IsClosed(view.Campaign.Status);
            var review = closed && !CampaignClosure.StillHolds(view.Campaign.Status, check);
            if (closed && !review)
            {
                continue;
            }

            var counts = ImpactView.Totals(view.Exposure);
            foreach (var (state, n) in counts)
            {
                totals[state] = totals.GetValueOrDefault(state) + n;
            }

            var soon = view.Exposure.Where(e => e.Result.State is InstallationState.Fixed or InstallationState.NotAffected
                && e.Result.ValidUntil is { } v && v > now && v <= now + ExpiryHorizon).ToList();
            expiring.AddRange(soon.Select(e => new ExpiringResult(view.Campaign.Id, view.Subject.Ref, view.Subject.VulnerabilityId, e.Installation.Installation.Id,
                e.Installation.Installation.ExternalId, e.Installation.CustomerName, SnakeEnumPublic.ToWire(e.Result.State), e.Result.ValidUntil!.Value)));
            rows.Add(new OverviewCampaign(view.Campaign.Id, view.Campaign.Title, SnakeEnumPublic.ToWire(view.Campaign.Status), view.ProductName,
                view.Subject.Ref, view.Subject.VulnerabilityId, view.Exposure.Count, counts, check.Units.Count(u => u.Verdict == ClosureVerdicts.Blocking),
                view.NewInstallations.Count, review, openTasks.GetValueOrDefault(view.Campaign.Id), view.Campaign.DueAt,
                soon.Count > 0 ? soon.Min(e => e.Result.ValidUntil) : null));
        }

        var ordered = rows.OrderByDescending(r => r.ReviewRequired).ThenByDescending(r => r.Status == "reopened")
            // A vulnerability at a customer never waits below a fault without security consequences.
            .ThenByDescending(r => r.VulnerabilityId is not null)
            .ThenByDescending(r => r.Totals.GetValueOrDefault("affected")).ThenBy(r => r.DueAt ?? DateTimeOffset.MaxValue).ThenBy(r => r.Title, StringComparer.Ordinal)
            .ToList();

        // Customers who still have a known issue on a release that was decided to have the fix (docs/114 §7).
        var reviews = (await statements.ToReviewAsync(null, ct)).Take(MaxReviews).ToList();
        var waiting = await issues.WaitingAsync(MaxReviews, ct);
        if (scope.Products is not null)
        {
            // Sources and jobs belong to the whole organisation (PSCP-149): the answer says that it leaves them out, not that all is well.
            return new OverviewResult(ordered, candidates.Count > MaxCampaigns, all.Count(c => CampaignClosure.IsClosed(c.Status)), totals,
                [.. expiring.OrderBy(e => e.ValidUntil).Take(expiringLimit)], null, 0, 0, now, reviews, waiting);
        }

        // The same states the integration status shows (docs/40), limited to those that need someone.
        var sources = (await health.GetAsync(ct)).Sources.Where(h => SourceHealthStates.NeedsAttention(h.State)).Take(50).ToList();
        var jobs = await db.Jobs.AsNoTracking().Where(j => j.State == JobState.Failed || j.State == JobState.DeadLettered)
            .GroupBy(j => j.State).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);

        return new OverviewResult(ordered, candidates.Count > MaxCampaigns, all.Count(c => CampaignClosure.IsClosed(c.Status)), totals,
            [.. expiring.OrderBy(e => e.ValidUntil).Take(expiringLimit)],
            [.. sources.Select(h => new SourceAttention(h.SourceId, h.Name, h.Status,
                h.State == SourceHealthStates.AwaitingFirstContact ? "never_seen" : h.State, h.LastContactAt))],
            jobs.GetValueOrDefault(JobState.Failed), jobs.GetValueOrDefault(JobState.DeadLettered), now, reviews, waiting);
    }
}
