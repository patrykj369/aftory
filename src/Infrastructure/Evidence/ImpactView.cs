// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Text;
using Aftory.Domain.Evidence;
using Aftory.Infrastructure.Persistence.Configurations;

namespace Aftory.Infrastructure.Evidence;

/// <summary>
/// The impact list for one vulnerability (FR-034): installations ordered by how much they need attention, totals per
/// state that add up to the scope, and a CSV export with the same rows as the filtered list.
/// </summary>
public static class ImpactView
{
    /// <summary>Most urgent first; undecided states before decided ones, so missing data never sinks out of sight.</summary>
    public static readonly InstallationState[] Order =
    [
        InstallationState.Affected,
        InstallationState.Conflict,
        InstallationState.Partial,
        InstallationState.Unknown,
        InstallationState.Stale,
        InstallationState.Pending,
        InstallationState.Fixed,
        InstallationState.NotAffected,
        InstallationState.OutOfScope,
    ];

    public static readonly string[] CsvColumns =
    [
        "vulnerability_id", "installation_external_id", "customer", "product", "environment", "state", "reason", "valid_until",
        "nodes_in_scope", "gaps", "topology", "input_observations", "policy_revision", "evaluated_at",
        "library_use", "library_use_reason", "library_watched_days", "library_seen_at",
    ];

    /// <summary>By state, and within a state the installations where the vulnerable library was seen loaded first (docs/108).</summary>
    public static List<InstallationExposure> Sort(IEnumerable<InstallationExposure> rows, IReadOnlyDictionary<Guid, LibraryUseResult>? use = null) =>
        [.. rows.OrderBy(r => Array.IndexOf(Order, r.Result.State))
            .ThenBy(r => use?.GetValueOrDefault(r.Installation.Installation.Id) is { } u ? (int)u.State : int.MaxValue)
            .ThenBy(r => r.Installation.Installation.ExternalId, StringComparer.Ordinal)
            .ThenBy(r => r.Installation.Installation.Id)];

    /// <summary>Count per state for every state of the scope, zeros included, so the numbers visibly add up.</summary>
    public static Dictionary<string, int> Totals(IEnumerable<InstallationExposure> rows)
    {
        var counts = rows.GroupBy(r => r.Result.State).ToDictionary(g => g.Key, g => g.Count());
        return Order.Where(s => s != InstallationState.OutOfScope || counts.ContainsKey(s))
            .ToDictionary(SnakeEnumPublic.ToWire, s => counts.GetValueOrDefault(s));
    }

    public static string Csv(string vulnerabilityId, IEnumerable<InstallationExposure> rows, IReadOnlyDictionary<Guid, LibraryUseResult> use)
    {
        var csv = new StringBuilder();
        csv.Append(string.Join(',', CsvColumns)).Append("\r\n");
        foreach (var r in rows)
        {
            var i = r.Installation;
            var u = use.GetValueOrDefault(i.Installation.Id);
            string[] cells =
            [
                vulnerabilityId, i.Installation.ExternalId, i.CustomerName, i.ProductName, SnakeEnumPublic.ToWire(i.Installation.Environment),
                SnakeEnumPublic.ToWire(r.Result.State), r.Result.Reason, Time(r.Result.ValidUntil),
                r.Nodes.Count(n => n.Verdict.State != OperationalState.OutOfScope).ToString(CultureInfo.InvariantCulture),
                r.Result.Gaps.Count.ToString(CultureInfo.InvariantCulture), SnakeEnumPublic.ToWire(i.Topology.State),
                string.Join(' ', r.Result.Inputs), r.PolicyRevision.ToString(CultureInfo.InvariantCulture), Time(r.EvaluatedAt),
                u is null ? "" : SnakeEnumPublic.ToWire(u.State), u?.Reason ?? "",
                u is null ? "" : ((int)u.WatchedFor.TotalDays).ToString(CultureInfo.InvariantCulture), Time(u?.SeenAt),
            ];
            csv.Append(string.Join(',', cells.Select(Cell))).Append("\r\n");
        }

        return csv.ToString();
    }

    /// <summary>
    /// RFC 4180 quoting, and a leading apostrophe for text a spreadsheet would run as a formula (CSV injection).
    /// Names come from the registry and are user input.
    /// </summary>
    public static string Cell(string value)
    {
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            value = "'" + value;
        }

        return value.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
    }

    private static string Time(DateTimeOffset? t) =>
        t?.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) ?? "";
}
