// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-107, T-SDK-01 for Node.js: the Node.js lab builds run as a cluster of three workers with the Collector SDK, against
/// a real Aftory. Besides the steps of the other languages: one report for all workers, workers replaced while the primary
/// stays, a return to an older release and an application bundled into one file.
/// </summary>
/// <remarks>
/// Runs only from <c>lab/lab.sh node</c>, which builds the lab builds and sets AFTORY_LAB_NODE to the lab directory;
/// without it the test returns. Expectations were written first: lab/EXPECTED.md, section "Collector SDK dla Node.js".
/// Results and the events the collector sent go to lab/fixtures/node/collector/; every divergence fails the test.
/// </remarks>
public sealed class NodeCollectorTests(PostgresApiFactory factory) : CollectorLab(factory, Setup)
{
    private static readonly CollectorLabSetup Setup =
        new("node", "Node.js", Environment.GetEnvironmentVariable("AFTORY_LAB_NODE"), "collector-sdk-node-v1", "n1", 9133);

    private string _version = "node";

    [Fact]
    public Task The_Node_collector_reports_what_the_workers_run_as_written_in_EXPECTED() => RunLabAsync();

    protected override string RuntimeVersion() => _version;

    protected override async Task RunAsync()
    {
        _version = $"Node.js {(await ToolAsync("node", "--version")).Trim()}";
        var command = Path.Combine(Setup.LabDir!, "..", "src", "CollectorNode", "bin", "aftory-collector.js");
        foreach (var build in new[] { "lab-node-b101", "lab-node-b102", "lab-node-b103", "lab-node-b104" })
        {
            await RegisterAsync(build, async label => JsonNode.Parse(await ToolAsync("node", command, "manifest",
                "--release", build, "--version", label, "--application-directory", Path.Combine(Out, build)))!);
        }

        // 6. The default policy does not list the method yet: the observation is kept but quarantined, and the log says so.
        var dir = await CopyAsync("lab-node-b102", "policy");
        await LaunchAsync(Node(dir), request: true);
        ExpectQuarantine("6 policy without the method", await NextObservationAsync("6-method-not-in-policy"));
        await Task.Delay(500);
        var warned = ProcessLog().Contains("method_not_in_policy", StringComparison.Ordinal);
        Record("6 warning in the application's log", "method_not_in_policy", warned ? "method_not_in_policy" : "nothing", warned);
        Stop();
        await AllowMethodAsync();

        // 1. and 2. Three workers, one report at each heartbeat.
        dir = await CopyAsync("lab-node-b102", Setup.Node);
        var before = await CountAsync();
        await LaunchAsync(Node(dir), request: true);
        var first = await NextObservationAsync("1-startup");
        ExpectRecognition("1 start b102", first, "verified_observation", "lab-node-b102");
        var state = await NodeStateAsync();
        Record("1 node evidence", "verified_observation, lab-node-b102", state, state == "verified_observation, lab-node-b102");
        await Task.Delay(TimeSpan.FromSeconds(24));
        var second = await NextObservationAsync("2-heartbeat");
        var events = await CountAsync() - before;
        var sameProcess = SameProcess(await PayloadAsync(first), await PayloadAsync(second));
        ExpectRecognition("2 heartbeat of three workers", second, "verified_observation", "lab-node-b102", also: sameProcess && events is 2 or 3,
            alsoText: $"same processStartedAt: {Yes(sameProcess)}, {events} events in 25 s");

        // 3. The files of lodash 4.17.20 put in place of 4.18.1 without a restart; the package still says 4.18.1.
        var lodash = Path.Combine(dir, "node_modules", "lodash");
        var says = await File.ReadAllBytesAsync(Path.Combine(lodash, "package.json"));
        Directory.Delete(lodash, recursive: true);
        await ToolAsync("cp", "-a", Path.Combine(Out, "lab-node-b101", "node_modules", "lodash"), lodash);
        await File.WriteAllBytesAsync(Path.Combine(lodash, "package.json"), says);
        var swapped = await NextObservationAsync("3-heartbeat-after-swap");
        if (Flagged(swapped).Length == 0)
        {
            // A heartbeat that was already on its way when the files changed.
            swapped = await NextObservationAsync("3-heartbeat-after-swap");
        }

        var page = await PageAsync();
        ExpectRecognition("3 swap without restart", swapped, "review_required", "lab-node-b102",
            also: Flagged(swapped) == "tree:lodash@4.18.1" && page?.Contains("lodash 4.18.1", StringComparison.Ordinal) == true,
            alsoText: $"flagged {Flagged(swapped)}, app answers: {Page(page)}");

        // 4. Restart on the mixed files: no registered release.
        Stop();
        await LaunchAsync(Node(dir), request: true);
        page = await PageAsync();
        ExpectRecognition("4 restart on the mixed files", await NextObservationAsync("4-after-restart"), "unverified", null,
            also: page?.Contains("lodash 4.17.20", StringComparison.Ordinal) == true, alsoText: $"app answers: {Page(page)}");

        // 5. b103: the same version label as b102, another build.
        Stop();
        await LaunchAsync(Node(await CopyAsync("lab-node-b103", "n1-b103")), request: true);
        ExpectRecognition("5 start b103 (label 2.0.1)", await NextObservationAsync("5-b103"), "verified_observation", "lab-node-b103");

        // 7. b102 runs; the files of b103 replace it and the primary gets a SIGHUP: it stays, its workers are new.
        Stop();
        dir = await CopyAsync("lab-node-b102", "n1-reload");
        await LaunchAsync(Node(dir), request: true);
        ExpectRecognition("7 start b102 before the reload", await NextObservationAsync("7-before-reload"), "verified_observation", "lab-node-b102");
        Directory.Delete(Path.Combine(dir, "node_modules"), recursive: true);
        await ToolAsync("cp", "-a", Path.Combine(Out, "lab-node-b103") + "/.", dir);
        await ToolAsync("kill", "-HUP", ProcessId.ToString(CultureInfo.InvariantCulture));
        await Task.Delay(TimeSpan.FromSeconds(5));
        var reloaded = await NextObservationAsync("7-after-reload");
        page = await PageAsync();
        ExpectRecognition("7 new workers with the files of b103", reloaded, "verified_observation", "lab-node-b103",
            also: page?.Contains("hotfix, lodash 4.17.20", StringComparison.Ordinal) == true, alsoText: $"app answers: {Page(page)}");

        // 8. Back to the older, vulnerable release after b102.
        Stop();
        await LaunchAsync(Node(await CopyAsync("lab-node-b102", "n1-rollback")), request: true);
        ExpectRecognition("8 start b102 before the rollback", await NextObservationAsync("8-before-rollback"), "verified_observation", "lab-node-b102");
        Stop();
        dir = await CopyAsync("lab-node-b101", "n1-rollback");
        await LaunchAsync(Node(dir), request: true);
        ExpectRecognition("8 rollback to b101", await NextObservationAsync("8-rollback"), "verified_observation", "lab-node-b101");
        state = await NodeStateAsync();
        Record("8 node evidence", "verified_observation, lab-node-b101", state, state == "verified_observation, lab-node-b101");

        // 9. The application, its packages and the collector in one file.
        Stop();
        await LaunchAsync(Node(await CopyAsync("lab-node-b104", "n1-bundle")), request: true);
        var bundle = await NextObservationAsync("9-bundle");
        var trees = string.Join(", ", (await PayloadAsync(bundle))["artifacts"]!.AsArray().Select(a => a!["name"]!.GetValue<string>()));
        ExpectRecognition("9 bundle", bundle, "verified_observation", "lab-node-b104", also: trees == "tree:app", alsoText: $"artifacts: {trees}");

        Stop();
        await ExpectOptOutAsync("10 opt-out", () => LaunchAsync(Node(dir), request: true, optOut: true));
    }

    /// <summary>The page without the numbers of the process and the request.</summary>
    private static string Page(string? page) => page?.Split(", process", 2)[0] ?? "nothing";

    /// <summary>A node's own copy of a build, with the dates of the files.</summary>
    private async Task<string> CopyAsync(string build, string node)
    {
        var dir = Path.Combine(Out, "nodes", node);
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(dir)!);
        await ToolAsync("cp", "-a", Path.Combine(Out, build), dir);
        return dir;
    }

    private ProcessStartInfo Node(string dir)
    {
        var start = new ProcessStartInfo("node", ["main.cjs"]) { WorkingDirectory = dir };
        start.Environment["LAB_AFTORY"] = Aftory.ToString();
        return start;
    }
}
