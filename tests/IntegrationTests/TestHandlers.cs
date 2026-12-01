// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Collections.Concurrent;
using System.Text.Json;
using Aftory.Domain.Platform;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.IntegrationTests;

/// <summary>Job and outbox handlers used only by tests, registered in <see cref="PostgresApiFactory"/>.</summary>
internal static class TestHandlers
{
    public static readonly ConcurrentDictionary<Guid, int> Executions = new();
    public static readonly ConcurrentDictionary<Guid, (Guid? Scope, int VisibleMemberships)> Observed = new();

    internal sealed class Succeed : IJobHandler
    {
        public string Type => "test.succeed";

        public Task HandleAsync(Job job, CancellationToken ct)
        {
            Executions.AddOrUpdate(job.Id, 1, (_, n) => n + 1);
            return Task.CompletedTask;
        }
    }

    internal sealed class Fail : IJobHandler
    {
        public string Type => "test.fail";

        public Task HandleAsync(Job job, CancellationToken ct) => throw new InvalidOperationException("Source unavailable (test)");
    }

    /// <summary>Fails while attempt &lt;= payload.failures, then succeeds.</summary>
    internal sealed class Flaky : IJobHandler
    {
        public string Type => "test.flaky";

        public Task HandleAsync(Job job, CancellationToken ct)
        {
            var failures = JsonDocument.Parse(job.Payload).RootElement.GetProperty("failures").GetInt32();
            return job.Attempts <= failures ? throw new TimeoutException($"attempt {job.Attempts}") : Task.CompletedTask;
        }
    }

    internal sealed class Scope(TenantScope scope, AftoryDbContext db) : IJobHandler
    {
        public string Type => "test.scope";

        public async Task HandleAsync(Job job, CancellationToken ct) =>
            Observed[job.Id] = (scope.TenantId, await db.Memberships.CountAsync(ct));
    }

    internal sealed class EnqueueOnEvent(JobScheduler jobs) : IOutboxHandler
    {
        public string Type => "test.event";

        public async Task HandleAsync(OutboxMessage message, CancellationToken ct) =>
            await jobs.EnqueueAsync(message.TenantId!.Value, "test.succeed", new { source = message.Id }, idempotencyKey: $"outbox:{message.Id}", ct: ct);
    }

    internal sealed class BrokenEvent(JobScheduler jobs) : IOutboxHandler
    {
        public string Type => "test.broken";

        public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
        {
            // Writes something first, then fails: the write must not survive.
            await jobs.EnqueueAsync(message.TenantId!.Value, "test.succeed", new { }, idempotencyKey: $"broken:{message.Id}", ct: ct);
            throw new InvalidOperationException("handler bug (test)");
        }
    }
}
