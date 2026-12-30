// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Collections.Concurrent;
using System.Formats.Asn1;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Aftory.IntegrationTests;

/// <summary>
/// A domain controller of "firma.test" as far as Aftory needs one: LDAP over TLS with a certificate of its own authority,
/// binds, "who am I" and the searches Aftory sends. It answers in the shapes that a Samba Active Directory was seen to use
/// (docs/105 §8), and understands only the exact filters Aftory writes, so a changed question fails a test.
/// </summary>
internal sealed class FakeDomainController : IAsyncDisposable
{
    public const string Domain = "firma.test";
    private const string BaseName = "DC=firma,DC=test";

    public sealed record Person(string Account, string Password, Guid Id, string? DisplayName, string? Mail, string[] Groups, string NetBios = "FIRMA", string? PrincipalName = null);

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly SslServerAuthenticationOptions _tls;

    public FakeDomainController(string certificateName = "localhost")
    {
        using var rootKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var root = new CertificateRequest("CN=Firma Test CA", rootKey, HashAlgorithmName.SHA256);
        root.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        var (from, to) = (DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(2));
        Root = root.CreateSelfSigned(from, to);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={certificateName}", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(certificateName);
        request.CertificateExtensions.Add(names.Build());
        using var issued = request.Create(Root, from, to, [1, 2, 3, 4]);
        _tls = new SslServerAuthenticationOptions { ServerCertificate = X509CertificateLoader.LoadPkcs12(issued.CopyWithPrivateKey(key).Export(X509ContentType.Pfx), null) };
        _listener.Start();
        _ = AcceptAsync();
    }

