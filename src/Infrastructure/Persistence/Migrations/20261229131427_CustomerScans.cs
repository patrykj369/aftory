// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// PSCP-169 (docs/112): vulnerability lists that customers found with their own scanners, and the replies to them. A reply
    /// is what the customer was told, so it is written once; a list may be taken away until it is answered.
    /// </summary>
    public partial class CustomerScans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "customer_scans",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: true),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    format = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    scanner = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    scanned_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    document_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    rows = table.Column<string>(type: "jsonb", nullable: false),
                    row_count = table.Column<int>(type: "integer", nullable: false),
                    skipped_rows = table.Column<int>(type: "integer", nullable: false),
                    notes = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_customer_scans", x => x.id);
                    table.UniqueConstraint("AK_customer_scans_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_customer_scans_rows", "row_count >= 1 AND skipped_rows >= 0");
                    table.ForeignKey(
                        name: "FK_customer_scans_customers_tenant_id_customer_id",
                        columns: x => new { x.tenant_id, x.customer_id },
                        principalSchema: "aftory",
                        principalTable: "customers",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_customer_scans_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalSchema: "aftory",
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "customer_scan_replies",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    scan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    answers = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_customer_scan_replies", x => x.id);
                    table.ForeignKey(
                        name: "FK_customer_scan_replies_customer_scans_tenant_id_scan_id",
                        columns: x => new { x.tenant_id, x.scan_id },
                        principalSchema: "aftory",
                        principalTable: "customer_scans",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_customer_scan_replies_tenant_id_scan_id_number",
                schema: "aftory",
                table: "customer_scan_replies",
                columns: new[] { "tenant_id", "scan_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_customer_scans_tenant_id_created_at",
                schema: "aftory",
                table: "customer_scans",
                columns: new[] { "tenant_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_scans_tenant_id_customer_id",
                schema: "aftory",
                table: "customer_scans",
                columns: new[] { "tenant_id", "customer_id" });

            migrationBuilder.CreateIndex(
                name: "IX_customer_scans_tenant_id_product_id",
                schema: "aftory",
                table: "customer_scans",
                columns: new[] { "tenant_id", "product_id" });

            // A list speaks of everything a customer runs, so people limited to some products see none of it (docs/104).
            foreach (var table in new[] { "customer_scans", "customer_scan_replies" })
            {
                migrationBuilder.Sql($"""
                    CREATE TRIGGER {table}_no_truncate
                        BEFORE TRUNCATE ON aftory.{table}
                        FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                    ALTER TABLE aftory.{table} ENABLE ROW LEVEL SECURITY;
                    CREATE POLICY tenant_isolation ON aftory.{table}
                        USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                        WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                    CREATE POLICY product_scope ON aftory.{table} AS RESTRICTIVE
                        USING ((SELECT aftory.session_all_products())) WITH CHECK ((SELECT aftory.session_all_products()));
                    """);
            }

            migrationBuilder.Sql("""
                CREATE TRIGGER customer_scan_replies_append_only
                    BEFORE UPDATE OR DELETE ON aftory.customer_scan_replies
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "customer_scan_replies",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "customer_scans",
                schema: "aftory");
        }
    }
}
