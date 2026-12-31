// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <summary>Compared patch strategies, the decisions about them, and a target release per installation of a campaign (docs/116).</summary>
    public partial class PatchStrategies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "target_release_id",
                schema: "aftory",
                table: "campaign_installations",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "patch_comparisons",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vulnerability_id = table.Column<Guid>(type: "uuid", nullable: true),
                    known_issue_id = table.Column<Guid>(type: "uuid", nullable: true),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    request = table.Column<string>(type: "text", nullable: false),
                    document = table.Column<string>(type: "text", nullable: false),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    input_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    related_products = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    outside_access = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_patch_comparisons", x => x.id);
                    table.UniqueConstraint("AK_patch_comparisons_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_patch_comparisons_subject", "num_nonnulls(vulnerability_id, known_issue_id) = 1");
                    table.ForeignKey(
                        name: "FK_patch_comparisons_known_issues_tenant_id_known_issue_id",
                        columns: x => new { x.tenant_id, x.known_issue_id },
                        principalSchema: "aftory",
                        principalTable: "known_issues",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_patch_comparisons_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalSchema: "aftory",
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_patch_comparisons_vulnerabilities_tenant_id_vulnerability_id",
                        columns: x => new { x.tenant_id, x.vulnerability_id },
                        principalSchema: "aftory",
                        principalTable: "vulnerabilities",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "patch_decisions",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    comparison_id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    strategy_key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    was_recommended = table.Column<bool>(type: "boolean", nullable: false),
                    replaces_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_patch_decisions", x => x.id);
                    table.ForeignKey(
                        name: "FK_patch_decisions_campaigns_tenant_id_campaign_id",
                        columns: x => new { x.tenant_id, x.campaign_id },
                        principalSchema: "aftory",
                        principalTable: "campaigns",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_patch_decisions_patch_comparisons_tenant_id_comparison_id",
                        columns: x => new { x.tenant_id, x.comparison_id },
                        principalSchema: "aftory",
                        principalTable: "patch_comparisons",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_patch_decisions_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalSchema: "aftory",
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_campaign_installations_tenant_id_target_release_id",
                schema: "aftory",
                table: "campaign_installations",
                columns: new[] { "tenant_id", "target_release_id" });

            migrationBuilder.CreateIndex(
                name: "IX_patch_comparisons_tenant_id_known_issue_id",
                schema: "aftory",
                table: "patch_comparisons",
                columns: new[] { "tenant_id", "known_issue_id" });

            migrationBuilder.CreateIndex(
                name: "IX_patch_comparisons_tenant_id_product_id_created_at",
                schema: "aftory",
                table: "patch_comparisons",
                columns: new[] { "tenant_id", "product_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_patch_comparisons_tenant_id_vulnerability_id",
                schema: "aftory",
                table: "patch_comparisons",
                columns: new[] { "tenant_id", "vulnerability_id" });

            migrationBuilder.CreateIndex(
                name: "IX_patch_decisions_tenant_id_campaign_id_created_at",
                schema: "aftory",
                table: "patch_decisions",
                columns: new[] { "tenant_id", "campaign_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_patch_decisions_tenant_id_comparison_id",
                schema: "aftory",
                table: "patch_decisions",
                columns: new[] { "tenant_id", "comparison_id" });

            migrationBuilder.CreateIndex(
                name: "IX_patch_decisions_tenant_id_product_id",
                schema: "aftory",
                table: "patch_decisions",
                columns: new[] { "tenant_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "IX_patch_decisions_tenant_id_replaces_id",
                schema: "aftory",
                table: "patch_decisions",
                columns: new[] { "tenant_id", "replaces_id" },
                unique: true,
                filter: "replaces_id IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_campaign_installations_releases_tenant_id_target_release_id",
                schema: "aftory",
                table: "campaign_installations",
                columns: new[] { "tenant_id", "target_release_id" },
                principalSchema: "aftory",
                principalTable: "releases",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql(ScopedTableSql.Protect("patch_comparisons"));
            migrationBuilder.Sql(ScopedTableSql.AppendOnly("patch_comparisons"));
            migrationBuilder.Sql(ScopedTableSql.Protect("patch_decisions"));
            migrationBuilder.Sql(ScopedTableSql.AppendOnly("patch_decisions"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_campaign_installations_releases_tenant_id_target_release_id",
                schema: "aftory",
                table: "campaign_installations");

            migrationBuilder.DropTable(
                name: "patch_decisions",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "patch_comparisons",
                schema: "aftory");

            migrationBuilder.DropIndex(
                name: "IX_campaign_installations_tenant_id_target_release_id",
                schema: "aftory",
                table: "campaign_installations");

            migrationBuilder.DropColumn(
                name: "target_release_id",
                schema: "aftory",
                table: "campaign_installations");
        }
    }
}
