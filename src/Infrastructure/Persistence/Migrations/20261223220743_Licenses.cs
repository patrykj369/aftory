// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// PSCP-113 (docs/91): the licence keys this instance accepted (append-only) and one row of licence state. Both belong to
    /// the instance, so they carry no tenant_id. No key and no owner key in the build: nothing is limited.
    /// </summary>
    public partial class Licenses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "license_keys",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    key_text = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: false),
                    number = table.Column<string>(type: "character varying(23)", maxLength: 23, nullable: false),
                    issued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    added_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    added_by = table.Column<Guid>(type: "uuid", nullable: true),
                    source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_license_keys", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "license_state",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<short>(type: "smallint", nullable: false),
                    renewal_on = table.Column<bool>(type: "boolean", nullable: false),
                    non_commercial_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    non_commercial_by = table.Column<Guid>(type: "uuid", nullable: true),
                    over_since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    renewal_tried_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    renewal_outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_license_state", x => x.id);
                    table.CheckConstraint("CK_license_state_only_row", "id = 1");
                });

            migrationBuilder.CreateIndex(
                name: "IX_license_keys_added_at",
                schema: "aftory",
                table: "license_keys",
                column: "added_at");

            migrationBuilder.Sql("""
                INSERT INTO aftory.license_state (id, renewal_on) VALUES (1, true);

                CREATE TRIGGER license_keys_immutable
                    BEFORE UPDATE OR DELETE ON aftory.license_keys
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER license_keys_no_truncate
                    BEFORE TRUNCATE ON aftory.license_keys
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS license_keys_no_truncate ON aftory.license_keys; DROP TRIGGER IF EXISTS license_keys_immutable ON aftory.license_keys;");

            migrationBuilder.DropTable(
                name: "license_keys",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "license_state",
                schema: "aftory");
        }
    }
}
