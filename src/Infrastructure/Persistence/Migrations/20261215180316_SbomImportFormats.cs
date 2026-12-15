// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SbomImportFormats : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Every import before PSCP-060 was CycloneDX JSON.
            migrationBuilder.AddColumn<string>(
                name: "format",
                schema: "aftory",
                table: "sbom_imports",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "cyclonedx-json");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "format",
                schema: "aftory",
                table: "sbom_imports");
        }
    }
}
