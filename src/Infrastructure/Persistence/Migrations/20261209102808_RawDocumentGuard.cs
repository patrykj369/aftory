// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// PSCP-050 (T-SEC-03): the metadata of stored originals (SBOMs, finding reports, installation files) is
    /// written once and never changed, like the files themselves. Until now only the application kept to that.
    /// </summary>
    public partial class RawDocumentGuard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE TRIGGER raw_documents_immutable
                    BEFORE UPDATE OR DELETE ON aftory.raw_documents
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER raw_documents_no_truncate
                    BEFORE TRUNCATE ON aftory.raw_documents
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS raw_documents_no_truncate ON aftory.raw_documents;
                DROP TRIGGER IF EXISTS raw_documents_immutable ON aftory.raw_documents;
                """);
        }
    }
}
