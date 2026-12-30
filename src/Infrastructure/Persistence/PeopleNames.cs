// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Persistence;

/// <summary>How a person is called where a record says who did something. Only the reader's organisation sees such records.</summary>
public static class PeopleNames
{
    public static async Task<IReadOnlyDictionary<Guid, string>> NamesAsync(this AftoryDbContext db, IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var list = ids.OfType<Guid>().Distinct().ToList();
        return list.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName ?? u.Email ?? u.Id.ToString(), ct);
    }
}
