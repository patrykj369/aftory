// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// PSCP-176 (docs/114, ADR-047): known issues of a product, what they say in revisions, which releases have the fault,
    /// and links to other systems. Separate from vulnerabilities on purpose. What a revision or an assessment says never
    /// changes; only its status moves on.
    /// </summary>
    public partial class KnownIssues : Migration
    {
        private static readonly string[] Children = ["known_issue_revisions", "known_issue_assessments", "known_issue_references"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "known_issues",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    external_id = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    approved_revision = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    withdrawn_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    withdrawn_by = table.Column<Guid>(type: "uuid", nullable: true),
                    withdrawn_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_known_issues", x => x.id);
                    table.UniqueConstraint("AK_known_issues_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_known_issues_revision", "revision >= 1 AND (approved_revision IS NULL OR approved_revision BETWEEN 1 AND revision)");
                    table.CheckConstraint("ck_known_issues_status", "(status = 'draft' AND approved_revision IS NULL) OR (status = 'approved' AND approved_revision IS NOT NULL) OR (status = 'withdrawn' AND withdrawn_at IS NOT NULL AND withdrawn_reason IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_known_issues_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalSchema: "aftory",
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "known_issue_assessments",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    issue_id = table.Column<Guid>(type: "uuid", nullable: false),
                    release_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    review_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    review_required_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    review_required_by = table.Column<Guid>(type: "uuid", nullable: true),
                    superseded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    product_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_known_issue_assessments", x => x.id);
                    table.CheckConstraint("ck_known_issue_assessments_approval", "(status = 'draft' AND approved_at IS NULL) OR status = 'superseded' OR (status IN ('approved', 'review_required') AND approved_at IS NOT NULL)");
                    table.CheckConstraint("ck_known_issue_assessments_revision", "revision >= 1");
                    table.ForeignKey(
                        name: "FK_known_issue_assessments_known_issues_tenant_id_issue_id",
                        columns: x => new { x.tenant_id, x.issue_id },
                        principalSchema: "aftory",
                        principalTable: "known_issues",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_known_issue_assessments_releases_tenant_id_release_id",
                        columns: x => new { x.tenant_id, x.release_id },
                        principalSchema: "aftory",
                        principalTable: "releases",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "known_issue_references",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    issue_id = table.Column<Guid>(type: "uuid", nullable: false),
                    system = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    url = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    removed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    removed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    product_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_known_issue_references", x => x.id);
                    table.CheckConstraint("ck_known_issue_references_url", "url LIKE 'https://%'");
                    table.ForeignKey(
                        name: "FK_known_issue_references_known_issues_tenant_id_issue_id",
                        columns: x => new { x.tenant_id, x.issue_id },
                        principalSchema: "aftory",
                        principalTable: "known_issues",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "known_issue_revisions",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    issue_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    category = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    severity = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    symptoms = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    business_impact = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    workaround = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    workaround_text = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    component_purls = table.Column<List<string>>(type: "text[]", nullable: false),
                    related_issue_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    condition_note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    product_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_known_issue_revisions", x => x.id);
                    table.CheckConstraint("ck_known_issue_revisions_number", "number >= 1");
                    table.CheckConstraint("ck_known_issue_revisions_workaround", "workaround <> 'available' OR workaround_text IS NOT NULL");
                    table.ForeignKey(
                        name: "FK_known_issue_revisions_known_issues_tenant_id_issue_id",
                        columns: x => new { x.tenant_id, x.issue_id },
                        principalSchema: "aftory",
                        principalTable: "known_issues",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_known_issue_assessments_tenant_id_issue_id_release_id_revis~",
                schema: "aftory",
                table: "known_issue_assessments",
                columns: new[] { "tenant_id", "issue_id", "release_id", "revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_known_issue_assessments_tenant_id_release_id_status",
                schema: "aftory",
                table: "known_issue_assessments",
                columns: new[] { "tenant_id", "release_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ux_known_issue_assessments_current",
                schema: "aftory",
                table: "known_issue_assessments",
                columns: new[] { "tenant_id", "issue_id", "release_id" },
                unique: true,
                filter: "status IN ('approved', 'review_required')");

            migrationBuilder.CreateIndex(
                name: "IX_known_issue_references_tenant_id_issue_id",
                schema: "aftory",
                table: "known_issue_references",
                columns: new[] { "tenant_id", "issue_id" });

            migrationBuilder.CreateIndex(
                name: "IX_known_issue_revisions_tenant_id_issue_id_number",
                schema: "aftory",
                table: "known_issue_revisions",
                columns: new[] { "tenant_id", "issue_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_known_issues_tenant_id_updated_at",
                schema: "aftory",
                table: "known_issues",
                columns: new[] { "tenant_id", "updated_at" });

            migrationBuilder.CreateIndex(
                name: "ux_known_issues_external_id",
                schema: "aftory",
                table: "known_issues",
                columns: new[] { "tenant_id", "product_id", "external_id" },
                unique: true);

            migrationBuilder.Sql(ScopedTableSql.Protect("known_issues"));
            foreach (var table in Children)
            {
                migrationBuilder.Sql(ScopedTableSql.ProtectInherited(table, "known_issues", "issue_id"));
            }

            migrationBuilder.Sql(ScopedTableSql.FixedColumns("known_issues", "id", "tenant_id", "product_id", "external_id", "created_at", "created_by"));
            migrationBuilder.Sql(ScopedTableSql.FixedColumns("known_issue_revisions", "id", "tenant_id", "issue_id", "number", "category", "severity",
                "title", "symptoms", "business_impact", "workaround", "workaround_text", "component_purls", "related_issue_ids", "condition_note", "created_at", "created_by"));
            migrationBuilder.Sql(ScopedTableSql.FixedColumns("known_issue_assessments", "id", "tenant_id", "issue_id", "release_id", "revision", "outcome", "reason",
                "created_at", "created_by"));
            migrationBuilder.Sql(ScopedTableSql.FixedColumns("known_issue_references", "id", "tenant_id", "issue_id", "system", "key", "url", "created_at", "created_by"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "known_issue_assessments",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "known_issue_references",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "known_issue_revisions",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "known_issues",
                schema: "aftory");

            foreach (var table in Children)
            {
                migrationBuilder.Sql(ScopedTableSql.DropInherited(table));
            }
        }
    }
}
