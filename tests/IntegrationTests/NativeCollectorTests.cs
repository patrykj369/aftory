// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-108, T-SDK-01 for C and C++: the C++ lab builds run as a server with three forked workers and the Collector SDK,
/// against a real Aftory. Besides the steps of the other languages: one report for all workers, workers replaced while the
/// server stays, a return to an older release and an application with everything linked into one file.
/// </summary>
/// <remarks>
/// Runs only from <c>lab/lab.sh native</c>, which builds the lab builds and sets AFTORY_LAB_NATIVE to the lab directory;
/// without it the test returns. Expectations were written first: lab/EXPECTED.md, section "Collector SDK dla C i C++".
/// Results and the events the collector sent go to lab/fixtures/native/collector/; every divergence fails the test.
/// </remarks>
public sealed class NativeCollectorTests(PostgresApiFactory factory) : CollectorLab(factory, Setup)
{
    private static readonly CollectorLabSetup Setup =
        new("native", "C++", Environment.GetEnvironmentVariable("AFTORY_LAB_NATIVE"), "collector-sdk-native-v1", "c1", 9134);

    private string _version = "native";

    [Fact]
    public Task The_native_collector_reports_what_the_workers_run_as_written_in_EXPECTED() => RunLabAsync();

    protected override string RuntimeVersion() => _version;

