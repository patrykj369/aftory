// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Products;

namespace Aftory.UnitTests;

/// <summary>Lifecycle rules (FR-025/027, T-FLEET-01, docs/42): unknown stays unknown, time decides, version text never does.</summary>
public class LifecycleRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Old = Guid.NewGuid();
    private static readonly Guid Mid = Guid.NewGuid();
    private static readonly Guid New = Guid.NewGuid();
    private static readonly Guid Installation = Guid.NewGuid();

    private static ReleaseLifecyclePolicy Policy(int revision = 1, DateTimeOffset? effective = null, DateTimeOffset? deadline = null,
        IReadOnlyList<Guid>? allowed = null, Guid? recommended = null, params LifecycleExemption[] exceptions) => new()
        {
            Id = Guid.NewGuid(),
            Revision = revision,
            EffectiveFrom = effective ?? Now.AddDays(-30),
            Channels =
            [
                new("stable", true, [new(Old, Now.AddDays(-1)), new(Mid, Now.AddDays(30)), new(New, null)], recommended ?? New, allowed ?? [], deadline),
                new("lts", false, [new(Old, Now.AddDays(365))], Old, [], null),
            ],
            Exceptions = [.. exceptions],
        };

    [Fact]
    public void Without_a_policy_both_axes_are_unknown()
    {
        var v = LifecycleRules.Evaluate(null, null, New, Installation, Now);
        Assert.Equal((SupportState.Unknown, UpdateState.Unknown, (int?)null), (v.Support, v.Update, v.PolicyRevision));
        Assert.Equal([LifecycleReasons.NoPolicy], v.Reasons);
    }

    [Fact]
    public void An_unknown_release_channel_or_listing_is_unknown_never_supported()
    {
        var policy = Policy();
        Assert.Equal([LifecycleReasons.ReleaseUnknown], LifecycleRules.Evaluate(policy, null, null, Installation, Now).Reasons);
        Assert.Equal([LifecycleReasons.ChannelNotInPolicy], LifecycleRules.Evaluate(policy, "beta", New, Installation, Now).Reasons);
        var notListed = LifecycleRules.Evaluate(policy, "lts", New, Installation, Now);
        Assert.Equal((SupportState.Unknown, UpdateState.Unknown), (notListed.Support, notListed.Update));
        Assert.Equal([LifecycleReasons.ReleaseNotInPolicy], notListed.Reasons);
        Assert.Equal(1, notListed.PolicyRevision);

        var noDefault = new ReleaseLifecyclePolicy { Revision = 1, Channels = [new("lts", false, [new(Old, null)], Old, [], null)] };
        Assert.Equal([LifecycleReasons.NoDefaultChannel], LifecycleRules.Evaluate(noDefault, null, Old, Installation, Now).Reasons);
    }

    [Fact]
    public void Support_follows_the_dates_of_the_channel()
    {
        var policy = Policy();
        Assert.Equal(SupportState.Eol, LifecycleRules.Evaluate(policy, null, Old, Installation, Now).Support);
        var soon = LifecycleRules.Evaluate(policy, null, Mid, Installation, Now);
        Assert.Equal(SupportState.Supported, soon.Support);
        Assert.Contains(LifecycleReasons.SupportEndsSoon, soon.Reasons);
        Assert.Equal(SupportState.Eol, LifecycleRules.Evaluate(policy, null, Mid, Installation, Now.AddDays(30)).Support);
        var open = LifecycleRules.Evaluate(policy, null, New, Installation, Now.AddYears(10));
        Assert.Equal(SupportState.Supported, open.Support);
        Assert.Contains(LifecycleReasons.NoSupportEndAnnounced, open.Reasons);
        // The same release has its own dates per channel.
        Assert.Equal(SupportState.Supported, LifecycleRules.Evaluate(policy, "lts", Old, Installation, Now).Support);
    }

    [Fact]
    public void The_update_state_follows_recommended_allowed_and_the_deadline()
    {
        var deadline = Now.AddDays(7);
        var policy = Policy(deadline: deadline, allowed: [Mid, Old]);
        Assert.Equal(UpdateState.Current, LifecycleRules.Evaluate(policy, null, New, Installation, Now).Update);
        Assert.Equal(UpdateState.Allowed, LifecycleRules.Evaluate(policy, null, Mid, Installation, Now).Update);
        // Allowed but out of support is not a place to stay.
        var old = LifecycleRules.Evaluate(policy, null, Old, Installation, Now);
        Assert.Equal((SupportState.Eol, UpdateState.UpdateDue), (old.Support, old.Update));
        Assert.Contains(LifecycleReasons.BeforeDeadline, old.Reasons);
        var late = LifecycleRules.Evaluate(policy, null, Old, Installation, deadline);
        Assert.Equal(UpdateState.Overdue, late.Update);
        Assert.Contains(LifecycleReasons.DeadlinePassed, late.Reasons);
        Assert.Equal(deadline, late.UpdateDeadline);

        var noDeadline = LifecycleRules.Evaluate(Policy(), null, Mid, Installation, Now.AddYears(1));
        Assert.Equal(UpdateState.UpdateDue, noDeadline.Update);
        Assert.Contains(LifecycleReasons.NoDeadline, noDeadline.Reasons);
    }

    [Fact]
    public void Without_a_recommended_release_the_update_state_is_unknown()
    {
        var policy = new ReleaseLifecyclePolicy { Revision = 3, Channels = [new("stable", true, [new(Old, null), new(New, null)], null, [New], null)] };
        Assert.Equal(UpdateState.Allowed, LifecycleRules.Evaluate(policy, null, New, Installation, Now).Update);
        var v = LifecycleRules.Evaluate(policy, null, Old, Installation, Now);
        Assert.Equal((SupportState.Supported, UpdateState.Unknown), (v.Support, v.Update));
        Assert.Contains(LifecycleReasons.NoRecommendedRelease, v.Reasons);
    }

    [Fact]
    public void An_exception_covers_one_installation_and_release_until_its_date_and_never_the_support_state()
    {
        var until = Now.AddDays(10);
        var policy = Policy(deadline: Now.AddDays(-1), exceptions: new LifecycleExemption(Installation, Old, until, "Change freeze"));
        var covered = LifecycleRules.Evaluate(policy, null, Old, Installation, Now);
        Assert.Equal((SupportState.Eol, UpdateState.Excepted, (DateTimeOffset?)until), (covered.Support, covered.Update, covered.ExceptionUntil));
        Assert.Equal(UpdateState.Overdue, LifecycleRules.Evaluate(policy, null, Old, Guid.NewGuid(), Now).Update);
        Assert.Equal(UpdateState.Overdue, LifecycleRules.Evaluate(policy, null, Mid, Installation, Now).Update);
        Assert.Equal(UpdateState.Overdue, LifecycleRules.Evaluate(policy, null, Old, null, Now).Update);
        var expired = LifecycleRules.Evaluate(policy, null, Old, Installation, until);
        Assert.Equal(UpdateState.Overdue, expired.Update);
        Assert.Contains(LifecycleReasons.ExceptionExpired, expired.Reasons);
    }

    [Fact]
    public void The_newest_revision_already_in_effect_applies()
    {
        var r1 = Policy(1, Now.AddDays(-10));
        var r2 = Policy(2, Now.AddDays(-1));
        var r3 = Policy(3, Now.AddDays(5));
        Assert.Null(LifecycleRules.InEffect([r1, r2, r3], Now.AddDays(-11)));
        Assert.Same(r1, LifecycleRules.InEffect([r3, r1, r2], Now.AddDays(-5)));
        Assert.Same(r2, LifecycleRules.InEffect([r3, r1, r2], Now));
        Assert.Same(r3, LifecycleRules.InEffect([r1, r2, r3], Now.AddDays(5)));
        Assert.Equal(2, LifecycleRules.Evaluate(LifecycleRules.InEffect([r1, r2, r3], Now), null, New, Installation, Now).PolicyRevision);
    }

    [Fact]
    public void A_summary_never_hides_a_known_problem_behind_an_unknown()
    {
        Assert.Equal(SupportState.Eol, LifecycleRules.Worse(SupportState.Unknown, SupportState.Eol));
        Assert.Equal(SupportState.Unknown, LifecycleRules.Worse(SupportState.Supported, SupportState.Unknown));
        Assert.Equal(UpdateState.Overdue, LifecycleRules.Worse(UpdateState.Unknown, UpdateState.Overdue));
        Assert.Equal(UpdateState.Unknown, LifecycleRules.Worse(UpdateState.Current, UpdateState.Unknown));
        Assert.Equal(UpdateState.Excepted, LifecycleRules.Worse(UpdateState.Allowed, UpdateState.Excepted));
    }

    [Fact]
    public void The_verdict_carries_no_vulnerability_and_ignores_version_text()
    {
        Assert.DoesNotContain(typeof(LifecycleVerdict).GetProperties(), p => p.Name.Contains("Vulnerab", StringComparison.OrdinalIgnoreCase)
            || p.Name.Contains("Cve", StringComparison.OrdinalIgnoreCase) || p.Name.Contains("Finding", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(typeof(LifecycleRelease).GetProperties(), p => p.Name.Contains("Version", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("stable", true)]
    [InlineData("lts-2026", true)]
    [InlineData("a", true)]
    [InlineData("", false)]
    [InlineData("Stable", false)]
    [InlineData("1lts", false)]
    [InlineData("lts_2", false)]
    [InlineData("abcdefghijklmnopqrstuvwxyz0123456", false)]
    public void Channel_names_are_simple_identifiers(string name, bool ok) => Assert.Equal(ok, LifecycleRules.IsChannelName(name));
}
