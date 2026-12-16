// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OfflineReportKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "credential_id",
                schema: "aftory",
                table: "observations",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "offline_key_id",
                schema: "aftory",
                table: "observations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "submitted_by",
                schema: "aftory",
                table: "observations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "signed_offline_reports",
                schema: "aftory",
                table: "evidence_policies",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "offline_report_keys",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    algorithm = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    public_key = table.Column<byte[]>(type: "bytea", nullable: false),
                    fingerprint = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    retired_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    retired_by = table.Column<Guid>(type: "uuid", nullable: true),
                    accept_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revoked_by = table.Column<Guid>(type: "uuid", nullable: true),
                    revoke_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    last_used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_offline_report_keys", x => x.id);
                    table.UniqueConstraint("AK_offline_report_keys_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_offline_report_keys_algorithm", "algorithm = 'ecdsa-p256-sha256'");
                    table.CheckConstraint("ck_offline_report_keys_fingerprint", "fingerprint ~ '^[0-9a-f]{64}$'");
                    table.CheckConstraint("ck_offline_report_keys_status", "(status = 'active' AND retired_at IS NULL AND revoked_at IS NULL) OR (status = 'retired' AND retired_at IS NOT NULL AND accept_until IS NOT NULL AND revoked_at IS NULL) OR (status = 'revoked' AND revoked_at IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_offline_report_keys_sources_tenant_id_source_id",
                        columns: x => new { x.tenant_id, x.source_id },
                        principalSchema: "aftory",
                        principalTable: "sources",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_observations_tenant_id_offline_key_id",
                schema: "aftory",
                table: "observations",
                columns: new[] { "tenant_id", "offline_key_id" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_observations_offline_signed",
                schema: "aftory",
                table: "observations",
                sql: "offline_key_id IS NULL OR kind = 'offline-runtime'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_observations_sender",
                schema: "aftory",
                table: "observations",
                sql: "(credential_id IS NULL) <> (offline_key_id IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_offline_report_keys_tenant_id_fingerprint",
                schema: "aftory",
                table: "offline_report_keys",
                columns: new[] { "tenant_id", "fingerprint" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_offline_report_keys_tenant_id_source_id",
                schema: "aftory",
                table: "offline_report_keys",
                columns: new[] { "tenant_id", "source_id" });

            migrationBuilder.AddForeignKey(
                name: "FK_observations_offline_report_keys_tenant_id_offline_key_id",
                schema: "aftory",
                table: "observations",
                columns: new[] { "tenant_id", "offline_key_id" },
                principalSchema: "aftory",
                principalTable: "offline_report_keys",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Restrict);

            // Tenant isolation like every tenant table; a key is never deleted, because observations name it (PSCP-062).
            migrationBuilder.Sql("""
                ALTER TABLE aftory.offline_report_keys ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.offline_report_keys
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                CREATE TRIGGER offline_report_keys_no_delete
                    BEFORE DELETE ON aftory.offline_report_keys
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER offline_report_keys_no_truncate
                    BEFORE TRUNCATE ON aftory.offline_report_keys
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS offline_report_keys_no_truncate ON aftory.offline_report_keys;
                DROP TRIGGER IF EXISTS offline_report_keys_no_delete ON aftory.offline_report_keys;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_observations_offline_report_keys_tenant_id_offline_key_id",
                schema: "aftory",
                table: "observations");

            migrationBuilder.DropTable(
                name: "offline_report_keys",
                schema: "aftory");

            migrationBuilder.DropIndex(
                name: "IX_observations_tenant_id_offline_key_id",
                schema: "aftory",
                table: "observations");

            migrationBuilder.DropCheckConstraint(
                name: "ck_observations_offline_signed",
                schema: "aftory",
                table: "observations");

            migrationBuilder.DropCheckConstraint(
                name: "ck_observations_sender",
                schema: "aftory",
                table: "observations");

            migrationBuilder.DropColumn(
                name: "offline_key_id",
                schema: "aftory",
                table: "observations");

            migrationBuilder.DropColumn(
                name: "submitted_by",
                schema: "aftory",
                table: "observations");

            migrationBuilder.DropColumn(
                name: "signed_offline_reports",
                schema: "aftory",
                table: "evidence_policies");

            migrationBuilder.AlterColumn<Guid>(
                name: "credential_id",
                schema: "aftory",
                table: "observations",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
