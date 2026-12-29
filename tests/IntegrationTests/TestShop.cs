// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Web;
using Aftory.LicenseTool;
using Aftory.Shop;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Aftory.IntegrationTests;

/// <summary>Stripe as far as the shop uses it: checkout sessions, paid invoices and the customer page.</summary>
internal sealed class FakeStripe : HttpMessageHandler
{
    public List<(HttpMethod Method, string Path, Dictionary<string, string> Form, string? Version, string? Once)> Asked { get; } = [];

    public Dictionary<string, JsonObject> Sessions { get; } = [];

    /// <summary>Paid invoices, the newest first, as Stripe lists them.</summary>
    public List<JsonObject> Invoices { get; } = [];

    public bool Down { get; set; }

    public void PayOnce(string session) => Sessions[session]["payment_status"] = "paid";

    public void PayMonth(string session, DateTimeOffset until, DateTimeOffset at)
    {
        Sessions[session]["payment_status"] = "paid";
        Sessions[session]["subscription"] = $"sub_{session}";
        Sessions[session]["customer"] = $"cus_{session}";
        Invoices.Insert(0, new JsonObject
        {
            ["id"] = $"in_{Invoices.Count + 1}",
            ["status_transitions"] = new JsonObject { ["paid_at"] = at.ToUnixTimeSeconds() },
            ["lines"] = new JsonObject { ["data"] = new JsonArray(new JsonObject { ["period"] = new JsonObject { ["start"] = 1, ["end"] = until.ToUnixTimeSeconds() } }) },
        });
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (Down)
        {
            throw new HttpRequestException("down");
        }

        var form = HttpUtility.ParseQueryString(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
        var path = request.RequestUri!.AbsolutePath;
        Asked.Add((request.Method, request.RequestUri.PathAndQuery, form.AllKeys.ToDictionary(k => k!, k => form[k]!), request.Headers.TryGetValues("Stripe-Version", out var v) ? v.Single() : null,
            request.Headers.TryGetValues("Idempotency-Key", out var once) ? once.Single() : null));
        JsonNode? answer = null;
        if (request.Headers.Authorization?.ToString() != $"Bearer {TestShop.ApiKey}")
        {
            return new(HttpStatusCode.Unauthorized) { Content = new StringContent("""{"error":{"type":"invalid_request_error","message":"Invalid API Key"}}""") };
        }

        if (path == "/v1/checkout/sessions")
        {
            var id = $"cs_{Sessions.Count + 1}";
            answer = Sessions[id] = new JsonObject { ["id"] = id, ["url"] = $"https://checkout.stripe.test/{id}", ["payment_status"] = "unpaid", ["subscription"] = null, ["customer"] = null };
        }
        else if (path.StartsWith("/v1/checkout/sessions/", StringComparison.Ordinal))
        {
            answer = Sessions[path.Split('/')[^1]];
        }
        else if (path == "/v1/invoices")
        {
            answer = new JsonObject { ["data"] = new JsonArray([.. Invoices.Select(i => i.DeepClone())]), ["has_more"] = false };
        }
        else if (path == "/v1/billing_portal/sessions")
        {
            answer = new JsonObject { ["url"] = $"https://billing.stripe.test/{form["customer"]}" };
        }

        return new(HttpStatusCode.OK) { Content = new StringContent(answer!.ToJsonString(), Encoding.UTF8, "application/json") };
    }
}

/// <summary>The shop in memory, with its own key pair made by the owner's tool, a clock to move and letters kept as files.</summary>
internal sealed class TestShop : IAsyncDisposable
{
    public const string ApiKey = "rk_test_synthetic";
    public const string WebhookSecret = "whsec_synthetic";
    public const string Url = "https://shop.example.test";

    private readonly string _data = Directory.CreateTempSubdirectory("aftory-shop-").FullName;
    private readonly Dictionary<string, string?> _settings;
    private WebApplication _app;

    public TestShop(string op = "stripe", params (string Key, string Value)[] settings)
    {
        const string passphrase = "synthetic passphrase";
        Assert.Equal(0, Cli.Run(["keygen", "--out-private", $"{_data}/shop.private.pem", "--out-public", $"{_data}/shop.pem"], TextWriter.Null, TextWriter.Null, _ => passphrase, () => DateTimeOffset.UtcNow));
        _settings = new()
        {
            ["Operator"] = op,
            ["PublicUrl"] = Url,
            ["SiteUrl"] = "https://site.example.test",
            ["DataPath"] = $"{_data}/data",
            ["StripeApiKey"] = ApiKey,
            ["StripeWebhookSecret"] = WebhookSecret,
            ["SigningKeyPath"] = $"{_data}/shop.private.pem",
            ["SigningPassphrase"] = passphrase,
            ["SellerName"] = "Test Seller",
            ["SellerAddress"] = "ul. Testowa 1, 00-001 Warszawa",
            ["SellerEmail"] = "seller@example.test",
            ["MailFrom"] = "shop@example.test",
            ["OrdersPerAddressPerHour"] = "100",
        };
        if (op == "stripe")
        {
            _settings["SmtpHost"] = "127.0.0.1";
            _settings["SmtpPort"] = Mail.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _settings["SmtpStartTls"] = "false";
        }

        foreach (var (key, value) in settings)
        {
            _settings[key] = value;
        }

        _app = Start();
    }

