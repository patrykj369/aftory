// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Licensing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aftory.Infrastructure.Persistence.Configurations;

// The licence belongs to the instance (no tenant_id): one for every organisation in it (docs/91 §5).

internal sealed class StoredLicenseKeyConfiguration : IEntityTypeConfiguration<StoredLicenseKey>
{
    public void Configure(EntityTypeBuilder<StoredLicenseKey> b)
    {
        b.ToTable("license_keys");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.Key).HasColumnName("key_text").HasMaxLength(LicenseKey.MaxLength);
        b.Property(x => x.Number).HasColumnName("number").HasMaxLength(23);
        b.Property(x => x.IssuedAt).HasColumnName("issued_at");
        b.Property(x => x.AddedAt).HasColumnName("added_at");
        b.Property(x => x.AddedBy).HasColumnName("added_by");
        b.Property(x => x.Source).HasColumnName("source").HasMaxLength(20).HasConversion(SnakeEnum.Converter<LicenseKeySource>());
        b.HasIndex(x => x.AddedAt);
    }
}

internal sealed class LicenseStateConfiguration : IEntityTypeConfiguration<LicenseState>
{
    public void Configure(EntityTypeBuilder<LicenseState> b)
    {
        b.ToTable("license_state", t => t.HasCheckConstraint("CK_license_state_only_row", "id = 1"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.Property(x => x.RenewalOn).HasColumnName("renewal_on");
        b.Property(x => x.NonCommercialAt).HasColumnName("non_commercial_at");
        b.Property(x => x.NonCommercialBy).HasColumnName("non_commercial_by");
        b.Property(x => x.OverSince).HasColumnName("over_since");
        b.Property(x => x.RenewalTriedAt).HasColumnName("renewal_tried_at");
        b.Property(x => x.RenewalOutcome).HasColumnName("renewal_outcome").HasMaxLength(20).HasConversion(SnakeEnum.Converter<LicenseRenewalOutcome>());
    }
}
