// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Aftory.Domain.Licensing;

/// <summary>What the owner of Aftory signed for one company (ADR-034, docs/91 §2).</summary>
/// <param name="Number">Random, so nobody can guess another company's number. The only thing the daily renewal sends.</param>
/// <param name="Company">The company the licence was issued to, as it reads on the agreement.</param>
/// <param name="Installations">How many active installations the licence covers.</param>
/// <param name="ValidUntil">The last day of the paid period, counted in UTC.</param>
/// <param name="IssuedAt">Orders the keys of one licence: the later one replaces the earlier one, never the other way round.</param>
public sealed record LicenseTerms(
    [property: JsonRequired] string Number,
    [property: JsonRequired] string Company,
    [property: JsonRequired] int Installations,
    [property: JsonRequired] DateOnly ValidUntil,
    [property: JsonRequired] DateTimeOffset IssuedAt)
{
    /// <summary>The first moment the licence no longer covers.</summary>
    [JsonIgnore]
    public DateTimeOffset EndsAt => new(ValidUntil.AddDays(1), TimeOnly.MinValue, TimeSpan.Zero);

    public bool IsExpired(DateTimeOffset now) => now >= EndsAt;
}

/// <summary>
/// The licence key as text: <c>aftory-license-v1.{terms}.{signature}</c>, both parts base64url. The signature (ECDSA P-256,
/// SHA-256) covers the text before the last dot, so neither the terms nor the format can be swapped. Checking needs only the
/// owner's public key and no network. This class is the whole format: the owner's tool signs with it, Aftory checks with it.
/// </summary>
public static partial class LicenseKey
{
    public const string Prefix = "aftory-license-v1";
    public const int MaxLength = 4096;
    public const int MaxInstallations = 1_000_000;

    /// <summary>Crockford's alphabet without I, L, O and U: read over the phone without mistakes.</summary>
    private const string NumberAlphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    [GeneratedRegex("^AFT(-[0-9A-HJKMNP-TV-Z]{4}){4}$")]
    private static partial Regex NumberShape();

    public static bool IsNumber(string? number) => number is not null && NumberShape().IsMatch(number);

    /// <summary>A new licence number with 80 random bits.</summary>
    public static string NewNumber()
    {
        var chars = RandomNumberGenerator.GetString(NumberAlphabet, 16);
        return $"AFT-{chars[..4]}-{chars[4..8]}-{chars[8..12]}-{chars[12..]}";
    }

    public static string Sign(LicenseTerms terms, ECDsa privateKey)
    {
        ArgumentNullException.ThrowIfNull(terms);
        ArgumentNullException.ThrowIfNull(privateKey);
        if (Problem(terms) is { } problem)
        {
            throw new ArgumentException(problem, nameof(terms));
        }

        var signed = $"{Prefix}.{Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(terms, JsonSerializerOptions.Web))}";
        var signature = privateKey.SignData(Encoding.ASCII.GetBytes(signed), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return $"{signed}.{Base64Url.EncodeToString(signature)}";
    }

    /// <summary>
    /// The terms of a key signed with one of the owner's keys; false for everything else, without saying what is wrong with it.
    /// Nothing in the text is read before the signature is known to be good. Expiry is not checked here.
    /// </summary>
    public static bool TryRead(string? text, IReadOnlyCollection<string> ownerPublicKeys, [NotNullWhen(true)] out LicenseTerms? terms)
    {
        ArgumentNullException.ThrowIfNull(ownerPublicKeys);
        terms = null;
        if (text is null || text.Length > MaxLength || text.Any(c => c is <= ' ' or > '~'))
        {
            return false;
        }

        var parts = text.Split('.');
        if (parts.Length != 3 || parts[0] != Prefix || !TryDecode(parts[1], out var payload) || !TryDecode(parts[2], out var signature))
        {
            return false;
        }

        var signed = Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}");
        if (!ownerPublicKeys.Any(pem => Verify(pem, signed, signature)))
        {
            return false;
        }

        try
        {
            terms = JsonSerializer.Deserialize<LicenseTerms>(payload, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return false;
        }

        if (terms is null || Problem(terms) is not null)
        {
            terms = null;
            return false;
        }

        return true;
    }

    /// <summary>A key copied from an e-mail comes with line breaks and spaces; the format itself has none.</summary>
    public static string Tidy(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    /// <summary>What keeps these terms from being a licence; null when nothing does.</summary>
    public static string? Problem(LicenseTerms terms)
    {
        ArgumentNullException.ThrowIfNull(terms);
        return !IsNumber(terms.Number) ? "The licence number must look like AFT-XXXX-XXXX-XXXX-XXXX."
            : terms.Company is not { Length: > 0 and <= 200 } || terms.Company.Trim() != terms.Company || terms.Company.Any(char.IsControl)
                ? "The company name must have 1–200 characters and no spaces around it."
            : terms.Installations is < 1 or > MaxInstallations ? $"The number of installations must be between 1 and {MaxInstallations}."
            : terms.ValidUntil == DateOnly.MaxValue ? "The last day is out of range."
            : null;
    }

    private static bool Verify(string publicPem, byte[] signed, byte[] signature)
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(publicPem);
        return key.VerifyData(signed, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }

    private static bool TryDecode(string text, out byte[] bytes)
    {
        bytes = [];
        if (text.Length == 0 || !Base64Url.IsValid(text))
        {
            return false;
        }

        bytes = Base64Url.DecodeFromChars(text);
        return true;
    }
}
