// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Diagnostics.Metrics;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Aftory.Infrastructure.Platform;

/// <summary>
/// In-process instruments (NFR-08, PSCP-051), readable without any extra service with
/// <c>dotnet-counters monitor -n Aftory.Worker --counters Aftory</c>. The operations monitor below reads the same
/// facts from the database, so they survive restarts and cover every API and worker process.
/// </summary>
public static class AftoryMetrics
{
    public const string MeterName = "Aftory";

    private static readonly Meter Meter = new(MeterName);

    private static readonly Counter<long> JobsCompleted = Meter.CreateCounter<long>("aftory.jobs.completed", description: "Job attempts by type and outcome.");
    private static readonly Histogram<double> JobDuration = Meter.CreateHistogram<double>("aftory.jobs.duration", "ms", "Time one job attempt took.");
    private static readonly Counter<long> OutboxHandled = Meter.CreateCounter<long>("aftory.outbox.handled", description: "Outbox messages by type and outcome.");
    private static readonly Histogram<double> OutboxDelay = Meter.CreateHistogram<double>("aftory.outbox.delay", "s",
        "From the event to the end of its handling: how fresh evaluations are (NFR-06).");
    private static readonly Counter<long> IngestEvents = Meter.CreateCounter<long>("aftory.ingest.events", description: "Ingest requests by outcome.");
    private static readonly Histogram<double> PlanDuration = Meter.CreateHistogram<double>("aftory.plans.duration", "ms", "Solver time by mode.");
    private static readonly Counter<long> AiTasks = Meter.CreateCounter<long>("aftory.ai.tasks", description: "AI tasks by feature and outcome (no content).");
    private static readonly Histogram<double> AiDuration = Meter.CreateHistogram<double>("aftory.ai.duration", "ms", "Time one AI task attempt took.");
    private static readonly Counter<long> DependencyTrackSyncs = Meter.CreateCounter<long>("aftory.dependency_track.syncs", description: "Syncs by outcome.");

    public static void Ai(string feature, string outcome, TimeSpan took)
    {
        AiTasks.Add(1, new("feature", feature), new("outcome", outcome));
        AiDuration.Record(took.TotalMilliseconds, new KeyValuePair<string, object?>("feature", feature));
    }

    public static void Job(string type, string outcome, TimeSpan took)
    {
        JobsCompleted.Add(1, new("type", type), new("outcome", outcome));
        JobDuration.Record(took.TotalMilliseconds, new KeyValuePair<string, object?>("type", type));
    }

    public static void Outbox(string type, string outcome, TimeSpan sinceEvent)
    {
        OutboxHandled.Add(1, new("type", type), new("outcome", outcome));
        if (outcome == "processed")
        {
            OutboxDelay.Record(Math.Max(0, sinceEvent.TotalSeconds), new KeyValuePair<string, object?>("type", type));
        }
    }

    public static void Ingest(string outcome) => IngestEvents.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public static void Plan(string mode, string? heuristicReason, long elapsedMs) =>
        PlanDuration.Record(elapsedMs, new("mode", mode), new("reason", heuristicReason ?? "none"));

    public static void Sync(string outcome) => DependencyTrackSyncs.Add(1, new KeyValuePair<string, object?>("outcome", outcome));
}

