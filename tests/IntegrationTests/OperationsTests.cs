// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Text.Json;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Platform;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>NFR-08 and T-NFR-03 (PSCP-051): the operations monitor turns queue, worker and ingest state into alerts.</summary>
public class OperationsTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<OperationsSnapshot> SnapshotAsync()
    {
        await using var scope = factory.Services.CreateCrossTenantScope();
        return await scope.ServiceProvider.GetRequiredService<OperationsMonitor>().SnapshotAsync(CancellationToken.None);
    }

    private async Task SqlAsync(string sql, params (string Name, object Value)[] values)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in values)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync();
    }

    private static IEnumerable<string> Codes(OperationsSnapshot s) => s.Alerts.Select(a => a.Code);

    [Fact]
    public async Task Alerts_follow_the_state_of_workers_queues_and_events_and_name_no_organisation()
    {
        var client = factory.CreateClient();
        var tenant = await factory.TenantAsync(await factory.UserAsync("ops-admin"));

        // Nobody has processed anything yet: the one critical alert.
        await SqlAsync("DELETE FROM aftory.worker_heartbeats");
        var first = await SnapshotAsync();
        Assert.Equal("critical", first.Status);
        Assert.Equal(["worker_silent"], Codes(first));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync(new Uri("/health/operations", UriKind.Relative))).StatusCode);

        await using (var scope = factory.Services.CreateCrossTenantScope())
        {
            await scope.ServiceProvider.GetRequiredService<OperationsMonitor>().BeatAsync("worker-test", DateTimeOffset.UtcNow, CancellationToken.None);
        }

        var healthy = await SnapshotAsync();
        Assert.Equal("ok", healthy.Status);
        Assert.Equal(1, healthy.WorkersSeen);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri("/health/operations", UriKind.Relative))).StatusCode);

        // A job waiting ten minutes, a dead-lettered job, an evaluation event waiting ten minutes and a quarantined one.
        var old = DateTimeOffset.UtcNow.AddMinutes(-10);
        const string Job = """
            INSERT INTO aftory.jobs (id, tenant_id, type, payload, state, attempts, max_attempts, run_after, created_at)
            VALUES (@id, @t, 'test.ops', '{}', @state, @attempts, 5, @at, @at)
            """;
        await SqlAsync(Job, ("id", Guid.NewGuid()), ("t", tenant), ("state", "queued"), ("attempts", 0), ("at", old));
        await SqlAsync(Job, ("id", Guid.NewGuid()), ("t", tenant), ("state", "dead_lettered"), ("attempts", 5), ("at", old));
        const string Outbox = """
            INSERT INTO aftory.outbox_messages (id, tenant_id, type, payload, occurred_at, status, attempts, next_attempt_at)
            VALUES (@id, @t, 'test.ops', '{}', @at, @status, 0, @at)
            """;
        await SqlAsync(Outbox, ("id", Guid.NewGuid()), ("t", tenant), ("status", "pending"), ("at", old));
        await SqlAsync(Outbox, ("id", Guid.NewGuid()), ("t", tenant), ("status", "quarantined"), ("at", old));

        var behind = await SnapshotAsync();
        Assert.Equal("warning", behind.Status);
        Assert.Equal(["job_queue_lag", "jobs_dead_lettered", "outbox_lag", "outbox_quarantined"], Codes(behind).Order(StringComparer.Ordinal));
        Assert.Equal(1, behind.JobsDue);
        Assert.InRange(behind.OldestDueJobSeconds!.Value, 590, 900);
        Assert.Equal(1, behind.JobsDeadLettered);
        Assert.Equal(1, behind.OutboxQuarantined);

        var response = await client.GetAsync(new Uri("/health/operations", UriKind.Relative));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Equal("warning", JsonDocument.Parse(body).RootElement.GetProperty("status").GetString());
        Assert.DoesNotContain(tenant.ToString(), body, StringComparison.OrdinalIgnoreCase);

        // A worker that stopped two minutes ago is silent again.
        await SqlAsync("UPDATE aftory.worker_heartbeats SET seen_at = @at", ("at", DateTimeOffset.UtcNow.AddMinutes(-3)));
        Assert.Contains("worker_silent", Codes(await SnapshotAsync()));
    }

    [Fact]
    public async Task The_operations_command_exits_with_the_severity()
    {
        await using (var scope = factory.Services.CreateCrossTenantScope())
        {
            await scope.ServiceProvider.GetRequiredService<OperationsMonitor>().BeatAsync("worker-cli", DateTimeOffset.UtcNow, CancellationToken.None);
        }

        var snapshot = await SnapshotAsync();
        var expected = snapshot.Status switch { "ok" => 0, "warning" => 1, _ => 2 };
        using var output = new StringWriter();
        Assert.Equal(expected, await Aftory.Api.Commands.OperationsCommand.RunAsync(factory.Services, output));
        Assert.Contains("\"alerts\"", output.ToString(), StringComparison.Ordinal);
    }
}
