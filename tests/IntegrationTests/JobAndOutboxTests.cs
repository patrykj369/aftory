// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Json;
using Aftory.Domain.Identity;
using Aftory.Domain.Platform;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Aftory.IntegrationTests;

/// <summary>Jobs and outbox: retry, dead-letter, manual retry, worker restart, concurrency and tenant isolation (FR-074).</summary>
public class JobAndOutboxTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record JobDto(Guid Id, string Type, string State, int Attempts, int MaxAttempts, string? Error);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private JobRunner Runner => factory.Services.GetRequiredService<JobRunner>();

    private Task<Job> EnqueueAsync(Guid tenant, string type, object payload, int? maxAttempts = null, string? key = null) =>
        factory.InTenantAsync(tenant, async sp =>
        {
            var job = await sp.GetRequiredService<JobScheduler>().EnqueueAsync(tenant, type, payload, key, maxAttempts);
            await sp.GetRequiredService<AftoryDbContext>().SaveChangesAsync();
            return job;
        });

    private async Task<Job> StateAsync(Guid id)
    {
        await using var scope = factory.Services.CreateCrossTenantScope();
        return await scope.ServiceProvider.GetRequiredService<AftoryDbContext>().Jobs.IgnoreQueryFilters().AsNoTracking().SingleAsync(j => j.Id == id);
    }

    /// <summary>Runs the worker until the job reaches a terminal state (bounded).</summary>
    private async Task<Job> DrainAsync(Guid id, JobRunner? runner = null)
    {
        for (var i = 0; i < 50; i++)
        {
            var job = await StateAsync(id);
            if (job.State is JobState.Succeeded or JobState.DeadLettered)
            {
                return job;
            }

            await (runner ?? Runner).RunDueAsync(10, CancellationToken.None);
            await Task.Delay(10);
        }

        return await StateAsync(id);
    }

    private async Task<(Guid Admin, Guid Tenant)> TenantAsync()
    {
        var admin = await factory.UserAsync("admin");
        return (admin, await factory.TenantAsync(admin));
    }

    [Fact]
    public async Task A_job_runs_once_and_its_status_is_visible_only_in_its_tenant()
    {
        var (admin, tenant) = await TenantAsync();
        var (other, _) = await TenantAsync();
        var job = await EnqueueAsync(tenant, "test.succeed", new { n = 1 });

        var done = await DrainAsync(job.Id);

        Assert.Equal(JobState.Succeeded, done.State);
        Assert.Equal(1, TestHandlers.Executions[job.Id]);
        var mine = await (await factory.SessionAsync(admin)).GetFromJsonAsync<JobDto>(U($"/api/v1/jobs/{job.Id}"));
        Assert.Equal("succeeded", mine!.State);
        Assert.Equal(HttpStatusCode.NotFound, (await (await factory.SessionAsync(other)).GetAsync(U($"/api/v1/jobs/{job.Id}"))).StatusCode);
    }

    [Fact]
    public async Task Handlers_run_inside_the_tenant_scope_of_their_job()
    {
        var (_, tenant) = await TenantAsync();
        await TenantAsync();
        var job = await EnqueueAsync(tenant, "test.scope", new { });

        await DrainAsync(job.Id);

        var (scope, visible) = TestHandlers.Observed[job.Id];
        Assert.Equal(tenant, scope);
        Assert.Equal(1, visible); // only this tenant's single membership, not the other tenant's
    }

    [Fact]
    public async Task Transient_failures_are_retried_with_backoff_until_success()
    {
        var (_, tenant) = await TenantAsync();
        var job = await EnqueueAsync(tenant, "test.flaky", new { failures = 2 }, maxAttempts: 5);

        var done = await DrainAsync(job.Id);

        Assert.Equal(JobState.Succeeded, done.State);
        Assert.Equal(3, done.Attempts);
    }

    [Fact]
    public async Task Exhausted_jobs_are_dead_lettered_and_can_be_retried_by_hand()
    {
        var (admin, tenant) = await TenantAsync();
        var viewer = await factory.UserAsync("viewer");
        await factory.AddMemberAsync(tenant, viewer, Role.Viewer);
        var job = await EnqueueAsync(tenant, "test.fail", new { }, maxAttempts: 3);

        var dead = await DrainAsync(job.Id);

        Assert.Equal(JobState.DeadLettered, dead.State);
        Assert.Equal(3, dead.Attempts);
        Assert.Contains("Source unavailable", dead.LastError);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await factory.SessionAsync(viewer)).PostAsync(U($"/api/v1/jobs/{job.Id}/retry"), null)).StatusCode);

        var admins = await factory.SessionAsync(admin);
        var retry = await admins.PostAsync(U($"/api/v1/jobs/{job.Id}/retry"), null);
        Assert.Equal(HttpStatusCode.Accepted, retry.StatusCode);
        var queued = await retry.Content.ReadFromJsonAsync<JobDto>();
        Assert.Equal("queued", queued!.State);
        Assert.Equal(0, queued.Attempts);
        Assert.Equal(JobState.DeadLettered, (await DrainAsync(job.Id)).State);
    }

    [Fact]
    public async Task Only_failed_or_dead_lettered_jobs_can_be_retried()
    {
        var (admin, tenant) = await TenantAsync();
        var job = await EnqueueAsync(tenant, "test.succeed", new { });
        await DrainAsync(job.Id);

        var response = await (await factory.SessionAsync(admin)).PostAsync(U($"/api/v1/jobs/{job.Id}/retry"), null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task A_job_abandoned_by_a_crashed_worker_is_taken_over_after_its_lease()
    {
        var (_, tenant) = await TenantAsync();
        var job = await EnqueueAsync(tenant, "test.succeed", new { }, maxAttempts: 3);
        await using (var scope = factory.Services.CreateCrossTenantScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
            var expired = DateTimeOffset.UtcNow.AddMinutes(-1);
            await db.Database.ExecuteSqlAsync($"UPDATE aftory.jobs SET state = 'running', attempts = 1, lease_owner = 'crashed-worker', lease_expires_at = {expired} WHERE id = {job.Id}");
        }

        var done = await DrainAsync(job.Id);

        Assert.Equal(JobState.Succeeded, done.State);
        Assert.Equal(2, done.Attempts);
        Assert.Null(done.LeaseOwner);
    }

    [Fact]
    public async Task A_job_still_leased_by_a_live_worker_is_not_taken()
    {
        var (_, tenant) = await TenantAsync();
        var job = await EnqueueAsync(tenant, "test.succeed", new { });
        await using (var scope = factory.Services.CreateCrossTenantScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
            var future = DateTimeOffset.UtcNow.AddMinutes(5);
            await db.Database.ExecuteSqlAsync($"UPDATE aftory.jobs SET state = 'running', attempts = 1, lease_owner = 'live-worker', lease_expires_at = {future} WHERE id = {job.Id}");
        }

        await Runner.RunDueAsync(50, CancellationToken.None);

        var still = await StateAsync(job.Id);
        Assert.Equal(JobState.Running, still.State);
        Assert.Equal("live-worker", still.LeaseOwner);
        Assert.False(TestHandlers.Executions.ContainsKey(job.Id));
    }

    [Fact]
    public async Task Lease_expiry_on_the_last_attempt_dead_letters_instead_of_looping()
    {
        var (_, tenant) = await TenantAsync();
        var job = await EnqueueAsync(tenant, "test.succeed", new { }, maxAttempts: 2);
        await using (var scope = factory.Services.CreateCrossTenantScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
            var expired = DateTimeOffset.UtcNow.AddMinutes(-1);
            await db.Database.ExecuteSqlAsync($"UPDATE aftory.jobs SET state = 'running', attempts = 2, lease_owner = 'crashed-worker', lease_expires_at = {expired} WHERE id = {job.Id}");
        }

        var done = await DrainAsync(job.Id);

        Assert.Equal(JobState.DeadLettered, done.State);
        Assert.Contains("Lease expired", done.LastError);
    }

    [Fact]
    public async Task Concurrent_workers_run_each_job_exactly_once()
    {
        var (_, tenant) = await TenantAsync();
        var ids = new List<Guid>();
        for (var i = 0; i < 30; i++)
        {
            ids.Add((await EnqueueAsync(tenant, "test.succeed", new { i })).Id);
        }

        var options = factory.Services.GetRequiredService<JobOptions>();
        var scopes = factory.Services.GetRequiredService<IServiceScopeFactory>();
        var clock = factory.Services.GetRequiredService<Domain.Time.IClock>();
        var workers = Enumerable.Range(0, 4)
            .Select(_ => new JobRunner(scopes, clock, options, NullLogger<JobRunner>.Instance))
            .Select(r => Task.Run(() => r.RunDueAsync(100, CancellationToken.None)));
        await Task.WhenAll(workers);

        foreach (var id in ids)
        {
            Assert.Equal(JobState.Succeeded, (await StateAsync(id)).State);
            Assert.Equal(1, TestHandlers.Executions[id]);
        }
    }

    [Fact]
    public async Task Enqueue_with_the_same_idempotency_key_returns_the_existing_job()
    {
        var (_, tenant) = await TenantAsync();

        var first = await EnqueueAsync(tenant, "test.succeed", new { }, key: "release-42");
        var second = await EnqueueAsync(tenant, "test.succeed", new { }, key: "release-42");

        Assert.Equal(first.Id, second.Id);
    }

    [Fact]
    public async Task Outbox_events_exist_only_if_the_change_commits()
    {
        var (_, tenant) = await TenantAsync();
        Guid rolledBack;
        await using (var scope = factory.Services.CreateCrossTenantScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
            await using var tx = await db.Database.BeginTransactionAsync();
            rolledBack = scope.ServiceProvider.GetRequiredService<Outbox>().Add("test.event", tenant, new { }).Id;
            await db.SaveChangesAsync();
            await tx.RollbackAsync();
        }

        await using var check = factory.Services.CreateCrossTenantScope();
        Assert.False(await check.ServiceProvider.GetRequiredService<AftoryDbContext>().OutboxMessages.AnyAsync(m => m.Id == rolledBack));
    }

    [Fact]
    public async Task Outbox_events_are_delivered_once_and_turn_into_jobs()
    {
        var (_, tenant) = await TenantAsync();
        Guid messageId;
        await using (var scope = factory.Services.CreateCrossTenantScope())
        {
            messageId = scope.ServiceProvider.GetRequiredService<Outbox>().Add("test.event", tenant, new { release = "r1" }).Id;
            await scope.ServiceProvider.GetRequiredService<AftoryDbContext>().SaveChangesAsync();
        }

        var dispatcher = factory.Services.GetRequiredService<OutboxDispatcher>();
        await dispatcher.DispatchAsync(100, CancellationToken.None);
        await dispatcher.DispatchAsync(100, CancellationToken.None);

        await using var check = factory.Services.CreateCrossTenantScope();
        var db = check.ServiceProvider.GetRequiredService<AftoryDbContext>();
        var message = await db.OutboxMessages.SingleAsync(m => m.Id == messageId);
        Assert.Equal(OutboxStatus.Processed, message.Status);
        var job = await db.Jobs.IgnoreQueryFilters().SingleAsync(j => j.IdempotencyKey == $"outbox:{messageId}");
        Assert.Equal(tenant, job.TenantId);
    }

    [Fact]
    public async Task A_failing_outbox_handler_leaves_no_partial_writes_and_is_quarantined()
    {
        var (_, tenant) = await TenantAsync();
        Guid messageId;
        await using (var scope = factory.Services.CreateCrossTenantScope())
        {
            messageId = scope.ServiceProvider.GetRequiredService<Outbox>().Add("test.broken", tenant, new { }).Id;
            await scope.ServiceProvider.GetRequiredService<AftoryDbContext>().SaveChangesAsync();
        }

        var dispatcher = factory.Services.GetRequiredService<OutboxDispatcher>();
        for (var i = 0; i < 5; i++)
        {
            await dispatcher.DispatchAsync(100, CancellationToken.None);
            await Task.Delay(10);
        }

        await using var check = factory.Services.CreateCrossTenantScope();
        var db = check.ServiceProvider.GetRequiredService<AftoryDbContext>();
        var message = await db.OutboxMessages.SingleAsync(m => m.Id == messageId);
        Assert.Equal(OutboxStatus.Quarantined, message.Status);
        Assert.Equal(2, message.Attempts);
        Assert.Contains("handler bug", message.LastError);
        Assert.False(await db.Jobs.IgnoreQueryFilters().AnyAsync(j => j.IdempotencyKey == $"broken:{messageId}"));
    }
}
