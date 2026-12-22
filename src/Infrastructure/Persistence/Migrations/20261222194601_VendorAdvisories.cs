// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class VendorAdvisories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "sbom_platform_components",
                schema: "aftory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ordinal = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    version = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    cpe = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    product = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sbom_platform_components", x => new { x.tenant_id, x.revision_id, x.ordinal });
                    table.ForeignKey(
                        name: "FK_sbom_platform_components_sbom_revisions_tenant_id_revision_~",
                        columns: x => new { x.tenant_id, x.revision_id },
                        principalSchema: "aftory",
                        principalTable: "sbom_revisions",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "sbom_platform_reads",
                schema: "aftory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision_id = table.Column<Guid>(type: "uuid", nullable: false),
                    components = table.Column<int>(type: "integer", nullable: false),
                    read_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sbom_platform_reads", x => new { x.tenant_id, x.revision_id });
                    table.ForeignKey(
                        name: "FK_sbom_platform_reads_sbom_revisions_tenant_id_revision_id",
                        columns: x => new { x.tenant_id, x.revision_id },
                        principalSchema: "aftory",
                        principalTable: "sbom_revisions",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            // Read once per SBOM revision, one organisation's rows, never rewritten (docs/68 §3a).
            migrationBuilder.Sql("""
                ALTER TABLE aftory.sbom_platform_components ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.sbom_platform_components
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                CREATE TRIGGER sbom_platform_components_append_only
                    BEFORE UPDATE OR DELETE ON aftory.sbom_platform_components
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER sbom_platform_components_no_truncate
                    BEFORE TRUNCATE ON aftory.sbom_platform_components
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                ALTER TABLE aftory.sbom_platform_reads ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.sbom_platform_reads
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                CREATE TRIGGER sbom_platform_reads_append_only
                    BEFORE UPDATE OR DELETE ON aftory.sbom_platform_reads
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER sbom_platform_reads_no_truncate
                    BEFORE TRUNCATE ON aftory.sbom_platform_reads
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "sbom_platform_components",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "sbom_platform_reads",
                schema: "aftory");
        }
    }
}
