// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json.Serialization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Alerts;

namespace Aftory.Api.Endpoints;

/// <summary>
/// Teams and who is on call (PSCP-146, docs/101). Every member sees them, so that everybody knows whom to call; the
/// administrator changes them, and a member of a team may also say who stands in.
/// </summary>
internal static class TeamEndpoints
{
    private static readonly Role[] Administrators = [Role.Administrator];
    private static readonly Role[] Responders = [Role.Administrator, Role.SecurityManager, Role.Operator];

    public sealed record PersonDto(Guid Id, string? Name);

    public sealed record ShiftDto(PersonDto Person, DateTimeOffset From, DateTimeOffset? To, bool Substitute);

    public sealed record SubstituteDto(Guid Id, PersonDto Person, DateTimeOffset From, DateTimeOffset To);

    public sealed record TeamProductDto(Guid Id, string Name);

    public sealed record TeamDto(Guid Id, string Name, string? Description, PersonDto? Lead, IReadOnlyList<PersonDto> Members, IReadOnlyList<TeamProductDto> Products,
        IReadOnlyList<Guid> Rotation, int ShiftDays, DateOnly RotationStart, string HandoverTime, string TimeZone, IReadOnlyList<ShiftDto> Shifts,
        IReadOnlyList<SubstituteDto> Substitutes, int OpenAlerts, int Unacknowledged, int Revision, DateTimeOffset UpdatedAt);

    public sealed record TeamListDto(IReadOnlyList<TeamDto> Items, IReadOnlyList<TeamProductDto> ProductsWithoutTeam, int MaxTeams);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record TeamBody(string? Name, string? Description, Guid? LeadId, Guid[]? MemberIds, Guid[]? ProductIds, Guid[]? Rotation, int? ShiftDays,
        DateOnly? RotationStart, string? HandoverTime, string? TimeZone, int? Revision);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record SubstituteBody(Guid? UserId, DateTimeOffset? From, DateTimeOffset? To);

    public static IEndpointRouteBuilder MapTeamEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/teams", async (MemberContext member, TeamService teams, CancellationToken ct) =>
            {
                var list = ToDto(await teams.ListAsync(ct));
                // A description is free text and may name products outside the member's limit (docs/104 §5).
                return TypedResults.Ok(member.Products is null ? list : list with { Items = [.. list.Items.Select(t => t with { Description = null })] });
            })
            .WithName("ListTeams").WithTags("Teams").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/teams", async (TeamBody body, MemberContext member, TeamService teams, CancellationToken ct) =>
            {
                var result = await teams.CreateAsync(Input(body), member.UserId, ct);
                return result.Outcome == AlertOutcome.Ok
                    ? TypedResults.Created($"/api/v1/teams/{result.Value!.Id}", await OneAsync(teams, result.Value.Id, ct))
                    : Refused(result.Outcome, result.Field, result.Detail);
            })
            .WithName("CreateTeam").WithTags("Teams").RequireTenant(Administrators);

        app.MapPut("/api/v1/teams/{teamId:guid}", async (Guid teamId, TeamBody body, MemberContext member, TeamService teams, CancellationToken ct) =>
            {
                var result = await teams.UpdateAsync(teamId, Input(body), body.Revision, member.UserId, ct);
                return result.Outcome == AlertOutcome.Ok ? TypedResults.Ok(await OneAsync(teams, teamId, ct)) : Refused(result.Outcome, result.Field, result.Detail);
            })
            .WithName("UpdateTeam").WithTags("Teams").RequireTenant(Administrators);

        app.MapDelete("/api/v1/teams/{teamId:guid}", async (Guid teamId, TeamService teams, CancellationToken ct) =>
            {
                var result = await teams.RemoveAsync(teamId, ct);
                return result.Outcome == AlertOutcome.Ok ? TypedResults.NoContent() : Refused(result.Outcome, result.Field, result.Detail);
            })
            .WithName("RemoveTeam").WithTags("Teams").RequireTenant(Administrators);

        app.MapPost("/api/v1/teams/{teamId:guid}/substitutes", async (Guid teamId, SubstituteBody body, MemberContext member, TeamService teams, CancellationToken ct) =>
            {
                var result = await teams.AddSubstituteAsync(teamId, body.UserId, body.From, body.To, member.UserId, member.Roles.HasFlag(Role.Administrator), ct);
                return result.Outcome == AlertOutcome.Ok ? TypedResults.Ok(await OneAsync(teams, teamId, ct)) : Refused(result.Outcome, result.Field, result.Detail);
            })
            .WithName("AddTeamSubstitute").WithTags("Teams").RequireTenant(Responders).WithinProducts();

        app.MapDelete("/api/v1/teams/{teamId:guid}/substitutes/{substituteId:guid}", async (Guid teamId, Guid substituteId, MemberContext member, TeamService teams,
                CancellationToken ct) =>
            {
                var result = await teams.RemoveSubstituteAsync(teamId, substituteId, member.UserId, member.Roles.HasFlag(Role.Administrator), ct);
                return result.Outcome == AlertOutcome.Ok ? TypedResults.NoContent() : Refused(result.Outcome, result.Field, result.Detail);
            })
            .WithName("RemoveTeamSubstitute").WithTags("Teams").RequireTenant(Responders).WithinProducts();

        return app;
    }

    private static IResult Refused(AlertOutcome outcome, string? field, string? detail) => outcome switch
    {
        AlertOutcome.NotFound => Problems.NotFound(),
        AlertOutcome.Invalid => Problems.Validation(field ?? "body", detail ?? "Invalid."),
        _ => Problems.Conflict(detail ?? "Conflict."),
    };

    private static TeamInput Input(TeamBody b) => new(b.Name, b.Description, b.LeadId, b.MemberIds, b.ProductIds, b.Rotation, b.ShiftDays, b.RotationStart,
        b.HandoverTime, b.TimeZone);

    private static async Task<TeamDto> OneAsync(TeamService teams, Guid id, CancellationToken ct) => ToDto(await teams.ListAsync(ct)).Items.Single(t => t.Id == id);

    private static TeamListDto ToDto(TeamsView view)
    {
        PersonDto Person(Guid id) => new(id, view.People.GetValueOrDefault(id));
        var products = view.Products.ToDictionary(p => p.Id, p => p.Name);
        var owned = view.Items.SelectMany(t => t.Team.ProductIds).ToHashSet();
        return new([.. view.Items.Select(v =>
        {
            var t = v.Team;
            return new TeamDto(t.Id, t.Name, t.Description, t.LeadId is { } lead ? Person(lead) : null, [.. t.MemberIds.Select(Person)],
                [.. t.ProductIds.Where(products.ContainsKey).Select(p => new TeamProductDto(p, products[p]))], t.Rotation, t.ShiftDays, t.RotationStart, t.HandoverTime,
                t.TimeZone, [.. v.Shifts.Select(s => new ShiftDto(Person(s.UserId), s.From, s.To == DateTimeOffset.MaxValue ? null : s.To, s.Substitute))],
                [.. v.Substitutes.Select(s => new SubstituteDto(s.Id, Person(s.UserId), s.From, s.To))], v.OpenAlerts, v.Unacknowledged, t.Revision, t.UpdatedAt);
        })], [.. view.Products.Where(p => !owned.Contains(p.Id)).Select(p => new TeamProductDto(p.Id, p.Name))], TeamService.MaxTeams);
    }
}
