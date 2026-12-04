// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Aftory.Emitter;
using Aftory.Infrastructure.Platform;
using Aftory.Measure;
using Microsoft.Extensions.DependencyInjection;
using EmitCli = Aftory.Emitter.Cli;
using MeasureCli = Aftory.Measure.Cli;

namespace Aftory.IntegrationTests;

/// <summary>
/// The operator measurement end to end (FR-073, PSCP-042): aftory-measure reads a real running process, aftory-emit
/// sends the file with a runtime source credential, and the node's evidence follows what the process really runs.
/// </summary>
public sealed class OperatorMeasurementTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string TargetDll = "Aftory.MeasureTarget.dll";
    private sealed record Created(Guid Id);
    private sealed record SourceRef(Guid Id);
    private sealed record Detail(SourceRef Source);
    private sealed record Issued(string Token);
    private sealed record ReleaseRef(Guid Id, string ExternalId);
    private sealed record Evidence(string State, ReleaseRef? Release, string[] Reasons);
    private sealed record NodeDetail(Evidence Current);

    private readonly DirectoryInfo _app = Directory.CreateTempSubdirectory("aftory-measure-it-");
    private readonly List<Process> _processes = [];

    public Task InitializeAsync()
    {
        foreach (var name in new[] { TargetDll, "Aftory.MeasureTarget.runtimeconfig.json", "Aftory.MeasureTarget.deps.json" })
        {
            File.Copy(Path.Combine(AppContext.BaseDirectory, name), Path.Combine(_app.FullName, name));
        }

        return factory.EnsureMigratedAsync();
    }

    public Task DisposeAsync()
    {
        foreach (var process in _processes)
        {
            if (!process.HasExited)
            {
                process.Kill();
                process.WaitForExit();
            }

            process.Dispose();
        }

        _app.Delete(recursive: true);
        return Task.CompletedTask;
    }

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static async Task<T> Expect<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == status, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task<Process> StartAsync()
    {
        var process = Process.Start(new ProcessStartInfo("dotnet", [Path.Combine(_app.FullName, TargetDll)])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        })!;
        _processes.Add(process);
        Assert.Equal($"ready {process.Id}", await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(30)));
        return process;
    }

    /// <summary>What the operator does on the server, then on a machine that can reach Aftory.</summary>
    private async Task<(int Measured, int Sent, string Output)> MeasureAndSendAsync(Process process, string token)
    {
        var file = Path.Combine(_app.FullName, $"measurement-{Guid.NewGuid():N}.json");
        var measured = await MeasureCli.RunAsync(["--installation", "lab-cust-a-prod", "--node", "a1", "--pid", process.Id.ToString(CultureInfo.InvariantCulture),
            "--out", file], TextWriter.Null, TextWriter.Null, new ClrProcessReader(), () => DateTimeOffset.UtcNow, CancellationToken.None);
        using var http = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var output = new StringWriter();
        var sent = await EmitCli.RunAsync(["event", "--file", file], output, output, name => name == "AFTORY_TOKEN" ? token : null, http, CancellationToken.None);
        return (measured, sent, output.ToString());
    }

    private async Task DrainAsync()
    {
        var runner = factory.Services.GetRequiredService<JobRunner>();
        var outbox = factory.Services.GetRequiredService<OutboxDispatcher>();
        while (await runner.RunDueAsync(20, CancellationToken.None) + await outbox.DispatchAsync(50, CancellationToken.None) > 0)
        {
        }
    }

    [Fact]
    public async Task A_measured_process_decides_the_node_and_a_file_swapped_under_it_needs_review()
    {
        var adminUser = await factory.UserAsync("admin");
        await factory.TenantAsync(adminUser);
        var admin = await factory.SessionAsync(adminUser);
        var product = await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App" }),
            HttpStatusCode.Created);
        var customer = await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "cust-a", name = "Customer A" }),
            HttpStatusCode.Created);
        var installation = await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/installations"),
            new { externalId = "lab-cust-a-prod", customerId = customer.Id, productId = product.Id, environment = "production" }), HttpStatusCode.Created);
        var node = await Expect<Created>(await admin.PostAsJsonAsync(U($"/api/v1/installations/{installation.Id}/nodes"), new { externalId = "a1", nodeType = "server" }),
            HttpStatusCode.Created);

        // The release the vendor shipped, registered from the very files the operator's server runs.
        var manifest = ReleaseManifestBuilder.Build("app-b1", "1.0.0", _app.FullName);
        await Expect<JsonObject>(await admin.PostAsJsonAsync(U($"/api/v1/products/{product.Id}/releases"), manifest), HttpStatusCode.Created);

        var source = (await Expect<Detail>(await admin.PostAsJsonAsync(U("/api/v1/sources"),
            new { name = "Operator measurement", type = "other", allowedKinds = new[] { "runtime" } }), HttpStatusCode.Created)).Source.Id;
        await Expect<JsonObject>(await admin.PutAsJsonAsync(U($"/api/v1/sources/{source}/scope"),
            new { installationIds = new[] { installation.Id }, nodeIds = Array.Empty<Guid>() }));
        await Expect<JsonObject>(await admin.PostAsync(U($"/api/v1/sources/{source}/activate"), null));
        var token = (await Expect<Issued>(await admin.PostAsync(U($"/api/v1/sources/{source}/credentials"), null), HttpStatusCode.Created)).Token;

        var process = await StartAsync();
        var (measured, sent, output) = await MeasureAndSendAsync(process, token);
        Assert.Equal((0, 0), (measured, sent));
        Assert.DoesNotContain("quarantined", output, StringComparison.Ordinal);
        await DrainAsync();
        var current = (await Expect<NodeDetail>(await admin.GetAsync(U($"/api/v1/nodes/{node.Id}/evidence-state")))).Current;
        Assert.Equal(("verified_observation", "app-b1"), (current.State, current.Release?.ExternalId));

        // A new build is copied over the running one without a restart: the process still runs b1, and Aftory says review.
        var path = Path.Combine(_app.FullName, TargetDll);
        var bytes = await File.ReadAllBytesAsync(path);
        var mvid = Guid.Parse((string)manifest["artifacts"]!.AsArray().Single(a => (string)a!["name"]! == TargetDll)!["mvid"]!).ToByteArray();
        Guid.NewGuid().ToByteArray().CopyTo(bytes, bytes.AsSpan().IndexOf(mvid));
        await File.WriteAllBytesAsync(path + ".new", bytes);
        File.Move(path, path + ".old");
        File.Move(path + ".new", path);

        var again = await MeasureAndSendAsync(process, token);
        Assert.Equal((0, 0), (again.Measured, again.Sent));
        await DrainAsync();
        var swapped = (await Expect<NodeDetail>(await admin.GetAsync(U($"/api/v1/nodes/{node.Id}/evidence-state")))).Current;
        Assert.Equal("review_required", swapped.State);
        Assert.Contains("file_changed_under_process", swapped.Reasons);
        Assert.False(process.HasExited);
    }
}
