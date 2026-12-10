// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aftory.Infrastructure.Platform;

public sealed record JobOptions
{
    public int DefaultMaxAttempts { get; init; } = 5;
    public TimeSpan Lease { get; init; } = TimeSpan.FromMinutes(5);
    public TimeSpan BaseDelay { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan MaxDelay { get; init; } = TimeSpan.FromMinutes(15);
}

/// <summary>Runs one job type. Executes inside the job's tenant scope; must be idempotent (a lost lease re-runs it).</summary>
public interface IJobHandler
{
    string Type { get; }

    Task HandleAsync(Job job, CancellationToken ct);
}

/// <summary>Creates and manages jobs within the current tenant scope.</summary>
public sealed class JobScheduler(AftoryDbContext db, AuditContext audit, IClock clock, JobOptions options)
{
    /// <summary>
    /// Adds a job to the caller's unit of work. With an idempotency key, an existing job of the same
    /// tenant, type and key is returned instead of a new one.
    /// </summary>
    public async Task<Job> EnqueueAsync(Guid tenantId, string type, object payload, string? idempotencyKey = null,
        int? maxAttempts = null, CancellationToken ct = default)
    {
        if (idempotencyKey is not null)
        {
            var existing = await db.Jobs.IgnoreQueryFilters()
                .SingleOrDefaultAsync(j => j.TenantId == tenantId && j.Type == type && j.IdempotencyKey == idempotencyKey, ct);
            if (existing is not null)
            {
                return existing;
            }
        }

        var now = clock.UtcNow;
        var job = new Job
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            Type = type,
            Payload = JsonSerializer.Serialize(payload, JsonSerializerOptions.Web),
            IdempotencyKey = idempotencyKey,
            State = JobState.Queued,
            MaxAttempts = maxAttempts ?? options.DefaultMaxAttempts,
            RunAfter = now,
            CreatedAt = now,
            CorrelationId = audit.CorrelationId,
        };
        db.Jobs.Add(job);
        return job;
    }

    /// <summary>Job of the current tenant, or null (another tenant's job is indistinguishable from a missing one).</summary>
    public Task<Job?> FindAsync(Guid id, CancellationToken ct) =>
        db.Jobs.AsNoTracking().SingleOrDefaultAsync(j => j.Id == id, ct);

    /// <summary>
    /// Manual retry (FR-074) of a dead-lettered or failed job: back to the queue with a fresh
    /// attempt budget. Returns null when the job does not exist in this tenant, false when its
    /// state does not allow a retry.
    /// </summary>
    public async Task<(Job? Job, bool Retried)> RetryAsync(Guid id, CancellationToken ct)
    {
        var job = await db.Jobs.SingleOrDefaultAsync(j => j.Id == id, ct);
        if (job is null || job.State is not (JobState.DeadLettered or JobState.Failed))
        {
            return (job, false);
        }

        job.State = JobState.Queued;
        job.Attempts = 0;
        job.RunAfter = clock.UtcNow;
        job.FinishedAt = null;
        job.LeaseOwner = null;
        job.LeaseExpiresAt = null;
        return (job, true);
    }
}

/// <summary>
/// Claims and runs jobs. Claims use FOR UPDATE SKIP LOCKED and a lease: a worker that dies
/// mid-job leaves an expired lease and another worker takes the job over (counting the lost
/// attempt). Completion is fenced on the lease owner, so a worker that lost its lease cannot
/// overwrite the result of the one that took over.
/// </summary>
public sealed partial class JobRunner(IServiceScopeFactory scopes, IClock clock, JobOptions options, ILogger<JobRunner> logger)
{
    public string WorkerId { get; init; } = NewWorkerId();

    private static string NewWorkerId()
    {
        var id = $"{Environment.MachineName}-{Environment.ProcessId}-{Guid.NewGuid():N}";
        return id.Length <= 100 ? id : id[^100..];
    }

    /// <summary>Runs up to <paramref name="max"/> due jobs, one after another. Returns how many ran.</summary>
    public async Task<int> RunDueAsync(int max, CancellationToken ct)
    {
        await DeadLetterAbandonedAsync(ct);
        var ran = 0;
        while (ran < max && await RunOneAsync(ct))
        {
            ran++;
        }

        return ran;
    }

