// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;

namespace Aftory.Domain.Identity;

/// <summary>
/// A sign-in kept by this installation, for companies without an identity provider (PSCP-155, ADR-039). It belongs to one
/// <see cref="User"/> and gives no access by itself: that still comes only from a <see cref="Membership"/>.
/// </summary>
public sealed class LocalAccount
{
    /// <summary>The issuer of users who sign in here; the subject is the user's own id.</summary>
    public const string Issuer = "aftory:local";

    /// <summary>The issuer of users who sign in with the Windows domain (PSCP-156); the subject is the account's objectGUID.</summary>
    public const string DomainIssuer = "aftory:domain";

    /// <summary>From this many wrong passwords in a row, each further one makes the next attempt wait.</summary>
    public const int FailuresBeforeWaiting = 5;

    /// <summary>After this many in a row only a new password from an administrator helps (NIST SP 800-63B-4 §3.2.2).</summary>
    public const int FailuresBeforeDisabled = 100;

    public static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(15);

    public Guid UserId { get; init; }

    /// <summary>What the person types: an e-mail address or a login of the company's own, kept in lower case.</summary>
    public required string Login { get; init; }

    /// <summary>Salted hash, encrypted with a key that is not in the database. Never leaves the identity code.</summary>
    public string? PasswordHash { get; set; }

    /// <summary>The linked domain account as the domain writes it, "FIRMA\jan"; then there is no password here (PSCP-156).</summary>
    public string? DomainAccount { get; set; }

    /// <summary>Goes into the session and changes with the password, so a new password ends every older session.</summary>
    public Guid Stamp { get; set; }

    public int FailedAttempts { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? PasswordChangedAt { get; set; }

    /// <summary>SHA-256 of a one-time link for a new password; the link itself is shown once to whoever asked for it.</summary>
    public string? ResetTokenHash { get; set; }
    public DateTimeOffset? ResetExpiresAt { get; set; }

    public bool IsLocked(DateTimeOffset now) => FailedAttempts >= FailuresBeforeDisabled || LockedUntil > now;

    /// <summary>One minute from the fifth wrong password, then doubling up to a quarter of an hour.</summary>
    public static TimeSpan? WaitAfter(int failures) => failures < FailuresBeforeWaiting
        ? null
        : TimeSpan.FromMinutes(Math.Min(LongestWait.TotalMinutes, Math.Pow(2, Math.Min(failures - FailuresBeforeWaiting, 10))));

    /// <summary>
    /// The login as it is stored and looked up: an e-mail address, or 2 to 64 letters, digits, dots, hyphens and underscores
    /// (PSCP-159). Null when it is neither.
    /// </summary>
    public static string? NormaliseLogin(string? login)
    {
        var value = login?.Trim().ToLowerInvariant();
        return value is { Length: >= 2 and <= 64 } && char.IsAsciiLetterOrDigit(value[0]) && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')
            ? value
            : NormaliseEmail(value);
    }

    /// <summary>An e-mail address in lower case; null when it cannot be one.</summary>
    public static string? NormaliseEmail(string? email)
    {
        var value = email?.Trim().ToLowerInvariant();
        if (value is not { Length: >= 3 and <= 254 } || value.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '<' or '>' or ',' or ';' or '"'))
        {
            return null;
        }

        var at = value.IndexOf('@', StringComparison.Ordinal);
        return at > 0 && at == value.LastIndexOf('@') && at < value.Length - 1 ? value : null;
    }
}

public enum PasswordProblem
{
    TooShort = 1,
    TooLong,
    Guessable,
}

/// <summary>
/// What a password must be (NIST SP 800-63B-4 §3.1.1.2 for a password that is the only factor): long, not one of the
/// obvious ones, and otherwise free. No required digits or symbols and no expiry: both make people choose worse ones.
/// The page sends it in Unicode form NFKC, so one password typed on two systems is the same characters here.
/// </summary>
public static class PasswordRules
{
    public const int MinLength = 15;
    public const int MaxLength = 256;

    /// <summary>Words that open lists of leaked passwords, in the languages the application speaks. Compared without digits and symbols.</summary>
    private static readonly string[] Common =
    [
        "password", "passwort", "haslo", "qwerty", "qwertyuiop", "asdfgh", "asdfghjkl", "zxcvbn", "zxcvbnm", "qazwsx", "qazwsxedc", "zaqwsx",
        "abc", "abcd", "abcdef", "admin", "administrator", "root", "user", "test", "demo", "guest", "login", "welcome", "witaj", "letmein",
        "iloveyou", "kochamcie", "monkey", "dragon", "master", "secret", "tajne", "changeme", "zmienmnie", "default", "polska", "company", "firma",
        "aftory", "security", "bezpieczenstwo", "spring", "summer", "autumn", "winter", "wiosna", "lato", "jesien", "zima",
        "january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december",
        "my", "the", "is", "moje", "jest", "to",
    ];

