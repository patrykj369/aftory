// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Aftory.Api.Http;

/// <summary>
/// A <c>null</c> inside a list of objects or texts is refused while the request is read (PSCP-194). The types say there is
/// none, the serializer does not check it, and no endpoint has to think of it. An endpoint that names the empty entry
/// itself declares the list with <c>?</c> on its entries and gets it as sent.
/// </summary>
internal static class NoEmptyEntries
{
    public static void Apply(JsonTypeInfo type)
    {
        if (type.Kind != JsonTypeInfoKind.Object)
        {
            return;
        }

        var nullability = new NullabilityInfoContext();
        List<Func<object, object?>> lists = [.. type.Properties
            .Where(p => p.Get is not null && p.AttributeProvider is PropertyInfo property && Promises(nullability.Create(property)))
            .Select(p => p.Get!)];
        if (lists.Count == 0)
        {
            return;
        }

        type.OnDeserialized = body =>
        {
            if (lists.Any(get => get(body) is IEnumerable list && list.Cast<object?>().Any(e => e is null)))
            {
                throw new JsonException("A list holds an empty entry.");
            }
        };
    }

    /// <summary>A list whose entries are declared as never null.</summary>
    private static bool Promises(NullabilityInfo declared)
    {
        if (declared.Type == typeof(string) || !declared.Type.IsAssignableTo(typeof(IEnumerable)))
        {
            return false;
        }

        var entry = declared.ElementType ?? (declared.GenericTypeArguments is [var only] ? only : null);
        return entry is { Type.IsValueType: false, ReadState: NullabilityState.NotNull };
    }
}
