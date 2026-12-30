// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Evidence;
using Aftory.Domain.InstalledBase;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Aftory.Infrastructure.Persistence.Configurations;

internal sealed class SourceConfiguration : IEntityTypeConfiguration<Source>
{
    public void Configure(EntityTypeBuilder<Source> b)
    {
        b.ToTable("sources");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(200);
        b.Property(x => x.Type).HasColumnName("type").HasMaxLength(20).HasConversion(SnakeEnum.Converter<SourceType>());
        b.Property(x => x.Description).HasColumnName("description").HasMaxLength(2000);
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasConversion(SnakeEnum.Converter<SourceStatus>());
        b.Property(x => x.AllowedKinds).HasColumnName("allowed_kinds");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.StatusChangedAt).HasColumnName("status_changed_at");
        b.Property(x => x.StatusChangedBy).HasColumnName("status_changed_by");
        b.Property(x => x.StatusReason).HasColumnName("status_reason").HasMaxLength(1000);
        b.Property(x => x.LastSeenAt).HasColumnName("last_seen_at");
        b.Property(x => x.TrustRevision).HasColumnName("trust_revision").IsConcurrencyToken();
        b.Property(x => x.ApplyInstalledBase).HasColumnName("apply_installed_base");
        b.HasIndex(x => new { x.TenantId, x.Name }).IsUnique().HasFilter("status <> 'revoked'");
        b.ToTable(t =>
        {
            t.HasCheckConstraint("ck_sources_kinds",
                "allowed_kinds <@ ARRAY['runtime','offline-runtime','pipeline','download','manual','change','installed-base','environment']::text[]");
            t.HasCheckConstraint("ck_sources_apply_installed_base", "NOT apply_installed_base OR 'installed-base' = ANY (allowed_kinds)");
        });
    }
}

