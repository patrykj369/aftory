// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ProductScope : Migration
    {
        /// <summary>Tables that get the product from their parent row, parents first: table, parent, and the column that names the parent.</summary>
        private static readonly (string Table, string Parent, string Key)[] Inherited =
        [
            ("advisory_matches", "releases", "release_id"),
            ("assessments", "releases", "release_id"),
            ("dependency_track_mappings", "releases", "release_id"),
            ("finding_imports", "releases", "release_id"),
            ("findings", "releases", "release_id"),
            ("release_artifacts", "releases", "release_id"),
            ("sbom_imports", "releases", "release_id"),
            ("sbom_revisions", "releases", "release_id"),
            ("technical_files", "releases", "release_id"),
            ("vex_imports", "releases", "release_id"),
            ("fleet_evaluations", "installations", "installation_id"),
            ("installed_base_events", "installations", "installation_id"),
            ("nodes", "installations", "installation_id"),
            ("observations", "installations", "installation_id"),
            ("source_scope", "installations", "installation_id"),
            ("topology_observations", "installations", "installation_id"),
            ("campaign_communications", "campaigns", "campaign_id"),
            ("campaign_exceptions", "campaigns", "campaign_id"),
            ("campaign_installations", "campaigns", "campaign_id"),
            ("campaign_plans", "campaigns", "campaign_id"),
            ("campaign_reports", "campaigns", "campaign_id"),
            ("campaign_scope_events", "campaigns", "campaign_id"),
            ("campaign_status_events", "campaigns", "campaign_id"),
            ("campaign_tasks", "campaigns", "campaign_id"),
            ("jira_links", "campaigns", "campaign_id"),
            ("alert_deliveries", "security_alerts", "alert_id"),
            ("alert_flow_runs", "security_alerts", "alert_id"),
            ("security_alert_events", "security_alerts", "alert_id"),
            ("communication_deliveries", "customer_communications", "communication_id"),
            ("communication_events", "customer_communications", "communication_id"),
            ("communication_revisions", "customer_communications", "communication_id"),
            ("cra_steps", "cra_cases", "case_id"),
            ("public_advisory_versions", "public_advisories", "advisory_id"),
            ("advisory_match_events", "advisory_matches", "match_id"),
            ("dependency_track_syncs", "dependency_track_mappings", "mapping_id"),
            ("finding_observations", "findings", "finding_id"),
            ("sbom_components", "sbom_revisions", "revision_id"),
            ("sbom_platform_components", "sbom_revisions", "revision_id"),
            ("sbom_platform_reads", "sbom_revisions", "revision_id"),
            ("node_evaluations", "nodes", "node_id"),
            ("source_node_identities", "nodes", "node_id"),
            ("observation_recognitions", "observations", "observation_id"),
            ("topology_observation_nodes", "topology_observations", "observation_id"),
            ("report_evaluations", "campaign_reports", "report_id"),
            ("jira_issue_observations", "jira_links", "link_id"),
        ];

        /// <summary>Tables that name the product themselves.</summary>
        private static readonly string[] Own =
        [
            "campaigns", "cra_cases", "customer_communications", "fleet_report_schedules", "fleet_reports", "installations",
            "public_advisories", "release_lifecycle_policies", "releases", "security_alerts", "technical_documents",
        ];

        /// <summary>Tables that only a member without a limit may use. audit_events is one of them, but everybody writes to it.</summary>
        private static readonly string[] Unrestricted =
        [
            "company_plans", "customer_access_links", "customer_evidence_packs", "idp_role_mappings", "installation_imports", "invitations",
            "vulnerability_report_steps", "vulnerability_reporter_contacts", "vulnerability_reports",
        ];

        /// <summary>Tables with a rule of their own, written out below.</summary>
        private static readonly string[] Related =
        [
            "audit_events", "products", "catalog_action_revisions", "catalog_actions", "customer_security_contacts", "customers",
            "planning_constraints", "vulnerabilities", "vulnerability_identities",
        ];

        /// <summary>A record keeps its product, because the rows below it carry a copy: table and the columns that decide it.</summary>
        private static readonly (string Table, string Columns)[] Fixed =
        [
            ("campaigns", "'product_id'"),
            ("security_alerts", "'product_id'"),
            ("customer_communications", "'product_id'"),
            ("public_advisories", "'product_id'"),
            ("dependency_track_mappings", "'release_id'"),
            ("jira_links", "'campaign_id'"),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "vex_imports",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "topology_observations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "topology_observation_nodes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "technical_files",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "source_scope",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "source_node_identities",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "security_alert_events",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "sbom_revisions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "sbom_platform_reads",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "sbom_platform_components",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "sbom_imports",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "sbom_components",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "report_evaluations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "release_artifacts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "public_advisory_versions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "observations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "observation_recognitions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "nodes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "node_evaluations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "jira_links",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "jira_issue_observations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid[]>(
                name: "product_ids",
                schema: "aftory",
                table: "invitations",
                type: "uuid[]",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "installed_base_events",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "fleet_evaluations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "findings",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "finding_observations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "finding_imports",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "dependency_track_syncs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "dependency_track_mappings",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "cra_steps",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "communication_revisions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "communication_events",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "communication_deliveries",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "campaign_tasks",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "campaign_status_events",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "campaign_scope_events",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "campaign_reports",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "campaign_plans",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "campaign_installations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "campaign_exceptions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "campaign_communications",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "assessments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "alert_flow_runs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "alert_deliveries",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid[]>(
                name: "product_ids",
                schema: "aftory",
                table: "ai_tasks",
                type: "uuid[]",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "advisory_matches",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "product_id",
                schema: "aftory",
                table: "advisory_match_events",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "member_products",
                schema: "aftory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_member_products", x => new { x.tenant_id, x.user_id, x.product_id });
                    table.ForeignKey(
                        name: "FK_member_products_memberships_tenant_id_user_id",
                        columns: x => new { x.tenant_id, x.user_id },
                        principalSchema: "aftory",
                        principalTable: "memberships",
                        principalColumns: new[] { "tenant_id", "user_id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_member_products_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalSchema: "aftory",
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_invitations_products",
                schema: "aftory",
                table: "invitations",
                sql: "product_ids IS NULL OR cardinality(product_ids) > 0");

            migrationBuilder.CreateIndex(
                name: "IX_member_products_tenant_id_product_id",
                schema: "aftory",
                table: "member_products",
                columns: new[] { "tenant_id", "product_id" });

            // A history entry goes in after its installation, whose product it takes over.
            migrationBuilder.AddForeignKey(
                name: "FK_installed_base_events_installations_tenant_id_installation_~",
                schema: "aftory",
                table: "installed_base_events",
                columns: new[] { "tenant_id", "installation_id" },
                principalSchema: "aftory",
                principalTable: "installations",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Restrict);

            // The product limit of a member (PSCP-149, docs/104). TenantSession sets aftory.products to 'all' or to the ids;
            // a session that set nothing sees no product at all.
            migrationBuilder.Sql("""
                CREATE FUNCTION aftory.session_all_products() RETURNS boolean
                LANGUAGE sql STABLE AS $$
                    SELECT coalesce(current_setting('aftory.products', true), '') = 'all' OR aftory.session_cross_tenant()
                $$;
                CREATE FUNCTION aftory.session_products() RETURNS uuid[]
                LANGUAGE sql STABLE AS $$
                    SELECT CASE WHEN coalesce(current_setting('aftory.products', true), '') IN ('', 'all') THEN '{}'::uuid[]
                        ELSE string_to_array(current_setting('aftory.products', true), ',')::uuid[] END
                $$;
                ALTER TABLE aftory.member_products ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON aftory.member_products
                    USING (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()))
                    WITH CHECK (tenant_id = (SELECT aftory.session_tenant()) OR (SELECT aftory.session_cross_tenant()));
                """);

            foreach (var (table, columns) in Fixed)
            {
                migrationBuilder.Sql($"""
                    CREATE TRIGGER {table}_product_fixed BEFORE UPDATE ON aftory.{table}
                        FOR EACH ROW EXECUTE FUNCTION aftory.guard_identity_columns({columns});
                    """);
            }

            // Existing rows get the product here, once; append-only guards stand aside for this copy only, in the same transaction.
            foreach (var (table, parent, key) in Inherited)
            {
                migrationBuilder.Sql($"""
                    ALTER TABLE aftory.{table} DISABLE TRIGGER USER;
                    UPDATE aftory.{table} t SET product_id = p.product_id
                        FROM aftory.{parent} p WHERE p.tenant_id = t.tenant_id AND p.id = t.{key};
                    ALTER TABLE aftory.{table} ENABLE TRIGGER USER;
                    CREATE FUNCTION aftory.{table}_product() RETURNS trigger
                    LANGUAGE plpgsql AS $$
                    BEGIN
                        SELECT p.product_id INTO NEW.product_id FROM aftory.{parent} p WHERE p.tenant_id = NEW.tenant_id AND p.id = NEW.{key};
                        RETURN NEW;
                    END;
                    $$;
                    CREATE TRIGGER {table}_product BEFORE INSERT OR UPDATE OF product_id, {key} ON aftory.{table}
                        FOR EACH ROW EXECUTE FUNCTION aftory.{table}_product();
                    """);
            }

            foreach (var (table, column) in Own.Concat(Inherited.Select(t => t.Table)).Select(t => (t, "product_id")).Append(("products", "id")))
            {
                migrationBuilder.Sql($"""
                    CREATE POLICY product_scope ON aftory.{table} AS RESTRICTIVE
                        USING ((SELECT aftory.session_all_products()) OR {column} = ANY ((SELECT aftory.session_products())::uuid[]))
                        WITH CHECK ((SELECT aftory.session_all_products()) OR {column} = ANY ((SELECT aftory.session_products())::uuid[]));
                    """);
            }

            foreach (var table in Unrestricted)
            {
                migrationBuilder.Sql($"""
                    CREATE POLICY product_scope ON aftory.{table} AS RESTRICTIVE
                        USING ((SELECT aftory.session_all_products())) WITH CHECK ((SELECT aftory.session_all_products()));
                    """);
            }

            // What a limited member sees because something of theirs refers to it. The vulnerabilities come from a function that
            // reads as the owner: it answers with ids only, for the session's own organisation and products. A CVE and a GHSA
            // confirmed as one vulnerability are visible together.
            migrationBuilder.Sql("""
                CREATE FUNCTION aftory.vulnerabilities_in_scope() RETURNS SETOF uuid
                LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
                    WITH named AS (
                        SELECT vulnerability_id FROM aftory.findings
                            WHERE tenant_id = (SELECT aftory.session_tenant()) AND product_id = ANY ((SELECT aftory.session_products())::uuid[])
                        UNION SELECT vulnerability_id FROM aftory.assessments
                            WHERE tenant_id = (SELECT aftory.session_tenant()) AND product_id = ANY ((SELECT aftory.session_products())::uuid[])
                        UNION SELECT vulnerability_id FROM aftory.campaigns
                            WHERE tenant_id = (SELECT aftory.session_tenant()) AND product_id = ANY ((SELECT aftory.session_products())::uuid[])
                        UNION SELECT vulnerability_id FROM aftory.cra_cases
                            WHERE tenant_id = (SELECT aftory.session_tenant()) AND product_id = ANY ((SELECT aftory.session_products())::uuid[])
                        UNION SELECT vulnerability_id FROM aftory.customer_communications
                            WHERE tenant_id = (SELECT aftory.session_tenant()) AND product_id = ANY ((SELECT aftory.session_products())::uuid[])
                        UNION SELECT vulnerability_id FROM aftory.public_advisories
                            WHERE tenant_id = (SELECT aftory.session_tenant()) AND product_id = ANY ((SELECT aftory.session_products())::uuid[])
                    ), links AS (
                        SELECT vulnerability_id, primary_id FROM aftory.vulnerability_identities
                            WHERE tenant_id = (SELECT aftory.session_tenant()) AND revoked_at IS NULL
                    ), primaries AS (
                        SELECT primary_id FROM links WHERE vulnerability_id IN (SELECT vulnerability_id FROM named)
                            OR primary_id IN (SELECT vulnerability_id FROM named)
                    )
                    SELECT vulnerability_id FROM named WHERE vulnerability_id IS NOT NULL
                    UNION SELECT primary_id FROM primaries
                    UNION SELECT vulnerability_id FROM links WHERE primary_id IN (SELECT primary_id FROM primaries)
                $$;

                CREATE POLICY product_scope ON aftory.audit_events AS RESTRICTIVE FOR SELECT
                    USING ((SELECT aftory.session_all_products()));

                CREATE POLICY product_scope ON aftory.customers AS RESTRICTIVE
                    USING ((SELECT aftory.session_all_products()) OR id IN (SELECT i.customer_id FROM aftory.installations i))
                    WITH CHECK ((SELECT aftory.session_all_products()));
                CREATE POLICY product_scope ON aftory.customer_security_contacts AS RESTRICTIVE
                    USING ((SELECT aftory.session_all_products()) OR customer_id IN (SELECT c.id FROM aftory.customers c))
                    WITH CHECK ((SELECT aftory.session_all_products()));

                CREATE POLICY product_scope ON aftory.catalog_actions AS RESTRICTIVE
                    USING ((SELECT aftory.session_all_products())
                        OR ((product_id IS NULL OR product_id = ANY ((SELECT aftory.session_products())::uuid[]))
                            AND (customer_id IS NULL OR customer_id IN (SELECT c.id FROM aftory.customers c))))
                    WITH CHECK ((SELECT aftory.session_all_products())
                        OR (product_id = ANY ((SELECT aftory.session_products())::uuid[])
                            AND (customer_id IS NULL OR customer_id IN (SELECT c.id FROM aftory.customers c))));
                CREATE POLICY product_scope ON aftory.catalog_action_revisions AS RESTRICTIVE
                    USING ((SELECT aftory.session_all_products()) OR action_id IN (SELECT a.id FROM aftory.catalog_actions a))
                    WITH CHECK ((SELECT aftory.session_all_products())
                        OR action_id IN (SELECT a.id FROM aftory.catalog_actions a WHERE a.product_id IS NOT NULL));
                CREATE POLICY product_scope ON aftory.planning_constraints AS RESTRICTIVE
                    USING ((SELECT aftory.session_all_products())
                        OR ((installation_id IS NULL OR installation_id IN (SELECT i.id FROM aftory.installations i))
                            AND (customer_id IS NULL OR customer_id IN (SELECT c.id FROM aftory.customers c))
                            AND (action_id IS NULL OR action_id IN (SELECT a.id FROM aftory.catalog_actions a))))
                    WITH CHECK ((SELECT aftory.session_all_products())
                        OR ((installation_id IN (SELECT i.id FROM aftory.installations i)
                                OR (installation_id IS NULL AND action_id IN (SELECT a.id FROM aftory.catalog_actions a WHERE a.product_id IS NOT NULL)))
                            AND (customer_id IS NULL OR customer_id IN (SELECT c.id FROM aftory.customers c))
                            AND (action_id IS NULL OR action_id IN (SELECT a.id FROM aftory.catalog_actions a))));

                CREATE POLICY product_scope ON aftory.vulnerabilities AS RESTRICTIVE FOR SELECT
                    USING ((SELECT aftory.session_all_products()) OR id IN (SELECT aftory.vulnerabilities_in_scope()));
                CREATE POLICY product_scope ON aftory.vulnerability_identities AS RESTRICTIVE
                    USING ((SELECT aftory.session_all_products()) OR primary_id IN (SELECT aftory.vulnerabilities_in_scope()))
                    WITH CHECK ((SELECT aftory.session_all_products()));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_installed_base_events_installations_tenant_id_installation_~",
                schema: "aftory",
                table: "installed_base_events");

            foreach (var table in Own.Concat(Unrestricted).Concat(Inherited.Select(t => t.Table)).Concat(Related))
            {
                migrationBuilder.Sql($"DROP POLICY product_scope ON aftory.{table};");
            }

            foreach (var (table, _, _) in Inherited)
            {
                migrationBuilder.Sql($"DROP TRIGGER {table}_product ON aftory.{table}; DROP FUNCTION aftory.{table}_product();");
            }

            foreach (var (table, _) in Fixed)
            {
                migrationBuilder.Sql($"DROP TRIGGER {table}_product_fixed ON aftory.{table};");
            }

            migrationBuilder.Sql("""
                DROP FUNCTION aftory.vulnerabilities_in_scope();
                DROP FUNCTION aftory.session_products();
                DROP FUNCTION aftory.session_all_products();
                """);

            migrationBuilder.DropTable(
                name: "member_products",
                schema: "aftory");

            migrationBuilder.DropCheckConstraint(
                name: "ck_invitations_products",
                schema: "aftory",
                table: "invitations");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "vex_imports");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "topology_observations");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "topology_observation_nodes");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "technical_files");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "source_scope");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "source_node_identities");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "security_alert_events");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "sbom_revisions");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "sbom_platform_reads");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "sbom_platform_components");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "sbom_imports");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "sbom_components");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "report_evaluations");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "release_artifacts");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "public_advisory_versions");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "observations");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "observation_recognitions");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "nodes");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "node_evaluations");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "jira_links");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "jira_issue_observations");

            migrationBuilder.DropColumn(
                name: "product_ids",
                schema: "aftory",
                table: "invitations");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "installed_base_events");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "fleet_evaluations");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "findings");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "finding_observations");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "finding_imports");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "dependency_track_syncs");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "dependency_track_mappings");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "cra_steps");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "communication_revisions");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "communication_events");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "communication_deliveries");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "campaign_tasks");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "campaign_status_events");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "campaign_scope_events");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "campaign_reports");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "campaign_plans");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "campaign_installations");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "campaign_exceptions");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "campaign_communications");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "assessments");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "alert_flow_runs");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "alert_deliveries");

            migrationBuilder.DropColumn(
                name: "product_ids",
                schema: "aftory",
                table: "ai_tasks");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "advisory_matches");

            migrationBuilder.DropColumn(
                name: "product_id",
                schema: "aftory",
                table: "advisory_match_events");
        }
    }
}
