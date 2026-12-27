// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Evidence;
using Aftory.Domain.Findings;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.InstalledBase;

/// <summary>How a declared version relates to the current verified observation of the node.</summary>
public enum DeclarationComparison
{
    NotMeasured = 1,
    Same,
    Different,
    /// <summary>The version was given in words, so it names no release to compare.</summary>
    NotComparable,
}

public sealed record DeclaredRelease(Guid Id, string ExternalId, string VersionLabel);

public sealed record DeclaredVersionView(Guid NodeId, DeclaredRelease? Release, string? Version, DateOnly? InstalledOn, DateTimeOffset DeclaredAt,
    Guid? DeclaredBy, DeclarationComparison Comparison, IReadOnlyList<string> AffectedBy);

/// <summary>
/// Reads the versions people declared by hand (PSCP-163) and puts them next to the evidence. The direction is one way: the
/// evidence is read here, and nothing that evaluates evidence reads a declaration (FR-043).
/// </summary>
public sealed class DeclaredVersions(AftoryDbContext db, NodeEvaluator evaluator, JoinedVulnerabilities joined)
{
    /// <summary>Declarations of the installation's nodes; null when the installation does not exist.</summary>
    public async Task<IReadOnlyList<DeclaredVersionView>?> ListAsync(Guid installationId, CancellationToken ct) =>
        await db.Installations.AnyAsync(i => i.Id == installationId, ct)
            ? await ReadAsync(db.Nodes.Where(n => n.InstallationId == installationId), ct)
            : null;

    public async Task<DeclaredVersionView?> FindAsync(Guid nodeId, CancellationToken ct) =>
        (await ReadAsync(db.Nodes.Where(n => n.Id == nodeId), ct)).SingleOrDefault();

    private async Task<IReadOnlyList<DeclaredVersionView>> ReadAsync(IQueryable<Domain.InstalledBase.Node> source, CancellationToken ct)
    {
        var nodes = await source.AsNoTracking().Where(n => n.DeclaredAt != null).OrderBy(n => n.ExternalId).ToListAsync(ct);
        if (nodes.Count == 0)
        {
            return [];
        }

        var releaseIds = nodes.Select(n => n.DeclaredReleaseId).OfType<Guid>().Distinct().ToList();
        var releases = await db.Releases.AsNoTracking().Where(r => releaseIds.Contains(r.Id))
            .Select(r => new DeclaredRelease(r.Id, r.ExternalId, r.VersionLabel)).ToDictionaryAsync(r => r.Id, ct);
        var evidence = await evaluator.CurrentAsync(nodes.Select(n => n.Id).ToList(), ct);
        var affected = await AffectedByAsync(releaseIds, ct);

        return nodes.Select(n =>
        {
            var release = n.DeclaredReleaseId is { } id ? releases[id] : null;
            var measured = evidence.GetValueOrDefault(n.Id)?.Result is { State: NodeEvidenceState.VerifiedObservation } result ? result.ReleaseId : null;
            var comparison = measured is null ? DeclarationComparison.NotMeasured
                : release is null ? DeclarationComparison.NotComparable
                : release.Id == measured ? DeclarationComparison.Same
                : DeclarationComparison.Different;
            return new DeclaredVersionView(n.Id, release, n.DeclaredVersion, n.DeclaredInstalledOn, n.DeclaredAt!.Value, n.DeclaredBy, comparison,
                release is null ? [] : affected[release.Id].Order(StringComparer.Ordinal).ToList());
        }).ToList();
    }

    /// <summary>Per release, the vulnerabilities whose assessment that counts says "affected", each under its primary identifier.</summary>
    private async Task<ILookup<Guid, string>> AffectedByAsync(List<Guid> releaseIds, CancellationToken ct)
    {
        var assessed = await db.Assessments.AsNoTracking().Where(a => releaseIds.Contains(a.ReleaseId)).Select(a => a.VulnerabilityId).Distinct().ToListAsync(ct);
        var groups = await joined.GroupsAsync(assessed, ct);
        var primaries = groups.Values.Select(g => g.PrimaryId).Distinct().ToList();
        var counted = await joined.AssessmentsAsync(primaries, releaseIds, ct);
        var names = await db.Vulnerabilities.AsNoTracking().Where(v => primaries.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.Identifier, ct);
        return counted.Where(p => p.Value.Outcome == AssessmentOutcome.Affected)
            .ToLookup(p => p.Key.ReleaseId, p => names[p.Key.VulnerabilityId]);
    }
}
