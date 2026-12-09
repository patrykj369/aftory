// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Api.Commands;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// T-NFR-02 (PSCP-051, docs/48 §3): the backup that scripts/backup.sh takes (pg_dump in custom format plus a copy of
/// the raw documents) brings everything back after the database and the documents are lost, "Aftory.Api verify"
/// reports the same counts before and after, the restored originals are served again, and a damaged document is
/// reported instead of passing silently.
/// </summary>
public class BackupRestoreTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static string Fixture(string dir, string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", dir, name));

    private async Task<(int Exit, string Output)> VerifyAsync()
    {
        using var output = new StringWriter();
        var exit = await VerifyCommand.RunAsync(factory.Services, output);
        return (exit, output.ToString());
    }

    private static string Counts(string verify) =>
        string.Join('\n', verify.Split('\n').Where(l => l.StartsWith("rows ", StringComparison.Ordinal) || l.StartsWith("documents ", StringComparison.Ordinal)
            || l.StartsWith("history ", StringComparison.Ordinal)));

    private static void CopyTree(string from, string to)
    {
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }

    private static void DeleteTree(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(f, FileAttributes.Normal);
        }

        Directory.Delete(path, recursive: true);
    }

    [Fact]
    public async Task A_backup_restores_database_and_documents_to_the_same_verified_state()
    {
        var admin = await factory.UserAsync("admin");
        await factory.TenantAsync(admin);
        var client = await factory.SessionAsync(admin);
        var product = (await (await client.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "bk-app", name = "Backup App" })).Content
            .ReadFromJsonAsync<JsonNode>())!["id"]!.GetValue<Guid>();
        var release = (await (await client.PostAsync(U($"/api/v1/products/{product}/releases"),
            new StringContent(Fixture("releases", "lab-app-b101.json"), Encoding.UTF8, "application/json"))).Content.ReadFromJsonAsync<JsonNode>())!["id"]!.GetValue<Guid>();
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsync(U($"/api/v1/releases/{release}/sbom-imports"),
            new StringContent(Fixture("sbom", "lab-app-b101.cdx.json"), Encoding.UTF8, "application/vnd.cyclonedx+json"))).StatusCode);
        var jobs = factory.Services.GetRequiredService<Aftory.Infrastructure.Platform.JobRunner>();
        while (await jobs.RunDueAsync(20, CancellationToken.None) > 0)
        {
        }

        var revision = (await client.GetFromJsonAsync<JsonNode>(U($"/api/v1/releases/{release}/sbom-revisions")))!["items"]![0]!["id"]!.GetValue<Guid>();
        var original = await client.GetByteArrayAsync(U($"/api/v1/sbom-revisions/{revision}/document"));

        var before = await VerifyAsync();
        Assert.True(before.Exit == 0, before.Output);
        Assert.Contains("documents checked: 1", before.Output, StringComparison.Ordinal);

        // Backup, as scripts/backup.sh takes it.
        var backupDir = Path.Combine(Path.GetTempPath(), $"aftory-backup-{Guid.NewGuid():N}");
        var watch = Stopwatch.StartNew();
        await factory.ExecInDatabaseAsync("pg_dump", "-U", "postgres", "-d", "aftory_test", "-Fc", "--no-owner", "-f", "/tmp/aftory.dump");
        CopyTree(factory.RawPath, backupDir);
        var backupTook = watch.Elapsed;

        try
        {
            // The disaster: schema and documents gone.
            await factory.ExecInDatabaseAsync("psql", "-U", "postgres", "-d", "aftory_test", "-v", "ON_ERROR_STOP=1", "-c", "DROP SCHEMA aftory CASCADE");
            DeleteTree(factory.RawPath);
            NpgsqlConnection.ClearAllPools();
            Assert.NotEqual(HttpStatusCode.OK, (await client.GetAsync(U($"/api/v1/sbom-revisions/{revision}/document"))).StatusCode);

            // The restore, as scripts/restore.sh does it.
            watch.Restart();
            await factory.ExecInDatabaseAsync("pg_restore", "-U", "postgres", "-d", "aftory_test", "--no-owner", "--exit-on-error", "/tmp/aftory.dump");
            CopyTree(backupDir, factory.RawPath);
            NpgsqlConnection.ClearAllPools();
            var after = await VerifyAsync();
            var restoreTook = watch.Elapsed;

            Assert.True(after.Exit == 0, after.Output);
            Assert.Equal(Counts(before.Output), Counts(after.Output));
            Assert.Equal(original, await client.GetByteArrayAsync(U($"/api/v1/sbom-revisions/{revision}/document")));
            Assert.True(backupTook < TimeSpan.FromMinutes(1) && restoreTook < TimeSpan.FromMinutes(1), $"backup {backupTook}, restore {restoreTook}");

            // The guards came back with the schema: history still cannot be rewritten.
            await using var connection = new NpgsqlConnection(factory.ConnectionString);
            await connection.OpenAsync();
            await using var rewrite = new NpgsqlCommand("DELETE FROM aftory.audit_events", connection);
            await Assert.ThrowsAsync<PostgresException>(() => rewrite.ExecuteNonQueryAsync());

            // A damaged document is reported, with no content in the output.
            var file = Directory.EnumerateFiles(factory.RawPath, "*", SearchOption.AllDirectories).Single();
            File.SetAttributes(file, FileAttributes.Normal);
            await File.AppendAllTextAsync(file, " ");
            var damaged = await VerifyAsync();
            Assert.Equal(1, damaged.Exit);
            Assert.Contains("PROBLEM document changed", damaged.Output, StringComparison.Ordinal);
        }
        finally
        {
            DeleteTree(backupDir);
        }
    }
}
