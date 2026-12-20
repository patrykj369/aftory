// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SecurityAlerts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "alert_contacts",
                schema: "aftory",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    channel = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    address_protected = table.Column<string>(type: "text", nullable: false),
                    hint = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    verified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    code_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    code_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    code_attempts = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_alert_contacts", x => new { x.user_id, x.channel });
                    table.ForeignKey(
                        name: "FK_alert_contacts_users_user_id",
                        column: x => x.user_id,
                        principalSchema: "aftory",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "alert_preferences",
                schema: "aftory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    channels = table.Column<string[]>(type: "text[]", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_alert_preferences", x => new { x.tenant_id, x.user_id });
                });

            migrationBuilder.CreateTable(
                name: "alert_rules",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    product_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    min_priority = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    roles = table.Column<string[]>(type: "text[]", nullable: false),
                    user_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    channels = table.Column<string[]>(type: "text[]", nullable: false),
                    fallback = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    escalate_after_minutes = table.Column<int>(type: "integer", nullable: true),
                    escalation_roles = table.Column<string[]>(type: "text[]", nullable: false),
                    escalation_user_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    quiet_from = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                    quiet_to = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                    time_zone = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_alert_rules", x => x.id);
                    table.UniqueConstraint("AK_alert_rules_tenant_id_id", x => new { x.tenant_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "security_alerts",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    advisory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vulnerability_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    priority = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    priority_reasons = table.Column<string[]>(type: "text[]", nullable: false),
                    state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    releases = table.Column<int>(type: "integer", nullable: false),
                    matched = table.Column<int>(type: "integer", nullable: false),
                    candidates = table.Column<int>(type: "integer", nullable: false),
                    kev = table.Column<bool>(type: "boolean", nullable: false),
                    raised_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    revised_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    evaluated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    owner_id = table.Column<Guid>(type: "uuid", nullable: true),
                    acknowledged_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    acknowledged_by = table.Column<Guid>(type: "uuid", nullable: true),
                    resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    resolved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    resolved_reason = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_security_alerts", x => x.id);
                    table.UniqueConstraint("AK_security_alerts_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "FK_security_alerts_advisories_advisory_id",
                        column: x => x.advisory_id,
                        principalSchema: "aftory",
                        principalTable: "advisories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_security_alerts_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalSchema: "aftory",
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "alert_deliveries",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    alert_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    stage = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    channel = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    webhook_endpoint_id = table.Column<Guid>(type: "uuid", nullable: true),
                    webhook_delivery_id = table.Column<Guid>(type: "uuid", nullable: true),
                    rule_id = table.Column<Guid>(type: "uuid", nullable: true),
                    fallback_for = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    not_before = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_alert_deliveries", x => x.id);
                    table.ForeignKey(
                        name: "FK_alert_deliveries_security_alerts_tenant_id_alert_id",
                        columns: x => new { x.tenant_id, x.alert_id },
                        principalSchema: "aftory",
                        principalTable: "security_alerts",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "security_alert_events",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    alert_id = table.Column<Guid>(type: "uuid", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    priority = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    reasons = table.Column<string[]>(type: "text[]", nullable: false),
                    releases = table.Column<int>(type: "integer", nullable: false),
                    actor = table.Column<Guid>(type: "uuid", nullable: true),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_security_alert_events", x => x.id);
                    table.ForeignKey(
                        name: "FK_security_alert_events_security_alerts_tenant_id_alert_id",
                        columns: x => new { x.tenant_id, x.alert_id },
                        principalSchema: "aftory",
                        principalTable: "security_alerts",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_alert_deliveries_tenant_id_alert_id_revision_stage_channel_~",
                schema: "aftory",
                table: "alert_deliveries",
                columns: new[] { "tenant_id", "alert_id", "revision", "stage", "channel", "user_id", "webhook_endpoint_id" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "IX_alert_deliveries_tenant_id_created_at",
                schema: "aftory",
                table: "alert_deliveries",
                columns: new[] { "tenant_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_alert_rules_tenant_id",
                schema: "aftory",
                table: "alert_rules",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "IX_security_alert_events_tenant_id_alert_id_at",
                schema: "aftory",
                table: "security_alert_events",
                columns: new[] { "tenant_id", "alert_id", "at" });

            migrationBuilder.CreateIndex(
                name: "IX_security_alerts_advisory_id",
                schema: "aftory",
                table: "security_alerts",
                column: "advisory_id");

            migrationBuilder.CreateIndex(
                name: "IX_security_alerts_tenant_id_advisory_id_product_id",
                schema: "aftory",
                table: "security_alerts",
                columns: new[] { "tenant_id", "advisory_id", "product_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_security_alerts_tenant_id_product_id",
                schema: "aftory",
                table: "security_alerts",
                columns: new[] { "tenant_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "IX_security_alerts_tenant_id_state_priority",
                schema: "aftory",
                table: "security_alerts",
                columns: new[] { "tenant_id", "state", "priority" });

            // PSCP-091 (docs/69 §6). Rules, alerts, their history and deliveries belong to one organisation each; a person's
            // confirmed addresses (alert_contacts) belong to the person and go with the user. The alert history is never
            // rewritten, and an alert is never deleted (a resolved alert stays with its reason).
            migrationBuilder.Sql("""
                ALTER TABLE aftory.alert_rules ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.alert_rules
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                ALTER TABLE aftory.security_alerts ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.security_alerts
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                ALTER TABLE aftory.security_alert_events ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.security_alert_events
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                ALTER TABLE aftory.alert_deliveries ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.alert_deliveries
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                ALTER TABLE aftory.alert_preferences ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.alert_preferences
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                CREATE TRIGGER security_alert_events_append_only
                    BEFORE UPDATE OR DELETE ON aftory.security_alert_events
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER security_alert_events_no_truncate
                    BEFORE TRUNCATE ON aftory.security_alert_events
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER security_alerts_no_delete
                    BEFORE DELETE ON aftory.security_alerts
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER security_alerts_no_truncate
                    BEFORE TRUNCATE ON aftory.security_alerts
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS security_alerts_no_truncate ON aftory.security_alerts;
                DROP TRIGGER IF EXISTS security_alerts_no_delete ON aftory.security_alerts;
                DROP TRIGGER IF EXISTS security_alert_events_no_truncate ON aftory.security_alert_events;
                DROP TRIGGER IF EXISTS security_alert_events_append_only ON aftory.security_alert_events;
                """);

            migrationBuilder.DropTable(
                name: "alert_contacts",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "alert_deliveries",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "alert_preferences",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "alert_rules",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "security_alert_events",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "security_alerts",
                schema: "aftory");
        }
    }
}
