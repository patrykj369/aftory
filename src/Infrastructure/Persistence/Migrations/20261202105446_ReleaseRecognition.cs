// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReleaseRecognition : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "observation_recognitions",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    observation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    algorithm = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    release_id = table.Column<Guid>(type: "uuid", nullable: true),
                    quality = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    reasons = table.Column<List<string>>(type: "text[]", nullable: false),
                    flagged_artifacts = table.Column<List<string>>(type: "text[]", nullable: false),
                    recognised_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_observation_recognitions", x => x.id);
                    table.CheckConstraint("ck_observation_recognitions_release", "(status = 'recognised') = (release_id IS NOT NULL)");
                    table.CheckConstraint("ck_observation_recognitions_verified", "quality <> 'verified_observation' OR status = 'recognised'");
                    table.ForeignKey(
                        name: "FK_observation_recognitions_observations_tenant_id_observation~",
                        columns: x => new { x.tenant_id, x.observation_id },
                        principalSchema: "aftory",
                        principalTable: "observations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_observation_recognitions_releases_tenant_id_release_id",
                        columns: x => new { x.tenant_id, x.release_id },
                        principalSchema: "aftory",
                        principalTable: "releases",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_observation_recognitions_tenant_id_observation_id_recognise~",
                schema: "aftory",
                table: "observation_recognitions",
                columns: new[] { "tenant_id", "observation_id", "recognised_at" });

            migrationBuilder.CreateIndex(
                name: "IX_observation_recognitions_tenant_id_release_id",
                schema: "aftory",
                table: "observation_recognitions",
                columns: new[] { "tenant_id", "release_id" });

            // A recognition is a fact about one moment and one algorithm: a later one is a new row (FR-041).
            migrationBuilder.Sql("""
                CREATE TRIGGER observation_recognitions_immutable
                    BEFORE UPDATE OR DELETE ON aftory.observation_recognitions
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER observation_recognitions_no_truncate
                    BEFORE TRUNCATE ON aftory.observation_recognitions
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS observation_recognitions_no_truncate ON aftory.observation_recognitions;
                DROP TRIGGER IF EXISTS observation_recognitions_immutable ON aftory.observation_recognitions;
                """);

            migrationBuilder.DropTable(
                name: "observation_recognitions",
                schema: "aftory");
        }
    }
}
