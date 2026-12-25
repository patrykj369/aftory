// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Evidence;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Planning;
using Aftory.Domain.Products;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aftory.Infrastructure.Persistence.Configurations;

internal sealed class CatalogActionConfiguration : IEntityTypeConfiguration<CatalogAction>
{
    public void Configure(EntityTypeBuilder<CatalogAction> b)
    {
        b.ToTable("catalog_actions", t =>
        {
            t.HasCheckConstraint("ck_catalog_actions_minutes", "expected_minutes >= 0 AND expected_minutes <= 100000");
            t.HasCheckConstraint("ck_catalog_actions_wait", "wait_hours IS NULL OR wait_hours >= 0");
        });
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(200);
        b.Property(x => x.Type).HasColumnName("type").HasMaxLength(40).HasConversion(SnakeEnum.Converter<ActionType>());
        b.Property(x => x.OwnerRef).HasColumnName("owner_ref").HasMaxLength(200);
        b.Property(x => x.Resolutions).HasColumnName("resolutions");
        b.Property(x => x.CostMode).HasColumnName("cost_mode").HasMaxLength(20).HasConversion(SnakeEnum.Converter<ActionCostMode>());
        b.Property(x => x.ExpectedMinutes).HasColumnName("expected_minutes");
        b.Property(x => x.WaitHours).HasColumnName("wait_hours");
        b.Property(x => x.RequiresCustomerContact).HasColumnName("requires_customer_contact");
        b.Property(x => x.OfflineReport).HasColumnName("offline_report");
        b.Property(x => x.SourceId).HasColumnName("source_id");
        b.Property(x => x.ProductId).HasColumnName("product_id");
        b.Property(x => x.CustomerId).HasColumnName("customer_id");
        b.Property(x => x.Environment).HasColumnName("environment").HasMaxLength(20).HasConversion(SnakeEnum.Converter<InstallationEnvironment>());
        b.Property(x => x.Active).HasColumnName("active");
        b.Property(x => x.Revision).HasColumnName("revision").IsConcurrencyToken();
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        b.HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
        b.HasOne<Source>().WithMany().HasForeignKey(x => new { x.TenantId, x.SourceId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Product>().WithMany().HasForeignKey(x => new { x.TenantId, x.ProductId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Customer>().WithMany().HasForeignKey(x => new { x.TenantId, x.CustomerId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CatalogActionRevisionConfiguration : IEntityTypeConfiguration<CatalogActionRevision>
{
    public void Configure(EntityTypeBuilder<CatalogActionRevision> b)
    {
        b.ToTable("catalog_action_revisions");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ActionId).HasColumnName("action_id");
        b.Property(x => x.Revision).HasColumnName("revision");
        b.Property(x => x.Changes).HasColumnName("changes").HasColumnType("jsonb");
        b.Property(x => x.ExpectedMinutes).HasColumnName("expected_minutes");
        b.Property(x => x.ActorId).HasColumnName("actor_id");
        b.Property(x => x.OccurredAt).HasColumnName("occurred_at");
        b.HasIndex(x => new { x.TenantId, x.ActionId, x.Revision }).IsUnique();
        b.HasOne<CatalogAction>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActionId })
            .HasPrincipalKey(a => new { a.TenantId, a.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PlanningConstraintConfiguration : IEntityTypeConfiguration<PlanningConstraint>
{
    public void Configure(EntityTypeBuilder<PlanningConstraint> b)
    {
        b.ToTable("planning_constraints", t =>
        {
            // A contact ban names a customer or an installation; an unavailable action also names the action.
            t.HasCheckConstraint("ck_planning_constraints_target",
                "(customer_id IS NOT NULL OR installation_id IS NOT NULL) AND (kind <> 'action_unavailable' OR action_id IS NOT NULL)");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Kind).HasColumnName("kind").HasMaxLength(40).HasConversion(SnakeEnum.Converter<ConstraintKind>());
        b.Property(x => x.CustomerId).HasColumnName("customer_id");
        b.Property(x => x.InstallationId).HasColumnName("installation_id");
        b.Property(x => x.ActionId).HasColumnName("action_id");
        b.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(500);
        b.Property(x => x.ValidUntil).HasColumnName("valid_until");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.RemovedAt).HasColumnName("removed_at");
        b.Property(x => x.RemovedBy).HasColumnName("removed_by");
        b.Property(x => x.RemovalReason).HasColumnName("removal_reason").HasMaxLength(500);
        b.HasIndex(x => new { x.TenantId, x.RemovedAt });
        b.HasOne<Customer>().WithMany().HasForeignKey(x => new { x.TenantId, x.CustomerId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Installation>().WithMany().HasForeignKey(x => new { x.TenantId, x.InstallationId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<CatalogAction>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActionId })
            .HasPrincipalKey(a => new { a.TenantId, a.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CampaignPlanConfiguration : IEntityTypeConfiguration<CampaignPlan>
{
    public void Configure(EntityTypeBuilder<CampaignPlan> b)
    {
        b.ToTable("campaign_plans", t => t.HasCheckConstraint("ck_campaign_plans_budget", "budget_minutes IS NULL OR budget_minutes >= 0"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.CampaignId).HasColumnName("campaign_id");
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasConversion(SnakeEnum.Converter<PlanStatus>());
        b.Property(x => x.BudgetMinutes).HasColumnName("budget_minutes");
        b.Property(x => x.AllowCustomerContact).HasColumnName("allow_customer_contact");
        b.Property(x => x.AllowOfflineReports).HasColumnName("allow_offline_reports");
        b.Property(x => x.JobId).HasColumnName("job_id");
        b.Property(x => x.Algorithm).HasColumnName("algorithm").HasMaxLength(40);
        b.Property(x => x.Mode).HasColumnName("mode").HasMaxLength(20);
        b.Property(x => x.HeuristicReason).HasColumnName("heuristic_reason").HasMaxLength(40);
        b.Property(x => x.ExpectedMinutes).HasColumnName("expected_minutes");
        b.Property(x => x.CoveredGaps).HasColumnName("covered_gaps");
        b.Property(x => x.TotalGaps).HasColumnName("total_gaps");
        b.Property(x => x.InputDigest).HasColumnName("input_digest").HasMaxLength(64);
        b.Property(x => x.Snapshot).HasColumnName("snapshot").HasColumnType("jsonb");
        b.Property(x => x.Result).HasColumnName("result").HasColumnType("jsonb");
        b.Property(x => x.ElapsedMs).HasColumnName("elapsed_ms");
        b.Property(x => x.Failure).HasColumnName("failure").HasMaxLength(500);
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.ComputedAt).HasColumnName("computed_at");
        b.Property(x => x.ApprovedAt).HasColumnName("approved_at");
        b.Property(x => x.ApprovedBy).HasColumnName("approved_by");
        b.HasIndex(x => new { x.TenantId, x.CampaignId, x.CreatedAt });
        b.HasOne<Aftory.Domain.Campaigns.Campaign>().WithMany().HasForeignKey(x => new { x.TenantId, x.CampaignId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CompanyPlanConfiguration : IEntityTypeConfiguration<CompanyPlan>
{
    public void Configure(EntityTypeBuilder<CompanyPlan> b)
    {
        b.ToTable("company_plans", t => t.HasCheckConstraint("ck_company_plans_budget", "budget_minutes >= 0"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.BudgetMinutes).HasColumnName("budget_minutes");
        b.Property(x => x.AllowCustomerContact).HasColumnName("allow_customer_contact");
        b.Property(x => x.AllowOfflineReports).HasColumnName("allow_offline_reports");
        b.Property(x => x.Algorithm).HasColumnName("algorithm").HasMaxLength(40);
        b.Property(x => x.Mode).HasColumnName("mode").HasMaxLength(20);
        b.Property(x => x.ExpectedMinutes).HasColumnName("expected_minutes");
        b.Property(x => x.CoveredGaps).HasColumnName("covered_gaps");
        b.Property(x => x.TotalGaps).HasColumnName("total_gaps");
        b.Property(x => x.InputDigest).HasColumnName("input_digest").HasMaxLength(64);
        b.Property(x => x.Snapshot).HasColumnName("snapshot").HasColumnType("jsonb");
        b.Property(x => x.Result).HasColumnName("result").HasColumnType("jsonb");
        b.Property(x => x.ApprovedAt).HasColumnName("approved_at");
        b.Property(x => x.ApprovedBy).HasColumnName("approved_by");
        b.HasIndex(x => new { x.TenantId, x.ApprovedAt });
        b.HasOne<Aftory.Domain.Identity.Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}
