// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aftory.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// PSCP-051 retention (owner decision 2026-12-09, docs/48): repeated heartbeats and the repeated node evaluations they
    /// produced may be removed after 90 days by the compaction job, and only by it. The row guards on observations,
    /// their recognitions and node evaluations still refuse every UPDATE and every DELETE, except a DELETE inside a
    /// transaction that set aftory.retention = 'compaction' (RetentionCompaction.CompactAsync, audited per organisation).
    /// TRUNCATE stays refused.
    /// </summary>
    public partial class RetentionCompaction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE FUNCTION aftory.reject_change_except_compaction() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' AND current_setting('aftory.retention', true) = 'compaction' THEN
                        RETURN OLD;
                    END IF;
                    RAISE EXCEPTION 'aftory.% is immutable (% rejected)', TG_TABLE_NAME, TG_OP
                        USING ERRCODE = 'insufficient_privilege';
                END;
                $$;
                DROP TRIGGER observations_immutable ON aftory.observations;
                CREATE TRIGGER observations_immutable
                    BEFORE UPDATE OR DELETE ON aftory.observations
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_change_except_compaction();
                DROP TRIGGER observation_recognitions_immutable ON aftory.observation_recognitions;
                CREATE TRIGGER observation_recognitions_immutable
                    BEFORE UPDATE OR DELETE ON aftory.observation_recognitions
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_change_except_compaction();
                DROP TRIGGER node_evaluations_immutable ON aftory.node_evaluations;
                CREATE TRIGGER node_evaluations_immutable
                    BEFORE UPDATE OR DELETE ON aftory.node_evaluations
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_change_except_compaction();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER observations_immutable ON aftory.observations;
                CREATE TRIGGER observations_immutable
                    BEFORE UPDATE OR DELETE ON aftory.observations
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                DROP TRIGGER observation_recognitions_immutable ON aftory.observation_recognitions;
                CREATE TRIGGER observation_recognitions_immutable
                    BEFORE UPDATE OR DELETE ON aftory.observation_recognitions
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                DROP TRIGGER node_evaluations_immutable ON aftory.node_evaluations;
                CREATE TRIGGER node_evaluations_immutable
                    BEFORE UPDATE OR DELETE ON aftory.node_evaluations
                    FOR EACH ROW EXECUTE FUNCTION aftory.reject_registry_change();
                DROP FUNCTION aftory.reject_change_except_compaction();
                """);
        }
    }
}
