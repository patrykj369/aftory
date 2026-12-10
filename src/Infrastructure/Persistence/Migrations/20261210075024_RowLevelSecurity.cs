// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// PSCP-059 (owner decision 2026-12-09, docs/17 §2): row-level security on every table with tenant_id, as a second
    /// barrier behind the application's tenant filter. A row is visible and writable only when its tenant_id equals the
    /// session's aftory.tenant_id (set by TenantSession from the request or job scope), or inside an explicit
    /// cross-tenant section (aftory.cross_tenant = 'on'). No setting means no rows: fail closed. Where tenant_id may be
    /// NULL (instance events in the audit log such as a sign-in), rows without a tenant belong to nobody and stay
    /// writable; the application's own filter still never shows them inside an organisation.
    /// The policies bind the runtime roles (aftory_api, aftory_worker, members of aftory_app, created by
    /// "Aftory.Api migrate"); the owner role that runs migrations bypasses them as table owner, which is why the
    /// runtime must never connect as the owner (the readiness check refuses that in Production).
    /// The settings are read once per statement (scalar sub-selects become init plans), not once per row.
    /// </summary>
    public partial class RowLevelSecurity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE FUNCTION aftory.session_tenant() RETURNS uuid
                LANGUAGE sql STABLE AS $$ SELECT NULLIF(current_setting('aftory.tenant_id', true), '')::uuid $$;

                CREATE FUNCTION aftory.session_cross_tenant() RETURNS boolean
                LANGUAGE sql STABLE AS $$ SELECT coalesce(current_setting('aftory.cross_tenant', true), '') = 'on' $$;

                DO $$
                DECLARE t record;
                BEGIN
                    FOR t IN SELECT c.table_name, c.is_nullable = 'YES' AS instance_rows FROM information_schema.columns c
                               JOIN information_schema.tables x ON x.table_schema = c.table_schema AND x.table_name = c.table_name
                              WHERE c.table_schema = 'aftory' AND c.column_name = 'tenant_id' AND x.table_type = 'BASE TABLE'
                              ORDER BY c.table_name
                    LOOP
                        EXECUTE format('ALTER TABLE aftory.%I ENABLE ROW LEVEL SECURITY', t.table_name);
                        EXECUTE format(
                            'CREATE POLICY tenant_isolation ON aftory.%I USING (%s) WITH CHECK (%s)', t.table_name,
                            'tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant())'
                                || CASE WHEN t.instance_rows THEN ' OR tenant_id IS NULL' ELSE '' END,
                            'tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant())'
                                || CASE WHEN t.instance_rows THEN ' OR tenant_id IS NULL' ELSE '' END);
                    END LOOP;
                END;
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                DECLARE t record;
                BEGIN
                    FOR t IN SELECT tablename FROM pg_policies WHERE schemaname = 'aftory' AND policyname = 'tenant_isolation'
                    LOOP
                        EXECUTE format('DROP POLICY tenant_isolation ON aftory.%I', t.tablename);
                        EXECUTE format('ALTER TABLE aftory.%I DISABLE ROW LEVEL SECURITY', t.tablename);
                    END LOOP;
                END;
                $$;
                DROP FUNCTION aftory.session_cross_tenant();
                DROP FUNCTION aftory.session_tenant();
                """);
        }
    }
}