    /// <summary>The first thing wrong with a password, or null. <paramref name="personal"/>: the login, the name, the organisation.</summary>
    public static PasswordProblem? Check(string? password, params string?[] personal)
    {
        var value = password ?? "";
        // Length counts characters as a person sees them, not UTF-16 units.
        var length = value.EnumerateRunes().Count();
        if (length < MinLength)
        {
            return PasswordProblem.TooShort;
        }

        if (length > MaxLength)
        {
            return PasswordProblem.TooLong;
        }

        return IsGuessable(value, personal) ? PasswordProblem.Guessable : null;
    }

    private static bool IsGuessable(string password, string?[] personal)
    {
        var plain = password.ToLowerInvariant();
        if (plain.Distinct().Count() < 5 || IsRepeated(plain) || IsRun(plain))
        {
            return true;
        }

        // What is left without digits and symbols: "Haslo-2026-Haslo!!" is still two common words.
        var letters = Letters(plain);
        if (letters.Length == 0)
        {
            return true;
        }

        // The login and the name as a whole, and each part of them.
        var words = Common.Concat(personal.SelectMany(p => (p ?? "").Split([' ', '@', '.', '-', '_', '+'], StringSplitOptions.RemoveEmptyEntries).Append(p ?? ""))
            .Select(p => Letters(p.ToLowerInvariant()).ToLowerInvariant()))
            .Where(w => w.Length >= 2).Distinct(StringComparer.Ordinal).ToArray();
        return MadeOf(letters, words, 3);
    }

    /// <summary>The text is one short piece over and over ("abc1abc1abc1abc1").</summary>
    private static bool IsRepeated(string text)
    {
        for (var size = 1; size <= text.Length / 2; size++)
        {
            var unit = text[..size];
            var whole = true;
            for (var i = size; i < text.Length && whole; i++)
            {
                whole = text[i] == unit[i % size];
            }

            if (whole)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Neighbours all the way, up or down ("123456789012345", "abcdefghijklmno").</summary>
    private static bool IsRun(string text)
    {
        const string rows = "abcdefghijklmnopqrstuvwxyz|qwertyuiopasdfghjklzxcvbnm|12345678901234567890";
        var backwards = new string([.. rows.Reverse()]);
        var steps = 0;
        for (var i = 1; i < text.Length; i++)
        {
            var pair = text.Substring(i - 1, 2);
            if (rows.Contains(pair, StringComparison.Ordinal) || backwards.Contains(pair, StringComparison.Ordinal))
            {
                steps++;
            }
        }

        return steps >= (text.Length - 1) * 0.8;
    }

    private static string Letters(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (char.IsLetter(c))
            {
                // The words are written without Polish letters.
                result.Append(c switch { 'ą' => 'a', 'ć' => 'c', 'ę' => 'e', 'ł' => 'l', 'ń' => 'n', 'ó' => 'o', 'ś' => 's', 'ź' or 'ż' => 'z', _ => c });
            }
            else if (c switch { '0' => 'O', '1' => 'L', '3' => 'E', '4' => 'A', '5' => 'S', '7' => 'T', '@' => 'A', '$' => 'S', '!' => 'I', _ => '\0' } is not '\0' and var letter)
            {
                result.Append(letter);
            }
        }

        return result.ToString();
    }

    /// <summary>
    /// Whether the letters are at most <paramref name="limit"/> known words in a row. A capital letter came from a digit or
    /// symbol and may be read as that letter or skipped.
    /// </summary>
    private static bool MadeOf(string letters, string[] words, int limit)
    {
        // reached[i]: the fewest words that cover the first i letters.
        var reached = Enumerable.Repeat(int.MaxValue, letters.Length + 1).ToArray();
        reached[0] = 0;
        for (var i = 0; i < letters.Length; i++)
        {
            if (reached[i] == int.MaxValue)
            {
                continue;
            }

            if (char.IsUpper(letters[i]))
            {
                reached[i + 1] = Math.Min(reached[i + 1], reached[i]);
            }

            foreach (var word in words)
            {
                foreach (var end in Ends(letters, i, word))
                {
                    reached[end] = Math.Min(reached[end], reached[i] + 1);
                }
            }
        }

        return reached[letters.Length] <= limit;
    }

    private static IEnumerable<int> Ends(string letters, int start, string word)
    {
        var at = start;
        foreach (var c in word)
        {
            while (at < letters.Length && char.IsUpper(letters[at]) && char.ToLowerInvariant(letters[at]) != c)
            {
                at++;
            }

            if (at >= letters.Length || char.ToLowerInvariant(letters[at]) != c)
            {
                yield break;
            }

            at++;
        }

        yield return at;
    }
}
