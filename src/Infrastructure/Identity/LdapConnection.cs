// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Formats.Asn1;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Aftory.Infrastructure.Identity;

/// <summary>The directory answered with something other than success, or not in LDAP at all.</summary>
internal sealed class LdapException : Exception
{
    public LdapException(string message, int? resultCode = null) : base(message) => ResultCode = resultCode;

    public LdapException(string message, Exception inner) : base(message, inner)
    {
    }

    public int? ResultCode { get; }
}

internal sealed record LdapEntry(string DistinguishedName, IReadOnlyDictionary<string, IReadOnlyList<byte[]>> Attributes)
{
    public byte[]? Bytes(string attribute) => Attributes.TryGetValue(attribute, out var values) && values.Count > 0 ? values[0] : null;

    public string? Text(string attribute) => Bytes(attribute) is { Length: > 0 } value ? Encoding.UTF8.GetString(value) : null;
}

/// <summary>
/// A search filter, written straight to its wire form. Values never pass through the text form of a filter, so nothing in
/// them needs escaping and nothing in them can change the question.
/// </summary>
internal sealed class LdapFilter
{
    private readonly Action<AsnWriter> _write;

    private LdapFilter(Action<AsnWriter> write) => _write = write;

    public void Write(AsnWriter writer) => _write(writer);

    public static LdapFilter Equal(string attribute, string value) => new(w =>
    {
        using (w.PushSequence(LdapConnection.Context(3, constructed: true)))
        {
            w.WriteOctetString(Encoding.UTF8.GetBytes(attribute));
            w.WriteOctetString(Encoding.UTF8.GetBytes(value));
        }
    });

    public static LdapFilter Present(string attribute) => new(w => w.WriteOctetString(Encoding.UTF8.GetBytes(attribute), LdapConnection.Context(7)));

    public static LdapFilter And(params LdapFilter[] parts) => new(w =>
    {
        using (w.PushSetOf(LdapConnection.Context(0, constructed: true)))
        {
            foreach (var part in parts)
            {
                part.Write(w);
            }
        }
    });

    /// <summary>An extensible match, for the rule with which Active Directory follows groups inside groups.</summary>
    public static LdapFilter Matching(string rule, string attribute, string value) => new(w =>
    {
        using (w.PushSequence(LdapConnection.Context(9, constructed: true)))
        {
            w.WriteOctetString(Encoding.UTF8.GetBytes(rule), LdapConnection.Context(1));
            w.WriteOctetString(Encoding.UTF8.GetBytes(attribute), LdapConnection.Context(2));
            w.WriteOctetString(Encoding.UTF8.GetBytes(value), LdapConnection.Context(3));
        }
    });
}

/// <summary>
/// The few LDAP operations that checking one person needs (RFC 4511): simple bind, "who am I" (RFC 4532) and search, one at
/// a time, always inside TLS with a checked certificate. There is no way to connect without TLS. Every wait is bounded by
/// the caller's cancellation token.
/// </summary>
internal sealed class LdapConnection : IAsyncDisposable
{
    /// <summary>More than any honest answer about one person; a larger one is refused before it is read.</summary>
    private const int MaxMessageBytes = 4 * 1024 * 1024;

    private const int InvalidCredentials = 49;
    private const int SizeLimitExceeded = 4;
    private const string WhoAmIOid = "1.3.6.1.4.1.4203.1.11.3";

    private readonly TcpClient _tcp;
    private readonly SslStream _stream;
    private int _messageId;

    private LdapConnection(TcpClient tcp, SslStream stream)
    {
        _tcp = tcp;
        _stream = stream;
    }

    internal static Asn1Tag Context(int tag, bool constructed = false) => new(TagClass.ContextSpecific, tag, constructed);

    private static Asn1Tag Application(int tag, bool constructed = true) => new(TagClass.Application, tag, constructed);

