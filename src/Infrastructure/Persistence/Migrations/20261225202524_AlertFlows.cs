// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AlertFlows : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "alert_flow_runs",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    flow_id = table.Column<Guid>(type: "uuid", nullable: false),
                    flow_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    alert_id = table.Column<Guid>(type: "uuid", nullable: false),
                    trigger = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    results = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_alert_flow_runs", x => x.id);
                    table.ForeignKey(
                        name: "FK_alert_flow_runs_security_alerts_tenant_id_alert_id",
                        columns: x => new { x.tenant_id, x.alert_id },
                        principalSchema: "aftory",
                        principalTable: "security_alerts",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "alert_flows",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    triggers = table.Column<string[]>(type: "text[]", nullable: false),
                    min_priority = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    product_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    team_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    only_kev = table.Column<bool>(type: "boolean", nullable: false),
                    actions = table.Column<string>(type: "jsonb", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_alert_flows", x => x.id);
                    table.ForeignKey(
                        name: "FK_alert_flows_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "aftory",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_alert_flow_runs_tenant_id_alert_id",
                schema: "aftory",
                table: "alert_flow_runs",
                columns: new[] { "tenant_id", "alert_id" });

            migrationBuilder.CreateIndex(
                name: "IX_alert_flow_runs_tenant_id_event_id_flow_id",
                schema: "aftory",
                table: "alert_flow_runs",
                columns: new[] { "tenant_id", "event_id", "flow_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_alert_flow_runs_tenant_id_flow_id_at",
                schema: "aftory",
                table: "alert_flow_runs",
                columns: new[] { "tenant_id", "flow_id", "at" });

            migrationBuilder.CreateIndex(
                name: "IX_alert_flows_tenant_id",
                schema: "aftory",
                table: "alert_flows",
                column: "tenant_id");

            migrationBuilder.Sql("""
                ALTER TABLE aftory.alert_flows ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.alert_flows
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                ALTER TABLE aftory.alert_flow_runs ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.alert_flow_runs
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                CREATE TRIGGER alert_flow_runs_append_only
                    BEFORE UPDATE OR DELETE ON aftory.alert_flow_runs
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER alert_flow_runs_no_truncate
                    BEFORE TRUNCATE ON aftory.alert_flow_runs
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "alert_flow_runs",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "alert_flows",
                schema: "aftory");
        }
    }
}
