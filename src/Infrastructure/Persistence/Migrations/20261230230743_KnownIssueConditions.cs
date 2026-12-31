// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <summary>Conditions of a known issue on the environment (PSCP-183, docs/114 §4.3); like the rest of a revision they never change.</summary>
    public partial class KnownIssueConditions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "conditions",
                schema: "aftory",
                table: "known_issue_revisions",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'::jsonb");

            migrationBuilder.Sql("DROP TRIGGER known_issue_revisions_identity ON aftory.known_issue_revisions; DROP TRIGGER known_issue_revisions_no_delete ON aftory.known_issue_revisions;");
            migrationBuilder.Sql(ScopedTableSql.FixedColumns("known_issue_revisions", "id", "tenant_id", "issue_id", "number", "category", "severity", "title", "symptoms", "business_impact", "workaround", "workaround_text", "component_purls", "related_issue_ids", "condition_note", "conditions", "created_at", "created_by"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER known_issue_revisions_identity ON aftory.known_issue_revisions; DROP TRIGGER known_issue_revisions_no_delete ON aftory.known_issue_revisions;");
            migrationBuilder.Sql(ScopedTableSql.FixedColumns("known_issue_revisions", "id", "tenant_id", "issue_id", "number", "category", "severity", "title", "symptoms", "business_impact", "workaround", "workaround_text", "component_purls", "related_issue_ids", "condition_note", "created_at", "created_by"));

            migrationBuilder.DropColumn(
                name: "conditions",
                schema: "aftory",
                table: "known_issue_revisions");
        }
    }
}
