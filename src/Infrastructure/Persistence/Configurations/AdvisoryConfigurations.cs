// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Advisories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aftory.Infrastructure.Persistence.Configurations;

// Public advisory cache (no tenant_id): shared by every organisation, holds nothing about any of them (docs/68 §5).

internal sealed class AdvisorySourceConfiguration : IEntityTypeConfiguration<AdvisorySource>
{
    public void Configure(EntityTypeBuilder<AdvisorySource> b)
    {
        b.ToTable("advisory_sources");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").HasMaxLength(60);
        b.Property(x => x.Kind).HasColumnName("kind").HasMaxLength(20).HasConversion(SnakeEnum.Converter<AdvisorySourceKind>());
        b.Property(x => x.Ecosystem).HasColumnName("ecosystem").HasMaxLength(50);
        b.Property(x => x.Enabled).HasColumnName("enabled");
        b.Property(x => x.Checkpoint).HasColumnName("checkpoint").HasColumnType("jsonb");
        b.Property(x => x.LastAttemptAt).HasColumnName("last_attempt_at");
        b.Property(x => x.LastSuccessAt).HasColumnName("last_success_at");
        b.Property(x => x.NextAttemptAt).HasColumnName("next_attempt_at");
        b.Property(x => x.ConsecutiveFailures).HasColumnName("consecutive_failures");
        b.Property(x => x.LastError).HasColumnName("last_error").HasMaxLength(2000);
        b.Property(x => x.NewestModifiedAt).HasColumnName("newest_modified_at");
        b.Property(x => x.Records).HasColumnName("records");
    }
}

internal sealed class AdvisorySyncRunConfiguration : IEntityTypeConfiguration<AdvisorySyncRun>
{
    public void Configure(EntityTypeBuilder<AdvisorySyncRun> b)
    {
        b.ToTable("advisory_sync_runs");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.SourceId).HasColumnName("source_id").HasMaxLength(60);
        b.Property(x => x.StartedAt).HasColumnName("started_at");
        b.Property(x => x.FinishedAt).HasColumnName("finished_at");
        b.Property(x => x.Outcome).HasColumnName("outcome").HasMaxLength(20).HasConversion(SnakeEnum.Converter<AdvisorySyncOutcome>());
        b.Property(x => x.Listed).HasColumnName("listed");
        b.Property(x => x.New).HasColumnName("new");
        b.Property(x => x.Revised).HasColumnName("revised");
        b.Property(x => x.Unchanged).HasColumnName("unchanged");
        b.Property(x => x.Withdrawn).HasColumnName("withdrawn");
        b.Property(x => x.Rejected).HasColumnName("rejected");
        b.Property(x => x.CheckpointBefore).HasColumnName("checkpoint_before").HasColumnType("jsonb");
        b.Property(x => x.CheckpointAfter).HasColumnName("checkpoint_after").HasColumnType("jsonb");
        b.Property(x => x.Error).HasColumnName("error").HasMaxLength(2000);
        b.HasIndex(x => new { x.SourceId, x.StartedAt });
        b.HasOne<AdvisorySource>().WithMany().HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AdvisoryConfiguration : IEntityTypeConfiguration<Advisory>
{
    public void Configure(EntityTypeBuilder<Advisory> b)
    {
        b.ToTable("advisories");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.Identifier).HasColumnName("identifier").HasMaxLength(100);
        b.Property(x => x.Aliases).HasColumnName("aliases");
        b.Property(x => x.Summary).HasColumnName("summary").HasMaxLength(300);
        b.Property(x => x.Severity).HasColumnName("severity").HasMaxLength(20).HasConversion(SnakeEnum.Converter<AdvisorySeverity>());
        b.Property(x => x.CvssVector).HasColumnName("cvss_vector").HasMaxLength(200);
        b.Property(x => x.CvssScore).HasColumnName("cvss_score");
        b.Property(x => x.Url).HasColumnName("url").HasMaxLength(500);
        b.Property(x => x.PublishedAt).HasColumnName("published_at");
        b.Property(x => x.ModifiedAt).HasColumnName("modified_at");
        b.Property(x => x.WithdrawnAt).HasColumnName("withdrawn_at");
        b.Property(x => x.Revision).HasColumnName("revision");
        b.Property(x => x.DocumentSha256).HasColumnName("document_sha256").HasMaxLength(64);
        b.Property(x => x.SourceId).HasColumnName("source_id").HasMaxLength(60);
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        b.HasIndex(x => x.Identifier).IsUnique();
        b.HasIndex(x => x.UpdatedAt);
    }
}

