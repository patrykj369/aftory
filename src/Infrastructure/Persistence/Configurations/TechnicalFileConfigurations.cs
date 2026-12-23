// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Products;
using Aftory.Domain.TechnicalFiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aftory.Infrastructure.Persistence.Configurations;

// Technical documentation (PSCP-102, docs/83). The manifest is text, not jsonb: its SHA-256 covers the exact bytes.

internal sealed class TechnicalDocumentConfiguration : IEntityTypeConfiguration<TechnicalDocument>
{
    public void Configure(EntityTypeBuilder<TechnicalDocument> b)
    {
        b.ToTable("technical_documents", t =>
        {
            t.HasCheckConstraint("ck_technical_documents_file", "(form = 'file') = (file_sha256 IS NOT NULL AND file_name IS NOT NULL AND file_size IS NOT NULL)");
            t.HasCheckConstraint("ck_technical_documents_url", "(form = 'link') = (url IS NOT NULL)");
            t.HasCheckConstraint("ck_technical_documents_reason", "form IN ('file', 'link') OR note IS NOT NULL");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.DocumentId).HasColumnName("document_id");
        b.Property(x => x.Version).HasColumnName("version");
        b.Property(x => x.ProductId).HasColumnName("product_id");
        b.Property(x => x.ReleaseId).HasColumnName("release_id");
        b.Property(x => x.Kind).HasColumnName("kind").HasMaxLength(30).HasConversion(SnakeEnum.Converter<TechnicalDocumentKind>());
        b.Property(x => x.Form).HasColumnName("form").HasMaxLength(20).HasConversion(SnakeEnum.Converter<TechnicalDocumentForm>());
        b.Property(x => x.Title).HasColumnName("title").HasMaxLength(TechnicalDocuments.MaxTitle);
        b.Property(x => x.FileName).HasColumnName("file_name").HasMaxLength(TechnicalDocuments.MaxFileName);
        b.Property(x => x.FileSha256).HasColumnName("file_sha256").HasMaxLength(64);
        b.Property(x => x.FileSize).HasColumnName("file_size");
        b.Property(x => x.Url).HasColumnName("url").HasMaxLength(TechnicalDocuments.MaxUrl);
        b.Property(x => x.Note).HasColumnName("note").HasMaxLength(TechnicalDocuments.MaxNote);
        b.Property(x => x.DocumentDate).HasColumnName("document_date");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.HasIndex(x => new { x.TenantId, x.DocumentId, x.Version }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.ProductId });
        b.HasOne<Product>().WithMany().HasForeignKey(x => new { x.TenantId, x.ProductId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Release>().WithMany().HasForeignKey(x => new { x.TenantId, x.ReleaseId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class TechnicalFileConfiguration : IEntityTypeConfiguration<TechnicalFile>
{
    public void Configure(EntityTypeBuilder<TechnicalFile> b)
    {
        b.ToTable("technical_files", t => t.HasCheckConstraint("ck_technical_files_sha256", "manifest_sha256 ~ '^[0-9a-f]{64}$'"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ReleaseId).HasColumnName("release_id");
        b.Property(x => x.Number).HasColumnName("number");
        b.Property(x => x.Language).HasColumnName("language").HasMaxLength(2);
        b.Property(x => x.Manifest).HasColumnName("manifest").HasColumnType("text");
        b.Property(x => x.ManifestSha256).HasColumnName("manifest_sha256").HasMaxLength(64);
        b.Property(x => x.Files).HasColumnName("files");
        b.Property(x => x.Size).HasColumnName("size");
        b.Property(x => x.Missing).HasColumnName("missing");
        b.Property(x => x.Attention).HasColumnName("attention");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.HasIndex(x => new { x.TenantId, x.ReleaseId, x.Number }).IsUnique();
        b.HasOne<Release>().WithMany().HasForeignKey(x => new { x.TenantId, x.ReleaseId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
