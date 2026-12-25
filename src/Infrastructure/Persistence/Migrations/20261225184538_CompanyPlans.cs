// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CompanyPlans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "company_plans",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    budget_minutes = table.Column<int>(type: "integer", nullable: false),
                    allow_customer_contact = table.Column<bool>(type: "boolean", nullable: false),
                    allow_offline_reports = table.Column<bool>(type: "boolean", nullable: false),
                    algorithm = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    expected_minutes = table.Column<int>(type: "integer", nullable: false),
                    covered_gaps = table.Column<int>(type: "integer", nullable: false),
                    total_gaps = table.Column<int>(type: "integer", nullable: false),
                    input_digest = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    snapshot = table.Column<string>(type: "jsonb", nullable: false),
                    result = table.Column<string>(type: "jsonb", nullable: false),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_company_plans", x => x.id);
                    table.CheckConstraint("ck_company_plans_budget", "budget_minutes >= 0");
                    table.ForeignKey(
                        name: "FK_company_plans_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "aftory",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_company_plans_tenant_id_approved_at",
                schema: "aftory",
                table: "company_plans",
                columns: new[] { "tenant_id", "approved_at" });

            // A record of what a person approved and what the solver saw (docs/99): written once, never changed or removed.
            // Row-level security like every tenant table (PSCP-059, docs/17 §2).
            migrationBuilder.Sql("""
                CREATE TRIGGER company_plans_append_only
                    BEFORE UPDATE OR DELETE ON aftory.company_plans
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER company_plans_no_truncate
                    BEFORE TRUNCATE ON aftory.company_plans
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                ALTER TABLE aftory.company_plans ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.company_plans
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "company_plans",
                schema: "aftory");
        }
    }
}
