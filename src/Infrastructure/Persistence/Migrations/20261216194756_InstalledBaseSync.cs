// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InstalledBaseSync : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_sources_kinds",
                schema: "aftory",
                table: "sources");

            migrationBuilder.AddColumn<bool>(
                name: "apply_installed_base",
                schema: "aftory",
                table: "sources",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "source_id",
                schema: "aftory",
                table: "installation_imports",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_sources_apply_installed_base",
                schema: "aftory",
                table: "sources",
                sql: "NOT apply_installed_base OR 'installed-base' = ANY (allowed_kinds)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sources_kinds",
                schema: "aftory",
                table: "sources",
                sql: "allowed_kinds <@ ARRAY['runtime','offline-runtime','pipeline','download','manual','change','installed-base']::text[]");

            migrationBuilder.CreateIndex(
                name: "IX_installation_imports_tenant_id_source_id_created_at",
                schema: "aftory",
                table: "installation_imports",
                columns: new[] { "tenant_id", "source_id", "created_at" },
                filter: "source_id IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_installation_imports_sources_tenant_id_source_id",
                schema: "aftory",
                table: "installation_imports",
                columns: new[] { "tenant_id", "source_id" },
                principalSchema: "aftory",
                principalTable: "sources",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_installation_imports_sources_tenant_id_source_id",
                schema: "aftory",
                table: "installation_imports");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sources_apply_installed_base",
                schema: "aftory",
                table: "sources");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sources_kinds",
                schema: "aftory",
                table: "sources");

            migrationBuilder.DropIndex(
                name: "IX_installation_imports_tenant_id_source_id_created_at",
                schema: "aftory",
                table: "installation_imports");

            migrationBuilder.DropColumn(
                name: "apply_installed_base",
                schema: "aftory",
                table: "sources");

            migrationBuilder.DropColumn(
                name: "source_id",
                schema: "aftory",
                table: "installation_imports");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sources_kinds",
                schema: "aftory",
                table: "sources",
                sql: "allowed_kinds <@ ARRAY['runtime','offline-runtime','pipeline','download','manual','change']::text[]");
        }
    }
}
