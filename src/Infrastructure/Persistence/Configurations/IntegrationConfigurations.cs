// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Campaigns;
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

internal sealed class JiraConnectionConfiguration : IEntityTypeConfiguration<JiraConnection>
{
    public void Configure(EntityTypeBuilder<JiraConnection> b)
    {
        b.ToTable("jira_connections", t =>
        {
            t.HasCheckConstraint("ck_jira_connections_interval", "sync_interval_minutes BETWEEN 15 AND 1440");
            t.HasCheckConstraint("ck_jira_connections_deployment", "deployment IN ('cloud','data_center')");
            // Cloud signs in with account e-mail and API token; Data Center with a personal access token alone.
            t.HasCheckConstraint("ck_jira_connections_email", "(deployment = 'cloud') = (account_email IS NOT NULL)");
        });
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.BaseUrl).HasColumnName("base_url").HasMaxLength(300);
        b.Property(x => x.Deployment).HasColumnName("deployment").HasMaxLength(20).HasConversion(SnakeEnum.Converter<JiraDeployment>());
        b.Property(x => x.AccountEmail).HasColumnName("account_email").HasMaxLength(254);
        b.Property(x => x.TokenProtected).HasColumnName("token_protected").HasMaxLength(4000);
        b.Property(x => x.TokenHint).HasColumnName("token_hint").HasMaxLength(8);
        b.Property(x => x.ProjectKey).HasColumnName("project_key").HasMaxLength(20);
        b.Property(x => x.IssueType).HasColumnName("issue_type").HasMaxLength(100);
        b.Property(x => x.Enabled).HasColumnName("enabled");
        b.Property(x => x.SyncIntervalMinutes).HasColumnName("sync_interval_minutes");
        b.Property(x => x.ServerVersion).HasColumnName("server_version").HasMaxLength(50);
        b.Property(x => x.AccountName).HasColumnName("account_name").HasMaxLength(200);
        b.Property(x => x.LastCheckedAt).HasColumnName("last_checked_at");
        b.Property(x => x.LastSyncAt).HasColumnName("last_sync_at");
        b.Property(x => x.RetryAt).HasColumnName("retry_at");
        b.Property(x => x.ConsecutiveFailures).HasColumnName("consecutive_failures");
        b.Property(x => x.LastError).HasColumnName("last_error").HasMaxLength(50);
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        b.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        b.HasIndex(x => x.TenantId).IsUnique();
    }
}

internal sealed class JiraLinkConfiguration : IEntityTypeConfiguration<JiraLink>
{
    public void Configure(EntityTypeBuilder<JiraLink> b)
    {
        b.ToTable("jira_links", t =>
        {
            t.HasCheckConstraint("ck_jira_links_issue_key", "issue_key ~ '^[A-Z][A-Z0-9_]{0,19}-[1-9][0-9]{0,9}$'");
            t.HasCheckConstraint("ck_jira_links_unlinked", "(unlinked_at IS NULL) = (unlink_reason IS NULL)");
            t.HasCheckConstraint("ck_jira_links_category", "status_category IN ('unknown','to_do','in_progress','done')");
        });
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ConnectionId).HasColumnName("connection_id");
        b.Property(x => x.CampaignId).HasColumnName("campaign_id");
        b.Property(x => x.TaskId).HasColumnName("task_id");
        b.Property(x => x.IssueKey).HasColumnName("issue_key").HasMaxLength(32);
        b.Property(x => x.IssueId).HasColumnName("issue_id").HasMaxLength(32);
        b.Property(x => x.CreatedInJira).HasColumnName("created_in_jira");
        b.Property(x => x.LinkedAt).HasColumnName("linked_at");
        b.Property(x => x.LinkedBy).HasColumnName("linked_by");
        b.Property(x => x.UnlinkedAt).HasColumnName("unlinked_at");
        b.Property(x => x.UnlinkedBy).HasColumnName("unlinked_by");
        b.Property(x => x.UnlinkReason).HasColumnName("unlink_reason").HasMaxLength(500);
        b.Property(x => x.StatusName).HasColumnName("status_name").HasMaxLength(100);
        b.Property(x => x.StatusCategory).HasColumnName("status_category").HasMaxLength(20).HasConversion(SnakeEnum.Converter<JiraStatusCategory>());
        b.Property(x => x.Resolution).HasColumnName("resolution").HasMaxLength(100);
        b.Property(x => x.IssueUpdatedAt).HasColumnName("issue_updated_at");
        b.Property(x => x.LastSyncAt).HasColumnName("last_sync_at");
        b.Property(x => x.LastError).HasColumnName("last_error").HasMaxLength(50);
        b.Ignore(x => x.Active);
        // One live link per task and per issue: two tasks pointing at one ticket would make its status mean two things.
        b.HasIndex(x => new { x.TenantId, x.TaskId }).IsUnique().HasFilter("unlinked_at IS NULL");
        b.HasIndex(x => new { x.TenantId, x.IssueId }).IsUnique().HasFilter("unlinked_at IS NULL");
        b.HasIndex(x => new { x.TenantId, x.CampaignId });
        b.HasOne<JiraConnection>().WithMany().HasForeignKey(x => new { x.TenantId, x.ConnectionId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<CampaignTask>().WithMany().HasForeignKey(x => new { x.TenantId, x.TaskId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Campaign>().WithMany().HasForeignKey(x => new { x.TenantId, x.CampaignId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class JiraIssueObservationConfiguration : IEntityTypeConfiguration<JiraIssueObservation>
{
    public void Configure(EntityTypeBuilder<JiraIssueObservation> b)
    {
        b.ToTable("jira_issue_observations", t => t.HasCheckConstraint("ck_jira_issue_observations_category",
            "status_category IN ('unknown','to_do','in_progress','done')"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.LinkId).HasColumnName("link_id");
        b.Property(x => x.ObservedAt).HasColumnName("observed_at");
        b.Property(x => x.StatusName).HasColumnName("status_name").HasMaxLength(100);
        b.Property(x => x.StatusCategory).HasColumnName("status_category").HasMaxLength(20).HasConversion(SnakeEnum.Converter<JiraStatusCategory>());
        b.Property(x => x.Resolution).HasColumnName("resolution").HasMaxLength(100);
        b.Property(x => x.IssueUpdatedAt).HasColumnName("issue_updated_at");
        b.Property(x => x.Error).HasColumnName("error").HasMaxLength(50);
        b.HasIndex(x => new { x.TenantId, x.LinkId, x.ObservedAt });
        b.HasOne<JiraLink>().WithMany().HasForeignKey(x => new { x.TenantId, x.LinkId })
            .HasPrincipalKey(l => new { l.TenantId, l.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
