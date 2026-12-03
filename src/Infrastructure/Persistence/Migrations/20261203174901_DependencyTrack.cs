// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DependencyTrack : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "dependency_track_connections",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    base_url = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    api_key_protected = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    api_key_hint = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    sync_interval_minutes = table.Column<int>(type: "integer", nullable: false),
                    server_version = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    last_checked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_check_error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dependency_track_connections", x => x.id);
                    table.UniqueConstraint("AK_dependency_track_connections_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_dependency_track_connections_interval", "sync_interval_minutes BETWEEN 15 AND 10080");
                });

            migrationBuilder.CreateTable(
                name: "dependency_track_mappings",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    connection_id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_uuid = table.Column<Guid>(type: "uuid", nullable: false),
                    project_name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    project_version = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    release_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    proposed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    proposed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    retired_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    retired_by = table.Column<Guid>(type: "uuid", nullable: true),
                    retire_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    last_sync_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_success_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dependency_track_mappings", x => x.id);
                    table.UniqueConstraint("AK_dependency_track_mappings_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "FK_dependency_track_mappings_dependency_track_connections_tena~",
                        columns: x => new { x.tenant_id, x.connection_id },
                        principalSchema: "aftory",
                        principalTable: "dependency_track_connections",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_dependency_track_mappings_releases_tenant_id_release_id",
                        columns: x => new { x.tenant_id, x.release_id },
                        principalSchema: "aftory",
                        principalTable: "releases",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "dependency_track_syncs",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    mapping_id = table.Column<Guid>(type: "uuid", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    error = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    detail = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    findings = table.Column<int>(type: "integer", nullable: false),
                    suppressed = table.Column<int>(type: "integer", nullable: false),
                    skipped = table.Column<int>(type: "integer", nullable: false),
                    finding_import_id = table.Column<Guid>(type: "uuid", nullable: true),
                    server_version = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    analysed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dependency_track_syncs", x => x.id);
                    table.ForeignKey(
                        name: "FK_dependency_track_syncs_dependency_track_mappings_tenant_id_~",
                        columns: x => new { x.tenant_id, x.mapping_id },
                        principalSchema: "aftory",
                        principalTable: "dependency_track_mappings",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_dependency_track_syncs_finding_imports_tenant_id_finding_im~",
                        columns: x => new { x.tenant_id, x.finding_import_id },
                        principalSchema: "aftory",
                        principalTable: "finding_imports",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_dependency_track_connections_tenant_id",
                schema: "aftory",
                table: "dependency_track_connections",
                column: "tenant_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_dependency_track_mappings_tenant_id_connection_id",
                schema: "aftory",
                table: "dependency_track_mappings",
                columns: new[] { "tenant_id", "connection_id" });

            migrationBuilder.CreateIndex(
                name: "IX_dependency_track_mappings_tenant_id_project_uuid",
                schema: "aftory",
                table: "dependency_track_mappings",
                columns: new[] { "tenant_id", "project_uuid" },
                unique: true,
                filter: "status <> 'retired'");

            migrationBuilder.CreateIndex(
                name: "IX_dependency_track_mappings_tenant_id_release_id",
                schema: "aftory",
                table: "dependency_track_mappings",
                columns: new[] { "tenant_id", "release_id" },
                unique: true,
                filter: "status <> 'retired'");

            migrationBuilder.CreateIndex(
                name: "IX_dependency_track_syncs_tenant_id_finding_import_id",
                schema: "aftory",
                table: "dependency_track_syncs",
                columns: new[] { "tenant_id", "finding_import_id" });

            migrationBuilder.CreateIndex(
                name: "IX_dependency_track_syncs_tenant_id_mapping_id_started_at",
                schema: "aftory",
                table: "dependency_track_syncs",
                columns: new[] { "tenant_id", "mapping_id", "started_at" });
            migrationBuilder.Sql("""
                CREATE TRIGGER dependency_track_syncs_immutable
                    BEFORE UPDATE OR DELETE ON aftory.dependency_track_syncs
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER dependency_track_syncs_no_truncate
                    BEFORE TRUNCATE ON aftory.dependency_track_syncs
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS dependency_track_syncs_no_truncate ON aftory.dependency_track_syncs;
                DROP TRIGGER IF EXISTS dependency_track_syncs_immutable ON aftory.dependency_track_syncs;
                """);
            migrationBuilder.DropTable(
                name: "dependency_track_syncs",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "dependency_track_mappings",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "dependency_track_connections",
                schema: "aftory");
        }
    }
}
