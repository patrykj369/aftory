// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FindingReportFormats : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Every import before PSCP-088 was findings import v1.
            migrationBuilder.AddColumn<string>(
                name: "format",
                schema: "aftory",
                table: "finding_imports",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "aftory");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "format",
                schema: "aftory",
                table: "finding_imports");
        }
    }
}
