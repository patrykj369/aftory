// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CraSevereIncidents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "vulnerability_id",
                schema: "aftory",
                table: "cra_cases",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<string>(
                name: "criterion",
                schema: "aftory",
                table: "cra_cases",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            // Every case so far is about a vulnerability; the default fills them in without touching the append-only rows.
            migrationBuilder.AddColumn<string>(
                name: "kind",
                schema: "aftory",
                table: "cra_cases",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "vulnerability");

            migrationBuilder.AddColumn<bool>(
                name: "malicious_suspected",
                schema: "aftory",
                table: "cra_cases",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "title",
                schema: "aftory",
                table: "cra_cases",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_cra_cases_subject",
                schema: "aftory",
                table: "cra_cases",
                sql: "(kind = 'vulnerability' AND vulnerability_id IS NOT NULL AND title IS NULL AND criterion IS NULL AND malicious_suspected IS NULL)\nOR (kind = 'severe_incident' AND vulnerability_id IS NULL AND title IS NOT NULL AND criterion IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_cra_cases_subject",
                schema: "aftory",
                table: "cra_cases");

            migrationBuilder.DropColumn(
                name: "criterion",
                schema: "aftory",
                table: "cra_cases");

            migrationBuilder.DropColumn(
                name: "kind",
                schema: "aftory",
                table: "cra_cases");

            migrationBuilder.DropColumn(
                name: "malicious_suspected",
                schema: "aftory",
                table: "cra_cases");

            migrationBuilder.DropColumn(
                name: "title",
                schema: "aftory",
                table: "cra_cases");

            // Fails while an incident is on record: its trail is not dropped to go back a version.
            migrationBuilder.AlterColumn<Guid>(
                name: "vulnerability_id",
                schema: "aftory",
                table: "cra_cases",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
