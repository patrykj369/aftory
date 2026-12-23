// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.CustomerAccess;
using Aftory.Portal;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Aftory.IntegrationTests;

/// <summary>A real customer portal in memory (PSCP-103), with its own directory and clock, and a line to it that can fail.</summary>
public sealed class TestPortal : IAsyncDisposable
{
    public const string Url = "https://customers.portal.test";
    public const string Token = "synthetic-synthetic-synthetic-synthetic";

    private readonly string _data = Path.Combine(Path.GetTempPath(), $"aftory-portal-{Guid.NewGuid():N}");
    private readonly Dictionary<string, string?> _settings;
    private WebApplication _app;

    public TestPortal(params (string Key, string Value)[] settings)
    {
        Directory.CreateDirectory(_data);
        File.WriteAllText(PagePath, "<html>page</html>");
        _settings = new() { ["Token"] = Token, ["DataPath"] = StorePath, ["PagePath"] = PagePath };
        foreach (var (key, value) in settings)
        {
            _settings[key] = value;
        }

        _app = Start();
        Line = new Wire(this);
    }

    public string StorePath => Path.Combine(_data, "store");

    private string PagePath => Path.Combine(_data, "index.html");

    public Clock Time { get; } = new();

    /// <summary>What Aftory sends through.</summary>
    public Wire Line { get; }

    public HttpClient Visitor() => new(_app.GetTestServer().CreateHandler()) { BaseAddress = new Uri(Url) };

    /// <summary>A new process on the same directory.</summary>
    public async Task RestartAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        _app = Start();
    }

    /// <summary>What a browser does with a link: ask for the slot, open the answer with the key. Null with the status when there is nothing.</summary>
    public async Task<(HttpStatusCode Status, JsonNode? Document)> OpenAsync(string address)
    {
        var parts = new Uri(address).Fragment.TrimStart('#').Split('.');
        using var visitor = Visitor();
        using var response = await visitor.GetAsync(new Uri($"/snapshots/{parts[0]}", UriKind.Relative));
        if (!response.IsSuccessStatusCode)
        {
            return (response.StatusCode, null);
        }

        var opened = SnapshotSeal.Open(parts[1], await response.Content.ReadAsStringAsync());
        Assert.NotNull(opened);
        return (response.StatusCode, JsonNode.Parse(opened));
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        Directory.Delete(_data, recursive: true);
    }

    private WebApplication Start()
    {
        var app = PortalApp.Build([.. _settings.Select(s => $"--Portal:{s.Key}={s.Value}")], b =>
        {
            b.WebHost.UseTestServer();
            b.Services.AddSingleton<TimeProvider>(Time);
        });
        ((IHost)app).Start();
        return app;
    }

    public sealed class Clock : TimeProvider
    {
        public TimeSpan Ahead { get; set; }

        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + Ahead;
    }

    public sealed class Wire(TestPortal portal) : HttpMessageHandler
    {
        /// <summary>Every request as text: method, address, headers and body.</summary>
        public ConcurrentQueue<string> Seen { get; } = new();

        /// <summary>Answers instead of the portal; null answers mean no connection.</summary>
        public Func<HttpRequestMessage, HttpResponseMessage?>? Instead { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Seen.Enqueue(new StringBuilder().Append(request.Method).Append(' ').Append(request.RequestUri).Append('\n').Append(request.Headers).Append(body).ToString());
            if (Instead is { } instead)
            {
                return instead(request) ?? throw new HttpRequestException("No connection.");
            }

            using var client = portal.Visitor();
            using var copy = new HttpRequestMessage(request.Method, request.RequestUri) { Content = new StringContent(body, Encoding.ASCII, "application/jose") };
            foreach (var (name, values) in request.Headers)
            {
                copy.Headers.TryAddWithoutValidation(name, values);
            }

            return await client.SendAsync(copy, cancellationToken);
        }
    }
}
