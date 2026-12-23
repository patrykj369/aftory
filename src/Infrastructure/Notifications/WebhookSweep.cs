// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using Aftory.Domain.Cra;
using Aftory.Domain.Intake;
using Aftory.Domain.Notifications;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Campaigns;
using Aftory.Infrastructure.Cra;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Intake;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aftory.Infrastructure.Notifications;

/// <summary>A condition as the sweep sees it now: its signal key, the event data and where the message links.</summary>
public sealed record WebhookCondition(string Key, IReadOnlyDictionary<string, object?> Data, string LinkPath);

/// <summary>
/// Turns the organisation's state into notifications, once per change (docs/55 §2): an alert when a condition appears
/// and, unless it is a reminder, when it clears; one message for results whose evidence starts to expire within the
/// overview's horizon. Reads the same server-side views the screens show (integration status, overview, CRA clock);
/// computes no security state of its own.
/// </summary>
public sealed class WebhookSignalEvaluator(AftoryDbContext db, Overview overview, IntegrationHealth health, CraCases cra,
    VulnerabilityReports reports, IntakeDesk desk, WebhookNotifier notifier, WebhookOptions options, IClock clock)
{
    private static readonly string AlertsTopic = WebhookWire.Topic(WebhookTopic.Alerts);
    private static readonly string ExpiringTopic = WebhookWire.Topic(WebhookTopic.EvidenceExpiring);

    private Guid Tenant => db.CurrentTenantId;

    /// <summary>Returns how many events were queued.</summary>
    public async Task<int> EvaluateAsync(CancellationToken ct)
    {
        var topics = (await db.WebhookEndpoints.AsNoTracking().Where(e => e.Enabled).Select(e => e.Topics).ToListAsync(ct))
            .SelectMany(t => t).ToHashSet(StringComparer.Ordinal);
        // A topic nobody listens to any more starts from nothing when someone subscribes again, instead of "clearing" old news.
        var listened = topics.ToList();
        await db.WebhookSignals.Where(s => !listened.Contains(s.Topic)).ExecuteDeleteAsync(ct);

        var now = clock.UtcNow;
        var queued = 0;
        if (topics.Contains(AlertsTopic))
        {
            queued += await AlertsAsync(await CurrentAlertsAsync(now, ct), now, ct);
        }

        if (topics.Contains(ExpiringTopic))
        {
            queued += await ExpiringAsync(now, ct);
        }

        await db.WebhookSignals.Where(s => s.ClearedAt != null && s.ClearedAt < now - TimeSpan.FromDays(30)).ExecuteDeleteAsync(ct);
        await db.SaveChangesAsync(ct);
        return queued;
    }

    /// <summary>Alert key: <c>alert:{code}:{subjectType}:{subjectId}[:{stage}]</c>, so a cleared signal still says what it was.</summary>
    public static string AlertKey(string code, string subjectType, string subjectId, string? stage = null) =>
        stage is null ? $"alert:{code}:{subjectType}:{subjectId}" : $"alert:{code}:{subjectType}:{subjectId}:{stage}";

    private async Task<List<WebhookCondition>> CurrentAlertsAsync(DateTimeOffset now, CancellationToken ct)
    {
        var conditions = new List<WebhookCondition>();
        var status = await health.GetAsync(ct);
        foreach (var source in status.Sources)
        {
            var code = source.State switch
            {
                SourceHealthStates.Silent => WebhookAlerts.SourceSilent,
                SourceHealthStates.Degraded => WebhookAlerts.SourceDegraded,
                SourceHealthStates.Quarantining => WebhookAlerts.SourceQuarantining,
                _ => null,
            };
            if (code is not null)
            {
                conditions.Add(Alert(code, "source", source.SourceId.ToString(), null, null));
            }
        }

        foreach (var mapping in status.DependencyTrack?.Mappings.Where(m => m.State == SyncHealthStates.NeedsAction) ?? [])
        {
            conditions.Add(Alert(WebhookAlerts.DependencyTrackNeedsAction, "dependency_track_mapping", mapping.MappingId.ToString(), null, null));
        }

        var dead = await db.Jobs.AsNoTracking().CountAsync(j => j.State == JobState.DeadLettered, ct);
        if (dead > 0)
        {
            conditions.Add(Alert(WebhookAlerts.JobsDeadLettered, "jobs", "dead_lettered", null, new() { ["count"] = dead }));
        }

        var warning = TimeSpan.FromHours(options.CraWarningHours);
        foreach (var view in await cra.ListAsync(true, ct))
        {
            foreach (var (stage, clockOf) in new[] { ("early_warning", view.Clock.EarlyWarning), ("notification", view.Clock.Notification),
                ("final_report", view.Clock.FinalReport) })
            {
                var code = clockOf.State switch
                {
                    StageState.Overdue => WebhookAlerts.CraDeadlineMissed,
                    StageState.Due when clockOf.DueAt is { } due && due - now <= warning => WebhookAlerts.CraDeadlineSoon,
                    _ => null,
                };
                if (code is not null)
                {
                    conditions.Add(Alert(code, "cra_case", view.Case.Id.ToString(), stage, new()
                    {
                        ["dueAt"] = clockOf.DueAt,
                        ["hours"] = options.CraWarningHours,
                    }));
                }
            }
        }

        // Only that a report exists and which answer is late; its text and the reporter stay in Aftory (PSCP-099).
        foreach (var view in await reports.ListAsync(true, ct))
        {
            var id = view.Report.Id.ToString();
            if (!view.Clock.Decided)
            {
                conditions.Add(Alert(WebhookAlerts.ReportReceived, "vulnerability_report", id, null, null));
            }

            foreach (var (stage, answer) in new[] { ("acknowledgement", view.Clock.Acknowledgement), ("decision", view.Clock.Decision) })
            {
                if (answer.State == AnswerState.Overdue)
                {
                    conditions.Add(Alert(WebhookAlerts.ReportAnswerOverdue, "vulnerability_report", id, stage, new() { ["dueAt"] = answer.DueAt }));
                }
            }
        }

        if ((await desk.SettingsAsync(ct)).SecurityTxtExpiresAt is { } expires && expires - now <= SecurityTxt.Reminder)
        {
            // The date is part of the subject: a new file with a new date gets its own reminder.
            conditions.Add(Alert(WebhookAlerts.SecurityTxtExpiring, "security_txt", expires.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), null,
                new() { ["expiresAt"] = expires }));
        }

        return conditions;
    }

    private static WebhookCondition Alert(string code, string subjectType, string subjectId, string? stage, Dictionary<string, object?>? extra)
    {
        var data = new Dictionary<string, object?>
        {
            ["code"] = code,
            ["severity"] = WebhookAlerts.Severity(code),
            ["subjectType"] = subjectType,
            ["subjectId"] = subjectId,
        };
        if (stage is not null)
        {
            data["stage"] = stage;
        }

        foreach (var (k, v) in extra ?? [])
        {
            data[k] = v;
        }

        return new WebhookCondition(AlertKey(code, subjectType, subjectId, stage), data, LinkPath(subjectType, subjectId));
    }

    private static string LinkPath(string subjectType, string subjectId) => subjectType switch
    {
        "source" => $"/integrations/sources/{subjectId}",
        "dependency_track_mapping" => "/integrations",
        "cra_case" => $"/cra/{subjectId}",
        "vulnerability_report" => $"/vulnerability-reports/{subjectId}",
        "security_txt" => "/vulnerability-reports/settings",
        _ => "/",
    };

    private async Task<int> AlertsAsync(List<WebhookCondition> current, DateTimeOffset now, CancellationToken ct)
    {
        var active = await db.WebhookSignals.Where(s => s.Topic == AlertsTopic && s.ClearedAt == null).ToListAsync(ct);
        var activeKeys = active.Select(s => s.Key).ToHashSet(StringComparer.Ordinal);
        var currentKeys = current.Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        var queued = 0;
        foreach (var condition in current.Where(c => !activeKeys.Contains(c.Key)).DistinctBy(c => c.Key))
        {
            db.WebhookSignals.Add(new WebhookSignal { Id = Guid.CreateVersion7(), TenantId = Tenant, Topic = AlertsTopic, Key = condition.Key, RaisedAt = now });
            queued += await notifier.QueueAsync(WebhookTopic.Alerts, new WebhookEvent("alert.raised", now, condition.Data, condition.LinkPath), ct) > 0 ? 1 : 0;
        }

        foreach (var signal in active.Where(s => !currentKeys.Contains(s.Key)))
        {
            signal.ClearedAt = now;
            var parts = signal.Key.Split(':');
            if (parts.Length < 4 || WebhookAlerts.IsReminder(parts[1]))
            {
                continue;
            }

            var data = new Dictionary<string, object?>
            {
                ["code"] = parts[1],
                ["severity"] = WebhookAlerts.Severity(parts[1]),
                ["subjectType"] = parts[2],
                ["subjectId"] = parts[3],
                ["raisedAt"] = signal.RaisedAt,
            };
            if (parts.Length > 4)
            {
                data["stage"] = parts[4];
            }

            queued += await notifier.QueueAsync(WebhookTopic.Alerts, new WebhookEvent("alert.cleared", now, data, LinkPath(parts[2], parts[3])), ct) > 0 ? 1 : 0;
        }

        return queued;
    }

    private async Task<int> ExpiringAsync(DateTimeOffset now, CancellationToken ct)
    {
        var expiring = (await overview.GetAsync(int.MaxValue, ct)).Expiring;
        var current = expiring.ToDictionary(e => string.Create(CultureInfo.InvariantCulture,
            $"expiring:{e.CampaignId:N}:{e.InstallationId:N}:{e.ValidUntil.UtcTicks}"), e => e, StringComparer.Ordinal);
        var stored = await db.WebhookSignals.Where(s => s.Topic == ExpiringTopic).ToListAsync(ct);
        var storedKeys = stored.Select(s => s.Key).ToHashSet(StringComparer.Ordinal);
        db.WebhookSignals.RemoveRange(stored.Where(s => !current.ContainsKey(s.Key)));
        var fresh = current.Keys.Where(k => !storedKeys.Contains(k)).ToList();
        if (fresh.Count == 0)
        {
            return 0;
        }

        db.WebhookSignals.AddRange(fresh.Select(k => new WebhookSignal { Id = Guid.CreateVersion7(), TenantId = Tenant, Topic = ExpiringTopic, Key = k, RaisedAt = now }));
        var data = new Dictionary<string, object?>
        {
            ["expiring"] = current.Count,
            ["new"] = fresh.Count,
            ["campaigns"] = current.Values.Select(e => e.CampaignId).Distinct().Count(),
            ["earliestValidUntil"] = current.Values.Min(e => e.ValidUntil),
            ["horizonDays"] = (int)Overview.ExpiryHorizon.TotalDays,
        };
        return await notifier.QueueAsync(WebhookTopic.EvidenceExpiring, new WebhookEvent("evidence.expiring", now, data, "/"), ct) > 0 ? 1 : 0;
    }
}

