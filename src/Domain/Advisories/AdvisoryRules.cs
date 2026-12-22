// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Domain.Advisories;

/// <summary>One range event: introduced, fixed, last_affected or limit (OSV), introduced_after (NVD) or affected (MSRC).</summary>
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
/// Products identified by CPE follow the same order with ranges of dotted numbers and the vendor's fixed builds (docs/68 §3a);
/// a range the source ties to a platform is a candidate (platform_condition), because the SBOM does not say the platform.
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
        var builds = ranges.Where(r => r.Type is PackageVersions.FixedBuildsRange or PackageVersions.FixedBuildsConditionalRange && r.Events.Count > 0).ToList();
        if (builds.Count > 0)
        {
            var verdict = FixedBuilds(builds, version);
            if (verdict.State == AdvisoryMatchState.Matched)
            {
                return verdict;
            }

            undecided = verdict.State == AdvisoryMatchState.Candidate ? verdict.Reason : null;
        }

        foreach (var range in ranges)
        {
            if (range.Events.Count == 0)
            {
                undecided ??= "no_range"; // The source names the product and no version of it.
                continue;
            }

            if (range.Type is PackageVersions.FixedBuildsRange or PackageVersions.FixedBuildsConditionalRange)
            {
                continue; // Judged together below: one of them may list the release line the other does not.
            }

            if (range.Type == "GIT")
            {
                // Commits, not versions: the explicit list stands for them. Without a list nothing can be said.
                undecided ??= versions.Count == 0 ? "range_unsupported" : null;
                continue;
            }

            var inside = Contains(range, ecosystem, version);
            if (inside == true && range.Type == PackageVersions.CpeConditionalRange)
            {
                undecided ??= "platform_condition";
                continue;
            }

            if (inside == true)
            {
                return new(AdvisoryMatchState.Matched, "in_range");
            }

            if (inside is null)
            {
                var ordered = range.Type is "SEMVER" or PackageVersions.CpeRange or PackageVersions.CpeConditionalRange || PackageVersions.Supports(ecosystem);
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

    /// <summary>
    /// A vendor that publishes the fixed build of each release line instead of a range (MSRC, docs/68 §3a). A release line is
    /// everything but the last number: 8.0.10 fixes 8.0.x, 10.0.20348.2762 fixes 10.0.20348.x. In a listed line the version is
    /// matched below the lowest fixed build and not affected from the highest one. Above every fixed build of every line it is
    /// not affected either. Any other version belongs to a line the vendor does not mention (often one without support), so
    /// it waits for a person. A build tied to a platform never decides alone. "affected" events name lines the vendor calls affected without a build that fixes them.
    /// </summary>
    public static MatchVerdict FixedBuilds(IReadOnlyList<VersionRange> ranges, string version)
    {
        ArgumentNullException.ThrowIfNull(ranges);
        if (PackageVersions.Numbers(version) is not { } v)
        {
            return new(AdvisoryMatchState.Candidate, "version_unparsed");
        }

        var fixes = new List<(long[] Build, bool Conditional)>();
        foreach (var range in ranges)
        {
            foreach (var e in range.Events.Where(e => e.Kind == "fixed"))
            {
                if (PackageVersions.Numbers(e.Version) is not { Length: >= 2 } build)
                {
                    return new(AdvisoryMatchState.Candidate, "range_unsupported");
                }

                fixes.Add((build, range.Type == PackageVersions.FixedBuildsConditionalRange));
            }
        }

        var line = fixes.Where(f => InLine(v, f.Build[..^1])).ToList();
        if (line.Count > 0)
        {
            var always = line.Where(f => !f.Conditional).ToList();
            return always.Count > 0 && always.All(Below) ? new(AdvisoryMatchState.Matched, "in_range")
                // Fixed for some platforms or editions of this line and not for others: only a person knows which one it is.
                : line.Any(Below) ? new(AdvisoryMatchState.Candidate, "platform_condition")
                : MatchVerdict.None;
        }

        if (ranges.Any(r => r.Events.Any(e => e.Kind == "affected" && PackageVersions.Numbers(e.Version) is { } l && InLine(v, l))))
        {
            return new(AdvisoryMatchState.Candidate, "no_fixed_build");
        }

        return fixes.All(f => PackageVersions.CompareNumbers(v, f.Build) > 0) ? MatchVerdict.None : new(AdvisoryMatchState.Candidate, "line_not_listed");

        bool Below((long[] Build, bool Conditional) f) => PackageVersions.CompareNumbers(v, f.Build) < 0;
    }

    private static bool InLine(long[] version, long[] line) => version.Length >= line.Length && line.Select((n, i) => version[i] == n).All(same => same);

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
                case "introduced_after" when cmp > 0:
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
        "introduced_after" => 3,
        _ => 2,
    };
}
