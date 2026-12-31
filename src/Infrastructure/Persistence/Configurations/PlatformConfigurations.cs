// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using Aftory.Domain.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Aftory.Infrastructure.Persistence.Configurations;

/// <summary>Enums stored as readable snake_case text, so raw SQL and manual diagnosis need no lookup table.</summary>
internal static class SnakeEnum
{
    public static string ToWire<T>(T value) where T : struct, Enum
    {
        var name = value.ToString();
        var sb = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            if (char.IsUpper(name[i]) && i > 0)
            {
                sb.Append('_');
            }

            sb.Append(char.ToLowerInvariant(name[i]));
        }

        return sb.ToString();
    }

    public static T FromWire<T>(string value) where T : struct, Enum =>
        Enum.GetValues<T>().Single(v => ToWire(v) == value);

    public static ValueConverter<T, string> Converter<T>() where T : struct, Enum =>
        new(v => ToWire(v), s => FromWire<T>(s));
}

/// <summary>Wire names of platform enums for API responses; identical to what the database stores.</summary>
public static class SnakeEnumPublic
{
    public static string ToWire<T>(T value) where T : struct, Enum => SnakeEnum.ToWire(value);

    /// <summary>The value a wire name stands for, or null when no value has this name.</summary>
    public static T? Parse<T>(string? wire) where T : struct, Enum
    {
        foreach (var value in Enum.GetValues<T>())
        {
            if (SnakeEnum.ToWire(value) == wire)
            {
                return value;
            }
        }

        return null;
    }
}

internal sealed class AuditEventConfiguration : IEntityTypeConfiguration<AuditEvent>
{
    public void Configure(EntityTypeBuilder<AuditEvent> b)
    {
        b.ToTable("audit_events");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.OccurredAt).HasColumnName("occurred_at");
        b.Property(x => x.ActorType).HasColumnName("actor_type").HasMaxLength(20);
        b.Property(x => x.ActorId).HasColumnName("actor_id").HasMaxLength(100);
        b.Property(x => x.Action).HasColumnName("action").HasMaxLength(100);
        b.Property(x => x.ObjectType).HasColumnName("object_type").HasMaxLength(50);
        b.Property(x => x.ObjectId).HasColumnName("object_id").HasMaxLength(100);
        b.Property(x => x.Outcome).HasColumnName("outcome").HasMaxLength(20).HasConversion(SnakeEnum.Converter<AuditOutcome>());
        b.Property(x => x.CorrelationId).HasColumnName("correlation_id").HasMaxLength(64);
        b.Property(x => x.Details).HasColumnName("details").HasColumnType("jsonb");
        // Newest first per tenant, with the id as a stable tiebreaker for cursor paging.
        b.HasIndex(x => new { x.TenantId, x.OccurredAt, x.Id });
    }
}

