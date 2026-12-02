// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EvidenceSources : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "evidence_policies",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    runtime_validity_hours = table.Column<int>(type: "integer", nullable: false),
                    future_tolerance_seconds = table.Column<int>(type: "integer", nullable: false),
                    conflict_window_minutes = table.Column<int>(type: "integer", nullable: false),
                    runtime_methods = table.Column<List<string>>(type: "text[]", nullable: false),
                    note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_evidence_policies", x => x.id);
                    table.CheckConstraint("ck_evidence_policies_revision", "revision >= 1");
                    table.CheckConstraint("ck_evidence_policies_tolerance", "future_tolerance_seconds BETWEEN 0 AND 3600");
                    table.CheckConstraint("ck_evidence_policies_validity", "runtime_validity_hours BETWEEN 1 AND 720");
                    table.CheckConstraint("ck_evidence_policies_window", "conflict_window_minutes BETWEEN 1 AND 1440");
                });

            migrationBuilder.CreateTable(
                name: "sources",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    allowed_kinds = table.Column<List<string>>(type: "text[]", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    status_changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status_changed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    status_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    last_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    trust_revision = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sources", x => x.id);
                    table.UniqueConstraint("AK_sources_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_sources_kinds", "allowed_kinds <@ ARRAY['runtime','offline-runtime','pipeline','download','manual','change']::text[]");
                });

            migrationBuilder.CreateTable(
                name: "source_credentials",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    prefix = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    token_hash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revoked_by = table.Column<Guid>(type: "uuid", nullable: true),
                    last_used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_source_credentials", x => x.id);
                    table.ForeignKey(
                        name: "FK_source_credentials_sources_tenant_id_source_id",
                        columns: x => new { x.tenant_id, x.source_id },
                        principalSchema: "aftory",
                        principalTable: "sources",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "source_node_identities",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    external_ref = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    node_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    removed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    removed_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_source_node_identities", x => x.id);
                    table.ForeignKey(
                        name: "FK_source_node_identities_nodes_tenant_id_node_id",
                        columns: x => new { x.tenant_id, x.node_id },
                        principalSchema: "aftory",
                        principalTable: "nodes",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_source_node_identities_sources_tenant_id_source_id",
                        columns: x => new { x.tenant_id, x.source_id },
                        principalSchema: "aftory",
                        principalTable: "sources",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "source_scope",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    installation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    node_id = table.Column<Guid>(type: "uuid", nullable: true),
                    added_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    added_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_source_scope", x => x.id);
                    table.ForeignKey(
                        name: "FK_source_scope_installations_tenant_id_installation_id",
                        columns: x => new { x.tenant_id, x.installation_id },
                        principalSchema: "aftory",
                        principalTable: "installations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_source_scope_nodes_tenant_id_node_id",
                        columns: x => new { x.tenant_id, x.node_id },
                        principalSchema: "aftory",
                        principalTable: "nodes",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_source_scope_sources_tenant_id_source_id",
                        columns: x => new { x.tenant_id, x.source_id },
                        principalSchema: "aftory",
                        principalTable: "sources",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_evidence_policies_tenant_id_revision",
                schema: "aftory",
                table: "evidence_policies",
                columns: new[] { "tenant_id", "revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_source_credentials_tenant_id_source_id",
                schema: "aftory",
                table: "source_credentials",
                columns: new[] { "tenant_id", "source_id" });

            migrationBuilder.CreateIndex(
                name: "IX_source_credentials_token_hash",
                schema: "aftory",
                table: "source_credentials",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_source_node_identities_tenant_id_node_id",
                schema: "aftory",
                table: "source_node_identities",
                columns: new[] { "tenant_id", "node_id" });

            migrationBuilder.CreateIndex(
                name: "IX_source_node_identities_tenant_id_source_id_external_ref",
                schema: "aftory",
                table: "source_node_identities",
                columns: new[] { "tenant_id", "source_id", "external_ref" },
                unique: true,
                filter: "removed_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_source_scope_tenant_id_installation_id",
                schema: "aftory",
                table: "source_scope",
                columns: new[] { "tenant_id", "installation_id" });

            migrationBuilder.CreateIndex(
                name: "IX_source_scope_tenant_id_node_id",
                schema: "aftory",
                table: "source_scope",
                columns: new[] { "tenant_id", "node_id" });

            migrationBuilder.CreateIndex(
                name: "IX_source_scope_tenant_id_source_id_installation_id_node_id",
                schema: "aftory",
                table: "source_scope",
                columns: new[] { "tenant_id", "source_id", "installation_id", "node_id" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "IX_sources_tenant_id_name",
                schema: "aftory",
                table: "sources",
                columns: new[] { "tenant_id", "name" },
                unique: true,
                filter: "status <> 'revoked'");

            migrationBuilder.Sql("""
                CREATE TRIGGER sources_no_delete
                    BEFORE DELETE OR TRUNCATE ON aftory.sources
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER sources_identity
                    BEFORE UPDATE ON aftory.sources
                    FOR EACH ROW EXECUTE FUNCTION aftory.guard_identity_columns('id', 'tenant_id', 'created_at', 'created_by');
                CREATE TRIGGER source_credentials_no_delete
                    BEFORE DELETE OR TRUNCATE ON aftory.source_credentials
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER source_credentials_identity
                    BEFORE UPDATE ON aftory.source_credentials
                    FOR EACH ROW EXECUTE FUNCTION aftory.guard_identity_columns('id', 'tenant_id', 'source_id', 'prefix', 'token_hash', 'created_at', 'created_by');
                CREATE TRIGGER source_node_identities_no_delete
                    BEFORE DELETE OR TRUNCATE ON aftory.source_node_identities
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER source_node_identities_identity
                    BEFORE UPDATE ON aftory.source_node_identities
                    FOR EACH ROW EXECUTE FUNCTION aftory.guard_identity_columns('id', 'tenant_id', 'source_id', 'external_ref', 'node_id', 'created_at', 'created_by');
                CREATE TRIGGER evidence_policies_immutable
                    BEFORE UPDATE OR DELETE ON aftory.evidence_policies
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER evidence_policies_no_truncate
                    BEFORE TRUNCATE ON aftory.evidence_policies
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS evidence_policies_no_truncate ON aftory.evidence_policies;
                DROP TRIGGER IF EXISTS evidence_policies_immutable ON aftory.evidence_policies;
                DROP TRIGGER IF EXISTS source_node_identities_identity ON aftory.source_node_identities;
                DROP TRIGGER IF EXISTS source_node_identities_no_delete ON aftory.source_node_identities;
                DROP TRIGGER IF EXISTS source_credentials_identity ON aftory.source_credentials;
                DROP TRIGGER IF EXISTS source_credentials_no_delete ON aftory.source_credentials;
                DROP TRIGGER IF EXISTS sources_identity ON aftory.sources;
                DROP TRIGGER IF EXISTS sources_no_delete ON aftory.sources;
                """);

            migrationBuilder.DropTable(
                name: "evidence_policies",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "source_credentials",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "source_node_identities",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "source_scope",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "sources",
                schema: "aftory");
        }
    }
}