    /// <summary>Jobs whose lease expired on their last allowed attempt go to dead-letter instead of running again.</summary>
    private async Task DeadLetterAbandonedAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        var now = clock.UtcNow;
        await db.Database.ExecuteSqlAsync($"""
            UPDATE aftory.jobs
               SET state = 'dead_lettered', finished_at = {now}, lease_owner = NULL, lease_expires_at = NULL,
                   last_error = 'Lease expired: the worker stopped during the last allowed attempt.'
             WHERE state = 'running' AND lease_expires_at < {now} AND attempts >= max_attempts
            """, ct);
    }

    private async Task<bool> RunOneAsync(CancellationToken ct)
    {
        Job? job;
        var now = clock.UtcNow;
        var leaseUntil = now + options.Lease;
        await using (var claimScope = scopes.CreateCrossTenantScope())
        {
            var db = claimScope.ServiceProvider.GetRequiredService<AftoryDbContext>();
            job = (await db.Jobs.FromSql($"""
                UPDATE aftory.jobs
                   SET state = 'running', attempts = attempts + 1, lease_owner = {WorkerId}, lease_expires_at = {leaseUntil},
                       started_at = COALESCE(started_at, {now})
                 WHERE id = (SELECT id FROM aftory.jobs
                              WHERE (state IN ('queued', 'failed') AND run_after <= {now})
                                 OR (state = 'running' AND lease_expires_at < {now})
                              ORDER BY run_after, id
                              LIMIT 1
                              FOR UPDATE SKIP LOCKED)
                RETURNING *
                """).IgnoreQueryFilters().AsNoTracking().ToListAsync(ct)).SingleOrDefault();
        }

        if (job is null)
        {
            return false;
        }

        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantScope>().Enter(job.TenantId);
        scope.ServiceProvider.GetRequiredService<AuditContext>().Set(AuditContext.System, $"job:{job.Type}", job.CorrelationId);
        var handler = scope.ServiceProvider.GetServices<IJobHandler>().FirstOrDefault(h => h.Type == job.Type);

        try
        {
            if (handler is null)
            {
                throw new InvalidOperationException($"No handler is registered for job type '{job.Type}'.");
            }

            using var leaseToken = CancellationTokenSource.CreateLinkedTokenSource(ct);
            leaseToken.CancelAfter(options.Lease);
            await handler.HandleAsync(job, leaseToken.Token);
            await FinishAsync(job, JobState.Succeeded, null, null, CancellationToken.None);
            AftoryMetrics.Job(job.Type, "succeeded", clock.UtcNow - now);
            LogSucceeded(logger, job.Id, job.Type, job.Attempts);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutting down: leave the lease to expire so another worker picks the job up.
            throw;
        }
        catch (Exception ex)
        {
            var dead = job.Attempts >= job.MaxAttempts;
            var runAfter = dead ? (DateTimeOffset?)null : clock.UtcNow + Backoff.Delay(job.Attempts, options.BaseDelay, options.MaxDelay);
            await FinishAsync(job, dead ? JobState.DeadLettered : JobState.Failed, Backoff.Describe(ex), runAfter, CancellationToken.None);
            AftoryMetrics.Job(job.Type, dead ? "dead_lettered" : "failed", clock.UtcNow - now);
            LogFailed(logger, ex, job.Id, job.Type, job.Attempts, dead);
        }

        return true;
    }

    private async Task FinishAsync(Job job, JobState state, string? error, DateTimeOffset? runAfter, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantScope>().Enter(job.TenantId);
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        var now = clock.UtcNow;
        var wire = state == JobState.Succeeded ? "succeeded" : state == JobState.Failed ? "failed" : "dead_lettered";
        DateTimeOffset? finished = state == JobState.Failed ? null : now;
        var updated = await db.Database.ExecuteSqlAsync($"""
            UPDATE aftory.jobs
               SET state = {wire}, last_error = {error}, finished_at = {finished},
                   run_after = COALESCE({runAfter}, run_after), lease_owner = NULL, lease_expires_at = NULL
             WHERE id = {job.Id} AND lease_owner = {WorkerId} AND state = 'running'
            """, ct);
        if (updated == 0)
        {
            LogLeaseLost(logger, job.Id, job.Type);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {Id} ({Type}) succeeded on attempt {Attempt}")]
    private static partial void LogSucceeded(ILogger logger, Guid id, string type, int attempt);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Job {Id} ({Type}) failed on attempt {Attempt}; dead-lettered: {DeadLettered}")]
    private static partial void LogFailed(ILogger logger, Exception ex, Guid id, string type, int attempt, bool deadLettered);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Job {Id} ({Type}) finished after its lease was taken over; result discarded")]
    private static partial void LogLeaseLost(ILogger logger, Guid id, string type);
}
