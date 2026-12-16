// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class JiraAdapter : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_campaign_tasks_tenant_id_id",
                schema: "aftory",
                table: "campaign_tasks",
                columns: new[] { "tenant_id", "id" });

            migrationBuilder.CreateTable(
                name: "jira_connections",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    base_url = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    deployment = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    account_email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    token_protected = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    token_hint = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    project_key = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    issue_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    sync_interval_minutes = table.Column<int>(type: "integer", nullable: false),
                    server_version = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    account_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    last_checked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_sync_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    retry_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    consecutive_failures = table.Column<int>(type: "integer", nullable: false),
                    last_error = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_jira_connections", x => x.id);
                    table.UniqueConstraint("AK_jira_connections_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_jira_connections_deployment", "deployment IN ('cloud','data_center')");
                    table.CheckConstraint("ck_jira_connections_email", "(deployment = 'cloud') = (account_email IS NOT NULL)");
                    table.CheckConstraint("ck_jira_connections_interval", "sync_interval_minutes BETWEEN 15 AND 1440");
                });

            migrationBuilder.CreateTable(
                name: "jira_links",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    connection_id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    task_id = table.Column<Guid>(type: "uuid", nullable: false),
                    issue_key = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    issue_id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    created_in_jira = table.Column<bool>(type: "boolean", nullable: false),
                    linked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    linked_by = table.Column<Guid>(type: "uuid", nullable: true),
                    unlinked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    unlinked_by = table.Column<Guid>(type: "uuid", nullable: true),
                    unlink_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    status_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    status_category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    resolution = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    issue_updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_sync_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_error = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_jira_links", x => x.id);
                    table.UniqueConstraint("AK_jira_links_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_jira_links_category", "status_category IN ('unknown','to_do','in_progress','done')");
                    table.CheckConstraint("ck_jira_links_issue_key", "issue_key ~ '^[A-Z][A-Z0-9_]{0,19}-[1-9][0-9]{0,9}$'");
                    table.CheckConstraint("ck_jira_links_unlinked", "(unlinked_at IS NULL) = (unlink_reason IS NULL)");
                    table.ForeignKey(
                        name: "FK_jira_links_campaign_tasks_tenant_id_task_id",
                        columns: x => new { x.tenant_id, x.task_id },
                        principalSchema: "aftory",
                        principalTable: "campaign_tasks",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_jira_links_campaigns_tenant_id_campaign_id",
                        columns: x => new { x.tenant_id, x.campaign_id },
                        principalSchema: "aftory",
                        principalTable: "campaigns",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_jira_links_jira_connections_tenant_id_connection_id",
                        columns: x => new { x.tenant_id, x.connection_id },
                        principalSchema: "aftory",
                        principalTable: "jira_connections",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "jira_issue_observations",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    link_id = table.Column<Guid>(type: "uuid", nullable: false),
                    observed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    status_category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    resolution = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    issue_updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    error = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_jira_issue_observations", x => x.id);
                    table.CheckConstraint("ck_jira_issue_observations_category", "status_category IN ('unknown','to_do','in_progress','done')");
                    table.ForeignKey(
                        name: "FK_jira_issue_observations_jira_links_tenant_id_link_id",
                        columns: x => new { x.tenant_id, x.link_id },
                        principalSchema: "aftory",
                        principalTable: "jira_links",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_jira_connections_tenant_id",
                schema: "aftory",
                table: "jira_connections",
                column: "tenant_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_jira_issue_observations_tenant_id_link_id_observed_at",
                schema: "aftory",
                table: "jira_issue_observations",
                columns: new[] { "tenant_id", "link_id", "observed_at" });

            migrationBuilder.CreateIndex(
                name: "IX_jira_links_tenant_id_campaign_id",
                schema: "aftory",
                table: "jira_links",
                columns: new[] { "tenant_id", "campaign_id" });

            migrationBuilder.CreateIndex(
                name: "IX_jira_links_tenant_id_connection_id",
                schema: "aftory",
                table: "jira_links",
                columns: new[] { "tenant_id", "connection_id" });

            migrationBuilder.CreateIndex(
                name: "IX_jira_links_tenant_id_issue_id",
                schema: "aftory",
                table: "jira_links",
                columns: new[] { "tenant_id", "issue_id" },
                unique: true,
                filter: "unlinked_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_jira_links_tenant_id_task_id",
                schema: "aftory",
                table: "jira_links",
                columns: new[] { "tenant_id", "task_id" },
                unique: true,
                filter: "unlinked_at IS NULL");

            // Tenant isolation like every tenant table. Links are never deleted (unlinking keeps the row) and what Jira
            // said is history: append-only (PSCP-063).
            migrationBuilder.Sql("""
                ALTER TABLE aftory.jira_connections ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.jira_connections
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                ALTER TABLE aftory.jira_links ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.jira_links
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                ALTER TABLE aftory.jira_issue_observations ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.jira_issue_observations
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                CREATE TRIGGER jira_links_no_delete
                    BEFORE DELETE ON aftory.jira_links
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER jira_links_no_truncate
                    BEFORE TRUNCATE ON aftory.jira_links
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER jira_issue_observations_append_only
                    BEFORE UPDATE OR DELETE ON aftory.jira_issue_observations
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER jira_issue_observations_no_truncate
                    BEFORE TRUNCATE ON aftory.jira_issue_observations
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS jira_issue_observations_no_truncate ON aftory.jira_issue_observations;
                DROP TRIGGER IF EXISTS jira_issue_observations_append_only ON aftory.jira_issue_observations;
                DROP TRIGGER IF EXISTS jira_links_no_truncate ON aftory.jira_links;
                DROP TRIGGER IF EXISTS jira_links_no_delete ON aftory.jira_links;
                """);

            migrationBuilder.DropTable(
                name: "jira_issue_observations",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "jira_links",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "jira_connections",
                schema: "aftory");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_campaign_tasks_tenant_id_id",
                schema: "aftory",
                table: "campaign_tasks");
        }
    }
}
