// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;

namespace Aftory.Portal;

/// <summary>
/// The customer portal (PSCP-103, docs/84 §6): a public shelf for encrypted snapshots. Aftory puts and removes them;
/// visitors get one page, which fetches a snapshot and decrypts it in the browser with the key from the link. The portal
/// never sees a key, does not know Aftory's address and calls nobody.
/// </summary>
internal static class PortalApp
{
    /// <summary>A bound on what a wrong clock or a mistyped date can leave behind; links last a year at most.</summary>
    private static readonly TimeSpan MaxLifetime = TimeSpan.FromDays(400);

    public static async Task<int> Main(string[] args)
    {
        if (args is ["healthcheck"])
        {
            return await HealthCheckAsync();
        }

        await Build(args).RunAsync();
        return 0;
    }

    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Logging.ClearProviders();
        builder.Logging.AddJsonConsole(o => o.UseUtcTimestamp = true);
        builder.WebHost.ConfigureKestrel(o => o.AddServerHeader = false);
        builder.Services.AddSingleton(TimeProvider.System);
        configure?.Invoke(builder);

        var options = (builder.Configuration.GetSection("Portal").Get<PortalOptions>() ?? new PortalOptions()).Validated();
        var page = File.ReadAllBytes(options.PagePath.Length > 0 ? options.PagePath : Path.Combine(AppContext.BaseDirectory, "page", "index.html"));
        var token = SHA256.HashData(Encoding.UTF8.GetBytes(options.Token));
        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton<SnapshotStore>();
        builder.Services.AddHostedService<SnapshotCleaner>();
        builder.Services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = (context, _) =>
            {
                context.HttpContext.Response.Headers.RetryAfter = "60";
                return ValueTask.CompletedTask;
            };
            o.AddPolicy("visitor", http => RateLimitPartition.GetSlidingWindowLimiter(AddressKey(http.Connection.RemoteIpAddress), _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = Math.Max(1, options.RequestsPerAddressPerMinute),
                Window = TimeSpan.FromMinutes(1),
                SegmentsPerWindow = 6,
            }));
        });

        var app = builder.Build();
        if (options.TrustForwardedHeaders)
        {
            var forwarded = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto };
            forwarded.KnownIPNetworks.Clear();
            forwarded.KnownProxies.Clear();
            app.UseForwardedHeaders(forwarded);
        }

        app.Use((http, next) =>
        {
            var headers = http.Response.Headers;
            headers.CacheControl = "no-store";
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers["X-Robots-Tag"] = "noindex, nofollow";
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            headers["Cross-Origin-Resource-Policy"] = "same-origin";
            // The page's own policy, with the hash of its script, is inside the page; browsers read this part from headers only.
            headers.ContentSecurityPolicy = "frame-ancestors 'none'";
            return next(http);
        });
        app.UseRateLimiter();

        app.MapGet("/", () => Results.Bytes(page, "text/html; charset=utf-8"));
        app.MapGet("/health/live", () => Results.Text("ok"));

        app.MapGet("/snapshots/{slot}", async (string slot, SnapshotStore store, CancellationToken ct) =>
            !SnapshotStore.IsSlot(slot) || await store.OpenAsync(slot, ct) is not { } found
                ? Results.NotFound()
                : found.Content is { } content ? Results.Stream(content, "application/jose") : Results.StatusCode(StatusCodes.Status410Gone))
            .RequireRateLimiting("visitor");

        app.MapPut("/publish/{slot}", async (string slot, HttpContext http, SnapshotStore store, TimeProvider time, CancellationToken ct) =>
        {
            if (Refuse(http, slot, token) is { } refusal)
            {
                return refusal;
            }

            var now = time.GetUtcNow();
            if (Expires(http) is not { } expires || expires <= now || expires > now + MaxLifetime)
            {
                return Results.BadRequest();
            }

            if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            {
                // The store counts for itself, and answers with a status instead of a broken connection.
                limit.MaxRequestBodySize = null;
            }

            if (http.Request.ContentLength > options.MaxSnapshotBytes)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }

            var (outcome, state) = await store.PutAsync(slot, expires, http.Request.Body, ct);
            return outcome switch
            {
                PutOutcome.Stored => Results.Ok(new { closed = false, opens = state!.Opens, lastOpenedAt = state.LastOpenedAt }),
                PutOutcome.TooLarge => Results.StatusCode(StatusCodes.Status413PayloadTooLarge),
                _ => Results.StatusCode(StatusCodes.Status410Gone),
            };
        });

        app.MapDelete("/publish/{slot}", async (string slot, HttpContext http, SnapshotStore store, TimeProvider time, CancellationToken ct) =>
        {
            if (Refuse(http, slot, token) is { } refusal)
            {
                return refusal;
            }

            var latest = time.GetUtcNow() + MaxLifetime;
            var expires = Expires(http) is { } at && at < latest ? at : latest;
            var state = await store.CloseAsync(slot, expires, ct);
            return Results.Ok(new { closed = true, opens = state.Opens, lastOpenedAt = state.LastOpenedAt });
        });

        return app;
    }

    private static IResult? Refuse(HttpContext http, string slot, byte[] token)
    {
        const string scheme = "Bearer ";
        var header = http.Request.Headers.Authorization.ToString();
        if (!header.StartsWith(scheme, StringComparison.Ordinal)
            || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(header[scheme.Length..])), token))
        {
            return Results.Unauthorized();
        }

        return SnapshotStore.IsSlot(slot) ? null : Results.NotFound();
    }

    private static DateTimeOffset? Expires(HttpContext http) =>
        DateTimeOffset.TryParse(http.Request.Headers["X-Aftory-Expires"].ToString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null;

    private static string AddressKey(IPAddress? address)
    {
        if (address is null)
        {
            return "unknown";
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return address.AddressFamily == AddressFamily.InterNetworkV6 ? Convert.ToHexString(address.GetAddressBytes().AsSpan(0, 8)) : address.ToString();
    }

    /// <summary>The container's own probe; the image has no curl.</summary>
    private static async Task<int> HealthCheckAsync()
    {
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            var port = Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS") ?? "8080";
            using var response = await client.GetAsync(new Uri($"http://127.0.0.1:{port}/health/live"));
            return response.IsSuccessStatusCode ? 0 : 1;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return 1;
        }
    }
}
