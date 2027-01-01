// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Collections;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Aftory.Api.Http;

/// <summary>
/// A <c>null</c> inside a list of objects or texts is refused while the request is read (PSCP-194). The types say there is
/// none, the serializer does not check it, and no endpoint has to think of it.
/// </summary>
internal static class NoEmptyEntries
{
    public static void Apply(JsonTypeInfo type)
    {
        if (type is { Kind: JsonTypeInfoKind.Enumerable, ElementType: { IsValueType: false } })
        {
            type.OnDeserialized = static list =>
            {
                if (((IEnumerable)list).Cast<object?>().Any(e => e is null))
                {
                    throw new JsonException("A list holds an empty entry.");
                }
            };
        }
    }
}
