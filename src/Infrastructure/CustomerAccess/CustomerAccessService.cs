// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.CustomerAccess;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.CustomerAccess;

public enum CustomerAccessError
{
    None,
    NotFound,
    Off,
    Archived,
    InvalidLabel,
    InvalidLifetime,
    TooMany,
}

public sealed record CustomerAccessResult<T>(T? Value, CustomerAccessError Error)
{
    public bool Ok => Error == CustomerAccessError.None;
}

/// <summary>A link as members see it; never the code.</summary>
public sealed record CustomerAccessLinkView(CustomerAccessLink Link, string? CreatedByName, bool Active);

/// <summary>A new link: <see cref="Address"/> is in this answer only.</summary>
public sealed record IssuedCustomerAccessLink(CustomerAccessLinkView View, string Address);

/// <summary>An encrypted snapshot for passing on as a file, with its code, which is in this answer only.</summary>
public sealed record CustomerSnapshotFile(SealedSnapshot Snapshot, string Code);

/// <summary>
/// Links to the customer view and encrypted files of it (PSCP-103, docs/84). Everything here runs in the member's
/// organisation; what a link shows reaches the portal through <see cref="CustomerPortalSync"/>.
/// </summary>
public sealed class CustomerAccessService(AftoryDbContext db, AuditLog audit, IClock clock, CustomerPortalOptions options,
    IDataProtectionProvider protection, CustomerSnapshots snapshots)
{
    internal const string SecretPurpose = "Aftory.CustomerAccess.Secret.v1";

    public async Task<IReadOnlyList<CustomerAccessLinkView>?> ListAsync(Guid customerId, CancellationToken ct)
    {
        if (!await db.Customers.AnyAsync(c => c.Id == customerId, ct))
        {
            return null;
        }

        var now = clock.UtcNow;
        var links = await db.CustomerAccessLinks.AsNoTracking().Where(l => l.CustomerId == customerId)
            .OrderByDescending(l => l.CreatedAt).ThenBy(l => l.Id).Take(100).ToListAsync(ct);
        var people = links.Select(l => l.CreatedBy).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName ?? u.Email, ct);
        return [.. links.Select(l => new CustomerAccessLinkView(l, names.GetValueOrDefault(l.CreatedBy), l.IsActive(now)))];
    }

    public async Task<CustomerAccessResult<IssuedCustomerAccessLink>> CreateAsync(Guid customerId, string? label, int? lifetimeDays, bool includeSbom,
        bool includeVex, Guid actor, CancellationToken ct)
    {
        var trimmed = label?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > CustomerAccessRules.MaxLabelLength || trimmed.Any(char.IsControl))
        {
            return Fail<IssuedCustomerAccessLink>(CustomerAccessError.InvalidLabel);
        }

        var days = lifetimeDays ?? CustomerAccessRules.DefaultLifetimeDays;
        if (!CustomerAccessRules.LifetimeDays.Contains(days))
        {
            return Fail<IssuedCustomerAccessLink>(CustomerAccessError.InvalidLifetime);
        }

        var tenant = db.CurrentTenantId;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // The row lock makes the count below hold and keeps the customer from being archived in between.
        var status = await db.Database.SqlQuery<string>(
            $"SELECT status AS \"Value\" FROM aftory.customers WHERE tenant_id = {tenant} AND id = {customerId} FOR UPDATE").SingleOrDefaultAsync(ct);
        if (status is null)
        {
            return Fail<IssuedCustomerAccessLink>(CustomerAccessError.NotFound);
        }

        if (!options.Enabled)
        {
            return Fail<IssuedCustomerAccessLink>(CustomerAccessError.Off);
        }

        if (await db.Customers.AnyAsync(c => c.Id == customerId && c.Status == CustomerStatus.Archived, ct))
        {
            return Fail<IssuedCustomerAccessLink>(CustomerAccessError.Archived);
        }

        var now = clock.UtcNow;
        if (await db.CustomerAccessLinks.CountAsync(l => l.CustomerId == customerId && l.RevokedAt == null && l.ExpiresAt > now, ct)
            >= CustomerAccessRules.MaxActivePerCustomer)
        {
            return Fail<IssuedCustomerAccessLink>(CustomerAccessError.TooMany);
        }

        var secret = SnapshotSeal.NewLinkSecret();
        var link = new CustomerAccessLink
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenant,
            CustomerId = customerId,
            Label = trimmed,
            PortalId = SnapshotSeal.NewPortalId(),
            SecretProtected = protection.CreateProtector(SecretPurpose).Protect(secret),
            IncludeSbom = includeSbom,
            IncludeVex = includeVex,
            CreatedAt = now,
            CreatedBy = actor,
            ExpiresAt = now.AddDays(days),
        };
        db.CustomerAccessLinks.Add(link);
        audit.Add("customer_access.created", tenant, objectType: "customer_access_link", objectId: link.Id.ToString(),
            details: new { customerId, portalId = link.PortalId, expiresAt = link.ExpiresAt, sbom = includeSbom, vex = includeVex });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(new(await ViewAsync(link, now, ct), options.LinkTo(link.PortalId, secret)), CustomerAccessError.None);
    }

    /// <summary>
    /// Ends a link: Aftory sends no other snapshot from now on and has the portal remove the last one. Until the portal
    /// confirms it (<see cref="CustomerAccessLink.RemovedAt"/>), the link may still open. Withdrawing twice changes nothing.
    /// </summary>
    public async Task<CustomerAccessLinkView?> RevokeAsync(Guid linkId, Guid actor, CancellationToken ct)
    {
        if (await db.CustomerAccessLinks.SingleOrDefaultAsync(l => l.Id == linkId, ct) is not { } link)
        {
            return null;
        }

        var now = clock.UtcNow;
        if (link.RevokedAt is null)
        {
            Withdraw(audit, link, now, actor, "person");
            await db.SaveChangesAsync(ct);
        }

        return await ViewAsync(link, now, ct);
    }

    /// <summary>Joins the caller's unit of work: an archived customer's links end and stay ended if the customer comes back.</summary>
    internal static async Task RevokeForArchivedAsync(AftoryDbContext db, AuditLog audit, Guid customerId, Guid? actor, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var link in await db.CustomerAccessLinks.Where(l => l.CustomerId == customerId && l.RevokedAt == null).ToListAsync(ct))
        {
            Withdraw(audit, link, now, actor, "customer_archived");
        }
    }

    /// <summary>
    /// An encrypted snapshot for passing on without a portal. It cannot be withdrawn or renewed, so it is made on request
    /// only, recorded, and not kept.
    /// </summary>
    public async Task<CustomerSnapshotFile?> ExportAsync(Guid customerId, bool includeSbom, bool includeVex, CancellationToken ct)
    {
        var code = SnapshotSeal.NewFileCode();
        if (await snapshots.SealAsync(customerId, includeSbom, includeVex, null, code, ct) is not { } snapshot)
        {
            return null;
        }

        audit.Add("customer_view.exported", db.CurrentTenantId, objectType: "customer", objectId: customerId.ToString(),
            details: new { sbom = includeSbom, vex = includeVex, files = snapshot.Files, sha256 = snapshot.Sha256 });
        await db.SaveChangesAsync(ct);
        return new(snapshot, code);
    }

    private static void Withdraw(AuditLog audit, CustomerAccessLink link, DateTimeOffset now, Guid? actor, string reason)
    {
        link.RevokedAt = now;
        link.RevokedBy = actor;
        link.RevokedReason = reason;
        // Without it nothing can be sealed for this link again.
        link.SecretProtected = null;
        link.RetryAt = null;
        audit.Add("customer_access.revoked", link.TenantId, objectType: "customer_access_link", objectId: link.Id.ToString(),
            details: new { customerId = link.CustomerId, portalId = link.PortalId, reason });
    }

    private async Task<CustomerAccessLinkView> ViewAsync(CustomerAccessLink link, DateTimeOffset now, CancellationToken ct) =>
        new(link, await db.Users.AsNoTracking().Where(u => u.Id == link.CreatedBy).Select(u => u.DisplayName ?? u.Email).SingleOrDefaultAsync(ct), link.IsActive(now));

    private static CustomerAccessResult<T> Fail<T>(CustomerAccessError error) => new(default, error);
}
