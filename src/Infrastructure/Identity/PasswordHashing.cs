// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace Aftory.Infrastructure.Identity;

/// <summary>
/// Stores passwords as PBKDF2-HMAC-SHA256 with a salt of their own, 600 000 rounds (OWASP Password Storage Cheat Sheet,
/// checked 2026-12), and encrypts the result with the instance's data-protection keys. Those keys are themselves encrypted
/// with a secret outside the database, so a stolen database alone gives nothing to guess against.
/// </summary>
public sealed class PasswordHashing(IDataProtectionProvider protection)
{
    public const int Rounds = 600_000;
    private const string Scheme = "pbkdf2-sha256";
    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    /// <summary>Each hash takes a fraction of a second of one core; more at once than there are cores would starve the application.</summary>
    private static readonly SemaphoreSlim Slots = new(Math.Max(1, Environment.ProcessorCount - 1));

    private readonly IDataProtector _protector = protection.CreateProtector("Aftory.LocalAccount.Password.v1");

    public async Task<string> HashAsync(string password, CancellationToken ct)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = await DeriveAsync(password, salt, Rounds, ct);
        return _protector.Protect(string.Create(CultureInfo.InvariantCulture, $"{Scheme}${Rounds}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}"));
    }

    /// <summary>
    /// Whether the password is the stored one, and whether it should be hashed again with today's cost. Without a stored
    /// hash the same work is done for nothing, so the time taken does not tell which logins exist.
    /// </summary>
    public async Task<(bool Matches, bool Outdated)> VerifyAsync(string? stored, string password, CancellationToken ct)
    {
        if (Read(stored) is not { } known)
        {
            await DeriveAsync(password, new byte[SaltBytes], Rounds, ct);
            return (false, false);
        }

        var hash = await DeriveAsync(password, known.Salt, known.Rounds, ct);
        return (CryptographicOperations.FixedTimeEquals(hash, known.Hash), known.Rounds < Rounds);
    }

    private (int Rounds, byte[] Salt, byte[] Hash)? Read(string? stored)
    {
        if (stored is null)
        {
            return null;
        }

        string text;
        try
        {
            text = _protector.Unprotect(stored);
        }
        catch (CryptographicException)
        {
            // The encryption secret was lost or changed: no password matches any more, a new one has to be set.
            return null;
        }

        var parts = text.Split('$');
        return parts.Length == 4 && parts[0] == Scheme
            ? (int.Parse(parts[1], CultureInfo.InvariantCulture), Convert.FromBase64String(parts[2]), Convert.FromBase64String(parts[3]))
            : null;
    }

    private static async Task<byte[]> DeriveAsync(string password, byte[] salt, int rounds, CancellationToken ct)
    {
        await Slots.WaitAsync(ct);
        try
        {
            return await Task.Run(() => Rfc2898DeriveBytes.Pbkdf2(password, salt, rounds, HashAlgorithmName.SHA256, HashBytes), ct);
        }
        finally
        {
            Slots.Release();
        }
    }
}
