// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.CustomerScans;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Products;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aftory.Infrastructure.Persistence.Configurations;

internal sealed class CustomerScanConfiguration : IEntityTypeConfiguration<CustomerScan>
{
    public void Configure(EntityTypeBuilder<CustomerScan> b)
    {
        b.ToTable("customer_scans", t => t.HasCheckConstraint("ck_customer_scans_rows", "row_count >= 1 AND skipped_rows >= 0"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.CustomerId).HasColumnName("customer_id");
        b.Property(x => x.ProductId).HasColumnName("product_id");
        b.Property(x => x.Title).HasColumnName("title").HasMaxLength(CustomerScan.MaxTitleLength);
        b.Property(x => x.Format).HasColumnName("format").HasMaxLength(20).HasConversion(SnakeEnum.Converter<CustomerScanFormat>());
        b.Property(x => x.Scanner).HasColumnName("scanner").HasMaxLength(100);
        b.Property(x => x.ScannedAt).HasColumnName("scanned_at");
        b.Property(x => x.DocumentSha256).HasColumnName("document_sha256").HasMaxLength(64);
        b.Property(x => x.Rows).HasColumnName("rows").HasColumnType("jsonb");
        b.Property(x => x.RowCount).HasColumnName("row_count");
        b.Property(x => x.SkippedRows).HasColumnName("skipped_rows");
        b.Property(x => x.Notes).HasColumnName("notes").HasColumnType("jsonb");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.HasIndex(x => new { x.TenantId, x.CreatedAt });
        b.HasOne<Customer>().WithMany().HasForeignKey(x => new { x.TenantId, x.CustomerId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Product>().WithMany().HasForeignKey(x => new { x.TenantId, x.ProductId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CustomerScanReplyConfiguration : IEntityTypeConfiguration<CustomerScanReply>
{
    public void Configure(EntityTypeBuilder<CustomerScanReply> b)
    {
        b.ToTable("customer_scan_replies");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ScanId).HasColumnName("scan_id");
        b.Property(x => x.Number).HasColumnName("number");
        b.Property(x => x.Answers).HasColumnName("answers").HasColumnType("jsonb");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.HasIndex(x => new { x.TenantId, x.ScanId, x.Number }).IsUnique();
        b.HasOne<CustomerScan>().WithMany().HasForeignKey(x => new { x.TenantId, x.ScanId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