    public FakeStripe Stripe { get; } = new();

    public MailSink Mail { get; } = new();

    public MovableTime Time { get; } = new();

    public string PublicKey => File.ReadAllText($"{_data}/shop.pem");

    public string Orders => $"{_data}/data/orders";

    public Sales Sales => _app.Services.GetRequiredService<Sales>();

    public HttpMessageHandler Wire => _app.GetTestServer().CreateHandler();

    public HttpClient Visitor() => new(Wire) { BaseAddress = new Uri(Url) };

    public async Task RestartAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        _app = Start();
    }

    /// <summary>A notice the way Stripe signs it.</summary>
    public async Task<HttpStatusCode> NoticeAsync(string body, string secret = WebhookSecret, TimeSpan old = default)
    {
        var t = (Time.GetUtcNow() - old).ToUnixTimeSeconds();
        var signature = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{t}.{body}")));
        using var client = Visitor();
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/stripe", UriKind.Relative)) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Add("Stripe-Signature", $"t={t},v1={signature},v0=00");
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        Stripe.Dispose();
        Mail.Dispose();
        Directory.Delete(_data, recursive: true);
    }

    private WebApplication Start()
    {
        var app = ShopApp.Build([], builder =>
        {
            builder.WebHost.UseTestServer();
            builder.Configuration.AddInMemoryCollection(_settings.Select(s => KeyValuePair.Create($"Shop:{s.Key}", s.Value)));
            builder.Services.Replace(ServiceDescriptor.Singleton<TimeProvider>(Time));
            builder.Services.Replace(ServiceDescriptor.Singleton(_ => new HttpClient(Stripe, disposeHandler: false)));
        });
        ((IHost)app).Start();
        return app;
    }

    internal sealed class MovableTime : TimeProvider
    {
        private DateTimeOffset _now = new(2027, 2, 10, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Pass(TimeSpan time) => _now += time;

        // The round of the worker is called by the tests themselves.
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) => new Never();

        private sealed class Never : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    /// <summary>A mail server that takes everything, or refuses while <see cref="Refuses"/> is set.</summary>
    internal sealed class MailSink : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

        public MailSink()
        {
            _listener.Start();
            _ = AcceptAsync();
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public bool Refuses { get; set; }

        public System.Collections.Concurrent.ConcurrentQueue<(string To, string Text)> Letters { get; } = new();

        public void Dispose() => _listener.Dispose();

        private async Task AcceptAsync()
        {
            try
            {
                while (true)
                {
                    _ = TalkAsync(await _listener.AcceptTcpClientAsync());
                }
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
            {
                // The test is over.
            }
        }

        private async Task TalkAsync(TcpClient client)
        {
            using (client)
            {
                using var reader = new StreamReader(client.GetStream(), Encoding.UTF8);
                await using var writer = new StreamWriter(client.GetStream(), new UTF8Encoding(false)) { NewLine = "\r\n", AutoFlush = true };
                await writer.WriteLineAsync("220 sink");
                var to = "";
                while (await reader.ReadLineAsync() is { } line)
                {
                    if (line.StartsWith("RCPT TO:", StringComparison.OrdinalIgnoreCase))
                    {
                        to = line[8..].Trim('<', '>', ' ');
                        await writer.WriteLineAsync(Refuses ? "451 later" : "250 ok");
                    }
                    else if (line == "DATA")
                    {
                        await writer.WriteLineAsync("354 go");
                        var text = new StringBuilder();
                        while (await reader.ReadLineAsync() is { } row && row != ".")
                        {
                            text.AppendLine(row);
                        }

                        Letters.Enqueue((to, Decoded(text.ToString())));
                        await writer.WriteLineAsync("250 ok");
                    }
                    else if (line == "QUIT")
                    {
                        await writer.WriteLineAsync("221 bye");
                        return;
                    }
                    else
                    {
                        await writer.WriteLineAsync("250 ok");
                    }
                }
            }
        }

        /// <summary>The letter with every base64 part opened, which is enough to look for words in it.</summary>
        private static string Decoded(string mail) => string.Join("\n", mail.Replace("\r\n", "\n", StringComparison.Ordinal).Split("\n\n").Select(part =>
        {
            var text = string.Concat(part.Split('\n').TakeWhile(l => !l.StartsWith("--", StringComparison.Ordinal)));
            var bytes = new byte[text.Length];
            return text.Length > 8 && Convert.TryFromBase64String(text, bytes, out var n) ? Encoding.UTF8.GetString(bytes, 0, n) : part;
        }));
    }
}
