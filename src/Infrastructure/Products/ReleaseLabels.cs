// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Products;

/// <summary>
/// How a release is named to someone outside the organisation. A version label is informational and two builds may share it
/// (T-REG-01): then the label alone could call the same version affected and fixed, so the build's identifier goes with it.
/// </summary>
public static class ReleaseLabels
{
    public static string Of(string versionLabel, string externalId, bool shared) => shared ? $"{versionLabel} ({externalId})" : versionLabel;

    /// <summary>Names by release id; the identifier is added only where another release of the product has the same label.</summary>
    public static async Task<Dictionary<Guid, string>> ReadAsync(AftoryDbContext db, IReadOnlyCollection<Guid> releaseIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var rows = await db.Releases.AsNoTracking().Where(r => releaseIds.Contains(r.Id))
            .Select(r => new
            {
                r.Id,
                r.VersionLabel,
                r.ExternalId,
                Shared = db.Releases.Any(o => o.ProductId == r.ProductId && o.VersionLabel == r.VersionLabel && o.Id != r.Id),
            }).ToListAsync(ct);
        return rows.ToDictionary(r => r.Id, r => Of(r.VersionLabel, r.ExternalId, r.Shared));
    }
}