/// <summary>
/// Runs the evaluator for every organisation with a switched-on webhook (worker, every <c>Webhooks:SweepMinutes</c>),
/// and keeps the tables small: signals of organisations without webhooks and finished deliveries past retention go.
/// </summary>
public sealed partial class WebhookSweep(IServiceScopeFactory scopes, WebhookOptions options, IClock clock, ILogger<WebhookSweep> logger)
{
    public async Task<int> SweepAsync(CancellationToken ct)
    {
        List<Guid> tenants;
        var now = clock.UtcNow;
        await using (var scope = scopes.CreateCrossTenantScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
            tenants = await db.WebhookEndpoints.IgnoreQueryFilters().Where(e => e.Enabled).Select(e => e.TenantId).Distinct().ToListAsync(ct);
            await db.WebhookSignals.IgnoreQueryFilters().Where(s => !tenants.Contains(s.TenantId)).ExecuteDeleteAsync(ct);
            var cutoff = now - TimeSpan.FromDays(options.DeliveryRetentionDays);
            await db.WebhookDeliveries.IgnoreQueryFilters()
                .Where(d => d.CreatedAt < cutoff && d.Status != WebhookDeliveryStatus.Queued && d.Status != WebhookDeliveryStatus.Retrying)
                .ExecuteDeleteAsync(ct);
        }

        var queued = 0;
        foreach (var tenant in tenants)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<TenantScope>().Enter(tenant);
                scope.ServiceProvider.GetRequiredService<AuditContext>().Set(AuditContext.System, "sweep:webhooks", null);
                queued += await scope.ServiceProvider.GetRequiredService<WebhookSignalEvaluator>().EvaluateAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One organisation's failure must not stop the others' notifications.
                LogFailed(logger, ex, tenant);
            }
        }

        return queued;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Webhook sweep failed for tenant {Tenant}")]
    private static partial void LogFailed(ILogger logger, Exception ex, Guid tenant);
}
