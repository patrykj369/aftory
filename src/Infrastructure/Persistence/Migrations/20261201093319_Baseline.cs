// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Baseline : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Baseline: the module schema only. Tables arrive with their tasks (PSCP-005 onwards).
            migrationBuilder.EnsureSchema(name: "aftory");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
