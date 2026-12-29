// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Aftory.Domain.Licensing;
using Microsoft.AspNetCore.HttpOverrides;

namespace Aftory.Shop;

/// <summary>
/// The shop (PSCP-114, ADR-044, docs/110): the marketing site hands it an order, the operator's page takes the money, and the
/// shop issues the licence key and hands out newer ones by licence number. It knows nothing of any Aftory instance.
/// </summary>
internal static class ShopApp
{
    private sealed record Question(string? Number);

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
        // One file per secret, named Shop__StripeApiKey and so on, so that no secret stands in the environment.
        builder.Configuration.AddKeyPerFile("/run/secrets", optional: true);
        // A notice of Stripe is the largest thing anybody sends here.
        builder.WebHost.ConfigureKestrel(o =>
        {
            o.AddServerHeader = false;
            o.Limits.MaxRequestBodySize = 512 * 1024;
        });
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton(s => new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromSeconds(30) });
        configure?.Invoke(builder);

        var options = (builder.Configuration.GetSection("Shop").Get<ShopOptions>() ?? new ShopOptions()).Validated();
        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton<OrderStore>();
        builder.Services.AddSingleton<Signer>();
        builder.Services.AddSingleton<Mailer>();
        builder.Services.AddSingleton<Sales>();
        builder.Services.AddHostedService<SalesWorker>();
        if (options.IsTest)
        {
            builder.Services.AddSingleton<TestOperator>();
            builder.Services.AddSingleton<IPaymentOperator>(s => s.GetRequiredService<TestOperator>());
        }
        else
        {
            builder.Services.AddSingleton<IPaymentOperator, StripeOperator>();
        }

        builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(new Uri(options.SiteUrl).GetLeftPart(UriPartial.Authority)).WithMethods("GET", "POST").WithHeaders("Content-Type")));
        builder.Services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy("visitor", http => Limit(http, 120, TimeSpan.FromMinutes(1)));
            o.AddPolicy("order", http => Limit(http, options.OrdersPerAddressPerHour, TimeSpan.FromHours(1)));
        });

        var app = builder.Build();
        // Opened now, so that a wrong passphrase or a broken order stops the start and not the first purchase.
        app.Services.GetRequiredService<Signer>();
        app.Services.GetRequiredService<OrderStore>();
        if (options.TrustForwardedHeaders)
        {
            var forwarded = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor };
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
            headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'";
            return next(http);
        });
        app.UseCors();
        app.UseRateLimiter();
        app.MapGet("/health/live", () => Results.Text("ok"));
        MapBuying(app, options);
        MapKeys(app);
        if (options.IsTest)
        {
            TestPage.Map(app);
        }
        else
        {
            MapStripe(app, options);
        }

        return app;
    }

    private static void MapBuying(WebApplication app, ShopOptions options)
    {
        app.MapGet("/offer", (Sales sales) => Results.Ok(new
        {
            test = options.IsTest,
            terms = OrderForm.TermsInForce,
            vatPercent = options.VatPercent,
            countries = options.CountryList,
            seller = new { name = options.SellerName, address = options.SellerAddress, taxId = options.SellerTaxId, email = options.SellerEmail },
            plans = Plans.Monthly.Keys.Select(n => new { installations = n, month = sales.HasRoom(Plans.Net(n, false)), year = sales.HasRoom(Plans.Net(n, true)) }),
        })).RequireRateLimiting("visitor");

        app.MapPost("/orders", async (OrderForm form, Sales sales, ILogger<Sales> logger, CancellationToken ct) =>
        {
            var (buyer, wrong) = form.Read(options);
            if (buyer is null)
            {
                return Results.BadRequest(new { error = "fields", fields = wrong });
            }

            try
            {
                var (url, refusal) = await sales.OrderAsync(form.Installations, form.Yearly, form.Total, buyer, form.Lang!, form.Terms!, form.Renews, ct);
                return refusal is { } no
                    ? Results.Conflict(new { error = no switch { Refusal.Price => "price", Refusal.Closed => "closed", _ => "not_renewable" } })
                    : Results.Ok(new { url });
            }
            catch (OperatorException ex)
            {
                return Unavailable(logger, ex);
            }
        }).RequireRateLimiting("order");

        app.MapGet("/orders/{token}", async (string token, OrderStore orders, Sales sales, ILogger<Sales> logger, CancellationToken ct) =>
        {
            if (!Order.IsToken(token) || orders.Find(token) is not { } order)
            {
                return Results.NotFound();
            }

            if (order.Payments.Count == 0)
            {
                // The buyer may be back before the operator's notice.
                try
                {
                    order = await sales.CatchUpAsync(token, ct);
                }
                catch (OperatorException ex)
                {
                    return Unavailable(logger, ex);
                }

                if (order.Payments.Count > 0)
                {
                    // The key is on the page now; the letters must not make the buyer wait.
                    _ = sales.TellAsync(token, CancellationToken.None);
                }
            }

            return Results.Ok(new
            {
                order.Number,
                order.Installations,
                order.Yearly,
                order.Total,
                order.Buyer,
                paid = order.Payments.Count > 0,
                // Of the licence and not of this order: a link from an old e-mail shows where things stand now.
                paidUntil = orders.OfLicense(order.Number).Max(o => o.PaidUntil),
                key = order.Payments.Count > 0 ? sales.NewestKey(order.Number) : null,
                canRenew = sales.CanRenew(order),
                canManage = !order.Yearly && order.Customer is not null,
            });
        }).RequireRateLimiting("visitor");

        app.MapGet("/manage/{token}", async (string token, OrderStore orders, IPaymentOperator payments, ILogger<Sales> logger, CancellationToken ct) =>
        {
            if (!Order.IsToken(token) || orders.Find(token) is not { Customer: not null } order)
            {
                return Results.NotFound();
            }

            try
            {
                return Results.Redirect(await payments.ManageAsync(order, ct));
            }
            catch (OperatorException ex)
            {
                return Unavailable(logger, ex);
            }
        }).RequireRateLimiting("visitor");
    }

    /// <summary>
    /// The address Aftory asks once a day (docs/91 §4). An unknown number and one without a newer key get the same answer, so
    /// nobody learns here whether a licence exists.
    /// </summary>
    private static void MapKeys(WebApplication app) =>
        app.MapPost("/renew", (Question question, Sales sales) =>
            LicenseKey.IsNumber(question.Number) && sales.NewestKey(question.Number!) is { } key ? Results.Ok(new { key }) : Results.NoContent())
            .RequireRateLimiting("visitor");

    private static void MapStripe(WebApplication app, ShopOptions options) =>
        app.MapPost("/stripe", async (HttpContext http, OrderStore orders, Sales sales, TimeProvider time, ILogger<Sales> logger, CancellationToken ct) =>
        {
            using var body = new MemoryStream();
            await http.Request.Body.CopyToAsync(body, ct);
            if (!StripeOperator.IsGenuine(http.Request.Headers["Stripe-Signature"].ToString(), body.ToArray(), options.StripeWebhookSecret, time.GetUtcNow()))
            {
                return Results.BadRequest();
            }

            if (StripeOperator.OrderOf(body.ToArray(), orders) is not { } order)
            {
                // Something else on the same Stripe account; an error would only make Stripe send it again.
                return Results.Ok();
            }

            try
            {
                await sales.CatchUpAsync(order.Token, ct);
            }
            catch (OperatorException ex)
            {
                return Unavailable(logger, ex);
            }

            _ = sales.TellAsync(order.Token, CancellationToken.None);
            return Results.Ok();
        });

    private static IResult Unavailable(ILogger logger, OperatorException ex)
    {
        ShopLog.Operator(logger, ex.Message);
        return Results.Json(new { error = "unavailable" }, statusCode: StatusCodes.Status502BadGateway);
    }

    private static RateLimitPartition<string> Limit(HttpContext http, int permits, TimeSpan window) =>
        RateLimitPartition.GetSlidingWindowLimiter(AddressKey(http.Connection.RemoteIpAddress), _ => new SlidingWindowRateLimiterOptions { PermitLimit = Math.Max(1, permits), Window = window, SegmentsPerWindow = 6 });

    private static string AddressKey(IPAddress? address)
    {
        if (address is { IsIPv4MappedToIPv6: true })
        {
            address = address.MapToIPv4();
        }

        return address is null ? "unknown"
            : address.AddressFamily == AddressFamily.InterNetworkV6 ? Convert.ToHexString(address.GetAddressBytes().AsSpan(0, 8)) : address.ToString();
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

internal static partial class ShopLog
{
    [LoggerMessage(Level = LogLevel.Error, Message = "The payment operator: {Reason}")]
    public static partial void Operator(ILogger logger, string reason);
}
