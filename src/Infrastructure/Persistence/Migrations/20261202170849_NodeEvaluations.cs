// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class NodeEvaluations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "node_evaluations",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    node_id = table.Column<Guid>(type: "uuid", nullable: false),
                    algorithm = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    policy_revision = table.Column<int>(type: "integer", nullable: false),
                    state = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    release_id = table.Column<Guid>(type: "uuid", nullable: true),
                    valid_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reasons = table.Column<List<string>>(type: "text[]", nullable: false),
                    input_observation_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    trigger = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    evaluated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_node_evaluations", x => x.id);
                    table.ForeignKey(
                        name: "FK_node_evaluations_nodes_tenant_id_node_id",
                        columns: x => new { x.tenant_id, x.node_id },
                        principalSchema: "aftory",
                        principalTable: "nodes",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_node_evaluations_releases_tenant_id_release_id",
                        columns: x => new { x.tenant_id, x.release_id },
                        principalSchema: "aftory",
                        principalTable: "releases",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_node_evaluations_tenant_id_node_id_evaluated_at",
                schema: "aftory",
                table: "node_evaluations",
                columns: new[] { "tenant_id", "node_id", "evaluated_at" });

            migrationBuilder.CreateIndex(
                name: "IX_node_evaluations_tenant_id_release_id",
                schema: "aftory",
                table: "node_evaluations",
                columns: new[] { "tenant_id", "release_id" });

            // Recorded evaluations are the history behind FR-045; they are never rewritten.
            migrationBuilder.Sql("""
                CREATE TRIGGER node_evaluations_immutable
                    BEFORE UPDATE OR DELETE ON aftory.node_evaluations
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER node_evaluations_no_truncate
                    BEFORE TRUNCATE ON aftory.node_evaluations
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS node_evaluations_no_truncate ON aftory.node_evaluations;
                DROP TRIGGER IF EXISTS node_evaluations_immutable ON aftory.node_evaluations;
                """);

            migrationBuilder.DropTable(
                name: "node_evaluations",
                schema: "aftory");
        }
    }
}
