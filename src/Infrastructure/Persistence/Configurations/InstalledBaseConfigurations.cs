// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.InstalledBase;
using Aftory.Domain.Products;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aftory.Infrastructure.Persistence.Configurations;

// Same rule as the product registry: every reference goes through (tenant_id, id), so an
// installation can never point at another tenant's customer or product (ADR-007, T-SEC-01).

internal sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> b)
    {
        b.ToTable("customers");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ExternalId).HasColumnName("external_id").HasMaxLength(128);
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(200);
        b.Property(x => x.CrmRef).HasColumnName("crm_ref").HasMaxLength(128);
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasConversion(SnakeEnum.Converter<CustomerStatus>());
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.ArchivedAt).HasColumnName("archived_at");
        b.HasIndex(x => new { x.TenantId, x.ExternalId }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.Name, x.Id });
        b.HasOne<Domain.Identity.Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class InstallationConfiguration : IEntityTypeConfiguration<Installation>
{
    public void Configure(EntityTypeBuilder<Installation> b)
    {
        b.ToTable("installations");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Ignore(x => x.InScope);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ExternalId).HasColumnName("external_id").HasMaxLength(128);
        b.Property(x => x.CustomerId).HasColumnName("customer_id");
        b.Property(x => x.ProductId).HasColumnName("product_id");
        b.Property(x => x.Environment).HasColumnName("environment").HasMaxLength(20).HasConversion(SnakeEnum.Converter<InstallationEnvironment>());
        b.Property(x => x.ProcessOwnerRef).HasColumnName("process_owner_ref").HasMaxLength(128);
        b.Property(x => x.Channel).HasColumnName("channel").HasMaxLength(32);
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasConversion(SnakeEnum.Converter<UnitStatus>());
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.StatusChangedAt).HasColumnName("status_changed_at");
        b.HasIndex(x => new { x.TenantId, x.ExternalId }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.CustomerId });
        b.HasIndex(x => new { x.TenantId, x.ProductId });
        b.HasOne<Customer>().WithMany().HasForeignKey(x => new { x.TenantId, x.CustomerId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Product>().WithMany().HasForeignKey(x => new { x.TenantId, x.ProductId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class NodeConfiguration : IEntityTypeConfiguration<Node>
{
    public void Configure(EntityTypeBuilder<Node> b)
    {
        b.ToTable("nodes");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Ignore(x => x.InScope);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.InstallationId).HasColumnName("installation_id");
        b.Property(x => x.ExternalId).HasColumnName("external_id").HasMaxLength(128);
        b.Property(x => x.Type).HasColumnName("node_type").HasMaxLength(20).HasConversion(SnakeEnum.Converter<NodeType>());
        b.Property(x => x.Role).HasColumnName("role").HasMaxLength(64);
        b.Property(x => x.DeclaredReleaseId).HasColumnName("declared_release_id");
        b.Property(x => x.DeclaredVersion).HasColumnName("declared_version").HasMaxLength(100);
        b.Property(x => x.DeclaredInstalledOn).HasColumnName("declared_installed_on");
        b.Property(x => x.DeclaredAt).HasColumnName("declared_at");
        b.Property(x => x.DeclaredBy).HasColumnName("declared_by");
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasConversion(SnakeEnum.Converter<UnitStatus>());
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.StatusChangedAt).HasColumnName("status_changed_at");
        b.HasIndex(x => new { x.TenantId, x.InstallationId, x.ExternalId }).IsUnique();
        b.HasOne<Release>().WithMany().HasForeignKey(x => new { x.TenantId, x.DeclaredReleaseId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t => t.HasCheckConstraint("ck_nodes_declared_version",
            "num_nonnulls(declared_release_id, declared_version) = CASE WHEN declared_at IS NULL THEN 0 ELSE 1 END AND (declared_installed_on IS NULL OR declared_at IS NOT NULL)"));
        b.HasOne<Installation>().WithMany().HasForeignKey(x => new { x.TenantId, x.InstallationId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class TopologyObservationConfiguration : IEntityTypeConfiguration<TopologyObservation>
{
    public void Configure(EntityTypeBuilder<TopologyObservation> b)
    {
        b.ToTable("topology_observations");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.InstallationId).HasColumnName("installation_id");
        b.Property(x => x.Revision).HasColumnName("revision");
        b.Property(x => x.Source).HasColumnName("source").HasMaxLength(30).HasConversion(SnakeEnum.Converter<TopologySource>());
        b.Property(x => x.ConfirmedAt).HasColumnName("confirmed_at");
        b.Property(x => x.ValidUntil).HasColumnName("valid_until");
        b.Property(x => x.Note).HasColumnName("note").HasMaxLength(500);
        b.Property(x => x.RecordedAt).HasColumnName("recorded_at");
        b.Property(x => x.RecordedBy).HasColumnName("recorded_by");
        b.HasIndex(x => new { x.TenantId, x.InstallationId, x.Revision }).IsUnique();
        b.HasOne<Installation>().WithMany().HasForeignKey(x => new { x.TenantId, x.InstallationId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Nodes).WithOne().HasForeignKey(x => new { x.TenantId, x.ObservationId })
            .HasPrincipalKey(o => new { o.TenantId, o.Id }).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t => t.HasCheckConstraint("ck_topology_observations_validity", "valid_until IS NULL OR valid_until > confirmed_at"));
    }
}

internal sealed class TopologyObservationNodeConfiguration : IEntityTypeConfiguration<TopologyObservationNode>
{
    public void Configure(EntityTypeBuilder<TopologyObservationNode> b)
    {
        b.ToTable("topology_observation_nodes");
        b.HasKey(x => new { x.TenantId, x.ObservationId, x.NodeId });
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ObservationId).HasColumnName("observation_id");
        b.Property(x => x.NodeId).HasColumnName("node_id");
        b.HasOne<Node>().WithMany().HasForeignKey(x => new { x.TenantId, x.NodeId })
            .HasPrincipalKey(n => new { n.TenantId, n.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class InstalledBaseEventConfiguration : IEntityTypeConfiguration<InstalledBaseEvent>
{
    public void Configure(EntityTypeBuilder<InstalledBaseEvent> b)
    {
        b.ToTable("installed_base_events");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.SubjectType).HasColumnName("subject_type").HasMaxLength(20);
        b.Property(x => x.SubjectId).HasColumnName("subject_id");
        b.Property(x => x.InstallationId).HasColumnName("installation_id");
        b.Property(x => x.Kind).HasColumnName("kind").HasMaxLength(30);
        b.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(500);
        b.Property(x => x.Evidence).HasColumnName("evidence").HasMaxLength(500);
        b.Property(x => x.Changes).HasColumnName("changes").HasColumnType("jsonb");
        b.Property(x => x.OccurredAt).HasColumnName("occurred_at");
        b.Property(x => x.ActorId).HasColumnName("actor_id");
        b.HasIndex(x => new { x.TenantId, x.SubjectId, x.OccurredAt });
        b.HasIndex(x => new { x.TenantId, x.InstallationId, x.OccurredAt });
        b.HasOne<Domain.Identity.Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        // Also the order of the inserts: the database copies the product from the installation, which has to be there first.
        b.HasOne<Installation>().WithMany().HasForeignKey(x => new { x.TenantId, x.InstallationId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t => t.HasCheckConstraint("ck_installed_base_events_subject", "subject_type IN ('customer', 'installation', 'node')"));
    }
}

internal sealed class InstallationImportConfiguration : IEntityTypeConfiguration<InstallationImport>
{
    public void Configure(EntityTypeBuilder<InstallationImport> b)
    {
        b.ToTable("installation_imports");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasConversion(SnakeEnum.Converter<InstallationImportStatus>());
        b.Property(x => x.CustomersSha256).HasColumnName("customers_sha256").HasMaxLength(64);
        b.Property(x => x.InstallationsSha256).HasColumnName("installations_sha256").HasMaxLength(64);
        b.Property(x => x.NodesSha256).HasColumnName("nodes_sha256").HasMaxLength(64);
        b.Property(x => x.EnvironmentSha256).HasColumnName("environment_sha256").HasMaxLength(64);
        b.Property(x => x.Counts).HasColumnName("counts").HasColumnType("jsonb");
        b.Property(x => x.ErrorCount).HasColumnName("error_count");
        b.Property(x => x.Errors).HasColumnName("errors").HasColumnType("jsonb");
        b.Property(x => x.Changes).HasColumnName("changes").HasColumnType("jsonb");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.SourceId).HasColumnName("source_id");
        b.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        b.Property(x => x.JobId).HasColumnName("job_id");
        b.Property(x => x.CommittedBy).HasColumnName("committed_by");
        b.Property(x => x.CompletedAt).HasColumnName("completed_at");
        b.HasIndex(x => new { x.TenantId, x.CreatedAt });
        b.HasIndex(x => x.JobId).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.SourceId, x.CreatedAt }).HasFilter("source_id IS NOT NULL");
        b.HasOne<Domain.Identity.Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Domain.Evidence.Source>().WithMany().HasForeignKey(x => new { x.TenantId, x.SourceId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Domain.Platform.Job>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>Recorded fleet evaluations (PSCP-047): append-only history, the current state is computed at read time.</summary>
internal sealed class FleetEvaluationConfiguration : IEntityTypeConfiguration<FleetEvaluation>
{
    public void Configure(EntityTypeBuilder<FleetEvaluation> b)
    {
        b.ToTable("fleet_evaluations");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.InstallationId).HasColumnName("installation_id");
        b.Property(x => x.Algorithm).HasColumnName("algorithm").HasMaxLength(64);
        b.Property(x => x.EvidencePolicyRevision).HasColumnName("evidence_policy_revision");
        b.Property(x => x.LifecyclePolicyRevision).HasColumnName("lifecycle_policy_revision");
        b.Property(x => x.Freshness).HasColumnName("freshness").HasMaxLength(20).HasConversion(SnakeEnum.Converter<Freshness>());
        b.Property(x => x.Consistency).HasColumnName("consistency").HasMaxLength(20).HasConversion(SnakeEnum.Converter<Consistency>());
        b.Property(x => x.Support).HasColumnName("support_state").HasMaxLength(20).HasConversion(SnakeEnum.Converter<Domain.Products.SupportState>());
        b.Property(x => x.Update).HasColumnName("update_state").HasMaxLength(20).HasConversion(SnakeEnum.Converter<Domain.Products.UpdateState>());
        b.Property(x => x.Reasons).HasColumnName("reasons");
        b.Property(x => x.NodesInScope).HasColumnName("nodes_in_scope");
        b.Property(x => x.NodesFresh).HasColumnName("nodes_fresh");
        b.Property(x => x.Releases).HasColumnName("releases").HasColumnType("jsonb");
        b.Property(x => x.ValidUntil).HasColumnName("valid_until");
        b.Property(x => x.Trigger).HasColumnName("trigger").HasMaxLength(64);
        b.Property(x => x.EvaluatedAt).HasColumnName("evaluated_at");
        b.HasIndex(x => new { x.TenantId, x.InstallationId, x.EvaluatedAt });
        b.HasOne<Installation>().WithMany().HasForeignKey(x => new { x.TenantId, x.InstallationId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t => t.HasCheckConstraint("ck_fleet_evaluations_nodes", "nodes_in_scope >= 0 AND nodes_fresh BETWEEN 0 AND nodes_in_scope"));
    }
}

internal sealed class FleetReportScheduleConfiguration : IEntityTypeConfiguration<FleetReportSchedule>
{
    public void Configure(EntityTypeBuilder<FleetReportSchedule> b)
    {
        b.ToTable("fleet_report_schedules");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(ReportCadenceRules.MaxNameLength);
        b.Property(x => x.ProductId).HasColumnName("product_id");
        b.Property(x => x.CustomerId).HasColumnName("customer_id");
        b.Property(x => x.Cadence).HasColumnName("cadence").HasMaxLength(20).HasConversion(SnakeEnum.Converter<ReportCadence>());
        b.Property(x => x.TimeOfDay).HasColumnName("time_of_day");
        b.Property(x => x.DayOfWeek).HasColumnName("day_of_week");
        b.Property(x => x.DayOfMonth).HasColumnName("day_of_month");
        b.Property(x => x.TimeZone).HasColumnName("time_zone").HasMaxLength(64);
        b.Property(x => x.Active).HasColumnName("active");
        b.Property(x => x.NextRunAt).HasColumnName("next_run_at");
        b.Property(x => x.Revision).HasColumnName("revision").IsConcurrencyToken();
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        b.HasIndex(x => new { x.Active, x.NextRunAt });
        b.HasOne<Product>().WithMany().HasForeignKey(x => new { x.TenantId, x.ProductId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Customer>().WithMany().HasForeignKey(x => new { x.TenantId, x.CustomerId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t =>
        {
            t.HasCheckConstraint("ck_fleet_report_schedules_day_of_week", "day_of_week IS NULL OR day_of_week BETWEEN 1 AND 7");
            t.HasCheckConstraint("ck_fleet_report_schedules_day_of_month", "day_of_month IS NULL OR day_of_month BETWEEN 1 AND 28");
        });
    }
}

internal sealed class FleetReportConfiguration : IEntityTypeConfiguration<FleetReport>
{
    public void Configure(EntityTypeBuilder<FleetReport> b)
    {
        b.ToTable("fleet_reports");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ScheduleId).HasColumnName("schedule_id");
        b.Property(x => x.ScheduledFor).HasColumnName("scheduled_for");
        b.Property(x => x.ProductId).HasColumnName("product_id");
        b.Property(x => x.CustomerId).HasColumnName("customer_id");
        b.Property(x => x.Trigger).HasColumnName("trigger").HasMaxLength(20);
        b.Property(x => x.Installations).HasColumnName("installations");
        b.Property(x => x.Truncated).HasColumnName("truncated");
        b.Property(x => x.NodesInScope).HasColumnName("nodes_in_scope");
        b.Property(x => x.NodesFresh).HasColumnName("nodes_fresh");
        b.Property(x => x.NotFresh).HasColumnName("not_fresh");
        b.Property(x => x.UpdateOverdue).HasColumnName("update_overdue");
        b.Property(x => x.UpdateDue).HasColumnName("update_due");
        b.Property(x => x.UpdateUnknown).HasColumnName("update_unknown");
        b.Property(x => x.SupportEol).HasColumnName("support_eol");
        b.Property(x => x.Divergent).HasColumnName("divergent");
        b.Property(x => x.EvidencePolicyRevision).HasColumnName("evidence_policy_revision");
        b.Property(x => x.EvaluatedAt).HasColumnName("evaluated_at");
        // Text, not jsonb, so the stored bytes and therefore the SHA-256 never change.
        b.Property(x => x.Content).HasColumnName("content");
        b.Property(x => x.ContentSha256).HasColumnName("content_sha256").HasMaxLength(64);
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.HasIndex(x => new { x.TenantId, x.CreatedAt });
        b.HasIndex(x => new { x.TenantId, x.ScheduleId, x.ScheduledFor }).IsUnique().HasFilter("schedule_id IS NOT NULL");
        b.HasOne<FleetReportSchedule>().WithMany().HasForeignKey(x => new { x.TenantId, x.ScheduleId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id }).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t => t.HasCheckConstraint("ck_fleet_reports_trigger",
            "(trigger = 'schedule' AND schedule_id IS NOT NULL AND scheduled_for IS NOT NULL) OR (trigger = 'manual' AND schedule_id IS NULL)"));
    }
}
