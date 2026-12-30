// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <summary>What customers said about a known issue on one installation (PSCP-181, docs/114 §7): written once, never changed.</summary>
    public partial class KnownIssueStatements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "known_issue_statements",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    issue_id = table.Column<Guid>(type: "uuid", nullable: false),
                    installation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    stated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    source = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    release_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_by = table.Column<Guid>(type: "uuid", nullable: true),
                    product_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_known_issue_statements", x => x.id);
                    table.ForeignKey(
                        name: "FK_known_issue_statements_installations_tenant_id_installation~",
                        columns: x => new { x.tenant_id, x.installation_id },
                        principalSchema: "aftory",
                        principalTable: "installations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_known_issue_statements_known_issues_tenant_id_issue_id",
                        columns: x => new { x.tenant_id, x.issue_id },
                        principalSchema: "aftory",
                        principalTable: "known_issues",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_known_issue_statements_tenant_id_installation_id",
                schema: "aftory",
                table: "known_issue_statements",
                columns: new[] { "tenant_id", "installation_id" });

            migrationBuilder.CreateIndex(
                name: "IX_known_issue_statements_tenant_id_issue_id_installation_id_s~",
                schema: "aftory",
                table: "known_issue_statements",
                columns: new[] { "tenant_id", "issue_id", "installation_id", "stated_at" });

            migrationBuilder.Sql(ScopedTableSql.ProtectInherited("known_issue_statements", "known_issues", "issue_id"));
            migrationBuilder.Sql(ScopedTableSql.AppendOnly("known_issue_statements"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "known_issue_statements",
                schema: "aftory");

            migrationBuilder.Sql(ScopedTableSql.DropInherited("known_issue_statements"));
        }
    }
}
