// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Advisories;
using Aftory.Domain.Alerts;
using Aftory.Domain.Identity;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aftory.Infrastructure.Alerts;

/// <summary>The organisation's response times and what they mean for its open alerts now (PSCP-148, docs/102).</summary>
public sealed class AlertDeadlineService(AftoryDbContext db, ITenantScope scope, AuditLog audit, IClock clock)
{
    public const int MaxHours = 8760;

    public async Task<ResponseTargets?> TargetsAsync(CancellationToken ct) => await db.ResponseTargets.AsNoTracking().SingleOrDefaultAsync(ct);

    public async Task<AlertResult<ResponseTargets>> SetTargetsAsync(IReadOnlyList<ResponseTarget>? targets, int? revision, Guid actor, CancellationToken ct)
    {
        if (targets is null || targets.Select(t => t.Priority).Distinct().Count() != targets.Count)
        {
            return new(AlertOutcome.Invalid, null, "items", "At most one entry per priority; an empty list switches the deadlines off.");
        }

        foreach (var target in targets)
        {
            var hours = Enum.GetValues<DeadlineStep>().Select(target.Hours).OfType<int>().ToList();
            if (hours.Exists(h => h is < 1 or > MaxHours) || !hours.SequenceEqual(hours.Order()))
            {
                return new(AlertOutcome.Invalid, null, "items",
                    $"{AlertWire.Priority(target.Priority)}: 1 to {MaxHours} hours, and no step due before the one it follows (acknowledge, assess, close).");
            }
        }

        var row = await db.ResponseTargets.SingleOrDefaultAsync(ct);
        if ((row?.Revision ?? 0) != (revision ?? 0))
        {
            return new(AlertOutcome.Conflict, row, null, $"The response times changed meanwhile: revision {row?.Revision ?? 0} is current.");
        }

        if (row is null)
        {
            row = new() { TenantId = scope.TenantId!.Value, Revision = 0 };
            db.ResponseTargets.Add(row);
        }

        row.Targets = [.. targets.Where(t => t.AcknowledgeHours is not null || t.AssessHours is not null || t.CloseHours is not null).OrderBy(t => t.Priority)];
        row.Revision++;
        row.UpdatedAt = clock.UtcNow;
        row.UpdatedBy = actor;
        audit.Add("response_targets.changed", row.TenantId, objectType: "response_targets", objectId: row.TenantId.ToString(), details: new { row.Targets, row.Revision });
        await db.SaveChangesAsync(ct);
        return new(AlertOutcome.Ok, row);
    }

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<AlertDeadline>>> OfAsync(IReadOnlyCollection<SecurityAlert> alerts, CancellationToken ct)
    {
        var targets = (await TargetsAsync(ct))?.Targets ?? [];
        var open = alerts.Where(a => a.State != AlertState.Resolved).ToList();
        if (targets.Count == 0 || open.Count == 0)
        {
            return new Dictionary<Guid, IReadOnlyList<AlertDeadline>>();
        }

        var assessed = await AssessedAsync(open, ct);
        return open.ToDictionary(a => a.Id, a => Deadlines.Of(a, targets, assessed.Contains(a.Id), clock.UtcNow));
    }

    /// <summary>Alerts whose every matched release has an approved decision other than "unknown", by the rule that counts everywhere.</summary>
    private async Task<HashSet<Guid>> AssessedAsync(List<SecurityAlert> alerts, CancellationToken ct)
    {
        var advisories = alerts.Select(a => a.AdvisoryId).Distinct().ToList();
        var scopes = (await (from m in db.AdvisoryMatches.AsNoTracking()
                             where advisories.Contains(m.AdvisoryId)
                                   && (m.State == AdvisoryMatchState.Matched || m.State == AdvisoryMatchState.Confirmed || m.State == AdvisoryMatchState.Candidate)
                             join r in db.Releases.AsNoTracking() on m.ReleaseId equals r.Id
                             select new { m.AdvisoryId, r.ProductId, m.ReleaseId }).Distinct().ToListAsync(ct))
            .ToLookup(x => (x.AdvisoryId, x.ProductId), x => x.ReleaseId);
        var names = alerts.Select(a => a.VulnerabilityId).Distinct().ToList();
        var ids = await db.Vulnerabilities.AsNoTracking().Where(v => names.Contains(v.Identifier)).ToDictionaryAsync(v => v.Identifier, v => v.Id, ct);
        var decisions = await new JoinedVulnerabilities(db).AssessmentsAsync(ids.Values, [.. scopes.SelectMany(s => s).Distinct()], ct);
        return [.. alerts.Where(a => ids.TryGetValue(a.VulnerabilityId, out var id) && scopes[(a.AdvisoryId, a.ProductId)] is var releases && releases.Any()
            && releases.All(r => decisions.TryGetValue((id, r), out var d) && d.Decided)).Select(a => a.Id)];
    }
}

