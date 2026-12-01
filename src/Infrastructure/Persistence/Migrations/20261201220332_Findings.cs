// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Findings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "finding_imports",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    release_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_import_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    document_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    size = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    scanner_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    scanner_version = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    scanner_database = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    scanned_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    sbom_revision_id = table.Column<Guid>(type: "uuid", nullable: true),
                    counts = table.Column<string>(type: "jsonb", nullable: true),
                    errors = table.Column<string>(type: "jsonb", nullable: true),
                    job_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_finding_imports", x => x.id);
                    table.UniqueConstraint("AK_finding_imports_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "FK_finding_imports_jobs_job_id",
                        column: x => x.job_id,
                        principalSchema: "aftory",
                        principalTable: "jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_finding_imports_releases_tenant_id_release_id",
                        columns: x => new { x.tenant_id, x.release_id },
                        principalSchema: "aftory",
                        principalTable: "releases",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_finding_imports_sbom_revisions_tenant_id_sbom_revision_id",
                        columns: x => new { x.tenant_id, x.sbom_revision_id },
                        principalSchema: "aftory",
                        principalTable: "sbom_revisions",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vulnerabilities",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    identifier = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    @namespace = table.Column<string>(name: "namespace", type: "character varying(50)", maxLength: 50, nullable: false),
                    first_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_vulnerabilities", x => x.id);
                    table.UniqueConstraint("AK_vulnerabilities_tenant_id_id", x => new { x.tenant_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "findings",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    release_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vulnerability_id = table.Column<Guid>(type: "uuid", nullable: false),
                    scanner = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    component_key = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    component_name = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    component_version = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    component_purl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    severity_rank = table.Column<short>(type: "smallint", nullable: false),
                    aliases = table.Column<List<string>>(type: "text[]", nullable: false),
                    advisory_url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    source_finding_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    first_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    first_import_id = table.Column<Guid>(type: "uuid", nullable: false),
                    last_import_id = table.Column<Guid>(type: "uuid", nullable: false),
                    not_reported_since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    not_reported_import_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_findings", x => x.id);
                    table.UniqueConstraint("AK_findings_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_findings_severity", "severity_rank BETWEEN 1 AND 6");
                    table.ForeignKey(
                        name: "FK_findings_finding_imports_tenant_id_first_import_id",
                        columns: x => new { x.tenant_id, x.first_import_id },
                        principalSchema: "aftory",
                        principalTable: "finding_imports",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_findings_finding_imports_tenant_id_last_import_id",
                        columns: x => new { x.tenant_id, x.last_import_id },
                        principalSchema: "aftory",
                        principalTable: "finding_imports",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_findings_finding_imports_tenant_id_not_reported_import_id",
                        columns: x => new { x.tenant_id, x.not_reported_import_id },
                        principalSchema: "aftory",
                        principalTable: "finding_imports",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_findings_releases_tenant_id_release_id",
                        columns: x => new { x.tenant_id, x.release_id },
                        principalSchema: "aftory",
                        principalTable: "releases",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_findings_vulnerabilities_tenant_id_vulnerability_id",
                        columns: x => new { x.tenant_id, x.vulnerability_id },
                        principalSchema: "aftory",
                        principalTable: "vulnerabilities",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "finding_observations",
                schema: "aftory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    finding_id = table.Column<Guid>(type: "uuid", nullable: false),
                    import_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    severity_rank = table.Column<short>(type: "smallint", nullable: false),
                    scanned_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_finding_observations", x => new { x.tenant_id, x.finding_id, x.import_id });
                    table.ForeignKey(
                        name: "FK_finding_observations_finding_imports_tenant_id_import_id",
                        columns: x => new { x.tenant_id, x.import_id },
                        principalSchema: "aftory",
                        principalTable: "finding_imports",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_finding_observations_findings_tenant_id_finding_id",
                        columns: x => new { x.tenant_id, x.finding_id },
                        principalSchema: "aftory",
                        principalTable: "findings",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_finding_imports_job_id",
                schema: "aftory",
                table: "finding_imports",
                column: "job_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_finding_imports_tenant_id_release_id_created_at",
                schema: "aftory",
                table: "finding_imports",
                columns: new[] { "tenant_id", "release_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_finding_imports_tenant_id_release_id_source_import_id",
                schema: "aftory",
                table: "finding_imports",
                columns: new[] { "tenant_id", "release_id", "source_import_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_finding_imports_tenant_id_sbom_revision_id",
                schema: "aftory",
                table: "finding_imports",
                columns: new[] { "tenant_id", "sbom_revision_id" });

            migrationBuilder.CreateIndex(
                name: "IX_finding_observations_tenant_id_import_id",
                schema: "aftory",
                table: "finding_observations",
                columns: new[] { "tenant_id", "import_id" });

            migrationBuilder.CreateIndex(
                name: "IX_findings_tenant_id_first_import_id",
                schema: "aftory",
                table: "findings",
                columns: new[] { "tenant_id", "first_import_id" });

            migrationBuilder.CreateIndex(
                name: "IX_findings_tenant_id_last_import_id",
                schema: "aftory",
                table: "findings",
                columns: new[] { "tenant_id", "last_import_id" });

            migrationBuilder.CreateIndex(
                name: "IX_findings_tenant_id_not_reported_import_id",
                schema: "aftory",
                table: "findings",
                columns: new[] { "tenant_id", "not_reported_import_id" });

            migrationBuilder.CreateIndex(
                name: "IX_findings_tenant_id_release_id_severity_rank",
                schema: "aftory",
                table: "findings",
                columns: new[] { "tenant_id", "release_id", "severity_rank" });

            migrationBuilder.CreateIndex(
                name: "IX_findings_tenant_id_release_id_vulnerability_id_scanner_comp~",
                schema: "aftory",
                table: "findings",
                columns: new[] { "tenant_id", "release_id", "vulnerability_id", "scanner", "component_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_findings_tenant_id_vulnerability_id",
                schema: "aftory",
                table: "findings",
                columns: new[] { "tenant_id", "vulnerability_id" });

            migrationBuilder.CreateIndex(
                name: "IX_vulnerabilities_tenant_id_identifier",
                schema: "aftory",
                table: "vulnerabilities",
                columns: new[] { "tenant_id", "identifier" },
                unique: true);

            // Observations and vulnerability identities are evidence (FR-030, ADR-005); a finding keeps
            // its identity and is never deleted, only its latest reported values change.
            migrationBuilder.Sql("""
                CREATE TRIGGER vulnerabilities_immutable
                    BEFORE UPDATE OR DELETE ON aftory.vulnerabilities
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER vulnerabilities_no_truncate
                    BEFORE TRUNCATE ON aftory.vulnerabilities
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER finding_observations_immutable
                    BEFORE UPDATE OR DELETE ON aftory.finding_observations
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER finding_observations_no_truncate
                    BEFORE TRUNCATE ON aftory.finding_observations
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER findings_no_delete
                    BEFORE DELETE OR TRUNCATE ON aftory.findings
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER findings_identity
                    BEFORE UPDATE ON aftory.findings
                    FOR EACH ROW EXECUTE FUNCTION aftory.guard_identity_columns('id', 'tenant_id', 'release_id', 'vulnerability_id', 'scanner', 'component_key', 'component_name', 'component_version', 'component_purl');
                CREATE TRIGGER finding_imports_no_delete
                    BEFORE DELETE OR TRUNCATE ON aftory.finding_imports
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS finding_imports_no_delete ON aftory.finding_imports;
                DROP TRIGGER IF EXISTS findings_identity ON aftory.findings;
                DROP TRIGGER IF EXISTS findings_no_delete ON aftory.findings;
                DROP TRIGGER IF EXISTS finding_observations_no_truncate ON aftory.finding_observations;
                DROP TRIGGER IF EXISTS finding_observations_immutable ON aftory.finding_observations;
                DROP TRIGGER IF EXISTS vulnerabilities_no_truncate ON aftory.vulnerabilities;
                DROP TRIGGER IF EXISTS vulnerabilities_immutable ON aftory.vulnerabilities;
                """);

            migrationBuilder.DropTable(
                name: "finding_observations",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "findings",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "finding_imports",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "vulnerabilities",
                schema: "aftory");
        }
    }
}
