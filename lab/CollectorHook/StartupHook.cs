// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Runtime.Loader;
using Aftory.Collector;

/// <summary>
/// .NET startup hook (DOTNET_STARTUP_HOOKS) for the lab: runs the real Collector SDK in the LabApp process. The lab has
/// no Aftory running, so "Aftory" is a directory: every observation the SDK would POST is written there as a file and
/// answered 202, and LabTool recognises the releases from those files, as in the other lab steps.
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
        var output = Environment.GetEnvironmentVariable("AFTORY_LAB_COLLECTOR_OUT") ?? throw new InvalidOperationException("AFTORY_LAB_COLLECTOR_OUT is not set.");
        var collector = new AftoryCollector(new CollectorOptions
        {
            Enabled = true,
            Endpoint = new Uri("http://localhost"),
            Token = "lab-only",
            InstallationExternalId = "lab-cust-a-prod",
            NodeExternalId = "a1",
            HeartbeatInterval = TimeSpan.FromSeconds(10),
        }, new HttpClient(new ToDirectory(output)));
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
