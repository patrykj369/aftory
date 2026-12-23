// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Licensing;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Licensing;

public enum LicenseKeyOutcome
{
    Accepted,
    /// <summary>The key is already in force.</summary>
    Unchanged,
    /// <summary>Not a key, changed on the way, or signed by somebody else.</summary>
    Invalid,
    Expired,
    /// <summary>A newer key of the same licence is in force.</summary>
    Older,
    /// <summary>A key of another licence; the administrator has to say that it replaces the current one.</summary>
    OtherLicense,
    /// <summary>This build has no owner key to check with.</summary>
    CannotCheck,
}

/// <summary>The instance's licence as an administrator sees it. The key itself is never handed out again.</summary>
public sealed record LicenseView(LicenseStanding Standing, LicenseTerms? Terms, DateTimeOffset? AddedAt, LicenseKeySource? Source,
    DateTimeOffset? NonCommercialAt, bool RenewalAvailable, bool RenewalOn, DateTimeOffset? RenewalTriedAt, LicenseRenewalOutcome? RenewalOutcome);

/// <summary>
/// The licence of this instance (ADR-034, ADR-035, docs/91): the key in force, the declaration of non-commercial use and
/// whether installations may still be added. All of it is checked here, without a network.
/// </summary>
public sealed class Licenses(AftoryDbContext db, TenantScope scope, AuditLog audit, IClock clock, LicenseTrust trust)
{
    public async Task<LicenseView> ViewAsync(CancellationToken ct)
    {
        var state = await db.LicenseStates.AsNoTracking().SingleAsync(ct);
        var (stored, terms) = await CurrentAsync(ct);
        var standing = LicenseRules.Evaluate(trust.CanCheck, terms, state.NonCommercialAt is not null, await ActiveAsync(ct), state.OverSince, clock.UtcNow);
        return new(standing, terms, terms is null ? null : stored!.AddedAt, terms is null ? null : stored!.Source, state.NonCommercialAt,
            trust.RenewalUrl is not null, state.RenewalOn, state.RenewalTriedAt, state.RenewalOutcome);
    }

    /// <summary>
    /// Whether an active installation may be added. Asked only by the two places that add installations; it reads one row
    /// unless the 90 days are already over, and takes no lock.
    /// </summary>
    public async Task<bool> AllowsAddingAsync(CancellationToken ct)
    {
        var state = await db.LicenseStates.AsNoTracking().SingleAsync(ct);
        var now = clock.UtcNow;
        if (!trust.CanCheck || state.NonCommercialAt is not null || state.OverSince is not { } since || now < since + LicenseRules.Grace)
        {
            return true;
        }

        var (_, terms) = await CurrentAsync(ct);
        return LicenseRules.Evaluate(true, terms, false, await ActiveAsync(ct), since, now).AllowsAdding;
    }

