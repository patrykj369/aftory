// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// A notice to customers is about one vulnerability or one known issue (PSCP-180). Notices that exist are not touched. Going
    /// back stops while a notice about a known issue exists, because the previous version cannot hold it.
    /// </summary>
    public partial class KnownIssueNotices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "vulnerability_id",
                schema: "aftory",
                table: "customer_communications",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "known_issue_id",
                schema: "aftory",
                table: "customer_communications",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ux_customer_communications_issue",
                schema: "aftory",
                table: "customer_communications",
                columns: new[] { "tenant_id", "known_issue_id" },
                unique: true,
                filter: "known_issue_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_customer_communications_subject",
                schema: "aftory",
                table: "customer_communications",
                sql: "num_nonnulls(vulnerability_id, known_issue_id) = 1");

            migrationBuilder.AddForeignKey(
                name: "FK_customer_communications_known_issues_tenant_id_known_issue_~",
                schema: "aftory",
                table: "customer_communications",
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
                    IF EXISTS (SELECT 1 FROM aftory.customer_communications WHERE known_issue_id IS NOT NULL) THEN
                        RAISE EXCEPTION 'Notices about known issues exist; the previous version cannot hold them. Restore the backup from before the update instead.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_customer_communications_known_issues_tenant_id_known_issue_~",
                schema: "aftory",
                table: "customer_communications");

            migrationBuilder.DropIndex(
                name: "ux_customer_communications_issue",
                schema: "aftory",
                table: "customer_communications");

            migrationBuilder.DropCheckConstraint(
                name: "ck_customer_communications_subject",
                schema: "aftory",
                table: "customer_communications");

            migrationBuilder.DropColumn(
                name: "known_issue_id",
                schema: "aftory",
                table: "customer_communications");

            migrationBuilder.AlterColumn<Guid>(
                name: "vulnerability_id",
                schema: "aftory",
                table: "customer_communications",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
