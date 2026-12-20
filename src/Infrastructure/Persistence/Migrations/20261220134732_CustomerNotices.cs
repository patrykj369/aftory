// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CustomerNotices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "communication_settings",
                schema: "aftory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sender_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    two_person_approval = table.Column<bool>(type: "boolean", nullable: false),
                    auto_propose = table.Column<bool>(type: "boolean", nullable: false),
                    propose_from = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_communication_settings", x => x.tenant_id);
                });

            migrationBuilder.CreateTable(
                name: "customer_communications",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vulnerability_id = table.Column<Guid>(type: "uuid", nullable: false),
                    advisory_id = table.Column<Guid>(type: "uuid", nullable: true),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: true),
                    state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    origin = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    priority = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    approved_revision = table.Column<int>(type: "integer", nullable: true),
                    approved_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    approved_fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    sent_revision = table.Column<int>(type: "integer", nullable: true),
                    sent_by = table.Column<Guid>(type: "uuid", nullable: true),
                    send_requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_customer_communications", x => x.id);
                    table.UniqueConstraint("AK_customer_communications_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "FK_customer_communications_campaigns_tenant_id_campaign_id",
                        columns: x => new { x.tenant_id, x.campaign_id },
                        principalSchema: "aftory",
                        principalTable: "campaigns",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_communications_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalSchema: "aftory",
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_communications_vulnerabilities_tenant_id_vulnerabi~",
                        columns: x => new { x.tenant_id, x.vulnerability_id },
                        principalSchema: "aftory",
                        principalTable: "vulnerabilities",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "customer_security_contacts",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    external_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    language = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    address_protected = table.Column<string>(type: "text", nullable: false),
                    hint = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    address_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    verified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    verified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    verification_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    status_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_customer_security_contacts", x => x.id);
                    table.UniqueConstraint("AK_customer_security_contacts_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "FK_customer_security_contacts_customers_tenant_id_customer_id",
                        columns: x => new { x.tenant_id, x.customer_id },
                        principalSchema: "aftory",
                        principalTable: "customers",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "communication_events",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    communication_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    actor = table.Column<Guid>(type: "uuid", nullable: true),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_communication_events", x => x.id);
                    table.ForeignKey(
                        name: "FK_communication_events_customer_communications_tenant_id_comm~",
                        columns: x => new { x.tenant_id, x.communication_id },
                        principalSchema: "aftory",
                        principalTable: "customer_communications",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "communication_revisions",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    communication_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    content = table.Column<string>(type: "text", nullable: false),
                    overrides = table.Column<string>(type: "text", nullable: false),
                    recipients = table.Column<string>(type: "text", nullable: false),
                    fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    template_text = table.Column<bool>(type: "boolean", nullable: false),
                    author = table.Column<Guid>(type: "uuid", nullable: true),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_communication_revisions", x => x.id);
                    table.ForeignKey(
                        name: "FK_communication_revisions_customer_communications_tenant_id_c~",
                        columns: x => new { x.tenant_id, x.communication_id },
                        principalSchema: "aftory",
                        principalTable: "customer_communications",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "communication_deliveries",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    communication_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    contact_id = table.Column<Guid>(type: "uuid", nullable: false),
                    language = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    round = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    requested_by = table.Column<Guid>(type: "uuid", nullable: true),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_error = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_communication_deliveries", x => x.id);
                    table.ForeignKey(
                        name: "FK_communication_deliveries_customer_communications_tenant_id_~",
                        columns: x => new { x.tenant_id, x.communication_id },
                        principalSchema: "aftory",
                        principalTable: "customer_communications",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_communication_deliveries_customer_security_contacts_tenant_~",
                        columns: x => new { x.tenant_id, x.contact_id },
                        principalSchema: "aftory",
                        principalTable: "customer_security_contacts",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_communication_deliveries_tenant_id_communication_id_revisio~",
                schema: "aftory",
                table: "communication_deliveries",
                columns: new[] { "tenant_id", "communication_id", "revision", "contact_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_communication_deliveries_tenant_id_contact_id",
                schema: "aftory",
                table: "communication_deliveries",
                columns: new[] { "tenant_id", "contact_id" });

            migrationBuilder.CreateIndex(
                name: "IX_communication_events_tenant_id_communication_id_at",
                schema: "aftory",
                table: "communication_events",
                columns: new[] { "tenant_id", "communication_id", "at" });

            migrationBuilder.CreateIndex(
                name: "IX_communication_revisions_tenant_id_communication_id_number",
                schema: "aftory",
                table: "communication_revisions",
                columns: new[] { "tenant_id", "communication_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_customer_communications_tenant_id_campaign_id",
                schema: "aftory",
                table: "customer_communications",
                columns: new[] { "tenant_id", "campaign_id" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_communications_tenant_id_product_id_vulnerability_~",
                schema: "aftory",
                table: "customer_communications",
                columns: new[] { "tenant_id", "product_id", "vulnerability_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_customer_communications_tenant_id_state",
                schema: "aftory",
                table: "customer_communications",
                columns: new[] { "tenant_id", "state" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_communications_tenant_id_vulnerability_id",
                schema: "aftory",
                table: "customer_communications",
                columns: new[] { "tenant_id", "vulnerability_id" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_security_contacts_tenant_id_customer_id_address_ha~",
                schema: "aftory",
                table: "customer_security_contacts",
                columns: new[] { "tenant_id", "customer_id", "address_hash" },
                unique: true,
                filter: "status <> 'removed'");

            migrationBuilder.CreateIndex(
                name: "IX_customer_security_contacts_tenant_id_customer_id_external_id",
                schema: "aftory",
                table: "customer_security_contacts",
                columns: new[] { "tenant_id", "customer_id", "external_id" },
                unique: true,
                filter: "external_id IS NOT NULL");

            // Organisation rows only (docs/17); revisions and history are append-only, notices, deliveries and contacts are never deleted (docs/70 §7).
            migrationBuilder.Sql("""
                ALTER TABLE aftory.customer_security_contacts ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.customer_security_contacts
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                ALTER TABLE aftory.customer_communications ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.customer_communications
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                ALTER TABLE aftory.communication_revisions ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.communication_revisions
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                ALTER TABLE aftory.communication_events ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.communication_events
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                ALTER TABLE aftory.communication_deliveries ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.communication_deliveries
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                ALTER TABLE aftory.communication_settings ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.communication_settings
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                CREATE TRIGGER communication_revisions_append_only
                    BEFORE UPDATE OR DELETE ON aftory.communication_revisions
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER communication_revisions_no_truncate
                    BEFORE TRUNCATE ON aftory.communication_revisions
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER communication_events_append_only
                    BEFORE UPDATE OR DELETE ON aftory.communication_events
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER communication_events_no_truncate
                    BEFORE TRUNCATE ON aftory.communication_events
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER customer_communications_no_delete
                    BEFORE DELETE ON aftory.customer_communications
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER customer_communications_no_truncate
                    BEFORE TRUNCATE ON aftory.customer_communications
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER communication_deliveries_no_delete
                    BEFORE DELETE ON aftory.communication_deliveries
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER communication_deliveries_no_truncate
                    BEFORE TRUNCATE ON aftory.communication_deliveries
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER customer_security_contacts_no_delete
                    BEFORE DELETE ON aftory.customer_security_contacts
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER customer_security_contacts_no_truncate
                    BEFORE TRUNCATE ON aftory.customer_security_contacts
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS communication_revisions_no_truncate ON aftory.communication_revisions;
                DROP TRIGGER IF EXISTS communication_revisions_append_only ON aftory.communication_revisions;
                DROP TRIGGER IF EXISTS communication_events_no_truncate ON aftory.communication_events;
                DROP TRIGGER IF EXISTS communication_events_append_only ON aftory.communication_events;
                DROP TRIGGER IF EXISTS customer_communications_no_truncate ON aftory.customer_communications;
                DROP TRIGGER IF EXISTS customer_communications_no_delete ON aftory.customer_communications;
                DROP TRIGGER IF EXISTS communication_deliveries_no_truncate ON aftory.communication_deliveries;
                DROP TRIGGER IF EXISTS communication_deliveries_no_delete ON aftory.communication_deliveries;
                DROP TRIGGER IF EXISTS customer_security_contacts_no_truncate ON aftory.customer_security_contacts;
                DROP TRIGGER IF EXISTS customer_security_contacts_no_delete ON aftory.customer_security_contacts;
                """);

            migrationBuilder.DropTable(
                name: "communication_deliveries",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "communication_events",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "communication_revisions",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "communication_settings",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "customer_security_contacts",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "customer_communications",
                schema: "aftory");
        }
    }
}
