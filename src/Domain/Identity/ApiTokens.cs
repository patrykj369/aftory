// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using System.Text;

namespace Aftory.Domain.Identity;

/// <summary>
/// A personal API token (PSCP-087, docs/56): lets a script read what its owner may read in one organisation, without a
/// browser session. Only the SHA-256 of the token is stored; the token is shown once. It reads only: every write stays
/// with a signed-in person. It acts with the owner's current roles, so a role change or a revoked membership applies to
/// the token at once.
/// </summary>
public sealed class ApiToken : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid UserId { get; init; }
    public required string Name { get; init; }
    public required string TokenHash { get; init; }

    /// <summary>The first characters of the token (<c>aft_pat_</c> plus four), so its owner can tell tokens apart.</summary>
    public required string Prefix { get; init; }

    /// <summary>Wire spelling of the scope: "read" for scripts, "assistant" for the questions of an AI assistant (PSCP-168).</summary>
    public required string Scope { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
    public DateTimeOffset? LastUsedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }

    /// <summary>Who revoked it: the owner, an administrator, or null when the membership ended.</summary>
    public Guid? RevokedBy { get; set; }

    /// <summary>owner, administrator or membership_revoked.</summary>
    public string? RevokedReason { get; set; }

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;
}

public static class ApiTokenRules
{
    public const string Marker = "aft_pat_";
    public const string ReadScope = "read";

    /// <summary>
    /// Reaches only the questions an AI assistant may ask (docs/111), and nothing while the organisation keeps assistants
    /// off. A token for scripts does not reach those questions, so each key does one thing.
    /// </summary>
    public const string AssistantScope = "assistant";

    public const int MaxNameLength = 100;

    /// <summary>Active tokens one person may hold in one organisation.</summary>
    public const int MaxActivePerMember = 10;

    /// <summary>A token always expires; these are the lifetimes on offer, in days.</summary>
    public static readonly IReadOnlyList<int> LifetimeDays = [7, 30, 90, 180, 365];

    public const int DefaultLifetimeDays = 90;

    public static readonly IReadOnlyList<string> Scopes = [ReadScope, AssistantScope];

    public static string Create() =>
        Marker + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public static string PrefixOf(string token) => token[..(Marker.Length + 4)];

    /// <summary>A bearer value that is meant to be a personal token (it may still be unknown, expired or revoked).</summary>
    public static bool IsPersonalToken(string? bearer) => bearer?.StartsWith(Marker, StringComparison.Ordinal) == true;

    public static bool LooksValid(string? token) =>
        token is { Length: 51 } && token.StartsWith(Marker, StringComparison.Ordinal)
        && token[Marker.Length..].All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}
