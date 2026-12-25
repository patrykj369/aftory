// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Alerts;
using Aftory.Domain.Identity;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Alerts;

public sealed record TeamInput(string? Name, string? Description, Guid? LeadId, IReadOnlyList<Guid>? MemberIds, IReadOnlyList<Guid>? ProductIds,
    IReadOnlyList<Guid>? Rotation, int? ShiftDays, DateOnly? RotationStart, string? HandoverTime, string? TimeZone);

/// <summary><c>Shifts</c>: who is on call now and next. <c>OpenAlerts</c>: open alerts the team answers for, <c>Unacknowledged</c> of them taken by nobody.</summary>
public sealed record TeamView(Team Team, IReadOnlyList<Shift> Shifts, IReadOnlyList<TeamSubstitute> Substitutes, int OpenAlerts, int Unacknowledged);

public sealed record TeamsView(IReadOnlyList<TeamView> Items, IReadOnlyList<(Guid Id, string Name)> Products, IReadOnlyDictionary<Guid, string> People);

/// <summary>
/// Teams, who is on call and who stands in (PSCP-146, docs/101). The administrator keeps the teams; a stand-in can also be
/// set by the members of the team, because plans change at night.
/// </summary>
public sealed class TeamService(AftoryDbContext db, ITenantScope scope, AuditLog audit, IClock clock)
{
    public const int MaxTeams = 100;
    private const int ShownShifts = 6;

    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("Teams used outside a tenant scope.");

