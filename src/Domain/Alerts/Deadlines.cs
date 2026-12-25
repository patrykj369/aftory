// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.Alerts;

/// <summary>What has to happen with an alert in time (PSCP-148, docs/102 §1).</summary>
public enum DeadlineStep
{
    /// <summary>Somebody says they have seen it.</summary>
    Acknowledge = 1,

    /// <summary>Every matched release has an approved decision.</summary>
    Assess = 2,

    /// <summary>The alert is closed.</summary>
    Close = 3,
}

public enum DeadlineState
{
    OnTime = 1,

    /// <summary>A quarter of the time or less is left.</summary>
    Near = 2,

    Missed = 3,

    /// <summary>The step is done, so its deadline no longer counts.</summary>
    Done = 4,
}

/// <summary>Hours an organisation gives itself for one priority; null: no deadline for that step.</summary>
public sealed record ResponseTarget(AlertPriority Priority, int? AcknowledgeHours, int? AssessHours, int? CloseHours)
{
    public int? Hours(DeadlineStep step) => step switch
    {
        DeadlineStep.Acknowledge => AcknowledgeHours,
        DeadlineStep.Assess => AssessHours,
        _ => CloseHours,
    };
}

/// <summary>The organisation's response times. No row or no target: Aftory measures nothing and says so.</summary>
public sealed class ResponseTargets : ITenantOwned
{
    public Guid TenantId { get; init; }
    public IReadOnlyList<ResponseTarget> Targets { get; set; } = [];
    public int Revision { get; set; } = 1;
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
}

public sealed record AlertDeadline(DeadlineStep Step, DateTimeOffset DueAt, DeadlineState State);

/// <summary>When an alert is due (docs/102 §2). Pure, so that the screen, the sweep and a test say the same.</summary>
public static class Deadlines
{
    /// <summary>The share of the time that is left when a deadline counts as near.</summary>
    private const double NearShare = 0.25;

    /// <summary>The deadlines of an open alert; <paramref name="assessed"/>: every release in its scope has an approved decision.</summary>
    public static IReadOnlyList<AlertDeadline> Of(SecurityAlert alert, IEnumerable<ResponseTarget> targets, bool assessed, DateTimeOffset now)
    {
        if (alert.State == AlertState.Resolved || targets.FirstOrDefault(t => t.Priority == alert.Priority) is not { } target)
        {
            return [];
        }

        var result = new List<AlertDeadline>();
        foreach (var step in Enum.GetValues<DeadlineStep>())
        {
            if (target.Hours(step) is not { } hours)
            {
                continue;
            }

            var time = TimeSpan.FromHours(hours);
            var due = From(alert, step) + time;
            var done = step switch
            {
                DeadlineStep.Acknowledge => alert.State != AlertState.New,
                DeadlineStep.Assess => assessed,
                _ => false,
            };
            result.Add(new(step, due, done ? DeadlineState.Done : due <= now ? DeadlineState.Missed : due - now <= time * NearShare ? DeadlineState.Near : DeadlineState.OnTime));
        }

        return result;
    }

    /// <summary>A handover starts the time to acknowledge again, not the time to assess and close.</summary>
    public static DateTimeOffset From(SecurityAlert alert, DeadlineStep step) => step == DeadlineStep.Acknowledge ? alert.WaitingSince : alert.ClockFrom;
}
