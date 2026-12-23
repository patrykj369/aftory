// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using System.Text;
using Aftory.Domain.Identity;

namespace Aftory.Domain.CustomerAccess;

/// <summary>
/// A link that lets one customer read its own view without an account (PSCP-103, docs/84). The customer stays data of the
/// organisation, not an organisation or a user of Aftory. Only the SHA-256 of the code is stored; the code is shown once,
/// to the person who made the link and passes it on. A link names one customer, only reads and always expires.
/// </summary>
public sealed class CustomerAccessLink : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid CustomerId { get; init; }

    /// <summary>Who or what the link is for, in the organisation's own words. The customer never sees it.</summary>
    public required string Label { get; init; }
    public required string CodeHash { get; init; }

    /// <summary>The first characters of the code (<c>aft_cus_</c> plus four), so people can tell links apart.</summary>
    public required string Prefix { get; init; }

    /// <summary>Whether the SBOMs of the versions the customer runs can be downloaded.</summary>
    public bool IncludeSbom { get; init; }

    /// <summary>Whether a VEX document for those versions can be downloaded.</summary>
    public bool IncludeVex { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
    public Guid CreatedBy { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
    public DateTimeOffset? LastUsedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public Guid? RevokedBy { get; set; }

    /// <summary>person, or customer_archived.</summary>
    public string? RevokedReason { get; set; }

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;
}

public static class CustomerAccessRules
{
    public const string Marker = "aft_cus_";
    public const int MaxLabelLength = 100;

    /// <summary>Links of one customer that work at the same time.</summary>
    public const int MaxActivePerCustomer = 10;

    /// <summary>A link always expires; these are the lifetimes on offer, in days.</summary>
    public static readonly IReadOnlyList<int> LifetimeDays = [7, 30, 90, 180, 365];

    public const int DefaultLifetimeDays = 90;

    public static string Create() =>
        Marker + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string Hash(string code) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(code)));

    public static string PrefixOf(string code) => code[..(Marker.Length + 4)];

    public static bool LooksValid(string? code) =>
        code is { Length: 51 } && code.StartsWith(Marker, StringComparison.Ordinal)
        && code[Marker.Length..].All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}

/// <summary>Where one installation stands for a vulnerability the customer was told about. Anything short of evidence is not confirmed.</summary>
public enum CustomerImpact
{
    Affected = 1,
    Fixed,
    NotAffected,
    NotConfirmed,
}
