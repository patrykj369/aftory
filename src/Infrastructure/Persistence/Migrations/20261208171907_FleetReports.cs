// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FleetReports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "fleet_report_schedules",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: true),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    cadence = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    time_of_day = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    day_of_week = table.Column<int>(type: "integer", nullable: true),
                    day_of_month = table.Column<int>(type: "integer", nullable: true),
                    time_zone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    next_run_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_fleet_report_schedules", x => x.id);
                    table.UniqueConstraint("AK_fleet_report_schedules_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_fleet_report_schedules_day_of_month", "day_of_month IS NULL OR day_of_month BETWEEN 1 AND 28");
                    table.CheckConstraint("ck_fleet_report_schedules_day_of_week", "day_of_week IS NULL OR day_of_week BETWEEN 1 AND 7");
                    table.ForeignKey(
                        name: "FK_fleet_report_schedules_customers_tenant_id_customer_id",
                        columns: x => new { x.tenant_id, x.customer_id },
                        principalSchema: "aftory",
                        principalTable: "customers",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_fleet_report_schedules_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalSchema: "aftory",
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "fleet_reports",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    schedule_id = table.Column<Guid>(type: "uuid", nullable: true),
                    scheduled_for = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    product_id = table.Column<Guid>(type: "uuid", nullable: true),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: true),
                    trigger = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    installations = table.Column<int>(type: "integer", nullable: false),
                    truncated = table.Column<bool>(type: "boolean", nullable: false),
                    nodes_in_scope = table.Column<int>(type: "integer", nullable: false),
                    nodes_fresh = table.Column<int>(type: "integer", nullable: false),
                    not_fresh = table.Column<int>(type: "integer", nullable: false),
                    update_overdue = table.Column<int>(type: "integer", nullable: false),
                    update_due = table.Column<int>(type: "integer", nullable: false),
                    update_unknown = table.Column<int>(type: "integer", nullable: false),
                    support_eol = table.Column<int>(type: "integer", nullable: false),
                    divergent = table.Column<int>(type: "integer", nullable: false),
                    evidence_policy_revision = table.Column<int>(type: "integer", nullable: false),
                    evaluated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    content = table.Column<string>(type: "text", nullable: false),
                    content_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_fleet_reports", x => x.id);
                    table.CheckConstraint("ck_fleet_reports_trigger", "(trigger = 'schedule' AND schedule_id IS NOT NULL AND scheduled_for IS NOT NULL) OR (trigger = 'manual' AND schedule_id IS NULL)");
                    table.ForeignKey(
                        name: "FK_fleet_reports_fleet_report_schedules_tenant_id_schedule_id",
                        columns: x => new { x.tenant_id, x.schedule_id },
                        principalSchema: "aftory",
                        principalTable: "fleet_report_schedules",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_fleet_report_schedules_active_next_run_at",
                schema: "aftory",
                table: "fleet_report_schedules",
                columns: new[] { "active", "next_run_at" });

            migrationBuilder.CreateIndex(
                name: "IX_fleet_report_schedules_tenant_id_customer_id",
                schema: "aftory",
                table: "fleet_report_schedules",
                columns: new[] { "tenant_id", "customer_id" });

            migrationBuilder.CreateIndex(
                name: "IX_fleet_report_schedules_tenant_id_product_id",
                schema: "aftory",
                table: "fleet_report_schedules",
                columns: new[] { "tenant_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "IX_fleet_reports_tenant_id_created_at",
                schema: "aftory",
                table: "fleet_reports",
                columns: new[] { "tenant_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_fleet_reports_tenant_id_schedule_id_scheduled_for",
                schema: "aftory",
                table: "fleet_reports",
                columns: new[] { "tenant_id", "schedule_id", "scheduled_for" },
                unique: true,
                filter: "schedule_id IS NOT NULL");

            // Snapshots are history (FR-029): never changed, never deleted.
            migrationBuilder.Sql("""
                CREATE TRIGGER fleet_reports_immutable
                    BEFORE UPDATE OR DELETE ON aftory.fleet_reports
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER fleet_reports_no_truncate
                    BEFORE TRUNCATE ON aftory.fleet_reports
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS fleet_reports_no_truncate ON aftory.fleet_reports;
                DROP TRIGGER IF EXISTS fleet_reports_immutable ON aftory.fleet_reports;
                """);

            migrationBuilder.DropTable(
                name: "fleet_reports",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "fleet_report_schedules",
                schema: "aftory");
        }
    }
}
