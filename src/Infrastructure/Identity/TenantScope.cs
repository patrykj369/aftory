// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Infrastructure.Identity;

/// <summary>Per-request tenant scope. Set once, after the membership has been verified.</summary>
public sealed class TenantScope : ITenantScope
{
    public Guid? TenantId { get; private set; }

    public void Enter(Guid tenantId)
    {
        if (TenantId is { } current && current != tenantId)
        {
            throw new InvalidOperationException("The tenant scope of a request cannot change once set.");
        }

        TenantId = tenantId;
    }
}
