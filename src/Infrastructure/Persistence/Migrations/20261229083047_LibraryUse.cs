// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// PSCP-166 (docs/108): which files of its release a process had loaded, read from the observations, and the libraries a
    /// release manifest names for a file. Both tables are derived; what the observations already hold is copied once here.
    /// </summary>
    public partial class LibraryUse : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<List<string>>(
                name: "components",
                schema: "aftory",
                table: "release_artifacts",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.CreateTable(
                name: "loaded_files",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    node_id = table.Column<Guid>(type: "uuid", nullable: false),
                    release_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    offline_key_id = table.Column<Guid>(type: "uuid", nullable: true),
                    name = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                    seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    observation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_loaded_files", x => x.id);
                    table.ForeignKey(
                        name: "FK_loaded_files_nodes_tenant_id_node_id",
                        columns: x => new { x.tenant_id, x.node_id },
                        principalSchema: "aftory",
                        principalTable: "nodes",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_loaded_files_observations_tenant_id_observation_id",
                        columns: x => new { x.tenant_id, x.observation_id },
                        principalSchema: "aftory",
                        principalTable: "observations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_loaded_files_releases_tenant_id_release_id",
                        columns: x => new { x.tenant_id, x.release_id },
                        principalSchema: "aftory",
                        principalTable: "releases",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_loaded_files_sources_tenant_id_source_id",
                        columns: x => new { x.tenant_id, x.source_id },
                        principalSchema: "aftory",
                        principalTable: "sources",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "process_watches",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    node_id = table.Column<Guid>(type: "uuid", nullable: false),
                    release_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    offline_key_id = table.Column<Guid>(type: "uuid", nullable: true),
                    process_started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    watched_from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_look_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    looks = table.Column<int>(type: "integer", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_watches", x => x.id);
                    table.CheckConstraint("ck_process_watches_time", "watched_from <= last_look_at AND looks >= 1");
                    table.ForeignKey(
                        name: "FK_process_watches_nodes_tenant_id_node_id",
                        columns: x => new { x.tenant_id, x.node_id },
                        principalSchema: "aftory",
                        principalTable: "nodes",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_process_watches_releases_tenant_id_release_id",
                        columns: x => new { x.tenant_id, x.release_id },
                        principalSchema: "aftory",
                        principalTable: "releases",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_process_watches_sources_tenant_id_source_id",
                        columns: x => new { x.tenant_id, x.source_id },
                        principalSchema: "aftory",
                        principalTable: "sources",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_loaded_files_tenant_id_node_id_release_id_name_source_id_of~",
                schema: "aftory",
                table: "loaded_files",
                columns: new[] { "tenant_id", "node_id", "release_id", "name", "source_id", "offline_key_id" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "IX_loaded_files_tenant_id_observation_id",
                schema: "aftory",
                table: "loaded_files",
                columns: new[] { "tenant_id", "observation_id" });

            migrationBuilder.CreateIndex(
                name: "IX_loaded_files_tenant_id_release_id",
                schema: "aftory",
                table: "loaded_files",
                columns: new[] { "tenant_id", "release_id" });

            migrationBuilder.CreateIndex(
                name: "IX_loaded_files_tenant_id_source_id",
                schema: "aftory",
                table: "loaded_files",
                columns: new[] { "tenant_id", "source_id" });

            migrationBuilder.CreateIndex(
                name: "IX_process_watches_tenant_id_node_id_release_id_source_id_offl~",
                schema: "aftory",
                table: "process_watches",
                columns: new[] { "tenant_id", "node_id", "release_id", "source_id", "offline_key_id", "process_started_at" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "IX_process_watches_tenant_id_release_id",
                schema: "aftory",
                table: "process_watches",
                columns: new[] { "tenant_id", "release_id" });

            migrationBuilder.CreateIndex(
                name: "IX_process_watches_tenant_id_source_id",
                schema: "aftory",
                table: "process_watches",
                columns: new[] { "tenant_id", "source_id" });

            foreach (var table in new[] { "loaded_files", "process_watches" })
            {
                migrationBuilder.Sql($"""
                    CREATE FUNCTION aftory.{table}_product() RETURNS trigger
                    LANGUAGE plpgsql AS $$
                    BEGIN
                        SELECT p.product_id INTO NEW.product_id FROM aftory.nodes p WHERE p.tenant_id = NEW.tenant_id AND p.id = NEW.node_id;
                        RETURN NEW;
                    END;
                    $$;
                    CREATE TRIGGER {table}_product BEFORE INSERT OR UPDATE OF product_id, node_id ON aftory.{table}
                        FOR EACH ROW EXECUTE FUNCTION aftory.{table}_product();
                    ALTER TABLE aftory.{table} ENABLE ROW LEVEL SECURITY;
                    CREATE POLICY tenant_isolation ON aftory.{table}
                        USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                        WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                    CREATE POLICY product_scope ON aftory.{table} AS RESTRICTIVE
                        USING ((SELECT aftory.session_all_products()) OR product_id = ANY ((SELECT aftory.session_products())::uuid[]))
                        WITH CHECK ((SELECT aftory.session_all_products()) OR product_id = ANY ((SELECT aftory.session_products())::uuid[]));
                    """);
            }

            // The same rules as RecordLoadedFiles. Observations still waiting in the outbox are left to the worker.
            migrationBuilder.Sql("""
                CREATE TEMP TABLE told ON COMMIT DROP AS
                SELECT o.id, o.tenant_id, o.node_id, r.release_id, o.source_id, o.offline_key_id, o.process_started_at, o.observed_at,
                       CASE WHEN o.process_started_at IS NOT NULL AND jsonb_path_exists(o.payload, '$.artifacts[*].mvid')
                            THEN o.process_started_at ELSE o.observed_at END AS watched_from
                  FROM aftory.observations o
                  CROSS JOIN LATERAL (SELECT x.release_id, x.quality FROM aftory.observation_recognitions x
                                       WHERE x.tenant_id = o.tenant_id AND x.observation_id = o.id ORDER BY x.recognised_at DESC, x.id DESC LIMIT 1) r
                 WHERE o.node_id IS NOT NULL AND o.kind IN ('runtime', 'offline-runtime') AND r.release_id IS NOT NULL
                   AND r.quality IN ('verified_observation', 'review_required')
                   AND NOT EXISTS (SELECT 1 FROM aftory.outbox_messages m WHERE m.tenant_id = o.tenant_id AND m.status IN ('pending', 'quarantined')
                                      AND m.type = 'evidence.received' AND m.payload->>'observationId' = o.id::text);
                INSERT INTO aftory.process_watches (id, tenant_id, node_id, release_id, source_id, offline_key_id, process_started_at, watched_from, last_look_at, looks)
                SELECT gen_random_uuid(), tenant_id, node_id, release_id, source_id, offline_key_id, process_started_at, min(watched_from), max(observed_at), count(*)
                  FROM told GROUP BY tenant_id, node_id, release_id, source_id, offline_key_id, process_started_at;
                INSERT INTO aftory.loaded_files (id, tenant_id, node_id, release_id, source_id, offline_key_id, name, seen_at, observation_id)
                SELECT DISTINCT ON (t.tenant_id, t.node_id, t.release_id, t.source_id, t.offline_key_id, a->>'name')
                       gen_random_uuid(), t.tenant_id, t.node_id, t.release_id, t.source_id, t.offline_key_id, a->>'name', t.observed_at, t.id
                  FROM told t JOIN aftory.observations o ON o.id = t.id
                  CROSS JOIN LATERAL jsonb_array_elements(o.payload->'artifacts') a
                 WHERE a->'loaded' IS DISTINCT FROM 'false'::jsonb
                 ORDER BY t.tenant_id, t.node_id, t.release_id, t.source_id, t.offline_key_id, a->>'name', t.observed_at, t.id;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "loaded_files",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "process_watches",
                schema: "aftory");

            migrationBuilder.Sql("DROP FUNCTION aftory.loaded_files_product(); DROP FUNCTION aftory.process_watches_product();");

            migrationBuilder.DropColumn(
                name: "components",
                schema: "aftory",
                table: "release_artifacts");
        }
    }
}
