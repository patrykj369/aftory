// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.Integrations;

/// <summary>Where the organisation's Jira runs; it decides how Aftory signs in and which search endpoint exists.</summary>
public enum JiraDeployment
{
    /// <summary>Atlassian Cloud: account e-mail and API token (Basic).</summary>
    Cloud = 1,
    /// <summary>Jira Data Center or Server: personal access token (Bearer), Jira 8.14 or later.</summary>
    DataCenter,
}

/// <summary>
/// The organisation's Jira (FR-066, PSCP-063, docs/61). One per organisation. The token is encrypted with the
/// platform's data-protection keys and never returned. Aftory creates issues only when a person asks for one, and
/// only reads statuses back: a Jira status never changes a task, a campaign, a finding or a security state.
/// </summary>
public sealed class JiraConnection : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public required string BaseUrl { get; set; }
    public JiraDeployment Deployment { get; set; }
    /// <summary>Cloud only: the Atlassian account the API token belongs to.</summary>
    public string? AccountEmail { get; set; }
    public required string TokenProtected { get; set; }
    /// <summary>Last four characters, so people can tell tokens apart without seeing one.</summary>
    public required string TokenHint { get; set; }
    /// <summary>Project new issues go to; linking accepts an issue of any project the token can read.</summary>
    public required string ProjectKey { get; set; }
    public required string IssueType { get; set; }
    public bool Enabled { get; set; } = true;
    public int SyncIntervalMinutes { get; set; } = 30;
    public string? ServerVersion { get; set; }
    /// <summary>Who Jira says the token is, as Jira shows it (display name); for people to check it is the account they meant.</summary>
    public string? AccountName { get; set; }
    public DateTimeOffset? LastCheckedAt { get; set; }
    public DateTimeOffset? LastSyncAt { get; set; }
    public DateTimeOffset? RetryAt { get; set; }
    public int ConsecutiveFailures { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
}

/// <summary>Jira's own three buckets of statuses, whatever the workflow calls them.</summary>
public enum JiraStatusCategory
{
    Unknown = 0,
    ToDo,
    InProgress,
    Done,
}

/// <summary>
/// A campaign task and the Jira issue that tracks the same work. At most one active link per task and per issue.
/// Unlinking keeps the row (with who, when and why); the issue in Jira is never touched by unlinking.
/// </summary>
public sealed class JiraLink : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid ConnectionId { get; init; }
    public Guid CampaignId { get; init; }
    public Guid TaskId { get; init; }
    public required string IssueKey { get; set; }
    public required string IssueId { get; init; }
    /// <summary>True when Aftory created the issue on someone's request; false when an existing issue was linked.</summary>
    public bool CreatedInJira { get; init; }
    public DateTimeOffset LinkedAt { get; init; }
    public Guid? LinkedBy { get; init; }
    public DateTimeOffset? UnlinkedAt { get; set; }
    public Guid? UnlinkedBy { get; set; }
    public string? UnlinkReason { get; set; }

    public string? StatusName { get; set; }
    public JiraStatusCategory StatusCategory { get; set; }
    public string? Resolution { get; set; }
    public DateTimeOffset? IssueUpdatedAt { get; set; }
    public DateTimeOffset? LastSyncAt { get; set; }
    /// <summary>Why the last read of this issue failed (for example not_found), or null.</summary>
    public string? LastError { get; set; }

    public bool Active => UnlinkedAt is null;
}

/// <summary>
/// Append-only record of what Jira said about a linked issue: a row when the status or resolution changed, and one for
/// every failed read. Shows when Jira moved, independent of what happened in Aftory.
/// </summary>
public sealed class JiraIssueObservation : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid LinkId { get; init; }
    public DateTimeOffset ObservedAt { get; init; }
    public string? StatusName { get; init; }
    public JiraStatusCategory StatusCategory { get; init; }
    public string? Resolution { get; init; }
    public DateTimeOffset? IssueUpdatedAt { get; init; }
    public string? Error { get; init; }
}
