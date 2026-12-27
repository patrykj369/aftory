// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DeclaredVersions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "declared_at",
                schema: "aftory",
                table: "nodes",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "declared_by",
                schema: "aftory",
                table: "nodes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "declared_installed_on",
                schema: "aftory",
                table: "nodes",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "declared_release_id",
                schema: "aftory",
                table: "nodes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "declared_version",
                schema: "aftory",
                table: "nodes",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_nodes_tenant_id_declared_release_id",
                schema: "aftory",
                table: "nodes",
                columns: new[] { "tenant_id", "declared_release_id" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_nodes_declared_version",
                schema: "aftory",
                table: "nodes",
                sql: "num_nonnulls(declared_release_id, declared_version) = CASE WHEN declared_at IS NULL THEN 0 ELSE 1 END AND (declared_installed_on IS NULL OR declared_at IS NOT NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_nodes_releases_tenant_id_declared_release_id",
                schema: "aftory",
                table: "nodes",
                columns: new[] { "tenant_id", "declared_release_id" },
                principalSchema: "aftory",
                principalTable: "releases",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_nodes_releases_tenant_id_declared_release_id",
                schema: "aftory",
                table: "nodes");

            migrationBuilder.DropIndex(
                name: "IX_nodes_tenant_id_declared_release_id",
                schema: "aftory",
                table: "nodes");

            migrationBuilder.DropCheckConstraint(
                name: "ck_nodes_declared_version",
                schema: "aftory",
                table: "nodes");

            migrationBuilder.DropColumn(
                name: "declared_at",
                schema: "aftory",
                table: "nodes");

            migrationBuilder.DropColumn(
                name: "declared_by",
                schema: "aftory",
                table: "nodes");

            migrationBuilder.DropColumn(
                name: "declared_installed_on",
                schema: "aftory",
                table: "nodes");

            migrationBuilder.DropColumn(
                name: "declared_release_id",
                schema: "aftory",
                table: "nodes");

            migrationBuilder.DropColumn(
                name: "declared_version",
                schema: "aftory",
                table: "nodes");
        }
    }
}
