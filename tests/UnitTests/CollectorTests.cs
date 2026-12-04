// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Diagnostics;
using System.Net;
using System.Runtime.Loader;
using System.Text;
using Aftory.Collector;
using Aftory.Infrastructure.Evidence;
using Aftory.Observation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Aftory.UnitTests;

/// <summary>The Collector SDK on its own (FR-076–078, PSCP-045): opt-in, opt-out, what it sends, and how it fails without hurting the application.</summary>
public class CollectorTests
{
    private static readonly DateTimeOffset Started = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);
    private static readonly int[] FailureCounts = [1, 2, 3, 4, 9, 40];
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);

    /// <summary>A fixed process: one application assembly, one framework assembly, one in-memory module.</summary>
    private sealed class FixedReader(string appDir, Guid mvid) : IProcessReader
    {
        public ProcessSnapshot Read(int processId) => new(processId, Started, ".NET 10.0.15", ["/usr/share/dotnet/shared"], [appDir],
            [new LoadedAssembly(Path.Combine(appDir, "Vendor.App.dll"), mvid), new LoadedAssembly("/usr/share/dotnet/shared/Microsoft.NETCore.App/10.0.15/System.Runtime.dll", Guid.NewGuid())], 1);
    }

    private sealed class Scripted(params Func<HttpRequestMessage, Task<HttpResponseMessage>>[] answers) : HttpMessageHandler
    {
        private int _next;

        public List<(HttpRequestMessage Request, string Body)> Seen { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Seen.Add((request, await request.Content!.ReadAsStringAsync(cancellationToken)));
            return await answers[Math.Min(_next++, answers.Length - 1)](request).WaitAsync(cancellationToken);
        }
    }

    private static Func<HttpRequestMessage, Task<HttpResponseMessage>> Answer(HttpStatusCode status, string body = "{}") =>
        _ => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });

    private static CollectorOptions Options(Action<CollectorOptions>? change = null)
    {
        var o = new CollectorOptions
        {
            Enabled = true,
            Endpoint = new Uri("https://aftory.example/"),
            Token = "aft_src_token_value",
            InstallationExternalId = "hospital-north-prod",
            NodeExternalId = "web-01",
            ApplicationDirectory = "/srv/app",
            RequestTimeout = TimeSpan.FromMilliseconds(200),
        };
        change?.Invoke(o);
        return o;
    }

    private static AftoryCollector Collector(Scripted handler, CollectorOptions? options = null, Func<string, string?>? environment = null) =>
        new(options ?? Options(), new HttpClient(handler), new FixedReader("/srv/app", Guid.Parse("4b0c6a2e-0000-4000-8000-000000000001")), () => Now,
            environment: environment ?? (_ => null));

    [Fact]
    public void Nothing_is_sent_without_an_explicit_opt_in_and_the_operator_can_always_opt_out()
    {
        Assert.Equal("not_enabled", EffectiveSettings.From(new CollectorOptions(), _ => null).DisabledReason);
        Assert.Equal("opted_out", EffectiveSettings.From(Options(), n => n == CollectorOptions.OptOutVariable ? "true" : null).DisabledReason);
        Assert.Equal("endpoint_invalid", EffectiveSettings.From(Options(o => o.Endpoint = new Uri("http://aftory.example")), _ => null).DisabledReason);
        Assert.Equal("endpoint_invalid", EffectiveSettings.From(Options(o => o.Endpoint = new Uri("https://user:pw@aftory.example")), _ => null).DisabledReason);
        Assert.True(EffectiveSettings.From(Options(o => o.Endpoint = new Uri("http://localhost:5080")), _ => null).Enabled);
        Assert.Equal("token_missing", EffectiveSettings.From(Options(o => o.Token = null), _ => null).DisabledReason);
        Assert.Equal("identity_missing", EffectiveSettings.From(Options(o => o.InstallationExternalId = " "), _ => null).DisabledReason);
        Assert.Equal("heartbeat_invalid", EffectiveSettings.From(Options(o => o.HeartbeatInterval = TimeSpan.FromSeconds(1)), _ => null).DisabledReason);

        // The token can come from the environment, so it never sits in appsettings.json; the node defaults to the machine name.
        var fromEnv = EffectiveSettings.From(Options(o => { o.Token = null; o.NodeExternalId = null; }), n => n == CollectorOptions.TokenVariable ? " aft_env " : null);
        Assert.Equal(("aft_env", Environment.MachineName.ToLowerInvariant()), (fromEnv.Token, fromEnv.NodeExternalId));
        Assert.Equal("https://aftory.example/api/v1/ingest/events", EffectiveSettings.From(Options(), _ => null).IngestUri!.ToString());

        var handler = new Scripted(Answer(HttpStatusCode.Accepted));
        var off = Collector(handler, Options(o => o.Enabled = false));
        Assert.False(off.Observe());
        Assert.Empty(handler.Seen);
    }

    [Fact]
    public async Task An_observation_is_a_valid_runtime_event_with_the_credential_only_in_the_header()
    {
        var handler = new Scripted(Answer(HttpStatusCode.Accepted));
        var collector = Collector(handler);
        Assert.True(collector.Observe());
        Assert.Null(await collector.DeliverAsync(CancellationToken.None));

        var (request, body) = Assert.Single(handler.Seen);
        Assert.Equal(("https://aftory.example/api/v1/ingest/events", "Bearer aft_src_token_value"), (request.RequestUri!.ToString(), request.Headers.Authorization!.ToString()));
        Assert.Equal(AftoryCollector.UserAgent, request.Headers.UserAgent.ToString());
        Assert.DoesNotContain("aft_src_token_value", body, StringComparison.Ordinal);
        var (parsed, issues) = await new IngestEventValidator().ParseAsync(Encoding.UTF8.GetBytes(body), CancellationToken.None);
        Assert.Empty(issues);
        Assert.Equal(("runtime", AftoryCollector.Method, "hospital-north-prod", "web-01"), (parsed!.Kind, parsed.Method, parsed.InstallationExternalId, parsed.NodeExternalId));
        Assert.StartsWith("sdk-web-01-", parsed.EventId, StringComparison.Ordinal);
        Assert.Equal((Started, Now), (parsed.ProcessStartedAt, parsed.ObservedAt));
        // The application's assembly only: not the shared framework, not modules without a file.
        Assert.Equal(["Vendor.App.dll"], parsed.Artifacts.Select(a => a.Name));
        Assert.Equal(Now, collector.Status.LastDeliveredAt);
    }

    [Fact]
    public async Task Temporary_failures_are_retried_with_growing_waits_and_refusals_are_dropped()
    {
        var down = new Scripted(Answer(HttpStatusCode.ServiceUnavailable), _ => throw new HttpRequestException(HttpRequestError.ConnectionError),
            async _ => { await Task.Delay(Timeout.Infinite); return new HttpResponseMessage(); }, Answer(HttpStatusCode.Accepted));
        var collector = Collector(down);
        collector.Observe();
        Assert.NotNull(await collector.DeliverAsync(CancellationToken.None));
        Assert.Equal((CollectorFailures.ServerError, 1), (collector.Status.LastFailure, collector.Status.Queued));
        Assert.NotNull(await collector.DeliverAsync(CancellationToken.None));
        Assert.Equal(CollectorFailures.Unreachable, collector.Status.LastFailure);
        Assert.NotNull(await collector.DeliverAsync(CancellationToken.None));
        Assert.Equal((CollectorFailures.Timeout, 3), (collector.Status.LastFailure, collector.Status.ConsecutiveFailures));
        Assert.Null(await collector.DeliverAsync(CancellationToken.None));
        Assert.Equal((null, 0, 0, 0L), (collector.Status.LastFailure, collector.Status.ConsecutiveFailures, collector.Status.Queued, collector.Status.Dropped));

        Assert.Equal([2, 4, 8, 16, 300, 300], FailureCounts.Select(n => AftoryCollector.RetryDelay(n, TimeSpan.FromMinutes(5)).TotalSeconds));

        var limited = new Scripted(_ =>
        {
            var r = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(7));
            return Task.FromResult(r);
        });
        var slow = Collector(limited);
        slow.Observe();
        Assert.Equal(TimeSpan.FromSeconds(7), await slow.DeliverAsync(CancellationToken.None));

        foreach (var (status, code) in new[] { (HttpStatusCode.Unauthorized, CollectorFailures.Unauthorized), (HttpStatusCode.Forbidden, CollectorFailures.Forbidden),
                     (HttpStatusCode.BadRequest, CollectorFailures.Rejected), (HttpStatusCode.Conflict, CollectorFailures.Rejected) })
        {
            var refusing = new Scripted(Answer(status));
            var refused = Collector(refusing);
            refused.Observe();
            Assert.Null(await refused.DeliverAsync(CancellationToken.None));
            Assert.Equal((code, 0, 1L, 1), (refused.Status.LastFailure, refused.Status.Queued, refused.Status.Dropped, refusing.Seen.Count));
        }
    }

    [Fact]
    public async Task While_Aftory_is_away_the_queue_keeps_only_the_newest_observations()
    {
        var handler = new Scripted(_ => throw new HttpRequestException(HttpRequestError.ConnectionError));
        var collector = Collector(handler, Options(o => o.MaxQueuedEvents = 3));
        for (var i = 0; i < 5; i++)
        {
            Assert.True(collector.Observe());
        }

        Assert.Equal((3, 2L), (collector.Status.Queued, collector.Status.Dropped));
        await collector.DeliverAsync(CancellationToken.None);
        Assert.Single(handler.Seen);
    }

    [Fact]
    public async Task A_hanging_Aftory_never_holds_up_the_start_or_stop_of_the_application()
    {
        var hanging = new Scripted(async _ => { await Task.Delay(Timeout.Infinite); return new HttpResponseMessage(); });
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Aftory:Collector:Enabled"] = "true",
            ["Aftory:Collector:Endpoint"] = "https://aftory.example",
            ["Aftory:Collector:Token"] = "aft_src_x",
            ["Aftory:Collector:InstallationExternalId"] = "hospital-north-prod",
            ["Aftory:Collector:HeartbeatInterval"] = "00:00:30",
            ["Aftory:Collector:RequestTimeout"] = "00:00:30",
        }).Build();
        var services = new ServiceCollection().AddAftoryCollector(config.GetSection("Aftory:Collector"));
        // Swap only the transport for one that never answers.
        services.AddSingleton(_ => new AftoryCollector(Options(o => o.RequestTimeout = TimeSpan.FromSeconds(30)), new HttpClient(hanging),
            new FixedReader("/srv/app", Guid.NewGuid()), environment: _ => null));
        await using var provider = services.BuildServiceProvider();
        var hosted = provider.GetServices<IHostedService>().Single();

        var watch = Stopwatch.StartNew();
        await hosted.StartAsync(CancellationToken.None);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"start took {watch.Elapsed}");
        for (var i = 0; i < 100 && hanging.Seen.Count == 0; i++)
        {
            await Task.Delay(20);
        }

        Assert.Single(hanging.Seen);
        watch.Restart();
        await hosted.StopAsync(CancellationToken.None);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"stop took {watch.Elapsed}");
    }

    [Fact]
    public void The_configuration_section_is_read_without_the_token_in_it_being_required()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Enabled"] = "true",
            ["Endpoint"] = "https://aftory.example",
            ["InstallationExternalId"] = "hospital-north-prod",
            ["NodeExternalId"] = "web-02",
            ["HeartbeatInterval"] = "00:05:00",
            ["MaxQueuedEvents"] = "4",
        }).Build();
        var provider = new ServiceCollection().AddAftoryCollector(config).BuildServiceProvider();
        var collector = provider.GetRequiredService<AftoryCollector>();
        // No token in the file and none in this test's environment variable: off, with a reason, and no exception.
        if (Environment.GetEnvironmentVariable(CollectorOptions.TokenVariable) is null)
        {
            Assert.Equal("token_missing", collector.Settings.DisabledReason);
        }

        Assert.Equal(("web-02", TimeSpan.FromMinutes(5)), (collector.Settings.NodeExternalId, collector.Settings.HeartbeatInterval));
    }

    /// <summary>
    /// The real reader in this very process: an assembly loaded from an application directory is reported with the MVID
    /// in memory, and a file replaced under it afterwards says so instead of passing for the new build (FR-079).
    /// </summary>
    [Fact]
    public void In_process_the_loaded_module_decides_and_a_file_swapped_under_it_is_flagged()
    {
        var app = Directory.CreateTempSubdirectory("aftory-collector-unit-");
        var context = new AssemblyLoadContext("unit-app", isCollectible: true);
        try
        {
            var path = Path.Combine(app.FullName, "aftory-emit.dll");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "aftory-emit.dll"), path);
            var loaded = context.LoadFromAssemblyPath(path);
            // The process "starts" after its files were published, as in real life (a file written later loses its digest).
            var reader = new InProcessReader(DateTimeOffset.UtcNow);

            var before = RuntimeObservation.Artifacts(reader.Read(Environment.ProcessId), app.FullName).Single(a => a.Name == "aftory-emit.dll");
            Assert.Equal((loaded.ManifestModule.ModuleVersionId, false, true), (before.Mvid!.Value, before.DiskChangedSinceStartup!.Value, before.Loaded));
            Assert.NotNull(before.Digest);

            File.Move(path, path + ".old");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Aftory.Domain.dll"), path);
            var after = RuntimeObservation.Artifacts(reader.Read(Environment.ProcessId), app.FullName).Single(a => a.Name == "aftory-emit.dll");
            Assert.Equal((loaded.ManifestModule.ModuleVersionId, true, (string?)null), (after.Mvid!.Value, after.DiskChangedSinceStartup!.Value, after.Digest));
            Assert.Throws<MeasurementException>(() => reader.Read(Environment.ProcessId + 1));
        }
        finally
        {
            context.Unload();
            try
            {
                app.Delete(recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>T-SEC-08 for the SDK: it can only send. It references no server stack, so it cannot listen or take commands.</summary>
    [Fact]
    public void The_SDK_has_no_way_to_listen_or_execute_anything()
    {
        var references = typeof(AftoryCollector).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();
        Assert.DoesNotContain(references, r => r.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) || r == "System.Net.HttpListener"
            || r == "System.Diagnostics.Process" || r.StartsWith("System.Management", StringComparison.Ordinal));
        var observation = typeof(RuntimeObservation).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();
        Assert.DoesNotContain(observation, r => r.StartsWith("System.Net", StringComparison.Ordinal));
    }
}
