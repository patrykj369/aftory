// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.Alerts;

/// <summary>
/// A department that answers for products (PSCP-146, docs/101): its members, who leads it, which products are theirs and
/// who is on call. A product has at most one team. The on-call person changes every <see cref="ShiftDays"/> days at
/// <see cref="HandoverTime"/> in <see cref="TimeZone"/>, in the order of <see cref="Rotation"/>.
/// </summary>
public sealed class Team : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public Guid? LeadId { get; set; }
    public Guid[] MemberIds { get; set; } = [];
    public Guid[] ProductIds { get; set; } = [];

    /// <summary>The members who take turns, in order; empty: nobody is on call and the lead gets what is meant for them.</summary>
    public Guid[] Rotation { get; set; } = [];

    public int ShiftDays { get; set; } = 7;

    /// <summary>The day the first person of the rotation starts.</summary>
    public DateOnly RotationStart { get; set; }

    /// <summary>When a shift ends and the next begins ("09:00").</summary>
    public string HandoverTime { get; set; } = "09:00";

    public string TimeZone { get; set; } = "UTC";
    public int Revision { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
}

/// <summary>Somebody stands in for whoever is on call, for a while (a holiday, an illness). The newest one counts.</summary>
public sealed class TeamSubstitute : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid TeamId { get; init; }
    public Guid UserId { get; init; }
    public DateTimeOffset From { get; init; }
    public DateTimeOffset To { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public Guid? CreatedBy { get; init; }
}

/// <summary>Whom of a team a message is for.</summary>
public enum TeamReach
{
    OnCall = 1,
    Lead = 2,
    Everyone = 3,
}

/// <summary>One person's turn. <c>Substitute</c>: they stand in for the person whose turn it would be.</summary>
public sealed record Shift(Guid UserId, DateTimeOffset From, DateTimeOffset To, bool Substitute);

/// <summary>Who is on call when (docs/101 §2). Pure, so that a screen, an alert and a test say the same.</summary>
public static class OnCall
{
    /// <summary>
    /// The turns from <paramref name="now"/> on, the current one first. People who are not in <paramref name="active"/> (they left
    /// the organisation) are skipped: the next one in the rotation takes the turn.
    /// </summary>
    public static IReadOnlyList<Shift> Shifts(Team team, IReadOnlyCollection<TeamSubstitute> substitutes, IReadOnlySet<Guid> active, DateTimeOffset now, int count)
    {
        var people = team.Rotation.Where(active.Contains).ToList();
        var standIns = substitutes.Where(s => active.Contains(s.UserId) && s.To > now && s.From < s.To).OrderByDescending(s => s.CreatedAt).ThenBy(s => s.Id).ToList();
        var zone = AlertPolicy.Zone(team.TimeZone) ?? TimeZoneInfo.Utc;
        var time = AlertPolicy.TryTime(team.HandoverTime, out var t) ? t : new TimeOnly(9, 0);
        var days = Math.Max(1, team.ShiftDays);
        DateTimeOffset Begins(long shift) => At(team.RotationStart.AddDays((int)(shift * days)).ToDateTime(time), zone);

        // The day of the local clock gives the turn within one; the loop settles the hours around a handover.
        long Turn(DateTimeOffset at)
        {
            var turn = (long)Math.Floor((TimeZoneInfo.ConvertTime(at, zone).Date - team.RotationStart.ToDateTime(TimeOnly.MinValue)).TotalDays / days);
            return Begins(turn) > at ? turn - 1 : turn;
        }

        var result = new List<Shift>();
        var lastTurn = 0L;
        // One more than asked for, so that the last one returned has its real end.
        for (var at = now; result.Count <= count && at < DateTimeOffset.MaxValue;)
        {
            var standIn = standIns.FirstOrDefault(s => s.From <= at && s.To > at);
            var turn = people.Count > 0 ? Turn(at) : 0;
            var end = standIns.SelectMany(s => new[] { s.From, s.To }).Append(people.Count > 0 ? Begins(turn + 1) : DateTimeOffset.MaxValue).Where(x => x > at).Min();
            if ((standIn?.UserId ?? (people.Count > 0 ? people[(int)(((turn % people.Count) + people.Count) % people.Count)] : null)) is { } user)
            {
                if (result is [.., var last] && last.To == at && last.UserId == user && last.Substitute == (standIn is not null) && (standIn is not null || lastTurn == turn))
                {
                    result[^1] = last with { To = end };
                }
                else
                {
                    result.Add(new(user, result.Count > 0 ? at : standIn?.From ?? Begins(turn), end, standIn is not null));
                }

                lastTurn = turn;
            }

            at = end;
        }

        return [.. result.Take(count)];
    }

    /// <summary>
    /// The people of a team a message reaches. Nobody on call falls back to the lead, and no lead to every member: a message
    /// meant for a team never goes nowhere while the team has anyone.
    /// </summary>
    public static IReadOnlyList<Guid> People(Team team, TeamReach reach, IReadOnlyCollection<TeamSubstitute> substitutes, IReadOnlySet<Guid> active, DateTimeOffset now)
    {
        if (reach == TeamReach.OnCall && Shifts(team, substitutes, active, now, 1) is [var shift, ..] && shift.From <= now)
        {
            return [shift.UserId];
        }

        if (reach != TeamReach.Everyone && team.LeadId is { } lead && active.Contains(lead))
        {
            return [lead];
        }

        return [.. team.MemberIds.Where(active.Contains)];
    }

    private static DateTimeOffset At(DateTime local, TimeZoneInfo zone)
    {
        // An hour that the clocks skip in spring starts when they have moved on.
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(30);
        }

        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
    }
}
