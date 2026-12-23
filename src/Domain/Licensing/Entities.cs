// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Domain.Licensing;

public enum LicenseKeySource
{
    /// <summary>An administrator pasted it.</summary>
    Pasted = 1,
    /// <summary>The daily renewal fetched it.</summary>
    Renewed,
}

/// <summary>
/// A licence key this instance accepted (PSCP-113). Belongs to the instance, not to an organisation. Never changed or
/// deleted; the newest row is the one in force.
/// </summary>
public sealed class StoredLicenseKey
{
    public Guid Id { get; init; }
    public required string Key { get; init; }
    public required string Number { get; init; }
    public DateTimeOffset IssuedAt { get; init; }
    public DateTimeOffset AddedAt { get; init; }
    public Guid? AddedBy { get; init; }
    public LicenseKeySource Source { get; init; }
}

/// <summary>What administrators switched and what the worker keeps track of: one row for the whole instance.</summary>
public sealed class LicenseState
{
    public const short OnlyId = 1;

    public short Id { get; init; } = OnlyId;
    public bool RenewalOn { get; set; } = true;
    /// <summary>When an administrator declared a use the PolyForm licence allows; null when nobody did or it was withdrawn.</summary>
    public DateTimeOffset? NonCommercialAt { get; set; }
    public Guid? NonCommercialBy { get; set; }
    /// <summary>Since when the instance has been over its limit; the 90 days count from here.</summary>
    public DateTimeOffset? OverSince { get; set; }
    public DateTimeOffset? RenewalTriedAt { get; set; }
    /// <summary>What came of it: a <see cref="LicenseRenewalOutcome"/> in snake case.</summary>
    public LicenseRenewalOutcome? RenewalOutcome { get; set; }
}

public enum LicenseRenewalOutcome
{
    /// <summary>A newer key was fetched and is in force.</summary>
    Renewed = 1,
    /// <summary>The service answered that it has nothing newer.</summary>
    UpToDate,
    /// <summary>No answer, or an error instead of one.</summary>
    Unavailable,
    /// <summary>An answer that is not a newer, valid key of this licence. The key in force stays.</summary>
    Refused,
}
