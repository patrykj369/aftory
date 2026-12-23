// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Aftory.Infrastructure.CustomerAccess;

/// <summary>
/// Where the customer portal stands (section <c>CustomerPortal</c>, docs/84 §2). Set by the operator. Without an address no
/// link can be made and nothing is sent; encrypted files work without it.
/// </summary>
public sealed class CustomerPortalOptions
{
    public const int MinTokenLength = 32;

    /// <summary>The portal's public address, e.g. https://kunden.example.com. Links start with it and Aftory sends to it.</summary>
    public string Url { get; init; } = "";

    /// <summary>The same value as on the portal. It lets its holder put and remove encrypted snapshots there, nothing else.</summary>
    public string Token { get; init; } = "";

    /// <summary>Allows a plain http address, for a test on one machine. Browsers decrypt only on https and localhost.</summary>
    public bool AllowHttp { get; init; }

    /// <summary>How old a snapshot may get before the next one is sent.</summary>
    public double RefreshMinutes { get; init; } = 60;

    public int TimeoutSeconds { get; init; } = 60;

    public bool Enabled => Url.Trim().Length > 0;

    /// <summary>The address without a trailing slash.</summary>
    public string Root => Url.Trim().TrimEnd('/');

    /// <summary>A half-made setting stops the start instead of failing with the first link.</summary>
    public CustomerPortalOptions Validated()
    {
        if (!Enabled)
        {
            return this;
        }

        if (!Uri.TryCreate(Root, UriKind.Absolute, out var url) || url.UserInfo.Length > 0 || url.Query.Length > 0 || url.Fragment.Length > 0
            || !(url.Scheme == Uri.UriSchemeHttps || (AllowHttp && url.Scheme == Uri.UriSchemeHttp)))
        {
            throw new InvalidOperationException("CustomerPortal:Url must be the https address of the customer portal, without a query (docs/84 §2).");
        }

        if (Token.Length < MinTokenLength || Token.Any(c => c is <= ' ' or > '~'))
        {
            throw new InvalidOperationException($"CustomerPortal:Token must be the portal's token, at least {MinTokenLength} characters (docs/84 §2).");
        }

        return this;
    }

    /// <summary>What a person passes on. The part behind the # never reaches a server: the slot and the key (docs/84 §4).</summary>
    public string LinkTo(string portalId, string secret) => $"{Root}/#{portalId}.{secret}";
}

/// <summary>The HTTP stack towards the portal; a singleton so tests can put a portal in memory behind it.</summary>
public sealed class CustomerPortalTransport : IDisposable
{
    public CustomerPortalTransport() : this(new SocketsHttpHandler
    {
        // Snapshots go to the configured address or nowhere.
        AllowAutoRedirect = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    })
    {
    }

    public CustomerPortalTransport(HttpMessageHandler handler) => Handler = handler;

    public HttpMessageHandler Handler { get; }

    public void Dispose() => Handler.Dispose();
}

/// <summary>What the portal says about a slot. It stands outside, so callers treat the numbers as a hint.</summary>
public sealed record PortalUse([property: JsonRequired] bool Closed, [property: JsonRequired] int Opens, DateTimeOffset? LastOpenedAt);

/// <summary>
/// <see cref="Code"/> is what the link shows as its last error (docs/84 §5). <see cref="Unreachable"/>: nothing else will
/// get through either, so the caller stops the round.
/// </summary>
public sealed class CustomerPortalException(string code, bool unreachable) : Exception($"Customer portal: {code}")
{
    public string Code { get; } = code;
    public bool Unreachable { get; } = unreachable;
}

/// <summary>
/// The only calls to the portal: put a snapshot, remove one (docs/84 §5). Aftory always calls; the portal has no address,
/// credential or code to call back.
/// </summary>
public sealed class CustomerPortalClient(CustomerPortalTransport transport, CustomerPortalOptions options)
{
    public async Task<PortalUse> PutAsync(string portalId, DateTimeOffset expiresAt, string snapshot, CancellationToken ct)
    {
        using var content = new StringContent(snapshot, Encoding.ASCII, "application/jose");
        using var request = new HttpRequestMessage(HttpMethod.Put, Slot(portalId)) { Content = content };
        request.Headers.Add("X-Aftory-Expires", expiresAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        return await UseAsync(request, closed: false, ct);
    }

    /// <summary>Removes the snapshot for good; the portal takes no other one into this slot. Removing twice changes nothing.</summary>
    public async Task<PortalUse> RemoveAsync(string portalId, DateTimeOffset expiresAt, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, Slot(portalId));
        request.Headers.Add("X-Aftory-Expires", expiresAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        return await UseAsync(request, closed: true, ct);
    }

    /// <summary>Only the portal's own answer counts: a web server that says 200 to everything has neither stored nor removed anything.</summary>
    private async Task<PortalUse> UseAsync(HttpRequestMessage request, bool closed, CancellationToken ct)
    {
        using var response = await SendAsync(request, ct);
        try
        {
            if (await response.Content.ReadFromJsonAsync<PortalUse>(ct) is { } use && use.Closed == closed)
            {
                return use;
            }
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            // Falls through to the same refusal.
        }

        throw new CustomerPortalException("not_a_portal", unreachable: true);
    }

    private Uri Slot(string portalId) => new($"{options.Root}/publish/{portalId}");

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Token);
        request.Headers.UserAgent.ParseAdd("Aftory-CustomerPortal/1");
        HttpResponseMessage response;
        try
        {
            using var client = new HttpClient(transport.Handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds) };
            response = await client.SendAsync(request, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new CustomerPortalException(ex is TaskCanceledException ? "timeout" : "unreachable", unreachable: true);
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        var status = (int)response.StatusCode;
        response.Dispose();
        throw status switch
        {
            401 => new CustomerPortalException("token", unreachable: true),
            413 => new CustomerPortalException("too_large", unreachable: false),
            410 => new CustomerPortalException("closed", unreachable: false),
            >= 300 and < 400 or 404 or 405 => new CustomerPortalException("not_a_portal", unreachable: true),
            _ => new CustomerPortalException($"http_{status}", unreachable: status is 429 or >= 500),
        };
    }
}
