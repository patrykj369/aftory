// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Assessments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "assessments",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    release_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vulnerability_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    reason = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    evidence_refs = table.Column<List<string>>(type: "text[]", nullable: false),
                    sbom_revision_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    review_reason = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    review_required_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    superseded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assessments", x => x.id);
                    table.UniqueConstraint("AK_assessments_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_assessments_approval", "(status = 'draft' AND approved_at IS NULL) OR status = 'superseded' OR (status IN ('approved', 'review_required') AND approved_at IS NOT NULL)");
                    table.CheckConstraint("ck_assessments_revision", "revision >= 1");
                    table.ForeignKey(
                        name: "FK_assessments_releases_tenant_id_release_id",
                        columns: x => new { x.tenant_id, x.release_id },
                        principalSchema: "aftory",
                        principalTable: "releases",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_assessments_sbom_revisions_tenant_id_sbom_revision_id",
                        columns: x => new { x.tenant_id, x.sbom_revision_id },
                        principalSchema: "aftory",
                        principalTable: "sbom_revisions",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_assessments_vulnerabilities_tenant_id_vulnerability_id",
                        columns: x => new { x.tenant_id, x.vulnerability_id },
                        principalSchema: "aftory",
                        principalTable: "vulnerabilities",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_assessments_tenant_id_release_id_status",
                schema: "aftory",
                table: "assessments",
                columns: new[] { "tenant_id", "release_id", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_assessments_tenant_id_release_id_vulnerability_id_revision",
                schema: "aftory",
                table: "assessments",
                columns: new[] { "tenant_id", "release_id", "vulnerability_id", "revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_assessments_tenant_id_sbom_revision_id",
                schema: "aftory",
                table: "assessments",
                columns: new[] { "tenant_id", "sbom_revision_id" });

            migrationBuilder.CreateIndex(
                name: "IX_assessments_tenant_id_vulnerability_id",
                schema: "aftory",
                table: "assessments",
                columns: new[] { "tenant_id", "vulnerability_id" });

            migrationBuilder.CreateIndex(
                name: "ux_assessments_current",
                schema: "aftory",
                table: "assessments",
                columns: new[] { "tenant_id", "release_id", "vulnerability_id" },
                unique: true,
                filter: "status IN ('approved', 'review_required')");

            // A revision is a record of a decision (FR-032, ADR-005): what was decided, why and on which
            // SBOM never changes; only the status moves on. Nothing is deleted.
            migrationBuilder.Sql("""
                CREATE TRIGGER assessments_no_delete
                    BEFORE DELETE OR TRUNCATE ON aftory.assessments
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER assessments_identity
                    BEFORE UPDATE ON aftory.assessments
                    FOR EACH ROW EXECUTE FUNCTION aftory.guard_identity_columns('id', 'tenant_id', 'release_id', 'vulnerability_id', 'revision', 'outcome', 'reason', 'evidence_refs', 'sbom_revision_id', 'created_at', 'created_by');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS assessments_identity ON aftory.assessments;
                DROP TRIGGER IF EXISTS assessments_no_delete ON aftory.assessments;
                """);

            migrationBuilder.DropTable(
                name: "assessments",
                schema: "aftory");
        }
    }
}
