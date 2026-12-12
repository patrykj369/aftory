// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// PSCP-081 (docs/49 §6a): the versions that ran against this database (written by migrate, append-only) and the
    /// version whose release notes each user last dismissed.
    /// </summary>
    public partial class ReleaseNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "release_notes_seen",
                schema: "aftory",
                table: "users",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "instance_versions",
                schema: "aftory",
                columns: table => new
                {
                    version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    revision = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    installed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_instance_versions", x => x.version);
                });

            migrationBuilder.CreateIndex(
                name: "IX_instance_versions_installed_at",
                schema: "aftory",
                table: "instance_versions",
                column: "installed_at");

            // History of upgrades: never changed or deleted (a rollback restores the whole database instead).
            migrationBuilder.Sql("""
                CREATE TRIGGER instance_versions_immutable
                    BEFORE UPDATE OR DELETE ON aftory.instance_versions
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER instance_versions_no_truncate
                    BEFORE TRUNCATE ON aftory.instance_versions
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS instance_versions_no_truncate ON aftory.instance_versions; DROP TRIGGER IF EXISTS instance_versions_immutable ON aftory.instance_versions;");

            migrationBuilder.DropTable(
                name: "instance_versions",
                schema: "aftory");

            migrationBuilder.DropColumn(
                name: "release_notes_seen",
                schema: "aftory",
                table: "users");
        }
    }
}
