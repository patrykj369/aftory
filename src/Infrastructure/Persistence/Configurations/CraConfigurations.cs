// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Cra;
using Aftory.Domain.Findings;
using Aftory.Domain.Products;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aftory.Infrastructure.Persistence.Configurations;

internal sealed class CraCaseConfiguration : IEntityTypeConfiguration<CraCase>
{
    public void Configure(EntityTypeBuilder<CraCase> b)
    {
        // An incident has a name and a reason why it is severe; a vulnerability has its record. Never both, never neither.
        b.ToTable("cra_cases", t => t.HasCheckConstraint("CK_cra_cases_subject", """
            (kind = 'vulnerability' AND vulnerability_id IS NOT NULL AND title IS NULL AND criterion IS NULL AND malicious_suspected IS NULL)
            OR (kind = 'severe_incident' AND vulnerability_id IS NULL AND title IS NOT NULL AND criterion IS NOT NULL)
            """));
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Kind).HasColumnName("kind").HasMaxLength(30).HasConversion(SnakeEnum.Converter<CraCaseKind>());
        b.Property(x => x.VulnerabilityId).HasColumnName("vulnerability_id");
        b.Property(x => x.Title).HasColumnName("title").HasMaxLength(200);
        b.Property(x => x.Criterion).HasColumnName("criterion").HasMaxLength(30).HasConversion(SnakeEnum.Converter<IncidentCriterion>());
        b.Property(x => x.MaliciousSuspected).HasColumnName("malicious_suspected");
        b.Property(x => x.ProductId).HasColumnName("product_id");
        b.Property(x => x.AwareAt).HasColumnName("aware_at");
        b.Property(x => x.AwarenessSource).HasColumnName("awareness_source").HasMaxLength(30).HasConversion(SnakeEnum.Converter<AwarenessSource>());
        b.Property(x => x.AwarenessNote).HasColumnName("awareness_note").HasMaxLength(2000);
        b.Property(x => x.OpenedAt).HasColumnName("opened_at");
        b.Property(x => x.OpenedBy).HasColumnName("opened_by");
        b.HasIndex(x => new { x.TenantId, x.VulnerabilityId });
        b.HasOne<Vulnerability>().WithMany().HasForeignKey(x => new { x.TenantId, x.VulnerabilityId })
            .HasPrincipalKey(v => new { v.TenantId, v.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Product>().WithMany().HasForeignKey(x => new { x.TenantId, x.ProductId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CraStepConfiguration : IEntityTypeConfiguration<CraStep>
{
    public void Configure(EntityTypeBuilder<CraStep> b)
    {
        b.ToTable("cra_steps");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.CaseId).HasColumnName("case_id");
        b.Property(x => x.Type).HasColumnName("type").HasMaxLength(40).HasConversion(SnakeEnum.Converter<CraStepType>());
        b.Property(x => x.OccurredAt).HasColumnName("occurred_at");
        b.Property(x => x.Reference).HasColumnName("reference").HasMaxLength(200);
        b.Property(x => x.MemberStates).HasColumnName("member_states");
        b.Property(x => x.ReleaseId).HasColumnName("release_id");
        b.Property(x => x.Closure).HasColumnName("closure").HasMaxLength(30).HasConversion(SnakeEnum.Converter<CraClosure>());
        b.Property(x => x.Note).HasColumnName("note").HasMaxLength(2000);
        b.Property(x => x.RecordedAt).HasColumnName("recorded_at");
        b.Property(x => x.RecordedBy).HasColumnName("recorded_by");
        b.HasIndex(x => new { x.TenantId, x.CaseId, x.RecordedAt });
        b.HasOne<CraCase>().WithMany().HasForeignKey(x => new { x.TenantId, x.CaseId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Release>().WithMany().HasForeignKey(x => new { x.TenantId, x.ReleaseId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
