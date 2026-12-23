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
        b.Property(x => x.PortalId).HasColumnName("portal_id").HasMaxLength(32);
        b.Property(x => x.SecretProtected).HasColumnName("secret_protected");
        b.Property(x => x.IncludeSbom).HasColumnName("include_sbom");
        b.Property(x => x.IncludeVex).HasColumnName("include_vex");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        b.Property(x => x.PublishedAt).HasColumnName("published_at");
        b.Property(x => x.LastAttemptAt).HasColumnName("last_attempt_at");
        b.Property(x => x.LastError).HasColumnName("last_error").HasMaxLength(200);
        b.Property(x => x.RetryAt).HasColumnName("retry_at");
        b.Property(x => x.Opens).HasColumnName("opens");
        b.Property(x => x.LastOpenedAt).HasColumnName("last_opened_at");
        b.Property(x => x.RevokedAt).HasColumnName("revoked_at");
        b.Property(x => x.RevokedBy).HasColumnName("revoked_by");
        b.Property(x => x.RevokedReason).HasColumnName("revoked_reason").HasMaxLength(30);
        b.Property(x => x.RemovedAt).HasColumnName("removed_at");
        b.HasIndex(x => x.PortalId).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.CustomerId });
        b.HasOne<Customer>().WithMany().HasForeignKey(x => new { x.TenantId, x.CustomerId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
