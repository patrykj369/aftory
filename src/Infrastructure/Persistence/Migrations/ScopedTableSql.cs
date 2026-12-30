// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The protection every table of an organisation gets, for the migrations of docs/114–116: the organisation's own rows
    /// only, and for people limited to products only theirs (docs/104 §2). Migrations that ran cannot change, so this text
    /// cannot either; a new rule needs a new helper.
    /// </summary>
    internal static class ScopedTableSql
    {
        private const string Tenant = "tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant())";
        private const string Product = "(SELECT aftory.session_all_products()) OR product_id = ANY ((SELECT aftory.session_products())::uuid[])";

        /// <summary>A table with its own <c>product_id</c>.</summary>
        public static string Protect(string table) => $"""
            ALTER TABLE aftory.{table} ENABLE ROW LEVEL SECURITY;
            CREATE POLICY tenant_isolation ON aftory.{table} USING ({Tenant}) WITH CHECK ({Tenant});
            CREATE POLICY product_scope ON aftory.{table} AS RESTRICTIVE USING ({Product}) WITH CHECK ({Product});
            """;

        /// <summary>A table whose <c>product_id</c> a trigger copies from its parent.</summary>
        public static string ProtectInherited(string table, string parent, string key) => $"""
            CREATE FUNCTION aftory.{table}_product() RETURNS trigger
            LANGUAGE plpgsql AS $$
            BEGIN
                SELECT p.product_id INTO NEW.product_id FROM aftory.{parent} p WHERE p.tenant_id = NEW.tenant_id AND p.id = NEW.{key};
                RETURN NEW;
            END;
            $$;
            CREATE TRIGGER {table}_product BEFORE INSERT OR UPDATE OF product_id, {key} ON aftory.{table}
                FOR EACH ROW EXECUTE FUNCTION aftory.{table}_product();
            {Protect(table)}
            """;

        /// <summary>A table everybody in the organisation may read.</summary>
        public static string ProtectShared(string table) => $"""
            ALTER TABLE aftory.{table} ENABLE ROW LEVEL SECURITY;
            CREATE POLICY tenant_isolation ON aftory.{table} USING ({Tenant}) WITH CHECK ({Tenant});
            """;

        /// <summary>Rows are written once: no change, no removal.</summary>
        public static string AppendOnly(string table) => $"""
            CREATE TRIGGER {table}_append_only BEFORE UPDATE OR DELETE ON aftory.{table}
                FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
            CREATE TRIGGER {table}_no_truncate BEFORE TRUNCATE ON aftory.{table}
                FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
            """;

        /// <summary>Rows are never removed, and the named columns never change.</summary>
        public static string FixedColumns(string table, params string[] columns) => $"""
            CREATE TRIGGER {table}_no_delete BEFORE DELETE OR TRUNCATE ON aftory.{table}
                FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
            CREATE TRIGGER {table}_identity BEFORE UPDATE ON aftory.{table}
                FOR EACH ROW EXECUTE FUNCTION aftory.guard_identity_columns({string.Join(", ", columns.Select(c => $"'{c}'"))});
            """;

        public static string DropInherited(string table) => $"DROP FUNCTION aftory.{table}_product();";
    }
}
