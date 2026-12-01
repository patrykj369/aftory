// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InstallationImport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "installation_imports",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    customers_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    installations_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    nodes_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    counts = table.Column<string>(type: "jsonb", nullable: false),
                    error_count = table.Column<int>(type: "integer", nullable: false),
                    errors = table.Column<string>(type: "jsonb", nullable: false),
                    changes = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    job_id = table.Column<Guid>(type: "uuid", nullable: true),
                    committed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_installation_imports", x => x.id);
                    table.ForeignKey(
                        name: "FK_installation_imports_jobs_job_id",
                        column: x => x.job_id,
                        principalSchema: "aftory",
                        principalTable: "jobs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installation_imports_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "aftory",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_installation_imports_job_id",
                schema: "aftory",
                table: "installation_imports",
                column: "job_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_installation_imports_tenant_id_created_at",
                schema: "aftory",
                table: "installation_imports",
                columns: new[] { "tenant_id", "created_at" });

            // Import records are the report of what was written (FR-023): kept, never deleted.
            migrationBuilder.Sql("""
                CREATE TRIGGER installation_imports_no_delete
                    BEFORE DELETE OR TRUNCATE ON aftory.installation_imports
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS installation_imports_no_delete ON aftory.installation_imports;");

            migrationBuilder.DropTable(
                name: "installation_imports",
                schema: "aftory");
        }
    }
}
