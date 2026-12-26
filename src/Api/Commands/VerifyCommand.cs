// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Aftory.Api.Commands;

/// <summary>
/// Consistency check after a restore or an incident (NFR-07, T-NFR-02, PSCP-051): "Aftory.Api verify". Checks that the
/// schema is at the latest migration, that the database guards against rewriting history are in place, and that every
/// stored original document exists with its recorded SHA-256 and size. Prints counts per table so two runs (before the
/// backup, after the restore) can be compared. Exit code 0 when consistent, 1 otherwise. Prints no tenant data.
/// </summary>
internal static class VerifyCommand
{
    /// <summary>Tables whose counts are printed: the history a restore must bring back whole.</summary>
    internal static readonly string[] CountedTables =
    [
        "tenants", "memberships", "products", "releases", "sbom_revisions", "finding_imports", "installations", "nodes", "sources",
        "observations", "node_evaluations", "campaigns", "campaign_reports", "fleet_evaluations", "fleet_reports", "raw_documents", "audit_events",
    ];

    /// <summary>The fewest history guards a migrated database has (docs/47 §8 lists them all).</summary>
    internal const int MinimumGuards = 70;

    public static async Task<int> RunAsync(IServiceProvider services, TextWriter output)
    {
        // Counts and document checks over every organisation: an operator command, numbers and hashes only.
        await using var scope = services.GetRequiredService<IServiceScopeFactory>().CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        var problems = new List<string>();

        var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
        if (pending.Count > 0)
        {
            problems.Add($"{pending.Count} migrations not applied (run: Aftory.Api migrate)");
        }

        await using var connection = new NpgsqlConnection(db.Database.GetConnectionString());
        await connection.OpenAsync();
        await TenantSession.ApplyAsync(connection, null, null, crossTenant: true, null, CancellationToken.None);
        await using (var guards = new NpgsqlCommand("""
            SELECT count(*) FROM pg_trigger t JOIN pg_class c ON c.oid = t.tgrelid JOIN pg_namespace n ON n.oid = c.relnamespace
             WHERE n.nspname = 'aftory' AND NOT t.tgisinternal
            """, connection))
        {
            var count = (long)(await guards.ExecuteScalarAsync())!;
            await output.WriteLineAsync($"history guards: {count}");
            if (pending.Count == 0 && count < MinimumGuards)
            {
                problems.Add($"only {count} history guards, expected at least {MinimumGuards}");
            }
        }

        foreach (var table in CountedTables)
        {
            await using var command = new NpgsqlCommand($"SELECT count(*) FROM aftory.\"{table}\"", connection);
            await output.WriteLineAsync($"rows {table}: {(long)(await command.ExecuteScalarAsync())!}");
        }

        var (checkedDocuments, documentProblems) = await scope.ServiceProvider.GetRequiredService<RawDocumentStore>().VerifyAllAsync(CancellationToken.None);
        await output.WriteLineAsync($"documents checked: {checkedDocuments}");
        problems.AddRange(documentProblems.Select(p => $"document {p}"));

        foreach (var problem in problems)
        {
            await output.WriteLineAsync($"PROBLEM {problem}");
        }

        await output.WriteLineAsync(problems.Count == 0 ? "consistent" : $"{problems.Count} problems");
        return problems.Count == 0 ? 0 : 1;
    }
}
