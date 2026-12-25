// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;

namespace Aftory.Domain.Advisories;

/// <summary>
/// Version order per ecosystem (PSCP-090, docs/68 §3). Only orders that are written down and tested are used: SemVer 2.0
/// (npm, Go, crates.io, Hex, Pub and OSV "SEMVER" ranges), NuGet (up to four numbers, case-insensitive pre-release
/// labels), Maven and PyPI. Other ecosystems (RubyGems, Packagist) are compared only through the advisory's explicit
/// version list; versions are never compared as text.
/// </summary>
public static class PackageVersions
{
    /// <summary>A version range of a CPE product (NVD), in the order of dotted numbers.</summary>
    public const string CpeRange = "CPE";

    /// <summary>The same, but the source ties it to something the SBOM does not say (a platform, an edition): inside is a candidate.</summary>
    public const string CpeConditionalRange = "CPE_CONDITIONAL";

    /// <summary>The builds in which a vendor fixed a product, one per release line (MSRC); see <see cref="AdvisoryRules.FixedBuilds"/>.</summary>
    public const string FixedBuildsRange = "FIXED_BUILDS";

    /// <summary>The same, tied to a platform the SBOM does not say.</summary>
    public const string FixedBuildsConditionalRange = "FIXED_BUILDS_CONDITIONAL";

    private static readonly HashSet<string> SemVerEcosystems = new(StringComparer.Ordinal) { "npm", "Go", "crates.io", "Hex", "Pub" };

    /// <summary>Whether this ecosystem's own order ("ECOSYSTEM" ranges) is implemented.</summary>
    public static bool Supports(string ecosystem) => ecosystem is "NuGet" or "Maven" or "PyPI" || SemVerEcosystems.Contains(ecosystem);

    /// <summary>
    /// Compares two versions in the order of the range type (SEMVER) or ecosystem (ECOSYSTEM). Null when the order is
    /// not implemented or either version does not parse: the caller must then say "cannot decide", not "not affected".
    /// </summary>
    public static int? Compare(string rangeType, string ecosystem, string a, string b)
    {
        if (rangeType == "SEMVER" || (rangeType == "ECOSYSTEM" && SemVerEcosystems.Contains(ecosystem)))
        {
            return SemVer.TryParse(a, out var x) && SemVer.TryParse(b, out var y) ? x.CompareTo(y) : null;
        }

        if (rangeType == "ECOSYSTEM" && ecosystem == "NuGet")
        {
            return NuGetVersion.TryParse(a, out var x) && NuGetVersion.TryParse(b, out var y) ? x.CompareTo(y) : null;
        }

        if (rangeType == "ECOSYSTEM" && ecosystem == "Maven")
        {
            return MavenVersion.Parse(a) is { } x && MavenVersion.Parse(b) is { } y ? x.CompareTo(y) : null;
        }

        if (rangeType == "ECOSYSTEM" && ecosystem == "PyPI")
        {
            return PythonVersion.Parse(a) is { } x && PythonVersion.Parse(b) is { } y ? x.CompareTo(y) : null;
        }

        if (rangeType is CpeRange or CpeConditionalRange)
        {
            return Numbers(a) is { } x && Numbers(b) is { } y ? CompareNumbers(x, y) : null;
        }

        return null;
    }

    /// <summary>Whether a listed version is the component's version: NuGet compares normalised (1.0 = 1.0.0.0), others exactly.</summary>
    public static bool SameVersion(string ecosystem, string listed, string version)
    {
        if (string.Equals(listed, version, StringComparison.Ordinal))
        {
            return true;
        }

        return ecosystem switch
        {
            "NuGet" => NuGetVersion.TryParse(listed, out var x) && NuGetVersion.TryParse(version, out var y) && x.CompareTo(y) == 0,
            Cpe.Ecosystem => string.Equals(listed, version, StringComparison.OrdinalIgnoreCase)
                || (Numbers(listed) is { } p && Numbers(version) is { } q && CompareNumbers(p, q) == 0),
            "PyPI" or "Maven" => string.Equals(listed, version, StringComparison.OrdinalIgnoreCase) || Compare("ECOSYSTEM", ecosystem, listed, version) == 0,
            _ => SemVerEcosystems.Contains(ecosystem) && SemVer.TryParse(listed, out var s) && SemVer.TryParse(version, out var t) && s.CompareTo(t) == 0,
        };
    }

