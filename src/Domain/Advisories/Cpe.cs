// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;

namespace Aftory.Domain.Advisories;

/// <summary>
/// A CPE name as NVD, MSRC and SBOMs write it (PSCP-090, docs/68 §3a): 2.3 formatted strings
/// (<c>cpe:2.3:a:microsoft:.net:8.0.10:*:…</c>) and 2.2 URIs (<c>cpe:/a:microsoft:.net:8.0.10</c>). It identifies products
/// that no package registry names: an operating system, a runtime, a database server.
/// </summary>
/// <param name="Part">Application (a), operating system (o) or hardware (h).</param>
/// <param name="Product">Vendor and product in lower case, <c>microsoft:.net</c>: what matching looks up.</param>
/// <param name="Version">The version with its update after a colon (<c>11.0.0:preview1</c>); null when the name gives none.</param>
/// <param name="Qualified">True when the name is limited further (edition, target software or hardware), which an SBOM rarely says.</param>
public sealed record Cpe(string Part, string Product, string? Version, bool Qualified)
{
    /// <summary>The "ecosystem" of products identified by CPE, next to the OSV ecosystems in the package index.</summary>
    public const string Ecosystem = "CPE";

    public static Cpe? Parse(string? text)
    {
        if (text is null || text.Length > 500)
        {
            return null;
        }

        List<string> fields;
        if (text.StartsWith("cpe:2.3:", StringComparison.OrdinalIgnoreCase))
        {
            fields = Split(text[8..]);
        }
        else if (text.StartsWith("cpe:/", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                fields = [.. text[5..].Split(':').Select(Uri.UnescapeDataString)];
            }
            catch (UriFormatException)
            {
                return null;
            }
        }
        else
        {
            return null;
        }

        if (fields.Count is < 3 or > 11 || fields[0] is not ("a" or "o" or "h" or "A" or "O" or "H") || !Named(fields[1]) || !Named(fields[2]))
        {
            return null;
        }

        string? version = fields.Count > 3 && Named(fields[3]) ? fields[3] : null;
        if (version is not null && fields.Count > 4 && Named(fields[4]))
        {
            version = $"{version}:{fields[4]}";
        }

        return new Cpe(fields[0].ToLowerInvariant(), $"{fields[1]}:{fields[2]}".ToLowerInvariant(), version, fields.Skip(5).Any(Named));
    }

    /// <summary><c>vendor:product</c> as the operator lists it, in the form matching compares; null when it is not one.</summary>
    public static string? ProductKey(string text)
    {
        var t = text.Trim().ToLowerInvariant();
        return t.Length is >= 3 and <= 200 && t.Count(c => c == ':') == 1 && !t.StartsWith(':') && !t.EndsWith(':')
            && t.All(c => char.IsAsciiLetterOrDigit(c) || c is ':' or '.' or '-' or '_' or '+' or '!' or '&' or '/' or '@' or '#') ? t : null;
    }

    /// <summary>"*" is any value, "-" is not applicable, empty is not given: none of them names anything.</summary>
    private static bool Named(string value) => value is not ("" or "*" or "-");

    /// <summary>Fields of a 2.3 name: separated by ':' unless escaped; the escapes are removed.</summary>
    private static List<string> Split(string text)
    {
        var fields = new List<string>();
        var field = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                field.Append(text[++i]);
            }
            else if (text[i] == ':')
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            else
            {
                field.Append(text[i]);
            }
        }

        fields.Add(field.ToString());
        return fields;
    }
}
