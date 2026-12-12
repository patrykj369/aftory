// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.Platform;

public enum AuditOutcome
{
    Succeeded = 1,
    Denied = 2,
    Failed = 3,
}

/// <summary>
/// One audited action (FR-004): who, in which organisation, when, on what, what, the result and
/// the correlation id. Append-only: the database rejects UPDATE, DELETE and TRUNCATE (T-SEC-03).
/// Not <see cref="ITenantOwned"/> on purpose: platform events (sign-in, denied cross-tenant
/// access) have no tenant, so reads filter by tenant explicitly.
/// </summary>
public sealed class AuditEvent
{
    public Guid Id { get; init; }
    public Guid? TenantId { get; init; }
    public DateTimeOffset OccurredAt { get; init; }
    public required string ActorType { get; init; }
    public string? ActorId { get; init; }
    public required string Action { get; init; }
    public string? ObjectType { get; init; }
    public string? ObjectId { get; init; }
    public AuditOutcome Outcome { get; init; }
    public string? CorrelationId { get; init; }
    /// <summary>Small JSON object with identifiers only; never tokens, secrets or payloads.</summary>
    public string? Details { get; init; }
}

public enum JobState
{
    Queued = 1,
    Running = 2,
    Succeeded = 3,
    /// <summary>Last attempt failed; another attempt is scheduled at RunAfter.</summary>
    Failed = 4,
    /// <summary>Out of attempts. Needs a person: diagnose, then retry by hand (FR-074).</summary>
    DeadLettered = 5,
}

/// <summary>Durable background work in PostgreSQL. Always owned by one tenant and run inside its scope.</summary>
public sealed class Job : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public required string Type { get; init; }
    public required string Payload { get; init; }
    public string? IdempotencyKey { get; init; }
    public JobState State { get; set; }
    public int Attempts { get; set; }
    public int MaxAttempts { get; init; }
    public DateTimeOffset RunAfter { get; set; }
    public string? LeaseOwner { get; set; }
    public DateTimeOffset? LeaseExpiresAt { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public string? CorrelationId { get; init; }
}

public enum OutboxStatus
{
    Pending = 1,
    Processed = 2,
    /// <summary>Repeatedly failed; kept for diagnosis, not retried automatically.</summary>
    Quarantined = 3,
}

/// <summary>
/// Domain event written in the same transaction as the change that caused it (docs/06 §5), so an
/// event exists if and only if the change was committed.
/// </summary>
public sealed class OutboxMessage
{
    public Guid Id { get; init; }
    public Guid? TenantId { get; init; }
    public required string Type { get; init; }
    public required string Payload { get; init; }
    public DateTimeOffset OccurredAt { get; init; }
    public string? CorrelationId { get; init; }
    public OutboxStatus Status { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
    public string? LastError { get; set; }
}

/// <summary>
/// Remembers the outcome of a request carrying an idempotency key (FR-070): the same key with the
/// same canonical content returns the stored result, the same key with other content is a conflict.
/// </summary>
public sealed class IdempotencyRecord : ITenantOwned
{
    public Guid TenantId { get; init; }
    public required string Scope { get; init; }
    public required string Key { get; init; }
    public required string RequestHash { get; init; }
    public required string Response { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}

/// <summary>Metadata of a raw document (SBOM, import file) kept byte-for-byte in storage, addressed by SHA-256.</summary>
public sealed class RawDocument : ITenantOwned
{
    public Guid TenantId { get; init; }
    public required string Sha256 { get; init; }
    public long Size { get; init; }
    public required string MediaType { get; init; }
    public DateTimeOffset StoredAt { get; init; }
}

/// <summary>
/// Last sign of life of one worker process (PSCP-051). Instance-level, not tenant data: the operations monitor
/// raises <c>worker_silent</c> when no worker has been seen for a while.
/// </summary>
public sealed class WorkerHeartbeat
{
    public required string WorkerId { get; init; }
    public required string Host { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset SeenAt { get; set; }
}

/// <summary>
/// A version of Aftory that ran against this database (PSCP-081). Written by "Aftory.Api migrate" the first time a
/// version migrates it, never changed or deleted: the instance's upgrade history, read by the in-app changelog.
/// </summary>
public sealed class InstanceVersion
{
    public required string Version { get; init; }
    public string? Revision { get; init; }
    public DateTimeOffset InstalledAt { get; init; }
}
