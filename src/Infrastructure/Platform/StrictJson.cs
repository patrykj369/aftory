// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Runtime.InteropServices;
using System.Text.Json;

namespace Aftory.Infrastructure.Platform;

/// <summary>
/// Reads a document that came from outside (PSCP-194). JSON lets a text hold half of a character pair (<c>"\ud800"</c>);
/// <see cref="JsonDocument"/> takes it and fails only later, when somebody reads that text. Here it is refused at once as
/// what it is, a broken document, with the same <see cref="JsonException"/> as any other.
/// </summary>
public static class StrictJson
{
    public static JsonDocument Parse(ReadOnlyMemory<byte> document, int maxDepth = 64)
    {
        var json = JsonDocument.Parse(document, new JsonDocumentOptions { MaxDepth = maxDepth });
        try
        {
            Check(document.Span, maxDepth);
            return json;
        }
        catch
        {
            json.Dispose();
            throw;
        }
    }

    /// <summary>The same check for a document the framework has already read.</summary>
    public static bool IsBroken(JsonElement document)
    {
        if (document.ValueKind == JsonValueKind.Undefined)
        {
            return true;
        }

        try
        {
            Check(JsonMarshal.GetRawUtf8Value(document), 64);
            return false;
        }
        catch (JsonException)
        {
            return true;
        }
    }

    /// <summary>PostgreSQL has no place for a zero character. Documents may hold one where nobody reads it; a text that would be stored may not.</summary>
    public static bool HasZero(params ReadOnlySpan<string?> texts)
    {
        foreach (var text in texts)
        {
            if (text?.Contains('\0', StringComparison.Ordinal) == true)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The check alone, for a document that something else parses.</summary>
    public static void Check(ReadOnlySpan<byte> document, int maxDepth)
    {
        // Only an escape can write half of a pair: raw bytes like that are not UTF-8, which the parser refuses itself.
        if (document.IndexOf("\\ud"u8) < 0 && document.IndexOf("\\uD"u8) < 0)
        {
            return;
        }

        var reader = new Utf8JsonReader(document, new JsonReaderOptions { MaxDepth = maxDepth });
        while (reader.Read())
        {
            if (reader.TokenType is JsonTokenType.String or JsonTokenType.PropertyName && reader.ValueIsEscaped)
            {
                try
                {
                    _ = reader.GetString();
                }
                catch (InvalidOperationException e)
                {
                    throw new JsonException("A text holds half of a character.", e);
                }
            }
        }
    }
}
