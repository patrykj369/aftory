// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Findings;
using Aftory.Domain.Integrations;
using Aftory.Domain.Products;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aftory.Infrastructure.Persistence.Configurations;

internal sealed class DependencyTrackConnectionConfiguration : IEntityTypeConfiguration<DependencyTrackConnection>
{
    public void Configure(EntityTypeBuilder<DependencyTrackConnection> b)
    {
        b.ToTable("dependency_track_connections", t => t.HasCheckConstraint("ck_dependency_track_connections_interval", "sync_interval_minutes BETWEEN 15 AND 10080"));
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.BaseUrl).HasColumnName("base_url").HasMaxLength(300);
        b.Property(x => x.ApiKeyProtected).HasColumnName("api_key_protected").HasMaxLength(4000);
        b.Property(x => x.ApiKeyHint).HasColumnName("api_key_hint").HasMaxLength(8);
        b.Property(x => x.Enabled).HasColumnName("enabled");
        b.Property(x => x.SyncIntervalMinutes).HasColumnName("sync_interval_minutes");
        b.Property(x => x.ServerVersion).HasColumnName("server_version").HasMaxLength(50);
        b.Property(x => x.LastCheckedAt).HasColumnName("last_checked_at");
        b.Property(x => x.LastCheckError).HasColumnName("last_check_error").HasMaxLength(500);
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        b.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        // One Dependency-Track server per organisation.
        b.HasIndex(x => x.TenantId).IsUnique();
    }
}

internal sealed class DependencyTrackMappingConfiguration : IEntityTypeConfiguration<DependencyTrackMapping>
{
    public void Configure(EntityTypeBuilder<DependencyTrackMapping> b)
    {
        b.ToTable("dependency_track_mappings");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ConnectionId).HasColumnName("connection_id");
        b.Property(x => x.ProjectUuid).HasColumnName("project_uuid");
        b.Property(x => x.ProjectName).HasColumnName("project_name").HasMaxLength(255);
        b.Property(x => x.ProjectVersion).HasColumnName("project_version").HasMaxLength(255);
        b.Property(x => x.ReleaseId).HasColumnName("release_id");
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasConversion(SnakeEnum.Converter<MappingStatus>());
        b.Property(x => x.ProposedAt).HasColumnName("proposed_at");
        b.Property(x => x.ProposedBy).HasColumnName("proposed_by");
        b.Property(x => x.ApprovedAt).HasColumnName("approved_at");
        b.Property(x => x.ApprovedBy).HasColumnName("approved_by");
        b.Property(x => x.RetiredAt).HasColumnName("retired_at");
        b.Property(x => x.RetiredBy).HasColumnName("retired_by");
        b.Property(x => x.RetireReason).HasColumnName("retire_reason").HasMaxLength(500);
        b.Property(x => x.LastSyncAt).HasColumnName("last_sync_at");
        b.Property(x => x.LastSuccessAt).HasColumnName("last_success_at");
        b.Property(x => x.LastError).HasColumnName("last_error").HasMaxLength(500);
        b.Property(x => x.ConsecutiveFailures).HasColumnName("consecutive_failures");
        b.Property(x => x.RetryAt).HasColumnName("retry_at");
        // A project feeds one release, and a release is fed by one project, while the mapping is live.
        b.HasIndex(x => new { x.TenantId, x.ProjectUuid }).IsUnique().HasFilter("status <> 'retired'");
        b.HasIndex(x => new { x.TenantId, x.ReleaseId }).IsUnique().HasFilter("status <> 'retired'");
        b.HasOne<DependencyTrackConnection>().WithMany().HasForeignKey(x => new { x.TenantId, x.ConnectionId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Release>().WithMany().HasForeignKey(x => new { x.TenantId, x.ReleaseId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class DependencyTrackSyncConfiguration : IEntityTypeConfiguration<DependencyTrackSync>
{
    public void Configure(EntityTypeBuilder<DependencyTrackSync> b)
    {
        b.ToTable("dependency_track_syncs");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.MappingId).HasColumnName("mapping_id");
        b.Property(x => x.StartedAt).HasColumnName("started_at");
        b.Property(x => x.FinishedAt).HasColumnName("finished_at");
        b.Property(x => x.Outcome).HasColumnName("outcome").HasMaxLength(20).HasConversion(SnakeEnum.Converter<SyncOutcome>());
        b.Property(x => x.Error).HasColumnName("error").HasMaxLength(50);
        b.Property(x => x.Detail).HasColumnName("detail").HasMaxLength(500);
        b.Property(x => x.Findings).HasColumnName("findings");
        b.Property(x => x.Suppressed).HasColumnName("suppressed");
        b.Property(x => x.Skipped).HasColumnName("skipped");
        b.Property(x => x.FindingImportId).HasColumnName("finding_import_id");
        b.Property(x => x.ServerVersion).HasColumnName("server_version").HasMaxLength(50);
        b.Property(x => x.AnalysedAt).HasColumnName("analysed_at");
        b.HasIndex(x => new { x.TenantId, x.MappingId, x.StartedAt });
        b.HasOne<DependencyTrackMapping>().WithMany().HasForeignKey(x => new { x.TenantId, x.MappingId })
            .HasPrincipalKey(m => new { m.TenantId, m.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<FindingImport>().WithMany().HasForeignKey(x => new { x.TenantId, x.FindingImportId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
