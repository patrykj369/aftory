// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Domain.Identity;

/// <summary>Marks data owned by exactly one tenant. Every such table has tenant_id in its key (ADR-007).</summary>
public interface ITenantOwned
{
    Guid TenantId { get; }
}

/// <summary>
/// The tenant of the current unit of work, resolved by the server from a verified membership or
/// integration credential, never from a request payload. Null means "no tenant": tenant-owned
/// queries then return nothing (fail closed).
/// </summary>
public interface ITenantScope
{
    Guid? TenantId { get; }

    /// <summary>
    /// True inside an explicit cross-tenant section (<c>TenantScope.CrossTenant()</c>): a background sweep picking work
    /// for all tenants, or the few lookups that learn the tenant (memberships of the signed-in user, invitation and
    /// integration token). The database's row-level security admits every tenant only then (docs/17 §2).
    /// </summary>
    bool IsCrossTenant { get; }

    /// <summary>
    /// The only products the current member may see and change (PSCP-149, docs/104); null when nothing limits them, as in
    /// background work. The database's <c>product_scope</c> policies hold it as well.
    /// </summary>
    IReadOnlyList<Guid>? Products { get; }
}
