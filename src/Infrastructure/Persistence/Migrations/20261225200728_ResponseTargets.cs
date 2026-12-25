// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ResponseTargets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "clock_from",
                schema: "aftory",
                table: "security_alerts",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "waiting_since",
                schema: "aftory",
                table: "security_alerts",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.CreateTable(
                name: "response_targets",
                schema: "aftory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    targets = table.Column<string>(type: "jsonb", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_response_targets", x => x.tenant_id);
                    table.ForeignKey(
                        name: "FK_response_targets_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "aftory",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            // Alerts from before: the clock counts from when they were raised, opened again or made more urgent the last time.
            migrationBuilder.Sql("""
                UPDATE aftory.security_alerts a SET clock_from = c.at, waiting_since = GREATEST(c.at, COALESCE(
                    (SELECT max(e.at) FROM aftory.security_alert_events e WHERE e.tenant_id = a.tenant_id AND e.alert_id = a.id AND e.kind = 'handed_over'), c.at))
                FROM (SELECT x.id, COALESCE((SELECT max(e.at) FROM aftory.security_alert_events e WHERE e.tenant_id = x.tenant_id AND e.alert_id = x.id
                        AND e.kind IN ('raised', 'reopened', 'priority_raised')), x.raised_at) AS at FROM aftory.security_alerts x) c
                WHERE c.id = a.id;
                ALTER TABLE aftory.response_targets ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.response_targets
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "response_targets",
                schema: "aftory");

            migrationBuilder.DropColumn(
                name: "clock_from",
                schema: "aftory",
                table: "security_alerts");

            migrationBuilder.DropColumn(
                name: "waiting_since",
                schema: "aftory",
                table: "security_alerts");
        }
    }
}
