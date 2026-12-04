// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReleaseLifecycle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "channel",
                schema: "aftory",
                table: "installations",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "release_lifecycle_policies",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    effective_from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    channels = table.Column<string>(type: "jsonb", nullable: false),
                    exceptions = table.Column<string>(type: "jsonb", nullable: false),
                    note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_release_lifecycle_policies", x => x.id);
                    table.CheckConstraint("ck_release_lifecycle_policies_effective", "effective_from >= created_at - interval '5 minutes'");
                    table.CheckConstraint("ck_release_lifecycle_policies_revision", "revision >= 1");
                    table.ForeignKey(
                        name: "FK_release_lifecycle_policies_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalSchema: "aftory",
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_release_lifecycle_policies_tenant_id_product_id_revision",
                schema: "aftory",
                table: "release_lifecycle_policies",
                columns: new[] { "tenant_id", "product_id", "revision" },
                unique: true);

            // Revisions are history: never changed, never deleted (FR-025 "zmiana polityki audytowana", docs/42).
            migrationBuilder.Sql("""
                CREATE TRIGGER release_lifecycle_policies_immutable
                    BEFORE UPDATE OR DELETE ON aftory.release_lifecycle_policies
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER release_lifecycle_policies_no_truncate
                    BEFORE TRUNCATE ON aftory.release_lifecycle_policies
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS release_lifecycle_policies_no_truncate ON aftory.release_lifecycle_policies;
                DROP TRIGGER IF EXISTS release_lifecycle_policies_immutable ON aftory.release_lifecycle_policies;
                """);

            migrationBuilder.DropTable(
                name: "release_lifecycle_policies",
                schema: "aftory");

            migrationBuilder.DropColumn(
                name: "channel",
                schema: "aftory",
                table: "installations");
        }
    }
}
