// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EvidenceObservations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_source_credentials_tenant_id_id",
                schema: "aftory",
                table: "source_credentials",
                columns: new[] { "tenant_id", "id" });

            migrationBuilder.CreateTable(
                name: "observations",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    content_hash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    installation_external_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    node_external_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    installation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    node_id = table.Column<Guid>(type: "uuid", nullable: true),
                    resolved_via = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    observed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    process_started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    method = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    claimed_release_external_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    validation = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    validation_reasons = table.Column<List<string>>(type: "text[]", nullable: false),
                    source_trust_revision = table.Column<int>(type: "integer", nullable: false),
                    policy_revision = table.Column<int>(type: "integer", nullable: false),
                    credential_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_observations", x => x.id);
                    table.UniqueConstraint("AK_observations_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_observations_kind", "kind IN ('runtime','offline-runtime','pipeline','download','manual','change')");
                    table.CheckConstraint("ck_observations_quarantine_reason", "(validation = 'quarantined') = (cardinality(validation_reasons) > 0)");
                    table.CheckConstraint("ck_observations_resolution", "(node_id IS NULL) = (installation_id IS NULL)");
                    table.CheckConstraint("ck_observations_validation", "validation IN ('pending','accepted','quarantined','rejected')");
                    table.ForeignKey(
                        name: "FK_observations_installations_tenant_id_installation_id",
                        columns: x => new { x.tenant_id, x.installation_id },
                        principalSchema: "aftory",
                        principalTable: "installations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_observations_nodes_tenant_id_node_id",
                        columns: x => new { x.tenant_id, x.node_id },
                        principalSchema: "aftory",
                        principalTable: "nodes",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_observations_source_credentials_tenant_id_credential_id",
                        columns: x => new { x.tenant_id, x.credential_id },
                        principalSchema: "aftory",
                        principalTable: "source_credentials",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_observations_sources_tenant_id_source_id",
                        columns: x => new { x.tenant_id, x.source_id },
                        principalSchema: "aftory",
                        principalTable: "sources",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_observations_tenant_id_credential_id",
                schema: "aftory",
                table: "observations",
                columns: new[] { "tenant_id", "credential_id" });

            migrationBuilder.CreateIndex(
                name: "IX_observations_tenant_id_installation_id",
                schema: "aftory",
                table: "observations",
                columns: new[] { "tenant_id", "installation_id" });

            migrationBuilder.CreateIndex(
                name: "IX_observations_tenant_id_node_id_observed_at",
                schema: "aftory",
                table: "observations",
                columns: new[] { "tenant_id", "node_id", "observed_at" });

            migrationBuilder.CreateIndex(
                name: "IX_observations_tenant_id_source_id_event_id",
                schema: "aftory",
                table: "observations",
                columns: new[] { "tenant_id", "source_id", "event_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_observations_tenant_id_source_id_received_at",
                schema: "aftory",
                table: "observations",
                columns: new[] { "tenant_id", "source_id", "received_at" });

            // FR-041: observations are never changed or removed; a correction is a new event.
            migrationBuilder.Sql("""
                CREATE TRIGGER observations_immutable
                    BEFORE UPDATE OR DELETE ON aftory.observations
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER observations_no_truncate
                    BEFORE TRUNCATE ON aftory.observations
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS observations_no_truncate ON aftory.observations;
                DROP TRIGGER IF EXISTS observations_immutable ON aftory.observations;
                """);

            migrationBuilder.DropTable(
                name: "observations",
                schema: "aftory");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_source_credentials_tenant_id_id",
                schema: "aftory",
                table: "source_credentials");
        }
    }
}
