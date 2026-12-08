// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Runtime.Loader;
using Aftory.Collector;

/// <summary>
/// .NET startup hook (DOTNET_STARTUP_HOOKS) for the lab: runs the real Collector SDK in the LabApp process.
/// <list type="bullet">
/// <item><c>lab.sh collector</c> has no Aftory running, so "Aftory" is a directory (AFTORY_LAB_COLLECTOR_OUT): every
/// observation the SDK would POST is written there as a file and answered 202, and LabTool recognises the releases.</item>
/// <item><c>lab.sh e2e</c> (PSCP-044) runs a real Aftory on 127.0.0.1: AFTORY_LAB_COLLECTOR_URL names it, the credential
/// comes from AFTORY_COLLECTOR_TOKEN as for any vendor, and LAB_INSTALLATION_ID and LAB_NODE_ID say which node this is.</item>
/// </list>
/// </summary>
#pragma warning disable CA1050 // The runtime looks for a type named StartupHook outside any namespace.
internal static class StartupHook
#pragma warning restore CA1050
{
    public static void Initialize()
    {
        var hookDir = Path.GetDirectoryName(typeof(StartupHook).Assembly.Location)!;
        // The SDK's own assemblies stay in the hook's directory, outside the application, so they are not reported.
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            var candidate = Path.Combine(hookDir, name.Name + ".dll");
            return File.Exists(candidate) ? context.LoadFromAssemblyPath(candidate) : null;
        };
        Start();
    }

    private static void Start()
    {
        var url = Environment.GetEnvironmentVariable("AFTORY_LAB_COLLECTOR_URL");
        var heartbeat = int.TryParse(Environment.GetEnvironmentVariable("AFTORY_LAB_HEARTBEAT_SECONDS"), out var seconds) ? seconds : 10;
        var options = new CollectorOptions
        {
            Enabled = true,
            InstallationExternalId = Environment.GetEnvironmentVariable("LAB_INSTALLATION_ID") ?? "lab-cust-a-prod",
            NodeExternalId = Environment.GetEnvironmentVariable("LAB_NODE_ID") ?? "a1",
            HeartbeatInterval = TimeSpan.FromSeconds(heartbeat),
        };
        HttpClient http;
        if (url is not null)
        {
            options.Endpoint = new Uri(url);
            http = new HttpClient();
        }
        else
        {
            var output = Environment.GetEnvironmentVariable("AFTORY_LAB_COLLECTOR_OUT")
                ?? throw new InvalidOperationException("Set AFTORY_LAB_COLLECTOR_URL (a running Aftory) or AFTORY_LAB_COLLECTOR_OUT (a directory).");
            options.Endpoint = new Uri("http://localhost");
            options.Token = "lab-only";
            http = new HttpClient(new ToDirectory(output));
        }

        var collector = new AftoryCollector(options, http);
        _ = Task.Run(() => collector.RunAsync(CancellationToken.None));
    }

    private sealed class ToDirectory(string directory) : HttpMessageHandler
    {
        private int _n;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(directory);
            var n = Interlocked.Increment(ref _n);
            await File.WriteAllTextAsync(Path.Combine(directory, $"observation-{Environment.ProcessId}-{n:D3}.json"),
                await request.Content!.ReadAsStringAsync(cancellationToken), cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.Accepted) { Content = new StringContent("{\"validation\":\"accepted\"}") };
        }
    }
}
