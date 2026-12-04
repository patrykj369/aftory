// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.Products;

/// <summary>
/// One approved revision of a product's release lifecycle policy (FR-025, docs/05 §8, docs/42). It covers every
/// channel of the product at once, so one If-Match revision guards the whole policy. Rows are never changed or
/// deleted: a change is a new revision, and the revision that applies at a time is the newest one whose
/// <see cref="EffectiveFrom"/> has passed. Saving a revision is its approval (docs/42 "Decyzje").
/// </summary>
public sealed class ReleaseLifecyclePolicy : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid ProductId { get; init; }
    public int Revision { get; init; }
    public DateTimeOffset EffectiveFrom { get; init; }
    public List<LifecycleChannel> Channels { get; init; } = [];
    /// <summary>Dated exceptions ("wyjątki" in docs/05); on the wire <c>exceptions</c>.</summary>
    public List<LifecycleExemption> Exceptions { get; init; } = [];
    public string? Note { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    /// <summary>The Administrator or Security Manager who saved, and so approved, the revision.</summary>
    public Guid? CreatedBy { get; init; }
}

/// <summary>
/// One update channel of a product, for example <c>stable</c> or <c>lts</c>. Releases are named by their registry
/// id, never by version text: a release missing from <see cref="Releases"/> has no known support state.
/// </summary>
public sealed record LifecycleChannel(
    string Name,
    bool IsDefault,
    IReadOnlyList<LifecycleRelease> Releases,
    Guid? RecommendedReleaseId,
    IReadOnlyList<Guid> AllowedReleaseIds,
    DateTimeOffset? UpdateDeadline);

/// <summary>Support of one release in a channel. Without <see cref="SupportUntil"/> no end of support is announced.</summary>
public sealed record LifecycleRelease(Guid ReleaseId, DateTimeOffset? SupportUntil);

/// <summary>A dated exception: this installation may stay on this release until the date. It never changes the support state.</summary>
public sealed record LifecycleExemption(Guid InstallationId, Guid ReleaseId, DateTimeOffset Until, string Reason);

public enum SupportState
{
    Supported = 1,
    /// <summary>Support of the release ended according to the policy. Says nothing about vulnerabilities.</summary>
    Eol,
    Unknown,
}

public enum UpdateState
{
    /// <summary>On the channel's recommended release.</summary>
    Current = 1,
    /// <summary>On a release the channel explicitly allows.</summary>
    Allowed,
    /// <summary>Not allowed, but an active dated exception covers this installation and release.</summary>
    Excepted,
    /// <summary>Should move to the recommended release; the deadline has not passed or there is none.</summary>
    UpdateDue,
    /// <summary>Should have moved by the channel's deadline.</summary>
    Overdue,
    Unknown,
}

/// <summary>Reason codes of a lifecycle verdict, in wire spelling (docs/42).</summary>
public static class LifecycleReasons
{
    public const string NoPolicy = "no_policy";
    public const string NoDefaultChannel = "no_default_channel";
    public const string ChannelNotInPolicy = "channel_not_in_policy";
    public const string ReleaseUnknown = "release_unknown";
    public const string ReleaseNotInPolicy = "release_not_in_policy";
    public const string SupportEnded = "support_ended";
    public const string SupportEndsSoon = "support_ends_within_90_days";
    public const string NoSupportEndAnnounced = "no_support_end_announced";
    public const string RecommendedRelease = "recommended_release";
    public const string AllowedRelease = "allowed_release";
    public const string NoRecommendedRelease = "no_recommended_release";
    public const string ExceptionActive = "exception_active";
    public const string ExceptionExpired = "exception_expired";
    public const string BeforeDeadline = "before_deadline";
    public const string NoDeadline = "no_deadline";
    public const string DeadlinePassed = "deadline_passed";
}

/// <summary>
/// The verdict for one release on one channel at one time, with the policy revision it rests on. It has no
/// vulnerability field on purpose: end of support is a policy fact, not a finding (FR-027, T-FLEET-01).
/// </summary>
public sealed record LifecycleVerdict(
    SupportState Support,
    UpdateState Update,
    IReadOnlyList<string> Reasons,
    int? PolicyRevision,
    string? Channel,
    DateTimeOffset? SupportUntil,
    Guid? RecommendedReleaseId,
    DateTimeOffset? UpdateDeadline,
    DateTimeOffset? ExceptionUntil);

/// <summary>
/// Pure rules of the lifecycle evaluation (FR-025/027). Nothing here reads a version label: releases are compared by
/// registry id only, and every gap (no policy, unknown channel, unknown release) is an explicit unknown.
/// </summary>
public static class LifecycleRules
{
    public static readonly TimeSpan EndingSoon = TimeSpan.FromDays(90);

    /// <summary>The revision that applies at <paramref name="at"/>: the newest one already in effect.</summary>
    public static ReleaseLifecyclePolicy? InEffect(IEnumerable<ReleaseLifecyclePolicy> revisions, DateTimeOffset at) =>
        revisions.Where(p => p.EffectiveFrom <= at).MaxBy(p => p.Revision);

