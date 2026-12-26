// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InvitedPeopleAndMailboxes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "email",
                schema: "aftory",
                table: "invitations",
                type: "character varying(254)",
                maxLength: 254,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "first_name",
                schema: "aftory",
                table: "invitations",
                type: "character varying(99)",
                maxLength: 99,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "last_name",
                schema: "aftory",
                table: "invitations",
                type: "character varying(99)",
                maxLength: 99,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "login",
                schema: "aftory",
                table: "invitations",
                type: "character varying(254)",
                maxLength: 254,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "organisation_mailboxes",
                schema: "aftory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    host = table.Column<string>(type: "character varying(253)", maxLength: 253, nullable: false),
                    port = table.Column<int>(type: "integer", nullable: false),
                    start_tls = table.Column<bool>(type: "boolean", nullable: false),
                    user_name = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    password_protected = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    from_address = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    from_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    reply_to = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_organisation_mailboxes", x => x.tenant_id);
                    table.CheckConstraint("ck_organisation_mailboxes_password", "password_protected IS NULL OR (start_tls AND user_name IS NOT NULL)");
                    table.CheckConstraint("ck_organisation_mailboxes_port", "port BETWEEN 1 AND 65535");
                    table.ForeignKey(
                        name: "FK_organisation_mailboxes_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "aftory",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_invitations_person",
                schema: "aftory",
                table: "invitations",
                sql: "num_nonnulls(first_name, last_name, email, login) IN (0, 4)");

            // Tenant isolation like every tenant table (PSCP-158).
            migrationBuilder.Sql("""
                ALTER TABLE aftory.organisation_mailboxes ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.organisation_mailboxes
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "organisation_mailboxes",
                schema: "aftory");

            migrationBuilder.DropCheckConstraint(
                name: "ck_invitations_person",
                schema: "aftory",
                table: "invitations");

            migrationBuilder.DropColumn(
                name: "email",
                schema: "aftory",
                table: "invitations");

            migrationBuilder.DropColumn(
                name: "first_name",
                schema: "aftory",
                table: "invitations");

            migrationBuilder.DropColumn(
                name: "last_name",
                schema: "aftory",
                table: "invitations");

            migrationBuilder.DropColumn(
                name: "login",
                schema: "aftory",
                table: "invitations");
        }
    }
}
