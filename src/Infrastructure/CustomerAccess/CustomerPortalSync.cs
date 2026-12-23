// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using Aftory.Domain.CustomerAccess;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.Infrastructure.CustomerAccess;

/// <summary>
/// Brings the portal up to date with the links (docs/84 §5): sends a snapshot for each working link when the last one got
/// old, and has the snapshots of ended links removed until the portal confirms it. Runs in the worker, one at a time; the
/// links themselves are the queue, so a portal that was away for a day needs no replay.
/// </summary>
public sealed class CustomerPortalSync(IServiceScopeFactory scopes, CustomerPortalOptions options, CustomerPortalClient portal, IClock clock)
{
    private const int LinksPerRound = 50;

    /// <summary>After a failure. A withdrawal is retried sooner: until it gets through, the customer may still read.</summary>
    private static readonly TimeSpan PublishRetry = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RemoveRetry = TimeSpan.FromMinutes(1);

    private sealed record Due(Guid Id, Guid TenantId);

    /// <summary>Returns how many links the portal took or removed.</summary>
    public async Task<int> RunDueAsync(CancellationToken ct)
    {
        if (!options.Enabled)
        {
            return 0;
        }

        var due = await DueAsync(ct);
        var done = 0;
        for (var i = 0; i < due.Count; i++)
        {
            try
            {
                done += await SyncAsync(due[i], ct) ? 1 : 0;
            }
            catch (CustomerPortalException ex)
            {
                // The other links of the round would fail the same way: say so on each without another call.
                await RecordFailureAsync(ex.Unreachable ? due[i..] : [due[i]], ex.Code, ct);
                if (ex.Unreachable)
                {
                    break;
                }
            }
        }

        return done;
    }

