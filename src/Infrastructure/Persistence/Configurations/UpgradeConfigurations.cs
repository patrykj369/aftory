// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Products;
using Aftory.Domain.Upgrades;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aftory.Infrastructure.Persistence.Configurations;

internal sealed class UpgradePolicyConfiguration : IEntityTypeConfiguration<UpgradePolicy>
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public void Configure(EntityTypeBuilder<UpgradePolicy> b)
    {
        b.ToTable("upgrade_policies");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ProductId).HasColumnName("product_id");
        b.Property(x => x.Revision).HasColumnName("revision");
        b.Property(x => x.Releases).HasColumnName("releases").HasColumnType("jsonb").HasConversion(
            v => JsonSerializer.Serialize(v, Json), v => JsonSerializer.Deserialize<List<ReleaseRequirements>>(v, Json) ?? new List<ReleaseRequirements>(), Written<ReleaseRequirements>());
        b.Property(x => x.Transitions).HasColumnName("transitions").HasColumnType("jsonb").HasConversion(
            v => JsonSerializer.Serialize(v, Json), v => JsonSerializer.Deserialize<List<ReleaseTransition>>(v, Json) ?? new List<ReleaseTransition>(), Written<ReleaseTransition>());
        b.Property(x => x.Note).HasColumnName("note").HasMaxLength(UpgradePolicy.MaxNoteLength);
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.HasIndex(x => new { x.TenantId, x.ProductId, x.Revision }).IsUnique();
        b.HasOne<Product>().WithMany().HasForeignKey(x => new { x.TenantId, x.ProductId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t => t.HasCheckConstraint("ck_upgrade_policies_revision", "revision >= 1"));
    }

    // Rows are written once and never changed, so the list is its own snapshot.
    private static ValueComparer<List<T>> Written<T>() => new((a, b) => ReferenceEquals(a, b), v => v.Count, v => v);
}

internal sealed class InstallationLinkConfiguration : IEntityTypeConfiguration<InstallationLink>
{
    public void Configure(EntityTypeBuilder<InstallationLink> b)
    {
        b.ToTable("installation_links");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.InstallationId).HasColumnName("installation_id");
        b.Property(x => x.UsesInstallationId).HasColumnName("uses_installation_id");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.RemovedAt).HasColumnName("removed_at");
        b.Property(x => x.RemovedBy).HasColumnName("removed_by");
        b.HasIndex(x => new { x.TenantId, x.InstallationId, x.UsesInstallationId }).IsUnique().HasFilter("removed_at IS NULL").HasDatabaseName("ux_installation_links_active");
        b.HasOne<Installation>().WithMany().HasForeignKey(x => new { x.TenantId, x.InstallationId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Installation>().WithMany().HasForeignKey(x => new { x.TenantId, x.UsesInstallationId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t => t.HasCheckConstraint("ck_installation_links_other", "installation_id <> uses_installation_id"));
    }
}

internal sealed class UpgradePlanConfiguration : IEntityTypeConfiguration<UpgradePlan>
{
    public void Configure(EntityTypeBuilder<UpgradePlan> b)
    {
        b.ToTable("upgrade_plans");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.CustomerId).HasColumnName("customer_id");
        b.Property(x => x.ProductId).HasColumnName("product_id");
        b.Property(x => x.TargetReleaseId).HasColumnName("target_release_id");
        b.Property(x => x.Document).HasColumnName("document");
        b.Property(x => x.Sha256).HasColumnName("sha256").HasMaxLength(64);
        b.Property(x => x.InputSha256).HasColumnName("input_sha256").HasMaxLength(64);
        b.Property(x => x.Installations).HasColumnName("installations");
        b.Property(x => x.RelatedProducts).HasColumnName("related_products").HasColumnType("uuid[]");
        b.Property(x => x.OutsideAccess).HasColumnName("outside_access");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.HasIndex(x => new { x.TenantId, x.CustomerId, x.CreatedAt });
        b.HasOne<Customer>().WithMany().HasForeignKey(x => new { x.TenantId, x.CustomerId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Product>().WithMany().HasForeignKey(x => new { x.TenantId, x.ProductId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Release>().WithMany().HasForeignKey(x => new { x.TenantId, x.TargetReleaseId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
