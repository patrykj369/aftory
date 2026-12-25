// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Teams : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "team_id",
                schema: "aftory",
                table: "security_alerts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "team_id",
                schema: "aftory",
                table: "security_alert_events",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "escalation",
                schema: "aftory",
                table: "alert_rules",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'::jsonb");

            migrationBuilder.AddColumn<string>(
                name: "reach",
                schema: "aftory",
                table: "alert_rules",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "on_call");

            migrationBuilder.AddColumn<bool>(
                name: "responsible_team",
                schema: "aftory",
                table: "alert_rules",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid[]>(
                name: "team_ids",
                schema: "aftory",
                table: "alert_rules",
                type: "uuid[]",
                nullable: false,
                defaultValueSql: "'{}'::uuid[]");

            migrationBuilder.CreateTable(
                name: "teams",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    lead_id = table.Column<Guid>(type: "uuid", nullable: true),
                    member_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    product_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    rotation = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    shift_days = table.Column<int>(type: "integer", nullable: false),
                    rotation_start = table.Column<DateOnly>(type: "date", nullable: false),
                    handover_time = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: false),
                    time_zone = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_teams", x => x.id);
                    table.UniqueConstraint("AK_teams_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_teams_shift", "shift_days BETWEEN 1 AND 28");
                });

            migrationBuilder.CreateTable(
                name: "team_substitutes",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    team_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    to = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_team_substitutes", x => x.id);
                    table.CheckConstraint("ck_team_substitutes_time", "\"from\" < \"to\"");
                    table.ForeignKey(
                        name: "FK_team_substitutes_teams_tenant_id_team_id",
                        columns: x => new { x.tenant_id, x.team_id },
                        principalSchema: "aftory",
                        principalTable: "teams",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_team_substitutes_tenant_id_team_id_to",
                schema: "aftory",
                table: "team_substitutes",
                columns: new[] { "tenant_id", "team_id", "to" });

            migrationBuilder.CreateIndex(
                name: "IX_teams_tenant_id_name",
                schema: "aftory",
                table: "teams",
                columns: new[] { "tenant_id", "name" },
                unique: true);

            // The one step an escalation had becomes the first of several (PSCP-147).
            migrationBuilder.Sql("""
                UPDATE aftory.alert_rules SET escalation = jsonb_build_array(jsonb_build_object(
                    'afterMinutes', escalate_after_minutes, 'roles', to_jsonb(escalation_roles), 'userIds', to_jsonb(escalation_user_ids),
                    'teamIds', '[]'::jsonb, 'responsibleTeam', false, 'reach', 2))
                WHERE escalate_after_minutes IS NOT NULL;
                """);

            migrationBuilder.DropColumn(
                name: "escalate_after_minutes",
                schema: "aftory",
                table: "alert_rules");

            migrationBuilder.DropColumn(
                name: "escalation_roles",
                schema: "aftory",
                table: "alert_rules");

            migrationBuilder.DropColumn(
                name: "escalation_user_ids",
                schema: "aftory",
                table: "alert_rules");

            // Row-level security like every tenant table (PSCP-059, docs/17 §2).
            migrationBuilder.Sql("""
                ALTER TABLE aftory.teams ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.teams
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                ALTER TABLE aftory.team_substitutes ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.team_substitutes
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "team_substitutes",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "teams",
                schema: "aftory");

            migrationBuilder.DropColumn(
                name: "team_id",
                schema: "aftory",
                table: "security_alerts");

            migrationBuilder.DropColumn(
                name: "team_id",
                schema: "aftory",
                table: "security_alert_events");

            migrationBuilder.DropColumn(
                name: "escalation",
                schema: "aftory",
                table: "alert_rules");

            migrationBuilder.DropColumn(
                name: "reach",
                schema: "aftory",
                table: "alert_rules");

            migrationBuilder.DropColumn(
                name: "responsible_team",
                schema: "aftory",
                table: "alert_rules");

            migrationBuilder.DropColumn(
                name: "team_ids",
                schema: "aftory",
                table: "alert_rules");

            migrationBuilder.AddColumn<int>(
                name: "escalate_after_minutes",
                schema: "aftory",
                table: "alert_rules",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string[]>(
                name: "escalation_roles",
                schema: "aftory",
                table: "alert_rules",
                type: "text[]",
                nullable: false,
                defaultValue: new string[0]);

            migrationBuilder.AddColumn<Guid[]>(
                name: "escalation_user_ids",
                schema: "aftory",
                table: "alert_rules",
                type: "uuid[]",
                nullable: false,
                defaultValue: new Guid[0]);
        }
    }
}
