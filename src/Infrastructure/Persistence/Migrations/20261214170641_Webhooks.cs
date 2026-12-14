// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Webhooks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "webhook_endpoints",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    url_protected = table.Column<string>(type: "text", nullable: false),
                    url_hint = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    host = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    port = table.Column<int>(type: "integer", nullable: false),
                    format = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    language = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: false),
                    topics = table.Column<string[]>(type: "text[]", nullable: false),
                    secret_protected = table.Column<string>(type: "text", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    secret_rotated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_webhook_endpoints", x => x.id);
                    table.UniqueConstraint("AK_webhook_endpoints_tenant_id_id", x => new { x.tenant_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "webhook_signals",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    topic = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    key = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    raised_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    cleared_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_webhook_signals", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "webhook_deliveries",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    endpoint_id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    last_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_status_code = table.Column<int>(type: "integer", nullable: true),
                    last_error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    delivered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_webhook_deliveries", x => x.id);
                    table.ForeignKey(
                        name: "FK_webhook_deliveries_webhook_endpoints_tenant_id_endpoint_id",
                        columns: x => new { x.tenant_id, x.endpoint_id },
                        principalSchema: "aftory",
                        principalTable: "webhook_endpoints",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_webhook_deliveries_tenant_id_endpoint_id_created_at",
                schema: "aftory",
                table: "webhook_deliveries",
                columns: new[] { "tenant_id", "endpoint_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_webhook_endpoints_tenant_id_name",
                schema: "aftory",
                table: "webhook_endpoints",
                columns: new[] { "tenant_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_webhook_signals_tenant_id_key",
                schema: "aftory",
                table: "webhook_signals",
                columns: new[] { "tenant_id", "key" },
                unique: true,
                filter: "cleared_at IS NULL");

            // Settings and delivery log of the organisation's webhooks (docs/55); not evidence, so not append-only.
            migrationBuilder.Sql("""
                ALTER TABLE aftory.webhook_endpoints ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.webhook_endpoints
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                ALTER TABLE aftory.webhook_deliveries ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.webhook_deliveries
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                ALTER TABLE aftory.webhook_signals ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.webhook_signals
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "webhook_deliveries",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "webhook_signals",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "webhook_endpoints",
                schema: "aftory");
        }
    }
}
