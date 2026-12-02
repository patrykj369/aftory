// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CampaignPlans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "campaign_plans",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    budget_minutes = table.Column<int>(type: "integer", nullable: true),
                    allow_customer_contact = table.Column<bool>(type: "boolean", nullable: false),
                    allow_offline_reports = table.Column<bool>(type: "boolean", nullable: false),
                    job_id = table.Column<Guid>(type: "uuid", nullable: true),
                    algorithm = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    heuristic_reason = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    expected_minutes = table.Column<int>(type: "integer", nullable: true),
                    covered_gaps = table.Column<int>(type: "integer", nullable: true),
                    total_gaps = table.Column<int>(type: "integer", nullable: true),
                    input_digest = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    snapshot = table.Column<string>(type: "jsonb", nullable: true),
                    result = table.Column<string>(type: "jsonb", nullable: true),
                    elapsed_ms = table.Column<long>(type: "bigint", nullable: true),
                    failure = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    computed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_campaign_plans", x => x.id);
                    table.CheckConstraint("ck_campaign_plans_budget", "budget_minutes IS NULL OR budget_minutes >= 0");
                    table.ForeignKey(
                        name: "FK_campaign_plans_campaigns_tenant_id_campaign_id",
                        columns: x => new { x.tenant_id, x.campaign_id },
                        principalSchema: "aftory",
                        principalTable: "campaigns",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_campaign_plans_tenant_id_campaign_id_created_at",
                schema: "aftory",
                table: "campaign_plans",
                columns: new[] { "tenant_id", "campaign_id", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "campaign_plans",
                schema: "aftory");
        }
    }
}
