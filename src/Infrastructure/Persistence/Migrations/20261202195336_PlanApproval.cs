// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PlanApproval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "plan_candidate_id",
                schema: "aftory",
                table: "campaign_tasks",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "plan_id",
                schema: "aftory",
                table: "campaign_tasks",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "approved_at",
                schema: "aftory",
                table: "campaign_plans",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "approved_by",
                schema: "aftory",
                table: "campaign_plans",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_campaign_tasks_tenant_id_campaign_id_plan_candidate_id",
                schema: "aftory",
                table: "campaign_tasks",
                columns: new[] { "tenant_id", "campaign_id", "plan_candidate_id" },
                unique: true,
                filter: "plan_candidate_id IS NOT NULL AND status IN ('open', 'in_progress')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_campaign_tasks_tenant_id_campaign_id_plan_candidate_id",
                schema: "aftory",
                table: "campaign_tasks");

            migrationBuilder.DropColumn(
                name: "plan_candidate_id",
                schema: "aftory",
                table: "campaign_tasks");

            migrationBuilder.DropColumn(
                name: "plan_id",
                schema: "aftory",
                table: "campaign_tasks");

            migrationBuilder.DropColumn(
                name: "approved_at",
                schema: "aftory",
                table: "campaign_plans");

            migrationBuilder.DropColumn(
                name: "approved_by",
                schema: "aftory",
                table: "campaign_plans");
        }
    }
}
