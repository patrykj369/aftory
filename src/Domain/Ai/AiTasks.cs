// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.Ai;

/// <summary>
/// How an organisation uses AI (ADR-028, docs/67 §2). Disabled is the default: no AI connection at all. Local only never
/// reaches a provider outside the organisation's infrastructure, not even as a fallback. External allowed (BYOK, PSCP-095)
/// may use an outside service, but organisation data goes there only for features the Administrator consented to.
/// </summary>
public enum AiMode
{
    Disabled = 1,
    LocalOnly = 2,
    ExternalAllowed = 3,
}

/// <summary>Where a provider runs: inside the organisation's infrastructure or at an outside service.</summary>
public enum AiProviderLocation
{
    Local = 1,
    External = 2,
}

/// <summary>
/// One AI task's life. Queued and running are the only states that can still change; completed holds a validated result,
/// unavailable means AI could not be used (switched off, circuit open), failed means the provider or its answer failed,
/// cancelled means a person or a policy change stopped it before a result was kept.
/// </summary>
public enum AiTaskState
{
    Queued = 1,
    Running = 2,
    Completed = 3,
    Unavailable = 4,
    Failed = 5,
    Cancelled = 6,
}

/// <summary>What data a feature puts in front of a model (docs/67 §4.2).</summary>
public enum AiDataClass
{
    /// <summary>Fixed synthetic text only.</summary>
    Synthetic = 1,

    /// <summary>Records of the organisation (its alerts, products, counts): local models, or an outside service after consent (docs/73).</summary>
    Organisation = 2,
}

/// <summary>The organisation's AI settings. A missing row means Disabled.</summary>
public sealed class AiSettings : ITenantOwned
{
    public Guid TenantId { get; init; }
    public AiMode Mode { get; set; } = AiMode.Disabled;

    /// <summary>The adapter the organisation chose (one of the kinds the operator registered); null while disabled.</summary>
    public string? Provider { get; set; }

    /// <summary>Features the Administrator switched on. Nothing else runs, whatever the mode.</summary>
    public List<string> Features { get; set; } = [];

    /// <summary>Per feature, an adapter other than <see cref="Provider"/> (e.g. a local model for organisation data, a service for the rest).</summary>
    public Dictionary<string, string> FeatureProviders { get; set; } = [];

    /// <summary>Features whose data the Administrator agreed to send to an outside service, with the categories shown then.</summary>
    public List<AiConsent> Consents { get; set; } = [];

    /// <summary>Tasks the organisation may ask for per UTC day; null = the operator's limit.</summary>
    public int? TasksPerDay { get; set; }

    /// <summary>Tokens per calendar month (UTC); required before an outside service is used, so the cost has a ceiling.</summary>
    public long? TokensPerMonth { get; set; }

    public int Revision { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
}

/// <summary>
/// One request for help from a model (docs/67 §3). It holds references to the organisation's records, never the records,
/// a prompt or a secret; the context is built from the references, under the requester's current rights, when it runs.
/// The result is the validated structured answer only. Rows are temporary and deleted after the retention period; the
/// audit log keeps who asked for what.
/// </summary>
public sealed class AiTask : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid RequestedBy { get; init; }
    public required string Feature { get; init; }
    public int FeatureVersion { get; init; }

    /// <summary>The references the requester was allowed to read, as JSON (e.g. {"alertId": "…"}).</summary>
    public required string Refs { get; init; }

    /// <summary>The settings revision the task was accepted under; a later change stops a task that has not finished.</summary>
    public int SettingsRevision { get; init; }

    /// <summary>
    /// The product limit of the requester when the answer was made (PSCP-149); null: none. Somebody whose limit is narrower
    /// by now does not get the answer.
    /// </summary>
    public Guid[]? ProductIds { get; set; }

    public required string Provider { get; init; }

    /// <summary>Language of the answer: en or pl.</summary>
    public required string Language { get; init; }

    public AiTaskState State { get; set; } = AiTaskState.Queued;

    /// <summary>Why it ended as it did: timeout, rate_limited, provider_error, invalid_output, access_revoked, policy_changed, … </summary>
    public string? Reason { get; set; }

    public int Attempts { get; set; }
    public int MaxAttempts { get; init; }
    public DateTimeOffset RunAfter { get; set; }
    public string? LeaseOwner { get; set; }
    public DateTimeOffset? LeaseExpiresAt { get; set; }

    /// <summary>The validated answer as JSON; null unless completed.</summary>
    public string? Result { get; set; }

    /// <summary>SHA-256 of the context the answer was made from; a different context later makes the answer out of date.</summary>
    public string? ContextSha256 { get; set; }

    /// <summary>The newest time of the data in the context.</summary>
    public DateTimeOffset? DataAsOf { get; set; }

    public string? Model { get; set; }

    /// <summary>Tokens the provider reported; null when it reported none (unknown, not zero).</summary>
    public int? InputTokens { get; set; }

    public int? OutputTokens { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; init; }
    public string? CorrelationId { get; init; }
}

/// <summary>
/// The Administrator's consent to send one feature's data to an outside service (docs/73 §3). It names the data
/// categories shown when it was given; a new feature version or other categories make it void, so it is asked again.
/// </summary>
public sealed record AiConsent(string Feature, int FeatureVersion, IReadOnlyList<string> Categories, Guid By, DateTimeOffset At);

/// <summary>
/// An outside AI service the organisation brings itself (BYOK, docs/73 §2): its own account, at an address the operator
/// allows. The key is kept encrypted, never shown or returned, and replaced by rotating it.
/// </summary>
public sealed class AiProfile : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }

    /// <summary>Unique in the organisation; adapters of the organisation are chosen as "@name".</summary>
    public required string Name { get; init; }

    public required string Type { get; init; }
    public required string BaseUrl { get; init; }
    public required string Model { get; set; }
    public string? ApiVersion { get; set; }
    public required string KeyProtected { get; set; }
    public DateTimeOffset KeyUpdatedAt { get; set; }
    public int Revision { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid CreatedBy { get; init; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid UpdatedBy { get; set; }
}

/// <summary>What an organisation used per month and adapter: tasks that reached a model and their tokens (docs/73 §4).</summary>
public sealed class AiUsage : ITenantOwned
{
    public Guid TenantId { get; init; }

    /// <summary>First day of the month (UTC).</summary>
    public DateOnly Month { get; init; }

    public required string Provider { get; init; }
    public int Calls { get; set; }
    public long InputTokens { get; set; }
    public long OutputTokens { get; set; }

    /// <summary>Tokens counted from the text length because the adapter reported none (roughly 4 characters a token).</summary>
    public long EstimatedTokens { get; set; }
}
