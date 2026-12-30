// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Domain.CustomerScans;

/// <summary>
/// What one installation says about one row. <c>Versions</c> are the releases the verdict is about: the affected ones when it
/// is affected, otherwise all. <c>Confirmed</c>: it rests on current, verified measurements; otherwise on the version on
/// record. <c>Reason</c> says why it is still being checked (<see cref="ScanCheckReasons"/>).
/// </summary>
public sealed record SiteVerdict(Guid InstallationId, string InstallationExternalId, Guid ProductId, ScanAnswerKind Kind, IReadOnlyList<Guid> Versions, bool Confirmed,
    string? Reason);

/// <summary>
/// The answer to one row. <c>Sites</c> are the installations it is about, so for an affected row only the affected ones;
/// <c>Partial</c>: other installations have another answer; <c>OthersOpen</c>: some of them are still being checked.
/// </summary>
public sealed record ScanAnswer(ScanAnswerKind Kind, string? Reason, bool Confirmed, IReadOnlyList<SiteVerdict> Sites, bool Partial, bool OthersOpen);

/// <summary>A release a product could move to: when it came out and the affected rows it settles.</summary>
public sealed record UpdateCandidate(Guid ReleaseId, DateTimeOffset At, IReadOnlySet<int> Closes);

/// <summary>
/// Puts the verdicts of a customer's installations into one answer per row (docs/112 §3). Pure and repeatable. The worst
/// verdict counts, and a row nobody can answer never reads as good news.
/// </summary>
public static class ScanAnswerRules
{
    /// <param name="sites">One verdict per installation that was looked at.</param>
    /// <param name="more">The customer has more installations than were looked at: nothing is known about the rest.</param>
    public static ScanAnswer Combine(IReadOnlyList<SiteVerdict> sites, bool more = false)
    {
        ArgumentNullException.ThrowIfNull(sites);
        if (sites.Count == 0)
        {
            return new(ScanAnswerKind.Checking, ScanCheckReasons.NoInstallation, false, [], false, false);
        }

        var open = sites.Where(s => s.Kind == ScanAnswerKind.Checking).ToList();
        var affected = sites.Where(s => s.Kind == ScanAnswerKind.Affected).ToList();
        if (affected.Count > 0)
        {
            return new(ScanAnswerKind.Affected, null, affected.All(s => s.Confirmed), affected, more || affected.Count < sites.Count, more || open.Count > 0);
        }

        if (open.Count > 0)
        {
            return new(ScanAnswerKind.Checking, ScanCheckReasons.All.First(r => open.Any(s => s.Reason == r)), false, open, open.Count < sites.Count, false);
        }

        if (more)
        {
            return new(ScanAnswerKind.Checking, ScanCheckReasons.TooManyInstallations, false, [], false, false);
        }

        var kind = sites.Min(s => s.Kind);
        var same = sites.Where(s => s.Kind == kind).ToList();
        return new(kind, null, sites.All(s => s.Confirmed), same, same.Count < sites.Count, false);
    }

    /// <summary>
    /// The update to name for each affected row. One release for as many rows as possible, so that the customer hears of one
    /// update rather than of several; the newest wins a tie. Rows it does not settle get the newest release that does.
    /// A release older than what the customer runs is not among the candidates.
    /// </summary>
    public static IReadOnlyDictionary<int, Guid> ChooseTargets(IReadOnlyList<UpdateCandidate> candidates, IReadOnlyCollection<int> rows)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(rows);
        var newestFirst = candidates.OrderByDescending(c => c.At).ThenBy(c => c.ReleaseId).ToList();
        var best = newestFirst.OrderByDescending(c => rows.Count(c.Closes.Contains)).FirstOrDefault();
        var targets = new Dictionary<int, Guid>();
        foreach (var row in rows)
        {
            if ((best?.Closes.Contains(row) == true ? best : newestFirst.FirstOrDefault(c => c.Closes.Contains(row))) is { } target)
            {
                targets[row] = target.ReleaseId;
            }
        }

        return targets;
    }

    /// <summary>
    /// Whether an SBOM may list the library a scanner named. Scanners write names in many ways ("Apache Log4j" for log4j-core,
    /// libssl3 for openssl), so any word in common counts as listed: only a clear absence may be told to the customer.
    /// </summary>
    public static bool MayInclude(string scanned, string listed) => MayInclude(Words(scanned), Words(listed));

    /// <summary>The same for names already split into words: a long list meets thousands of components.</summary>
    public static bool MayInclude(IReadOnlyList<string> scanned, IReadOnlyList<string> listed)
    {
        ArgumentNullException.ThrowIfNull(scanned);
        ArgumentNullException.ThrowIfNull(listed);
        return scanned.Count == 0 || scanned.Any(x => listed.Any(y => x.Contains(y, StringComparison.Ordinal) || y.Contains(x, StringComparison.Ordinal)));
    }

    /// <summary>Words that name a publisher or a kind of file, not a library.</summary>
    private static readonly HashSet<string> Common = ["microsoft", "system", "apache", "org", "com", "dll", "exe", "jar", "lib"];

    /// <summary>Hosts of code, which stand in front of the names of many publishers.</summary>
    private static readonly HashSet<string> Hosts = ["github", "gitlab", "bitbucket", "golang", "google", "gopkg"];

    /// <summary>
    /// The words of a listed library with those of its publisher: "org.bouncycastle" says what "bcprov-jdk18on" is. The publisher
    /// comes from the SBOM's group, or else from the package URL. Short parts such as "io" would match nearly anything.
    /// </summary>
    public static IReadOnlyList<string> Words(string name, string? group, string? purl) =>
        [.. Words(name).Concat(Words(string.IsNullOrWhiteSpace(group) ? Namespace(purl) : group).Where(w => w.Length >= 4 && !Hosts.Contains(w))).Distinct()];

    private static string Namespace(string? purl)
    {
        // pkg:type/namespace/name@version?qualifiers#subpath
        var parts = (purl ?? "").Split('@', '?', '#')[0].Split('/');
        return parts.Length > 2 ? Uri.UnescapeDataString(string.Join('/', parts[1..^1])) : "";
    }

    public static IReadOnlyList<string> Words(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var words = new List<string>();
        var letters = new System.Text.StringBuilder();
        foreach (var c in name.ToLowerInvariant() + " ")
        {
            if (char.IsLetterOrDigit(c))
            {
                letters.Append(c);
                continue;
            }

            var word = letters.ToString().TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
            letters.Clear();
            word = word.Length > 5 && word.StartsWith("lib", StringComparison.Ordinal) ? word[3..] : word;
            if (word.Length >= 2 && !Common.Contains(word))
            {
                words.Add(word);
            }
        }

        return words;
    }
}
