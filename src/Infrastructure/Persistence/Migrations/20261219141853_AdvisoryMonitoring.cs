// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AdvisoryMonitoring : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "advisories",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    identifier = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    aliases = table.Column<List<string>>(type: "text[]", nullable: false),
                    summary = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    severity = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    cvss_vector = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    cvss_score = table.Column<double>(type: "double precision", nullable: true),
                    url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    withdrawn_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    document_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    source_id = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_advisories", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "advisory_correlation_states",
                schema: "aftory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    advisory_watermark = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    sbom_watermark = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_run_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_full_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    full_requested = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_advisory_correlation_states", x => x.tenant_id);
                });

            migrationBuilder.CreateTable(
                name: "advisory_sources",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ecosystem = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    checkpoint = table.Column<string>(type: "jsonb", nullable: true),
                    last_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_success_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    consecutive_failures = table.Column<int>(type: "integer", nullable: false),
                    last_error = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    newest_modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    records = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_advisory_sources", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "advisory_matches",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    release_id = table.Column<Guid>(type: "uuid", nullable: false),
                    advisory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    component_key = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    component_name = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    component_version = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ecosystem = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    reason = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    advisory_revision = table.Column<int>(type: "integer", nullable: false),
                    sbom_revision_id = table.Column<Guid>(type: "uuid", nullable: false),
                    first_matched_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    evaluated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reviewed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    reviewed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    review_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_advisory_matches", x => x.id);
                    table.UniqueConstraint("AK_advisory_matches_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "FK_advisory_matches_advisories_advisory_id",
                        column: x => x.advisory_id,
                        principalSchema: "aftory",
                        principalTable: "advisories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_advisory_matches_releases_tenant_id_release_id",
                        columns: x => new { x.tenant_id, x.release_id },
                        principalSchema: "aftory",
                        principalTable: "releases",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "advisory_packages",
                schema: "aftory",
                columns: table => new
                {
                    advisory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ordinal = table.Column<int>(type: "integer", nullable: false),
                    ecosystem = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    name = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    display_name = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    ranges = table.Column<string>(type: "jsonb", nullable: false),
                    versions = table.Column<List<string>>(type: "text[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_advisory_packages", x => new { x.advisory_id, x.ordinal });
                    table.ForeignKey(
                        name: "FK_advisory_packages_advisories_advisory_id",
                        column: x => x.advisory_id,
                        principalSchema: "aftory",
                        principalTable: "advisories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "advisory_revisions",
                schema: "aftory",
                columns: table => new
                {
                    advisory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    withdrawn_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    document_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    document = table.Column<string>(type: "text", nullable: false),
                    source_id = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    fetched_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_advisory_revisions", x => new { x.advisory_id, x.revision });
                    table.ForeignKey(
                        name: "FK_advisory_revisions_advisories_advisory_id",
                        column: x => x.advisory_id,
                        principalSchema: "aftory",
                        principalTable: "advisories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "advisory_sync_runs",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    listed = table.Column<int>(type: "integer", nullable: false),
                    @new = table.Column<int>(name: "new", type: "integer", nullable: false),
                    revised = table.Column<int>(type: "integer", nullable: false),
                    unchanged = table.Column<int>(type: "integer", nullable: false),
                    withdrawn = table.Column<int>(type: "integer", nullable: false),
                    rejected = table.Column<int>(type: "integer", nullable: false),
                    checkpoint_before = table.Column<string>(type: "jsonb", nullable: true),
                    checkpoint_after = table.Column<string>(type: "jsonb", nullable: true),
                    error = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_advisory_sync_runs", x => x.id);
                    table.ForeignKey(
                        name: "FK_advisory_sync_runs_advisory_sources_source_id",
                        column: x => x.source_id,
                        principalSchema: "aftory",
                        principalTable: "advisory_sources",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "advisory_match_events",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    match_id = table.Column<Guid>(type: "uuid", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    state = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    reason = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    advisory_revision = table.Column<int>(type: "integer", nullable: false),
                    sbom_revision_id = table.Column<Guid>(type: "uuid", nullable: false),
                    actor = table.Column<Guid>(type: "uuid", nullable: true),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_advisory_match_events", x => x.id);
                    table.ForeignKey(
                        name: "FK_advisory_match_events_advisory_matches_tenant_id_match_id",
                        columns: x => new { x.tenant_id, x.match_id },
                        principalSchema: "aftory",
                        principalTable: "advisory_matches",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_advisories_identifier",
                schema: "aftory",
                table: "advisories",
                column: "identifier",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_advisories_updated_at",
                schema: "aftory",
                table: "advisories",
                column: "updated_at");

            migrationBuilder.CreateIndex(
                name: "IX_advisory_match_events_tenant_id_match_id_at",
                schema: "aftory",
                table: "advisory_match_events",
                columns: new[] { "tenant_id", "match_id", "at" });

            migrationBuilder.CreateIndex(
                name: "IX_advisory_matches_advisory_id",
                schema: "aftory",
                table: "advisory_matches",
                column: "advisory_id");

            migrationBuilder.CreateIndex(
                name: "IX_advisory_matches_tenant_id_advisory_id",
                schema: "aftory",
                table: "advisory_matches",
                columns: new[] { "tenant_id", "advisory_id" });

            migrationBuilder.CreateIndex(
                name: "IX_advisory_matches_tenant_id_release_id_advisory_id_component~",
                schema: "aftory",
                table: "advisory_matches",
                columns: new[] { "tenant_id", "release_id", "advisory_id", "component_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_advisory_matches_tenant_id_state_changed_at",
                schema: "aftory",
                table: "advisory_matches",
                columns: new[] { "tenant_id", "state", "changed_at" });

            migrationBuilder.CreateIndex(
                name: "IX_advisory_packages_ecosystem_name",
                schema: "aftory",
                table: "advisory_packages",
                columns: new[] { "ecosystem", "name" });

            migrationBuilder.CreateIndex(
                name: "IX_advisory_sync_runs_source_id_started_at",
                schema: "aftory",
                table: "advisory_sync_runs",
                columns: new[] { "source_id", "started_at" });

            // PSCP-090 (docs/68 §5). The advisory cache holds public records only and has no tenant_id; matches, their
            // history and the correlation state belong to one organisation each. Received revisions and match events are
            // history: never rewritten. Matches change state but are never deleted (a resolved match stays with its reason).
            migrationBuilder.Sql("""
                ALTER TABLE aftory.advisory_matches ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.advisory_matches
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                ALTER TABLE aftory.advisory_match_events ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.advisory_match_events
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                ALTER TABLE aftory.advisory_correlation_states ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.advisory_correlation_states
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                CREATE TRIGGER advisory_revisions_append_only
                    BEFORE UPDATE OR DELETE ON aftory.advisory_revisions
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER advisory_revisions_no_truncate
                    BEFORE TRUNCATE ON aftory.advisory_revisions
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER advisory_match_events_append_only
                    BEFORE UPDATE OR DELETE ON aftory.advisory_match_events
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER advisory_match_events_no_truncate
                    BEFORE TRUNCATE ON aftory.advisory_match_events
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER advisory_matches_no_delete
                    BEFORE DELETE ON aftory.advisory_matches
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER advisory_matches_no_truncate
                    BEFORE TRUNCATE ON aftory.advisory_matches
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS advisory_matches_no_truncate ON aftory.advisory_matches;
                DROP TRIGGER IF EXISTS advisory_matches_no_delete ON aftory.advisory_matches;
                DROP TRIGGER IF EXISTS advisory_match_events_no_truncate ON aftory.advisory_match_events;
                DROP TRIGGER IF EXISTS advisory_match_events_append_only ON aftory.advisory_match_events;
                DROP TRIGGER IF EXISTS advisory_revisions_no_truncate ON aftory.advisory_revisions;
                DROP TRIGGER IF EXISTS advisory_revisions_append_only ON aftory.advisory_revisions;
                """);

            migrationBuilder.DropTable(
                name: "advisory_correlation_states",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "advisory_match_events",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "advisory_packages",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "advisory_revisions",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "advisory_sync_runs",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "advisory_matches",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "advisory_sources",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "advisories",
                schema: "aftory");
        }
    }
}
