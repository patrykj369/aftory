// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.CustomerAccess;
using Aftory.Domain.InstalledBase;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aftory.Infrastructure.Persistence.Configurations;

internal sealed class CustomerAccessLinkConfiguration : IEntityTypeConfiguration<CustomerAccessLink>
{
    public void Configure(EntityTypeBuilder<CustomerAccessLink> b)
    {
        b.ToTable("customer_access_links");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.CustomerId).HasColumnName("customer_id");
        b.Property(x => x.Label).HasColumnName("label").HasMaxLength(CustomerAccessRules.MaxLabelLength);
        b.Property(x => x.CodeHash).HasColumnName("code_hash").HasMaxLength(64);
        b.Property(x => x.Prefix).HasColumnName("prefix").HasMaxLength(20);
        b.Property(x => x.IncludeSbom).HasColumnName("include_sbom");
        b.Property(x => x.IncludeVex).HasColumnName("include_vex");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        b.Property(x => x.LastUsedAt).HasColumnName("last_used_at");
        b.Property(x => x.RevokedAt).HasColumnName("revoked_at");
        b.Property(x => x.RevokedBy).HasColumnName("revoked_by");
        b.Property(x => x.RevokedReason).HasColumnName("revoked_reason").HasMaxLength(30);
        b.HasIndex(x => x.CodeHash).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.CustomerId });
        b.HasOne<Customer>().WithMany().HasForeignKey(x => new { x.TenantId, x.CustomerId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
