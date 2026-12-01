// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SbomImport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "sbom_imports",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    release_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    size = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    errors = table.Column<string>(type: "jsonb", nullable: true),
                    revision_id = table.Column<Guid>(type: "uuid", nullable: true),
                    job_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sbom_imports", x => x.id);
                    table.ForeignKey(
                        name: "FK_sbom_imports_jobs_job_id",
                        column: x => x.job_id,
                        principalSchema: "aftory",
                        principalTable: "jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_sbom_imports_releases_tenant_id_release_id",
                        columns: x => new { x.tenant_id, x.release_id },
                        principalSchema: "aftory",
                        principalTable: "releases",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "sbom_revisions",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    release_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    document_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    format = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    spec_version = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    serial_number = table.Column<string>(type: "text", nullable: true),
                    bom_version = table.Column<int>(type: "integer", nullable: true),
                    subject_name = table.Column<string>(type: "text", nullable: true),
                    subject_version = table.Column<string>(type: "text", nullable: true),
                    generated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    component_count = table.Column<int>(type: "integer", nullable: false),
                    import_id = table.Column<Guid>(type: "uuid", nullable: false),
                    imported_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    imported_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sbom_revisions", x => x.id);
                    table.UniqueConstraint("AK_sbom_revisions_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_sbom_revisions_revision", "revision >= 1 AND component_count >= 0");
                    table.ForeignKey(
                        name: "FK_sbom_revisions_releases_tenant_id_release_id",
                        columns: x => new { x.tenant_id, x.release_id },
                        principalSchema: "aftory",
                        principalTable: "releases",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "sbom_components",
                schema: "aftory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ordinal = table.Column<int>(type: "integer", nullable: false),
                    bom_ref = table.Column<string>(type: "text", nullable: true),
                    type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    group = table.Column<string>(type: "text", nullable: true),
                    name = table.Column<string>(type: "text", nullable: false),
                    version = table.Column<string>(type: "text", nullable: true),
                    purl = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sbom_components", x => new { x.tenant_id, x.revision_id, x.ordinal });
                    table.ForeignKey(
                        name: "FK_sbom_components_sbom_revisions_tenant_id_revision_id",
                        columns: x => new { x.tenant_id, x.revision_id },
                        principalSchema: "aftory",
                        principalTable: "sbom_revisions",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_sbom_components_purl",
                schema: "aftory",
                table: "sbom_components",
                column: "purl")
                .Annotation("Npgsql:IndexMethod", "hash");

            migrationBuilder.CreateIndex(
                name: "IX_sbom_imports_job_id",
                schema: "aftory",
                table: "sbom_imports",
                column: "job_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_sbom_imports_tenant_id_release_id_created_at",
                schema: "aftory",
                table: "sbom_imports",
                columns: new[] { "tenant_id", "release_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_sbom_revisions_tenant_id_release_id_revision",
                schema: "aftory",
                table: "sbom_revisions",
                columns: new[] { "tenant_id", "release_id", "revision" },
                unique: true);

            // Accepted revisions and their component lists are evidence (FR-013, ADR-005): a
            // correction is a new revision, never an edit. Imports keep their status history in audit.
            migrationBuilder.Sql("""
                CREATE TRIGGER sbom_revisions_immutable
                    BEFORE UPDATE OR DELETE ON aftory.sbom_revisions
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER sbom_revisions_no_truncate
                    BEFORE TRUNCATE ON aftory.sbom_revisions
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER sbom_components_immutable
                    BEFORE UPDATE OR DELETE ON aftory.sbom_components
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER sbom_components_no_truncate
                    BEFORE TRUNCATE ON aftory.sbom_components
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER sbom_imports_no_delete
                    BEFORE DELETE OR TRUNCATE ON aftory.sbom_imports
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS sbom_imports_no_delete ON aftory.sbom_imports;
                DROP TRIGGER IF EXISTS sbom_components_no_truncate ON aftory.sbom_components;
                DROP TRIGGER IF EXISTS sbom_components_immutable ON aftory.sbom_components;
                DROP TRIGGER IF EXISTS sbom_revisions_no_truncate ON aftory.sbom_revisions;
                DROP TRIGGER IF EXISTS sbom_revisions_immutable ON aftory.sbom_revisions;
                """);

            migrationBuilder.DropTable(
                name: "sbom_components",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "sbom_imports",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "sbom_revisions",
                schema: "aftory");
        }
    }
}
