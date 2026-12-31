// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using Aftory.Domain.Environments;
using Aftory.Domain.Findings;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.KnownIssues;
using Aftory.Domain.Products;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aftory.Infrastructure.Persistence.Configurations;

internal sealed class KnownIssueConfiguration : IEntityTypeConfiguration<KnownIssue>
{
    public void Configure(EntityTypeBuilder<KnownIssue> b)
    {
        b.ToTable("known_issues");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ProductId).HasColumnName("product_id");
        b.Property(x => x.ExternalId).HasColumnName("external_id").HasMaxLength(KnownIssue.MaxExternalIdLength);
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasConversion(SnakeEnum.Converter<KnownIssueStatus>());
        b.Property(x => x.Revision).HasColumnName("revision").IsConcurrencyToken();
        b.Property(x => x.ApprovedRevision).HasColumnName("approved_revision");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        b.Property(x => x.WithdrawnAt).HasColumnName("withdrawn_at");
        b.Property(x => x.WithdrawnBy).HasColumnName("withdrawn_by");
        b.Property(x => x.WithdrawnReason).HasColumnName("withdrawn_reason").HasMaxLength(1000);
        b.Ignore(x => x.CountingRevision);
        // The producer's number names one issue of the product.
        b.HasIndex(x => new { x.TenantId, x.ProductId, x.ExternalId }).IsUnique().HasDatabaseName("ux_known_issues_external_id");
        b.HasIndex(x => new { x.TenantId, x.UpdatedAt });
        b.HasOne<Product>().WithMany().HasForeignKey(x => new { x.TenantId, x.ProductId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t => t.HasCheckConstraint("ck_known_issues_revision", "revision >= 1 AND (approved_revision IS NULL OR approved_revision BETWEEN 1 AND revision)"));
        b.ToTable(t => t.HasCheckConstraint("ck_known_issues_status",
            "(status = 'draft' AND approved_revision IS NULL) OR (status = 'approved' AND approved_revision IS NOT NULL) OR (status = 'withdrawn' AND withdrawn_at IS NOT NULL AND withdrawn_reason IS NOT NULL)"));
    }
}

internal sealed class KnownIssueRevisionConfiguration : IEntityTypeConfiguration<KnownIssueRevision>
{
    public void Configure(EntityTypeBuilder<KnownIssueRevision> b)
    {
        b.ToTable("known_issue_revisions");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.IssueId).HasColumnName("issue_id");
        b.Property(x => x.Number).HasColumnName("number");
        b.Property(x => x.Category).HasColumnName("category").HasMaxLength(30).HasConversion(SnakeEnum.Converter<KnownIssueCategory>());
        b.Property(x => x.Severity).HasColumnName("severity").HasMaxLength(20).HasConversion(SnakeEnum.Converter<KnownIssueSeverity>());
        b.Property(x => x.Title).HasColumnName("title").HasMaxLength(KnownIssueRevision.MaxTitleLength);
        b.Property(x => x.Symptoms).HasColumnName("symptoms").HasMaxLength(KnownIssueRevision.MaxTextLength);
        b.Property(x => x.BusinessImpact).HasColumnName("business_impact").HasMaxLength(KnownIssueRevision.MaxTextLength);
        b.Property(x => x.Workaround).HasColumnName("workaround").HasMaxLength(20).HasConversion(SnakeEnum.Converter<WorkaroundState>());
        b.Property(x => x.WorkaroundText).HasColumnName("workaround_text").HasMaxLength(KnownIssueRevision.MaxTextLength);
        b.Property(x => x.ComponentPurls).HasColumnName("component_purls");
        b.Property(x => x.RelatedIssueIds).HasColumnName("related_issue_ids");
        b.Property(x => x.ConditionNote).HasColumnName("condition_note").HasMaxLength(KnownIssueRevision.MaxConditionNoteLength);
        b.Property(x => x.Conditions).HasColumnName("conditions").HasColumnType("jsonb").HasDefaultValueSql("'[]'::jsonb").HasConversion(
            v => JsonSerializer.Serialize(v, JsonSerializerOptions.Web), v => JsonSerializer.Deserialize<List<ComponentRange>>(v, JsonSerializerOptions.Web) ?? new(),
            new ValueComparer<List<ComponentRange>>((a, c) => ReferenceEquals(a, c), v => v.Count, v => v));
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.ApprovedAt).HasColumnName("approved_at");
        b.Property(x => x.ApprovedBy).HasColumnName("approved_by");
        b.HasIndex(x => new { x.TenantId, x.IssueId, x.Number }).IsUnique();
        b.HasOne<KnownIssue>().WithMany().HasForeignKey(x => new { x.TenantId, x.IssueId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t => t.HasCheckConstraint("ck_known_issue_revisions_number", "number >= 1"));
        b.ToTable(t => t.HasCheckConstraint("ck_known_issue_revisions_workaround", "workaround <> 'available' OR workaround_text IS NOT NULL"));
    }
}

