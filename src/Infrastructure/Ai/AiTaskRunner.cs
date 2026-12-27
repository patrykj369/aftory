// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Diagnostics;
using Aftory.Domain.Ai;
using Aftory.Domain.Identity;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aftory.Infrastructure.Ai;

/// <summary>
/// Runs AI tasks in their own queue and pool (docs/71 §3), apart from the job queue: a slow or failing model never holds
/// up correlation, alerts, evaluations or sending. A task is claimed with a lease (FOR UPDATE SKIP LOCKED) while its
/// organisation has fewer than <see cref="AiOptions.MaxConcurrentPerTenant"/> running. Before the adapter is called,
/// everything is checked again under the organisation's scope: the instance switch, the mode, the feature, the adapter,
/// the requester's membership and role, the referenced records and the circuit. The answer is kept only if it passes
/// the feature's validation and the task is still the runner's (a cancel or a policy change in between discards it).
/// Prompts and answers are never logged.
/// </summary>
public sealed partial class AiTaskRunner(IServiceScopeFactory scopes, AiOptions options, IEnumerable<IAiProvider> providers, IClock clock,
    ILogger<AiTaskRunner> logger)
{
    public string WorkerId { get; init; } = NewWorkerId();

    private static string NewWorkerId()
    {
        var id = $"ai-{Environment.MachineName}-{Environment.ProcessId}-{Guid.NewGuid():N}";
        return id.Length <= 100 ? id : id[^100..];
    }

    // Long enough for the slowest adapter's own time limit, so a running call is never taken over by another worker.
    private TimeSpan Lease { get; } = providers.Select(p => p.Timeout ?? TimeSpan.Zero).Append(TimeSpan.FromSeconds(options.TimeoutSeconds)).Max()
        + TimeSpan.FromSeconds(60);

    /// <summary>Runs due tasks one after another, at most <paramref name="max"/>. Returns how many it took.</summary>
    public async Task<int> RunDueAsync(int max, CancellationToken ct)
    {
        await ExpireAbandonedAsync(ct);
        var ran = 0;
        while (ran < max && await RunOneAsync(ct))
        {
            ran++;
        }

        return ran;
    }

    /// <summary>Claims and runs one task. False when nothing is due.</summary>
    public async Task<bool> RunOneAsync(CancellationToken ct)
    {
        var task = await ClaimAsync(ct);
        if (task is null)
        {
            return false;
        }

        var watch = Stopwatch.StartNew();
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantScope>().Enter(task.TenantId);
        scope.ServiceProvider.GetRequiredService<AuditContext>().Set(AuditContext.System, "ai", task.CorrelationId);
        var outcome = await ExecuteAsync(scope.ServiceProvider, task, ct);
        var kept = await FinishAsync(scope.ServiceProvider, task, outcome, ct);
        AftoryMetrics.Ai(task.Feature, kept ? Persistence.Configurations.SnakeEnumPublic.ToWire(outcome.State) : "discarded", watch.Elapsed);
        LogFinished(logger, task.Id, task.Feature, kept ? outcome.State.ToString() : "Discarded", outcome.Reason, task.Attempts, watch.ElapsedMilliseconds);
        return true;
    }

    /// <summary>Deletes tasks past their retention (the audit log keeps who asked for what). Returns how many.</summary>
    public async Task<int> PurgeExpiredAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        var now = clock.UtcNow;
        return await db.AiTasks.IgnoreQueryFilters().Where(t => t.ExpiresAt < now && t.State != AiTaskState.Running).ExecuteDeleteAsync(ct);
    }

    private sealed record Outcome(AiTaskState State, string? Reason, string? Result = null, AiContext? Context = null, AiResponse? Response = null,
        DateTimeOffset? RetryAt = null);

    private async Task ExpireAbandonedAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        var now = clock.UtcNow;
        await db.Database.ExecuteSqlAsync($"""
            UPDATE aftory.ai_tasks
               SET state = 'failed', reason = 'timeout', finished_at = {now}, lease_owner = NULL, lease_expires_at = NULL
             WHERE state = 'running' AND lease_expires_at < {now} AND attempts >= max_attempts
            """, ct);
    }

    private async Task<AiTask?> ClaimAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        var now = clock.UtcNow;
        var leaseUntil = now + Lease;
        var perTenant = Math.Max(1, options.MaxConcurrentPerTenant);
        return (await db.AiTasks.FromSql($"""
            UPDATE aftory.ai_tasks
               SET state = 'running', attempts = attempts + 1, lease_owner = {WorkerId}, lease_expires_at = {leaseUntil},
                   started_at = COALESCE(started_at, {now})
             WHERE id = (SELECT c.id FROM aftory.ai_tasks c
                          WHERE ((c.state = 'queued' AND c.run_after <= {now}) OR (c.state = 'running' AND c.lease_expires_at < {now}))
                            AND (SELECT count(*) FROM aftory.ai_tasks r
                                  WHERE r.tenant_id = c.tenant_id AND r.state = 'running' AND r.lease_expires_at >= {now}) < {perTenant}
                          ORDER BY c.run_after, c.id
                          LIMIT 1
                          FOR UPDATE SKIP LOCKED)
            RETURNING *
            """).IgnoreQueryFilters().AsNoTracking().ToListAsync(ct)).SingleOrDefault();
    }

    private async Task<Outcome> ExecuteAsync(IServiceProvider services, AiTask task, CancellationToken ct)
    {
        if (!options.Enabled)
        {
            return new Outcome(AiTaskState.Unavailable, "ai_disabled");
        }

        var db = services.GetRequiredService<AftoryDbContext>();
        var gateway = services.GetRequiredService<AiGatewayService>();
        var feature = gateway.Features.FirstOrDefault(f => f.Key == task.Feature);
        if (feature is null || feature.Version != task.FeatureVersion)
        {
            return new Outcome(AiTaskState.Failed, "feature_changed");
        }

        var settings = await gateway.SettingsAsync(ct);
        if (AiGatewayService.ProviderFor(feature, settings) != task.Provider)
        {
            return new Outcome(AiTaskState.Cancelled, "policy_changed");
        }

        var providers = await gateway.Catalog.ListAsync(ct);
        if (gateway.Blocked(feature, settings, providers) is { } blocked)
        {
            return blocked is "feature_disabled" or "provider_missing" or "provider_not_local" or "local_only_feature" or "consent_needed" or "budget_needed"
                ? new Outcome(AiTaskState.Cancelled, "policy_changed")
                : new Outcome(AiTaskState.Unavailable, blocked);
        }

        // The monthly token ceiling is checked again before every call, not only when the task was accepted (T-AI-03).
        if (AiGatewayService.UsageBlocked(await gateway.UsageAsync(settings, ct), countingNewTask: false) is { } exhausted)
        {
            return new Outcome(AiTaskState.Unavailable, exhausted);
        }

        var member = await db.Memberships.AsNoTracking().SingleOrDefaultAsync(m => m.UserId == task.RequestedBy, ct);
        if (member is null || member.Status != MembershipStatus.Active || (member.Roles & feature.Roles) == 0)
        {
            return new Outcome(AiTaskState.Cancelled, "access_revoked");
        }

        // The answer is made from what the person may see now, not from what they could see when they asked (PSCP-149).
        var limit = ProductLimits.Effective(member.Roles, await db.MemberProducts.AsNoTracking().Where(p => p.UserId == task.RequestedBy).Select(p => p.ProductId).ToListAsync(ct));
        services.GetRequiredService<TenantScope>().LimitTo(limit);
        task.ProductIds = limit is null ? null : [.. limit];

        if (await AiGatewayService.CircuitOpenUntilAsync(db, options, clock.UtcNow, ct) is not null)
        {
            return new Outcome(AiTaskState.Unavailable, "circuit_open");
        }

        var context = await feature.BuildContextAsync(task.Refs, ct);
        if (context is null)
        {
            return new Outcome(AiTaskState.Cancelled, "access_revoked");
        }

        if (context.NoData)
        {
            return new Outcome(AiTaskState.Cancelled, "no_data");
        }

        var provider = await gateway.Catalog.ResolveAsync(task.Provider, ct);
        if (provider is null)
        {
            return new Outcome(AiTaskState.Cancelled, "policy_changed");
        }

        // An organisation's adapter is built for this task only; its connection and decrypted key go with it.
        using var owned = task.Provider.StartsWith(AiProviderCatalog.ProfilePrefix, StringComparison.Ordinal) ? provider as IDisposable : null;

        // Only the fields the feature's categories allow for this adapter, with secrets and addresses masked (docs/73 §3).
        var prepared = AiContextPolicy.Apply(feature, context, provider.Location).Context;
        var request = new AiRequest(feature.Key, feature.Version, feature.Instructions, prepared, feature.OutputSchema, options.MaxOutputChars, task.Language);
        AiResponse response;
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            timeout.CancelAfter(provider.Timeout ?? TimeSpan.FromSeconds(Math.Max(1, options.TimeoutSeconds)));
            try
            {
                response = await provider.CompleteAsync(request, timeout.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return Retry(task, "timeout", null);
            }
            catch (AiProviderException ex)
            {
                return ex.Failure switch
                {
                    AiFailure.Permanent => new Outcome(AiTaskState.Failed, ex.Reason ?? "provider_refused"),
                    AiFailure.RateLimited => Retry(task, "rate_limited", ex.RetryAfter),
                    AiFailure.Timeout => Retry(task, "timeout", null),
                    _ => Retry(task, "provider_error", null),
                };
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                return Retry(task, "provider_error", null);
            }
        }

        await gateway.RecordUsageAsync(task.Provider, response, AiPrompt.System(request).Length + AiPrompt.Data(request).Length, CancellationToken.None);
        var answer = AiOutput.Parse(response.Text, options.MaxOutputChars, out var problem);
        var valid = answer is null ? null : feature.Validate(answer, prepared, out problem);
        if (valid is null)
        {
            LogRefused(logger, task.Id, task.Feature, problem ?? "invalid");
            return new Outcome(AiTaskState.Failed, $"invalid_output:{problem}", Response: response);
        }

        // The answer's freshness is judged on the whole context, whatever part of it this adapter saw.
        return new Outcome(AiTaskState.Completed, null, valid.ToJsonString(), context, response);
    }

    private Outcome Retry(AiTask task, string reason, TimeSpan? after)
    {
        if (task.Attempts >= task.MaxAttempts)
        {
            return new Outcome(AiTaskState.Failed, reason);
        }

        var delay = after ?? Backoff.Delay(task.Attempts, TimeSpan.FromSeconds(Math.Max(1, options.RetryBaseSeconds)), TimeSpan.FromMinutes(5));
        return new Outcome(AiTaskState.Queued, reason, RetryAt: clock.UtcNow + delay);
    }

    /// <summary>Writes the outcome only if the task is still this runner's; false when a cancel or a policy change came first.</summary>
    private async Task<bool> FinishAsync(IServiceProvider services, AiTask task, Outcome outcome, CancellationToken ct)
    {
        var db = services.GetRequiredService<AftoryDbContext>();
        var now = clock.UtcNow;
        var mine = db.AiTasks.Where(t => t.Id == task.Id && t.State == AiTaskState.Running && t.LeaseOwner == WorkerId);
        int updated;
        if (outcome.State == AiTaskState.Queued)
        {
            updated = await mine.ExecuteUpdateAsync(s => s
                .SetProperty(t => t.State, AiTaskState.Queued).SetProperty(t => t.Reason, outcome.Reason)
                .SetProperty(t => t.RunAfter, outcome.RetryAt!.Value).SetProperty(t => t.LeaseOwner, (string?)null)
                .SetProperty(t => t.LeaseExpiresAt, (DateTimeOffset?)null), CancellationToken.None);
            return updated == 1;
        }

        updated = await mine.ExecuteUpdateAsync(s => s
            .SetProperty(t => t.State, outcome.State).SetProperty(t => t.Reason, outcome.Reason)
            .SetProperty(t => t.ProductIds, task.ProductIds).SetProperty(t => t.Result, outcome.Result).SetProperty(t => t.ContextSha256, outcome.Context == null ? null : outcome.Context.Sha256())
            .SetProperty(t => t.DataAsOf, outcome.Context == null ? null : outcome.Context.DataAsOf)
            .SetProperty(t => t.Model, outcome.Response == null ? null : outcome.Response.Model)
            .SetProperty(t => t.InputTokens, outcome.Response == null ? null : outcome.Response.InputTokens)
            .SetProperty(t => t.OutputTokens, outcome.Response == null ? null : outcome.Response.OutputTokens)
            .SetProperty(t => t.FinishedAt, now).SetProperty(t => t.LeaseOwner, (string?)null)
            .SetProperty(t => t.LeaseExpiresAt, (DateTimeOffset?)null), CancellationToken.None);
        if (updated == 1)
        {
            var action = $"ai_task.{Persistence.Configurations.SnakeEnumPublic.ToWire(outcome.State)}";
            await services.GetRequiredService<AuditLog>().AppendAsync(action, task.TenantId,
                outcome.State == AiTaskState.Completed ? Domain.Platform.AuditOutcome.Succeeded : Domain.Platform.AuditOutcome.Failed, "ai_task",
                task.Id.ToString(), new
                {
                    feature = task.Feature,
                    provider = task.Provider,
                    model = outcome.Response?.Model,
                    reason = outcome.Reason,
                    attempts = task.Attempts,
                    inputTokens = outcome.Response?.InputTokens,
                    outputTokens = outcome.Response?.OutputTokens,
                }, CancellationToken.None);
        }

        _ = ct;
        return updated == 1;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "AI task {Id} ({Feature}) {State} {Reason} after attempt {Attempt} in {Ms} ms")]
    private static partial void LogFinished(ILogger logger, Guid id, string feature, string state, string? reason, int attempt, long ms);

    [LoggerMessage(Level = LogLevel.Warning, Message = "AI task {Id} ({Feature}): answer refused by validation ({Problem})")]
    private static partial void LogRefused(ILogger logger, Guid id, string feature, string problem);
}
