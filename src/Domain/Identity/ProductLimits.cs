// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Domain.Identity;

/// <summary>Rules of a member's limit to chosen products (PSCP-149, docs/104). Null always means "all products"; an empty list is never stored.</summary>
public static class ProductLimits
{
    public const int MaxProducts = 200;

    /// <summary>The limit that holds for these roles: an administrator manages the limits, so none holds for them.</summary>
    public static IReadOnlyList<Guid>? Effective(Role roles, IReadOnlyCollection<Guid>? products) =>
        products is not { Count: > 0 } || roles.HasFlag(Role.Administrator) ? null : [.. products.Distinct().Order()];

    /// <summary>What is wrong with a limit somebody wants to give; null when nothing is.</summary>
    public static string? Problem(Role roles, IReadOnlyCollection<Guid>? products) => products switch
    {
        null => null,
        { Count: 0 } => "Name at least one product, or leave the field out for all products.",
        { Count: > MaxProducts } => $"At most {MaxProducts} products.",
        _ when roles.HasFlag(Role.Administrator) => "An administrator always sees every product.",
        _ => null,
    };

    /// <summary>Whether a member with this limit may learn about the product.</summary>
    public static bool Admits(IReadOnlyCollection<Guid>? limit, Guid product) => limit is null || limit.Contains(product);

    public static bool Same(IReadOnlyCollection<Guid>? a, IReadOnlyCollection<Guid>? b) =>
        a is null || b is null ? a is null && b is null : a.Order().SequenceEqual(b.Order());
}
