// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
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

    [Theory]
    [InlineData("Succeeded", "succeeded")]
    [InlineData("SucceededWithIssues", "succeeded")]
    [InlineData("Canceled", "canceled")]
    [InlineData("success", "succeeded")]
    [InlineData("failure", "failed")]
    [InlineData("cancelled", "canceled")]
    public void The_job_status_of_Azure_DevOps_and_GitHub_Actions_maps_to_the_contract(string status, string result) =>
        Assert.Equal(result, Cli.Result(status));

    [Fact]
    public void A_skipped_job_is_not_a_deployment_result() => Assert.Throws<ArgumentException>(() => Cli.Result("skipped"));

    [Theory]
    [InlineData("out/app.spdx.json", "application/spdx+json")]
    [InlineData("out/app.spdx", "text/spdx")]
    [InlineData("out/bom.xml", "application/vnd.cyclonedx+xml")]
    [InlineData("out/bom.json", "application/vnd.cyclonedx+json")]
    public async Task The_sbom_media_type_follows_the_format_of_the_file(string file, string mediaType)
    {
        var handler = new Scripted(HttpStatusCode.Accepted);
        await Client(handler).ImportSbomAsync("lab-app", "lab-app-b102", "x", AftoryClient.SbomFormatOf(file), CancellationToken.None);
        Assert.Equal(mediaType, handler.Requests[0].Content!.Headers.ContentType!.MediaType);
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

    /// <summary>A minimal JAR: a zip with a manifest, as a build tool writes one.</summary>
    private static void Jar(string path, string content, string? manifest = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create);
        using (var writer = new StreamWriter(zip.CreateEntry("META-INF/MANIFEST.MF").Open()))
        {
            writer.Write("Manifest-Version: 1.0\r\n" + (manifest ?? "") + "\r\n");
        }

        using var entry = new StreamWriter(zip.CreateEntry("content.txt").Open());
        entry.Write(content);
    }

    [Fact]
    public async Task The_manifest_of_a_jvm_application_names_every_jar_by_sha256_without_the_collector()
    {
        var dir = Directory.CreateTempSubdirectory("aftory-emit-jvm-");
        try
        {
            Jar(Path.Combine(dir.FullName, "app.jar"), "app");
            Jar(Path.Combine(dir.FullName, "lib", "commons-text-1.10.0.jar"), "text");
            Jar(Path.Combine(dir.FullName, "lib", "aftory-collector.jar"), "agent", "Premain-Class: aftory.collector.Agent\r\n");
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "application.yml"), "not part of the identity");
            var output = new StringWriter();
            var exit = await Cli.RunAsync(["manifest", "--kind", "jvm", "--release", "java-b1", "--version", "2.0.0", "--publish-dir", dir.FullName], output,
                TextWriter.Null, _ => null, null, CancellationToken.None);

            Assert.Equal(0, exit);
            var parsed = ReleaseManifest.Parse(JsonDocument.Parse(output.ToString()).RootElement);
            Assert.NotNull(parsed.Manifest);
            Assert.Equal(["app.jar", "commons-text-1.10.0.jar"], parsed.Manifest.Artifacts.Select(a => a.Name));
            Assert.All(parsed.Manifest.Artifacts, a => Assert.Null(a.Mvid));
            var digest = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Combine(dir.FullName, "app.jar"))));
            Assert.Equal(digest, parsed.Manifest.Artifacts[0].Digest);

            // Two different files with one name: Aftory matches by name, so the manifest is refused instead of guessed.
            Jar(Path.Combine(dir.FullName, "plugins", "app.jar"), "another app");
            var error = new StringWriter();
            Assert.NotEqual(0, await Cli.RunAsync(["manifest", "--kind", "jvm", "--release", "java-b1", "--version", "2.0.0", "--publish-dir", dir.FullName],
                TextWriter.Null, error, _ => null, null, CancellationToken.None));
            Assert.Contains("app.jar", error.ToString(), StringComparison.Ordinal);
            Assert.Equal(2, await Cli.RunAsync(["manifest", "--kind", "python", "--release", "r", "--version", "1", "--publish-dir", dir.FullName], TextWriter.Null,
                TextWriter.Null, _ => null, null, CancellationToken.None));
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

    private static string[] Components(JsonObject manifest, string file) =>
        [.. manifest["artifacts"]!.AsArray().Single(a => (string)a!["name"]! == file)!["components"]?.AsArray().Select(c => (string)c!) ?? []];

    [Fact]
    public void A_dotnet_manifest_names_the_package_of_each_file()
    {
        // docs/108: this very test project. The package has another name than its file, which nobody could guess.
        var manifest = ReleaseManifestBuilder.Build("r", "1", AppContext.BaseDirectory);
        Assert.StartsWith("pkg:nuget/xunit.extensibility.core@", Assert.Single(Components(manifest, "xunit.core.dll")), StringComparison.Ordinal);
        Assert.Empty(Components(manifest, "Aftory.Domain.dll"));
        using var parsed = JsonDocument.Parse(manifest.ToJsonString());
        Assert.Empty(ReleaseManifest.Parse(parsed.RootElement).Errors);
    }

    [Fact]
    public void A_jvm_manifest_names_the_Maven_artifacts_inside_a_jar()
    {
        var folder = Directory.CreateTempSubdirectory("aftory-jar-");
        try
        {
            void Jar(string name, params (string Path, string Text)[] entries)
            {
                using var zip = ZipFile.Open(Path.Combine(folder.FullName, name), ZipArchiveMode.Create);
                foreach (var (path, text) in entries)
                {
                    using var writer = new StreamWriter(zip.CreateEntry(path).Open());
                    writer.Write(text);
                }
            }

            Jar("shop-all.jar", ("META-INF/maven/org.yaml/snakeyaml/pom.properties", "#Generated\r\nversion=1.33\r\ngroupId=org.yaml\r\nartifactId=snakeyaml\r\n"),
                ("META-INF/maven/com.acme/shop/pom.properties", "groupId=com.acme\nartifactId=shop\nversion=3.0"),
                ("META-INF/maven/broken/pom.properties", "version=1"));
            Jar("plain.jar", ("A.class", "x"));

            var manifest = ReleaseManifestBuilder.BuildJvm("r", "1", folder.FullName);
            Assert.Equal(["pkg:maven/com.acme/shop@3.0", "pkg:maven/org.yaml/snakeyaml@1.33"], Components(manifest, "shop-all.jar"));
            Assert.Empty(Components(manifest, "plain.jar"));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