internal sealed class AdvisoryRevisionConfiguration : IEntityTypeConfiguration<AdvisoryRevision>
{
    public void Configure(EntityTypeBuilder<AdvisoryRevision> b)
    {
        b.ToTable("advisory_revisions");
        b.HasKey(x => new { x.AdvisoryId, x.Revision });
        b.Property(x => x.AdvisoryId).HasColumnName("advisory_id");
        b.Property(x => x.Revision).HasColumnName("revision");
        b.Property(x => x.ModifiedAt).HasColumnName("modified_at");
        b.Property(x => x.WithdrawnAt).HasColumnName("withdrawn_at");
        b.Property(x => x.DocumentSha256).HasColumnName("document_sha256").HasMaxLength(64);
        b.Property(x => x.Document).HasColumnName("document");
        b.Property(x => x.SourceId).HasColumnName("source_id").HasMaxLength(60);
        b.Property(x => x.RunId).HasColumnName("run_id");
        b.Property(x => x.FetchedAt).HasColumnName("fetched_at");
        b.HasOne<Advisory>().WithMany().HasForeignKey(x => x.AdvisoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AdvisoryPackageConfiguration : IEntityTypeConfiguration<AdvisoryPackage>
{
    public void Configure(EntityTypeBuilder<AdvisoryPackage> b)
    {
        b.ToTable("advisory_packages");
        b.HasKey(x => new { x.AdvisoryId, x.Ordinal });
        b.Property(x => x.AdvisoryId).HasColumnName("advisory_id");
        b.Property(x => x.Ordinal).HasColumnName("ordinal");
        b.Property(x => x.Ecosystem).HasColumnName("ecosystem").HasMaxLength(50);
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(300);
        b.Property(x => x.DisplayName).HasColumnName("display_name").HasMaxLength(300);
        b.Property(x => x.Ranges).HasColumnName("ranges").HasColumnType("jsonb");
        b.Property(x => x.Versions).HasColumnName("versions");
        b.HasIndex(x => new { x.Ecosystem, x.Name });
        b.HasOne<Advisory>().WithMany().HasForeignKey(x => x.AdvisoryId).OnDelete(DeleteBehavior.Cascade);
    }
}

// Per organisation: what correlation found in its SBOMs.

internal sealed class AdvisoryMatchConfiguration : IEntityTypeConfiguration<AdvisoryMatch>
{
    public void Configure(EntityTypeBuilder<AdvisoryMatch> b)
    {
        b.ToTable("advisory_matches");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ReleaseId).HasColumnName("release_id");
        b.Property(x => x.AdvisoryId).HasColumnName("advisory_id");
        b.Property(x => x.ComponentKey).HasColumnName("component_key").HasMaxLength(500);
        b.Property(x => x.ComponentName).HasColumnName("component_name").HasMaxLength(300);
        b.Property(x => x.ComponentVersion).HasColumnName("component_version").HasMaxLength(100);
        b.Property(x => x.Ecosystem).HasColumnName("ecosystem").HasMaxLength(50);
        b.Property(x => x.State).HasColumnName("state").HasMaxLength(20).HasConversion(SnakeEnum.Converter<AdvisoryMatchState>());
        b.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(40);
        b.Property(x => x.AdvisoryRevision).HasColumnName("advisory_revision");
        b.Property(x => x.SbomRevisionId).HasColumnName("sbom_revision_id");
        b.Property(x => x.FirstMatchedAt).HasColumnName("first_matched_at");
        b.Property(x => x.ChangedAt).HasColumnName("changed_at");
        b.Property(x => x.EvaluatedAt).HasColumnName("evaluated_at");
        b.Property(x => x.ReviewedBy).HasColumnName("reviewed_by");
        b.Property(x => x.ReviewedAt).HasColumnName("reviewed_at");
        b.Property(x => x.ReviewNote).HasColumnName("review_note").HasMaxLength(500);
        b.HasIndex(x => new { x.TenantId, x.ReleaseId, x.AdvisoryId, x.ComponentKey }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.State, x.ChangedAt });
        b.HasIndex(x => new { x.TenantId, x.AdvisoryId });
        b.HasOne<Domain.Products.Release>().WithMany().HasForeignKey(x => new { x.TenantId, x.ReleaseId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Advisory>().WithMany().HasForeignKey(x => x.AdvisoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AdvisoryMatchEventConfiguration : IEntityTypeConfiguration<AdvisoryMatchEvent>
{
    public void Configure(EntityTypeBuilder<AdvisoryMatchEvent> b)
    {
        b.ToTable("advisory_match_events");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.MatchId).HasColumnName("match_id");
        b.Property(x => x.At).HasColumnName("at");
        b.Property(x => x.State).HasColumnName("state").HasMaxLength(20).HasConversion(SnakeEnum.Converter<AdvisoryMatchState>());
        b.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(40);
        b.Property(x => x.AdvisoryRevision).HasColumnName("advisory_revision");
        b.Property(x => x.SbomRevisionId).HasColumnName("sbom_revision_id");
        b.Property(x => x.Actor).HasColumnName("actor");
        b.Property(x => x.Note).HasColumnName("note").HasMaxLength(500);
        b.HasIndex(x => new { x.TenantId, x.MatchId, x.At });
        b.HasOne<AdvisoryMatch>().WithMany().HasForeignKey(x => new { x.TenantId, x.MatchId })
            .HasPrincipalKey(m => new { m.TenantId, m.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AdvisoryCorrelationStateConfiguration : IEntityTypeConfiguration<AdvisoryCorrelationState>
{
    public void Configure(EntityTypeBuilder<AdvisoryCorrelationState> b)
    {
        b.ToTable("advisory_correlation_states");
        b.HasKey(x => x.TenantId);
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.AdvisoryWatermark).HasColumnName("advisory_watermark");
        b.Property(x => x.SbomWatermark).HasColumnName("sbom_watermark");
        b.Property(x => x.LastRunAt).HasColumnName("last_run_at");
        b.Property(x => x.LastFullAt).HasColumnName("last_full_at");
        b.Property(x => x.FullRequested).HasColumnName("full_requested");
    }
}

internal sealed class SbomPlatformComponentConfiguration : IEntityTypeConfiguration<SbomPlatformComponent>
{
    public void Configure(EntityTypeBuilder<SbomPlatformComponent> b)
    {
        b.ToTable("sbom_platform_components");
        b.HasKey(x => new { x.TenantId, x.RevisionId, x.Ordinal });
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.RevisionId).HasColumnName("revision_id");
        b.Property(x => x.Ordinal).HasColumnName("ordinal");
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(300);
        b.Property(x => x.Version).HasColumnName("version").HasMaxLength(100);
        b.Property(x => x.Cpe).HasColumnName("cpe").HasMaxLength(500);
        b.Property(x => x.Product).HasColumnName("product").HasMaxLength(500);
        b.HasOne<Domain.Products.SbomRevision>().WithMany().HasForeignKey(x => new { x.TenantId, x.RevisionId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SbomPlatformReadConfiguration : IEntityTypeConfiguration<SbomPlatformRead>
{
    public void Configure(EntityTypeBuilder<SbomPlatformRead> b)
    {
        b.ToTable("sbom_platform_reads");
        b.HasKey(x => new { x.TenantId, x.RevisionId });
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.RevisionId).HasColumnName("revision_id");
        b.Property(x => x.Components).HasColumnName("components");
        b.Property(x => x.ReadAt).HasColumnName("read_at");
        b.HasOne<Domain.Products.SbomRevision>().WithMany().HasForeignKey(x => new { x.TenantId, x.RevisionId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
