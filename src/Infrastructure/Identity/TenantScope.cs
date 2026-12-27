// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.Infrastructure.Identity;

/// <summary>Per-request tenant scope. Set once, after the membership has been verified.</summary>
/// <remarks>
/// The scope also drives the database session: every command runs with <c>aftory.tenant_id</c> set to
/// <see cref="TenantId"/>, and row-level security admits only that tenant's rows (docs/17 §2). Work that must see all
/// tenants opens <see cref="CrossTenant"/> for exactly as long as it needs; the call sites are listed in docs/17 §2
/// and pinned by a test, so a new one is a reviewed decision.
/// </remarks>
public sealed class TenantScope : ITenantScope
{
    private int _crossTenant;
    private int _wholeOrganisation;
    private IReadOnlyList<Guid>? _products;

    public Guid? TenantId { get; private set; }

    public bool IsCrossTenant => _crossTenant > 0;

    /// <summary>The products the member is limited to (PSCP-149); null: none, or inside <see cref="WholeOrganisation"/>.</summary>
    public IReadOnlyList<Guid>? Products => _wholeOrganisation > 0 ? null : _products;

    public void Enter(Guid tenantId)
    {
        if (TenantId is { } current && current != tenantId)
        {
            throw new InvalidOperationException("The tenant scope of a request cannot change once set.");
        }

        TenantId = tenantId;
    }

    /// <summary>
    /// Limits the unit of work to these products, right after <see cref="Enter"/> and for the rest of its life; null limits
    /// nothing. From here on both the query filters and the database hide everything else (docs/104).
    /// </summary>
    public void LimitTo(IReadOnlyList<Guid>? products)
    {
        if (_products is not null && !ProductLimits.Same(_products, products))
        {
            throw new InvalidOperationException("The product limit of a unit of work cannot change once set.");
        }

        _products = products is { Count: 0 } ? throw new ArgumentException("A limit names at least one product.", nameof(products)) : products;
    }

    /// <summary>
    /// Lifts the product limit until the returned handle is disposed, for a step whose answer tells the member nothing about
    /// other products. The call sites are pinned by a test and explained in docs/104 §4.
    /// </summary>
    public IDisposable WholeOrganisation()
    {
        _wholeOrganisation++;
        return new Section(() => _wholeOrganisation--);
    }

    /// <summary>Admits every tenant's rows until the returned handle is disposed. The EF query filters stay on.</summary>
    public IDisposable CrossTenant()
    {
        _crossTenant++;
        return new Section(() => _crossTenant--);
    }

    private sealed class Section(Action leave) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;
                leave();
            }
        }
    }
}

public static class CrossTenantScopes
{
    /// <summary>A DI scope that admits every tenant's rows for its whole life: background sweeps that pick work for all tenants.</summary>
    public static AsyncServiceScope CreateCrossTenantScope(this IServiceScopeFactory scopes)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        var scope = scopes.CreateAsyncScope();
        _ = scope.ServiceProvider.GetRequiredService<TenantScope>().CrossTenant();
        return scope;
    }

    public static AsyncServiceScope CreateCrossTenantScope(this IServiceProvider services) =>
        services.GetRequiredService<IServiceScopeFactory>().CreateCrossTenantScope();
}