/// <summary>
/// Says once that a deadline is near and once that it has passed (docs/102 §3), to whoever answers for the alert. The history
/// of the alert remembers what was said, so a second run or a second worker says nothing again.
/// </summary>
public sealed class AlertDeadlineMonitor(AftoryDbContext db, ITenantScope scope, AlertDeadlineService deadlines, AlertRouter router, IClock clock)
{
    public async Task<int> RunAsync(CancellationToken ct)
    {
        if (await deadlines.TargetsAsync(ct) is not { Targets.Count: > 0 } targets)
        {
            return 0;
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"alerts:" + scope.TenantId!.Value.ToString("N")}, 0))", ct);
        var alerts = await db.SecurityAlerts.Where(a => a.State != AlertState.Resolved).ToListAsync(ct);
        var due = await deadlines.OfAsync(alerts, ct);
        var ids = due.Where(d => d.Value.Any(x => x.State is DeadlineState.Near or DeadlineState.Missed)).Select(d => d.Key).ToList();
        if (ids.Count == 0)
        {
            return 0;
        }

        var said = (await db.SecurityAlertEvents.AsNoTracking().Where(e => ids.Contains(e.AlertId) && (e.Kind == "deadline_near" || e.Kind == "deadline_missed"))
            .Select(e => new { e.AlertId, e.Kind, e.Note, e.At }).ToListAsync(ct)).ToLookup(e => e.AlertId);
        var now = clock.UtcNow;
        var audience = await AlertAudience.LoadAsync(db, now, ct);
        var count = 0;
        foreach (var alert in alerts.Where(a => ids.Contains(a.Id)))
        {
            foreach (var deadline in due[alert.Id].Where(d => d.State is DeadlineState.Near or DeadlineState.Missed))
            {
                var missed = deadline.State == DeadlineState.Missed;
                var step = SnakeEnumPublic.ToWire(deadline.Step);
                var kind = missed ? "deadline_missed" : "deadline_near";
                if (said[alert.Id].Any(e => e.Kind == kind && e.Note == step && e.At >= Deadlines.From(alert, deadline.Step)))
                {
                    continue;
                }

                AlertEvaluator.Record(db, alert, kind, now, null, step);
                count++;
                // Deadlines that had passed before the organisation set any are marked, not sent: nobody could have met them.
                if (!missed || deadline.DueAt > targets.UpdatedAt)
                {
                    await router.RouteAsync(alert, kind, AlertRouter.DeadlineStage(deadline.Step, missed), null, ct, chosen: People(audience, alert, missed, now));
                }
            }
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return count;
    }

    /// <summary>Near: the owner, or the person on call. Missed: the owner and the lead. Nobody of them: those who run the organisation's security.</summary>
    private static IReadOnlyList<Guid> People(AlertAudience audience, SecurityAlert alert, bool missed, DateTimeOffset now)
    {
        var owner = alert.OwnerId is { } o && audience.IsActive(o) ? [o] : Array.Empty<Guid>();
        var team = alert.TeamId is { } t && (missed || owner.Length == 0) ? audience.Of(t, missed ? TeamReach.Lead : TeamReach.OnCall, now) : [];
        List<Guid> people = [.. owner.Concat(team).Distinct()];
        return people.Count > 0 ? people : audience.People(new(0, ["administrator", "security-manager"], [], [], false, TeamReach.OnCall), null, now);
    }
}

/// <summary>Looks at the deadlines of every organisation that set any.</summary>
public sealed partial class AlertDeadlineSweep(IServiceScopeFactory scopes, ILogger<AlertDeadlineSweep> logger)
{
    public async Task<int> SweepAsync(CancellationToken ct)
    {
        List<Guid> tenants;
        await using (var scope = scopes.CreateCrossTenantScope())
        {
            tenants = await scope.ServiceProvider.GetRequiredService<AftoryDbContext>().ResponseTargets.IgnoreQueryFilters().Select(t => t.TenantId).ToListAsync(ct);
        }

        var count = 0;
        foreach (var tenant in tenants)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<TenantScope>().Enter(tenant);
                scope.ServiceProvider.GetRequiredService<AuditContext>().Set(AuditContext.System, "sweep:deadlines", null);
                count += await scope.ServiceProvider.GetRequiredService<AlertDeadlineMonitor>().RunAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One organisation's failure must not stop the others'.
                LogFailed(logger, ex, tenant);
            }
        }

        return count;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Deadline sweep failed for tenant {Tenant}")]
    private static partial void LogFailed(ILogger logger, Exception ex, Guid tenant);
}