    /// <summary>Takes a pasted key into force. <paramref name="replaceOther"/>: the administrator confirmed another licence.</summary>
    public async Task<(LicenseKeyOutcome Outcome, LicenseTerms? Terms)> AddKeyAsync(string text, bool replaceOther, Guid tenantId, Guid? actor, CancellationToken ct)
    {
        if (!trust.CanCheck)
        {
            return (LicenseKeyOutcome.CannotCheck, null);
        }

        var key = LicenseKey.Tidy(text);
        if (!LicenseKey.TryRead(key, trust.OwnerPublicKeys, out var terms))
        {
            return (LicenseKeyOutcome.Invalid, null);
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var state = await LockStateAsync(ct);
        var (stored, current) = await CurrentAsync(ct);
        if (current is not null && stored!.Key == key)
        {
            return (LicenseKeyOutcome.Unchanged, terms);
        }

        if (terms.IsExpired(clock.UtcNow))
        {
            return (LicenseKeyOutcome.Expired, terms);
        }

        if (current is not null && current.Number == terms.Number && terms.IssuedAt <= current.IssuedAt)
        {
            return (LicenseKeyOutcome.Older, terms);
        }

        if (current is not null && current.Number != terms.Number && !replaceOther)
        {
            return (LicenseKeyOutcome.OtherLicense, terms);
        }

        Store(key, terms, LicenseKeySource.Pasted, actor);
        // A company that uses a licence uses Aftory commercially, and the next key is asked for from now on.
        state.NonCommercialAt = null;
        state.NonCommercialBy = null;
        state.RenewalTriedAt = null;
        state.RenewalOutcome = null;
        audit.Add("license.key_added", tenantId, objectType: "license", objectId: terms.Number, details: Details(terms));
        await db.SaveChangesAsync(ct);
        await TrackAsync(state, ct);
        await tx.CommitAsync(ct);
        return (LicenseKeyOutcome.Accepted, terms);
    }

    public async Task SetRenewalAsync(bool on, Guid tenantId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var state = await LockStateAsync(ct);
        if (state.RenewalOn != on)
        {
            state.RenewalOn = on;
            audit.Add(on ? "license.renewal_on" : "license.renewal_off", tenantId, objectType: "license");
            await db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);
    }

    /// <summary>Declares or withdraws non-commercial use. False: a licence is in force, which says the opposite.</summary>
    public async Task<bool> SetNonCommercialAsync(bool declared, Guid tenantId, Guid? actor, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var state = await LockStateAsync(ct);
        if (state.NonCommercialAt is not null != declared)
        {
            var (_, terms) = await CurrentAsync(ct);
            if (declared && terms is not null && !terms.IsExpired(clock.UtcNow))
            {
                return false;
            }

            state.NonCommercialAt = declared ? clock.UtcNow : null;
            state.NonCommercialBy = declared ? actor : null;
            audit.Add(declared ? "license.noncommercial_declared" : "license.noncommercial_withdrawn", tenantId, objectType: "license");
            await db.SaveChangesAsync(ct);
            await TrackAsync(state, ct);
        }

        await tx.CommitAsync(ct);
        return true;
    }

    /// <summary>Starts or clears the 90 days as the numbers and dates move. The worker does this every hour.</summary>
    public async Task TrackAsync(CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await TrackAsync(await LockStateAsync(ct), ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// The licence number to ask a newer key for, when a day has passed since the last question; null when there is nothing to
    /// ask. The attempt is recorded before anything is sent, so a crash cannot turn one question a day into many.
    /// </summary>
    internal async Task<string?> BeginRenewalAsync(CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var state = await LockStateAsync(ct);
        var now = clock.UtcNow;
        if (!trust.CanCheck || trust.RenewalUrl is null || !state.RenewalOn || state.NonCommercialAt is not null
            || (state.RenewalTriedAt is { } tried && now < tried + TimeSpan.FromDays(1)))
        {
            return null;
        }

        var (_, terms) = await CurrentAsync(ct);
        if (terms is null)
        {
            return null;
        }

        state.RenewalTriedAt = now;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return terms.Number;
    }

    /// <summary>
    /// Records what the service answered. Its answer is untrusted: only a newer key, signed by the owner, not expired and of
    /// the same licence takes effect. <paramref name="answer"/> is null when there is nothing newer.
    /// </summary>
    internal async Task<LicenseRenewalOutcome> EndRenewalAsync(string number, bool answered, string? answer, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var state = await LockStateAsync(ct);
        var (stored, current) = await CurrentAsync(ct);
        LicenseTerms? terms = null;
        var outcome = !answered ? LicenseRenewalOutcome.Unavailable
            : answer is null || answer == stored?.Key ? LicenseRenewalOutcome.UpToDate
            : LicenseKey.TryRead(answer, trust.OwnerPublicKeys, out terms) && terms.Number == number && current?.Number == number
                && terms.IssuedAt > current.IssuedAt && !terms.IsExpired(clock.UtcNow) ? LicenseRenewalOutcome.Renewed
            : LicenseRenewalOutcome.Refused;
        if (outcome == LicenseRenewalOutcome.Renewed)
        {
            Store(answer!, terms!, LicenseKeySource.Renewed, null);
            audit.Add("license.key_renewed", null, objectType: "license", objectId: number, details: Details(terms!));
        }

        state.RenewalOutcome = outcome;
        await db.SaveChangesAsync(ct);
        await TrackAsync(state, ct);
        await tx.CommitAsync(ct);
        return outcome;
    }

    private async Task TrackAsync(LicenseState state, CancellationToken ct)
    {
        var (_, terms) = await CurrentAsync(ct);
        var now = clock.UtcNow;
        var standing = LicenseRules.Evaluate(trust.CanCheck, terms, state.NonCommercialAt is not null, await ActiveAsync(ct), state.OverSince, now);
        if (state.OverSince != standing.OverSince)
        {
            state.OverSince = standing.OverSince;
            await db.SaveChangesAsync(ct);
        }
    }

    private void Store(string key, LicenseTerms terms, LicenseKeySource source, Guid? actor) => db.LicenseKeys.Add(new StoredLicenseKey
    {
        Id = Guid.CreateVersion7(),
        Key = key,
        Number = terms.Number,
        IssuedAt = terms.IssuedAt,
        AddedAt = clock.UtcNow,
        AddedBy = actor,
        Source = source,
    });

    private static object Details(LicenseTerms terms) => new { terms.Company, terms.Installations, terms.ValidUntil };

    /// <summary>
    /// The newest key that still verifies: the text is checked every time, so a row edited in the database counts for nothing.
    /// </summary>
    private async Task<(StoredLicenseKey? Stored, LicenseTerms? Terms)> CurrentAsync(CancellationToken ct)
    {
        var stored = await db.LicenseKeys.AsNoTracking().OrderByDescending(k => k.AddedAt).ThenByDescending(k => k.Id).FirstOrDefaultAsync(ct);
        return LicenseKey.TryRead(stored?.Key, trust.OwnerPublicKeys, out var terms) ? (stored, terms) : (stored, null);
    }

    private async Task<LicenseState> LockStateAsync(CancellationToken ct) =>
        await db.LicenseStates.FromSql($"SELECT * FROM aftory.license_state FOR UPDATE").SingleAsync(ct);

    /// <summary>
    /// Active installations of the whole instance: in production and not decommissioned (docs/91 §3). One number over every
    /// organisation, because the licence covers the instance; no row or name leaves this query.
    /// </summary>
    private async Task<int> ActiveAsync(CancellationToken ct)
    {
        using (scope.CrossTenant())
        {
            return await db.Database.SqlQuery<int>(
                $"SELECT count(*)::int AS \"Value\" FROM aftory.installations WHERE environment = 'production' AND status <> 'decommissioned'").SingleAsync(ct);
        }
    }
}
