// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using System.Text.Json.Serialization;
using Aftory.Infrastructure.Persistence.Configurations;

namespace Aftory.Infrastructure.Platform;

/// <summary>An enum in a JSON document in the spelling of the API (snake_case), never as a number.</summary>
public sealed class WireSpelling<T> : JsonConverter<T>
    where T : struct, Enum
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        (reader.TokenType == JsonTokenType.String ? SnakeEnumPublic.Parse<T>(reader.GetString()) : null)
            ?? throw new JsonException($"One of {string.Join(", ", Enum.GetValues<T>().Select(SnakeEnumPublic.ToWire))}.");

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(SnakeEnumPublic.ToWire(value));
}
