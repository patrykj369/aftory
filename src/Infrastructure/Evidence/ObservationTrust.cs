// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Evidence;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Evidence;

/// <summary>
/// Whether what a source said about a node counts. Trust is judged now, not when the event arrived: a suspended source or
/// a narrowed scope drops its observations (T-EV-09), and so does a signed report whose key was revoked since (PSCP-062).
/// </summary>
internal sealed class ObservationTrust
{
    private readonly IReadOnlyDictionary<Guid, Guid> _installationOf;
    private readonly HashSet<Guid> _active;
    private readonly HashSet<(Guid Source, Guid Installation, Guid? Node)> _scope;
    private readonly HashSet<Guid> _revoked;

    private ObservationTrust(IReadOnlyDictionary<Guid, Guid> installationOf, HashSet<Guid> active, HashSet<(Guid, Guid, Guid?)> scope, HashSet<Guid> revoked) =>
        (_installationOf, _active, _scope, _revoked) = (installationOf, active, scope, revoked);

    public static async Task<ObservationTrust> ReadAsync(AftoryDbContext db, IReadOnlyDictionary<Guid, Guid> installationOf, List<Guid> sourceIds,
        List<Guid> keyIds, CancellationToken ct)
    {
        var active = (await db.Sources.AsNoTracking().Where(s => sourceIds.Contains(s.Id) && s.Status == SourceStatus.Active)
            .Select(s => s.Id).ToListAsync(ct)).ToHashSet();
        // A scope entry without a node covers the whole installation.
        var scope = (await db.SourceScope.AsNoTracking().Where(e => sourceIds.Contains(e.SourceId))
            .Select(e => new { e.SourceId, e.InstallationId, e.NodeId }).ToListAsync(ct)).Select(e => (e.SourceId, e.InstallationId, e.NodeId)).ToHashSet();
        var revoked = keyIds.Count == 0 ? []
            : (await db.OfflineReportKeys.AsNoTracking().Where(k => keyIds.Contains(k.Id) && k.Status == OfflineKeyStatus.Revoked)
                .Select(k => k.Id).ToListAsync(ct)).ToHashSet();
        return new(installationOf, active, scope, revoked);
    }

    public bool Holds(Guid source, Guid node, Guid? key) => _active.Contains(source) && (key is null || !_revoked.Contains(key.Value))
        && (_scope.Contains((source, _installationOf[node], null)) || _scope.Contains((source, _installationOf[node], node)));
}
