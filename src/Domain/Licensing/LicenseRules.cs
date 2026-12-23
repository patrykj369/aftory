// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Domain.Licensing;

public enum LicenseStatus
{
    /// <summary>This build carries no owner key, so no licence could be checked: nothing is limited.</summary>
    NotChecked = 1,
    /// <summary>An administrator declared a use the PolyForm licence allows; it has no limit.</summary>
    NonCommercial,
    WithinLimit,
    /// <summary>Over the limit, inside the 90 days: warnings only.</summary>
    OverLimit,
    /// <summary>Over the limit for longer than 90 days: no further installations. Everything else keeps working.</summary>
    Blocked,
}

/// <summary>
/// Where the instance stands. <see cref="Limit"/> is null when nothing limits it; <see cref="BlocksAt"/> says when adding
/// installations stops and is set only while the instance is over the limit.
/// </summary>
public sealed record LicenseStanding(LicenseStatus Status, int? Limit, int Active, bool Expired, DateTimeOffset? OverSince, DateTimeOffset? BlocksAt)
{
    public bool AllowsAdding => Status != LicenseStatus.Blocked;
}

/// <summary>
/// The limit and the 90 days of ADR-034 (docs/91 §3). The only consequence is that further installations cannot be added:
/// reading, evidence, assessments, alerts, exports, backups and security fixes never ask these rules.
/// </summary>
public static class LicenseRules
{
    /// <summary>Active installations a company may have without a key (the Community terms, docs/79 §3a).</summary>
    public const int CommunityInstallations = 10;

    public static readonly TimeSpan Grace = TimeSpan.FromDays(90);

    /// <summary>
    /// Where the instance stands. After the last day of a key the Community limit applies again, so a company with ten
    /// installations or fewer notices nothing. <paramref name="overSince"/> is what the instance recorded; when it is over
    /// the limit and nothing is recorded yet, the 90 days start now.
    /// </summary>
    public static LicenseStanding Evaluate(bool canCheck, LicenseTerms? key, bool nonCommercial, int active, DateTimeOffset? overSince, DateTimeOffset now)
    {
        var expired = key?.IsExpired(now) ?? false;
        if (!canCheck)
        {
            return new(LicenseStatus.NotChecked, null, active, expired, null, null);
        }

        if (nonCommercial)
        {
            return new(LicenseStatus.NonCommercial, null, active, expired, null, null);
        }

        // A licence never covers less than the free terms do.
        var limit = key is null || expired ? CommunityInstallations : Math.Max(key.Installations, CommunityInstallations);
        if (active <= limit)
        {
            return new(LicenseStatus.WithinLimit, limit, active, expired, null, null);
        }

        var since = overSince ?? now;
        var blocksAt = since + Grace;
        return new(now >= blocksAt ? LicenseStatus.Blocked : LicenseStatus.OverLimit, limit, active, expired, since, blocksAt);
    }
}
