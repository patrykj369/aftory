// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FleetEvaluations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "fleet_evaluations",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    installation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    algorithm = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    evidence_policy_revision = table.Column<int>(type: "integer", nullable: false),
                    lifecycle_policy_revision = table.Column<int>(type: "integer", nullable: true),
                    freshness = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    consistency = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    support_state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    update_state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    reasons = table.Column<List<string>>(type: "text[]", nullable: false),
                    nodes_in_scope = table.Column<int>(type: "integer", nullable: false),
                    nodes_fresh = table.Column<int>(type: "integer", nullable: false),
                    releases = table.Column<string>(type: "jsonb", nullable: false),
                    valid_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    trigger = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    evaluated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_fleet_evaluations", x => x.id);
                    table.CheckConstraint("ck_fleet_evaluations_nodes", "nodes_in_scope >= 0 AND nodes_fresh BETWEEN 0 AND nodes_in_scope");
                    table.ForeignKey(
                        name: "FK_fleet_evaluations_installations_tenant_id_installation_id",
                        columns: x => new { x.tenant_id, x.installation_id },
                        principalSchema: "aftory",
                        principalTable: "installations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_fleet_evaluations_tenant_id_installation_id_evaluated_at",
                schema: "aftory",
                table: "fleet_evaluations",
                columns: new[] { "tenant_id", "installation_id", "evaluated_at" });

            // Recorded evaluations are history (FR-028): never changed, never deleted.
            migrationBuilder.Sql("""
                CREATE TRIGGER fleet_evaluations_immutable
                    BEFORE UPDATE OR DELETE ON aftory.fleet_evaluations
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER fleet_evaluations_no_truncate
                    BEFORE TRUNCATE ON aftory.fleet_evaluations
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS fleet_evaluations_no_truncate ON aftory.fleet_evaluations;
                DROP TRIGGER IF EXISTS fleet_evaluations_immutable ON aftory.fleet_evaluations;
                """);

            migrationBuilder.DropTable(
                name: "fleet_evaluations",
                schema: "aftory");
        }
    }
}
