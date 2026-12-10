// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// PSCP-065: fleet reads check whether an outbox event still waits for the nodes they show (NodeEvaluator.PendingAsync).
    /// After an outage the outbox can hold a hundred thousand waiting events; these partial indexes keep that check a
    /// lookup instead of a scan. Small: only waiting events of the three kinds are indexed, and they leave the index when
    /// processed.
    /// </summary>
    public partial class PendingEventIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE INDEX ix_outbox_waiting_evidence_node ON aftory.outbox_messages (tenant_id, (payload->>'nodeId'))
                    WHERE status IN ('pending', 'quarantined') AND type = 'evidence.received';
                CREATE INDEX ix_outbox_waiting_scope_installation ON aftory.outbox_messages (tenant_id, (payload->>'installationId'))
                    WHERE status IN ('pending', 'quarantined') AND type = 'installation.scope_changed';
                CREATE INDEX ix_outbox_waiting_all_nodes ON aftory.outbox_messages (tenant_id)
                    WHERE status IN ('pending', 'quarantined') AND type IN ('source.trust_changed', 'policy.changed');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP INDEX aftory.ix_outbox_waiting_all_nodes;
                DROP INDEX aftory.ix_outbox_waiting_scope_installation;
                DROP INDEX aftory.ix_outbox_waiting_evidence_node;
                """);
        }
    }
}
