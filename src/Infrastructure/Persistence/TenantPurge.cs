// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using Npgsql;

namespace Aftory.Infrastructure.Persistence;

/// <summary>What <see cref="TenantPurge.PurgeAsync"/> removed.</summary>
public sealed record TenantPurgeResult(Guid TenantId, long Rows, int Tables, int Users);

/// <summary>
/// End of a pilot (PSCP-052, docs/02 §5 "usunięcie danych pilota", docs/50 §6): removes one organisation and everything it
/// owns, including the append-only history (observations, evaluations, audit), in one transaction. The only path that
/// deletes history besides retention compaction, so it runs as the database owner from the migrate container, never from
/// the API or the worker: the runtime roles cannot do it. Requires a role that may set session_replication_role
/// (the owner from deploy/compose.yaml is one), because the history guards are row triggers that refuse every DELETE.
/// Users left without any membership are removed too. One platform audit row (no tenant) records the purge with counts
/// only. Backups taken earlier still hold the data; docs/50 §6 says what to do with them.
/// </summary>
public static class TenantPurge
{
    public static async Task<TenantPurgeResult?> PurgeAsync(string ownerConnectionString, string slug, string actor, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(ownerConnectionString);
        await connection.OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);

        Guid tenantId;
        await using (var find = new NpgsqlCommand("SELECT id FROM aftory.tenants WHERE slug = @slug FOR UPDATE", connection, tx))
        {
            find.Parameters.AddWithValue("slug", slug);
            if (await find.ExecuteScalarAsync(ct) is not Guid id)
            {
                return null;
            }

            tenantId = id;
        }

        var members = new List<Guid>();
        await using (var users = new NpgsqlCommand("SELECT DISTINCT user_id FROM aftory.memberships WHERE tenant_id = @t", connection, tx))
        {
            users.Parameters.AddWithValue("t", tenantId);
            await using var reader = await users.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                members.Add(reader.GetGuid(0));
            }
        }

        var tables = new List<string>();
        await using (var list = new NpgsqlCommand("""
            SELECT c.table_name FROM information_schema.columns c
              JOIN information_schema.tables t ON t.table_schema = c.table_schema AND t.table_name = c.table_name
             WHERE c.table_schema = 'aftory' AND c.column_name = 'tenant_id' AND t.table_type = 'BASE TABLE'
             ORDER BY c.table_name
            """, connection, tx))
        await using (var reader = await list.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                tables.Add(reader.GetString(0));
            }
        }

        // Row guards and foreign keys are triggers; replica mode skips both for this transaction only. Every row of the
        // organisation goes, and no other organisation can reference them (docs/17), so nothing is left dangling.
        await Execute(connection, tx, "SET LOCAL session_replication_role = replica; SELECT set_config('aftory.cross_tenant', 'on', true)", ct);
        long rows = 0;
        foreach (var table in tables)
        {
            await using var delete = new NpgsqlCommand($"DELETE FROM aftory.\"{table}\" WHERE tenant_id = @t", connection, tx);
            delete.Parameters.AddWithValue("t", tenantId);
            rows += await delete.ExecuteNonQueryAsync(ct);
        }

        await using (var tenant = new NpgsqlCommand("DELETE FROM aftory.tenants WHERE id = @t", connection, tx))
        {
            tenant.Parameters.AddWithValue("t", tenantId);
            rows += await tenant.ExecuteNonQueryAsync(ct);
        }

        // Back to normal checks: a user still referenced anywhere (another organisation) stays.
        await Execute(connection, tx, "SET LOCAL session_replication_role = origin", ct);
        var removedUsers = 0;
        if (members.Count > 0)
        {
            await using var orphans = new NpgsqlCommand("""
                DELETE FROM aftory.users u
                 WHERE u.id = ANY(@ids) AND NOT EXISTS (SELECT 1 FROM aftory.memberships m WHERE m.user_id = u.id)
                """, connection, tx);
            orphans.Parameters.AddWithValue("ids", members.ToArray());
            removedUsers = await orphans.ExecuteNonQueryAsync(ct);
        }

        await using (var audit = new NpgsqlCommand("""
            INSERT INTO aftory.audit_events (id, tenant_id, occurred_at, actor_type, actor_id, action, object_type, object_id, outcome, details)
            VALUES (@id, NULL, now(), 'operator', @actor, 'tenant.purged', 'tenant', @tenant, 'succeeded', CAST(@details AS jsonb))
            """, connection, tx))
        {
            audit.Parameters.AddWithValue("id", Guid.CreateVersion7());
            audit.Parameters.AddWithValue("actor", actor);
            audit.Parameters.AddWithValue("tenant", tenantId.ToString());
            audit.Parameters.AddWithValue("details", JsonSerializer.Serialize(new { slug, rows, tables = tables.Count, users = removedUsers }));
            await audit.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
        return new TenantPurgeResult(tenantId, rows, tables.Count, removedUsers);
    }

    private static async Task Execute(NpgsqlConnection connection, NpgsqlTransaction tx, string sql, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, connection, tx);
        await command.ExecuteNonQueryAsync(ct);
    }
}
