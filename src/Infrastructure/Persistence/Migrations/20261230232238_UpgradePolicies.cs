// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <summary>What releases need, which transitions are allowed, which installation uses which, and customer plans (docs/115).</summary>
    public partial class UpgradePolicies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "installation_links",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    installation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    uses_installation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    removed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    removed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    product_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_installation_links", x => x.id);
                    table.CheckConstraint("ck_installation_links_other", "installation_id <> uses_installation_id");
                    table.ForeignKey(
                        name: "FK_installation_links_installations_tenant_id_installation_id",
                        columns: x => new { x.tenant_id, x.installation_id },
                        principalSchema: "aftory",
                        principalTable: "installations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_links_installations_tenant_id_uses_installatio~",
                        columns: x => new { x.tenant_id, x.uses_installation_id },
                        principalSchema: "aftory",
                        principalTable: "installations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "upgrade_plans",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    target_release_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document = table.Column<string>(type: "text", nullable: false),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    input_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    installations = table.Column<int>(type: "integer", nullable: false),
                    related_products = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    outside_access = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_upgrade_plans", x => x.id);
                    table.ForeignKey(
                        name: "FK_upgrade_plans_customers_tenant_id_customer_id",
                        columns: x => new { x.tenant_id, x.customer_id },
                        principalSchema: "aftory",
                        principalTable: "customers",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_upgrade_plans_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalSchema: "aftory",
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_upgrade_plans_releases_tenant_id_target_release_id",
                        columns: x => new { x.tenant_id, x.target_release_id },
                        principalSchema: "aftory",
                        principalTable: "releases",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "upgrade_policies",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    releases = table.Column<string>(type: "jsonb", nullable: false),
                    transitions = table.Column<string>(type: "jsonb", nullable: false),
                    note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_upgrade_policies", x => x.id);
                    table.CheckConstraint("ck_upgrade_policies_revision", "revision >= 1");
                    table.ForeignKey(
                        name: "FK_upgrade_policies_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalSchema: "aftory",
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_installation_links_tenant_id_uses_installation_id",
                schema: "aftory",
                table: "installation_links",
                columns: new[] { "tenant_id", "uses_installation_id" });

            migrationBuilder.CreateIndex(
                name: "ux_installation_links_active",
                schema: "aftory",
                table: "installation_links",
                columns: new[] { "tenant_id", "installation_id", "uses_installation_id" },
                unique: true,
                filter: "removed_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_upgrade_plans_tenant_id_customer_id_created_at",
                schema: "aftory",
                table: "upgrade_plans",
                columns: new[] { "tenant_id", "customer_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_upgrade_plans_tenant_id_product_id",
                schema: "aftory",
                table: "upgrade_plans",
                columns: new[] { "tenant_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "IX_upgrade_plans_tenant_id_target_release_id",
                schema: "aftory",
                table: "upgrade_plans",
                columns: new[] { "tenant_id", "target_release_id" });

            migrationBuilder.CreateIndex(
                name: "IX_upgrade_policies_tenant_id_product_id_revision",
                schema: "aftory",
                table: "upgrade_policies",
                columns: new[] { "tenant_id", "product_id", "revision" },
                unique: true);

            migrationBuilder.Sql(ScopedTableSql.Protect("upgrade_policies"));
            migrationBuilder.Sql(ScopedTableSql.AppendOnly("upgrade_policies"));
            migrationBuilder.Sql(ScopedTableSql.Protect("upgrade_plans"));
            migrationBuilder.Sql(ScopedTableSql.AppendOnly("upgrade_plans"));
            migrationBuilder.Sql(ScopedTableSql.ProtectInherited("installation_links", "installations", "installation_id"));
            migrationBuilder.Sql(ScopedTableSql.FixedColumns("installation_links", "id", "tenant_id", "installation_id", "uses_installation_id", "created_at", "created_by"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "installation_links",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "upgrade_plans",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "upgrade_policies",
                schema: "aftory");

            migrationBuilder.Sql(ScopedTableSql.DropInherited("installation_links"));
        }
    }
}