    /// <summary>Connects and starts TLS at once. <paramref name="trustedRoot"/> is for tests only: an authority to trust instead of the system's.</summary>
    public static async Task<LdapConnection> ConnectAsync(string host, int port, X509Certificate2? trustedRoot, CancellationToken ct)
    {
        var tcp = new TcpClient { NoDelay = true };
        SslStream? stream = null;
        try
        {
            await tcp.ConnectAsync(host, port, ct);
            stream = new SslStream(tcp.GetStream());
            var tls = new SslClientAuthenticationOptions { TargetHost = host };
            if (trustedRoot is not null)
            {
                tls.CertificateChainPolicy = new X509ChainPolicy { TrustMode = X509ChainTrustMode.CustomRootTrust, RevocationMode = X509RevocationMode.NoCheck };
                tls.CertificateChainPolicy.CustomTrustStore.Add(trustedRoot);
            }

            await stream.AuthenticateAsClientAsync(tls, ct);
            return new LdapConnection(tcp, stream);
        }
        catch
        {
            if (stream is not null)
            {
                await stream.DisposeAsync();
            }

            tcp.Dispose();
            throw;
        }
    }

    /// <summary>Whether the directory takes this name and password. An empty password would be an anonymous bind, which succeeds, so it is refused here.</summary>
    public async Task<bool> BindAsync(string name, string password, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(password))
        {
            return false;
        }

