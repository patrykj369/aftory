// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Environments;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Environments;

/// <summary>A component and its versions as a person writes them: the key in the dictionary, and a range or a list.</summary>
public sealed record ComponentRangeInput(string? ComponentKey, string? From, string? Below, IReadOnlyList<string>? Versions);

/// <summary>Turns what a person wrote into a rule, the same way for conditions of known issues and for what releases need.</summary>
public sealed class ComponentRangeResolver(IReadOnlyDictionary<string, EnvironmentComponent> components)
{
    public static async Task<ComponentRangeResolver> ReadAsync(AftoryDbContext db, CancellationToken ct) =>
        new(await db.EnvironmentComponents.AsNoTracking().Where(c => c.RemovedAt == null).ToDictionaryAsync(c => c.Key, StringComparer.Ordinal, ct));

    /// <summary>Null after a mistake, which goes to <paramref name="errors"/> under the field <paramref name="at"/>.</summary>
    /// <remarks>
    /// <paramref name="stored"/> are the ranges the previous revision holds here. One that comes back unchanged stays as it is, also when its component was
    /// taken off the dictionary or compares versions in another way now, so that an unrelated change can still be saved.
    /// </remarks>
    public ComponentRange? Resolve(ComponentRangeInput? input, string at, Dictionary<string, string> errors, IEnumerable<ComponentRange>? stored = null)
    {
        static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        List<string>? versions = input?.Versions is { Count: > 0 } given ? [.. given.Select(v => v?.Trim() ?? "").Distinct(StringComparer.Ordinal)] : null;
        if (input is not null && stored?.FirstOrDefault(s => s.Key == input.ComponentKey?.Trim() && s.From == Text(input.From) && s.Below == Text(input.Below)
            && (s.Versions ?? []).ToHashSet(StringComparer.Ordinal).SetEquals(versions ?? [])) is { } same)
        {
            return same;
        }

        if (input is null || !components.TryGetValue(input.ComponentKey?.Trim() ?? "", out var component))
        {
            errors[$"{at}.componentKey"] = "Not on the dictionary of environment components.";
            return null;
        }

        var range = new ComponentRange(component.Id, component.Key, component.Name, Text(input.From), Text(input.Below), versions);
        if (range.Range().Problem(component.Comparison) is { } problem)
        {
            errors[$"{at}.range"] = problem;
            return null;
        }

        return range;
    }
}