    /// <summary>Pre-release identifiers compared as SemVer §11 says; NuGet does the same with case ignored.</summary>
    private static int ComparePre(string[] a, string[] b, bool ignoreCase)
    {
        if (a.Length == 0 || b.Length == 0)
        {
            return b.Length.CompareTo(a.Length); // no pre-release ranks above any pre-release
        }

        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            var an = long.TryParse(a[i], NumberStyles.None, CultureInfo.InvariantCulture, out var x);
            var bn = long.TryParse(b[i], NumberStyles.None, CultureInfo.InvariantCulture, out var y);
            var c = (an, bn) switch
            {
                (true, true) => x.CompareTo(y),
                (true, false) => -1,
                (false, true) => 1,
                _ => string.Compare(a[i], b[i], ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal),
            };
            if (c != 0)
            {
                return Math.Sign(c);
            }
        }

        return a.Length.CompareTo(b.Length);
    }

    private static bool Identifiers(string text, out string[] ids)
    {
        ids = text.Length == 0 ? [] : text.Split('.');
        return ids.All(i => i.Length > 0 && i.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'));
    }

    private readonly record struct SemVer(long Major, long Minor, long Patch, string[] Pre) : IComparable<SemVer>
    {
        public static bool TryParse(string text, out SemVer version)
        {
            version = default;
            var t = text.Trim();
            if (t.StartsWith('v') || t.StartsWith('V'))
            {
                t = t[1..];
            }

            var plus = t.IndexOf('+');
            if (plus >= 0)
            {
                t = t[..plus];
            }

            var dash = t.IndexOf('-');
            var core = dash >= 0 ? t[..dash] : t;
            if (!Identifiers(dash >= 0 ? t[(dash + 1)..] : "", out var pre) || (dash >= 0 && pre.Length == 0))
            {
                return false;
            }

            var n = core.Split('.');
            if (n.Length != 3 || !n.All(Number))
            {
                return false;
            }

            version = new SemVer(long.Parse(n[0], CultureInfo.InvariantCulture), long.Parse(n[1], CultureInfo.InvariantCulture),
                long.Parse(n[2], CultureInfo.InvariantCulture), pre);
            return true;
        }

        public int CompareTo(SemVer other)
        {
            var c = Major.CompareTo(other.Major);
            c = c != 0 ? c : Minor.CompareTo(other.Minor);
            c = c != 0 ? c : Patch.CompareTo(other.Patch);
            return c != 0 ? Math.Sign(c) : ComparePre(Pre, other.Pre, ignoreCase: false);
        }
    }

    private readonly record struct NuGetVersion(long A, long B, long C, long D, string[] Pre) : IComparable<NuGetVersion>
    {
        public static bool TryParse(string text, out NuGetVersion version)
        {
            version = default;
            var t = text.Trim();
            var plus = t.IndexOf('+');
            if (plus >= 0)
            {
                t = t[..plus];
            }

            var dash = t.IndexOf('-');
            var core = dash >= 0 ? t[..dash] : t;
            if (!Identifiers(dash >= 0 ? t[(dash + 1)..] : "", out var pre) || (dash >= 0 && pre.Length == 0))
            {
                return false;
            }

            var n = core.Split('.');
            if (n.Length is < 1 or > 4 || !n.All(Number))
            {
                return false;
            }

            long At(int i) => i < n.Length ? long.Parse(n[i], CultureInfo.InvariantCulture) : 0;
            version = new NuGetVersion(At(0), At(1), At(2), At(3), pre);
            return true;
        }

        public int CompareTo(NuGetVersion other)
        {
            var c = A.CompareTo(other.A);
            c = c != 0 ? c : B.CompareTo(other.B);
            c = c != 0 ? c : C.CompareTo(other.C);
            c = c != 0 ? c : D.CompareTo(other.D);
            return c != 0 ? Math.Sign(c) : ComparePre(Pre, other.Pre, ignoreCase: true);
        }
    }

    /// <summary>
    /// A dotted number of one to six parts (<c>10.0.20348.2762</c>), the only version of a CPE product whose order is certain;
    /// null for letters, updates and anything else ("1.1.1k", "11.0.0:preview1").
    /// </summary>
    public static long[]? Numbers(string text)
    {
        var parts = text.Trim().Split('.');
        return parts.Length is >= 1 and <= 6 && parts.All(Number) ? [.. parts.Select(p => long.Parse(p, CultureInfo.InvariantCulture))] : null;
    }

    /// <summary>Part by part; a missing part counts as 0.</summary>
    public static int CompareNumbers(long[] a, long[] b)
    {
        for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            var c = (i < a.Length ? a[i] : 0).CompareTo(i < b.Length ? b[i] : 0);
            if (c != 0)
            {
                return c;
            }
        }

        return 0;
    }

    private static bool Number(string s) => s.Length is > 0 and <= 18 && s.All(char.IsAsciiDigit);
}
