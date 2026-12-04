// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class IntegrationStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "recheck_of",
                schema: "aftory",
                table: "observations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "consecutive_failures",
                schema: "aftory",
                table: "dependency_track_mappings",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "retry_at",
                schema: "aftory",
                table: "dependency_track_mappings",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_observations_tenant_id_recheck_of",
                schema: "aftory",
                table: "observations",
                columns: new[] { "tenant_id", "recheck_of" },
                unique: true,
                filter: "recheck_of IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_observations_observations_tenant_id_recheck_of",
                schema: "aftory",
                table: "observations",
                columns: new[] { "tenant_id", "recheck_of" },
                principalSchema: "aftory",
                principalTable: "observations",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_observations_observations_tenant_id_recheck_of",
                schema: "aftory",
                table: "observations");

            migrationBuilder.DropIndex(
                name: "IX_observations_tenant_id_recheck_of",
                schema: "aftory",
                table: "observations");

            migrationBuilder.DropColumn(
                name: "recheck_of",
                schema: "aftory",
                table: "observations");

            migrationBuilder.DropColumn(
                name: "consecutive_failures",
                schema: "aftory",
                table: "dependency_track_mappings");

            migrationBuilder.DropColumn(
                name: "retry_at",
                schema: "aftory",
                table: "dependency_track_mappings");
        }
    }
}
