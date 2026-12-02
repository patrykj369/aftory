// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Campaigns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "campaigns",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vulnerability_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    owner_ref = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    target_release_id = table.Column<Guid>(type: "uuid", nullable: true),
                    due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    scope_revision = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_campaigns", x => x.id);
                    table.UniqueConstraint("AK_campaigns_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "FK_campaigns_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalSchema: "aftory",
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_campaigns_releases_tenant_id_target_release_id",
                        columns: x => new { x.tenant_id, x.target_release_id },
                        principalSchema: "aftory",
                        principalTable: "releases",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_campaigns_vulnerabilities_tenant_id_vulnerability_id",
                        columns: x => new { x.tenant_id, x.vulnerability_id },
                        principalSchema: "aftory",
                        principalTable: "vulnerabilities",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "campaign_installations",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    installation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    inclusion_reason = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    included_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    included_in_revision = table.Column<int>(type: "integer", nullable: false),
                    excluded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    exclusion_reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_campaign_installations", x => x.id);
                    table.ForeignKey(
                        name: "FK_campaign_installations_campaigns_tenant_id_campaign_id",
                        columns: x => new { x.tenant_id, x.campaign_id },
                        principalSchema: "aftory",
                        principalTable: "campaigns",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_campaign_installations_installations_tenant_id_installation~",
                        columns: x => new { x.tenant_id, x.installation_id },
                        principalSchema: "aftory",
                        principalTable: "installations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "campaign_scope_events",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    action = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    installation_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: true),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_campaign_scope_events", x => x.id);
                    table.ForeignKey(
                        name: "FK_campaign_scope_events_campaigns_tenant_id_campaign_id",
                        columns: x => new { x.tenant_id, x.campaign_id },
                        principalSchema: "aftory",
                        principalTable: "campaigns",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "campaign_tasks",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    installation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    owner_ref = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    result = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_campaign_tasks", x => x.id);
                    table.ForeignKey(
                        name: "FK_campaign_tasks_campaigns_tenant_id_campaign_id",
                        columns: x => new { x.tenant_id, x.campaign_id },
                        principalSchema: "aftory",
                        principalTable: "campaigns",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_campaign_tasks_installations_tenant_id_installation_id",
                        columns: x => new { x.tenant_id, x.installation_id },
                        principalSchema: "aftory",
                        principalTable: "installations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_campaign_installations_tenant_id_campaign_id_installation_id",
                schema: "aftory",
                table: "campaign_installations",
                columns: new[] { "tenant_id", "campaign_id", "installation_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_campaign_installations_tenant_id_installation_id",
                schema: "aftory",
                table: "campaign_installations",
                columns: new[] { "tenant_id", "installation_id" });

            migrationBuilder.CreateIndex(
                name: "IX_campaign_scope_events_tenant_id_campaign_id_revision",
                schema: "aftory",
                table: "campaign_scope_events",
                columns: new[] { "tenant_id", "campaign_id", "revision" });

            migrationBuilder.CreateIndex(
                name: "IX_campaign_tasks_tenant_id_campaign_id_created_at",
                schema: "aftory",
                table: "campaign_tasks",
                columns: new[] { "tenant_id", "campaign_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_campaign_tasks_tenant_id_installation_id",
                schema: "aftory",
                table: "campaign_tasks",
                columns: new[] { "tenant_id", "installation_id" });

            migrationBuilder.CreateIndex(
                name: "IX_campaigns_tenant_id_created_at",
                schema: "aftory",
                table: "campaigns",
                columns: new[] { "tenant_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_campaigns_tenant_id_target_release_id",
                schema: "aftory",
                table: "campaigns",
                columns: new[] { "tenant_id", "target_release_id" });

            migrationBuilder.CreateIndex(
                name: "IX_campaigns_tenant_id_vulnerability_id",
                schema: "aftory",
                table: "campaigns",
                columns: new[] { "tenant_id", "vulnerability_id" });

            migrationBuilder.CreateIndex(
                name: "ux_campaigns_running",
                schema: "aftory",
                table: "campaigns",
                columns: new[] { "tenant_id", "product_id", "vulnerability_id" },
                unique: true,
                filter: "status IN ('open', 'reopened')");

            // The scope history is what a report cites as "in scope at revision N" (FR-060); it is never rewritten.
            migrationBuilder.Sql("""
                CREATE TRIGGER campaign_scope_events_immutable
                    BEFORE UPDATE OR DELETE ON aftory.campaign_scope_events
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER campaign_scope_events_no_truncate
                    BEFORE TRUNCATE ON aftory.campaign_scope_events
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS campaign_scope_events_no_truncate ON aftory.campaign_scope_events;
                DROP TRIGGER IF EXISTS campaign_scope_events_immutable ON aftory.campaign_scope_events;
                """);

            migrationBuilder.DropTable(
                name: "campaign_installations",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "campaign_scope_events",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "campaign_tasks",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "campaigns",
                schema: "aftory");
        }
    }
}
