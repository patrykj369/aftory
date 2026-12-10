// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-059: the database is the second barrier. The runtime roles cannot escape row-level security, every table with
/// tenant_id has the policy, the tenant scope reaches the session, and the data-protection keys are stored encrypted.
/// </summary>
public class RowLevelSecurityTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Every_table_with_tenant_id_has_row_level_security_and_the_isolation_policy()
    {
        var missing = await OwnerListAsync("""
            SELECT c.relname FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
             WHERE n.nspname = 'aftory' AND c.relkind = 'r'
               AND EXISTS (SELECT 1 FROM pg_attribute a WHERE a.attrelid = c.oid AND a.attname = 'tenant_id' AND NOT a.attisdropped)
               AND (NOT c.relrowsecurity OR NOT EXISTS (SELECT 1 FROM pg_policies p WHERE p.schemaname = 'aftory' AND p.tablename = c.relname AND p.policyname = 'tenant_isolation'))
            """);
        Assert.Empty(missing);
        Assert.True((await OwnerListAsync("SELECT tablename FROM pg_policies WHERE schemaname = 'aftory' AND policyname = 'tenant_isolation'")).Count >= 50);
    }

    [Theory]
    [InlineData(DatabaseMigrator.ApiRole)]
    [InlineData(DatabaseMigrator.WorkerRole)]
    public async Task The_runtime_roles_cannot_escape_the_policies_or_change_the_schema(string role)
    {
        var flags = await OwnerListAsync($"""
            SELECT concat_ws(',', CASE WHEN rolsuper THEN 'superuser' END, CASE WHEN rolbypassrls THEN 'bypassrls' END,
                                  CASE WHEN rolcreaterole THEN 'createrole' END, CASE WHEN rolcreatedb THEN 'createdb' END)
              FROM pg_roles WHERE rolname = '{role}'
            """);
        Assert.Equal([string.Empty], flags);
        Assert.Empty(await OwnerListAsync($"SELECT tablename FROM pg_tables WHERE schemaname = 'aftory' AND tableowner = '{role}'"));
        Assert.Empty(await OwnerListAsync($"""
            SELECT c.relname FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
             WHERE n.nspname = 'aftory' AND c.relkind = 'r' AND has_table_privilege('{role}', c.oid, 'TRUNCATE')
            """));
        Assert.Equal(["false"], await OwnerListAsync($"SELECT has_table_privilege('{role}', 'aftory.__ef_migrations_history', 'INSERT')::text"));
        Assert.Equal(["false"], await OwnerListAsync($"SELECT has_schema_privilege('{role}', 'aftory', 'CREATE')::text"));
    }

    [Fact]
    public async Task The_runtime_role_sees_no_rows_without_a_tenant_and_only_its_tenant_with_one()
    {
        var alice = await factory.UserAsync("alice");
        var bob = await factory.UserAsync("bob");
        var a = await factory.TenantAsync(alice);
        var b = await factory.TenantAsync(bob);

        await using var connection = new NpgsqlConnection(factory.RuntimeConnectionString);
        await connection.OpenAsync();
        Assert.Equal(0L, await ScalarAsync(connection, "SELECT count(*) FROM aftory.memberships"));
        Assert.Equal(0L, await ScalarAsync(connection, "SELECT count(*) FROM aftory.invitations"));

        await ScalarAsync(connection, $"SELECT set_config('aftory.tenant_id', '{a}', false)");
        Assert.Equal(1L, await ScalarAsync(connection, "SELECT count(*) FROM aftory.memberships"));
        Assert.Equal(0L, await ScalarAsync(connection, $"SELECT count(*) FROM aftory.memberships WHERE tenant_id = '{b}'"));
        Assert.Equal(0, await ExecuteAsync(connection, $"UPDATE aftory.memberships SET roles = 1 WHERE tenant_id = '{b}'"));

        // Writing a row for another organisation is refused by the policy's WITH CHECK.
        var ex = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connection, $"""
            INSERT INTO aftory.memberships (tenant_id, user_id, roles, status, created_at) VALUES ('{b}', '{alice}', 1, 0, now())
            """));
        Assert.Equal("42501", ex.SqlState);

        await ScalarAsync(connection, "SELECT set_config('aftory.tenant_id', '', false), set_config('aftory.cross_tenant', 'on', false)");
        Assert.Equal(2L, await ScalarAsync(connection, $"SELECT count(*) FROM aftory.memberships WHERE tenant_id IN ('{a}', '{b}')"));
    }

    [Fact]
    public async Task The_request_scope_reaches_the_session_so_switching_the_filter_off_still_shows_one_tenant()
    {
        var alice = await factory.UserAsync("alice");
        var bob = await factory.UserAsync("bob");
        var a = await factory.TenantAsync(alice);
        var b = await factory.TenantAsync(bob);

        var seen = await factory.InTenantAsync(a, async sp =>
        {
            var db = sp.GetRequiredService<AftoryDbContext>();
            var inside = await db.Memberships.IgnoreQueryFilters().Select(m => m.TenantId).Distinct().ToListAsync();
            await using var tx = await db.Database.BeginTransactionAsync();
            await tx.CreateSavepointAsync("probe");
            using (sp.GetRequiredService<TenantScope>().CrossTenant())
            {
                Assert.Contains(b, await db.Memberships.IgnoreQueryFilters().Where(m => m.TenantId == b).Select(m => m.TenantId).ToListAsync());
            }

            // A rollback undoes set_config too; the next command must run as the tenant again, not as cross-tenant.
            await tx.RollbackToSavepointAsync("probe");
            var afterRollback = await db.Memberships.IgnoreQueryFilters().Select(m => m.TenantId).Distinct().ToListAsync();
            await tx.RollbackAsync();
            var afterTransaction = await db.Memberships.IgnoreQueryFilters().Select(m => m.TenantId).Distinct().ToListAsync();
            return (inside, afterRollback, afterTransaction);
        });

        Assert.Equal([a], seen.inside);
        Assert.Equal([a], seen.afterRollback);
        Assert.Equal([a], seen.afterTransaction);
    }

    [Fact]
    public async Task Readiness_accepts_the_runtime_role_and_the_check_names_the_owner_as_a_problem()
    {
        var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(new Uri("/health/ready", UriKind.Relative))).StatusCode);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            Assert.Null(await ProductionGuards.RoleProblemAsync(scope.ServiceProvider.GetRequiredService<AftoryDbContext>(), CancellationToken.None));
        }

        var owner = new DbContextOptionsBuilder<AftoryDbContext>().UseNpgsql(factory.ConnectionString).Options;
        await using var ownerDb = new AftoryDbContext(owner);
        Assert.Contains("superuser", await ProductionGuards.RoleProblemAsync(ownerDb, CancellationToken.None), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Data_protection_keys_are_stored_encrypted_and_plaintext_ones_are_encrypted_by_migrate()
    {
        // A key written before PSCP-059: plaintext, by a key ring without an encryptor.
        var legacyDir = Directory.CreateTempSubdirectory("aftory-dp-");
        try
        {
            var legacy = new ServiceCollection().AddDataProtection().SetApplicationName("aftory")
                .PersistKeysToFileSystem(legacyDir).Services.BuildServiceProvider();
            var secret = legacy.GetRequiredService<IDataProtectionProvider>().CreateProtector("rls-test").Protect("integration key");
            var legacyXml = await File.ReadAllTextAsync(Directory.GetFiles(legacyDir.FullName, "key-*.xml").Single());
            Assert.Contains("<masterKey", legacyXml, StringComparison.Ordinal);
            await using (var connection = new NpgsqlConnection(factory.ConnectionString))
            {
                await connection.OpenAsync();
                await using var insert = new NpgsqlCommand("INSERT INTO aftory.data_protection_keys (friendly_name, xml) VALUES ('legacy-test', @xml)", connection);
                insert.Parameters.AddWithValue("xml", legacyXml);
                await insert.ExecuteNonQueryAsync();
            }

            await DatabaseMigrator.MigrateAsync(factory.Services);

            var stored = await OwnerListAsync("SELECT xml FROM aftory.data_protection_keys");
            Assert.NotEmpty(stored);
            Assert.All(stored, xml =>
            {
                Assert.Contains("aftoryEncryptedKey", xml, StringComparison.Ordinal);
                Assert.DoesNotContain("<masterKey", xml, StringComparison.Ordinal);
            });

            // The application still reads what the old key protected: the key ring decrypts with the configured secret.
            var protection = factory.Services.GetRequiredService<IDataProtectionProvider>();
            Assert.Equal("integration key", protection.CreateProtector("rls-test").Unprotect(secret));

            // A second migrate finds nothing left to encrypt.
            var before = await OwnerListAsync("SELECT xml FROM aftory.data_protection_keys ORDER BY id");
            await DatabaseMigrator.MigrateAsync(factory.Services);
            Assert.Equal(before, await OwnerListAsync("SELECT xml FROM aftory.data_protection_keys ORDER BY id"));
        }
        finally
        {
            legacyDir.Delete(recursive: true);
        }
    }

    private async Task<List<string>> OwnerListAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync())
        {
            rows.Add(reader.IsDBNull(0) ? string.Empty : reader.GetValue(0).ToString()!);
        }

        return rows;
    }

    private static async Task<object?> ScalarAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync();
    }

    private static async Task<int> ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteNonQueryAsync();
    }
}
