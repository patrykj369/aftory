// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <summary>What installations run on (PSCP-182, docs/115 §4): the dictionary of components, and facts that are written once.</summary>
    public partial class EnvironmentFacts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(name: "ck_sources_kinds", schema: "aftory", table: "sources");
            migrationBuilder.AddCheckConstraint(name: "ck_sources_kinds", schema: "aftory", table: "sources",
                sql: "allowed_kinds <@ ARRAY['runtime','offline-runtime','pipeline','download','manual','change','installed-base','environment']::text[]");

            migrationBuilder.AddColumn<string>(
                name: "environment_sha256",
                schema: "aftory",
                table: "installation_imports",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "environment_components",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    comparison = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    removed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_environment_components", x => x.id);
                    table.UniqueConstraint("AK_environment_components_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "FK_environment_components_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "aftory",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "environment_settings",
                schema: "aftory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    source_days = table.Column<int>(type: "integer", nullable: false),
                    declared_days = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_environment_settings", x => x.tenant_id);
                    table.CheckConstraint("ck_environment_settings_days", "source_days BETWEEN 1 AND 1825 AND declared_days BETWEEN 1 AND 1825 AND revision >= 1");
                    table.ForeignKey(
                        name: "FK_environment_settings_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "aftory",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "environment_facts",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    installation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    node_id = table.Column<Guid>(type: "uuid", nullable: true),
                    component_id = table.Column<Guid>(type: "uuid", nullable: false),
                    value = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    origin = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: true),
                    observed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_by = table.Column<Guid>(type: "uuid", nullable: true),
                    product_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_environment_facts", x => x.id);
                    table.CheckConstraint("ck_environment_facts_origin", "(origin = 'source') = (source_id IS NOT NULL) AND (origin <> 'source' OR observed_at IS NOT NULL)");
                    table.CheckConstraint("ck_environment_facts_value", "value IS NULL OR length(btrim(value)) > 0");
                    table.ForeignKey(
                        name: "FK_environment_facts_environment_components_tenant_id_componen~",
                        columns: x => new { x.tenant_id, x.component_id },
                        principalSchema: "aftory",
                        principalTable: "environment_components",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_environment_facts_installations_tenant_id_installation_id",
                        columns: x => new { x.tenant_id, x.installation_id },
                        principalSchema: "aftory",
                        principalTable: "installations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_environment_facts_nodes_tenant_id_node_id",
                        columns: x => new { x.tenant_id, x.node_id },
                        principalSchema: "aftory",
                        principalTable: "nodes",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_environment_facts_sources_tenant_id_source_id",
                        columns: x => new { x.tenant_id, x.source_id },
                        principalSchema: "aftory",
                        principalTable: "sources",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_environment_components_tenant_id_key",
                schema: "aftory",
                table: "environment_components",
                columns: new[] { "tenant_id", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_environment_facts_tenant_id_component_id",
                schema: "aftory",
                table: "environment_facts",
                columns: new[] { "tenant_id", "component_id" });

            migrationBuilder.CreateIndex(
                name: "IX_environment_facts_tenant_id_node_id",
                schema: "aftory",
                table: "environment_facts",
                columns: new[] { "tenant_id", "node_id" });

            migrationBuilder.CreateIndex(
                name: "IX_environment_facts_tenant_id_source_id",
                schema: "aftory",
                table: "environment_facts",
                columns: new[] { "tenant_id", "source_id" });

            migrationBuilder.CreateIndex(
                name: "ix_environment_facts_newest",
                schema: "aftory",
                table: "environment_facts",
                columns: new[] { "tenant_id", "installation_id", "component_id", "node_id", "recorded_at" });

            migrationBuilder.Sql(ScopedTableSql.ProtectShared("environment_components"));
            migrationBuilder.Sql(ScopedTableSql.FixedColumns("environment_components", "id", "tenant_id", "key", "created_at", "created_by"));
            migrationBuilder.Sql(ScopedTableSql.ProtectShared("environment_settings"));
            migrationBuilder.Sql(ScopedTableSql.ProtectInherited("environment_facts", "installations", "installation_id"));
            migrationBuilder.Sql(ScopedTableSql.AppendOnly("environment_facts"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE aftory.sources SET allowed_kinds = array_remove(allowed_kinds, 'environment');");
            migrationBuilder.DropCheckConstraint(name: "ck_sources_kinds", schema: "aftory", table: "sources");
            migrationBuilder.AddCheckConstraint(name: "ck_sources_kinds", schema: "aftory", table: "sources",
                sql: "allowed_kinds <@ ARRAY['runtime','offline-runtime','pipeline','download','manual','change','installed-base']::text[]");

            migrationBuilder.DropTable(
                name: "environment_facts",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "environment_settings",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "environment_components",
                schema: "aftory");

            migrationBuilder.DropColumn(
                name: "environment_sha256",
                schema: "aftory",
                table: "installation_imports");

            migrationBuilder.Sql(ScopedTableSql.DropInherited("environment_facts"));
        }
    }
}
