// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.InstalledBase;
using Aftory.Domain.KnownIssues;
using Aftory.Infrastructure.Environments;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.KnownIssues;

/// <summary>What the conditions of an issue come to on one installation, with every condition explained.</summary>
public sealed record ConditionOutcome(ConditionVerdict Verdict, IReadOnlyList<ConditionFinding> Findings)
{
    /// <summary>All conditions are joined by "and": one that is not met is enough, and one open question keeps it open.</summary>
    public static ConditionOutcome Of(KnownIssueRevision revision, IReadOnlyList<ConditionFinding> findings) => new(
        findings.Any(f => f.Result == ConditionResult.NotMet) ? ConditionVerdict.NotMet
            : findings.Any(f => f.Result == ConditionResult.Undecided) ? ConditionVerdict.Undecided
            : revision.ConditionNote is not null ? ConditionVerdict.TextOnly
            : findings.Count > 0 ? ConditionVerdict.Met : ConditionVerdict.None, findings);
}

/// <summary>Compares conditions of known issues with what installations run on (FR-108, PSCP-183, docs/114 §4.3).</summary>
public sealed class IssueConditionEvaluator(AftoryDbContext db, InstallationEnvironments environments)
{
    /// <summary>A function of (revision, installation); the data of all named installations are read once.</summary>
    public async Task<Func<KnownIssueRevision, Guid, ConditionOutcome>> ForAsync(IReadOnlyCollection<KnownIssueRevision> revisions, IReadOnlyCollection<Guid> installationIds, CancellationToken ct)
    {
        if (revisions.All(r => r.Conditions.Count == 0) || installationIds.Count == 0)
        {
            return (revision, _) => ConditionOutcome.Of(revision, []);
        }

        var index = await environments.IndexAsync(installationIds, ct);
        var nodes = (await db.Nodes.AsNoTracking().Where(n => installationIds.Contains(n.InstallationId) && n.Status != UnitStatus.Decommissioned)
            .Select(n => new { n.InstallationId, n.Id }).ToListAsync(ct)).ToLookup(n => n.InstallationId, n => n.Id);
        return (revision, installation) => ConditionOutcome.Of(revision, [.. revision.Conditions.Select(c => IssueConditions.Judge(c, index.Components.GetValueOrDefault(c.ComponentId),
            nodes[installation].Any() ? [.. nodes[installation].Select(n => index.Read(installation, n, c.ComponentId)).Distinct()] : [index.Read(installation, null, c.ComponentId)],
            index.Read(installation, null, c.ComponentId)))]);
    }
}
