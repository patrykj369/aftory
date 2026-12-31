// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Environments;
using Aftory.Domain.Evidence;
using Aftory.Domain.Identity;
using Aftory.Domain.InstalledBase;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aftory.Infrastructure.Persistence.Configurations;

internal sealed class EnvironmentComponentConfiguration : IEntityTypeConfiguration<EnvironmentComponent>
{
    public void Configure(EntityTypeBuilder<EnvironmentComponent> b)
    {
        b.ToTable("environment_components");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Key).HasColumnName("key").HasMaxLength(EnvironmentComponent.MaxKeyLength);
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(EnvironmentComponent.MaxNameLength);
        b.Property(x => x.Kind).HasColumnName("kind").HasMaxLength(20).HasConversion(SnakeEnum.Converter<ComponentKind>());
        b.Property(x => x.Comparison).HasColumnName("comparison").HasMaxLength(20).HasConversion(SnakeEnum.Converter<VersionComparison>());
        b.Property(x => x.RemovedAt).HasColumnName("removed_at");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.HasIndex(x => new { x.TenantId, x.Key }).IsUnique();
        b.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class EnvironmentSettingsConfiguration : IEntityTypeConfiguration<EnvironmentSettings>
{
    public void Configure(EntityTypeBuilder<EnvironmentSettings> b)
    {
        b.ToTable("environment_settings");
        b.HasKey(x => x.TenantId);
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Revision).HasColumnName("revision").IsConcurrencyToken();
        b.Property(x => x.SourceDays).HasColumnName("source_days");
        b.Property(x => x.DeclaredDays).HasColumnName("declared_days");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        b.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        b.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t => t.HasCheckConstraint("ck_environment_settings_days", "source_days BETWEEN 1 AND 1825 AND declared_days BETWEEN 1 AND 1825 AND revision >= 1"));
    }
}

internal sealed class EnvironmentFactConfiguration : IEntityTypeConfiguration<EnvironmentFact>
{
    public void Configure(EntityTypeBuilder<EnvironmentFact> b)
    {
        b.ToTable("environment_facts");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.InstallationId).HasColumnName("installation_id");
        b.Property(x => x.NodeId).HasColumnName("node_id");
        b.Property(x => x.ComponentId).HasColumnName("component_id");
        b.Property(x => x.Value).HasColumnName("value").HasMaxLength(EnvironmentFact.MaxValueLength);
        b.Property(x => x.Origin).HasColumnName("origin").HasMaxLength(20).HasConversion(SnakeEnum.Converter<FactOrigin>());
        b.Property(x => x.SourceId).HasColumnName("source_id");
        b.Property(x => x.ObservedAt).HasColumnName("observed_at");
        b.Property(x => x.RecordedAt).HasColumnName("recorded_at");
        b.Property(x => x.RecordedBy).HasColumnName("recorded_by");
        b.Ignore(x => x.CountsFrom);
        b.HasIndex(x => new { x.TenantId, x.InstallationId, x.ComponentId, x.NodeId, x.RecordedAt }).HasDatabaseName("ix_environment_facts_newest");
        b.HasIndex(x => new { x.TenantId, x.SourceId });
        b.HasOne<Installation>().WithMany().HasForeignKey(x => new { x.TenantId, x.InstallationId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Node>().WithMany().HasForeignKey(x => new { x.TenantId, x.NodeId })
            .HasPrincipalKey(n => new { n.TenantId, n.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<EnvironmentComponent>().WithMany().HasForeignKey(x => new { x.TenantId, x.ComponentId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Source>().WithMany().HasForeignKey(x => new { x.TenantId, x.SourceId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id }).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t => t.HasCheckConstraint("ck_environment_facts_origin", "(origin = 'source') = (source_id IS NOT NULL) AND (origin <> 'source' OR observed_at IS NOT NULL)"));
        b.ToTable(t => t.HasCheckConstraint("ck_environment_facts_value", "value IS NULL OR length(btrim(value)) > 0"));
    }
}
