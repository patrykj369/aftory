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
}
