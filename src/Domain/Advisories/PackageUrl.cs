// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Domain.Advisories;

/// <summary>A component reduced to what advisory matching compares: OSV ecosystem, package name as the ecosystem compares it, version.</summary>
public sealed record PackageCoordinates(string Type, string Ecosystem, string Name, string DisplayName, string? Version);

/// <summary>
/// Package URLs (purl) of SBOM components, mapped to OSV ecosystems (PSCP-090, docs/68 §3). Only the types below are
/// matched; a component of another type, or without a purl, is counted as not monitored and never matched by name
/// alone (a library called "aes" is not the AES algorithm).
/// </summary>
public static class PackageUrl
{
    private static readonly Dictionary<string, string> Ecosystems = new(StringComparer.Ordinal)
    {
        ["nuget"] = "NuGet",
        ["npm"] = "npm",
        ["pypi"] = "PyPI",
        ["maven"] = "Maven",
        ["golang"] = "Go",
        ["cargo"] = "crates.io",
        ["gem"] = "RubyGems",
        ["composer"] = "Packagist",
        ["hex"] = "Hex",
        ["pub"] = "Pub",
    };

    /// <summary>The OSV ecosystems a purl type maps to.</summary>
    public static IReadOnlyCollection<string> KnownEcosystems => Ecosystems.Values;

    /// <summary>The purl's type ("nuget", "deb" …) or null when the text is not a purl.</summary>
    public static string? TypeOf(string? purl)
    {
        if (purl is null || !purl.StartsWith("pkg:", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var rest = purl.AsSpan(4).TrimStart('/');
        var slash = rest.IndexOf('/');
        return slash <= 0 ? null : rest[..slash].ToString().ToLowerInvariant();
    }

    /// <summary>Ecosystem, comparable name and version of a purl; null when it is not a purl of a matched type.</summary>
    public static PackageCoordinates? Parse(string? purl)
    {
        var type = TypeOf(purl);
        if (type is null || !Ecosystems.TryGetValue(type, out var ecosystem))
        {
            return null;
        }

        var body = purl!.AsSpan(4).TrimStart('/')[(type.Length + 1)..].ToString();
        var cut = body.IndexOfAny(['?', '#']);
        if (cut >= 0)
        {
            body = body[..cut];
        }

        string? version = null;
        var at = body.LastIndexOf('@');
        // npm scopes are encoded (%40scope); a literal '@' at the start would be a scope written unencoded.
        if (at > 0)
        {
            version = Unescape(body[(at + 1)..]);
            body = body[..at];
        }

        var parts = body.Trim('/').Split('/').Select(Unescape).ToArray();
        if (parts.Length == 0 || parts.Any(p => p.Length == 0))
        {
            return null;
        }

        var name = parts[^1];
        var space = parts.Length > 1 ? string.Join('/', parts[..^1]) : null;
        var display = type switch
        {
            "maven" => space is null ? name : $"{space}:{name}",
            _ => space is null ? name : $"{space}/{name}",
        };
        if (type == "maven" && space is null)
        {
            return null; // Maven coordinates need a group.
        }

        return new PackageCoordinates(type, ecosystem, NormalizeName(ecosystem, display), display, string.IsNullOrWhiteSpace(version) ? null : version);
    }

    /// <summary>A package name as its ecosystem compares names: NuGet and most registries ignore case, PyPI also treats - _ . alike (PEP 503).</summary>
    public static string NormalizeName(string ecosystem, string name)
    {
        var lower = name.Trim().ToLowerInvariant();
        if (ecosystem != "PyPI")
        {
            return lower;
        }

        var sb = new System.Text.StringBuilder(lower.Length);
        var dash = false;
        foreach (var c in lower)
        {
            if (c is '-' or '_' or '.')
            {
                if (!dash)
                {
                    sb.Append('-');
                }

                dash = true;
            }
            else
            {
                sb.Append(c);
                dash = false;
            }
        }

        return sb.ToString();
    }

    private static string Unescape(string value)
    {
        try
        {
            return Uri.UnescapeDataString(value);
        }
        catch (UriFormatException)
        {
            return value;
        }
    }
}
