// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aftory.Infrastructure.Platform;

/// <summary>Adds a domain event to the caller's unit of work; it is stored only if the change commits.</summary>
public sealed class Outbox(AftoryDbContext db, AuditContext audit, IClock clock)
{
    public OutboxMessage Add(string type, Guid? tenantId, object payload)
    {
        var now = clock.UtcNow;
        var message = new OutboxMessage
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            Type = type,
            Payload = JsonSerializer.Serialize(payload, JsonSerializerOptions.Web),
            OccurredAt = now,
            CorrelationId = audit.CorrelationId,
            Status = OutboxStatus.Pending,
            NextAttemptAt = now,
        };
        db.OutboxMessages.Add(message);
        return message;
    }
}

/// <summary>
/// Reacts to one outbox event type. Runs in the same transaction that marks the message processed,
/// so whatever it writes (typically jobs, with the message id as idempotency key) and the
/// "processed" mark commit together. Must be idempotent anyway: a crash between handler and
/// commit replays the message.
/// </summary>
public interface IOutboxHandler
{
    string Type { get; }

    Task HandleAsync(OutboxMessage message, CancellationToken ct);
}

public sealed record OutboxOptions
{
    public int MaxAttempts { get; init; } = 10;
    public TimeSpan BaseDelay { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan MaxDelay { get; init; } = TimeSpan.FromMinutes(15);
}

/// <summary>
/// Delivers pending outbox messages to their handlers, one message per transaction, locking with
/// FOR UPDATE SKIP LOCKED so several workers never deliver the same message at once.
/// </summary>
public sealed partial class OutboxDispatcher(IServiceScopeFactory scopes, IClock clock, OutboxOptions options, ILogger<OutboxDispatcher> logger)
{
    /// <summary>Delivers up to <paramref name="max"/> messages. Returns how many were taken.</summary>
    public async Task<int> DispatchAsync(int max, CancellationToken ct)
    {
        var taken = 0;
        while (taken < max && await DispatchOneAsync(ct))
        {
            taken++;
        }

        return taken;
    }

    private async Task<bool> DispatchOneAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        var now = clock.UtcNow;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        OutboxMessage? message;
        // Claiming looks at every tenant's queue; the handlers below then run inside the message's own tenant.
        using (scope.ServiceProvider.GetRequiredService<Identity.TenantScope>().CrossTenant())
        {
            message = await db.OutboxMessages
                .FromSql($"SELECT * FROM aftory.outbox_messages WHERE status = 'pending' AND next_attempt_at <= {now} ORDER BY next_attempt_at, id LIMIT 1 FOR UPDATE SKIP LOCKED")
                .SingleOrDefaultAsync(ct);
        }

        if (message is null)
        {
            return false;
        }

        var handlers = scope.ServiceProvider.GetServices<IOutboxHandler>().Where(h => h.Type == message.Type).ToList();
        await tx.CreateSavepointAsync("handlers", ct);
        try
        {
            if (message.TenantId is { } tenant)
            {
                scope.ServiceProvider.GetRequiredService<Identity.TenantScope>().Enter(tenant);
            }

            scope.ServiceProvider.GetRequiredService<AuditContext>().Set(AuditContext.System, "outbox", message.CorrelationId);
            foreach (var handler in handlers)
            {
                await handler.HandleAsync(message, ct);
            }

            message.Status = OutboxStatus.Processed;
            message.ProcessedAt = clock.UtcNow;
            message.Attempts++;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            AftoryMetrics.Outbox(message.Type, "processed", message.ProcessedAt.Value - message.OccurredAt);
            if (handlers.Count == 0)
            {
                LogNoHandler(logger, message.Id, message.Type);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Undo whatever the handlers wrote, keep the lock, record the failure.
            await tx.RollbackToSavepointAsync("handlers", ct);
            db.ChangeTracker.Clear();
            var attempts = message.Attempts + 1;
            var quarantine = attempts >= options.MaxAttempts;
            var next = clock.UtcNow + Backoff.Delay(attempts, options.BaseDelay, options.MaxDelay);
            var status = quarantine ? "quarantined" : "pending";
            var error = Backoff.Describe(ex);
            await db.Database.ExecuteSqlAsync(
                $"UPDATE aftory.outbox_messages SET attempts = {attempts}, status = {status}, next_attempt_at = {next}, last_error = {error} WHERE id = {message.Id}", ct);
            await tx.CommitAsync(ct);
            AftoryMetrics.Outbox(message.Type, quarantine ? "quarantined" : "failed", TimeSpan.Zero);
            LogFailed(logger, ex, message.Id, message.Type, attempts, quarantine);
        }

        return true;
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Outbox message {Id} ({Type}) has no handler; marked processed")]
    private static partial void LogNoHandler(ILogger logger, Guid id, string type);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Outbox message {Id} ({Type}) failed, attempt {Attempts}; quarantined: {Quarantined}")]
    private static partial void LogFailed(ILogger logger, Exception ex, Guid id, string type, int attempts, bool quarantined);
}

/// <summary>Exponential backoff with jitter, shared by jobs and the outbox.</summary>
public static class Backoff
{
    public static TimeSpan Delay(int attempt, TimeSpan baseDelay, TimeSpan maxDelay)
    {
        var exponential = baseDelay.TotalMilliseconds * Math.Pow(2, Math.Max(0, attempt - 1));
        var capped = Math.Min(exponential, maxDelay.TotalMilliseconds);
        // ±20 % jitter so failed work from one outage does not retry in lockstep.
        var jitter = 0.8 + (System.Security.Cryptography.RandomNumberGenerator.GetInt32(0, 401) / 1000.0);
        return TimeSpan.FromMilliseconds(Math.Min(capped * jitter, maxDelay.TotalMilliseconds));
    }

    /// <summary>Error text for diagnosis: type and message only, bounded, no stack or inner payloads.</summary>
    public static string Describe(Exception ex)
    {
        var text = $"{ex.GetType().Name}: {ex.Message}";
        return text.Length <= 2000 ? text : text[..2000];
    }
}
