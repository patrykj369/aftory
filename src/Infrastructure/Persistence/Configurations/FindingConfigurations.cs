// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Findings;
using Aftory.Domain.Products;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aftory.Infrastructure.Persistence.Configurations;

internal sealed class VulnerabilityConfiguration : IEntityTypeConfiguration<Vulnerability>
{
    public void Configure(EntityTypeBuilder<Vulnerability> b)
    {
        b.ToTable("vulnerabilities");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Identifier).HasColumnName("identifier").HasMaxLength(100);
        b.Property(x => x.Namespace).HasColumnName("namespace").HasMaxLength(50);
        b.Property(x => x.FirstSeenAt).HasColumnName("first_seen_at");
        b.HasIndex(x => new { x.TenantId, x.Identifier }).IsUnique();
    }
}

internal sealed class FindingImportConfiguration : IEntityTypeConfiguration<FindingImport>
{
    public void Configure(EntityTypeBuilder<FindingImport> b)
    {
        b.ToTable("finding_imports");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ReleaseId).HasColumnName("release_id");
        b.Property(x => x.SourceImportId).HasColumnName("source_import_id").HasMaxLength(128);
        b.Property(x => x.Format).HasColumnName("format").HasMaxLength(20).HasConversion(SnakeEnum.Converter<FindingReportFormat>());
        b.Property(x => x.DocumentSha256).HasColumnName("document_sha256").HasMaxLength(64);
        b.Property(x => x.Size).HasColumnName("size");
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasConversion(SnakeEnum.Converter<FindingImportStatus>());
        b.Property(x => x.ScannerName).HasColumnName("scanner_name").HasMaxLength(100);
        b.Property(x => x.ScannerVersion).HasColumnName("scanner_version").HasMaxLength(50);
        b.Property(x => x.ScannerDatabase).HasColumnName("scanner_database").HasMaxLength(100);
        b.Property(x => x.ScannedAt).HasColumnName("scanned_at");
        b.Property(x => x.SbomRevisionId).HasColumnName("sbom_revision_id");
        b.Property(x => x.Counts).HasColumnName("counts").HasColumnType("jsonb");
        b.Property(x => x.Errors).HasColumnName("errors").HasColumnType("jsonb");
        b.Property(x => x.JobId).HasColumnName("job_id");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.CompletedAt).HasColumnName("completed_at");
        // The producer's import id is the idempotency key of an upload (FR-030).
        b.HasIndex(x => new { x.TenantId, x.ReleaseId, x.SourceImportId }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.ReleaseId, x.CreatedAt });
        b.HasIndex(x => x.JobId).IsUnique();
        b.HasOne<Release>().WithMany().HasForeignKey(x => new { x.TenantId, x.ReleaseId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<SbomRevision>().WithMany().HasForeignKey(x => new { x.TenantId, x.SbomRevisionId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Domain.Platform.Job>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class FindingConfiguration : IEntityTypeConfiguration<Finding>
{
    public void Configure(EntityTypeBuilder<Finding> b)
    {
        b.ToTable("findings");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ReleaseId).HasColumnName("release_id");
        b.Property(x => x.VulnerabilityId).HasColumnName("vulnerability_id");
        b.Property(x => x.Scanner).HasColumnName("scanner").HasMaxLength(100);
        b.Property(x => x.ComponentKey).HasColumnName("component_key").HasMaxLength(500);
        b.Property(x => x.ComponentName).HasColumnName("component_name").HasMaxLength(300);
        b.Property(x => x.ComponentVersion).HasColumnName("component_version").HasMaxLength(100);
        b.Property(x => x.ComponentPurl).HasColumnName("component_purl").HasMaxLength(500);
        // Stored as its rank so lists sort by urgency in the database; the wire name comes from the enum.
        b.Property(x => x.Severity).HasColumnName("severity_rank").HasConversion<short>();
        b.Property(x => x.Aliases).HasColumnName("aliases");
        b.Property(x => x.AdvisoryUrl).HasColumnName("advisory_url").HasMaxLength(500);
        b.Property(x => x.SourceFindingId).HasColumnName("source_finding_id").HasMaxLength(200);
        b.Property(x => x.FirstSeenAt).HasColumnName("first_seen_at");
        b.Property(x => x.LastSeenAt).HasColumnName("last_seen_at");
        b.Property(x => x.FirstImportId).HasColumnName("first_import_id");
        b.Property(x => x.LastImportId).HasColumnName("last_import_id");
        b.Property(x => x.NotReportedSince).HasColumnName("not_reported_since");
        b.Property(x => x.NotReportedImportId).HasColumnName("not_reported_import_id");
        b.HasIndex(x => new { x.TenantId, x.ReleaseId, x.VulnerabilityId, x.Scanner, x.ComponentKey }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.ReleaseId, x.Severity });
        b.HasIndex(x => new { x.TenantId, x.VulnerabilityId });
        b.HasOne<Release>().WithMany().HasForeignKey(x => new { x.TenantId, x.ReleaseId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Vulnerability>().WithMany().HasForeignKey(x => new { x.TenantId, x.VulnerabilityId })
            .HasPrincipalKey(v => new { v.TenantId, v.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<FindingImport>().WithMany().HasForeignKey(x => new { x.TenantId, x.FirstImportId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<FindingImport>().WithMany().HasForeignKey(x => new { x.TenantId, x.LastImportId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<FindingImport>().WithMany().HasForeignKey(x => new { x.TenantId, x.NotReportedImportId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t => t.HasCheckConstraint("ck_findings_severity", "severity_rank BETWEEN 1 AND 6"));
    }
}

internal sealed class FindingObservationConfiguration : IEntityTypeConfiguration<FindingObservation>
{
    public void Configure(EntityTypeBuilder<FindingObservation> b)
    {
        b.ToTable("finding_observations");
        b.HasKey(x => new { x.TenantId, x.FindingId, x.ImportId });
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.FindingId).HasColumnName("finding_id");
        b.Property(x => x.ImportId).HasColumnName("import_id");
        b.Property(x => x.Position).HasColumnName("position");
        b.Property(x => x.Severity).HasColumnName("severity_rank").HasConversion<short>();
        b.Property(x => x.ScannedAt).HasColumnName("scanned_at");
        b.HasIndex(x => new { x.TenantId, x.ImportId });
        b.HasOne<Finding>().WithMany().HasForeignKey(x => new { x.TenantId, x.FindingId })
            .HasPrincipalKey(f => new { f.TenantId, f.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<FindingImport>().WithMany().HasForeignKey(x => new { x.TenantId, x.ImportId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AssessmentConfiguration : IEntityTypeConfiguration<Assessment>
{
    public void Configure(EntityTypeBuilder<Assessment> b)
    {
        b.ToTable("assessments");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ReleaseId).HasColumnName("release_id");
        b.Property(x => x.VulnerabilityId).HasColumnName("vulnerability_id");
        b.Property(x => x.Revision).HasColumnName("revision");
        b.Property(x => x.Outcome).HasColumnName("outcome").HasMaxLength(20).HasConversion(SnakeEnum.Converter<AssessmentOutcome>());
        b.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(4000);
        b.Property(x => x.EvidenceRefs).HasColumnName("evidence_refs");
        b.Property(x => x.SbomRevisionId).HasColumnName("sbom_revision_id");
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasConversion(SnakeEnum.Converter<AssessmentStatus>());
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.ApprovedAt).HasColumnName("approved_at");
        b.Property(x => x.ApprovedBy).HasColumnName("approved_by");
        b.Property(x => x.ReviewReason).HasColumnName("review_reason").HasMaxLength(30).HasConversion(SnakeEnum.Converter<ReviewReason>());
        b.Property(x => x.ReviewRequiredAt).HasColumnName("review_required_at");
        b.Property(x => x.SupersededAt).HasColumnName("superseded_at");
        b.HasIndex(x => new { x.TenantId, x.ReleaseId, x.VulnerabilityId, x.Revision }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.ReleaseId, x.Status });
        // At most one revision per release and vulnerability counts at any time.
        b.HasIndex(x => new { x.TenantId, x.ReleaseId, x.VulnerabilityId }).IsUnique()
            .HasFilter("status IN ('approved', 'review_required')").HasDatabaseName("ux_assessments_current");
        b.HasOne<Release>().WithMany().HasForeignKey(x => new { x.TenantId, x.ReleaseId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Vulnerability>().WithMany().HasForeignKey(x => new { x.TenantId, x.VulnerabilityId })
            .HasPrincipalKey(v => new { v.TenantId, v.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<SbomRevision>().WithMany().HasForeignKey(x => new { x.TenantId, x.SbomRevisionId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t => t.HasCheckConstraint("ck_assessments_revision", "revision >= 1"));
        b.ToTable(t => t.HasCheckConstraint("ck_assessments_approval",
            "(status = 'draft' AND approved_at IS NULL) OR status = 'superseded' OR (status IN ('approved', 'review_required') AND approved_at IS NOT NULL)"));
    }
}

internal sealed class VulnerabilityIdentityConfiguration : IEntityTypeConfiguration<VulnerabilityIdentity>
{
    public void Configure(EntityTypeBuilder<VulnerabilityIdentity> b)
    {
        b.ToTable("vulnerability_identities");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.VulnerabilityId).HasColumnName("vulnerability_id");
        b.Property(x => x.PrimaryId).HasColumnName("primary_id");
        b.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(2000);
        b.Property(x => x.ConfirmedAt).HasColumnName("confirmed_at");
        b.Property(x => x.ConfirmedBy).HasColumnName("confirmed_by");
        b.Property(x => x.RevokedAt).HasColumnName("revoked_at");
        b.Property(x => x.RevokedBy).HasColumnName("revoked_by");
        b.Property(x => x.RevocationReason).HasColumnName("revocation_reason").HasMaxLength(2000);
        // A record is counted under at most one other at a time.
        b.HasIndex(x => new { x.TenantId, x.VulnerabilityId }).IsUnique().HasFilter("revoked_at IS NULL").HasDatabaseName("ux_vulnerability_identities_current");
        b.HasIndex(x => new { x.TenantId, x.PrimaryId });
        b.HasOne<Vulnerability>().WithMany().HasForeignKey(x => new { x.TenantId, x.VulnerabilityId })
            .HasPrincipalKey(v => new { v.TenantId, v.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Vulnerability>().WithMany().HasForeignKey(x => new { x.TenantId, x.PrimaryId })
            .HasPrincipalKey(v => new { v.TenantId, v.Id }).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t => t.HasCheckConstraint("ck_vulnerability_identities_two_records", "vulnerability_id <> primary_id"));
        b.ToTable(t => t.HasCheckConstraint("ck_vulnerability_identities_revocation", "(revoked_at IS NULL) = (revocation_reason IS NULL)"));
    }
}

internal sealed class ExploitDataImportConfiguration : IEntityTypeConfiguration<ExploitDataImport>
{
    public void Configure(EntityTypeBuilder<ExploitDataImport> b)
    {
        b.ToTable("exploit_data_imports");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Kind).HasColumnName("kind").HasMaxLength(10).HasConversion(SnakeEnum.Converter<ExploitDataKind>());
        b.Property(x => x.FileName).HasColumnName("file_name").HasMaxLength(200);
        b.Property(x => x.DocumentSha256).HasColumnName("document_sha256").HasMaxLength(64);
        b.Property(x => x.Size).HasColumnName("size");
        b.Property(x => x.Version).HasColumnName("version").HasMaxLength(50);
        b.Property(x => x.PublishedAt).HasColumnName("published_at");
        b.Property(x => x.Entries).HasColumnName("entries");
        b.Property(x => x.ImportedAt).HasColumnName("imported_at");
        b.Property(x => x.ImportedBy).HasColumnName("imported_by");
        b.HasIndex(x => new { x.TenantId, x.Kind, x.ImportedAt });
    }
}

internal sealed class KevEntryConfiguration : IEntityTypeConfiguration<KevEntry>
{
    public void Configure(EntityTypeBuilder<KevEntry> b)
    {
        b.ToTable("kev_entries");
        b.HasKey(x => new { x.TenantId, x.Cve });
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Cve).HasColumnName("cve").HasMaxLength(40);
        b.Property(x => x.ImportId).HasColumnName("import_id");
        b.Property(x => x.VendorProject).HasColumnName("vendor_project").HasMaxLength(200);
        b.Property(x => x.Product).HasColumnName("product").HasMaxLength(200);
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(300);
        b.Property(x => x.DateAdded).HasColumnName("date_added");
        b.Property(x => x.DueDate).HasColumnName("due_date");
        b.Property(x => x.KnownRansomware).HasColumnName("known_ransomware");
        b.HasOne<ExploitDataImport>().WithMany().HasForeignKey(x => new { x.TenantId, x.ImportId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class EpssScoreConfiguration : IEntityTypeConfiguration<EpssScore>
{
    public void Configure(EntityTypeBuilder<EpssScore> b)
    {
        b.ToTable("epss_scores");
        b.HasKey(x => new { x.TenantId, x.Cve });
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Cve).HasColumnName("cve").HasMaxLength(40);
        b.Property(x => x.ImportId).HasColumnName("import_id");
        b.Property(x => x.Score).HasColumnName("score");
        b.Property(x => x.Percentile).HasColumnName("percentile");
        b.HasOne<ExploitDataImport>().WithMany().HasForeignKey(x => new { x.TenantId, x.ImportId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class VexImportConfiguration : IEntityTypeConfiguration<VexImport>
{
    public void Configure(EntityTypeBuilder<VexImport> b)
    {
        b.ToTable("vex_imports");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ReleaseId).HasColumnName("release_id");
        b.Property(x => x.Format).HasColumnName("format").HasMaxLength(20).HasConversion(SnakeEnum.Converter<VexFormat>());
        b.Property(x => x.FileName).HasColumnName("file_name").HasMaxLength(200);
        b.Property(x => x.DocumentSha256).HasColumnName("document_sha256").HasMaxLength(64);
        b.Property(x => x.Size).HasColumnName("size");
        b.Property(x => x.DocumentId).HasColumnName("document_id").HasMaxLength(300);
        b.Property(x => x.Author).HasColumnName("author").HasMaxLength(300);
        b.Property(x => x.IssuedAt).HasColumnName("issued_at");
        b.Property(x => x.Statements).HasColumnName("statements");
        b.Property(x => x.DraftsCreated).HasColumnName("drafts_created");
        b.Property(x => x.Results).HasColumnName("results").HasColumnType("jsonb");
        b.Property(x => x.ImportedAt).HasColumnName("imported_at");
        b.Property(x => x.ImportedBy).HasColumnName("imported_by");
        b.HasIndex(x => new { x.TenantId, x.ReleaseId, x.ImportedAt });
        b.HasOne<Release>().WithMany().HasForeignKey(x => new { x.TenantId, x.ReleaseId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
