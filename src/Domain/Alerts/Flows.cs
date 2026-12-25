// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.Alerts;

public enum FlowActionKind
{
    /// <summary>Tells people, in the application and on the channels of the rules that cover the alert.</summary>
    Notify = 1,

    /// <summary>Gives the alert to another team.</summary>
    HandOver = 2,

    /// <summary>Sends the event to one webhook, whatever topics it is subscribed to.</summary>
    Webhook = 3,

    /// <summary>Prepares a draft notice to customers; a person still approves and sends it.</summary>
    ProposeNotice = 4,
}

/// <summary>One thing a flow does. <c>To</c>: whom to notify; <c>TeamId</c>: who takes the alert over; <c>WebhookId</c>: where to send.</summary>
public sealed record FlowAction(FlowActionKind Kind, EscalationStep? To = null, Guid? TeamId = null, Guid? WebhookId = null);

/// <summary>
/// "When this happens to an alert, do that" (PSCP-150, docs/103). The conditions all have to hold; the actions run in order,
/// all of them or, when one fails, none.
/// </summary>
public sealed class AlertFlow : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public required string Name { get; set; }
    public bool Enabled { get; set; } = true;

    /// <summary>Kinds of alert events, any of which starts the flow.</summary>
    public string[] Triggers { get; set; } = [];

    /// <summary>The least urgent priority it covers.</summary>
    public AlertPriority MinPriority { get; set; } = AlertPriority.Normal;

    /// <summary>Only alerts of these products; empty: all.</summary>
    public Guid[] ProductIds { get; set; } = [];

    /// <summary>Only alerts these teams answer for; empty: all, also those nobody answers for.</summary>
    public Guid[] TeamIds { get; set; } = [];

    /// <summary>Only vulnerabilities known to be exploited (CISA KEV).</summary>
    public bool OnlyKev { get; set; }

    public IReadOnlyList<FlowAction> Actions { get; set; } = [];
    public int Revision { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
}

public enum FlowOutcome
{
    Done = 1,

    /// <summary>The action could not make sense any more: the webhook is off, the team has the alert already.</summary>
    Skipped = 2,
}

/// <summary>What came of one action: how many people heard it, or why it was skipped (a code).</summary>
public sealed record FlowResult(FlowActionKind Kind, FlowOutcome Outcome, int People = 0, string? Reason = null);

/// <summary>One run of a flow for one event, kept with the name the flow had then. The event makes it unique: nothing runs twice.</summary>
public sealed class FlowRun : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid FlowId { get; init; }
    public required string FlowName { get; init; }
    public Guid EventId { get; init; }
    public Guid AlertId { get; init; }
    public required string Trigger { get; init; }
    public DateTimeOffset At { get; init; }
    public IReadOnlyList<FlowResult> Results { get; init; } = [];
}

public static class FlowRules
{
    /// <summary>
    /// The events a flow can wait for. A handover is not among them, because a flow can cause one: no flow starts another, so
    /// flows cannot go round in circles.
    /// </summary>
    public static readonly IReadOnlyList<string> Triggers =
        ["raised", "reopened", "priority_raised", "kev_added", "scope_widened", "escalated", "deadline_near", "deadline_missed", "acknowledged", "resolved"];

    public static bool Matches(AlertFlow flow, string kind, AlertPriority priority, bool kev, Guid product, Guid? team) =>
        flow.Triggers.Contains(kind)
        && priority <= flow.MinPriority
        && (!flow.OnlyKev || kev)
        && (flow.ProductIds.Length == 0 || flow.ProductIds.Contains(product))
        && (flow.TeamIds.Length == 0 || (team is { } t && flow.TeamIds.Contains(t)));
}
