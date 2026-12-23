// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.CustomerAccess;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.CustomerAccess;

/// <summary>The operator's switch for customer views (docs/84 §2). Off: no link opens anything and none can be made.</summary>
public sealed class CustomerViewOptions
{
    public bool Enabled { get; init; }

    /// <summary>Requests one client address may make in a minute, counted in memory per API instance.</summary>
    public int RequestsPerAddressPerMinute { get; init; } = 60;
}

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

/// <summary>A new link: <see cref="Code"/> is in this answer only.</summary>
public sealed record IssuedCustomerAccessLink(CustomerAccessLinkView View, string Code);

public enum CustomerEntry
{
    Entered,
    /// <summary>No such code. Says nothing about whose it might be.</summary>
    Unknown,
    /// <summary>A real code that no longer works: expired, withdrawn or its customer archived.</summary>
    Ended,
}

/// <summary>
/// Links to the customer view (PSCP-103, docs/84). Making, listing and withdrawing run in the member's organisation. The
/// lookup of a presented code runs before the organisation is known, so it is the one cross-tenant read here, by SHA-256 only.
/// </summary>
public sealed class CustomerAccessService(AftoryDbContext db, TenantScope scope, AuditLog audit, IClock clock, CustomerViewOptions options)
{
    private static readonly TimeSpan TouchInterval = TimeSpan.FromMinutes(1);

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

        var code = CustomerAccessRules.Create();
        var link = new CustomerAccessLink
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenant,
            CustomerId = customerId,
            Label = trimmed,
            CodeHash = CustomerAccessRules.Hash(code),
            Prefix = CustomerAccessRules.PrefixOf(code),
            IncludeSbom = includeSbom,
            IncludeVex = includeVex,
            CreatedAt = now,
            CreatedBy = actor,
            ExpiresAt = now.AddDays(days),
        };
        db.CustomerAccessLinks.Add(link);
        audit.Add("customer_access.created", tenant, objectType: "customer_access_link", objectId: link.Id.ToString(),
            details: new { customerId, prefix = link.Prefix, expiresAt = link.ExpiresAt, sbom = includeSbom, vex = includeVex });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(new(await ViewAsync(link, now, ct), code), CustomerAccessError.None);
    }

    /// <summary>Withdraws a link from the next request on. Withdrawing twice changes nothing.</summary>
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
    /// Checks a presented code and enters its organisation. Everything read afterwards must still be narrowed to
    /// <see cref="CustomerAccessLink.CustomerId"/>: row-level security separates organisations, not customers.
    /// </summary>
    public async Task<(CustomerEntry Entry, CustomerAccessLink? Link)> EnterAsync(string? code, CancellationToken ct)
    {
        if (!options.Enabled || !CustomerAccessRules.LooksValid(code))
        {
            return (CustomerEntry.Unknown, null);
        }

        var hash = CustomerAccessRules.Hash(code!);
        CustomerAccessLink? link;
        using (scope.CrossTenant())
        {
            link = await db.CustomerAccessLinks.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(l => l.CodeHash == hash, ct);
        }

        if (link is null)
        {
            return (CustomerEntry.Unknown, null);
        }

        scope.Enter(link.TenantId);
        var reason = link.RevokedAt is not null ? "revoked" : link.ExpiresAt <= clock.UtcNow ? "expired" : null;
        if (reason is null)
        {
            return (CustomerEntry.Entered, link);
        }

        await audit.AppendAsync("customer_access.denied", link.TenantId, AuditOutcome.Denied, "customer_access_link", link.Id.ToString(),
            new { reason, prefix = link.Prefix }, ct: ct);
        return (CustomerEntry.Ended, null);
    }

    /// <summary>Records what a link was used for: every opening and every file.</summary>
    public async Task RecordUseAsync(CustomerAccessLink link, string action, object? details, CancellationToken ct)
    {
        var now = clock.UtcNow;
        audit.Add(action, link.TenantId, objectType: "customer_access_link", objectId: link.Id.ToString(),
            details: new { customerId = link.CustomerId, prefix = link.Prefix, details });
        await db.SaveChangesAsync(ct);
        // A plain UPDATE: a lost stamp is harmless, the audit row above is the record.
        await db.CustomerAccessLinks.Where(l => l.Id == link.Id && (l.LastUsedAt == null || l.LastUsedAt < now - TouchInterval))
            .ExecuteUpdateAsync(u => u.SetProperty(l => l.LastUsedAt, now), ct);
    }

    private static void Withdraw(AuditLog audit, CustomerAccessLink link, DateTimeOffset now, Guid? actor, string reason)
    {
        link.RevokedAt = now;
        link.RevokedBy = actor;
        link.RevokedReason = reason;
        audit.Add("customer_access.revoked", link.TenantId, objectType: "customer_access_link", objectId: link.Id.ToString(),
            details: new { customerId = link.CustomerId, prefix = link.Prefix, reason });
    }

    private async Task<CustomerAccessLinkView> ViewAsync(CustomerAccessLink link, DateTimeOffset now, CancellationToken ct) =>
        new(link, await db.Users.AsNoTracking().Where(u => u.Id == link.CreatedBy).Select(u => u.DisplayName ?? u.Email).SingleOrDefaultAsync(ct), link.IsActive(now));

    private static CustomerAccessResult<T> Fail<T>(CustomerAccessError error) => new(default, error);
}
