// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using System.Text.Json;

namespace Aftory.Infrastructure.Advisories;

/// <summary>
/// Reads the objects of one array property of a large JSON document one at a time, so a yearly NVD feed (hundreds of
/// megabytes) never sits in memory as a whole. The bytes read are hashed on the way: <see cref="Sha256"/> covers the
/// complete document once <see cref="NextAsync"/> returned null.
/// </summary>
internal sealed class JsonItems(Stream stream, string property, int maxItemBytes, long maxBytes) : IDisposable
{
    private readonly IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private byte[] buffer = new byte[256 * 1024];
    private int length;
    private int position;
    private long total;
    private bool ended;
    private bool named;
    private bool inside;
    private bool done;
    private JsonReaderState state;

    public string? Sha256 { get; private set; }

    /// <summary>The next object as its own bytes; null after the last one, when the rest of the document has been read too.</summary>
    public async Task<byte[]?> NextAsync(CancellationToken ct)
    {
        while (!done)
        {
            byte[]? item;
            try
            {
                if (Step(out item))
                {
                    return item;
                }
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("The document is not complete, valid JSON.", ex);
            }

            if (done)
            {
                break;
            }

            if (ended)
            {
                throw new InvalidDataException($"The document ended inside or before \"{property}\".");
            }

            await FillAsync(ct);
        }

        while (!ended)
        {
            position = length;
            await FillAsync(ct);
        }

        Sha256 ??= Convert.ToHexStringLower(hash.GetHashAndReset());
        return null;
    }

    private async Task FillAsync(CancellationToken ct)
    {
        if (position > 0)
        {
            buffer.AsSpan(position, length - position).CopyTo(buffer);
            length -= position;
            position = 0;
        }

        if (length == buffer.Length)
        {
            if (buffer.Length >= maxItemBytes)
            {
                throw new InvalidDataException($"A record is larger than {maxItemBytes} bytes.");
            }

            Array.Resize(ref buffer, Math.Min(buffer.Length * 2, maxItemBytes));
        }

        var read = await stream.ReadAsync(buffer.AsMemory(length), ct);
        if (read == 0)
        {
            ended = true;
            return;
        }

        total += read;
        if (total > maxBytes)
        {
            throw new InvalidDataException($"The unpacked document is larger than {maxBytes} bytes.");
        }

        hash.AppendData(buffer, length, read);
        length += read;
    }

    /// <summary>Reads on in the buffer: true with an item, false when more bytes are needed or the array ended.</summary>
    private bool Step(out byte[]? item)
    {
        item = null;
        var reader = new Utf8JsonReader(buffer.AsSpan(position, length - position), ended, state);
        while (true)
        {
            var before = reader;
            if (!reader.Read())
            {
                Keep(reader);
                return false;
            }

            if (!inside)
            {
                if (reader.TokenType == JsonTokenType.PropertyName && reader.CurrentDepth == 1)
                {
                    named = reader.ValueTextEquals(property);
                    if (!named)
                    {
                        continue;
                    }
                }
                else if (named)
                {
                    inside = reader.TokenType == JsonTokenType.StartArray;
                    named = false;
                }

                continue;
            }

            if (reader.TokenType == JsonTokenType.EndArray)
            {
                done = true;
                return false;
            }

            var start = (int)reader.TokenStartIndex;
            if (!reader.TrySkip())
            {
                Keep(before); // The object is not complete yet: read it again from its start with more bytes.
                return false;
            }

            item = buffer.AsSpan(position + start, (int)reader.BytesConsumed - start).ToArray();
            Keep(reader);
            return true;
        }
    }

    private void Keep(in Utf8JsonReader reader)
    {
        state = reader.CurrentState;
        position += (int)reader.BytesConsumed;
    }

    public void Dispose() => hash.Dispose();
}
