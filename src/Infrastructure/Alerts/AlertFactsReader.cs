// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Advisories;
using Aftory.Domain.Alerts;
using Aftory.Domain.Findings;
using Aftory.Infrastructure.Advisories;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Alerts;

/// <summary>One release in an alert's scope with the match behind it, as an explanation shows it.</summary>
public sealed record AlertReleaseMatch(Guid ReleaseId, string Release, string Version, string Component, string? ComponentVersion, AdvisoryMatchState State,
    string Reason);

/// <summary>
/// Reads what <see cref="AdvisoryFacts"/> works on for one alert, under the caller's tenant scope (PSCP-096, docs/74 §2):
/// the advisory's affected packages (those the alert's components match, else the first ones), other advisories of the
/// same vulnerability, the releases in scope and their approved assessments. It only reads.
/// </summary>
public sealed class AlertFactsReader(AftoryDbContext db)
{
    public const int MaxScope = 500;

    public async Task<(AdvisoryBrief Facts, IReadOnlyList<AlertReleaseMatch> Scope)> ReadAsync(SecurityAlert alert, Advisory advisory, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(alert);
        ArgumentNullException.ThrowIfNull(advisory);
        var scope = await (from m in db.AdvisoryMatches.AsNoTracking()
                           where m.AdvisoryId == advisory.Id
                                 && (m.State == AdvisoryMatchState.Matched || m.State == AdvisoryMatchState.Confirmed || m.State == AdvisoryMatchState.Candidate)
                           join r in db.Releases.AsNoTracking() on m.ReleaseId equals r.Id
                           where r.ProductId == alert.ProductId
                           orderby r.ExternalId, m.ComponentName
                           select new AlertReleaseMatch(r.Id, r.ExternalId, r.VersionLabel, m.ComponentName, m.ComponentVersion, m.State, m.Reason))
            .Take(MaxScope).ToListAsync(ct);
        var components = await db.AdvisoryMatches.AsNoTracking()
            .Where(m => m.AdvisoryId == advisory.Id && m.State != AdvisoryMatchState.Resolved && m.State != AdvisoryMatchState.Dismissed)
            .Select(m => new { m.Ecosystem, m.ComponentName, m.ComponentKey }).Distinct().Take(50).ToListAsync(ct);

        var stored = await db.AdvisoryPackages.AsNoTracking().Where(p => p.AdvisoryId == advisory.Id).OrderBy(p => p.Ordinal).Take(1000).ToListAsync(ct);
        var mine = stored.Where(p => components.Any(c => string.Equals(c.Ecosystem, p.Ecosystem, StringComparison.OrdinalIgnoreCase)
                && (Cpe.Parse(c.ComponentKey) is { } cpe ? cpe.Product == p.Name : Normalise(c.ComponentName) == Normalise(p.Name) || Normalise(c.ComponentName) == Normalise(p.DisplayName))))
            .ToList();
        var packages = (mine.Count > 0 ? mine : stored).Take(AdvisoryFacts.MaxPackages)
            .Select(p => AdvisoryFacts.Fixes(p.Ecosystem, p.DisplayName, OsvRecords.ReadRanges(p.Ranges), p.Versions.Count)).ToList();

        var names = advisory.Aliases.Append(advisory.Identifier).Distinct(StringComparer.Ordinal).ToList();
        var others = await db.Advisories.AsNoTracking()
            .Where(a => a.Id != advisory.Id && (names.Contains(a.Identifier) || a.Aliases.Any(x => names.Contains(x))))
            .OrderBy(a => a.Identifier).Take(AdvisoryFacts.MaxRelated).ToListAsync(ct);
        var otherIds = others.Select(o => o.Id).ToList();
        var otherPackages = await db.AdvisoryPackages.AsNoTracking().Where(p => otherIds.Contains(p.AdvisoryId)).OrderBy(p => p.Ordinal).Take(2000).ToListAsync(ct);
        var related = others.Select(o => new RelatedAdvisory(o.Identifier, o.Severity, o.CvssScore, o.WithdrawnAt,
            [
                .. otherPackages.Where(p => p.AdvisoryId == o.Id && packages.Any(x => string.Equals(x.Ecosystem, p.Ecosystem, StringComparison.OrdinalIgnoreCase)
                        && Normalise(x.Package) == Normalise(p.DisplayName)))
                    .Take(AdvisoryFacts.MaxPackages)
                    .Select(p => AdvisoryFacts.Fixes(p.Ecosystem, p.DisplayName, OsvRecords.ReadRanges(p.Ranges), p.Versions.Count)),
            ])).ToList();

        var releases = scope.Select(s => s.ReleaseId).Distinct().ToList();
        var vulnerabilities = await db.Vulnerabilities.AsNoTracking().Where(v => v.Identifier == alert.VulnerabilityId).Select(v => v.Id).ToListAsync(ct);
        var assessed = await db.Assessments.AsNoTracking()
            .Where(a => vulnerabilities.Contains(a.VulnerabilityId) && releases.Contains(a.ReleaseId)
                && (a.Status == AssessmentStatus.Approved || a.Status == AssessmentStatus.ReviewRequired))
            .Select(a => new { a.ReleaseId, a.Revision, a.Status, a.Outcome }).ToListAsync(ct);
        var latest = assessed.GroupBy(a => a.ReleaseId).Select(g => g.OrderByDescending(a => a.Revision).First()).ToList();
        var approved = latest.Where(a => a.Status == AssessmentStatus.Approved).ToList();
        var counts = new AssessmentCounts(
            approved.Count(a => a.Outcome == AssessmentOutcome.Affected),
            approved.Count(a => a.Outcome == AssessmentOutcome.Fixed),
            approved.Count(a => a.Outcome == AssessmentOutcome.NotAffected),
            approved.Count(a => a.Outcome == AssessmentOutcome.Unknown),
            latest.Count(a => a.Status == AssessmentStatus.ReviewRequired),
            releases.Count - latest.Count);

        var facts = AdvisoryFacts.Compute(advisory.Severity, advisory.CvssScore, advisory.Summary, advisory.WithdrawnAt, packages, related, alert.Candidates, counts);
        return (facts, scope);
    }

    // Package names compare as the ecosystems do for the common cases: case, and PyPI's - _ . as one.
    private static string Normalise(string name) => name.Trim().ToLowerInvariant().Replace('_', '-').Replace('.', '-');
}
