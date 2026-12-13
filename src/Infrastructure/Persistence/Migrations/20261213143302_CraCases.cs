// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CraCases : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "cra_cases",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vulnerability_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: true),
                    aware_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    awareness_source = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    awareness_note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    opened_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_cra_cases", x => x.id);
                    table.UniqueConstraint("AK_cra_cases_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "FK_cra_cases_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalSchema: "aftory",
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_cra_cases_vulnerabilities_tenant_id_vulnerability_id",
                        columns: x => new { x.tenant_id, x.vulnerability_id },
                        principalSchema: "aftory",
                        principalTable: "vulnerabilities",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cra_steps",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    member_states = table.Column<string[]>(type: "text[]", nullable: false),
                    release_id = table.Column<Guid>(type: "uuid", nullable: true),
                    closure = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_cra_steps", x => x.id);
                    table.ForeignKey(
                        name: "FK_cra_steps_cra_cases_tenant_id_case_id",
                        columns: x => new { x.tenant_id, x.case_id },
                        principalSchema: "aftory",
                        principalTable: "cra_cases",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_cra_steps_releases_tenant_id_release_id",
                        columns: x => new { x.tenant_id, x.release_id },
                        principalSchema: "aftory",
                        principalTable: "releases",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_cra_cases_tenant_id_product_id",
                schema: "aftory",
                table: "cra_cases",
                columns: new[] { "tenant_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "IX_cra_cases_tenant_id_vulnerability_id",
                schema: "aftory",
                table: "cra_cases",
                columns: new[] { "tenant_id", "vulnerability_id" });

            migrationBuilder.CreateIndex(
                name: "IX_cra_steps_tenant_id_case_id_recorded_at",
                schema: "aftory",
                table: "cra_steps",
                columns: new[] { "tenant_id", "case_id", "recorded_at" });

            migrationBuilder.CreateIndex(
                name: "IX_cra_steps_tenant_id_release_id",
                schema: "aftory",
                table: "cra_steps",
                columns: new[] { "tenant_id", "release_id" });

            // A CRA case and its steps are a trail of what was known and done when (docs/54, docs/47 §5).
            migrationBuilder.Sql("""
                ALTER TABLE aftory.cra_cases ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.cra_cases
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                CREATE TRIGGER cra_cases_immutable
                    BEFORE UPDATE OR DELETE ON aftory.cra_cases
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER cra_cases_no_truncate
                    BEFORE TRUNCATE ON aftory.cra_cases
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                ALTER TABLE aftory.cra_steps ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.cra_steps
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                CREATE TRIGGER cra_steps_immutable
                    BEFORE UPDATE OR DELETE ON aftory.cra_steps
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER cra_steps_no_truncate
                    BEFORE TRUNCATE ON aftory.cra_steps
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS cra_cases_no_truncate ON aftory.cra_cases;
                DROP TRIGGER IF EXISTS cra_cases_immutable ON aftory.cra_cases;
                DROP TRIGGER IF EXISTS cra_steps_no_truncate ON aftory.cra_steps;
                DROP TRIGGER IF EXISTS cra_steps_immutable ON aftory.cra_steps;
                """);

            migrationBuilder.DropTable(
                name: "cra_steps",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "cra_cases",
                schema: "aftory");
        }
    }
}
