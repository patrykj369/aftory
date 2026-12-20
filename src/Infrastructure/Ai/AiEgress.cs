// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Sockets;
using Aftory.Domain.Ai;

namespace Aftory.Infrastructure.Ai;

/// <summary>
/// Where an AI adapter may connect (docs/72 §3, T-AI-05). The address is checked after DNS, on the address the socket
/// actually connects to, so a name that later resolves elsewhere (DNS rebinding) gets nowhere. Never: link-local (cloud
/// metadata), unspecified, multicast. Local adapters: only the operator's own networks (<c>Ai:LocalNetworks</c>, by
/// default this machine). External adapters: only public addresses.
/// </summary>
public sealed class AiNetworkPolicy
{
    private static readonly (IPAddress Net, int Bits)[] NotPublic =
    [
        .. new[]
        {
            "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12", "192.0.0.0/24", "192.168.0.0/16",
            "198.18.0.0/15", "224.0.0.0/4", "240.0.0.0/4", "::/128", "::1/128", "fc00::/7", "fe80::/10", "ff00::/8",
        }.Select(c => Cidr(c)!.Value),
    ];

    private static readonly (IPAddress Net, int Bits)[] Never =
        [.. new[] { "0.0.0.0/8", "169.254.0.0/16", "224.0.0.0/4", "240.0.0.0/4", "::/128", "fe80::/10", "ff00::/8" }.Select(c => Cidr(c)!.Value)];

    public static readonly string[] DefaultLocalNetworks = ["127.0.0.0/8", "::1/128"];

    private readonly (IPAddress Net, int Bits)[] _local;

    public AiNetworkPolicy(IEnumerable<string>? localNetworks)
    {
        var given = localNetworks?.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).ToList();
        var networks = given is { Count: > 0 } ? given : [.. DefaultLocalNetworks];
        var parsed = networks.Select(n => (Text: n, Cidr: Cidr(n))).ToList();
        Problems = [.. parsed.Where(p => p.Cidr is null).Select(p => $"localNetworks: '{p.Text}' is not a network like 10.0.0.0/8")];
        _local = [.. parsed.Where(p => p.Cidr is not null).Select(p => p.Cidr!.Value)];
    }

    public IReadOnlyList<string> Problems { get; }

    /// <summary>Why the address is refused for an adapter at <paramref name="location"/>, or null.</summary>
    public string? Refuse(IPAddress address, AiProviderLocation location)
    {
        var ip = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        if (Never.Any(n => Contains(n, ip)))
        {
            return "address_never_allowed";
        }

        if (location == AiProviderLocation.Local)
        {
            return _local.Any(n => Contains(n, ip)) ? null : "address_not_in_local_networks";
        }

        return NotPublic.Any(n => Contains(n, ip)) ? "address_not_public" : null;
    }

    public static (IPAddress Net, int Bits)? Cidr(string text)
    {
        var slash = text.IndexOf('/', StringComparison.Ordinal);
        if (!IPAddress.TryParse(slash < 0 ? text : text[..slash], out var net))
        {
            return null;
        }

        var max = net.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        if (slash < 0)
        {
            return (net, max);
        }

        return int.TryParse(text[(slash + 1)..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var bits)
            && bits >= 0 && bits <= max
            ? (net, bits)
            : null;
    }

    private static bool Contains((IPAddress Net, int Bits) network, IPAddress ip)
    {
        if (network.Net.AddressFamily != ip.AddressFamily)
        {
            return false;
        }

        var a = network.Net.GetAddressBytes();
        var b = ip.GetAddressBytes();
        var full = network.Bits / 8;
        for (var i = 0; i < full; i++)
        {
            if (a[i] != b[i])
            {
                return false;
            }
        }

        var rest = network.Bits % 8;
        if (rest == 0)
        {
            return true;
        }

        var mask = (byte)(0xFF << (8 - rest));
        return (a[full] & mask) == (b[full] & mask);
    }
}

/// <summary>A connection the network policy refused; the adapter reports it as a permanent failure, never retried.</summary>
public sealed class AiEgressException(string message) : IOException(message);

/// <summary>
/// HTTP handlers for AI adapters: no redirects (a redirect could lead anywhere, with the key), no proxy (the checked
/// address must be the one connected to), every connection checked by <see cref="AiNetworkPolicy"/>. Tests replace
/// the handler with a recording fake.
/// </summary>
public sealed class AiTransport(Func<AiProviderProfile, HttpMessageHandler?>? handlerFor = null)
{
    public HttpMessageHandler Create(AiProviderProfile profile, AiNetworkPolicy policy) =>
        handlerFor?.Invoke(profile) ?? Guarded(profile.EffectiveLocation, policy);

    public static SocketsHttpHandler Guarded(AiProviderLocation location, AiNetworkPolicy policy) => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        ConnectTimeout = TimeSpan.FromSeconds(10),
        ConnectCallback = async (context, ct) =>
        {
            var host = context.DnsEndPoint.Host;
            var addresses = IPAddress.TryParse(host.Trim('[', ']'), out var literal) ? [literal] : await Dns.GetHostAddressesAsync(host, ct);
            var allowed = addresses.Where(a => policy.Refuse(a, location) is null).ToList();
            if (allowed.Count == 0)
            {
                throw new AiEgressException(
                    $"The AI adapter's address is not allowed ({policy.Refuse(addresses.FirstOrDefault() ?? IPAddress.None, location) ?? "no address"}).");
            }

            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(allowed[0], context.DnsEndPoint.Port), ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    };
}