        await SendAsync(w =>
        {
            using (w.PushSequence(Application(0)))
            {
                w.WriteInteger(3);
                w.WriteOctetString(Encoding.UTF8.GetBytes(name));
                w.WriteOctetString(Encoding.UTF8.GetBytes(password), Context(0));
            }
        }, ct);
        var (code, diagnostic, _) = ReadResult(await ReceiveAsync(ct), 1);
        return code switch
        {
            0 => true,
            InvalidCredentials => false,
            _ => throw new LdapException($"The directory refused the bind with code {code}: {diagnostic}", code),
        };
    }

    /// <summary>Who the directory says is bound, for example "u:FIRMA\jan".</summary>
    public async Task<string?> WhoAmIAsync(CancellationToken ct)
    {
        await SendAsync(w =>
        {
            using (w.PushSequence(Application(23)))
            {
                w.WriteOctetString(Encoding.ASCII.GetBytes(WhoAmIOid), Context(0));
            }
        }, ct);
        var (code, diagnostic, rest) = ReadResult(await ReceiveAsync(ct), 24);
        if (code != 0)
        {
            throw new LdapException($"The directory does not say who is signed in (code {code}): {diagnostic}", code);
        }

        while (rest.HasData)
        {
            if (rest.PeekTag().HasSameClassAndValue(Context(11)))
            {
                return Encoding.UTF8.GetString(rest.ReadOctetString(Context(11)));
            }

            rest.ReadEncodedValue();
        }

        return null;
    }

    public Task<IReadOnlyList<LdapEntry>> ReadAsync(string distinguishedName, string[] attributes, CancellationToken ct) =>
        SearchAsync(distinguishedName, wholeSubtree: false, LdapFilter.Present("objectClass"), attributes, 1, ct);

    /// <summary>Entries that match, at most <paramref name="limit"/>. References to other directories are not followed.</summary>
    public async Task<IReadOnlyList<LdapEntry>> SearchAsync(string baseName, bool wholeSubtree, LdapFilter filter, string[] attributes, int limit, CancellationToken ct)
    {
        await SendAsync(w =>
        {
            using (w.PushSequence(Application(3)))
            {
                w.WriteOctetString(Encoding.UTF8.GetBytes(baseName));
                w.WriteEnumeratedValue(wholeSubtree ? SearchScope.Subtree : SearchScope.Base);
                w.WriteEnumeratedValue(DereferenceAliases.Never);
                w.WriteInteger(limit);
                w.WriteInteger(10);
                w.WriteBoolean(false);
                filter.Write(w);
                using (w.PushSequence())
                {
                    foreach (var attribute in attributes)
                    {
                        w.WriteOctetString(Encoding.UTF8.GetBytes(attribute));
                    }
                }
            }
        }, ct);

        var entries = new List<LdapEntry>();
        while (true)
        {
            var message = await ReceiveAsync(ct);
            var tag = message.PeekTag();
            if (tag.HasSameClassAndValue(Application(4)))
            {
                if (entries.Count == limit)
                {
                    throw new LdapException("The directory sent more entries than asked for.");
                }

                entries.Add(ReadEntry(message.ReadSequence(Application(4))));
            }
            else if (!tag.HasSameClassAndValue(Application(19)))
            {
                var (code, diagnostic, _) = ReadResult(message, 5);
                return code is 0 or SizeLimitExceeded ? entries : throw new LdapException($"The search failed with code {code}: {diagnostic}", code);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            using var brief = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            await SendAsync(w => w.WriteNull(Application(2, constructed: false)), brief.Token);
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException or InvalidOperationException)
        {
            // Saying goodbye is a courtesy; the connection closes either way.
        }

        await _stream.DisposeAsync();
        _tcp.Dispose();
    }

    private static LdapEntry ReadEntry(AsnReader entry)
    {
        var name = Encoding.UTF8.GetString(entry.ReadOctetString());
        var attributes = new Dictionary<string, IReadOnlyList<byte[]>>(StringComparer.OrdinalIgnoreCase);
        var list = entry.ReadSequence();
        while (list.HasData)
        {
            var attribute = list.ReadSequence();
            var type = Encoding.UTF8.GetString(attribute.ReadOctetString());
            var values = new List<byte[]>();
            var set = attribute.ReadSetOf(skipSortOrderValidation: true);
            while (set.HasData)
            {
                values.Add(set.ReadOctetString());
            }

            attributes[type] = values;
        }

        return new LdapEntry(name, attributes);
    }

    private static (int Code, string Diagnostic, AsnReader Remaining) ReadResult(AsnReader message, int responseTag)
    {
        var tag = Application(responseTag);
        if (!message.PeekTag().HasSameClassAndValue(tag))
        {
            throw new LdapException("The directory answered something that was not asked.");
        }

        var result = message.ReadSequence(tag);
        var code = (int)result.ReadEnumeratedValue<ResultCode>();
        result.ReadOctetString();
        return (code, Encoding.UTF8.GetString(result.ReadOctetString()), result);
    }

    private async Task SendAsync(Action<AsnWriter> operation, CancellationToken ct)
    {
        var writer = new AsnWriter(AsnEncodingRules.BER);
        using (writer.PushSequence())
        {
            writer.WriteInteger(++_messageId);
            operation(writer);
        }

        await _stream.WriteAsync(writer.Encode(), ct);
        await _stream.FlushAsync(ct);
    }

    /// <summary>The next message, past its number. Anything malformed ends the conversation as an <see cref="LdapException"/>.</summary>
    private async Task<AsnReader> ReceiveAsync(CancellationToken ct)
    {
        var bytes = await ReadMessageAsync(ct);
        try
        {
            var message = new AsnReader(bytes, AsnEncodingRules.BER).ReadSequence();
            if (!message.TryReadInt32(out var id) || id != _messageId)
            {
                // Number 0 is the server saying it is about to hang up.
                throw new LdapException("The directory ended the conversation.");
            }

            return message;
        }
        catch (AsnContentException e)
        {
            throw new LdapException("The directory sent a malformed answer.", e);
        }
    }

    private async Task<byte[]> ReadMessageAsync(CancellationToken ct)
    {
        var header = new byte[6];
        await _stream.ReadExactlyAsync(header.AsMemory(0, 2), ct);
        var (length, prefix) = ((int)header[1], 2);
        if (header[0] != 0x30)
        {
            throw new LdapException("This server does not speak LDAP.");
        }

        if (length >= 0x80)
        {
            var octets = length & 0x7F;
            if (octets is 0 or > 4)
            {
                throw new LdapException("The directory sent a malformed answer.");
            }

            await _stream.ReadExactlyAsync(header.AsMemory(2, octets), ct);
            var value = 0L;
            for (var i = 0; i < octets; i++)
            {
                value = (value << 8) | header[2 + i];
            }

            if (value > MaxMessageBytes)
            {
                throw new LdapException("The directory sent an answer that is too long.");
            }

            (length, prefix) = ((int)value, 2 + octets);
        }

        var message = new byte[prefix + length];
        header.AsSpan(0, prefix).CopyTo(message);
        await _stream.ReadExactlyAsync(message.AsMemory(prefix), ct);
        return message;
    }

    private enum SearchScope
    {
        Base = 0,
        Subtree = 2,
    }

    private enum DereferenceAliases
    {
        Never = 0,
    }

    private enum ResultCode
    {
        Success = 0,
    }
}
