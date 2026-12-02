// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ActionCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "catalog_actions",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    owner_ref = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    resolutions = table.Column<List<string>>(type: "text[]", nullable: false),
                    cost_mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    expected_minutes = table.Column<int>(type: "integer", nullable: false),
                    wait_hours = table.Column<int>(type: "integer", nullable: true),
                    requires_customer_contact = table.Column<bool>(type: "boolean", nullable: false),
                    offline_report = table.Column<bool>(type: "boolean", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: true),
                    product_id = table.Column<Guid>(type: "uuid", nullable: true),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    environment = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_catalog_actions", x => x.id);
                    table.UniqueConstraint("AK_catalog_actions_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_catalog_actions_minutes", "expected_minutes >= 0 AND expected_minutes <= 100000");
                    table.CheckConstraint("ck_catalog_actions_wait", "wait_hours IS NULL OR wait_hours >= 0");
                    table.ForeignKey(
                        name: "FK_catalog_actions_customers_tenant_id_customer_id",
                        columns: x => new { x.tenant_id, x.customer_id },
                        principalSchema: "aftory",
                        principalTable: "customers",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_catalog_actions_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalSchema: "aftory",
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_catalog_actions_sources_tenant_id_source_id",
                        columns: x => new { x.tenant_id, x.source_id },
                        principalSchema: "aftory",
                        principalTable: "sources",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "catalog_action_revisions",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    action_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    changes = table.Column<string>(type: "jsonb", nullable: false),
                    expected_minutes = table.Column<int>(type: "integer", nullable: false),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: true),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_catalog_action_revisions", x => x.id);
                    table.ForeignKey(
                        name: "FK_catalog_action_revisions_catalog_actions_tenant_id_action_id",
                        columns: x => new { x.tenant_id, x.action_id },
                        principalSchema: "aftory",
                        principalTable: "catalog_actions",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "planning_constraints",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    installation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    action_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    valid_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    removed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    removed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    removal_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_planning_constraints", x => x.id);
                    table.CheckConstraint("ck_planning_constraints_target", "(customer_id IS NOT NULL OR installation_id IS NOT NULL) AND (kind <> 'action_unavailable' OR action_id IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_planning_constraints_catalog_actions_tenant_id_action_id",
                        columns: x => new { x.tenant_id, x.action_id },
                        principalSchema: "aftory",
                        principalTable: "catalog_actions",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_planning_constraints_customers_tenant_id_customer_id",
                        columns: x => new { x.tenant_id, x.customer_id },
                        principalSchema: "aftory",
                        principalTable: "customers",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_planning_constraints_installations_tenant_id_installation_id",
                        columns: x => new { x.tenant_id, x.installation_id },
                        principalSchema: "aftory",
                        principalTable: "installations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_catalog_action_revisions_tenant_id_action_id_revision",
                schema: "aftory",
                table: "catalog_action_revisions",
                columns: new[] { "tenant_id", "action_id", "revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_catalog_actions_tenant_id_customer_id",
                schema: "aftory",
                table: "catalog_actions",
                columns: new[] { "tenant_id", "customer_id" });

            migrationBuilder.CreateIndex(
                name: "IX_catalog_actions_tenant_id_name",
                schema: "aftory",
                table: "catalog_actions",
                columns: new[] { "tenant_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_catalog_actions_tenant_id_product_id",
                schema: "aftory",
                table: "catalog_actions",
                columns: new[] { "tenant_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "IX_catalog_actions_tenant_id_source_id",
                schema: "aftory",
                table: "catalog_actions",
                columns: new[] { "tenant_id", "source_id" });

            migrationBuilder.CreateIndex(
                name: "IX_planning_constraints_tenant_id_action_id",
                schema: "aftory",
                table: "planning_constraints",
                columns: new[] { "tenant_id", "action_id" });

            migrationBuilder.CreateIndex(
                name: "IX_planning_constraints_tenant_id_customer_id",
                schema: "aftory",
                table: "planning_constraints",
                columns: new[] { "tenant_id", "customer_id" });

            migrationBuilder.CreateIndex(
                name: "IX_planning_constraints_tenant_id_installation_id",
                schema: "aftory",
                table: "planning_constraints",
                columns: new[] { "tenant_id", "installation_id" });

            migrationBuilder.CreateIndex(
                name: "IX_planning_constraints_tenant_id_removed_at",
                schema: "aftory",
                table: "planning_constraints",
                columns: new[] { "tenant_id", "removed_at" });

            // Revisions are what a plan cites as the cost it used (FR-055); they are never rewritten.
            migrationBuilder.Sql("""
                CREATE TRIGGER catalog_action_revisions_immutable
                    BEFORE UPDATE OR DELETE ON aftory.catalog_action_revisions
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER catalog_action_revisions_no_truncate
                    BEFORE TRUNCATE ON aftory.catalog_action_revisions
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS catalog_action_revisions_no_truncate ON aftory.catalog_action_revisions;
                DROP TRIGGER IF EXISTS catalog_action_revisions_immutable ON aftory.catalog_action_revisions;
                """);

            migrationBuilder.DropTable(
                name: "catalog_action_revisions",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "planning_constraints",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "catalog_actions",
                schema: "aftory");
        }
    }
}
