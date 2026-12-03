// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CampaignReports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "campaign_reports",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    scope_revision = table.Column<int>(type: "integer", nullable: false),
                    policy_revision = table.Column<int>(type: "integer", nullable: false),
                    evaluated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    installations = table.Column<int>(type: "integer", nullable: false),
                    content = table.Column<string>(type: "text", nullable: false),
                    content_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_campaign_reports", x => x.id);
                    table.UniqueConstraint("AK_campaign_reports_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_campaign_reports_sha256", "content_sha256 ~ '^[0-9a-f]{64}$'");
                    table.ForeignKey(
                        name: "FK_campaign_reports_campaigns_tenant_id_campaign_id",
                        columns: x => new { x.tenant_id, x.campaign_id },
                        principalSchema: "aftory",
                        principalTable: "campaigns",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "report_evaluations",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    report_id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    installation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vulnerability_id = table.Column<Guid>(type: "uuid", nullable: false),
                    state = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    reason = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    valid_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    input_observation_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    assessment_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    release_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    policy_revision = table.Column<int>(type: "integer", nullable: false),
                    evaluated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_report_evaluations", x => x.id);
                    table.ForeignKey(
                        name: "FK_report_evaluations_campaign_reports_tenant_id_report_id",
                        columns: x => new { x.tenant_id, x.report_id },
                        principalSchema: "aftory",
                        principalTable: "campaign_reports",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_report_evaluations_installations_tenant_id_installation_id",
                        columns: x => new { x.tenant_id, x.installation_id },
                        principalSchema: "aftory",
                        principalTable: "installations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_campaign_reports_tenant_id_campaign_id_created_at",
                schema: "aftory",
                table: "campaign_reports",
                columns: new[] { "tenant_id", "campaign_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_report_evaluations_tenant_id_installation_id",
                schema: "aftory",
                table: "report_evaluations",
                columns: new[] { "tenant_id", "installation_id" });

            migrationBuilder.CreateIndex(
                name: "IX_report_evaluations_tenant_id_report_id",
                schema: "aftory",
                table: "report_evaluations",
                columns: new[] { "tenant_id", "report_id" });
            migrationBuilder.Sql("""
                CREATE TRIGGER campaign_reports_immutable
                    BEFORE UPDATE OR DELETE ON aftory.campaign_reports
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER campaign_reports_no_truncate
                    BEFORE TRUNCATE ON aftory.campaign_reports
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER report_evaluations_immutable
                    BEFORE UPDATE OR DELETE ON aftory.report_evaluations
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER report_evaluations_no_truncate
                    BEFORE TRUNCATE ON aftory.report_evaluations
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS report_evaluations_no_truncate ON aftory.report_evaluations;
                DROP TRIGGER IF EXISTS report_evaluations_immutable ON aftory.report_evaluations;
                DROP TRIGGER IF EXISTS campaign_reports_no_truncate ON aftory.campaign_reports;
                DROP TRIGGER IF EXISTS campaign_reports_immutable ON aftory.campaign_reports;
                """);
            migrationBuilder.DropTable(
                name: "report_evaluations",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "campaign_reports",
                schema: "aftory");
        }
    }
}
