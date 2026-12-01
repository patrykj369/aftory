// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using System.Text.Json;

namespace Aftory.Api.Http;

/// <summary>Opaque keyset cursors: base64url of a small JSON array. Clients must not build them.</summary>
internal static class Cursor
{
    private const int MaxLength = 700;

    public static string Encode(params string[] parts) =>
        Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(parts)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string[]? Decode(string? cursor, int parts)
    {
        if (cursor is null || cursor.Length > MaxLength)
        {
            return null;
        }

        try
        {
            var b64 = cursor.Replace('-', '+').Replace('_', '/');
            b64 = b64.PadRight(b64.Length + ((4 - (b64.Length % 4)) % 4), '=');
            var values = JsonSerializer.Deserialize<string[]>(Encoding.UTF8.GetString(Convert.FromBase64String(b64)));
            return values is { Length: var n } && n == parts && values.All(v => v is not null) ? values : null;
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return null;
        }
    }
}
