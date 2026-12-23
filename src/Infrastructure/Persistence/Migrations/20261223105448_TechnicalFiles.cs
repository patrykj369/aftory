// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TechnicalFiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "technical_documents",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    release_id = table.Column<Guid>(type: "uuid", nullable: true),
                    kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    form = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    file_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    file_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    file_size = table.Column<long>(type: "bigint", nullable: true),
                    url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    document_date = table.Column<DateOnly>(type: "date", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_technical_documents", x => x.id);
                    table.CheckConstraint("ck_technical_documents_file", "(form = 'file') = (file_sha256 IS NOT NULL AND file_name IS NOT NULL AND file_size IS NOT NULL)");
                    table.CheckConstraint("ck_technical_documents_reason", "form IN ('file', 'link') OR note IS NOT NULL");
                    table.CheckConstraint("ck_technical_documents_url", "(form = 'link') = (url IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_technical_documents_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalSchema: "aftory",
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_technical_documents_releases_tenant_id_release_id",
                        columns: x => new { x.tenant_id, x.release_id },
                        principalSchema: "aftory",
                        principalTable: "releases",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "technical_files",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    release_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    language = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    manifest = table.Column<string>(type: "text", nullable: false),
                    manifest_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    files = table.Column<int>(type: "integer", nullable: false),
                    size = table.Column<long>(type: "bigint", nullable: false),
                    missing = table.Column<int>(type: "integer", nullable: false),
                    attention = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_technical_files", x => x.id);
                    table.CheckConstraint("ck_technical_files_sha256", "manifest_sha256 ~ '^[0-9a-f]{64}$'");
                    table.ForeignKey(
                        name: "FK_technical_files_releases_tenant_id_release_id",
                        columns: x => new { x.tenant_id, x.release_id },
                        principalSchema: "aftory",
                        principalTable: "releases",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_technical_documents_tenant_id_document_id_version",
                schema: "aftory",
                table: "technical_documents",
                columns: new[] { "tenant_id", "document_id", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_technical_documents_tenant_id_product_id",
                schema: "aftory",
                table: "technical_documents",
                columns: new[] { "tenant_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "IX_technical_documents_tenant_id_release_id",
                schema: "aftory",
                table: "technical_documents",
                columns: new[] { "tenant_id", "release_id" });

            migrationBuilder.CreateIndex(
                name: "IX_technical_files_tenant_id_release_id_number",
                schema: "aftory",
                table: "technical_files",
                columns: new[] { "tenant_id", "release_id", "number" },
                unique: true);

            // Versions of documents and created packages are history (docs/83, docs/47 §8): a change is a new row.
            migrationBuilder.Sql("""
                ALTER TABLE aftory.technical_documents ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.technical_documents
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                CREATE TRIGGER technical_documents_immutable
                    BEFORE UPDATE OR DELETE ON aftory.technical_documents
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER technical_documents_no_truncate
                    BEFORE TRUNCATE ON aftory.technical_documents
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                ALTER TABLE aftory.technical_files ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.technical_files
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                CREATE TRIGGER technical_files_immutable
                    BEFORE UPDATE OR DELETE ON aftory.technical_files
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER technical_files_no_truncate
                    BEFORE TRUNCATE ON aftory.technical_files
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS technical_documents_no_truncate ON aftory.technical_documents;
                DROP TRIGGER IF EXISTS technical_documents_immutable ON aftory.technical_documents;
                DROP TRIGGER IF EXISTS technical_files_no_truncate ON aftory.technical_files;
                DROP TRIGGER IF EXISTS technical_files_immutable ON aftory.technical_files;
                """);

            migrationBuilder.DropTable(
                name: "technical_documents",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "technical_files",
                schema: "aftory");
        }
    }
}
