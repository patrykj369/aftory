// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Api.Auth;

/// <summary>The verified member of the current request: set only by <see cref="TenantAccess"/>.</summary>
internal sealed class MemberContext
{
    public Guid TenantId { get; private set; }
    public Guid UserId { get; private set; }
    public Role Roles { get; private set; }

    /// <summary>The only products the member may see (PSCP-149); null: all of them. The queries are limited already; this is for what must not be shown at all.</summary>
    public IReadOnlyList<Guid>? Products { get; private set; }

    public bool IsSet { get; private set; }

    public void Set(Guid tenantId, Guid userId, Role roles, IReadOnlyList<Guid>? products)
    {
        TenantId = tenantId;
        UserId = userId;
        Roles = roles;
        Products = products;
        IsSet = true;
    }
}
