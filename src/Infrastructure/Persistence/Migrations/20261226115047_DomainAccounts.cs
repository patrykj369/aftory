// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DomainAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "domain_account",
                schema: "aftory",
                table: "local_accounts",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_local_accounts_one_way",
                schema: "aftory",
                table: "local_accounts",
                sql: "password_hash IS NULL OR domain_account IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_local_accounts_one_way",
                schema: "aftory",
                table: "local_accounts");

            migrationBuilder.DropColumn(
                name: "domain_account",
                schema: "aftory",
                table: "local_accounts");
        }
    }
}