    /// <summary>Which links need the portal, of every organisation; identifiers only. Withdrawals come first.</summary>
    private async Task<List<Due>> DueAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        var now = clock.UtcNow;
        var stale = now - TimeSpan.FromMinutes(Math.Max(1, options.RefreshMinutes));
        var ended = db.CustomerAccessLinks.IgnoreQueryFilters().AsNoTracking()
            .Where(l => l.RemovedAt == null && (l.RevokedAt != null || l.ExpiresAt <= now) && (l.RetryAt == null || l.RetryAt <= now));
        var working = db.CustomerAccessLinks.IgnoreQueryFilters().AsNoTracking()
            .Where(l => l.RevokedAt == null && l.ExpiresAt > now && (l.PublishedAt == null || l.PublishedAt <= stale)
                && (l.RetryAt == null || l.RetryAt <= now));
        var due = await ended.OrderBy(l => l.LastAttemptAt).ThenBy(l => l.Id).Take(LinksPerRound).Select(l => new Due(l.Id, l.TenantId)).ToListAsync(ct);
        due.AddRange(await working.OrderBy(l => l.PublishedAt != null).ThenBy(l => l.LastAttemptAt).ThenBy(l => l.Id).Take(LinksPerRound)
            .Select(l => new Due(l.Id, l.TenantId)).ToListAsync(ct));
        return due;
    }

    private async Task<bool> SyncAsync(Due due, CancellationToken ct)
    {
        await using var scope = Enter(due.TenantId);
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        var audit = scope.ServiceProvider.GetRequiredService<AuditLog>();
        if (await db.CustomerAccessLinks.SingleOrDefaultAsync(l => l.Id == due.Id, ct) is not { RemovedAt: null } link)
        {
            return false;
        }

        // Whether anything can lie on the portal: the attempt is saved before the call, so a crash in between counts as sent.
        var neverSent = link.LastAttemptAt is null;
        link.LastAttemptAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);

        if (!link.IsActive(clock.UtcNow))
        {
            if (!neverSent)
            {
                // The last hour of use comes with the confirmation.
                RecordUse(audit, link, await portal.RemoveAsync(link.PortalId, link.ExpiresAt, ct), clock.UtcNow);
            }

            link.RemovedAt = clock.UtcNow;
            link.SecretProtected = null;
            link.LastError = null;
            link.RetryAt = null;
            audit.Add("customer_access.removed", link.TenantId, objectType: "customer_access_link", objectId: link.Id.ToString(),
                details: new { customerId = link.CustomerId, portalId = link.PortalId });
            await db.SaveChangesAsync(ct);
            return true;
        }

        var secret = Secret(scope.ServiceProvider.GetRequiredService<IDataProtectionProvider>(), link);
        var snapshot = await scope.ServiceProvider.GetRequiredService<CustomerSnapshots>()
                .SealAsync(link.CustomerId, link.IncludeSbom, link.IncludeVex, link.ExpiresAt, secret, ct)
            ?? throw new CustomerPortalException("no_customer", unreachable: false);
        var use = await portal.PutAsync(link.PortalId, link.ExpiresAt, snapshot.Content, ct);
        var now = clock.UtcNow;
        if (link.PublishedAt is null)
        {
            // Once per link: every later snapshot is the same view an hour on, and would drown the audit log.
            audit.Add("customer_access.published", link.TenantId, objectType: "customer_access_link", objectId: link.Id.ToString(),
                details: new { customerId = link.CustomerId, portalId = link.PortalId, files = snapshot.Files, sha256 = snapshot.Sha256 });
        }

        RecordUse(audit, link, use, now);
        link.PublishedAt = now;
        link.LastError = null;
        link.RetryAt = null;
        await db.SaveChangesAsync(ct);
        return true;
    }

    private static void RecordUse(AuditLog audit, CustomerAccessLink link, PortalUse use, DateTimeOffset now)
    {
        if (use.Opens > link.Opens)
        {
            // The portal is outside: its clock and numbers are shown as reported, within what is possible at all.
            link.LastOpenedAt = use.LastOpenedAt is { } at && at >= link.CreatedAt ? (at > now ? now : at) : link.LastOpenedAt;
            audit.Add("customer_view.opened", link.TenantId, objectType: "customer_access_link", objectId: link.Id.ToString(),
                details: new { customerId = link.CustomerId, portalId = link.PortalId, times = use.Opens - link.Opens, reportedByPortal = true });
        }

        link.Opens = Math.Max(link.Opens, use.Opens);
    }

    private static string Secret(IDataProtectionProvider protection, CustomerAccessLink link)
    {
        try
        {
            return link.SecretProtected is { } sealedSecret
                ? protection.CreateProtector(CustomerAccessService.SecretPurpose).Unprotect(sealedSecret)
                : throw new CustomerPortalException("key_lost", unreachable: false);
        }
        catch (CryptographicException)
        {
            throw new CustomerPortalException("key_lost", unreachable: false);
        }
    }

    private async Task RecordFailureAsync(IReadOnlyList<Due> links, string error, CancellationToken ct)
    {
        foreach (var tenant in links.GroupBy(l => l.TenantId))
        {
            await using var scope = Enter(tenant.Key);
            var ids = tenant.Select(l => l.Id).ToList();
            var now = clock.UtcNow;
            var publishAgain = now + PublishRetry;
            var removeAgain = now + RemoveRetry;
            await scope.ServiceProvider.GetRequiredService<AftoryDbContext>().CustomerAccessLinks.Where(l => ids.Contains(l.Id))
                .ExecuteUpdateAsync(s => s.SetProperty(l => l.LastError, error)
                    .SetProperty(l => l.RetryAt, l => l.RevokedAt != null || l.ExpiresAt <= now ? removeAgain : publishAgain), ct);
        }
    }

    private AsyncServiceScope Enter(Guid tenantId)
    {
        var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantScope>().Enter(tenantId);
        scope.ServiceProvider.GetRequiredService<AuditContext>().Set(AuditContext.System, "sweep:customer-portal", null);
        return scope;
    }
}
