// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Aftory.Infrastructure.Persistence;

/// <summary>
/// Applies pending migrations as an explicit, separate step ("Aftory.Api migrate"),
/// never implicitly on API start-up, so upgrades stay controlled (docs/06 §7).
/// </summary>
/// <remarks>
/// Migrations run as the owner role (<c>ConnectionStrings:AftoryMigrations</c>, falling back to
/// <c>ConnectionStrings:Aftory</c> on a developer machine). After them the step makes sure the runtime roles exist
/// (docs/17 §2): <c>aftory_app</c> without login holds the table privileges, and <c>aftory_api</c> and
/// <c>aftory_worker</c> log in as its members with the passwords from <c>Database:ApiRolePassword</c> and
/// <c>Database:WorkerRolePassword</c>. None of them owns a table, is superuser or bypasses row-level security, so the
/// policies bind them. The step is idempotent and runs on every migrate, which also repairs the grants after a restore
/// into a fresh server (roles are not part of a database dump).
/// </remarks>
public static partial class DatabaseMigrator
{
    public const string MigrationsConnectionStringName = "AftoryMigrations";
    public const string AppRole = "aftory_app";
    public const string ApiRole = "aftory_api";
    public const string WorkerRole = "aftory_worker";

    public static async Task<int> MigrateAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        var configuration = services.GetRequiredService<IConfiguration>();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(DatabaseMigrator));
        var connectionString = configuration.GetConnectionString(MigrationsConnectionStringName)
            ?? configuration.GetConnectionString(DependencyInjection.ConnectionStringName)
            ?? throw new InvalidOperationException("No connection string for migrations (ConnectionStrings__AftoryMigrations).");

        var options = new DbContextOptionsBuilder<AftoryDbContext>()
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", AftoryDbContext.Schema))
            .Options;
        await using (var db = new AftoryDbContext(options))
        {
            var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
            LogPending(logger, pending.Count, pending);
            await db.Database.MigrateAsync(cancellationToken);
        }

        await using (var connection = new NpgsqlConnection(connectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await EnsureRuntimeRolesAsync(connection, configuration, logger, cancellationToken);
            await RecordVersionAsync(connection, logger, cancellationToken);
        }

        await using (var scope = services.CreateAsyncScope())
        {
            var encrypted = await KeyEncryption.EncryptStoredKeysAsync(scope.ServiceProvider, connectionString, cancellationToken);
            if (encrypted > 0)
            {
                LogKeysEncrypted(logger, encrypted);
            }
        }

        LogDone(logger);
        return 0;
    }

    /// <summary>
    /// The upgrade history (PSCP-081): the first migrate of each version adds a row; running it again changes nothing.
    /// A rollback restores the database from before the upgrade, so the newer version's row goes with it.
    /// </summary>
    private static async Task RecordVersionAsync(NpgsqlConnection connection, ILogger logger, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(
            "INSERT INTO aftory.instance_versions (version, revision, installed_at) VALUES (@v, @r, now()) ON CONFLICT (version) DO NOTHING",
            connection);
        command.Parameters.AddWithValue("v", Platform.AftoryVersion.Current);
        command.Parameters.AddWithValue("r", (object?)Platform.AftoryVersion.Revision ?? DBNull.Value);
        if (await command.ExecuteNonQueryAsync(ct) == 1)
        {
            LogVersionRecorded(logger, Platform.AftoryVersion.Current);
        }
    }

    private static async Task EnsureRuntimeRolesAsync(NpgsqlConnection connection, IConfiguration configuration, ILogger logger, CancellationToken ct)
    {
        await Execute(connection, $"""
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = '{AppRole}') THEN
                    CREATE ROLE {AppRole} NOLOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE;
                END IF;
            END;
            $$;
            GRANT USAGE ON SCHEMA aftory TO {AppRole};
            GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA aftory TO {AppRole};
            REVOKE INSERT, UPDATE, DELETE ON aftory.__ef_migrations_history FROM {AppRole};
            GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA aftory TO {AppRole};
            GRANT EXECUTE ON ALL FUNCTIONS IN SCHEMA aftory TO {AppRole};
            """, ct);

        foreach (var (role, key) in new[] { (ApiRole, "Database:ApiRolePassword"), (WorkerRole, "Database:WorkerRolePassword") })
        {
            var password = configuration[key];
            if (string.IsNullOrEmpty(password))
            {
                LogRoleSkipped(logger, role, key);
                continue;
            }

            // DDL takes no parameters, so the server quotes the name and password itself (format %I / %L).
            await using var build = new NpgsqlCommand("""
                SELECT format(CASE WHEN EXISTS (SELECT 1 FROM pg_roles WHERE rolname = @role)
                                   THEN 'ALTER ROLE %I WITH LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE PASSWORD %L'
                                   ELSE 'CREATE ROLE %I WITH LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE PASSWORD %L' END,
                              @role, @password)
                """, connection);
            build.Parameters.AddWithValue("role", role);
            build.Parameters.AddWithValue("password", password);
            var statement = (string)(await build.ExecuteScalarAsync(ct))!;
            await Execute(connection, statement, ct);
            await Execute(connection, $"GRANT {AppRole} TO {role}", ct);
            LogRoleReady(logger, role);
        }
    }

    private static async Task Execute(NpgsqlConnection connection, string sql, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(ct);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Applying {Count} pending migration(s): {Migrations}")]
    private static partial void LogPending(ILogger logger, int count, IReadOnlyList<string> migrations);

    [LoggerMessage(Level = LogLevel.Information, Message = "Database role {Role} is ready")]
    private static partial void LogRoleReady(ILogger logger, string role);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Database role {Role} not created: {Setting} is not set")]
    private static partial void LogRoleSkipped(ILogger logger, string role, string setting);

    [LoggerMessage(Level = LogLevel.Information, Message = "Encrypted {Count} stored data-protection key(s)")]
    private static partial void LogKeysEncrypted(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Database schema is up to date")]
    private static partial void LogDone(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "First run of Aftory {Version} on this database recorded")]
    private static partial void LogVersionRecorded(ILogger logger, string version);
}
