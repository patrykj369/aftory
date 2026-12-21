// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AiPrivacy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "consents",
                schema: "aftory",
                table: "ai_settings",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "feature_providers",
                schema: "aftory",
                table: "ai_settings",
                type: "jsonb",
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.AddColumn<int>(
                name: "tasks_per_day",
                schema: "aftory",
                table: "ai_settings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "tokens_per_month",
                schema: "aftory",
                table: "ai_settings",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ai_profiles",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    base_url = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    model = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    api_version = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    key_protected = table.Column<string>(type: "text", nullable: false),
                    key_updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ai_profiles", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "ai_usage",
                schema: "aftory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    month = table.Column<DateOnly>(type: "date", nullable: false),
                    provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    calls = table.Column<int>(type: "integer", nullable: false),
                    input_tokens = table.Column<long>(type: "bigint", nullable: false),
                    output_tokens = table.Column<long>(type: "bigint", nullable: false),
                    estimated_tokens = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ai_usage", x => new { x.tenant_id, x.month, x.provider });
                });

            migrationBuilder.CreateIndex(
                name: "IX_ai_profiles_tenant_id_name",
                schema: "aftory",
                table: "ai_profiles",
                columns: new[] { "tenant_id", "name" },
                unique: true);

            // Organisation rows (docs/17). Keys are encrypted by Data Protection before they reach the table (docs/73 §2).
            migrationBuilder.Sql("""
                ALTER TABLE aftory.ai_profiles ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.ai_profiles
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                ALTER TABLE aftory.ai_usage ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.ai_usage
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ai_profiles",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "ai_usage",
                schema: "aftory");

            migrationBuilder.DropColumn(
                name: "consents",
                schema: "aftory",
                table: "ai_settings");

            migrationBuilder.DropColumn(
                name: "feature_providers",
                schema: "aftory",
                table: "ai_settings");

            migrationBuilder.DropColumn(
                name: "tasks_per_day",
                schema: "aftory",
                table: "ai_settings");

            migrationBuilder.DropColumn(
                name: "tokens_per_month",
                schema: "aftory",
                table: "ai_settings");
        }
    }
}
