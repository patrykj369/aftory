// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CustomerEvidencePacks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "customer_evidence_packs",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaigns = table.Column<int>(type: "integer", nullable: false),
                    installations = table.Column<int>(type: "integer", nullable: false),
                    content = table.Column<string>(type: "text", nullable: false),
                    content_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_customer_evidence_packs", x => x.id);
                    table.UniqueConstraint("AK_customer_evidence_packs_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_customer_evidence_packs_sha256", "content_sha256 ~ '^[0-9a-f]{64}$'");
                    table.ForeignKey(
                        name: "FK_customer_evidence_packs_customers_tenant_id_customer_id",
                        columns: x => new { x.tenant_id, x.customer_id },
                        principalSchema: "aftory",
                        principalTable: "customers",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_customer_evidence_packs_tenant_id_customer_id_created_at",
                schema: "aftory",
                table: "customer_evidence_packs",
                columns: new[] { "tenant_id", "customer_id", "created_at" });

            // A pack is a snapshot handed to a customer; it never changes (docs/53, docs/47 §5).
            migrationBuilder.Sql("""
                ALTER TABLE aftory.customer_evidence_packs ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.customer_evidence_packs
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                CREATE TRIGGER customer_evidence_packs_immutable
                    BEFORE UPDATE OR DELETE ON aftory.customer_evidence_packs
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER customer_evidence_packs_no_truncate
                    BEFORE TRUNCATE ON aftory.customer_evidence_packs
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS customer_evidence_packs_no_truncate ON aftory.customer_evidence_packs;
                DROP TRIGGER IF EXISTS customer_evidence_packs_immutable ON aftory.customer_evidence_packs;
                """);

            migrationBuilder.DropTable(
                name: "customer_evidence_packs",
                schema: "aftory");
        }
    }
}
