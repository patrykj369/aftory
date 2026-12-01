// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ProductRegistry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "products",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    external_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    archived_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    archived_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_products", x => x.id);
                    table.UniqueConstraint("AK_products_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "FK_products_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "aftory",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "releases",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    external_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    version_label = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    identity_note = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    manifest_digest = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    artifact_set_digest = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    registered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    registered_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_releases", x => x.id);
                    table.UniqueConstraint("AK_releases_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "FK_releases_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalSchema: "aftory",
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "release_artifacts",
                schema: "aftory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    release_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                    mvid = table.Column<Guid>(type: "uuid", nullable: true),
                    algorithm = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    digest = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_release_artifacts", x => new { x.tenant_id, x.release_id, x.name });
                    table.CheckConstraint("ck_release_artifacts_digest", "algorithm = 'sha256' AND digest ~ '^[0-9a-f]{64}$'");
                    table.ForeignKey(
                        name: "FK_release_artifacts_releases_tenant_id_release_id",
                        columns: x => new { x.tenant_id, x.release_id },
                        principalSchema: "aftory",
                        principalTable: "releases",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_products_tenant_id_external_id",
                schema: "aftory",
                table: "products",
                columns: new[] { "tenant_id", "external_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_products_tenant_id_name_id",
                schema: "aftory",
                table: "products",
                columns: new[] { "tenant_id", "name", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_release_artifacts_tenant_id_digest",
                schema: "aftory",
                table: "release_artifacts",
                columns: new[] { "tenant_id", "digest" });

            migrationBuilder.CreateIndex(
                name: "IX_release_artifacts_tenant_id_mvid",
                schema: "aftory",
                table: "release_artifacts",
                columns: new[] { "tenant_id", "mvid" },
                filter: "mvid IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_releases_tenant_id_product_id_artifact_set_digest",
                schema: "aftory",
                table: "releases",
                columns: new[] { "tenant_id", "product_id", "artifact_set_digest" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_releases_tenant_id_product_id_external_id",
                schema: "aftory",
                table: "releases",
                columns: new[] { "tenant_id", "product_id", "external_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_releases_tenant_id_product_id_registered_at_id",
                schema: "aftory",
                table: "releases",
                columns: new[] { "tenant_id", "product_id", "registered_at", "id" });

            // A release is an immutable identity (FR-011, ADR-005): its identity columns and its
            // artifacts cannot change or disappear once registered. A correction is a new release.
            migrationBuilder.Sql("""
                CREATE FUNCTION aftory.reject_registry_change() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'aftory.% is immutable (% rejected)', TG_TABLE_NAME, TG_OP
                        USING ERRCODE = 'insufficient_privilege';
                END;
                $$;
                -- Separate function: plpgsql resolves NEW/OLD fields of the table the trigger is on.
                CREATE FUNCTION aftory.guard_release_identity() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'UPDATE'
                       AND NEW.id = OLD.id AND NEW.tenant_id = OLD.tenant_id AND NEW.product_id = OLD.product_id
                       AND NEW.external_id = OLD.external_id AND NEW.version_label = OLD.version_label
                       AND NEW.manifest_digest = OLD.manifest_digest AND NEW.artifact_set_digest = OLD.artifact_set_digest
                       AND NEW.registered_at = OLD.registered_at
                       AND NEW.registered_by IS NOT DISTINCT FROM OLD.registered_by
                       AND NEW.published_at IS NOT DISTINCT FROM OLD.published_at
                       AND NEW.identity_note IS NOT DISTINCT FROM OLD.identity_note THEN
                        RETURN NEW;
                    END IF;
                    RAISE EXCEPTION 'aftory.releases identity is immutable (% rejected)', TG_OP
                        USING ERRCODE = 'insufficient_privilege';
                END;
                $$;
                CREATE TRIGGER releases_immutable
                    BEFORE UPDATE OR DELETE ON aftory.releases
                    FOR EACH ROW EXECUTE FUNCTION aftory.guard_release_identity();
                CREATE TRIGGER releases_no_truncate
                    BEFORE TRUNCATE ON aftory.releases
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER release_artifacts_immutable
                    BEFORE UPDATE OR DELETE ON aftory.release_artifacts
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER release_artifacts_no_truncate
                    BEFORE TRUNCATE ON aftory.release_artifacts
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER products_no_delete
                    BEFORE DELETE OR TRUNCATE ON aftory.products
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS products_no_delete ON aftory.products;
                DROP TRIGGER IF EXISTS release_artifacts_no_truncate ON aftory.release_artifacts;
                DROP TRIGGER IF EXISTS release_artifacts_immutable ON aftory.release_artifacts;
                DROP TRIGGER IF EXISTS releases_no_truncate ON aftory.releases;
                DROP TRIGGER IF EXISTS releases_immutable ON aftory.releases;
                DROP FUNCTION IF EXISTS aftory.guard_release_identity();
                DROP FUNCTION IF EXISTS aftory.reject_registry_change();
                """);

            migrationBuilder.DropTable(
                name: "release_artifacts",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "releases",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "products",
                schema: "aftory");
        }
    }
}