    /// <param name="policy">The revision in effect at <paramref name="at"/>, or null when there is none.</param>
    /// <param name="channel">The installation's channel; null means the policy's default channel.</param>
    /// <param name="releaseId">The release known to run; null when the evidence does not name one.</param>
    /// <param name="installationId">For exceptions; null when evaluating a release on its own.</param>
    /// <param name="at">The time of the verdict: support ends and deadlines pass without anything being written.</param>
    public static LifecycleVerdict Evaluate(ReleaseLifecyclePolicy? policy, string? channel, Guid? releaseId, Guid? installationId, DateTimeOffset at)
    {
        if (policy is null)
        {
            return Unknown([LifecycleReasons.NoPolicy], null, channel);
        }

        var lane = channel is null
            ? policy.Channels.FirstOrDefault(c => c.IsDefault)
            : policy.Channels.FirstOrDefault(c => string.Equals(c.Name, channel, StringComparison.Ordinal));
        if (lane is null)
        {
            return Unknown([channel is null ? LifecycleReasons.NoDefaultChannel : LifecycleReasons.ChannelNotInPolicy], policy.Revision, channel);
        }

        if (releaseId is not { } release)
        {
            return Unknown([LifecycleReasons.ReleaseUnknown], policy.Revision, lane.Name, lane);
        }

        // A release the channel does not list has no support state and no update rule: unknown, never guessed.
        var entry = lane.Releases.FirstOrDefault(r => r.ReleaseId == release);
        if (entry is null)
        {
            return Unknown([LifecycleReasons.ReleaseNotInPolicy], policy.Revision, lane.Name, lane);
        }

        var reasons = new List<string>();
        SupportState support;
        if (entry.SupportUntil is not { } until)
        {
            support = SupportState.Supported;
            reasons.Add(LifecycleReasons.NoSupportEndAnnounced);
        }
        else if (until <= at)
        {
            support = SupportState.Eol;
            reasons.Add(LifecycleReasons.SupportEnded);
        }
        else
        {
            support = SupportState.Supported;
            if (until - at <= EndingSoon)
            {
                reasons.Add(LifecycleReasons.SupportEndsSoon);
            }
        }

        DateTimeOffset? exceptionUntil = null;
        UpdateState update;
        if (lane.RecommendedReleaseId == release)
        {
            update = UpdateState.Current;
            reasons.Add(LifecycleReasons.RecommendedRelease);
        }
        else if (lane.AllowedReleaseIds.Contains(release) && support != SupportState.Eol)
        {
            // An allowed release whose support has ended is no longer a place to stay.
            update = UpdateState.Allowed;
            reasons.Add(LifecycleReasons.AllowedRelease);
        }
        else if (lane.RecommendedReleaseId is null)
        {
            update = UpdateState.Unknown;
            reasons.Add(LifecycleReasons.NoRecommendedRelease);
        }
        else
        {
            var exception = installationId is { } installation
                ? policy.Exceptions.Where(e => e.InstallationId == installation && e.ReleaseId == release).MaxBy(e => e.Until)
                : null;
            if (exception is not null && exception.Until > at)
            {
                update = UpdateState.Excepted;
                exceptionUntil = exception.Until;
                reasons.Add(LifecycleReasons.ExceptionActive);
            }
            else
            {
                if (exception is not null)
                {
                    reasons.Add(LifecycleReasons.ExceptionExpired);
                }

                (update, var why) = lane.UpdateDeadline switch
                {
                    null => (UpdateState.UpdateDue, LifecycleReasons.NoDeadline),
                    { } deadline when deadline <= at => (UpdateState.Overdue, LifecycleReasons.DeadlinePassed),
                    _ => (UpdateState.UpdateDue, LifecycleReasons.BeforeDeadline),
                };
                reasons.Add(why);
            }
        }

        return new(support, update, reasons, policy.Revision, lane.Name, entry.SupportUntil, lane.RecommendedReleaseId, lane.UpdateDeadline, exceptionUntil);
    }

    private static LifecycleVerdict Unknown(List<string> reasons, int? revision, string? channel, LifecycleChannel? lane = null) =>
        new(SupportState.Unknown, UpdateState.Unknown, reasons, revision, channel, null, lane?.RecommendedReleaseId, lane?.UpdateDeadline, null);

    /// <summary>The worse of two states for a summary: a known problem is never hidden behind an unknown elsewhere.</summary>
    public static SupportState Worse(SupportState a, SupportState b) => Rank(a) >= Rank(b) ? a : b;

    public static UpdateState Worse(UpdateState a, UpdateState b) => Rank(a) >= Rank(b) ? a : b;

    private static int Rank(SupportState s) => s switch
    {
        SupportState.Eol => 3,
        SupportState.Unknown => 2,
        _ => 1,
    };

    private static int Rank(UpdateState s) => s switch
    {
        UpdateState.Overdue => 6,
        UpdateState.UpdateDue => 5,
        UpdateState.Unknown => 4,
        UpdateState.Excepted => 3,
        UpdateState.Allowed => 2,
        _ => 1,
    };

    /// <summary>Channel names: lower case letters, digits and -, 1–32 characters, starting with a letter.</summary>
    public static bool IsChannelName(string? name) =>
        name is { Length: >= 1 and <= 32 } && char.IsAsciiLetterLower(name[0])
        && name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-');
}
