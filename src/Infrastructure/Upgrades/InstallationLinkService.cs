// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Time;
using Aftory.Domain.Upgrades;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Upgrades;

/// <summary>A link with the other end named; without names when the reader has no access to that product.</summary>
public sealed record InstallationLinkView(Guid Id, Guid? UsesInstallationId, string? ExternalId, Guid? ProductId, string? ProductName, bool Decommissioned, DateTimeOffset CreatedAt);

public sealed record InstallationLinksView(IReadOnlyList<InstallationLinkView> Uses, IReadOnlyList<InstallationLinkView> UsedBy, bool DependencyCycle);

/// <summary>Which installation uses which (FR-121, PSCP-188, docs/115 §7).</summary>
public sealed class InstallationLinkService(AftoryDbContext db, ITenantScope scope, AuditLog audit, IClock clock)
{
    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("Installation links used outside a tenant scope.");

    public async Task<InstallationLinksView?> GetAsync(Guid installationId, CancellationToken ct)
    {
        if (!await db.Installations.AnyAsync(i => i.Id == installationId, ct))
        {
            return null;
        }

        var all = await db.InstallationLinks.AsNoTracking().Where(l => l.RemovedAt == null).ToListAsync(ct);
        var mine = all.Where(l => l.InstallationId == installationId || l.UsesInstallationId == installationId).OrderBy(l => l.CreatedAt).ThenBy(l => l.Id).ToList();
        var ends = mine.SelectMany(l => new[] { l.InstallationId, l.UsesInstallationId }).Distinct().ToList();
        var names = await (from i in db.Installations.AsNoTracking()
                           where ends.Contains(i.Id)
                           join p in db.Products.AsNoTracking() on i.ProductId equals p.Id
                           select new { i.Id, i.ExternalId, i.ProductId, p.Name, i.Status }).ToDictionaryAsync(x => x.Id, ct);
        InstallationLinkView View(InstallationLink l, Guid other) => names.TryGetValue(other, out var x)
            ? new(l.Id, x.Id, x.ExternalId, x.ProductId, x.Name, x.Status == UnitStatus.Decommissioned, l.CreatedAt)
            : new(l.Id, null, null, null, null, false, l.CreatedAt);
        return new([.. mine.Where(l => l.InstallationId == installationId).Select(l => View(l, l.UsesInstallationId))],
            [.. mine.Where(l => l.UsesInstallationId == installationId).Select(l => View(l, l.InstallationId))],
            InstallationLinks.InCycle(all.Select(l => (l.InstallationId, l.UsesInstallationId))).Contains(installationId));
    }

    /// <summary>Both have to belong to one customer. A circle is saved and reported: it is how the customer built it.</summary>
    public async Task<Change<InstallationLinksView>> AddAsync(Guid installationId, Guid? usesInstallationId, Guid? actor, CancellationToken ct)
    {
        if (await db.Installations.AsNoTracking().SingleOrDefaultAsync(i => i.Id == installationId, ct) is not { } from)
        {
            return Change.NotFound<InstallationLinksView>();
        }

        if (usesInstallationId == installationId || await db.Installations.AsNoTracking().SingleOrDefaultAsync(i => i.Id == usesInstallationId, ct) is not { } to || to.CustomerId != from.CustomerId)
        {
            return Change.Invalid<InstallationLinksView>("usesInstallationId", "Another installation of the same customer.");
        }

        if (to.Status == UnitStatus.Decommissioned || from.Status == UnitStatus.Decommissioned)
        {
            return Change.Conflict<InstallationLinksView>("A withdrawn installation cannot be linked.", "installation_decommissioned");
        }

        var links = await db.InstallationLinks.AsNoTracking().Where(l => l.InstallationId == installationId && l.RemovedAt == null).Select(l => l.UsesInstallationId).ToListAsync(ct);
        if (!links.Contains(to.Id))
        {
            if (links.Count >= InstallationLink.MaxPerInstallation)
            {
                return Change.Conflict<InstallationLinksView>($"An installation can use at most {InstallationLink.MaxPerInstallation} others.", "too_many_links");
            }

            var link = new InstallationLink { Id = Guid.CreateVersion7(), TenantId = Tenant, InstallationId = installationId, UsesInstallationId = to.Id, CreatedAt = clock.UtcNow, CreatedBy = actor };
            db.InstallationLinks.Add(link);
            audit.Add("installation_link.added", Tenant, objectType: "installation", objectId: installationId.ToString(), details: new { linkId = link.Id, usesInstallationId = to.Id });
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
            {
                db.ChangeTracker.Clear(); // somebody else added the same link just now
            }
        }

        return Change.Done((await GetAsync(installationId, ct))!);
    }

    public async Task<Change<InstallationLinksView>> RemoveAsync(Guid installationId, Guid linkId, Guid? actor, CancellationToken ct)
    {
        if (await db.InstallationLinks.SingleOrDefaultAsync(l => l.Id == linkId && l.InstallationId == installationId, ct) is not { } link)
        {
            return Change.NotFound<InstallationLinksView>();
        }

        if (link.RemovedAt is null)
        {
            (link.RemovedAt, link.RemovedBy) = (clock.UtcNow, actor);
            audit.Add("installation_link.removed", Tenant, objectType: "installation", objectId: installationId.ToString(), details: new { linkId, link.UsesInstallationId });
            await db.SaveChangesAsync(ct);
        }

        return Change.Done((await GetAsync(installationId, ct))!);
    }
}
