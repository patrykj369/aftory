// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Text;
using System.Text.Json;
using Aftory.Domain.Products;
using Aftory.Emitter;
using Aftory.Infrastructure.Evidence;

namespace Aftory.UnitTests;

/// <summary>aftory-emit (FR-072, PSCP-041): what it sends, how it retries, and what it refuses to do.</summary>
public class EmitterTests
{
    private sealed class Scripted(params HttpStatusCode[] answers) : HttpMessageHandler
    {
        private int _next;

        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            var status = answers[Math.Min(_next++, answers.Length - 1)];
            if (status == 0)
            {
                throw new HttpRequestException("Connection refused");
            }

            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent("{}") });
        }
    }

    private static readonly Deployment Sample = new("lab-cust-a-prod", "a1", "lab-app-b102", "4711", "succeeded",
        new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero));

    private static AftoryClient Client(Scripted handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("https://aftory.test") }, "aft_token", attempts: 3, baseDelay: TimeSpan.FromMilliseconds(1));

    [Fact]
    public async Task The_deployment_event_is_a_valid_pipeline_event_with_a_stable_id()
    {
        var evt = AftoryClient.DeploymentEvent(Sample);
        var (parsed, issues) = await new IngestEventValidator().ParseAsync(Encoding.UTF8.GetBytes(evt.ToJsonString()), CancellationToken.None);
        Assert.Empty(issues);
        Assert.Equal("pipeline", parsed!.Kind);
        Assert.Equal("azure-devops-4711-1-deployment-a1", parsed.EventId);
        Assert.Equal("lab-app-b102", parsed.ClaimedReleaseExternalId);
        // Same run, attempt and node: same event. A re-run of the stage is a new one.
        Assert.Equal(evt.ToJsonString(), AftoryClient.DeploymentEvent(Sample).ToJsonString());
        Assert.NotEqual(parsed.EventId, (string?)AftoryClient.DeploymentEvent(Sample with { Attempt = 2 })["eventId"]);
    }

    [Fact]
    public async Task Each_input_goes_to_its_own_endpoint_with_the_credential_as_bearer()
    {
        var handler = new Scripted(HttpStatusCode.Created, HttpStatusCode.Accepted, HttpStatusCode.OK);
        var client = Client(handler);
        Assert.Equal(EmitOutcome.Accepted, (await client.RegisterReleaseAsync("lab app", "{}", CancellationToken.None)).Outcome);
        Assert.Equal(EmitOutcome.Accepted, (await client.ImportSbomAsync("lab-app", "lab-app-b102", "{}", CancellationToken.None)).Outcome);
        Assert.Equal(EmitOutcome.AlreadyKnown, (await client.DeploymentAsync(Sample, CancellationToken.None)).Outcome);
        Assert.Equal(["/api/v1/integration/products/lab%20app/releases", "/api/v1/integration/products/lab-app/releases/lab-app-b102/sbom-imports",
            "/api/v1/ingest/events"], handler.Requests.Select(r => r.RequestUri!.AbsolutePath));
        Assert.All(handler.Requests, r => Assert.Equal("Bearer aft_token", r.Headers.Authorization!.ToString()));
        Assert.Equal("application/vnd.cyclonedx+json", handler.Requests[1].Content!.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task Unavailable_answers_are_retried_and_refusals_are_not()
    {
        var flaky = new Scripted(0, HttpStatusCode.ServiceUnavailable, HttpStatusCode.Created);
        var ok = await Client(flaky).RegisterReleaseAsync("lab-app", "{}", CancellationToken.None);
        Assert.Equal((EmitOutcome.Accepted, 0, 3), (ok.Outcome, ok.ExitCode, flaky.Requests.Count));

        var down = new Scripted(HttpStatusCode.TooManyRequests);
        var gaveUp = await Client(down).RegisterReleaseAsync("lab-app", "{}", CancellationToken.None);
        Assert.Equal((EmitOutcome.Unavailable, 3, 3), (gaveUp.Outcome, gaveUp.ExitCode, down.Requests.Count));

        var refused = new Scripted(HttpStatusCode.Conflict);
        var conflict = await Client(refused).RegisterReleaseAsync("lab-app", "{}", CancellationToken.None);
        Assert.Equal((EmitOutcome.Rejected, 1, 1), (conflict.Outcome, conflict.ExitCode, refused.Requests.Count));
    }

    [Fact]
    public async Task The_manifest_of_a_publish_directory_is_a_valid_release_manifest()
    {
        var dir = Directory.CreateTempSubdirectory("aftory-emit-");
        try
        {
            foreach (var name in new[] { "aftory-emit.dll", "Aftory.Domain.dll" })
            {
                File.Copy(Path.Combine(AppContext.BaseDirectory, name), Path.Combine(dir.FullName, name));
            }

            // Not an assembly: left out of the identity.
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "native.dll"), "not a PE file");
            var output = new StringWriter();
            var exit = await Cli.RunAsync(["manifest", "--release", "app-b1", "--version", "1.0.0", "--publish-dir", dir.FullName], output, TextWriter.Null,
                _ => null, null, CancellationToken.None);
            Assert.Equal(0, exit);
            var parsed = ReleaseManifest.Parse(JsonDocument.Parse(output.ToString()).RootElement);
            Assert.NotNull(parsed.Manifest);
            Assert.Equal(["Aftory.Domain.dll", "aftory-emit.dll"], parsed.Manifest.Artifacts.Select(a => a.Name));
            Assert.All(parsed.Manifest.Artifacts, a => Assert.NotNull(a.Mvid));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("AFTORY_TOKEN missing")]
    [InlineData("--token on the command line")]
    [InlineData("plain http to another host")]
    [InlineData("unknown command")]
    public async Task Misuse_is_refused_before_anything_is_sent(string case_)
    {
        var env = new Dictionary<string, string?> { ["AFTORY_TOKEN"] = "aft_token", ["AFTORY_URL"] = "https://aftory.test" };
        string[] args = ["deployment", "--installation", "i", "--node", "n", "--release", "r", "--run", "1"];
        switch (case_)
        {
            case "AFTORY_TOKEN missing":
                env["AFTORY_TOKEN"] = null;
                break;
            case "--token on the command line":
                args = [.. args, "--token", "aft_token"];
                break;
            case "plain http to another host":
                env["AFTORY_URL"] = "http://aftory.example";
                break;
            default:
                args[0] = "delete";
                break;
        }

        var error = new StringWriter();
        Assert.Equal(2, await Cli.RunAsync(args, TextWriter.Null, error, name => env.GetValueOrDefault(name), null, CancellationToken.None));
        Assert.DoesNotContain("aft_token", error.ToString(), StringComparison.Ordinal);
    }
}
