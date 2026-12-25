// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Alerts;

namespace Aftory.UnitTests;

/// <summary>Who is on call when (PSCP-146, docs/101 §2).</summary>
public class OnCallTests
{
    private static readonly Guid Ann = Guid.NewGuid();
    private static readonly Guid Bob = Guid.NewGuid();
    private static readonly Guid Cat = Guid.NewGuid();
    private static readonly HashSet<Guid> All = [Ann, Bob, Cat];

    private static Team Team(params Guid[] rotation) => new()
    {
        Name = "PSIRT",
        MemberIds = [Ann, Bob, Cat],
        Rotation = rotation,
        ShiftDays = 7,
        RotationStart = new(2026, 12, 7),
        HandoverTime = "09:00",
        TimeZone = "Europe/Warsaw",
    };

    private static DateTimeOffset Utc(int month, int day, int hour, int minute = 0, int year = 2026) => new(year, month, day, hour, minute, 0, TimeSpan.Zero);

    private static TeamSubstitute For(Guid user, DateTimeOffset from, DateTimeOffset to, int created = 0) =>
        new() { Id = Guid.NewGuid(), UserId = user, From = from, To = to, CreatedAt = Utc(12, 1, created) };

    [Fact]
    public void Turns_change_at_the_handover_hour_of_the_team_and_start_again_after_the_last_person()
    {
        var team = Team(Ann, Bob, Cat);
        Guid At(DateTimeOffset now) => OnCall.Shifts(team, [], All, now, 1)[0].UserId;
        Assert.Equal((Ann, Ann, Bob, Cat, Ann), (At(Utc(12, 7, 8)), At(Utc(12, 14, 7, 59)), At(Utc(12, 14, 8)), At(Utc(12, 25, 12)), At(Utc(12, 28, 8))));
        // Before the rotation starts the order runs backwards, so somebody is always on call.
        Assert.Equal(Cat, At(Utc(12, 7, 7, 59)));

        var next = OnCall.Shifts(team, [], All, Utc(12, 25, 12), 3);
        Assert.Equal([(Cat, Utc(12, 21, 8), Utc(12, 28, 8)), (Ann, Utc(12, 28, 8), Utc(1, 4, 8, 0, 2027)), (Bob, Utc(1, 4, 8, 0, 2027), Utc(1, 11, 8, 0, 2027))],
            next.Select(s => (s.UserId, s.From, s.To)));
    }

    [Fact]
    public void Summer_time_moves_the_handover_with_the_clock_on_the_wall()
        => Assert.Equal((Utc(3, 22, 8, 0, 2027), Utc(3, 29, 7, 0, 2027)), OnCall.Shifts(Team(Ann, Bob, Cat), [], All, Utc(3, 25, 0, 0, 2027), 1) is [var s] ? (s.From, s.To) : default);

    [Fact]
    public void A_stand_in_takes_exactly_the_time_given_and_the_newest_one_counts()
    {
        var team = Team(Ann, Bob, Cat);
        TeamSubstitute[] standIns = [For(Ann, Utc(12, 25, 8), Utc(12, 27, 8)), For(Bob, Utc(12, 26, 8), Utc(12, 26, 20), created: 5)];
        var shifts = OnCall.Shifts(team, standIns, All, Utc(12, 25, 12), 5);
        Assert.Equal([(Ann, true, Utc(12, 26, 8)), (Bob, true, Utc(12, 26, 20)), (Ann, true, Utc(12, 27, 8)), (Cat, false, Utc(12, 28, 8)), (Ann, false, Utc(1, 4, 8, 0, 2027))],
            shifts.Select(s => (s.UserId, s.Substitute, s.To)));
        Assert.Equal(Utc(12, 25, 8), shifts[0].From);
    }

    [Fact]
    public void Somebody_who_left_is_skipped_and_a_message_for_the_team_always_reaches_someone()
    {
        var team = Team(Cat);
        var now = Utc(12, 25, 12);
        Assert.Equal([Cat], OnCall.People(team, TeamReach.OnCall, [], All, now));
        team.LeadId = Bob;
        Assert.Equal([Bob], OnCall.People(team, TeamReach.OnCall, [], new HashSet<Guid> { Ann, Bob }, now));
        Assert.Equal([Ann], OnCall.People(team, TeamReach.OnCall, [], new HashSet<Guid> { Ann }, now));
        Assert.Equal([Bob], OnCall.People(team, TeamReach.Lead, [], All, now));
        Assert.Equal([Ann, Bob, Cat], OnCall.People(team, TeamReach.Everyone, [], All, now));
        Assert.Empty(OnCall.Shifts(Team(), [], All, now, 3));
        Assert.Equal([Ann], OnCall.People(Team(), TeamReach.OnCall, [For(Ann, Utc(12, 25, 8), Utc(12, 27, 8))], All, now));
    }
}
