// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using Aftory.Domain.Products;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aftory.Infrastructure.Persistence.Configurations;

// Children reference their parent through (tenant_id, id), so a release can never point at a
// product of another tenant, even through a bug in the application (ADR-007, T-SEC-01).

internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> b)
    {
        b.ToTable("products");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ExternalId).HasColumnName("external_id").HasMaxLength(128);
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(200);
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasConversion(SnakeEnum.Converter<ProductStatus>());
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.ArchivedAt).HasColumnName("archived_at");
        b.Property(x => x.ArchivedBy).HasColumnName("archived_by");
        b.HasIndex(x => new { x.TenantId, x.ExternalId }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.Name, x.Id });
        b.HasOne<Domain.Identity.Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ReleaseConfiguration : IEntityTypeConfiguration<Release>
{
    public void Configure(EntityTypeBuilder<Release> b)
    {
        b.ToTable("releases");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ProductId).HasColumnName("product_id");
        b.Property(x => x.ExternalId).HasColumnName("external_id").HasMaxLength(128);
        b.Property(x => x.VersionLabel).HasColumnName("version_label").HasMaxLength(64);
        b.Property(x => x.IdentityNote).HasColumnName("identity_note").HasMaxLength(200);
        b.Property(x => x.PublishedAt).HasColumnName("published_at");
        b.Property(x => x.ManifestDigest).HasColumnName("manifest_digest").HasMaxLength(64);
        b.Property(x => x.ArtifactSetDigest).HasColumnName("artifact_set_digest").HasMaxLength(64);
        b.Property(x => x.RegisteredAt).HasColumnName("registered_at");
        b.Property(x => x.RegisteredBy).HasColumnName("registered_by");
        // The release id is per product; the artifact set is per product too (recognition would be ambiguous).
        b.HasIndex(x => new { x.TenantId, x.ProductId, x.ExternalId }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.ProductId, x.ArtifactSetDigest }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.ProductId, x.RegisteredAt, x.Id });
        b.HasOne<Product>().WithMany().HasForeignKey(x => new { x.TenantId, x.ProductId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Artifacts).WithOne().HasForeignKey(x => new { x.TenantId, x.ReleaseId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ReleaseArtifactConfiguration : IEntityTypeConfiguration<ReleaseArtifact>
{
    public void Configure(EntityTypeBuilder<ReleaseArtifact> b)
    {
        b.ToTable("release_artifacts");
        b.HasKey(x => new { x.TenantId, x.ReleaseId, x.Name });
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ReleaseId).HasColumnName("release_id");
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(260);
        b.Property(x => x.Mvid).HasColumnName("mvid");
        b.Property(x => x.Algorithm).HasColumnName("algorithm").HasMaxLength(20);
        b.Property(x => x.Digest).HasColumnName("digest").HasMaxLength(64);
        b.Property(x => x.Components).HasColumnName("components").HasDefaultValueSql("'{}'");
        // Runtime recognition (PSCP-022) looks artifacts up by MVID and by digest.
        b.HasIndex(x => new { x.TenantId, x.Mvid }).HasFilter("mvid IS NOT NULL");
        b.HasIndex(x => new { x.TenantId, x.Digest });
        b.ToTable(t => t.HasCheckConstraint("ck_release_artifacts_digest", "algorithm = 'sha256' AND digest ~ '^[0-9a-f]{64}$'"));
    }
}

internal sealed class SbomImportConfiguration : IEntityTypeConfiguration<SbomImport>
{
    public void Configure(EntityTypeBuilder<SbomImport> b)
    {
        b.ToTable("sbom_imports");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ReleaseId).HasColumnName("release_id");
        b.Property(x => x.DocumentSha256).HasColumnName("document_sha256").HasMaxLength(64);
        b.Property(x => x.Format).HasColumnName("format").HasMaxLength(30);
        b.Property(x => x.Size).HasColumnName("size");
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasConversion(SnakeEnum.Converter<SbomImportStatus>());
        b.Property(x => x.Errors).HasColumnName("errors").HasColumnType("jsonb");
        b.Property(x => x.RevisionId).HasColumnName("revision_id");
        b.Property(x => x.JobId).HasColumnName("job_id");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.CompletedAt).HasColumnName("completed_at");
        b.HasIndex(x => new { x.TenantId, x.ReleaseId, x.CreatedAt });
        b.HasIndex(x => x.JobId).IsUnique();
        b.HasOne<Release>().WithMany().HasForeignKey(x => new { x.TenantId, x.ReleaseId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Domain.Platform.Job>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SbomRevisionConfiguration : IEntityTypeConfiguration<SbomRevision>
{
    public void Configure(EntityTypeBuilder<SbomRevision> b)
    {
        b.ToTable("sbom_revisions");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ReleaseId).HasColumnName("release_id");
        b.Property(x => x.Revision).HasColumnName("revision");
        b.Property(x => x.DocumentSha256).HasColumnName("document_sha256").HasMaxLength(64);
        b.Property(x => x.Format).HasColumnName("format").HasMaxLength(30);
        b.Property(x => x.SpecVersion).HasColumnName("spec_version").HasMaxLength(10);
        b.Property(x => x.SerialNumber).HasColumnName("serial_number");
        b.Property(x => x.BomVersion).HasColumnName("bom_version");
        b.Property(x => x.SubjectName).HasColumnName("subject_name");
        b.Property(x => x.SubjectVersion).HasColumnName("subject_version");
        b.Property(x => x.GeneratedAt).HasColumnName("generated_at");
        b.Property(x => x.ComponentCount).HasColumnName("component_count");
        b.Property(x => x.ImportId).HasColumnName("import_id");
        b.Property(x => x.ImportedAt).HasColumnName("imported_at");
        b.Property(x => x.ImportedBy).HasColumnName("imported_by");
        b.HasIndex(x => new { x.TenantId, x.ReleaseId, x.Revision }).IsUnique();
        b.HasOne<Release>().WithMany().HasForeignKey(x => new { x.TenantId, x.ReleaseId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t => t.HasCheckConstraint("ck_sbom_revisions_revision", "revision >= 1 AND component_count >= 0"));
    }
}

internal sealed class SbomComponentConfiguration : IEntityTypeConfiguration<SbomComponent>
{
    public void Configure(EntityTypeBuilder<SbomComponent> b)
    {
        b.ToTable("sbom_components");
        b.HasKey(x => new { x.TenantId, x.RevisionId, x.Ordinal });
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.RevisionId).HasColumnName("revision_id");
        b.Property(x => x.Ordinal).HasColumnName("ordinal");
        b.Property(x => x.BomRef).HasColumnName("bom_ref");
        b.Property(x => x.Type).HasColumnName("type").HasMaxLength(50);
        b.Property(x => x.Group).HasColumnName("group");
        b.Property(x => x.Name).HasColumnName("name");
        b.Property(x => x.Version).HasColumnName("version");
        b.Property(x => x.Purl).HasColumnName("purl");
        // Findings (PSCP-014) match components by package URL; hash index because purls have no length limit.
        b.HasIndex(x => x.Purl).HasMethod("hash");
        b.HasOne<SbomRevision>().WithMany().HasForeignKey(x => new { x.TenantId, x.RevisionId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>
/// Lifecycle policy revisions (PSCP-046). Channels and exceptions are one document per revision, stored as jsonb;
/// the database rejects any change or delete of a row (append-only, like evidence policies).
/// </summary>
internal sealed class ReleaseLifecyclePolicyConfiguration : IEntityTypeConfiguration<ReleaseLifecyclePolicy>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public void Configure(EntityTypeBuilder<ReleaseLifecyclePolicy> b)
    {
        b.ToTable("release_lifecycle_policies");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ProductId).HasColumnName("product_id");
        b.Property(x => x.Revision).HasColumnName("revision");
        b.Property(x => x.EffectiveFrom).HasColumnName("effective_from");
        b.Property(x => x.Channels).HasColumnName("channels").HasColumnType("jsonb").HasConversion(
            v => JsonSerializer.Serialize(v, Json), v => JsonSerializer.Deserialize<List<LifecycleChannel>>(v, Json) ?? new List<LifecycleChannel>(),
            Document<LifecycleChannel>());
        b.Property(x => x.Exceptions).HasColumnName("exceptions").HasColumnType("jsonb").HasConversion(
            v => JsonSerializer.Serialize(v, Json), v => JsonSerializer.Deserialize<List<LifecycleExemption>>(v, Json) ?? new List<LifecycleExemption>(),
            Document<LifecycleExemption>());
        b.Property(x => x.Note).HasColumnName("note").HasMaxLength(1000);
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.HasIndex(x => new { x.TenantId, x.ProductId, x.Revision }).IsUnique();
        b.HasOne<Product>().WithMany().HasForeignKey(x => new { x.TenantId, x.ProductId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t =>
        {
            t.HasCheckConstraint("ck_release_lifecycle_policies_revision", "revision >= 1");
            t.HasCheckConstraint("ck_release_lifecycle_policies_effective", "effective_from >= created_at - interval '5 minutes'");
        });
    }

    // Rows are insert-only; compare by content so EF never sees a phantom change.
    private static ValueComparer<List<T>> Document<T>() => new(
        (a, c) => JsonSerializer.Serialize(a, Json) == JsonSerializer.Serialize(c, Json),
        v => JsonSerializer.Serialize(v, Json).GetHashCode(StringComparison.Ordinal),
        v => JsonSerializer.Deserialize<List<T>>(JsonSerializer.Serialize(v, Json), Json)!);
}