    public X509Certificate2 Root { get; }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>By account name in lower case.</summary>
    public ConcurrentDictionary<string, Person> People { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Names of all binds that arrived, in order.</summary>
    public ConcurrentQueue<string> Binds { get; } = new();

    /// <summary>Bytes to answer a bind with instead of LDAP.</summary>
    public byte[]? Garbage { get; set; }

    public Person Add(string account, string password, string? mail = null, params string[] groups)
    {
        var person = new Person(account, password, Guid.NewGuid(), $"Domain {account}", mail, groups);
        People[account] = person;
        return person;
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                _ = ServeAsync(client);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // Stopped.
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                await using var stream = new SslStream(client.GetStream());
                await stream.AuthenticateAsServerAsync(_tls, _stop.Token);
                Person? bound = null;
                while (await ReadAsync(stream) is { } message)
                {
                    var request = new AsnReader(message, AsnEncodingRules.BER).ReadSequence();
                    Assert.True(request.TryReadInt32(out var id));
                    switch (request.PeekTag().TagValue)
                    {
                        case 0 when Garbage is { } garbage:
                            await stream.WriteAsync(garbage, _stop.Token);
                            return;
                        case 0:
                            bound = Bind(request.ReadSequence(Application(0)));
                            await SendResultAsync(stream, id, 1, bound is null ? 49 : 0);
                            break;
                        case 23:
                            await SendAsync(stream, id, w =>
                            {
                                using (w.PushSequence(Application(24)))
                                {
                                    WriteResult(w, 0);
                                    w.WriteOctetString(Encoding.UTF8.GetBytes(bound is null ? "" : $"u:{bound.NetBios}\\{bound.Account}"), new Asn1Tag(TagClass.ContextSpecific, 11));
                                }
                            });
                            break;
                        case 3:
                            foreach (var (name, attributes) in Search(request.ReadSequence(Application(3)), bound))
                            {
                                await SendAsync(stream, id, w => WriteEntry(w, name, attributes));
                            }

                            // Active Directory points at its other partitions at the end of a search from the top.
                            await SendAsync(stream, id, w =>
                            {
                                using (w.PushSequence(Application(19)))
                                {
                                    w.WriteOctetString("ldaps://ForestDnsZones.firma.test/DC=ForestDnsZones,DC=firma,DC=test"u8);
                                }
                            });
                            await SendResultAsync(stream, id, 5, 0);
                            break;
                        default:
                            return;
                    }
                }
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or System.Security.Authentication.AuthenticationException)
            {
                // The client left, or refused the certificate.
            }
        }
    }

    private Person? Bind(AsnReader bind)
    {
        Assert.True(bind.TryReadInt32(out var version));
        Assert.Equal(3, version);
        var name = Encoding.UTF8.GetString(bind.ReadOctetString());
        var password = Encoding.UTF8.GetString(bind.ReadOctetString(new Asn1Tag(TagClass.ContextSpecific, 0)));
        Binds.Enqueue(name);
        // A directory takes an empty password for an anonymous bind and says yes; Aftory must never get this far.
        Assert.NotEqual("", password);
        var account = name.Contains('\\', StringComparison.Ordinal) ? name.Split('\\')[1] : name.Split('@')[0];
        return People.TryGetValue(account, out var person) && person.Password == password ? person : null;
    }

    private static IEnumerable<(string Name, Dictionary<string, byte[]> Attributes)> Search(AsnReader search, Person? bound)
    {
        var from = Encoding.UTF8.GetString(search.ReadOctetString());
        search.ReadEncodedValue();
        search.ReadEncodedValue();
        search.ReadEncodedValue();
        search.ReadEncodedValue();
        search.ReadEncodedValue();
        var filter = Filter(search);
        if (from.Length == 0 && filter == "(objectClass=*)")
        {
            yield return ("", new() { ["defaultNamingContext"] = Utf8(BaseName), ["configurationNamingContext"] = Utf8($"CN=Configuration,{BaseName}") });
        }
        else if (from == $"CN=Partitions,CN=Configuration,{BaseName}")
        {
            if (filter == $"(&(nCName={BaseName})(nETBIOSName=FIRMA))")
            {
                yield return ($"CN=FIRMA,{from}", new() { ["nETBIOSName"] = Utf8("FIRMA") });
            }
        }
        else if (bound is not null && from == BaseName && filter == $"(&(objectClass=user)(sAMAccountName={bound.Account}))")
        {
            var attributes = new Dictionary<string, byte[]> { ["objectGUID"] = bound.Id.ToByteArray() };
            if (bound.DisplayName is not null)
            {
                attributes["displayName"] = Utf8(bound.DisplayName);
            }

            if (bound.Mail is not null)
            {
                attributes["mail"] = Utf8(bound.Mail);
            }

            attributes["userPrincipalName"] = Utf8(bound.PrincipalName ?? $"{bound.Account}@{Domain}");

            yield return (DistinguishedName(bound), attributes);
        }
        else if (bound is not null && from == BaseName && filter == $"(&(objectClass=group)(member:1.2.840.113556.1.4.1941:={DistinguishedName(bound)}))")
        {
            foreach (var group in bound.Groups)
            {
                yield return ($"CN={group},CN=Users,{BaseName}", new() { ["sAMAccountName"] = Utf8(group) });
            }
        }
        else
        {
            Assert.Fail($"Unexpected search from \"{from}\" with {filter}");
        }
    }

    private static string DistinguishedName(Person person) => $"CN={person.DisplayName ?? person.Account},CN=Users,{BaseName}";

    private static string Filter(AsnReader reader)
    {
        var tag = reader.PeekTag();
        switch (tag.TagValue)
        {
            case 0:
                var parts = reader.ReadSetOf(skipSortOrderValidation: true, tag);
                var text = new StringBuilder("(&");
                while (parts.HasData)
                {
                    text.Append(Filter(parts));
                }

                return text.Append(')').ToString();
            case 3:
                var equal = reader.ReadSequence(tag);
                return $"({Encoding.UTF8.GetString(equal.ReadOctetString())}={Encoding.UTF8.GetString(equal.ReadOctetString())})";
            case 7:
                return $"({Encoding.UTF8.GetString(reader.ReadOctetString(tag))}=*)";
            default:
                var match = reader.ReadSequence(tag);
                var rule = Encoding.UTF8.GetString(match.ReadOctetString(new Asn1Tag(TagClass.ContextSpecific, 1)));
                var attribute = Encoding.UTF8.GetString(match.ReadOctetString(new Asn1Tag(TagClass.ContextSpecific, 2)));
                return $"({attribute}:{rule}:={Encoding.UTF8.GetString(match.ReadOctetString(new Asn1Tag(TagClass.ContextSpecific, 3)))})";
        }
    }

    private static byte[] Utf8(string value) => Encoding.UTF8.GetBytes(value);

    private static Asn1Tag Application(int tag) => new(TagClass.Application, tag, true);

    private static void WriteEntry(AsnWriter w, string name, Dictionary<string, byte[]> attributes)
    {
        using (w.PushSequence(Application(4)))
        {
            w.WriteOctetString(Utf8(name));
            using (w.PushSequence())
            {
                foreach (var (type, value) in attributes)
                {
                    using (w.PushSequence())
                    {
                        w.WriteOctetString(Utf8(type));
                        using (w.PushSetOf())
                        {
                            w.WriteOctetString(value);
                        }
                    }
                }
            }
        }
    }

    private enum Code
    {
        Success = 0,
    }

    private static void WriteResult(AsnWriter w, int code)
    {
        w.WriteEnumeratedValue((Code)code);
        w.WriteOctetString([]);
        w.WriteOctetString(code == 0 ? [] : "80090308: LdapErr: DSID-0C09044E, data 52e"u8);
    }

    private Task SendResultAsync(SslStream stream, int id, int tag, int code) => SendAsync(stream, id, w =>
    {
        using (w.PushSequence(Application(tag)))
        {
            WriteResult(w, code);
        }
    });

    private async Task SendAsync(SslStream stream, int id, Action<AsnWriter> operation)
    {
        var w = new AsnWriter(AsnEncodingRules.BER);
        using (w.PushSequence())
        {
            w.WriteInteger(id);
            operation(w);
        }

        await stream.WriteAsync(w.Encode(), _stop.Token);
    }

    /// <summary>One message; null when the client is gone. Lengths over 127 bytes come in the long form.</summary>
    private async Task<byte[]?> ReadAsync(SslStream stream)
    {
        var header = new byte[6];
        if (await stream.ReadAtLeastAsync(header.AsMemory(0, 2), 2, throwOnEndOfStream: false, _stop.Token) < 2)
        {
            return null;
        }

        var (length, prefix) = ((int)header[1], 2);
        if (length > 0x80)
        {
            prefix += length & 0x7F;
            await stream.ReadExactlyAsync(header.AsMemory(2, prefix - 2), _stop.Token);
            length = header.AsSpan(2, prefix - 2).ToArray().Aggregate(0, (sum, octet) => (sum << 8) | octet);
        }

        var message = new byte[prefix + length];
        header.AsSpan(0, prefix).CopyTo(message);
        await stream.ReadExactlyAsync(message.AsMemory(prefix), _stop.Token);
        return message;
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Dispose();
        _stop.Dispose();
        Root.Dispose();
    }
}
