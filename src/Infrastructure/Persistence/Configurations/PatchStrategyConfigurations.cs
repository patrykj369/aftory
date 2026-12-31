// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Campaigns;
using Aftory.Domain.Findings;
using Aftory.Domain.KnownIssues;
using Aftory.Domain.Products;
using Aftory.Domain.Strategies;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aftory.Infrastructure.Persistence.Configurations;

internal sealed class PatchComparisonConfiguration : IEntityTypeConfiguration<PatchComparison>
{
    public void Configure(EntityTypeBuilder<PatchComparison> b)
    {
        b.ToTable("patch_comparisons", t => t.HasCheckConstraint("ck_patch_comparisons_subject", "num_nonnulls(vulnerability_id, known_issue_id) = 1"));
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ProductId).HasColumnName("product_id");
        b.Property(x => x.VulnerabilityId).HasColumnName("vulnerability_id");
        b.Property(x => x.KnownIssueId).HasColumnName("known_issue_id");
        b.Property(x => x.Title).HasColumnName("title").HasMaxLength(PatchComparison.MaxTitleLength);
        b.Property(x => x.Request).HasColumnName("request");
        b.Property(x => x.Document).HasColumnName("document");
        b.Property(x => x.Sha256).HasColumnName("sha256").HasMaxLength(64);
        b.Property(x => x.InputSha256).HasColumnName("input_sha256").HasMaxLength(64);
        b.Property(x => x.RelatedProducts).HasColumnName("related_products").HasColumnType("uuid[]");
        b.Property(x => x.OutsideAccess).HasColumnName("outside_access");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.HasIndex(x => new { x.TenantId, x.ProductId, x.CreatedAt });
        b.HasOne<Product>().WithMany().HasForeignKey(x => new { x.TenantId, x.ProductId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Vulnerability>().WithMany().HasForeignKey(x => new { x.TenantId, x.VulnerabilityId })
            .HasPrincipalKey(v => new { v.TenantId, v.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<KnownIssue>().WithMany().HasForeignKey(x => new { x.TenantId, x.KnownIssueId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PatchDecisionConfiguration : IEntityTypeConfiguration<PatchDecision>
{
    public void Configure(EntityTypeBuilder<PatchDecision> b)
    {
        b.ToTable("patch_decisions");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ProductId).HasColumnName("product_id");
        b.Property(x => x.ComparisonId).HasColumnName("comparison_id");
        b.Property(x => x.CampaignId).HasColumnName("campaign_id");
        b.Property(x => x.StrategyKey).HasColumnName("strategy_key").HasMaxLength(40);
        b.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(PatchDecision.MaxReasonLength);
        b.Property(x => x.WasRecommended).HasColumnName("was_recommended");
        b.Property(x => x.ReplacesId).HasColumnName("replaces_id");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.HasIndex(x => new { x.TenantId, x.CampaignId, x.CreatedAt });
        // A decision is replaced once, so two people who decide at the same time do not both win.
        b.HasIndex(x => new { x.TenantId, x.ReplacesId }).IsUnique().HasFilter("replaces_id IS NOT NULL");
        b.HasOne<Product>().WithMany().HasForeignKey(x => new { x.TenantId, x.ProductId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<PatchComparison>().WithMany().HasForeignKey(x => new { x.TenantId, x.ComparisonId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Campaign>().WithMany().HasForeignKey(x => new { x.TenantId, x.CampaignId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
