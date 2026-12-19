// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Domain.Advisories;

/// <summary>
/// CVSS v3.0/v3.1 base score from a vector string, as the FIRST specification computes it (§7.1, with the v3.1 Roundup).
/// Used only to name a severity when the advisory gives none in words; the vector is kept as sent.
/// </summary>
public static class Cvss
{
    public static double? BaseScore(string? vector)
    {
        if (vector is null || !(vector.StartsWith("CVSS:3.1/", StringComparison.Ordinal) || vector.StartsWith("CVSS:3.0/", StringComparison.Ordinal)))
        {
            return null;
        }

        var m = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in vector.Split('/').Skip(1))
        {
            var kv = part.Split(':');
            if (kv.Length != 2 || !m.TryAdd(kv[0], kv[1]))
            {
                return null;
            }
        }

        double? Pick(string key, params (string Value, double Weight)[] options) =>
            m.TryGetValue(key, out var v) && options.FirstOrDefault(o => o.Value == v) is { Value: not null } hit ? hit.Weight : null;

        var changed = m.GetValueOrDefault("S") switch { "C" => true, "U" => false, _ => (bool?)null };
        var av = Pick("AV", ("N", 0.85), ("A", 0.62), ("L", 0.55), ("P", 0.2));
        var ac = Pick("AC", ("L", 0.77), ("H", 0.44));
        var pr = changed == true ? Pick("PR", ("N", 0.85), ("L", 0.68), ("H", 0.5)) : Pick("PR", ("N", 0.85), ("L", 0.62), ("H", 0.27));
        var ui = Pick("UI", ("N", 0.85), ("R", 0.62));
        var c = Pick("C", ("H", 0.56), ("L", 0.22), ("N", 0));
        var i = Pick("I", ("H", 0.56), ("L", 0.22), ("N", 0));
        var a = Pick("A", ("H", 0.56), ("L", 0.22), ("N", 0));
        if (changed is null || av is null || ac is null || pr is null || ui is null || c is null || i is null || a is null)
        {
            return null;
        }

        var iss = 1 - ((1 - c.Value) * (1 - i.Value) * (1 - a.Value));
        var impact = changed.Value ? (7.52 * (iss - 0.029)) - (3.25 * Math.Pow(iss - 0.02, 15)) : 6.42 * iss;
        var exploitability = 8.22 * av.Value * ac.Value * pr.Value * ui.Value;
        if (impact <= 0)
        {
            return 0;
        }

        return changed.Value ? Roundup(Math.Min(1.08 * (impact + exploitability), 10)) : Roundup(Math.Min(impact + exploitability, 10));
    }

    public static AdvisorySeverity SeverityOf(double score) => score switch
    {
        >= 9.0 => AdvisorySeverity.Critical,
        >= 7.0 => AdvisorySeverity.High,
        >= 4.0 => AdvisorySeverity.Medium,
        > 0 => AdvisorySeverity.Low,
        _ => AdvisorySeverity.Unknown,
    };

    /// <summary>CVSS v3.1 Roundup: the smallest number with one decimal that is equal to or higher than the input.</summary>
    private static double Roundup(double value)
    {
        var whole = (long)Math.Round(value * 100000);
        return whole % 10000 == 0 ? whole / 100000.0 : (Math.Floor(whole / 10000.0) + 1) / 10.0;
    }
}