    public async Task<TeamsView> ListAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var teams = await db.Teams.AsNoTracking().OrderBy(t => t.Name).ToListAsync(ct);
        var standIns = (await db.TeamSubstitutes.AsNoTracking().Where(s => s.To > now).OrderBy(s => s.From).ToListAsync(ct)).ToLookup(s => s.TeamId);
        var active = await ActiveAsync(ct);
        var alerts = await db.SecurityAlerts.AsNoTracking().Where(a => a.State != AlertState.Resolved && a.TeamId != null)
            .GroupBy(a => new { a.TeamId, a.State }).Select(g => new { g.Key.TeamId, g.Key.State, Count = g.Count() }).ToListAsync(ct);
        var people = await (from m in db.Memberships.AsNoTracking()
                            join u in db.Users.AsNoTracking() on m.UserId equals u.Id
                            select new { u.Id, Name = u.DisplayName ?? u.Email ?? "—" }).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        var products = await db.Products.AsNoTracking().OrderBy(p => p.Name).Select(p => new { p.Id, p.Name }).ToListAsync(ct);
        return new([.. teams.Select(t => new TeamView(t, OnCall.Shifts(t, [.. standIns[t.Id]], active, now, ShownShifts), [.. standIns[t.Id]],
                alerts.Where(a => a.TeamId == t.Id).Sum(a => a.Count), alerts.Where(a => a.TeamId == t.Id && a.State == AlertState.New).Sum(a => a.Count)))],
            [.. products.Select(p => (p.Id, p.Name))], people);
    }

    public async Task<AlertResult<Team>> CreateAsync(TeamInput input, Guid actor, CancellationToken ct)
    {
        if (await db.Teams.CountAsync(ct) >= MaxTeams)
        {
            return new(AlertOutcome.Invalid, null, "name", $"At most {MaxTeams} teams per organisation.");
        }

        var now = clock.UtcNow;
        var team = new Team
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            Name = "",
            RotationStart = DateOnly.FromDateTime(now.UtcDateTime),
            CreatedAt = now,
            CreatedBy = actor,
            UpdatedAt = now,
            UpdatedBy = actor,
        };
        if (await ApplyAsync(team, input, ct) is { } error)
        {
            return new(AlertOutcome.Invalid, null, error.Field, error.Detail);
        }

        db.Teams.Add(team);
        audit.Add("team.created", Tenant, objectType: "team", objectId: team.Id.ToString(), details: Summary(team));
        await TakeOpenAlertsAsync(team, ct);
        await db.SaveChangesAsync(ct);
        return new(AlertOutcome.Ok, team);
    }

    public async Task<AlertResult<Team>> UpdateAsync(Guid id, TeamInput input, int? expectedRevision, Guid actor, CancellationToken ct)
    {
        var team = await db.Teams.SingleOrDefaultAsync(t => t.Id == id, ct);
        if (team is null)
        {
            return new(AlertOutcome.NotFound, null);
        }

        if (expectedRevision is { } expected && expected != team.Revision)
        {
            return new(AlertOutcome.Conflict, team, null, $"The team changed meanwhile: revision {team.Revision} is current.");
        }

        if (await ApplyAsync(team, input, ct) is { } error)
        {
            return new(AlertOutcome.Invalid, null, error.Field, error.Detail);
        }

        team.Revision++;
        team.UpdatedAt = clock.UtcNow;
        team.UpdatedBy = actor;
        audit.Add("team.changed", Tenant, objectType: "team", objectId: id.ToString(), details: Summary(team));
        await TakeOpenAlertsAsync(team, ct);
        await db.SaveChangesAsync(ct);
        return new(AlertOutcome.Ok, team);
    }

    /// <summary>Removes a team nobody depends on: a rule that tells it would silently tell nobody.</summary>
    public async Task<AlertResult<bool>> RemoveAsync(Guid id, CancellationToken ct)
    {
        var team = await db.Teams.SingleOrDefaultAsync(t => t.Id == id, ct);
        if (team is null)
        {
            return new(AlertOutcome.NotFound, false);
        }

        if ((await db.AlertRules.AsNoTracking().ToListAsync(ct)).FirstOrDefault(r => r.TeamIds.Contains(id) || r.Escalation.Any(s => s.TeamIds.Contains(id))) is { } rule)
        {
            return new(AlertOutcome.Conflict, false, null, $"The alert rule \"{rule.Name}\" tells this team. Change the rule first.");
        }

        if ((await db.AlertFlows.AsNoTracking().ToListAsync(ct)).FirstOrDefault(f => f.TeamIds.Contains(id)
                || f.Actions.Any(a => a.TeamId == id || a.To?.TeamIds.Contains(id) == true)) is { } flow)
        {
            return new(AlertOutcome.Conflict, false, null, $"The flow \"{flow.Name}\" uses this team. Change the flow first.");
        }

        if (await db.SecurityAlerts.AnyAsync(a => a.TeamId == id && a.State != AlertState.Resolved, ct))
        {
            return new(AlertOutcome.Conflict, false, null, "The team answers for open alerts. Hand them over first.");
        }

        db.Teams.Remove(team);
        audit.Add("team.removed", Tenant, objectType: "team", objectId: id.ToString(), details: new { team.Name });
        await db.SaveChangesAsync(ct);
        return new(AlertOutcome.Ok, true);
    }

    public async Task<AlertResult<TeamSubstitute>> AddSubstituteAsync(Guid teamId, Guid? userId, DateTimeOffset? from, DateTimeOffset? to, Guid actor,
        bool administrator, CancellationToken ct)
    {
        var team = await db.Teams.AsNoTracking().SingleOrDefaultAsync(t => t.Id == teamId, ct);
        if (team is null)
        {
            return new(AlertOutcome.NotFound, null);
        }

        if (!administrator && !team.MemberIds.Contains(actor))
        {
            return new(AlertOutcome.Invalid, null, "teamId", "Only an administrator or a member of the team sets who stands in.");
        }

        if (userId is not { } user || !team.MemberIds.Contains(user) || !(await ActiveAsync(ct)).Contains(user))
        {
            return new(AlertOutcome.Invalid, null, "userId", "A member of the team.");
        }

        var now = clock.UtcNow;
        if (from is not { } begin || to is not { } end || end <= begin || end <= now || end - begin > TimeSpan.FromDays(90))
        {
            return new(AlertOutcome.Invalid, null, "to", "From before to, in the future and at most 90 days.");
        }

        if (await db.TeamSubstitutes.CountAsync(s => s.TeamId == teamId && s.To > now, ct) >= 50)
        {
            return new(AlertOutcome.Invalid, null, "from", "At most 50 stand-ins at a time.");
        }

        var substitute = new TeamSubstitute
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            TeamId = teamId,
            UserId = user,
            From = begin.ToUniversalTime(),
            To = end.ToUniversalTime(),
            CreatedAt = now,
            CreatedBy = actor,
        };
        db.TeamSubstitutes.Add(substitute);
        audit.Add("team.substitute_added", Tenant, objectType: "team", objectId: teamId.ToString(), details: new { user, from = substitute.From, to = substitute.To });
        await db.SaveChangesAsync(ct);
        return new(AlertOutcome.Ok, substitute);
    }

    public async Task<AlertResult<bool>> RemoveSubstituteAsync(Guid teamId, Guid id, Guid actor, bool administrator, CancellationToken ct)
    {
        var found = await db.TeamSubstitutes.SingleOrDefaultAsync(s => s.Id == id && s.TeamId == teamId, ct);
        if (found is null)
        {
            return new(AlertOutcome.NotFound, false);
        }

        if (!administrator && !await db.Teams.AnyAsync(t => t.Id == teamId && t.MemberIds.Contains(actor), ct))
        {
            return new(AlertOutcome.Invalid, false, "teamId", "Only an administrator or a member of the team sets who stands in.");
        }

        db.TeamSubstitutes.Remove(found);
        audit.Add("team.substitute_removed", Tenant, objectType: "team", objectId: teamId.ToString(), details: new { user = found.UserId, from = found.From, to = found.To });
        await db.SaveChangesAsync(ct);
        return new(AlertOutcome.Ok, true);
    }

    /// <summary>Open alerts of the team's products that no team answers for become theirs; nobody is told, because nothing about them changed.</summary>
    private async Task TakeOpenAlertsAsync(Team team, CancellationToken ct)
    {
        foreach (var alert in await db.SecurityAlerts.Where(a => a.TeamId == null && a.State != AlertState.Resolved && team.ProductIds.Contains(a.ProductId)).ToListAsync(ct))
        {
            alert.TeamId = team.Id;
        }
    }

    private async Task<(string Field, string Detail)?> ApplyAsync(Team team, TeamInput input, CancellationToken ct)
    {
        var name = input.Name?.Trim() ?? team.Name;
        if (name.Length is 0 or > 100)
        {
            return ("name", "1 to 100 characters.");
        }

        if (await db.Teams.AnyAsync(t => t.Id != team.Id && EF.Functions.ILike(t.Name, SqlPattern.Exactly(name), SqlPattern.Escape), ct))
        {
            return ("name", "Another team has this name.");
        }

        team.Name = name;
        if (input.Description is { } description)
        {
            if (description.Trim().Length > 500)
            {
                return ("description", "At most 500 characters.");
            }

            team.Description = description.Trim().Length == 0 ? null : description.Trim();
        }

        var active = await ActiveAsync(ct);
        if (input.MemberIds is { } members)
        {
            var added = members.Distinct().Where(m => !team.MemberIds.Contains(m)).ToList();
            if (members.Count > 200 || !added.All(active.Contains))
            {
                return ("memberIds", "Members of this organisation.");
            }

            team.MemberIds = [.. members.Distinct()];
        }

        if (team.MemberIds.Length == 0)
        {
            return ("memberIds", "At least one member.");
        }

        // The whole form is sent, so a missing lead means none.
        if (input.LeadId is { } lead && !team.MemberIds.Contains(lead))
        {
            return ("leadId", "A member of the team.");
        }

        team.LeadId = input.LeadId;
        if (input.ProductIds is { } products)
        {
            var ids = products.Distinct().ToArray();
            if (await db.Products.CountAsync(p => ids.Contains(p.Id), ct) != ids.Length)
            {
                return ("productIds", "Products of this organisation.");
            }

            var taken = (await db.Teams.AsNoTracking().Where(t => t.Id != team.Id).ToListAsync(ct)).FirstOrDefault(t => t.ProductIds.Intersect(ids).Any());
            if (taken is not null)
            {
                return ("productIds", $"The team \"{taken.Name}\" already answers for one of these products.");
            }

            team.ProductIds = ids;
        }

        if (input.Rotation is { } rotation)
        {
            team.Rotation = [.. rotation.Distinct()];
        }

        if (team.Rotation.Except(team.MemberIds).Any())
        {
            return ("rotation", "Only members of the team take turns.");
        }

        team.ShiftDays = input.ShiftDays ?? team.ShiftDays;
        if (team.ShiftDays is < 1 or > 28)
        {
            return ("shiftDays", "1 to 28 days.");
        }

        team.RotationStart = input.RotationStart ?? team.RotationStart;
        if (team.RotationStart.Year is < 2000 or > 2100)
        {
            return ("rotationStart", "A day between 2000 and 2100.");
        }

        team.HandoverTime = input.HandoverTime ?? team.HandoverTime;
        if (!AlertPolicy.TryTime(team.HandoverTime, out _))
        {
            return ("handoverTime", "HH:mm, for example 09:00.");
        }

        team.TimeZone = input.TimeZone ?? team.TimeZone;
        return AlertPolicy.Zone(team.TimeZone) is null ? ("timeZone", "An IANA time zone, for example Europe/Warsaw or UTC.") : null;
    }

    private async Task<HashSet<Guid>> ActiveAsync(CancellationToken ct) =>
        (await db.Memberships.AsNoTracking().Where(m => m.Status == MembershipStatus.Active).Select(m => m.UserId).ToListAsync(ct)).ToHashSet();

    private static object Summary(Team t) => new
    {
        t.Name,
        members = t.MemberIds.Length,
        products = t.ProductIds.Length,
        rotation = t.Rotation.Length,
        t.ShiftDays,
        t.HandoverTime,
        t.TimeZone,
        t.Revision,
    };
}
