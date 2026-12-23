// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Communications;
using Aftory.Domain.Findings;
using Aftory.Domain.Products;
using Aftory.Domain.PublicAdvisories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aftory.Infrastructure.Persistence.Configurations;

// Public security advisories (PSCP-100, docs/82). Documents are text, not jsonb: the signature covers the exact bytes.

internal sealed class PublicAdvisorySettingsConfiguration : IEntityTypeConfiguration<PublicAdvisorySettings>
{
    public void Configure(EntityTypeBuilder<PublicAdvisorySettings> b)
    {
        b.ToTable("public_advisory_settings");
        b.HasKey(x => x.TenantId);
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.PublisherName).HasColumnName("publisher_name").HasMaxLength(200);
        b.Property(x => x.PublisherNamespace).HasColumnName("publisher_namespace").HasMaxLength(300);
        b.Property(x => x.BaseUrl).HasColumnName("base_url").HasMaxLength(301);
        b.Property(x => x.IdPrefix).HasColumnName("id_prefix").HasMaxLength(40);
        b.Property(x => x.ContactDetails).HasColumnName("contact_details").HasMaxLength(500);
        b.Property(x => x.SigningKey).HasColumnName("signing_key");
        b.Property(x => x.SigningKeyFingerprint).HasColumnName("signing_key_fingerprint").HasMaxLength(64);
        b.Property(x => x.Revision).HasColumnName("revision").IsConcurrencyToken();
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        b.Property(x => x.UpdatedBy).HasColumnName("updated_by");
    }
}

internal sealed class PublicAdvisoryConfiguration : IEntityTypeConfiguration<PublicAdvisory>
{
    public void Configure(EntityTypeBuilder<PublicAdvisory> b)
    {
        b.ToTable("public_advisories");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.CommunicationId).HasColumnName("communication_id");
        b.Property(x => x.ProductId).HasColumnName("product_id");
        b.Property(x => x.VulnerabilityId).HasColumnName("vulnerability_id");
        b.Property(x => x.TrackingId).HasColumnName("tracking_id").HasMaxLength(60);
        b.Property(x => x.Year).HasColumnName("year");
        b.Property(x => x.Sequence).HasColumnName("sequence");
        b.Property(x => x.Language).HasColumnName("language").HasMaxLength(2);
        b.Property(x => x.Title).HasColumnName("title").HasMaxLength(PublicTexts.MaxTitle);
        b.Property(x => x.Description).HasColumnName("description").HasMaxLength(PublicTexts.MaxDescription);
        b.Property(x => x.Remediation).HasColumnName("remediation").HasMaxLength(20).HasConversion(SnakeEnum.Converter<RemediationKind>());
        b.Property(x => x.RemediationText).HasColumnName("remediation_text").HasMaxLength(PublicTexts.MaxRemediation);
        b.Property(x => x.RemediationUrl).HasColumnName("remediation_url").HasMaxLength(300);
        b.Property(x => x.LeftOutReleases).HasColumnName("left_out_releases");
        b.Property(x => x.AllowedWords).HasColumnName("allowed_words");
        b.Property(x => x.EditedAt).HasColumnName("edited_at");
        b.Property(x => x.EditedBy).HasColumnName("edited_by");
        b.Property(x => x.PreparedDocument).HasColumnName("prepared_document");
        b.Property(x => x.PreparedSha256).HasColumnName("prepared_sha256").HasMaxLength(64);
        b.Property(x => x.PreparedSummary).HasColumnName("prepared_summary").HasMaxLength(PublicTexts.MaxSummary);
        b.Property(x => x.PreparedAt).HasColumnName("prepared_at");
        b.Property(x => x.PreparedBy).HasColumnName("prepared_by");
        b.Property(x => x.PreparedFromRevision).HasColumnName("prepared_from_revision");
        b.Property(x => x.PreparedFromSha256).HasColumnName("prepared_from_sha256").HasMaxLength(64);
        b.Property(x => x.PublishedVersion).HasColumnName("published_version");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.Revision).HasColumnName("revision").IsConcurrencyToken();
        b.HasIndex(x => new { x.TenantId, x.TrackingId }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.Year, x.Sequence }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.CommunicationId }).IsUnique();
        b.HasOne<CustomerCommunication>().WithMany().HasForeignKey(x => new { x.TenantId, x.CommunicationId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Product>().WithMany().HasForeignKey(x => new { x.TenantId, x.ProductId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Vulnerability>().WithMany().HasForeignKey(x => new { x.TenantId, x.VulnerabilityId })
            .HasPrincipalKey(v => new { v.TenantId, v.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PublicAdvisoryVersionConfiguration : IEntityTypeConfiguration<PublicAdvisoryVersion>
{
    public void Configure(EntityTypeBuilder<PublicAdvisoryVersion> b)
    {
        b.ToTable("public_advisory_versions");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.AdvisoryId).HasColumnName("advisory_id");
        b.Property(x => x.Number).HasColumnName("number");
        b.Property(x => x.Summary).HasColumnName("summary").HasMaxLength(PublicTexts.MaxSummary);
        b.Property(x => x.ReleasedAt).HasColumnName("released_at");
        b.Property(x => x.Document).HasColumnName("document");
        b.Property(x => x.Sha256).HasColumnName("sha256").HasMaxLength(64);
        b.Property(x => x.Sha512).HasColumnName("sha512").HasMaxLength(128);
        b.Property(x => x.Html).HasColumnName("html");
        b.Property(x => x.Signature).HasColumnName("signature");
        b.Property(x => x.SigningKey).HasColumnName("signing_key");
        b.Property(x => x.SigningKeyFingerprint).HasColumnName("signing_key_fingerprint").HasMaxLength(64);
        b.Property(x => x.SourceRevision).HasColumnName("source_revision");
        b.Property(x => x.SourceSha256).HasColumnName("source_sha256").HasMaxLength(64);
        b.Property(x => x.PreparedBy).HasColumnName("prepared_by");
        b.Property(x => x.PublishedAt).HasColumnName("published_at");
        b.Property(x => x.PublishedBy).HasColumnName("published_by");
        b.HasIndex(x => new { x.TenantId, x.AdvisoryId, x.Number }).IsUnique();
        b.HasOne<PublicAdvisory>().WithMany().HasForeignKey(x => new { x.TenantId, x.AdvisoryId })
            .HasPrincipalKey(a => new { a.TenantId, a.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
