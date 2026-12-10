// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.IntegrationTests;

/// <summary>FR-070 idempotency (T-EV-04 groundwork) and raw-document storage with checksums.</summary>
public class IdempotencyAndStorageTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Outcome(string Id);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<Guid> TenantAsync() => await factory.TenantAsync(await factory.UserAsync("admin"));

    private Task<IdempotentResult<Outcome>> RunAsync(Guid tenant, string key, string hash, Func<Outcome> work) =>
        factory.InTenantAsync(tenant, sp => sp.GetRequiredService<IdempotencyService>()
            .ExecuteAsync(tenant, "source-1", key, hash, _ => Task.FromResult(work()), CancellationToken.None));

    [Fact]
    public async Task Same_key_and_content_replays_the_first_result_without_running_again()
    {
        var tenant = await TenantAsync();
        var runs = 0;

        var first = await RunAsync(tenant, "evt-1", "hash-a", () => new Outcome($"result-{++runs}"));
        var again = await RunAsync(tenant, "evt-1", "hash-a", () => new Outcome($"result-{++runs}"));

        Assert.Equal(IdempotencyOutcome.Created, first.Outcome);
        Assert.Equal(IdempotencyOutcome.Replayed, again.Outcome);
        Assert.Equal("result-1", again.Value!.Id);
        Assert.Equal(1, runs);
    }

    [Fact]
    public async Task Same_key_with_different_content_is_a_conflict()
    {
        var tenant = await TenantAsync();
        await RunAsync(tenant, "evt-2", "hash-a", () => new Outcome("a"));

        var other = await RunAsync(tenant, "evt-2", "hash-b", () => throw new InvalidOperationException("must not run"));

        Assert.Equal(IdempotencyOutcome.Conflict, other.Outcome);
    }

    [Fact]
    public async Task Keys_are_scoped_per_tenant()
    {
        var a = await TenantAsync();
        var b = await TenantAsync();
        await RunAsync(a, "evt-3", "hash-a", () => new Outcome("a"));

        var inB = await RunAsync(b, "evt-3", "hash-other", () => new Outcome("b"));

        Assert.Equal(IdempotencyOutcome.Created, inB.Outcome);
    }

    [Fact]
    public async Task Concurrent_first_attempts_produce_one_result()
    {
        var tenant = await TenantAsync();
        var runs = 0;

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() =>
            RunAsync(tenant, "evt-race", "hash-a", () => new Outcome($"r{Interlocked.Increment(ref runs)}")))));

        Assert.Single(results, r => r.Outcome == IdempotencyOutcome.Created);
        var winner = results.Single(r => r.Outcome == IdempotencyOutcome.Created).Value!.Id;
        Assert.All(results, r => Assert.Equal(winner, r.Value!.Id));
    }

    [Fact]
    public async Task Raw_documents_are_content_addressed_deduplicated_and_tenant_private()
    {
        var a = await TenantAsync();
        var b = await TenantAsync();
        var bytes = Encoding.UTF8.GetBytes("{\"bomFormat\":\"CycloneDX\"}");

        var first = await PutAsync(a, bytes);
        var second = await PutAsync(a, bytes);

        Assert.Equal(first.Sha256, second.Sha256);
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)), first.Sha256);
        await using (var scope = factory.Services.CreateCrossTenantScope())
        {
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<AftoryDbContext>().RawDocuments.IgnoreQueryFilters().CountAsync(d => d.TenantId == a));
        }

        var own = await factory.InTenantAsync(a, sp => sp.GetRequiredService<RawDocumentStore>().OpenAsync(first.Sha256, CancellationToken.None));
        var foreign = await factory.InTenantAsync(b, sp => sp.GetRequiredService<RawDocumentStore>().OpenAsync(first.Sha256, CancellationToken.None));
        await using (own)
        {
            using var reader = new StreamReader(own!);
            Assert.Equal("{\"bomFormat\":\"CycloneDX\"}", await reader.ReadToEndAsync());
        }

        Assert.Null(foreign);
    }

    [Fact]
    public async Task A_tampered_document_is_reported_not_served()
    {
        var tenant = await TenantAsync();
        var doc = await PutAsync(tenant, Encoding.UTF8.GetBytes("original"));
        var path = Directory.EnumerateFiles(factory.RawPath, doc.Sha256, SearchOption.AllDirectories).Single();
        File.SetAttributes(path, FileAttributes.Normal);
        await File.WriteAllTextAsync(path, "tampered");

        await Assert.ThrowsAsync<DocumentIntegrityException>(() =>
            factory.InTenantAsync(tenant, sp => sp.GetRequiredService<RawDocumentStore>().OpenAsync(doc.Sha256, CancellationToken.None)));
    }

    [Fact]
    public async Task Documents_over_the_limit_are_refused_and_leave_nothing_behind()
    {
        var tenant = await TenantAsync();

        await Assert.ThrowsAsync<DocumentTooLargeException>(() => PutAsync(tenant, new byte[1024 * 1024 + 1]));

        Assert.Empty(Directory.EnumerateFiles(Path.Combine(factory.RawPath, tenant.ToString("N")), "*", SearchOption.AllDirectories));
    }

    private Task<Domain.Platform.RawDocument> PutAsync(Guid tenant, byte[] bytes) =>
        factory.InTenantAsync(tenant, async sp =>
        {
            using var stream = new MemoryStream(bytes);
            var doc = await sp.GetRequiredService<RawDocumentStore>().PutAsync(tenant, stream, "application/json", CancellationToken.None);
            await sp.GetRequiredService<AftoryDbContext>().SaveChangesAsync();
            return doc;
        });
}