internal sealed class SourceScopeEntryConfiguration : IEntityTypeConfiguration<SourceScopeEntry>
{
    public void Configure(EntityTypeBuilder<SourceScopeEntry> b)
    {
        b.ToTable("source_scope");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.SourceId).HasColumnName("source_id");
        b.Property(x => x.InstallationId).HasColumnName("installation_id");
        b.Property(x => x.NodeId).HasColumnName("node_id");
        b.Property(x => x.AddedAt).HasColumnName("added_at");
        b.Property(x => x.AddedBy).HasColumnName("added_by");
        b.HasIndex(x => new { x.TenantId, x.SourceId, x.InstallationId, x.NodeId }).IsUnique().AreNullsDistinct(false);
        b.HasOne<Source>().WithMany().HasForeignKey(x => new { x.TenantId, x.SourceId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Installation>().WithMany().HasForeignKey(x => new { x.TenantId, x.InstallationId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Node>().WithMany().HasForeignKey(x => new { x.TenantId, x.NodeId })
            .HasPrincipalKey(n => new { n.TenantId, n.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SourceNodeIdentityConfiguration : IEntityTypeConfiguration<SourceNodeIdentity>
{
    public void Configure(EntityTypeBuilder<SourceNodeIdentity> b)
    {
        b.ToTable("source_node_identities");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.SourceId).HasColumnName("source_id");
        b.Property(x => x.ExternalRef).HasColumnName("external_ref").HasMaxLength(128);
        b.Property(x => x.NodeId).HasColumnName("node_id");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.RemovedAt).HasColumnName("removed_at");
        b.Property(x => x.RemovedBy).HasColumnName("removed_by");
        // One live meaning per external reference of a source.
        b.HasIndex(x => new { x.TenantId, x.SourceId, x.ExternalRef }).IsUnique().HasFilter("removed_at IS NULL");
        b.HasOne<Source>().WithMany().HasForeignKey(x => new { x.TenantId, x.SourceId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Node>().WithMany().HasForeignKey(x => new { x.TenantId, x.NodeId })
            .HasPrincipalKey(n => new { n.TenantId, n.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SourceCredentialConfiguration : IEntityTypeConfiguration<SourceCredential>
{
    public void Configure(EntityTypeBuilder<SourceCredential> b)
    {
        b.ToTable("source_credentials");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.SourceId).HasColumnName("source_id");
        b.Property(x => x.Prefix).HasColumnName("prefix").HasMaxLength(16);
        b.Property(x => x.TokenHash).HasColumnName("token_hash").HasMaxLength(64).IsFixedLength();
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        b.Property(x => x.RevokedAt).HasColumnName("revoked_at");
        b.Property(x => x.RevokedBy).HasColumnName("revoked_by");
        b.Property(x => x.LastUsedAt).HasColumnName("last_used_at");
        // Looked up before the tenant is known, so unique across the platform.
        b.HasIndex(x => x.TokenHash).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.SourceId });
        b.HasOne<Source>().WithMany().HasForeignKey(x => new { x.TenantId, x.SourceId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class OfflineReportKeyConfiguration : IEntityTypeConfiguration<OfflineReportKey>
{
    public void Configure(EntityTypeBuilder<OfflineReportKey> b)
    {
        b.ToTable("offline_report_keys");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.SourceId).HasColumnName("source_id");
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(100);
        b.Property(x => x.Algorithm).HasColumnName("algorithm").HasMaxLength(30);
        b.Property(x => x.PublicKey).HasColumnName("public_key");
        b.Property(x => x.Fingerprint).HasColumnName("fingerprint").HasMaxLength(64).IsFixedLength();
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasConversion(SnakeEnum.Converter<OfflineKeyStatus>());
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.Property(x => x.RetiredAt).HasColumnName("retired_at");
        b.Property(x => x.RetiredBy).HasColumnName("retired_by");
        b.Property(x => x.AcceptUntil).HasColumnName("accept_until");
        b.Property(x => x.RevokedAt).HasColumnName("revoked_at");
        b.Property(x => x.RevokedBy).HasColumnName("revoked_by");
        b.Property(x => x.RevokeReason).HasColumnName("revoke_reason").HasMaxLength(500);
        b.Property(x => x.LastUsedAt).HasColumnName("last_used_at");
        // A key once registered, even revoked, cannot be registered again in the tenant.
        b.HasIndex(x => new { x.TenantId, x.Fingerprint }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.SourceId });
        b.HasOne<Source>().WithMany().HasForeignKey(x => new { x.TenantId, x.SourceId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id }).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t =>
        {
            t.HasCheckConstraint("ck_offline_report_keys_algorithm", "algorithm = 'ecdsa-p256-sha256'");
            t.HasCheckConstraint("ck_offline_report_keys_fingerprint", "fingerprint ~ '^[0-9a-f]{64}$'");
            t.HasCheckConstraint("ck_offline_report_keys_status", "(status = 'active' AND retired_at IS NULL AND revoked_at IS NULL)"
                + " OR (status = 'retired' AND retired_at IS NOT NULL AND accept_until IS NOT NULL AND revoked_at IS NULL)"
                + " OR (status = 'revoked' AND revoked_at IS NOT NULL)");
        });
    }
}

internal sealed class EvidencePolicyConfiguration : IEntityTypeConfiguration<EvidencePolicy>
{
    public void Configure(EntityTypeBuilder<EvidencePolicy> b)
    {
        b.ToTable("evidence_policies");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Revision).HasColumnName("revision");
        b.Property(x => x.RuntimeValidityHours).HasColumnName("runtime_validity_hours");
        b.Property(x => x.FutureToleranceSeconds).HasColumnName("future_tolerance_seconds");
        b.Property(x => x.ConflictWindowMinutes).HasColumnName("conflict_window_minutes");
        b.Property(x => x.RuntimeMethods).HasColumnName("runtime_methods");
        b.Property(x => x.SignedOfflineReports).HasColumnName("signed_offline_reports");
        b.Property(x => x.Note).HasColumnName("note").HasMaxLength(1000);
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CreatedBy).HasColumnName("created_by");
        b.HasIndex(x => new { x.TenantId, x.Revision }).IsUnique();
        b.ToTable(t =>
        {
            t.HasCheckConstraint("ck_evidence_policies_revision", "revision >= 1");
            t.HasCheckConstraint("ck_evidence_policies_validity", "runtime_validity_hours BETWEEN 1 AND 720");
            t.HasCheckConstraint("ck_evidence_policies_tolerance", "future_tolerance_seconds BETWEEN 0 AND 3600");
            t.HasCheckConstraint("ck_evidence_policies_window", "conflict_window_minutes BETWEEN 1 AND 1440");
        });
    }
}

internal sealed class ObservationConfiguration : IEntityTypeConfiguration<Observation>
{
    public void Configure(EntityTypeBuilder<Observation> b)
    {
        b.ToTable("observations");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.SourceId).HasColumnName("source_id");
        b.Property(x => x.EventId).HasColumnName("event_id").HasMaxLength(128);
        b.Property(x => x.ContentHash).HasColumnName("content_hash").HasMaxLength(64).IsFixedLength();
        b.Property(x => x.Kind).HasColumnName("kind").HasMaxLength(20);
        b.Property(x => x.InstallationExternalId).HasColumnName("installation_external_id").HasMaxLength(128);
        b.Property(x => x.NodeExternalId).HasColumnName("node_external_id").HasMaxLength(128);
        b.Property(x => x.InstallationId).HasColumnName("installation_id");
        b.Property(x => x.NodeId).HasColumnName("node_id");
        b.Property(x => x.ResolvedVia).HasColumnName("resolved_via").HasMaxLength(20);
        b.Property(x => x.ObservedAt).HasColumnName("observed_at");
        b.Property(x => x.ReceivedAt).HasColumnName("received_at");
        b.Property(x => x.ProcessStartedAt).HasColumnName("process_started_at");
        b.Property(x => x.Method).HasColumnName("method").HasMaxLength(64);
        b.Property(x => x.ClaimedReleaseExternalId).HasColumnName("claimed_release_external_id").HasMaxLength(128);
        b.Property(x => x.Validation).HasColumnName("validation").HasMaxLength(20).HasConversion(SnakeEnum.Converter<EvidenceValidation>());
        b.Property(x => x.ValidationReasons).HasColumnName("validation_reasons");
        b.Property(x => x.SourceTrustRevision).HasColumnName("source_trust_revision");
        b.Property(x => x.PolicyRevision).HasColumnName("policy_revision");
        b.Property(x => x.CredentialId).HasColumnName("credential_id");
        b.Property(x => x.OfflineKeyId).HasColumnName("offline_key_id");
        b.Property(x => x.SubmittedBy).HasColumnName("submitted_by");
        b.Property(x => x.Payload).HasColumnName("payload").HasColumnType("jsonb");
        b.Property(x => x.RecheckOf).HasColumnName("recheck_of");
        // A quarantined observation is accepted at most once by a recheck.
        b.HasIndex(x => new { x.TenantId, x.RecheckOf }).IsUnique().HasFilter("recheck_of IS NOT NULL");
        b.HasOne<Observation>().WithMany().HasForeignKey(x => new { x.TenantId, x.RecheckOf })
            .HasPrincipalKey(o => new { o.TenantId, o.Id }).OnDelete(DeleteBehavior.Restrict);
        // The idempotency key of FR-070: one event id per source, for ever.
        b.HasIndex(x => new { x.TenantId, x.SourceId, x.EventId }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.SourceId, x.ReceivedAt });
        b.HasIndex(x => new { x.TenantId, x.NodeId, x.ObservedAt });
        b.HasOne<Source>().WithMany().HasForeignKey(x => new { x.TenantId, x.SourceId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<SourceCredential>().WithMany().HasForeignKey(x => new { x.TenantId, x.CredentialId })
            .HasPrincipalKey(c => new { c.TenantId, c.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<OfflineReportKey>().WithMany().HasForeignKey(x => new { x.TenantId, x.OfflineKeyId })
            .HasPrincipalKey(k => new { k.TenantId, k.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Installation>().WithMany().HasForeignKey(x => new { x.TenantId, x.InstallationId })
            .HasPrincipalKey(i => new { i.TenantId, i.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Node>().WithMany().HasForeignKey(x => new { x.TenantId, x.NodeId })
            .HasPrincipalKey(n => new { n.TenantId, n.Id }).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t =>
        {
            t.HasCheckConstraint("ck_observations_kind", "kind IN ('runtime','offline-runtime','pipeline','download','manual','change')");
            t.HasCheckConstraint("ck_observations_validation", "validation IN ('pending','accepted','quarantined','rejected')");
            t.HasCheckConstraint("ck_observations_quarantine_reason", "(validation = 'quarantined') = (cardinality(validation_reasons) > 0)");
            t.HasCheckConstraint("ck_observations_resolution", "(node_id IS NULL) = (installation_id IS NULL)");
            // Who vouches for the event: a source credential, or a verified signature of a registered offline key (PSCP-062).
            t.HasCheckConstraint("ck_observations_sender", "(credential_id IS NULL) <> (offline_key_id IS NULL)");
            t.HasCheckConstraint("ck_observations_offline_signed", "offline_key_id IS NULL OR kind = 'offline-runtime'");
        });
    }
}

internal sealed class ObservationRecognitionConfiguration : IEntityTypeConfiguration<ObservationRecognition>
{
    public void Configure(EntityTypeBuilder<ObservationRecognition> b)
    {
        b.ToTable("observation_recognitions");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.ObservationId).HasColumnName("observation_id");
        b.Property(x => x.Algorithm).HasColumnName("algorithm").HasMaxLength(64);
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasConversion(SnakeEnum.Converter<RecognitionStatus>());
        b.Property(x => x.ReleaseId).HasColumnName("release_id");
        b.Property(x => x.Quality).HasColumnName("quality").HasMaxLength(30).HasConversion(SnakeEnum.Converter<EvidenceQuality>());
        b.Property(x => x.Reasons).HasColumnName("reasons");
        b.Property(x => x.FlaggedArtifacts).HasColumnName("flagged_artifacts");
        b.Property(x => x.RecognisedAt).HasColumnName("recognised_at");
        b.HasIndex(x => new { x.TenantId, x.ObservationId, x.RecognisedAt });
        b.HasIndex(x => new { x.TenantId, x.ReleaseId });
        b.HasOne<Observation>().WithMany().HasForeignKey(x => new { x.TenantId, x.ObservationId })
            .HasPrincipalKey(o => new { o.TenantId, o.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Aftory.Domain.Products.Release>().WithMany().HasForeignKey(x => new { x.TenantId, x.ReleaseId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t =>
        {
            t.HasCheckConstraint("ck_observation_recognitions_release", "(status = 'recognised') = (release_id IS NOT NULL)");
            t.HasCheckConstraint("ck_observation_recognitions_verified",
                "quality <> 'verified_observation' OR status = 'recognised'");
        });
    }
}

internal sealed class ProcessWatchConfiguration : IEntityTypeConfiguration<ProcessWatch>
{
    public void Configure(EntityTypeBuilder<ProcessWatch> b)
    {
        b.ToTable("process_watches");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.NodeId).HasColumnName("node_id");
        b.Property(x => x.ReleaseId).HasColumnName("release_id");
        b.Property(x => x.SourceId).HasColumnName("source_id");
        b.Property(x => x.OfflineKeyId).HasColumnName("offline_key_id");
        b.Property(x => x.ProcessStartedAt).HasColumnName("process_started_at");
        b.Property(x => x.WatchedFrom).HasColumnName("watched_from");
        b.Property(x => x.LastLookAt).HasColumnName("last_look_at");
        b.Property(x => x.Looks).HasColumnName("looks");
        b.HasIndex(x => new { x.TenantId, x.NodeId, x.ReleaseId, x.SourceId, x.OfflineKeyId, x.ProcessStartedAt }).IsUnique().AreNullsDistinct(false);
        b.HasOne<Node>().WithMany().HasForeignKey(x => new { x.TenantId, x.NodeId })
            .HasPrincipalKey(n => new { n.TenantId, n.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Aftory.Domain.Products.Release>().WithMany().HasForeignKey(x => new { x.TenantId, x.ReleaseId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Source>().WithMany().HasForeignKey(x => new { x.TenantId, x.SourceId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id }).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t => t.HasCheckConstraint("ck_process_watches_time", "watched_from <= last_look_at AND looks >= 1"));
    }
}

internal sealed class LoadedFileConfiguration : IEntityTypeConfiguration<LoadedFile>
{
    public void Configure(EntityTypeBuilder<LoadedFile> b)
    {
        b.ToTable("loaded_files");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.NodeId).HasColumnName("node_id");
        b.Property(x => x.ReleaseId).HasColumnName("release_id");
        b.Property(x => x.SourceId).HasColumnName("source_id");
        b.Property(x => x.OfflineKeyId).HasColumnName("offline_key_id");
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(260);
        b.Property(x => x.SeenAt).HasColumnName("seen_at");
        b.Property(x => x.ObservationId).HasColumnName("observation_id");
        b.HasIndex(x => new { x.TenantId, x.NodeId, x.ReleaseId, x.Name, x.SourceId, x.OfflineKeyId }).IsUnique().AreNullsDistinct(false);
        b.HasIndex(x => new { x.TenantId, x.ObservationId });
        b.HasOne<Node>().WithMany().HasForeignKey(x => new { x.TenantId, x.NodeId })
            .HasPrincipalKey(n => new { n.TenantId, n.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Aftory.Domain.Products.Release>().WithMany().HasForeignKey(x => new { x.TenantId, x.ReleaseId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Source>().WithMany().HasForeignKey(x => new { x.TenantId, x.SourceId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id }).OnDelete(DeleteBehavior.Restrict);
        // The observation stays as long as this row names it (RetentionCompaction keeps it).
        b.HasOne<Observation>().WithMany().HasForeignKey(x => new { x.TenantId, x.ObservationId })
            .HasPrincipalKey(o => new { o.TenantId, o.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class NodeEvaluationConfiguration : IEntityTypeConfiguration<NodeEvaluation>
{
    public void Configure(EntityTypeBuilder<NodeEvaluation> b)
    {
        b.ToTable("node_evaluations");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.NodeId).HasColumnName("node_id");
        b.Property(x => x.Algorithm).HasColumnName("algorithm").HasMaxLength(64);
        b.Property(x => x.PolicyRevision).HasColumnName("policy_revision");
        b.Property(x => x.State).HasColumnName("state").HasMaxLength(30).HasConversion(SnakeEnum.Converter<NodeEvidenceState>());
        b.Property(x => x.ReleaseId).HasColumnName("release_id");
        b.Property(x => x.ValidUntil).HasColumnName("valid_until");
        b.Property(x => x.Reasons).HasColumnName("reasons");
        b.Property(x => x.InputObservationIds).HasColumnName("input_observation_ids");
        b.Property(x => x.Trigger).HasColumnName("trigger").HasMaxLength(64);
        b.Property(x => x.EvaluatedAt).HasColumnName("evaluated_at");
        b.HasIndex(x => new { x.TenantId, x.NodeId, x.EvaluatedAt });
        b.HasOne<Node>().WithMany().HasForeignKey(x => new { x.TenantId, x.NodeId })
            .HasPrincipalKey(n => new { n.TenantId, n.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Aftory.Domain.Products.Release>().WithMany().HasForeignKey(x => new { x.TenantId, x.ReleaseId })
            .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
