// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PublicAdvisories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "public_advisories",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    communication_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vulnerability_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tracking_id = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    year = table.Column<int>(type: "integer", nullable: false),
                    sequence = table.Column<int>(type: "integer", nullable: false),
                    language = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "character varying(10000)", maxLength: 10000, nullable: false),
                    remediation = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    remediation_text = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    remediation_url = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    left_out_releases = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    allowed_words = table.Column<List<string>>(type: "text[]", nullable: false),
                    edited_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    edited_by = table.Column<Guid>(type: "uuid", nullable: true),
                    prepared_document = table.Column<string>(type: "text", nullable: true),
                    prepared_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    prepared_summary = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    prepared_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    prepared_by = table.Column<Guid>(type: "uuid", nullable: true),
                    prepared_from_revision = table.Column<int>(type: "integer", nullable: true),
                    prepared_from_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    published_version = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    revision = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_public_advisories", x => x.id);
                    table.UniqueConstraint("AK_public_advisories_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "FK_public_advisories_customer_communications_tenant_id_communi~",
                        columns: x => new { x.tenant_id, x.communication_id },
                        principalSchema: "aftory",
                        principalTable: "customer_communications",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_public_advisories_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalSchema: "aftory",
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_public_advisories_vulnerabilities_tenant_id_vulnerability_id",
                        columns: x => new { x.tenant_id, x.vulnerability_id },
                        principalSchema: "aftory",
                        principalTable: "vulnerabilities",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "public_advisory_settings",
                schema: "aftory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    publisher_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    publisher_namespace = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    base_url = table.Column<string>(type: "character varying(301)", maxLength: 301, nullable: false),
                    id_prefix = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    contact_details = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    signing_key = table.Column<string>(type: "text", nullable: false),
                    signing_key_fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_public_advisory_settings", x => x.tenant_id);
                });

            migrationBuilder.CreateTable(
                name: "public_advisory_versions",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    advisory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    summary = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    released_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    document = table.Column<string>(type: "text", nullable: false),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    sha512 = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    html = table.Column<string>(type: "text", nullable: false),
                    signature = table.Column<string>(type: "text", nullable: false),
                    signing_key = table.Column<string>(type: "text", nullable: false),
                    signing_key_fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    source_revision = table.Column<int>(type: "integer", nullable: false),
                    source_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    prepared_by = table.Column<Guid>(type: "uuid", nullable: true),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    published_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_public_advisory_versions", x => x.id);
                    table.ForeignKey(
                        name: "FK_public_advisory_versions_public_advisories_tenant_id_adviso~",
                        columns: x => new { x.tenant_id, x.advisory_id },
                        principalSchema: "aftory",
                        principalTable: "public_advisories",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_public_advisories_tenant_id_communication_id",
                schema: "aftory",
                table: "public_advisories",
                columns: new[] { "tenant_id", "communication_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_public_advisories_tenant_id_product_id",
                schema: "aftory",
                table: "public_advisories",
                columns: new[] { "tenant_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "IX_public_advisories_tenant_id_tracking_id",
                schema: "aftory",
                table: "public_advisories",
                columns: new[] { "tenant_id", "tracking_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_public_advisories_tenant_id_vulnerability_id",
                schema: "aftory",
                table: "public_advisories",
                columns: new[] { "tenant_id", "vulnerability_id" });

            migrationBuilder.CreateIndex(
                name: "IX_public_advisories_tenant_id_year_sequence",
                schema: "aftory",
                table: "public_advisories",
                columns: new[] { "tenant_id", "year", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_public_advisory_versions_tenant_id_advisory_id_number",
                schema: "aftory",
                table: "public_advisory_versions",
                columns: new[] { "tenant_id", "advisory_id", "number" },
                unique: true);

            // A published version is what the public got (docs/82, docs/47 §8): it never changes. The advisory row holds the text being
            // worked on and settings change, so those two have no history guard.
            migrationBuilder.Sql("""
                ALTER TABLE aftory.public_advisories ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.public_advisories
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                ALTER TABLE aftory.public_advisory_versions ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.public_advisory_versions
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                CREATE TRIGGER public_advisory_versions_immutable
                    BEFORE UPDATE OR DELETE ON aftory.public_advisory_versions
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER public_advisory_versions_no_truncate
                    BEFORE TRUNCATE ON aftory.public_advisory_versions
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                ALTER TABLE aftory.public_advisory_settings ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.public_advisory_settings
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS public_advisory_versions_no_truncate ON aftory.public_advisory_versions;
                DROP TRIGGER IF EXISTS public_advisory_versions_immutable ON aftory.public_advisory_versions;
                """);

            migrationBuilder.DropTable(
                name: "public_advisory_settings",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "public_advisory_versions",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "public_advisories",
                schema: "aftory");
        }
    }
}