internal sealed class JobConfiguration : IEntityTypeConfiguration<Job>
{
    public void Configure(EntityTypeBuilder<Job> b)
    {
        b.ToTable("jobs");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Type).HasColumnName("type").HasMaxLength(100);
        b.Property(x => x.Payload).HasColumnName("payload").HasColumnType("jsonb");
        b.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(200);
        b.Property(x => x.State).HasColumnName("state").HasMaxLength(20).HasConversion(SnakeEnum.Converter<JobState>());
        b.Property(x => x.Attempts).HasColumnName("attempts");
        b.Property(x => x.MaxAttempts).HasColumnName("max_attempts");
        b.Property(x => x.RunAfter).HasColumnName("run_after");
        b.Property(x => x.LeaseOwner).HasColumnName("lease_owner").HasMaxLength(100);
        b.Property(x => x.LeaseExpiresAt).HasColumnName("lease_expires_at");
        b.Property(x => x.LastError).HasColumnName("last_error").HasMaxLength(2000);
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.StartedAt).HasColumnName("started_at");
        b.Property(x => x.FinishedAt).HasColumnName("finished_at");
        b.Property(x => x.CorrelationId).HasColumnName("correlation_id").HasMaxLength(64);
        b.HasIndex(x => new { x.TenantId, x.Type, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
        b.HasIndex(x => new { x.State, x.RunAfter });
        b.HasOne<Domain.Identity.Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        b.ToTable(t => t.HasCheckConstraint("ck_jobs_attempts", "attempts >= 0 AND max_attempts >= 1"));
    }
}

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> b)
    {
        b.ToTable("outbox_messages");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Type).HasColumnName("type").HasMaxLength(100);
        b.Property(x => x.Payload).HasColumnName("payload").HasColumnType("jsonb");
        b.Property(x => x.OccurredAt).HasColumnName("occurred_at");
        b.Property(x => x.CorrelationId).HasColumnName("correlation_id").HasMaxLength(64);
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).HasConversion(SnakeEnum.Converter<OutboxStatus>());
        b.Property(x => x.Attempts).HasColumnName("attempts");
        b.Property(x => x.NextAttemptAt).HasColumnName("next_attempt_at");
        b.Property(x => x.ProcessedAt).HasColumnName("processed_at");
        b.Property(x => x.LastError).HasColumnName("last_error").HasMaxLength(2000);
        b.HasIndex(x => new { x.Status, x.NextAttemptAt });
    }
}

internal sealed class IdempotencyRecordConfiguration : IEntityTypeConfiguration<IdempotencyRecord>
{
    public void Configure(EntityTypeBuilder<IdempotencyRecord> b)
    {
        b.ToTable("idempotency_records");
        b.HasKey(x => new { x.TenantId, x.Scope, x.Key });
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Scope).HasColumnName("scope").HasMaxLength(100);
        b.Property(x => x.Key).HasColumnName("key").HasMaxLength(200);
        b.Property(x => x.RequestHash).HasColumnName("request_hash").HasMaxLength(64);
        b.Property(x => x.Response).HasColumnName("response").HasColumnType("jsonb");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.HasOne<Domain.Identity.Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class RawDocumentConfiguration : IEntityTypeConfiguration<RawDocument>
{
    public void Configure(EntityTypeBuilder<RawDocument> b)
    {
        b.ToTable("raw_documents");
        b.HasKey(x => new { x.TenantId, x.Sha256 });
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Sha256).HasColumnName("sha256").HasMaxLength(64);
        b.Property(x => x.Size).HasColumnName("size");
        b.Property(x => x.MediaType).HasColumnName("media_type").HasMaxLength(100);
        b.Property(x => x.StoredAt).HasColumnName("stored_at");
        b.HasOne<Domain.Identity.Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class WorkerHeartbeatConfiguration : IEntityTypeConfiguration<WorkerHeartbeat>
{
    public void Configure(EntityTypeBuilder<WorkerHeartbeat> b)
    {
        b.ToTable("worker_heartbeats");
        b.HasKey(x => x.WorkerId);
        b.Property(x => x.WorkerId).HasColumnName("worker_id").HasMaxLength(100);
        b.Property(x => x.Host).HasColumnName("host").HasMaxLength(200);
        b.Property(x => x.StartedAt).HasColumnName("started_at");
        b.Property(x => x.SeenAt).HasColumnName("seen_at");
        b.HasIndex(x => x.SeenAt);
    }
}

internal sealed class InstanceVersionConfiguration : IEntityTypeConfiguration<InstanceVersion>
{
    public void Configure(EntityTypeBuilder<InstanceVersion> b)
    {
        b.ToTable("instance_versions");
        b.HasKey(x => x.Version);
        b.Property(x => x.Version).HasColumnName("version").HasMaxLength(64);
        b.Property(x => x.Revision).HasColumnName("revision").HasMaxLength(64);
        b.Property(x => x.InstalledAt).HasColumnName("installed_at");
        b.HasIndex(x => x.InstalledAt);
    }
}
