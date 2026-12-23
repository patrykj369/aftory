// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Diagnostics;
using System.Text.Json.Nodes;
using Aftory.Emitter;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-089, T-SDK-01 for the JVM: the three Java lab builds run as real JVM processes with the Collector SDK as a Java
/// agent, against a real Aftory. Start, heartbeat, a JAR swapped without restart, a restart on the mixed files, another
/// build with the same version label, a policy without the method and the opt-out.
/// </summary>
/// <remarks>
/// Runs only from <c>lab/lab.sh java</c>, which builds the agent and the lab builds and sets AFTORY_LAB_JAVA to the lab
/// directory; without it the test returns. Expectations were written first: lab/EXPECTED.md, section "Collector SDK dla
/// JVM". Results and the events the agent sent go to lab/fixtures/java/collector/; every divergence fails the test.
/// </remarks>
public sealed class JavaCollectorTests(PostgresApiFactory factory) : CollectorLab(factory, Setup)
{
    private static readonly CollectorLabSetup Setup = new("java", "JVM", Environment.GetEnvironmentVariable("AFTORY_LAB_JAVA"), "collector-sdk-jvm-v1", "j1", 9131);
    private string _version = "java";

    [Fact]
    public Task The_JVM_collector_reports_what_the_JVM_runs_as_written_in_EXPECTED() => RunLabAsync();

    protected override string RuntimeVersion() => _version;

    protected override async Task RunAsync()
    {
        _version = (await ToolAsync("java", "-version")).Split('\n').First(l => l.Contains(" version ", StringComparison.Ordinal)).Trim();
        foreach (var build in new[] { "lab-java-b101", "lab-java-b102", "lab-java-b103" })
        {
            await RegisterAsync(build, label => Task.FromResult<JsonNode>(ReleaseManifestBuilder.BuildJvm(build, label, Path.Combine(Out, build))));
        }

        // 6. The default policy does not list the JVM method yet: the observation is kept but quarantined.
        var dir = Path.Combine(Out, "nodes", "policy");
        Copy("lab-java-b102", dir);
        await LaunchAsync(Java(dir), request: false);
        ExpectQuarantine("6 policy without the method", await NextObservationAsync("6-method-not-in-policy"));
        Stop();
        await AllowMethodAsync();

        // 1. Start b102, no request yet: Commons Text is not loaded, its start-up digest still matches.
        dir = Path.Combine(Out, "nodes", Setup.Node);
        Copy("lab-java-b102", dir);
        await LaunchAsync(Java(dir), request: false);
        var first = await NextObservationAsync("1-startup");
        var firstEvent = await PayloadAsync(first);
        var notLoaded = Artifact(firstEvent, "commons-text-1.10.0.jar")?["loaded"]?.GetValue<bool>() == false;
        ExpectRecognition("1 start b102", first, "verified_observation", "lab-java-b102",
            also: notLoaded, alsoText: notLoaded ? "commons-text loaded: false" : "commons-text reported as loaded");
        var state = await NodeStateAsync();
        Record("1 node evidence", "verified_observation, lab-java-b102", state, state == "verified_observation, lab-java-b102");

        // 2. Heartbeat after real traffic: a new observation of the same process.
        await RequestAsync();
        var second = await NextObservationAsync("2-heartbeat");
        var secondEvent = await PayloadAsync(second);
        var sameProcess = SameProcess(firstEvent, secondEvent);
        var loadedNow = Artifact(secondEvent, "commons-text-1.10.0.jar")?["loaded"] is null;
        ExpectRecognition("2 heartbeat", second, "verified_observation", "lab-java-b102", also: sameProcess && loadedNow,
            alsoText: $"same processStartedAt: {Yes(sameProcess)}, commons-text loaded: {Yes(loadedNow)}");

        // 3. Commons Text 1.9 put in place of 1.10.0 without a restart, under the same file name.
        var target = Path.Combine(dir, "lib", "commons-text-1.10.0.jar");
        File.Copy(Path.Combine(Out, "lab-java-b101", "lib", "commons-text-1.9.jar"), target + ".new");
        File.Move(target, target + ".old");
        File.Move(target + ".new", target);
        var swapped = await NextObservationAsync("3-heartbeat-after-swap");
        var answering = await RequestAsync();
        ExpectRecognition("3 swap without restart", swapped, "review_required", "lab-java-b102", also: Flagged(swapped) == "commons-text-1.10.0.jar" && answering,
            alsoText: $"flagged {Flagged(swapped)}, app answering: {Yes(answering)}");

        // 4. Restart on the mixed files: no registered release.
        Stop();
        await LaunchAsync(Java(dir), request: true);
        ExpectRecognition("4 restart on the mixed files", await NextObservationAsync("4-after-restart"), "unverified", null);

        // 5. b103: the same version label as b102, another build.
        Stop();
        dir = Path.Combine(Out, "nodes", "j1-b103");
        Copy("lab-java-b103", dir);
        await LaunchAsync(Java(dir), request: true);
        ExpectRecognition("5 start b103 (label 2.0.1)", await NextObservationAsync("5-b103"), "verified_observation", "lab-java-b103");

        Stop();
        await ExpectOptOutAsync("7 opt-out", () => LaunchAsync(Java(dir), request: true, optOut: true));
    }

    private void Copy(string build, string dir)
    {
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }

        Directory.CreateDirectory(Path.Combine(dir, "lib"));
        var from = Path.Combine(Out, build);
        File.Copy(Path.Combine(from, "lab-java-app.jar"), Path.Combine(dir, "lab-java-app.jar"));
        foreach (var file in Directory.EnumerateFiles(Path.Combine(from, "lib")))
        {
            File.Copy(file, Path.Combine(dir, "lib", Path.GetFileName(file)));
        }
    }

    private ProcessStartInfo Java(string dir) => new("java",
    [
        $"-javaagent:{Path.Combine(Out, "aftory-collector.jar")}", "-Daftory.collector.enabled=true", $"-Daftory.collector.endpoint={Aftory}",
        $"-Daftory.collector.installationExternalId={Setup.Installation}", $"-Daftory.collector.nodeExternalId={Setup.Node}",
        "-Daftory.collector.heartbeatInterval=10", "-jar", "lab-java-app.jar",
    ])
    {
        WorkingDirectory = dir,
    };
}
