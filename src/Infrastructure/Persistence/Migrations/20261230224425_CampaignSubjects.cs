// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// A campaign is about one vulnerability or one known issue (PSCP-178, ADR-047). The rows that exist keep their vulnerability
    /// and are not touched. Going back works while no campaign about a known issue exists: such a campaign has no vulnerability
    /// to go back to, so the step stops there and changes nothing.
    /// </summary>
    public partial class CampaignSubjects : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "vulnerability_id",
                schema: "aftory",
                table: "report_evaluations",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "known_issue_id",
                schema: "aftory",
                table: "report_evaluations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "vulnerability_id",
                schema: "aftory",
                table: "campaigns",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "known_issue_id",
                schema: "aftory",
                table: "campaigns",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_report_evaluations_subject",
                schema: "aftory",
                table: "report_evaluations",
                sql: "num_nonnulls(vulnerability_id, known_issue_id) = 1");

            migrationBuilder.CreateIndex(
                name: "IX_campaigns_tenant_id_known_issue_id",
                schema: "aftory",
                table: "campaigns",
                columns: new[] { "tenant_id", "known_issue_id" });

            migrationBuilder.CreateIndex(
                name: "ux_campaigns_running_issue",
                schema: "aftory",
                table: "campaigns",
                columns: new[] { "tenant_id", "product_id", "known_issue_id" },
                unique: true,
                filter: "status IN ('open', 'reopened') AND known_issue_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_campaigns_subject",
                schema: "aftory",
                table: "campaigns",
                sql: "num_nonnulls(vulnerability_id, known_issue_id) = 1");

            migrationBuilder.AddForeignKey(
                name: "FK_campaigns_known_issues_tenant_id_known_issue_id",
                schema: "aftory",
                table: "campaigns",
                columns: new[] { "tenant_id", "known_issue_id" },
                principalSchema: "aftory",
                principalTable: "known_issues",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM aftory.campaigns WHERE known_issue_id IS NOT NULL) THEN
                        RAISE EXCEPTION 'Campaigns about known issues exist; the previous version cannot hold them. Restore the backup from before the update instead.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_campaigns_known_issues_tenant_id_known_issue_id",
                schema: "aftory",
                table: "campaigns");

            migrationBuilder.DropCheckConstraint(
                name: "ck_report_evaluations_subject",
                schema: "aftory",
                table: "report_evaluations");

            migrationBuilder.DropIndex(
                name: "IX_campaigns_tenant_id_known_issue_id",
                schema: "aftory",
                table: "campaigns");

            migrationBuilder.DropIndex(
                name: "ux_campaigns_running_issue",
                schema: "aftory",
                table: "campaigns");

            migrationBuilder.DropCheckConstraint(
                name: "ck_campaigns_subject",
                schema: "aftory",
                table: "campaigns");

            migrationBuilder.DropColumn(
                name: "known_issue_id",
                schema: "aftory",
                table: "report_evaluations");

            migrationBuilder.DropColumn(
                name: "known_issue_id",
                schema: "aftory",
                table: "campaigns");

            migrationBuilder.AlterColumn<Guid>(
                name: "vulnerability_id",
                schema: "aftory",
                table: "report_evaluations",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "vulnerability_id",
                schema: "aftory",
                table: "campaigns",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
