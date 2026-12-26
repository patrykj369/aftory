// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// T-SEC-03 over the whole schema (PSCP-050): every database guard against rewriting history, listed from the
/// database itself and kept in docs/47, so a table that loses its guard, or a new history table without one,
/// shows up as a diff in review. Each guarded table also refuses TRUNCATE in practice.
/// </summary>
public class AppendOnlyInventoryTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Guard(string Table, string Function, string Level, string Events);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<List<Guard>> GuardsAsync()
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        // tgtype bits: 1 row-level, 8 DELETE, 16 UPDATE, 32 TRUNCATE (pg_trigger.h).
        await using var command = new NpgsqlCommand("""
            SELECT c.relname, p.proname, (t.tgtype & 1) = 1,
                   concat_ws(', ', CASE WHEN t.tgtype & 16 = 16 THEN 'UPDATE' END,
                                   CASE WHEN t.tgtype & 8 = 8 THEN 'DELETE' END,
                                   CASE WHEN t.tgtype & 32 = 32 THEN 'TRUNCATE' END)
            FROM pg_trigger t
            JOIN pg_class c ON c.oid = t.tgrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            JOIN pg_proc p ON p.oid = t.tgfoid
            -- The triggers "<table>_product" guard nothing: they copy the product from the parent row (docs/104).
            WHERE n.nspname = 'aftory' AND NOT t.tgisinternal AND p.proname <> c.relname || '_product'
            ORDER BY c.relname, p.proname, 3 DESC, 4
            """, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var guards = new List<Guard>();
        while (await reader.ReadAsync())
        {
            guards.Add(new Guard(reader.GetString(0), reader.GetString(1), reader.GetBoolean(2) ? "row" : "statement", reader.GetString(3)));
        }

        return guards;
    }

    [Fact]
    public async Task Every_history_guard_in_the_database_is_listed_in_docs_47()
    {
        var guards = await GuardsAsync();
        Assert.True(guards.Count > 40, $"Only {guards.Count} guards found.");
        Assert.All(guards, g => Assert.Matches("^(reject_|guard_)", g.Function));
        Assert.Contains(guards, g => g.Table == "audit_events" && g.Events.Contains("DELETE", StringComparison.Ordinal));
        Assert.Contains(guards, g => g.Table == "observations" && g.Events.Contains("UPDATE", StringComparison.Ordinal));

        var md = new StringBuilder();
        md.Append("| Tabela | Funkcja | Poziom | Odrzuca |\n|---|---|---|---|\n");
        foreach (var g in guards)
        {
            md.Append($"| `{g.Table}` | `{g.Function}` | {g.Level} | {g.Events} |\n");
        }

        md.Append($"\n{guards.Select(g => g.Table).Distinct().Count()} tabel, {guards.Count} wyzwalaczy.\n");
        RouteSecurityTests.AssertGeneratedSection("append-only", md.ToString());
    }

    [Fact]
    public async Task Every_table_that_refuses_truncate_refuses_it_even_from_direct_sql()
    {
        var tables = (await GuardsAsync()).Where(g => g.Events.Contains("TRUNCATE", StringComparison.Ordinal)).Select(g => g.Table).Distinct().ToList();
        Assert.NotEmpty(tables);
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        foreach (var table in tables)
        {
            await using var transaction = await connection.BeginTransactionAsync();
            await using var command = new NpgsqlCommand($"TRUNCATE aftory.\"{table}\" CASCADE", connection, transaction);
            var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
            Assert.Contains("rejected", error.MessageText, StringComparison.Ordinal);
            await transaction.RollbackAsync();
        }
    }
}
