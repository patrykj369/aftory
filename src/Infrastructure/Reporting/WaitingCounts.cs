// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Alerts;
using Aftory.Domain.Campaigns;
using Aftory.Domain.Cra;
using Aftory.Domain.Intake;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Reporting;

/// <summary>What waits in one part of the menu: how much, and how much of it is urgent or late.</summary>
public sealed record Waiting(int Count, int Urgent);

public sealed record WaitingCountsView(Waiting Alerts, Waiting Campaigns, Waiting Reports, Waiting Cra);

/// <summary>
/// The numbers beside the menu entries (PSCP-144). Plain counts of open records and passed deadlines, so every page can
/// ask for them; the state of evidence is not evaluated here.
/// </summary>
public sealed class WaitingCounts(AftoryDbContext db, IClock clock)
{
    /// <summary>More open cases than anybody works on at once; their clocks are read one by one.</summary>
    private const int MaxCases = 200;

    public async Task<WaitingCountsView> GetAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var alerts = await db.SecurityAlerts.AsNoTracking().Where(a => a.State == AlertState.New)
            .GroupBy(a => a.Priority == AlertPriority.Immediate).Select(g => new { Urgent = g.Key, Count = g.Count() }).ToListAsync(ct);
        var campaigns = await db.Campaigns.AsNoTracking().Where(c => c.Status == CampaignStatus.Open || c.Status == CampaignStatus.Reopened)
            .GroupBy(c => c.DueAt != null && c.DueAt < now).Select(g => new { Urgent = g.Key, Count = g.Count() }).ToListAsync(ct);
        var reports = await db.VulnerabilityReports.AsNoTracking()
            .Where(r => !db.ReportSteps.Any(s => s.ReportId == r.Id && s.Type == ReportStepType.Closed))
            .OrderBy(r => r.DecideBy).Take(MaxCases).ToListAsync(ct);
        var reportIds = reports.Select(r => r.Id).ToList();
        var answers = (await db.ReportSteps.AsNoTracking().Where(s => reportIds.Contains(s.ReportId)).ToListAsync(ct)).ToLookup(s => s.ReportId);
        var cases = await db.CraCases.AsNoTracking().Where(c => !db.CraSteps.Any(s => s.CaseId == c.Id && s.Type == CraStepType.Closed))
            .OrderBy(c => c.OpenedAt).Take(MaxCases).ToListAsync(ct);
        var ids = cases.Select(c => c.Id).ToList();
        var steps = (await db.CraSteps.AsNoTracking().Where(s => ids.Contains(s.CaseId)).ToListAsync(ct)).ToLookup(s => s.CaseId);
        var late = cases.Count(c => CraDeadlines.Compute(c, [.. steps[c.Id].OrderBy(s => s.OccurredAt).ThenBy(s => s.RecordedAt).ThenBy(s => s.Id)], now).NextDueAt < now);
        return new WaitingCountsView(
            new Waiting(alerts.Sum(a => a.Count), alerts.Where(a => a.Urgent).Sum(a => a.Count)),
            new Waiting(campaigns.Sum(c => c.Count), campaigns.Where(c => c.Urgent).Sum(c => c.Count)),
            new Waiting(reports.Count, reports.Count(r => ReportClocks.Compute(r, answers[r.Id], now).NextDueAt < now)),
            new Waiting(cases.Count, late));
    }
}