internal sealed class KnownIssueAssessmentConfiguration : IEntityTypeConfiguration<KnownIssueAssessment>
{
    public void Configure(EntityTypeBuilder<KnownIssueAssessment> b)
    {
        b.ToTable("known_issue_assessments");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.IssueId).HasColumnName("issue_id");
        b.Property(x => x.ReleaseId).HasColumnName("release_id");
        b.Property(x => x.Revision).HasColumnName("revision");
        b.Property(x => x.Outcome).HasColumnName("outcome").HasMaxLength(20).HasConversion(SnakeEnum.Converter<AssessmentOutcome>());
        b.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(KnownIssueAssessment.MaxReasonLength);
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasConversion(SnakeEnum.Converter<AssessmentStatus>());
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.ApprovedAt).HasColumnName("approved_at");
        b.Property(x => x.ApprovedBy).HasColumnName("approved_by");
        b.Property(x => x.ReviewReason).HasColumnName("review_reason").HasMaxLength(1000);
        b.Property(x => x.ReviewRequiredAt).HasColumnName("review_required_at");
        b.Property(x => x.ReviewRequiredBy).HasColumnName("review_required_by");
        b.Property(x => x.SupersededAt).HasColumnName("superseded_at");
        b.HasIndex(x => new { x.TenantId, x.IssueId, x.ReleaseId, x.Revision }).IsUnique();
        // At most one revision per issue and release counts at any time.
        b.HasIndex(x => new { x.TenantId, x.IssueId, x.ReleaseId }).IsUnique()
            .HasFilter("status IN ('approved', 'review_required')").HasDatabaseName("ux_known_issue_assessments_current");
        b.HasIndex(x => new { x.TenantId, x.ReleaseId, x.Status });
        b.HasOne<KnownIssue>().WithMany().HasForeignKey(x => new { x.TenantId, x.IssueId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Release>().WithMany().HasForeignKey(x => new { x.TenantId, x.ReleaseId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t => t.HasCheckConstraint("ck_known_issue_assessments_revision", "revision >= 1"));
        b.ToTable(t => t.HasCheckConstraint("ck_known_issue_assessments_approval",
            "(status = 'draft' AND approved_at IS NULL) OR status = 'superseded' OR (status IN ('approved', 'review_required') AND approved_at IS NOT NULL)"));
    }
}

internal sealed class KnownIssueReferenceConfiguration : IEntityTypeConfiguration<KnownIssueReference>
{
    public void Configure(EntityTypeBuilder<KnownIssueReference> b)
    {
        b.ToTable("known_issue_references");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.IssueId).HasColumnName("issue_id");
        b.Property(x => x.System).HasColumnName("system").HasMaxLength(20).HasConversion(SnakeEnum.Converter<IssueReferenceSystem>());
        b.Property(x => x.Key).HasColumnName("key").HasMaxLength(KnownIssueReference.MaxKeyLength);
        b.Property(x => x.Url).HasColumnName("url").HasMaxLength(KnownIssueReference.MaxUrlLength);
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.RemovedAt).HasColumnName("removed_at");
        b.Property(x => x.RemovedBy).HasColumnName("removed_by");
        b.HasIndex(x => new { x.TenantId, x.IssueId });
        b.HasOne<KnownIssue>().WithMany().HasForeignKey(x => new { x.TenantId, x.IssueId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t => t.HasCheckConstraint("ck_known_issue_references_url", "url LIKE 'https://%'"));
    }
}

internal sealed class KnownIssueStatementConfiguration : IEntityTypeConfiguration<KnownIssueStatement>
{
    public void Configure(EntityTypeBuilder<KnownIssueStatement> b)
    {
        b.ToTable("known_issue_statements");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.IssueId).HasColumnName("issue_id");
        b.Property(x => x.InstallationId).HasColumnName("installation_id");
        b.Property(x => x.Kind).HasColumnName("kind").HasMaxLength(30).HasConversion(SnakeEnum.Converter<IssueStatementKind>());
        b.Property(x => x.StatedAt).HasColumnName("stated_at");
        b.Property(x => x.Source).HasColumnName("source").HasMaxLength(KnownIssueStatement.MaxSourceLength);
        b.Property(x => x.Note).HasColumnName("note").HasMaxLength(KnownIssueStatement.MaxNoteLength);
        b.Property(x => x.ReleaseIds).HasColumnName("release_ids");
        b.Property(x => x.RecordedAt).HasColumnName("recorded_at");
        b.Property(x => x.RecordedBy).HasColumnName("recorded_by");
        b.HasIndex(x => new { x.TenantId, x.IssueId, x.InstallationId, x.StatedAt });
        b.HasOne<KnownIssue>().WithMany().HasForeignKey(x => new { x.TenantId, x.IssueId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Installation>().WithMany().HasForeignKey(x => new { x.TenantId, x.InstallationId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
