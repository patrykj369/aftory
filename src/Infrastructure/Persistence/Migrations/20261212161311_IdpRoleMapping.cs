// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// PSCP-080 (docs/17 §2b): organisations may map IdP groups to roles. Mapping revisions are history (append-only,
    /// like lifecycle policies) and tenant data under row-level security; users keep the groups of their last sign-in;
    /// memberships record whether they came from an invitation or from the mapping. Existing memberships are invitations.
    /// </summary>
    public partial class IdpRoleMapping : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string[]>(
                name: "idp_groups",
                schema: "aftory",
                table: "users",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'::text[]");

            migrationBuilder.AddColumn<int>(
                name: "source",
                schema: "aftory",
                table: "memberships",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateTable(
                name: "idp_role_mappings",
                schema: "aftory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    issuer = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    rules = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_idp_role_mappings", x => new { x.tenant_id, x.revision });
                    table.CheckConstraint("ck_idp_role_mappings_revision", "revision >= 1");
                    table.ForeignKey(
                        name: "FK_idp_role_mappings_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "aftory",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_memberships_source",
                schema: "aftory",
                table: "memberships",
                sql: "source IN (1, 2)");

            migrationBuilder.CreateIndex(
                name: "IX_idp_role_mappings_issuer",
                schema: "aftory",
                table: "idp_role_mappings",
                column: "issuer");

            migrationBuilder.Sql("""
                ALTER TABLE aftory.idp_role_mappings ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.idp_role_mappings
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                CREATE TRIGGER idp_role_mappings_immutable
                    BEFORE UPDATE OR DELETE ON aftory.idp_role_mappings
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER idp_role_mappings_no_truncate
                    BEFORE TRUNCATE ON aftory.idp_role_mappings
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS idp_role_mappings_no_truncate ON aftory.idp_role_mappings;
                DROP TRIGGER IF EXISTS idp_role_mappings_immutable ON aftory.idp_role_mappings;
                """);

            migrationBuilder.DropTable(
                name: "idp_role_mappings",
                schema: "aftory");

            migrationBuilder.DropCheckConstraint(
                name: "ck_memberships_source",
                schema: "aftory",
                table: "memberships");

            migrationBuilder.DropColumn(
                name: "idp_groups",
                schema: "aftory",
                table: "users");

            migrationBuilder.DropColumn(
                name: "source",
                schema: "aftory",
                table: "memberships");
        }
    }
}
