// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-051 retention by compaction (owner decision 2026-12-09, docs/48 §4): repeated heartbeats and repeated node
/// evaluations go, every change and the ends of every run stay, and nothing but the compaction may delete.
/// </summary>
public class RetentionTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Created(Guid Id);
    private sealed record SourceRef(Guid Id);
    private sealed record Detail(SourceRef Source);
    private sealed record Issued(string Token);
    private sealed record Receipt(Guid EvidenceId);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static async Task<T> Expect<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == status, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task<(Guid Tenant, Guid Node, HttpClient Collector)> LabAsync()
    {
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        var client = await factory.SessionAsync(admin);
        var product = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "ret-app", name = "Retention App" }), HttpStatusCode.Created);
        var customer = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "ret-cust", name = "Customer" }), HttpStatusCode.Created);
        var installation = (await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/installations"),
            new { externalId = "ret-prod", customerId = customer.Id, productId = product.Id, environment = "production" }), HttpStatusCode.Created)).Id;
        var node = (await Expect<Created>(await client.PostAsJsonAsync(U($"/api/v1/installations/{installation}/nodes"),
            new { externalId = "ret-node", nodeType = "server" }), HttpStatusCode.Created)).Id;
        var source = (await Expect<Detail>(await client.PostAsJsonAsync(U("/api/v1/sources"),
            new { name = "Collector", type = "collector", allowedKinds = new[] { "runtime" } }), HttpStatusCode.Created)).Source.Id;
        await Expect<JsonObject>(await client.PutAsJsonAsync(U($"/api/v1/sources/{source}/scope"), new { installationIds = new[] { installation }, nodeIds = Array.Empty<Guid>() }));
        await Expect<JsonObject>(await client.PostAsync(U($"/api/v1/sources/{source}/activate"), null));
        var token = (await Expect<Issued>(await client.PostAsync(U($"/api/v1/sources/{source}/credentials"), null), HttpStatusCode.Created)).Token;
        var collector = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        collector.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (tenant, node, collector);
    }

    /// <summary>One heartbeat, then the evaluation it causes, as the worker does it.</summary>
    private async Task<Guid> BeatAsync(HttpClient collector, int minute, DateTimeOffset processStart)
    {
        var observed = DateTimeOffset.UtcNow.AddMinutes(-40 + minute);
        var evt = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["eventId"] = $"ret-{minute}",
            ["kind"] = "runtime",
            ["installationExternalId"] = "ret-prod",
            ["nodeExternalId"] = "ret-node",
            ["observedAt"] = observed.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            ["processStartedAt"] = processStart.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            ["method"] = "collector-sdk-in-process-v1",
            ["artifacts"] = new JsonArray(new JsonObject { ["name"] = "Ret.dll", ["algorithm"] = "sha256", ["digest"] = new string('d', 64) }),
        };
        var receipt = await Expect<Receipt>(await collector.PostAsync(U("/api/v1/ingest/events"),
            new StringContent(evt.ToJsonString(), Encoding.UTF8, "application/json")), HttpStatusCode.Accepted);
        var outbox = factory.Services.GetRequiredService<OutboxDispatcher>();
        while (await outbox.DispatchAsync(50, CancellationToken.None) > 0)
        {
        }

        return receipt.EvidenceId;
    }

    private async Task<T> InTenantDbAsync<T>(Guid tenant, Func<IServiceProvider, AftoryDbContext, Task<T>> work)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantScope>().Enter(tenant);
        scope.ServiceProvider.GetRequiredService<AuditContext>().Set(AuditContext.System, "test:retention", null);
        return await work(scope.ServiceProvider, scope.ServiceProvider.GetRequiredService<AftoryDbContext>());
    }

    private Task<CompactionResult> CompactAsync(Guid tenant, int afterDays) => InTenantDbAsync(tenant, (sp, db) =>
        new RetentionCompaction(db, sp.GetRequiredService<AuditLog>(), sp.GetRequiredService<IClock>(), new RetentionOptions { CompactAfterDays = afterDays })
            .CompactAsync(tenant, CancellationToken.None));

    [Fact]
    public async Task Compaction_removes_only_the_middle_of_repeated_runs_and_keeps_every_change()
    {
        var (tenant, node, collector) = await LabAsync();
        var firstStart = DateTimeOffset.UtcNow.AddHours(-2);
        var restart = DateTimeOffset.UtcNow.AddMinutes(-35);
        var ids = new List<Guid>();
        for (var m = 0; m < 6; m++)
        {
            ids.Add(await BeatAsync(collector, m, firstStart));
        }

        for (var m = 6; m < 10; m++)
        {
            ids.Add(await BeatAsync(collector, m, restart));
        }

        var (evaluationsBefore, current) = await InTenantDbAsync(tenant, async (_, db) =>
        {
            var all = await db.NodeEvaluations.Where(e => e.NodeId == node).OrderBy(e => e.EvaluatedAt).ThenBy(e => e.Id).ToListAsync();
            return (all.Count, all[^1]);
        });
        Assert.True(evaluationsBefore >= 5, $"Only {evaluationsBefore} evaluations were recorded.");

        // Everything is younger than 90 days: the default keeps all of it.
        Assert.Equal((0, 0), await CompactAsync(tenant, 90) is var kept ? (kept.Evaluations, kept.Observations) : default);

        var result = await CompactAsync(tenant, 0);
        Assert.True(result.Evaluations > 0 && result.Observations > 0, $"Removed {result.Evaluations} evaluations and {result.Observations} observations.");

        var left = await InTenantDbAsync(tenant, (_, db) => db.Observations.Select(o => o.Id).ToListAsync());
        // The first and last heartbeat of both runs stay; so does the first one after the restart (the change).
        Assert.Contains(ids[0], left);
        Assert.Contains(ids[5], left);
        Assert.Contains(ids[6], left);
        Assert.Contains(ids[9], left);
        Assert.Equal(10 - result.Observations, left.Count);
        Assert.DoesNotContain(ids[2], left);

        var after = await InTenantDbAsync(tenant, async (_, db) =>
            await db.NodeEvaluations.Where(e => e.NodeId == node).OrderBy(e => e.EvaluatedAt).ThenBy(e => e.Id).ToListAsync());
        Assert.Equal(evaluationsBefore - result.Evaluations, after.Count);
        Assert.Equal(current.Id, after[^1].Id);
        // Every remaining evaluation still points at an observation that exists.
        Assert.All(after.SelectMany(e => e.InputObservationIds), id => Assert.Contains(id, left));

        var audit = await InTenantDbAsync(tenant, (_, db) => db.AuditEvents.Where(a => a.TenantId == tenant && a.Action == "retention.compacted").ToListAsync());
        Assert.Single(audit);

        // A second run finds nothing more to remove.
        Assert.Equal(0, (await CompactAsync(tenant, 0)).Observations);
    }

    [Theory]
    [InlineData("DELETE FROM aftory.observations")]
    [InlineData("DELETE FROM aftory.node_evaluations")]
    [InlineData("DELETE FROM aftory.observation_recognitions")]
    [InlineData("UPDATE aftory.observations SET method = 'x'")]
    [InlineData("TRUNCATE aftory.observations CASCADE")]
    public async Task Outside_the_compaction_history_still_cannot_be_deleted_or_changed(string sql)
    {
        var (_, _, collector) = await LabAsync();
        await BeatAsync(collector, 0, DateTimeOffset.UtcNow.AddHours(-1));
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        Assert.Contains("rejected", error.MessageText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Compaction_is_refused_for_an_update_even_inside_its_own_setting()
    {
        var (_, _, collector) = await LabAsync();
        await BeatAsync(collector, 0, DateTimeOffset.UtcNow.AddHours(-1));
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var tx = await connection.BeginTransactionAsync();
        await using (var set = new NpgsqlCommand("SET LOCAL aftory.retention = 'compaction'", connection, tx))
        {
            await set.ExecuteNonQueryAsync();
        }

        await using var command = new NpgsqlCommand("UPDATE aftory.observations SET method = 'x'", connection, tx);
        await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
    }
}
