// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Campaigns;
using Aftory.Domain.Findings;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.KnownIssues;
using Aftory.Domain.Products;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aftory.Infrastructure.Persistence.Configurations;

// Every reference goes through (tenant_id, id), as in the registries (ADR-007, T-SEC-01).

internal sealed class CampaignConfiguration : IEntityTypeConfiguration<Campaign>
{
    public void Configure(EntityTypeBuilder<Campaign> b)
    {
        b.ToTable("campaigns", t => t.HasCheckConstraint("ck_campaigns_subject", "num_nonnulls(vulnerability_id, known_issue_id) = 1"));
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ProductId).HasColumnName("product_id");
        b.Property(x => x.VulnerabilityId).HasColumnName("vulnerability_id");
        b.Property(x => x.KnownIssueId).HasColumnName("known_issue_id");
        b.Ignore(x => x.Subject);
        b.Property(x => x.Title).HasColumnName("title").HasMaxLength(Campaign.MaxTitleLength);
        b.Property(x => x.OwnerRef).HasColumnName("owner_ref").HasMaxLength(200);
        b.Property(x => x.TargetReleaseId).HasColumnName("target_release_id");
        b.Property(x => x.DueAt).HasColumnName("due_at");
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(30).HasConversion(SnakeEnum.Converter<CampaignStatus>());
        b.Property(x => x.ScopeRevision).HasColumnName("scope_revision").IsConcurrencyToken();
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        b.HasIndex(x => new { x.TenantId, x.CreatedAt });
        // One running campaign per product and vulnerability or known issue; closed ones stay as history.
        b.HasIndex(x => new { x.TenantId, x.ProductId, x.VulnerabilityId }).IsUnique()
            .HasFilter("status IN ('open', 'reopened')").HasDatabaseName("ux_campaigns_running");
        b.HasIndex(x => new { x.TenantId, x.ProductId, x.KnownIssueId }).IsUnique()
            .HasFilter("status IN ('open', 'reopened') AND known_issue_id IS NOT NULL").HasDatabaseName("ux_campaigns_running_issue");
        b.HasOne<Product>().WithMany().HasForeignKey(x => new { x.TenantId, x.ProductId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Vulnerability>().WithMany().HasForeignKey(x => new { x.TenantId, x.VulnerabilityId })
            .HasPrincipalKey(v => new { v.TenantId, v.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<KnownIssue>().WithMany().HasForeignKey(x => new { x.TenantId, x.KnownIssueId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Release>().WithMany().HasForeignKey(x => new { x.TenantId, x.TargetReleaseId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CampaignInstallationConfiguration : IEntityTypeConfiguration<CampaignInstallation>
{
    public void Configure(EntityTypeBuilder<CampaignInstallation> b)
    {
        b.ToTable("campaign_installations");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.CampaignId).HasColumnName("campaign_id");
        b.Property(x => x.InstallationId).HasColumnName("installation_id");
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasConversion(SnakeEnum.Converter<CampaignInstallationStatus>());
        b.Property(x => x.InclusionReason).HasColumnName("inclusion_reason").HasMaxLength(40);
        b.Property(x => x.IncludedAt).HasColumnName("included_at");
        b.Property(x => x.IncludedInRevision).HasColumnName("included_in_revision");
        b.Property(x => x.ExcludedAt).HasColumnName("excluded_at");
        b.Property(x => x.ExclusionReason).HasColumnName("exclusion_reason").HasMaxLength(2000);
        b.Property(x => x.TargetReleaseId).HasColumnName("target_release_id");
        b.HasIndex(x => new { x.TenantId, x.CampaignId, x.InstallationId }).IsUnique();
        b.HasOne<Release>().WithMany().HasForeignKey(x => new { x.TenantId, x.TargetReleaseId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Campaign>().WithMany().HasForeignKey(x => new { x.TenantId, x.CampaignId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Installation>().WithMany().HasForeignKey(x => new { x.TenantId, x.InstallationId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CampaignScopeEventConfiguration : IEntityTypeConfiguration<CampaignScopeEvent>
{
    public void Configure(EntityTypeBuilder<CampaignScopeEvent> b)
    {
        b.ToTable("campaign_scope_events");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.CampaignId).HasColumnName("campaign_id");
        b.Property(x => x.Revision).HasColumnName("revision");
        b.Property(x => x.Action).HasColumnName("action").HasMaxLength(20);
        b.Property(x => x.InstallationIds).HasColumnName("installation_ids");
        b.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(2000);
        b.Property(x => x.ActorId).HasColumnName("actor_id");
        b.Property(x => x.OccurredAt).HasColumnName("occurred_at");
        b.HasIndex(x => new { x.TenantId, x.CampaignId, x.Revision });
        b.HasOne<Campaign>().WithMany().HasForeignKey(x => new { x.TenantId, x.CampaignId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CampaignTaskConfiguration : IEntityTypeConfiguration<CampaignTask>
{
    public void Configure(EntityTypeBuilder<CampaignTask> b)
    {
        b.ToTable("campaign_tasks");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.CampaignId).HasColumnName("campaign_id");
        b.Property(x => x.InstallationId).HasColumnName("installation_id");
        b.Property(x => x.Type).HasColumnName("type").HasMaxLength(20).HasConversion(SnakeEnum.Converter<CampaignTaskType>());
        b.Property(x => x.Title).HasColumnName("title").HasMaxLength(200);
        b.Property(x => x.OwnerRef).HasColumnName("owner_ref").HasMaxLength(200);
        b.Property(x => x.DueAt).HasColumnName("due_at");
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasConversion(SnakeEnum.Converter<CampaignTaskStatus>());
        b.Property(x => x.Result).HasColumnName("result").HasMaxLength(2000);
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        b.Property(x => x.CompletedAt).HasColumnName("completed_at");
        b.Property(x => x.PlanId).HasColumnName("plan_id");
        b.Property(x => x.PlanCandidateId).HasColumnName("plan_candidate_id").HasMaxLength(80);
        b.HasIndex(x => new { x.TenantId, x.CampaignId, x.CreatedAt });
        // One open task per plan step in a campaign: approving the same plan again, or an identical one, creates nothing new.
        b.HasIndex(x => new { x.TenantId, x.CampaignId, x.PlanCandidateId }).IsUnique()
            .HasFilter("plan_candidate_id IS NOT NULL AND status IN ('open', 'in_progress')");
        b.HasOne<Campaign>().WithMany().HasForeignKey(x => new { x.TenantId, x.CampaignId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Installation>().WithMany().HasForeignKey(x => new { x.TenantId, x.InstallationId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CampaignCommunicationConfiguration : IEntityTypeConfiguration<CampaignCommunication>
{
    public void Configure(EntityTypeBuilder<CampaignCommunication> b)
    {
        b.ToTable("campaign_communications");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.CampaignId).HasColumnName("campaign_id");
        b.Property(x => x.InstallationId).HasColumnName("installation_id");
        b.Property(x => x.Channel).HasColumnName("channel").HasMaxLength(20).HasConversion(SnakeEnum.Converter<CommunicationChannel>());
        b.Property(x => x.RecipientRef).HasColumnName("recipient_ref").HasMaxLength(200);
        b.Property(x => x.OccurredAt).HasColumnName("occurred_at");
        b.Property(x => x.Outcome).HasColumnName("outcome").HasMaxLength(2000);
        b.Property(x => x.RecordedAt).HasColumnName("recorded_at");
        b.Property(x => x.RecordedBy).HasColumnName("recorded_by");
        b.HasIndex(x => new { x.TenantId, x.CampaignId, x.OccurredAt });
        b.HasOne<Campaign>().WithMany().HasForeignKey(x => new { x.TenantId, x.CampaignId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Installation>().WithMany().HasForeignKey(x => new { x.TenantId, x.InstallationId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CampaignWaiverConfiguration : IEntityTypeConfiguration<CampaignWaiver>
{
    public void Configure(EntityTypeBuilder<CampaignWaiver> b)
    {
        b.ToTable("campaign_exceptions", t => t.HasCheckConstraint("ck_campaign_exceptions_expiry", "expires_at > granted_at"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.CampaignId).HasColumnName("campaign_id");
        b.Property(x => x.InstallationId).HasColumnName("installation_id");
        b.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(2000);
        b.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        b.Property(x => x.GrantedAt).HasColumnName("granted_at");
        b.Property(x => x.GrantedBy).HasColumnName("granted_by");
        b.Property(x => x.RevokedAt).HasColumnName("revoked_at");
        b.Property(x => x.RevokedBy).HasColumnName("revoked_by");
        b.Property(x => x.RevocationReason).HasColumnName("revocation_reason").HasMaxLength(2000);
        // At most one exception not revoked per installation in a campaign; an expired one is replaced by revoking it first.
        b.HasIndex(x => new { x.TenantId, x.CampaignId, x.InstallationId }).IsUnique().HasFilter("revoked_at IS NULL");
        b.HasOne<Campaign>().WithMany().HasForeignKey(x => new { x.TenantId, x.CampaignId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Installation>().WithMany().HasForeignKey(x => new { x.TenantId, x.InstallationId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CampaignStatusEventConfiguration : IEntityTypeConfiguration<CampaignStatusEvent>
{
    public void Configure(EntityTypeBuilder<CampaignStatusEvent> b)
    {
        b.ToTable("campaign_status_events");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.CampaignId).HasColumnName("campaign_id");
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(30).HasConversion(SnakeEnum.Converter<CampaignStatus>());
        b.Property(x => x.PreviousStatus).HasColumnName("previous_status").HasMaxLength(30).HasConversion(SnakeEnum.Converter<CampaignStatus>());
        b.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(2000);
        b.Property(x => x.Causes).HasColumnName("causes");
        b.Property(x => x.Snapshot).HasColumnName("snapshot").HasColumnType("jsonb");
        b.Property(x => x.ScopeRevision).HasColumnName("scope_revision");
        b.Property(x => x.PolicyRevision).HasColumnName("policy_revision");
        b.Property(x => x.ActorId).HasColumnName("actor_id");
        b.Property(x => x.OccurredAt).HasColumnName("occurred_at");
        b.HasIndex(x => new { x.TenantId, x.CampaignId, x.OccurredAt });
        b.HasOne<Campaign>().WithMany().HasForeignKey(x => new { x.TenantId, x.CampaignId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CampaignReportConfiguration : IEntityTypeConfiguration<CampaignReport>
{
    public void Configure(EntityTypeBuilder<CampaignReport> b)
    {
        b.ToTable("campaign_reports", t => t.HasCheckConstraint("ck_campaign_reports_sha256", "content_sha256 ~ '^[0-9a-f]{64}$'"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.CampaignId).HasColumnName("campaign_id");
        b.Property(x => x.CampaignStatus).HasColumnName("campaign_status").HasMaxLength(30).HasConversion(SnakeEnum.Converter<CampaignStatus>());
        b.Property(x => x.ScopeRevision).HasColumnName("scope_revision");
        b.Property(x => x.PolicyRevision).HasColumnName("policy_revision");
        b.Property(x => x.EvaluatedAt).HasColumnName("evaluated_at");
        b.Property(x => x.Installations).HasColumnName("installations");
        b.Property(x => x.Content).HasColumnName("content").HasColumnType("text");
        b.Property(x => x.ContentSha256).HasColumnName("content_sha256").HasMaxLength(64);
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.HasIndex(x => new { x.TenantId, x.CampaignId, x.CreatedAt });
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.HasOne<Campaign>().WithMany().HasForeignKey(x => new { x.TenantId, x.CampaignId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ReportEvaluationConfiguration : IEntityTypeConfiguration<ReportEvaluation>
{
    public void Configure(EntityTypeBuilder<ReportEvaluation> b)
    {
        b.ToTable("report_evaluations", t => t.HasCheckConstraint("ck_report_evaluations_subject", "num_nonnulls(vulnerability_id, known_issue_id) = 1"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ReportId).HasColumnName("report_id");
        b.Property(x => x.CampaignId).HasColumnName("campaign_id");
        b.Property(x => x.InstallationId).HasColumnName("installation_id");
        b.Property(x => x.VulnerabilityId).HasColumnName("vulnerability_id");
        b.Property(x => x.KnownIssueId).HasColumnName("known_issue_id");
        b.Property(x => x.State).HasColumnName("state").HasMaxLength(30);
        b.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(100);
        b.Property(x => x.ValidUntil).HasColumnName("valid_until");
        b.Property(x => x.InputObservationIds).HasColumnName("input_observation_ids");
        b.Property(x => x.AssessmentIds).HasColumnName("assessment_ids");
        b.Property(x => x.ReleaseIds).HasColumnName("release_ids");
        b.Property(x => x.PolicyRevision).HasColumnName("policy_revision");
        b.Property(x => x.EvaluatedAt).HasColumnName("evaluated_at");
        b.HasIndex(x => new { x.TenantId, x.ReportId });
        b.HasIndex(x => new { x.TenantId, x.InstallationId });
        b.HasOne<CampaignReport>().WithMany().HasForeignKey(x => new { x.TenantId, x.ReportId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Installation>().WithMany().HasForeignKey(x => new { x.TenantId, x.InstallationId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CustomerEvidencePackConfiguration : IEntityTypeConfiguration<CustomerEvidencePack>
{
    public void Configure(EntityTypeBuilder<CustomerEvidencePack> b)
    {
        b.ToTable("customer_evidence_packs", t => t.HasCheckConstraint("ck_customer_evidence_packs_sha256", "content_sha256 ~ '^[0-9a-f]{64}$'"));
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.CustomerId).HasColumnName("customer_id");
        b.Property(x => x.Campaigns).HasColumnName("campaigns");
        b.Property(x => x.Installations).HasColumnName("installations");
        b.Property(x => x.Content).HasColumnName("content").HasColumnType("text");
        b.Property(x => x.ContentSha256).HasColumnName("content_sha256").HasMaxLength(64);
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.HasIndex(x => new { x.TenantId, x.CustomerId, x.CreatedAt });
        b.HasOne<Customer>().WithMany().HasForeignKey(x => new { x.TenantId, x.CustomerId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
