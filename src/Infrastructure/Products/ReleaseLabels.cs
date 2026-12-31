// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Products;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Products;

/// <summary>
/// How a release is named where its label stands alone: in a letter, a plan, a list to choose from. A version label is informational and two builds may share it
/// (T-REG-01): then the label alone could call the same version affected and fixed, so the build's identifier goes with it.
/// </summary>
public static class ReleaseLabels
{
    public static string Of(string versionLabel, string externalId, bool shared) => shared ? $"{versionLabel} ({externalId})" : versionLabel;

    /// <summary>Names by release id; the identifier is added only where another release of the product has the same label.</summary>
    public static async Task<Dictionary<Guid, string>> ReadAsync(AftoryDbContext db, IReadOnlyCollection<Guid> releaseIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        return (await ListAsync(db, db.Releases.Where(r => releaseIds.Contains(r.Id)), ct)).ToDictionary(r => r.Id, r => r.Name);
    }

    /// <summary>The same names, with the identifier of each release beside its name.</summary>
    public static async Task<IReadOnlyList<(Guid Id, string ExternalId, string Name)>> ListAsync(AftoryDbContext db, IQueryable<Release> releases, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var rows = await releases.AsNoTracking()
            .Select(r => new
            {
                r.Id,
                r.VersionLabel,
                r.ExternalId,
                Shared = db.Releases.Any(o => o.ProductId == r.ProductId && o.VersionLabel == r.VersionLabel && o.Id != r.Id),
            }).ToListAsync(ct);
        return [.. rows.Select(r => (r.Id, r.ExternalId, Of(r.VersionLabel, r.ExternalId, r.Shared)))];
    }
}
