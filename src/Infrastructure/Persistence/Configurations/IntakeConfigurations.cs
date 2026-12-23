// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Findings;
using Aftory.Domain.Intake;
using Aftory.Domain.Products;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aftory.Infrastructure.Persistence.Configurations;

internal sealed class VulnerabilityReportConfiguration : IEntityTypeConfiguration<VulnerabilityReport>
{
    public void Configure(EntityTypeBuilder<VulnerabilityReport> b)
    {
        b.ToTable("vulnerability_reports");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Reference).HasColumnName("reference").HasMaxLength(20);
        b.Property(x => x.Channel).HasColumnName("channel").HasMaxLength(20).HasConversion(SnakeEnum.Converter<ReportChannel>());
        b.Property(x => x.Title).HasColumnName("title").HasMaxLength(200);
        b.Property(x => x.Description).HasColumnName("description").HasMaxLength(10000);
        b.Property(x => x.AffectedProduct).HasColumnName("affected_product").HasMaxLength(200);
        b.Property(x => x.AffectedVersion).HasColumnName("affected_version").HasMaxLength(100);
        b.Property(x => x.ExploitationClaimed).HasColumnName("exploitation_claimed");
        b.Property(x => x.PublicationPlannedOn).HasColumnName("publication_planned_on");
        b.Property(x => x.ContactGiven).HasColumnName("contact_given");
        b.Property(x => x.ReceivedAt).HasColumnName("received_at");
        b.Property(x => x.AcknowledgeBy).HasColumnName("acknowledge_by");
        b.Property(x => x.DecideBy).HasColumnName("decide_by");
        b.Property(x => x.SubmissionId).HasColumnName("submission_id");
        b.Property(x => x.RecordedAt).HasColumnName("recorded_at");
        b.Property(x => x.RecordedBy).HasColumnName("recorded_by");
        b.HasIndex(x => new { x.TenantId, x.Reference }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.SubmissionId }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.RecordedAt });
    }
}

internal sealed class ReporterContactConfiguration : IEntityTypeConfiguration<ReporterContact>
{
    public void Configure(EntityTypeBuilder<ReporterContact> b)
    {
        b.ToTable("vulnerability_reporter_contacts");
        b.HasKey(x => x.ReportId);
        b.Property(x => x.ReportId).HasColumnName("report_id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(200);
        b.Property(x => x.Address).HasColumnName("address").HasMaxLength(320);
        b.HasOne<VulnerabilityReport>().WithMany().HasForeignKey(x => new { x.TenantId, x.ReportId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ReportStepConfiguration : IEntityTypeConfiguration<ReportStep>
{
    public void Configure(EntityTypeBuilder<ReportStep> b)
    {
        b.ToTable("vulnerability_report_steps");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ReportId).HasColumnName("report_id");
        b.Property(x => x.Type).HasColumnName("type").HasMaxLength(30).HasConversion(SnakeEnum.Converter<ReportStepType>());
        b.Property(x => x.OccurredAt).HasColumnName("occurred_at");
        b.Property(x => x.Note).HasColumnName("note").HasMaxLength(2000);
        b.Property(x => x.DuplicateOf).HasColumnName("duplicate_of").HasMaxLength(100);
        b.Property(x => x.VulnerabilityIdentifier).HasColumnName("vulnerability_identifier").HasMaxLength(100);
        b.Property(x => x.Severity).HasColumnName("severity").HasMaxLength(20).HasConversion(SnakeEnum.Converter<Severity>());
        b.Property(x => x.ComponentName).HasColumnName("component_name").HasMaxLength(300);
        b.Property(x => x.ComponentVersion).HasColumnName("component_version").HasMaxLength(100);
        b.Property(x => x.ReleaseId).HasColumnName("release_id");
        b.Property(x => x.ImportId).HasColumnName("import_id");
        b.Property(x => x.RecordedAt).HasColumnName("recorded_at");
        b.Property(x => x.RecordedBy).HasColumnName("recorded_by");
        b.HasIndex(x => new { x.TenantId, x.ReportId, x.RecordedAt });
        // A report becomes one finding per release, whoever clicks twice.
        b.HasIndex(x => new { x.TenantId, x.ReportId, x.ReleaseId }).IsUnique().HasFilter("release_id IS NOT NULL");
        b.HasOne<VulnerabilityReport>().WithMany().HasForeignKey(x => new { x.TenantId, x.ReportId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Release>().WithMany().HasForeignKey(x => new { x.TenantId, x.ReleaseId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<FindingImport>().WithMany().HasForeignKey(x => new { x.TenantId, x.ImportId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class IntakeSettingsConfiguration : IEntityTypeConfiguration<IntakeSettings>
{
    public void Configure(EntityTypeBuilder<IntakeSettings> b)
    {
        b.ToTable("intake_settings");
        b.HasKey(x => x.TenantId);
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Contacts).HasColumnName("contacts");
        b.Property(x => x.PolicyUrl).HasColumnName("policy_url").HasMaxLength(300);
        b.Property(x => x.EncryptionUrl).HasColumnName("encryption_url").HasMaxLength(300);
        b.Property(x => x.AcknowledgmentsUrl).HasColumnName("acknowledgments_url").HasMaxLength(300);
        b.Property(x => x.CanonicalUrl).HasColumnName("canonical_url").HasMaxLength(300);
        b.Property(x => x.Languages).HasColumnName("languages");
        b.Property(x => x.SecurityTxtExpiresAt).HasColumnName("security_txt_expires_at");
        b.Property(x => x.AcknowledgeDays).HasColumnName("acknowledge_days");
        b.Property(x => x.DecisionDays).HasColumnName("decision_days");
        b.Property(x => x.PublicForm).HasColumnName("public_form");
        b.Property(x => x.FormKey).HasColumnName("form_key").HasMaxLength(40);
        b.Property(x => x.Revision).HasColumnName("revision").IsConcurrencyToken();
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        b.Property(x => x.UpdatedBy).HasColumnName("updated_by");
        b.HasIndex(x => x.FormKey).IsUnique();
    }
}