/// <summary>Thresholds for the operations alerts. Defaults are pilot starting points, to be tuned on measurements (docs/48).</summary>
public sealed record OperationsOptions
{
    /// <summary>No worker heartbeat for this long: nothing is being processed (critical).</summary>
    public TimeSpan WorkerSilentAfter { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>The oldest job that should already run has waited this long.</summary>
    public TimeSpan JobQueueLag { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>The oldest due outbox message has waited this long; evaluations are behind (NFR-06 aims at 60 s).</summary>
    public TimeSpan OutboxLag { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>A Dependency-Track connection with live mappings has not finished a sync for this many intervals.</summary>
    public int SyncStaleIntervals { get; init; } = 3;

    /// <summary>Share of refused or quarantined ingest in the last hour, counted from this many events up.</summary>
    public double IngestRejectedShare { get; init; } = 0.2;

    public int IngestMinimumEvents { get; init; } = 20;

    /// <summary>How often the worker writes its heartbeat and logs active alerts.</summary>
    public TimeSpan HeartbeatInterval { get; init; } = TimeSpan.FromSeconds(30);

    public TimeSpan AlertLogInterval { get; init; } = TimeSpan.FromMinutes(5);
}

public enum AlertSeverity
{
    Warning = 1,
    Critical = 2,
}

public sealed record OperationsAlert(string Code, AlertSeverity Severity, string Detail);

/// <summary>Numbers for the whole instance. No tenant names or identifiers: safe for a platform operator (docs/07 §1).</summary>
public sealed record OperationsSnapshot(
    DateTimeOffset At,
    DateTimeOffset? WorkerSeenAt,
    int WorkersSeen,
    int JobsDue,
    double? OldestDueJobSeconds,
    int JobsRunning,
    int JobsDeadLettered,
    IReadOnlyDictionary<string, double> JobP95Seconds24h,
    int OutboxDue,
    double? OldestDueOutboxSeconds,
    int OutboxQuarantined,
    double? OutboxDelayP95Seconds1h,
    int IngestAccepted1h,
    int IngestRejected1h,
    int PlansTimeLimited24h,
    int DependencyTrackConnections,
    int DependencyTrackStale,
    int DependencyTrackFailing,
    IReadOnlyList<OperationsAlert> Alerts)
{
    public string Status => Alerts.Any(a => a.Severity == AlertSeverity.Critical) ? "critical" : Alerts.Count > 0 ? "warning" : "ok";
}

/// <summary>Reads the state of queues, ingest, syncs and workers from the database and turns it into alerts (NFR-08).</summary>
public sealed class OperationsMonitor(AftoryDbContext db, Identity.TenantScope scope, IClock clock, OperationsOptions options)
{
    public async Task<OperationsSnapshot> SnapshotAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        var opened = connection.State != System.Data.ConnectionState.Open;
        if (opened)
        {
            await connection.OpenAsync(ct);
        }

        // Instance-wide counts over every tenant's queues and evidence; numbers only, no rows leave this method.
        using var crossTenant = scope.CrossTenant();
        await TenantSession.ApplyAsync(connection, null, scope.TenantId, crossTenant: true, null, ct);

        try
        {
            async Task<T> Scalar<T>(string sql)
            {
                await using var command = new NpgsqlCommand(sql, connection);
                command.Parameters.AddWithValue("now", now);
                var value = await command.ExecuteScalarAsync(ct);
                return value is null or DBNull ? default! : (T)Convert.ChangeType(value, Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T), System.Globalization.CultureInfo.InvariantCulture);
            }

            var workerSeen = await Scalar<DateTime?>("SELECT max(seen_at) FROM aftory.worker_heartbeats");
            var workers = await Scalar<int>("SELECT count(*) FROM aftory.worker_heartbeats WHERE seen_at > @now - interval '1 hour'");
            var jobsDue = await Scalar<int>("SELECT count(*) FROM aftory.jobs WHERE state IN ('queued', 'failed') AND run_after <= @now");
            var oldestJob = await Scalar<double?>(
                "SELECT extract(epoch FROM @now - min(run_after))::float8 FROM aftory.jobs WHERE state IN ('queued', 'failed') AND run_after <= @now");
            var running = await Scalar<int>("SELECT count(*) FROM aftory.jobs WHERE state = 'running'");
            var dead = await Scalar<int>("SELECT count(*) FROM aftory.jobs WHERE state = 'dead_lettered'");
            var p95 = new SortedDictionary<string, double>(StringComparer.Ordinal);
            await using (var command = new NpgsqlCommand("""
                SELECT type, percentile_cont(0.95) WITHIN GROUP (ORDER BY extract(epoch FROM finished_at - started_at))::float8
                  FROM aftory.jobs
                 WHERE state = 'succeeded' AND finished_at > @now - interval '24 hours' AND started_at IS NOT NULL
                 GROUP BY type
                """, connection))
            {
                command.Parameters.AddWithValue("now", now);
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    p95[reader.GetString(0)] = Math.Round(reader.GetDouble(1), 3);
                }
            }

            var outboxDue = await Scalar<int>("SELECT count(*) FROM aftory.outbox_messages WHERE status = 'pending' AND next_attempt_at <= @now");
            var oldestOutbox = await Scalar<double?>(
                "SELECT extract(epoch FROM @now - min(occurred_at))::float8 FROM aftory.outbox_messages WHERE status = 'pending' AND next_attempt_at <= @now");
            var quarantined = await Scalar<int>("SELECT count(*) FROM aftory.outbox_messages WHERE status = 'quarantined'");
            var outboxP95 = await Scalar<double?>("""
                SELECT percentile_cont(0.95) WITHIN GROUP (ORDER BY extract(epoch FROM processed_at - occurred_at))::float8
                  FROM aftory.outbox_messages WHERE status = 'processed' AND processed_at > @now - interval '1 hour'
                """);
            var accepted = await Scalar<int>("SELECT count(*) FROM aftory.observations WHERE received_at > @now - interval '1 hour'");
            var rejected = await Scalar<int>("""
                SELECT count(*) FROM aftory.audit_events
                 WHERE occurred_at > @now - interval '1 hour' AND action IN ('ingest.denied', 'ingest.quarantined', 'ingest.conflict')
                """);
            var timeLimited = await Scalar<int>(
                "SELECT count(*) FROM aftory.campaign_plans WHERE heuristic_reason = 'time_limit' AND created_at > @now - interval '24 hours'");
            var connections = await Scalar<int>("SELECT count(*) FROM aftory.dependency_track_connections WHERE enabled");
            var stale = await Scalar<int>($"""
                SELECT count(*) FROM aftory.dependency_track_connections c
                 WHERE c.enabled
                   AND EXISTS (SELECT 1 FROM aftory.dependency_track_mappings m
                                WHERE m.connection_id = c.id AND m.status = 'approved'
                                  AND m.approved_at < @now - make_interval(mins => c.sync_interval_minutes * {options.SyncStaleIntervals})
                                  AND COALESCE(m.last_sync_at, '-infinity') < @now - make_interval(mins => c.sync_interval_minutes * {options.SyncStaleIntervals}))
                """);
            var failing = await Scalar<int>("""
                SELECT count(*) FROM aftory.dependency_track_connections c
                 WHERE c.enabled AND (c.last_check_error IS NOT NULL
                    OR EXISTS (SELECT 1 FROM aftory.dependency_track_mappings m WHERE m.connection_id = c.id AND m.status = 'approved' AND m.consecutive_failures > 0))
                """);

            // Advisory sources (PSCP-090): enabled and without a success for three hours, or failing their latest runs.
            var advisoryStale = await Scalar<int>("""
                SELECT count(*) FROM aftory.advisory_sources
                 WHERE enabled AND COALESCE(last_success_at, '-infinity') < @now - interval '3 hours' AND last_attempt_at IS NOT NULL
                """);
            var advisoryFailing = await Scalar<int>("SELECT count(*) FROM aftory.advisory_sources WHERE enabled AND consecutive_failures > 0");

            DateTimeOffset? seen = workerSeen is { } w ? new DateTimeOffset(DateTime.SpecifyKind(w, DateTimeKind.Utc)) : null;
            var alerts = new List<OperationsAlert>();
            if (seen is null || now - seen > options.WorkerSilentAfter)
            {
                alerts.Add(new("worker_silent", AlertSeverity.Critical, seen is null
                    ? "No worker has ever reported. Jobs, evaluations, syncs and reports are not processed."
                    : $"No worker heartbeat for {(int)(now - seen.Value).TotalSeconds} s. Jobs, evaluations, syncs and reports are not processed."));
            }

            if (oldestJob is { } lag && lag > options.JobQueueLag.TotalSeconds)
            {
                alerts.Add(new("job_queue_lag", AlertSeverity.Warning, $"{jobsDue} jobs due; the oldest has waited {(int)lag} s."));
            }

            if (dead > 0)
            {
                alerts.Add(new("jobs_dead_lettered", AlertSeverity.Warning, $"{dead} jobs ran out of attempts and wait for a person (retry by hand after the cause is fixed)."));
            }

            if (oldestOutbox is { } outboxLag && outboxLag > options.OutboxLag.TotalSeconds)
            {
                alerts.Add(new("outbox_lag", AlertSeverity.Warning, $"{outboxDue} events wait for evaluation; the oldest for {(int)outboxLag} s."));
            }

            if (quarantined > 0)
            {
                alerts.Add(new("outbox_quarantined", AlertSeverity.Warning, $"{quarantined} events failed repeatedly and are no longer retried."));
            }

            if (stale > 0)
            {
                alerts.Add(new("dependency_track_stale", AlertSeverity.Warning, $"{stale} Dependency-Track connections have not finished a sync for {options.SyncStaleIntervals} intervals."));
            }

            if (failing > 0)
            {
                alerts.Add(new("dependency_track_failing", AlertSeverity.Warning, $"{failing} Dependency-Track connections fail their check or their last sync."));
            }

            if (advisoryStale > 0)
            {
                alerts.Add(new("advisory_source_stale", AlertSeverity.Warning,
                    $"{advisoryStale} advisory sources have not completed a run for three hours; correlation works with older data (docs/68 §6)."));
            }
            else if (advisoryFailing > 0)
            {
                alerts.Add(new("advisory_source_failing", AlertSeverity.Warning, $"{advisoryFailing} advisory sources failed their last run and will retry."));
            }

            var total = accepted + rejected;
            if (total >= options.IngestMinimumEvents && rejected > total * options.IngestRejectedShare)
            {
                alerts.Add(new("ingest_rejections", AlertSeverity.Warning, $"{rejected} of {total} ingest events in the last hour were refused or quarantined."));
            }

            return new OperationsSnapshot(now, seen, workers, jobsDue, Round(oldestJob), running, dead, p95, outboxDue, Round(oldestOutbox), quarantined,
                Round(outboxP95), accepted, rejected, timeLimited, connections, stale, failing, alerts);
        }
        finally
        {
            if (opened)
            {
                await connection.CloseAsync();
            }
        }
    }

    private static double? Round(double? value) => value is { } v ? Math.Round(v, 3) : null;

    /// <summary>Records that this worker is alive (upsert by worker id).</summary>
    public async Task BeatAsync(string workerId, DateTimeOffset startedAt, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var host = Environment.MachineName;
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO aftory.worker_heartbeats (worker_id, host, started_at, seen_at) VALUES ({workerId}, {host}, {startedAt}, {now})
            ON CONFLICT (worker_id) DO UPDATE SET seen_at = EXCLUDED.seen_at
            """, ct);
        // Processes that stopped a day ago are history, not workers.
        await db.Database.ExecuteSqlAsync($"DELETE FROM aftory.worker_heartbeats WHERE seen_at < {now - TimeSpan.FromDays(1)}", ct);
    }
}