    protected override async Task RunAsync()
    {
        _version = (await ToolAsync("ldd", "--version")).Split('\n')[0].Trim();
        var command = Path.Combine(Out, "work", "lab-native-b102", "collector", "aftory-native-manifest");
        foreach (var build in new[] { "lab-native-b101", "lab-native-b102", "lab-native-b103", "lab-native-b104" })
        {
            await RegisterAsync(build, async label => JsonNode.Parse(await ToolAsync(command,
                "--release", build, "--version", label, "--application-directory", Path.Combine(Out, build)))!);
        }

        // 6. The default policy does not list the method yet: the observation is kept but quarantined, and the log says so.
        var dir = await CopyAsync("lab-native-b102", "policy");
        await LaunchAsync(Server(dir), request: true);
        ExpectQuarantine("6 policy without the method", await NextObservationAsync("6-method-not-in-policy"));
        await Task.Delay(500);
        var warned = ProcessLog().Contains("method_not_in_policy", StringComparison.Ordinal);
        Record("6 warning in the application's log", "method_not_in_policy", warned ? "method_not_in_policy" : "nothing", warned);
        Stop();
        await AllowMethodAsync();

        // 1. and 2. Three workers, one report at each heartbeat.
        dir = await CopyAsync("lab-native-b102", Setup.Node);
        var before = await CountAsync();
        await LaunchAsync(Server(dir), request: true);
        var first = await NextObservationAsync("1-startup");
        ExpectRecognition("1 start b102", first, "verified_observation", "lab-native-b102");
        var state = await NodeStateAsync();
        Record("1 node evidence", "verified_observation, lab-native-b102", state, state == "verified_observation, lab-native-b102");
        await Task.Delay(TimeSpan.FromSeconds(24));
        var second = await NextObservationAsync("2-heartbeat");
        var events = await CountAsync() - before;
        var sameProcess = SameProcess(await PayloadAsync(first), await PayloadAsync(second));
        ExpectRecognition("2 heartbeat of three workers", second, "verified_observation", "lab-native-b102", also: sameProcess && events is 2 or 3,
            alsoText: $"same processStartedAt: {Yes(sameProcess)}, {events} events in 25 s");

        // 3. lz4 1.9.3 put in place of 1.10.0 without a restart.
        var old = Path.Combine(Out, "lab-native-b101", "lib", "liblz4.so.1");
        await ReplaceAsync(old, Path.Combine(dir, "lib", "liblz4.so.1"));
        var swapped = await NextObservationAsync("3-heartbeat-after-swap");
        if (Flagged(swapped).Length == 0)
        {
            // A heartbeat that was already on its way when the files changed.
            swapped = await NextObservationAsync("3-heartbeat-after-swap");
        }

        var page = await PageAsync();
        ExpectRecognition("3 swap without restart", swapped, "review_required", "lab-native-b102",
            also: Flagged(swapped) == "liblz4.so.1" && page?.Contains("lz4 1.10.0", StringComparison.Ordinal) == true,
            alsoText: $"flagged {Flagged(swapped)}, app answers: {Page(page)}");

        // 4. Restart on the mixed files: no registered release.
        Stop();
        await LaunchAsync(Server(dir), request: true);
        page = await PageAsync();
        ExpectRecognition("4 restart on the mixed files", await NextObservationAsync("4-after-restart"), "unverified", null,
            also: page?.Contains("lz4 1.9.3", StringComparison.Ordinal) == true, alsoText: $"app answers: {Page(page)}");

        // 5. b103: the same version label as b102, another build.
        Stop();
        await LaunchAsync(Server(await CopyAsync("lab-native-b103", "c1-b103")), request: true);
        ExpectRecognition("5 start b103 (label 2.0.1)", await NextObservationAsync("5-b103"), "verified_observation", "lab-native-b103");

        // 7. b102 runs; the libraries of b103 replace its own and the server gets a SIGHUP: it stays, its workers are new.
        Stop();
        dir = await CopyAsync("lab-native-b102", "c1-reload");
        await LaunchAsync(Server(dir), request: true);
        ExpectRecognition("7 start b102 before the reload", await NextObservationAsync("7-before-reload"), "verified_observation", "lab-native-b102");
        foreach (var library in new[] { "libshop.so", "liblz4.so.1" })
        {
            await ReplaceAsync(Path.Combine(Out, "lab-native-b103", "lib", library), Path.Combine(dir, "lib", library));
        }

        await ToolAsync("kill", "-HUP", ProcessId.ToString(CultureInfo.InvariantCulture));
        await Task.Delay(TimeSpan.FromSeconds(5));
        var reloaded = await NextObservationAsync("7-after-reload");
        page = await PageAsync();
        ExpectRecognition("7 new workers with the libraries of b103", reloaded, "verified_observation", "lab-native-b103",
            also: page?.Contains("hotfix, lz4 1.9.3", StringComparison.Ordinal) == true, alsoText: $"app answers: {Page(page)}");

        // 8. Back to the older, vulnerable release after b102.
        Stop();
        await LaunchAsync(Server(await CopyAsync("lab-native-b102", "c1-rollback")), request: true);
        ExpectRecognition("8 start b102 before the rollback", await NextObservationAsync("8-before-rollback"), "verified_observation", "lab-native-b102");
        Stop();
        dir = await CopyAsync("lab-native-b101", "c1-rollback");
        await LaunchAsync(Server(dir), request: true);
        ExpectRecognition("8 rollback to b101", await NextObservationAsync("8-rollback"), "verified_observation", "lab-native-b101");
        state = await NodeStateAsync();
        Record("8 node evidence", "verified_observation, lab-native-b101", state, state == "verified_observation, lab-native-b101");

        // 9. The application, its libraries and the collector in one file.
        Stop();
        await LaunchAsync(Server(await CopyAsync("lab-native-b104", "c1-static")), request: true);
        var one = await NextObservationAsync("9-static");
        var names = string.Join(", ", (await PayloadAsync(one))["artifacts"]!.AsArray().Select(a => a!["name"]!.GetValue<string>()));
        ExpectRecognition("9 static linking", one, "verified_observation", "lab-native-b104", also: names == "shopd", alsoText: $"artifacts: {names}");

        Stop();
        await ExpectOptOutAsync("10 opt-out", () => LaunchAsync(Server(dir), request: true, optOut: true));
    }

    /// <summary>The page without the number of the process.</summary>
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

    /// <summary>Another file under the same name, the way an update does it: a process that has the old one open keeps it.</summary>
    private static async Task ReplaceAsync(string from, string to)
    {
        await ToolAsync("cp", from, to + ".new");
        File.Move(to + ".new", to, overwrite: true);
    }

    private ProcessStartInfo Server(string dir)
    {
        var start = new ProcessStartInfo(Path.Combine(dir, "bin", "shopd")) { WorkingDirectory = dir };
        start.Environment["LAB_AFTORY"] = Aftory.ToString();
        return start;
    }
}
