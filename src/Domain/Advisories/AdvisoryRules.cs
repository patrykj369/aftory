// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Domain.Advisories;

/// <summary>One OSV range event: introduced, fixed, last_affected or limit.</summary>
public sealed record RangeEvent(string Kind, string Version);

/// <summary>One OSV range: SEMVER, ECOSYSTEM or GIT, with its events as listed.</summary>
public sealed record VersionRange(string Type, IReadOnlyList<RangeEvent> Events);

/// <summary>What the rules say about one component version and one affected package: matched, candidate for review, or no match.</summary>
public sealed record MatchVerdict(AdvisoryMatchState? State, string Reason)
{
    public static readonly MatchVerdict None = new(null, "not_affected");
}

/// <summary>
/// The local, deterministic match of a component version against an affected package of an advisory (PSCP-090,
/// docs/68 §3, FR-081). The order of checks is fixed:
/// <list type="number">
/// <item>no version in the SBOM: candidate (version_missing), because missing data is not absence of impact;</item>
/// <item>the version is in the advisory's explicit list: matched (version_listed);</item>
/// <item>a SEMVER/ECOSYSTEM range whose order is implemented contains it: matched (in_range), per the OSV evaluation rules;</item>
/// <item>a range that cannot be evaluated (order not implemented, version does not parse) and is open upwards, or that
/// is closed but the advisory lists no versions: candidate (range_unsupported / version_unparsed);</item>
/// <item>no ranges and no versions at all: candidate (no_range);</item>
/// <item>otherwise no match.</item>
/// </list>
/// The verdict never says "not affected" about the product: it only says whether this advisory names this version.
/// </summary>
public static class AdvisoryRules
{
    public static MatchVerdict Evaluate(string ecosystem, IReadOnlyList<VersionRange> ranges, IReadOnlyList<string> versions, string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return new(AdvisoryMatchState.Candidate, "version_missing");
        }

        if (versions.Any(v => PackageVersions.SameVersion(ecosystem, v, version)))
        {
            return new(AdvisoryMatchState.Matched, "version_listed");
        }

        if (ranges.Count == 0)
        {
            return versions.Count == 0 ? new(AdvisoryMatchState.Candidate, "no_range") : MatchVerdict.None;
        }

        string? undecided = null;
        foreach (var range in ranges)
        {
            if (range.Type == "GIT")
            {
                // Commits, not versions: the explicit list stands for them. Without a list nothing can be said.
                undecided ??= versions.Count == 0 ? "range_unsupported" : null;
                continue;
            }

            var inside = Contains(range, ecosystem, version);
            if (inside == true)
            {
                return new(AdvisoryMatchState.Matched, "in_range");
            }

            if (inside is null)
            {
                var ordered = range.Type == "SEMVER" || PackageVersions.Supports(ecosystem);
                if (ordered)
                {
                    // The order is known, so the component's version or one of the range's versions does not parse.
                    undecided ??= PackageVersions.Compare(range.Type, ecosystem, version, version) is null ? "version_unparsed" : "range_unsupported";
                    continue;
                }

                // A closed range of an ecosystem whose order is not implemented is enumerated in the version list (OSV
                // lists every affected version it knows); only an open range can include releases after that list.
                var open = !range.Events.Any(e => e.Kind is "fixed" or "last_affected" or "limit");
                if (open || versions.Count == 0)
                {
                    undecided ??= "range_unsupported";
                }
            }
        }

        return undecided is null ? MatchVerdict.None : new(AdvisoryMatchState.Candidate, undecided);
    }

    /// <summary>OSV evaluation of one range: true inside, false outside, null when an order is missing.</summary>
    public static bool? Contains(VersionRange range, string ecosystem, string version)
    {
        if (PackageVersions.Compare(range.Type, ecosystem, version, version) is null)
        {
            return null;
        }

        var events = new List<RangeEvent>(range.Events.Count);
        foreach (var e in range.Events)
        {
            if (e.Kind == "introduced" && e.Version == "0")
            {
                events.Add(e);
                continue;
            }

            if (PackageVersions.Compare(range.Type, ecosystem, e.Version, e.Version) is null)
            {
                return null;
            }

            events.Add(e);
        }

        // Sorted by version, "0" first; on a tie introduced comes before fixed so an empty [x, x) stays empty.
        events.Sort((a, b) =>
        {
            if (a.Version == "0" && a.Kind == "introduced")
            {
                return b.Version == "0" && b.Kind == "introduced" ? 0 : -1;
            }

            if (b.Version == "0" && b.Kind == "introduced")
            {
                return 1;
            }

            var c = PackageVersions.Compare(range.Type, ecosystem, a.Version, b.Version)!.Value;
            return c != 0 ? c : Rank(a.Kind).CompareTo(Rank(b.Kind));
        });

        var affected = false;
        foreach (var e in events)
        {
            var cmp = e.Version == "0" && e.Kind == "introduced" ? 1 : PackageVersions.Compare(range.Type, ecosystem, version, e.Version)!.Value;
            switch (e.Kind)
            {
                case "introduced" when cmp >= 0:
                    affected = true;
                    break;
                case "fixed" or "limit" when cmp >= 0:
                    affected = false;
                    break;
                case "last_affected" when cmp > 0:
                    affected = false;
                    break;
            }
        }

        return affected;
    }

    private static int Rank(string kind) => kind switch
    {
        "introduced" => 0,
        "last_affected" => 1,
        _ => 2,
    };
}
