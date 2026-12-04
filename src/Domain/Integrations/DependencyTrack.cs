// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.Integrations;

/// <summary>
/// The organisation's Dependency-Track server (FR-071, docs/37). One per tenant. The base URL must be on the
/// operator's allow-list (SSRF, docs/06 §5); the API key is stored only encrypted and never shown again.
/// </summary>
public sealed class DependencyTrackConnection : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public required string BaseUrl { get; set; }
    /// <summary>The API key, encrypted with the platform's data-protection keys.</summary>
    public required string ApiKeyProtected { get; set; }
    /// <summary>Last four characters, so people can tell keys apart without seeing one.</summary>
    public required string ApiKeyHint { get; set; }
    public bool Enabled { get; set; } = true;
    public int SyncIntervalMinutes { get; set; } = 60;
    public string? ServerVersion { get; set; }
    public DateTimeOffset? LastCheckedAt { get; set; }
    public string? LastCheckError { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
}

public enum MappingStatus
{
    /// <summary>Someone named the release; nothing is imported until a Security Manager or administrator approves.</summary>
    Proposed = 1,
    Approved,
    /// <summary>No longer synchronised. Findings already imported stay.</summary>
    Retired,
}

/// <summary>
/// One Dependency-Track project (a UUID) mapped to exactly one Aftory release. Only an approved mapping is
/// synchronised: the project's name and version are never matched to a release automatically (docs/06 §5).
/// </summary>
public sealed class DependencyTrackMapping : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid ConnectionId { get; init; }
    public Guid ProjectUuid { get; init; }
    /// <summary>Name and version as Dependency-Track showed them when the mapping was proposed; informative only.</summary>
    public required string ProjectName { get; init; }
    public string? ProjectVersion { get; init; }
    public Guid ReleaseId { get; init; }
    public MappingStatus Status { get; set; } = MappingStatus.Proposed;
    public DateTimeOffset ProposedAt { get; init; }
    public Guid? ProposedBy { get; init; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTimeOffset? RetiredAt { get; set; }
    public Guid? RetiredBy { get; set; }
    public string? RetireReason { get; set; }
    public DateTimeOffset? LastSyncAt { get; set; }
    public DateTimeOffset? LastSuccessAt { get; set; }
    public string? LastError { get; set; }
    /// <summary>Failed attempts since the last success (FR-074).</summary>
    public int ConsecutiveFailures { get; set; }
    /// <summary>When a temporary failure is tried again, sooner than the interval; null after a success or a failure that needs a person.</summary>
    public DateTimeOffset? RetryAt { get; set; }
}

public enum SyncOutcome
{
    /// <summary>A new findings report was handed to the findings import (PSCP-014).</summary>
    Imported = 1,
    /// <summary>Dependency-Track reported exactly what the last import already holds.</summary>
    Unchanged,
    /// <summary>Nothing was imported; what was imported before stays as it was.</summary>
    Failed,
}

/// <summary>One synchronisation attempt of a mapping, kept for the integration's history (FR-071). Append-only.</summary>
public sealed class DependencyTrackSync : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid MappingId { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset FinishedAt { get; init; }
    public SyncOutcome Outcome { get; init; }
    /// <summary>Machine-readable cause of a failure, for example unauthorized, not_found or not_analysed.</summary>
    public string? Error { get; init; }
    public string? Detail { get; init; }
    public int Findings { get; init; }
    /// <summary>Findings Dependency-Track marks as suppressed. They are imported like the rest: suppression is its decision, not an Aftory assessment.</summary>
    public int Suppressed { get; init; }
    /// <summary>Findings left out because the import contract cannot hold them (no version, unknown identifier form).</summary>
    public int Skipped { get; init; }
    public Guid? FindingImportId { get; init; }
    public string? ServerVersion { get; init; }
    public DateTimeOffset? AnalysedAt { get; init; }
}

/// <summary>
/// Which synchronisation failures go away by themselves and which need a person (FR-074, docs/40). A temporary one is
/// tried again sooner than the interval, with a growing delay; one that needs a person keeps the normal interval, so a
/// fixed server or key recovers without anyone pressing a button, but the screen says someone has to act.
/// </summary>
public static class SyncFailures
{
    public static readonly TimeSpan FirstRetry = TimeSpan.FromMinutes(5);

    /// <summary>The server or the network did not answer usefully, or Dependency-Track has not analysed the project yet.</summary>
    public static bool IsTemporary(string? code) => code is "timeout" or "unreachable" or "server_error" or "unexpected_response" or "not_analysed";

    /// <summary>5, 10, 20, 40 … minutes after the n-th failure in a row, never later than the normal interval.</summary>
    public static TimeSpan RetryDelay(int consecutiveFailures, int intervalMinutes)
    {
        var interval = TimeSpan.FromMinutes(intervalMinutes);
        var exponent = Math.Clamp(consecutiveFailures - 1, 0, 20);
        var delay = FirstRetry * Math.Pow(2, exponent);
        return delay < interval ? delay : interval;
    }
}
