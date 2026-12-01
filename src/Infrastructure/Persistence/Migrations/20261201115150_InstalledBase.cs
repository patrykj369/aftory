// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InstalledBase : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "customers",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    external_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    crm_ref = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    archived_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_customers", x => x.id);
                    table.UniqueConstraint("AK_customers_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "FK_customers_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "aftory",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "installed_base_events",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subject_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    subject_id = table.Column<Guid>(type: "uuid", nullable: false),
                    installation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    evidence = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    changes = table.Column<string>(type: "jsonb", nullable: true),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_installed_base_events", x => x.id);
                    table.CheckConstraint("ck_installed_base_events_subject", "subject_type IN ('customer', 'installation', 'node')");
                    table.ForeignKey(
                        name: "FK_installed_base_events_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "aftory",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "installations",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    external_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    environment = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    process_owner_ref = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    status_changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_installations", x => x.id);
                    table.UniqueConstraint("AK_installations_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "FK_installations_customers_tenant_id_customer_id",
                        columns: x => new { x.tenant_id, x.customer_id },
                        principalSchema: "aftory",
                        principalTable: "customers",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_installations_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalSchema: "aftory",
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "nodes",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    installation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    external_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    node_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    role = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    status_changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_nodes", x => x.id);
                    table.UniqueConstraint("AK_nodes_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "FK_nodes_installations_tenant_id_installation_id",
                        columns: x => new { x.tenant_id, x.installation_id },
                        principalSchema: "aftory",
                        principalTable: "installations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "topology_observations",
                schema: "aftory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    installation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    source = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    valid_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_topology_observations", x => x.id);
                    table.UniqueConstraint("AK_topology_observations_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_topology_observations_validity", "valid_until IS NULL OR valid_until > confirmed_at");
                    table.ForeignKey(
                        name: "FK_topology_observations_installations_tenant_id_installation_~",
                        columns: x => new { x.tenant_id, x.installation_id },
                        principalSchema: "aftory",
                        principalTable: "installations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "topology_observation_nodes",
                schema: "aftory",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    observation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    node_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_topology_observation_nodes", x => new { x.tenant_id, x.observation_id, x.node_id });
                    table.ForeignKey(
                        name: "FK_topology_observation_nodes_nodes_tenant_id_node_id",
                        columns: x => new { x.tenant_id, x.node_id },
                        principalSchema: "aftory",
                        principalTable: "nodes",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_topology_observation_nodes_topology_observations_tenant_id_~",
                        columns: x => new { x.tenant_id, x.observation_id },
                        principalSchema: "aftory",
                        principalTable: "topology_observations",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_customers_tenant_id_external_id",
                schema: "aftory",
                table: "customers",
                columns: new[] { "tenant_id", "external_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_customers_tenant_id_name_id",
                schema: "aftory",
                table: "customers",
                columns: new[] { "tenant_id", "name", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_installations_tenant_id_customer_id",
                schema: "aftory",
                table: "installations",
                columns: new[] { "tenant_id", "customer_id" });

            migrationBuilder.CreateIndex(
                name: "IX_installations_tenant_id_external_id",
                schema: "aftory",
                table: "installations",
                columns: new[] { "tenant_id", "external_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_installations_tenant_id_product_id",
                schema: "aftory",
                table: "installations",
                columns: new[] { "tenant_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "IX_installed_base_events_tenant_id_installation_id_occurred_at",
                schema: "aftory",
                table: "installed_base_events",
                columns: new[] { "tenant_id", "installation_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "IX_installed_base_events_tenant_id_subject_id_occurred_at",
                schema: "aftory",
                table: "installed_base_events",
                columns: new[] { "tenant_id", "subject_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "IX_nodes_tenant_id_installation_id_external_id",
                schema: "aftory",
                table: "nodes",
                columns: new[] { "tenant_id", "installation_id", "external_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_topology_observation_nodes_tenant_id_node_id",
                schema: "aftory",
                table: "topology_observation_nodes",
                columns: new[] { "tenant_id", "node_id" });

            migrationBuilder.CreateIndex(
                name: "IX_topology_observations_tenant_id_installation_id_revision",
                schema: "aftory",
                table: "topology_observations",
                columns: new[] { "tenant_id", "installation_id", "revision" },
                unique: true);

            // Identity columns never change and nothing is deleted (FR-021/024): history stays whole
            // even for a direct SQL session. The guarded columns are passed as trigger arguments.
            migrationBuilder.Sql("""
                CREATE FUNCTION aftory.guard_identity_columns() RETURNS trigger
                LANGUAGE plpgsql AS $$
                DECLARE
                    col text;
                BEGIN
                    IF TG_OP <> 'UPDATE' THEN
                        RAISE EXCEPTION 'aftory.% history is immutable (% rejected)', TG_TABLE_NAME, TG_OP
                            USING ERRCODE = 'insufficient_privilege';
                    END IF;
                    FOREACH col IN ARRAY TG_ARGV LOOP
                        IF to_jsonb(NEW) -> col IS DISTINCT FROM to_jsonb(OLD) -> col THEN
                            RAISE EXCEPTION 'aftory.%.% is immutable (UPDATE rejected)', TG_TABLE_NAME, col
                                USING ERRCODE = 'insufficient_privilege';
                        END IF;
                    END LOOP;
                    RETURN NEW;
                END;
                $$;
                CREATE TRIGGER customers_identity
                    BEFORE UPDATE OR DELETE ON aftory.customers
                    FOR EACH ROW EXECUTE FUNCTION aftory.guard_identity_columns('id', 'tenant_id', 'external_id', 'created_at', 'created_by');
                CREATE TRIGGER installations_identity
                    BEFORE UPDATE OR DELETE ON aftory.installations
                    FOR EACH ROW EXECUTE FUNCTION aftory.guard_identity_columns('id', 'tenant_id', 'external_id', 'customer_id', 'product_id', 'created_at', 'created_by');
                CREATE TRIGGER nodes_identity
                    BEFORE UPDATE OR DELETE ON aftory.nodes
                    FOR EACH ROW EXECUTE FUNCTION aftory.guard_identity_columns('id', 'tenant_id', 'installation_id', 'external_id', 'created_at', 'created_by');
                CREATE TRIGGER topology_observations_immutable
                    BEFORE UPDATE OR DELETE ON aftory.topology_observations
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER topology_observation_nodes_immutable
                    BEFORE UPDATE OR DELETE ON aftory.topology_observation_nodes
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER installed_base_events_immutable
                    BEFORE UPDATE OR DELETE ON aftory.installed_base_events
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER customers_no_truncate BEFORE TRUNCATE ON aftory.customers
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER installations_no_truncate BEFORE TRUNCATE ON aftory.installations
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER nodes_no_truncate BEFORE TRUNCATE ON aftory.nodes
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER topology_observations_no_truncate BEFORE TRUNCATE ON aftory.topology_observations
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER topology_observation_nodes_no_truncate BEFORE TRUNCATE ON aftory.topology_observation_nodes
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                CREATE TRIGGER installed_base_events_no_truncate BEFORE TRUNCATE ON aftory.installed_base_events
                    FOR EACH STATEMENT EXECUTE FUNCTION aftory.reject_registry_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS installed_base_events_no_truncate ON aftory.installed_base_events;
                DROP TRIGGER IF EXISTS topology_observation_nodes_no_truncate ON aftory.topology_observation_nodes;
                DROP TRIGGER IF EXISTS topology_observations_no_truncate ON aftory.topology_observations;
                DROP TRIGGER IF EXISTS nodes_no_truncate ON aftory.nodes;
                DROP TRIGGER IF EXISTS installations_no_truncate ON aftory.installations;
                DROP TRIGGER IF EXISTS customers_no_truncate ON aftory.customers;
                DROP TRIGGER IF EXISTS installed_base_events_immutable ON aftory.installed_base_events;
                DROP TRIGGER IF EXISTS topology_observation_nodes_immutable ON aftory.topology_observation_nodes;
                DROP TRIGGER IF EXISTS topology_observations_immutable ON aftory.topology_observations;
                DROP TRIGGER IF EXISTS nodes_identity ON aftory.nodes;
                DROP TRIGGER IF EXISTS installations_identity ON aftory.installations;
                DROP TRIGGER IF EXISTS customers_identity ON aftory.customers;
                DROP FUNCTION IF EXISTS aftory.guard_identity_columns();
                """);

            migrationBuilder.DropTable(
                name: "installed_base_events",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "topology_observation_nodes",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "nodes",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "topology_observations",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "installations",
                schema: "aftory");

            migrationBuilder.DropTable(
                name: "customers",
                schema: "aftory");
        }
    }
}
