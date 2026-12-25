// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Text.RegularExpressions;

namespace Aftory.Domain.Advisories;

/// <summary>
/// The version order of Python packages (PSCP-152, docs/68 §3), as the PyPA "Version specifiers" specification (PEP 440)
/// says: epoch, numbers, then .dev, a, b, rc, the release itself, .post, and a local version above the same public one.
/// Checked against the "packaging" library. What does not follow the scheme is not a version here.
/// </summary>
internal sealed partial class PythonVersion : IComparable<PythonVersion>
{
    // Where a part is missing, these say on which side of the present ones it stands.
    private const long First = -1;
    private const long Last = long.MaxValue;

    private readonly long[] _numbers;
    private readonly long[] _suffixes;
    private readonly long _epoch;
    private readonly string[]? _local;

    private PythonVersion(long epoch, long[] numbers, long[] suffixes, string[]? local) => (_epoch, _numbers, _suffixes, _local) = (epoch, numbers, suffixes, local);

    [GeneratedRegex(@"^v?(?:(?<epoch>[0-9]{1,9})!)?(?<release>[0-9]{1,18}(?:\.[0-9]{1,18}){0,15})(?:[-_.]?(?<pre>alpha|beta|preview|pre|rc|a|b|c)(?:[-_.]?(?<pren>[0-9]{1,18}))?)?(?<post>-(?<postn>[0-9]{1,18})|[-_.]?(?:post|rev|r)(?:[-_.]?(?<postn>[0-9]{1,18}))?)?(?<dev>[-_.]?dev(?:[-_.]?(?<devn>[0-9]{1,18}))?)?(?:\+(?<local>[a-z0-9]+(?:[-_.][a-z0-9]+)*))?$", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 200)]
    private static partial Regex Scheme();

    public static PythonVersion? Parse(string text)
    {
        var t = text.Trim().ToLowerInvariant();
        if (t.Length > 100 || Scheme().Match(t) is not { Success: true } m)
        {
            return null;
        }

        var local = m.Groups["local"] is { Success: true } l ? l.Value.Split('.', '-', '_') : null;
        if (local?.Any(p => p.Length > 18 && p.All(char.IsAsciiDigit)) == true)
        {
            return null;
        }

        var pre = m.Groups["pre"].Value switch { "" => First, "a" or "alpha" => 0L, "b" or "beta" => 1, _ => 2 };
        var post = m.Groups["post"].Success;
        var dev = m.Groups["dev"].Success;
        // 1.0.dev1 comes before 1.0a1, and 1.0a1 before 1.0.
        var stage = pre != First ? pre : dev && !post ? First : Last;
        return new(Of("epoch"), [.. m.Groups["release"].Value.Split('.').Select(Long)],
            [stage, pre == First ? 0 : Of("pren"), post ? Of("postn") : First, dev ? Of("devn") : Last], local);

        long Of(string group) => m.Groups[group] is { Success: true } g ? Long(g.Value) : 0;
        static long Long(string s) => long.Parse(s, CultureInfo.InvariantCulture);
    }

    public int CompareTo(PythonVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        var c = _epoch.CompareTo(other._epoch);
        c = c != 0 ? c : PackageVersions.CompareNumbers(_numbers, other._numbers);
        for (var i = 0; c == 0 && i < _suffixes.Length; i++)
        {
            c = _suffixes[i].CompareTo(other._suffixes[i]);
        }

        return Math.Sign(c != 0 ? c : Local(_local, other._local));
    }

    private static int Local(string[]? a, string[]? b)
    {
        if (a is null || b is null)
        {
            return (a is null ? 0 : 1).CompareTo(b is null ? 0 : 1);
        }

        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            var an = long.TryParse(a[i], NumberStyles.None, CultureInfo.InvariantCulture, out var x);
            var bn = long.TryParse(b[i], NumberStyles.None, CultureInfo.InvariantCulture, out var y);
            var c = an && bn ? x.CompareTo(y) : an != bn ? an.CompareTo(bn) : string.CompareOrdinal(a[i], b[i]);
            if (c != 0)
            {
                return c;
            }
        }

        return a.Length.CompareTo(b.Length);
    }
}
