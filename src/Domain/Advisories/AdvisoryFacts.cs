// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Domain.Advisories;

/// <summary>What one affected package of an advisory says about versions: where the flaw starts, where the source names a fix.</summary>
public sealed record PackageFixes(string Ecosystem, string Package, IReadOnlyList<string> Introduced, IReadOnlyList<string> Fixed,
    IReadOnlyList<string> LastAffected, int ListedVersions);

/// <summary>Another advisory that names the same vulnerability (a shared identifier or alias), as its source publishes it.</summary>
public sealed record RelatedAdvisory(string Identifier, AdvisorySeverity Severity, double? CvssScore, DateTimeOffset? WithdrawnAt,
    IReadOnlyList<PackageFixes> Packages);

/// <summary>
/// A disagreement between sources, or inside one: withdrawn, severity_score_mismatch, severity_differs, fix_differs. The
/// other advisory and the package say where, when it is about one.
/// </summary>
public sealed record AdvisoryConflict(string Code, string? Advisory = null, string? Package = null);

/// <summary>
/// The approved assessments of the alert's releases for the vulnerability: the latest revision of each release counts.
/// Review required is an approved assessment whose basis changed; not assessed means no assessment counts yet.
/// </summary>
public sealed record AssessmentCounts(int Affected, int Fixed, int NotAffected, int Unknown, int ReviewRequired, int NotAssessed)
{
    public static readonly AssessmentCounts None = new(0, 0, 0, 0, 0, 0);
}

/// <summary>
/// What the sources and Aftory's own records say about an alert, worked out by rules (PSCP-096, docs/74 §2): the versions
/// that fix it according to the source, where sources disagree and what is still unknown. It is the same with AI off;
/// an AI explanation may only explain it.
/// </summary>
public sealed record AdvisoryBrief(IReadOnlyList<PackageFixes> Packages, bool FixInSource, IReadOnlyList<RelatedAdvisory> Related,
    IReadOnlyList<AdvisoryConflict> Conflicts, AssessmentCounts Assessments, IReadOnlyList<string> Gaps);

public static class AdvisoryFacts
{
    public const int MaxPackages = 10;
    public const int MaxRelated = 5;

    /// <summary>The events of an OSV package's ranges, by kind, in the order the source lists them.</summary>
    public static PackageFixes Fixes(string ecosystem, string package, IEnumerable<VersionRange> ranges, int listedVersions)
    {
        var events = ranges.SelectMany(r => r.Events).ToList();
        List<string> Of(string kind) => [.. events.Where(e => e.Kind == kind && e.Version.Length > 0).Select(e => e.Version).Distinct(StringComparer.Ordinal)];
        return new PackageFixes(ecosystem, package, Of("introduced"), Of("fixed"), Of("last_affected"), listedVersions);
    }

    /// <summary>The severity a CVSS base score falls in (CVSS v3/v4 qualitative scale); null for a score of 0.</summary>
    public static AdvisorySeverity? Band(double score) => score switch
    {
        >= 9.0 => AdvisorySeverity.Critical,
        >= 7.0 => AdvisorySeverity.High,
        >= 4.0 => AdvisorySeverity.Medium,
        > 0 => AdvisorySeverity.Low,
        _ => null,
    };

    /// <summary>
    /// The facts of one alert from its advisory, the other advisories of the same vulnerability, the counts of releases
    /// still to review and the assessments. Gaps: no_fix_in_source, versions_to_review, no_severity, no_description,
    /// not_assessed, review_required.
    /// </summary>
    public static AdvisoryBrief Compute(AdvisorySeverity severity, double? cvssScore, string? summary, DateTimeOffset? withdrawnAt,
        IReadOnlyList<PackageFixes> packages, IReadOnlyList<RelatedAdvisory> related, int releasesToReview, AssessmentCounts assessments)
    {
        ArgumentNullException.ThrowIfNull(packages);
        ArgumentNullException.ThrowIfNull(related);
        ArgumentNullException.ThrowIfNull(assessments);
        var conflicts = new List<AdvisoryConflict>();
        if (withdrawnAt is not null)
        {
            conflicts.Add(new("withdrawn"));
        }

        if (severity != AdvisorySeverity.Unknown && cvssScore is { } score && Band(score) is { } band && band != severity)
        {
            conflicts.Add(new("severity_score_mismatch"));
        }

        foreach (var other in related.Where(r => r.WithdrawnAt is null))
        {
            if (severity != AdvisorySeverity.Unknown && other.Severity != AdvisorySeverity.Unknown && other.Severity != severity)
            {
                conflicts.Add(new("severity_differs", other.Identifier));
            }

            foreach (var mine in packages)
            {
                var theirs = other.Packages.FirstOrDefault(p => Same(p, mine));
                if (theirs is not null && !theirs.Fixed.Order(StringComparer.Ordinal).SequenceEqual(mine.Fixed.Order(StringComparer.Ordinal), StringComparer.Ordinal))
                {
                    conflicts.Add(new("fix_differs", other.Identifier, mine.Package));
                }
            }
        }

        var fixInSource = packages.Any(p => p.Fixed.Count > 0);
        var gaps = new List<string>();
        if (!fixInSource && withdrawnAt is null)
        {
            gaps.Add("no_fix_in_source");
        }

        if (releasesToReview > 0)
        {
            gaps.Add("versions_to_review");
        }

        if (severity == AdvisorySeverity.Unknown && cvssScore is null)
        {
            gaps.Add("no_severity");
        }

        if (string.IsNullOrWhiteSpace(summary))
        {
            gaps.Add("no_description");
        }

        if (assessments.NotAssessed > 0)
        {
            gaps.Add("not_assessed");
        }

        if (assessments.ReviewRequired > 0)
        {
            gaps.Add("review_required");
        }

        return new AdvisoryBrief(packages, fixInSource, related, conflicts, assessments, gaps);
    }

    private static bool Same(PackageFixes a, PackageFixes b) =>
        string.Equals(a.Ecosystem, b.Ecosystem, StringComparison.OrdinalIgnoreCase) && string.Equals(a.Package, b.Package, StringComparison.OrdinalIgnoreCase);
}
