// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Diagnostics;
using System.Text.Json.Nodes;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-110, T-SDK-01 for Go and Rust: an application that is one static file, with its libraries and the Collector SDK
/// inside, against a real Aftory. The only artifact is the running executable, so an update is complete or it did not happen.
/// </summary>
/// <remarks>
/// Runs only from <c>lab/lab.sh go</c> and <c>lab/lab.sh rust</c>, which set AFTORY_LAB_GO and AFTORY_LAB_RUST to the lab
/// directory; without them the tests return. Expectations were written first: lab/EXPECTED.md, section "Collector SDK dla Go
/// i Rust". Results and the events the collector sent go to lab/fixtures/; every divergence fails the test.
/// </remarks>
public abstract class SingleFileCollectorTests : CollectorLab
{
    private readonly CollectorLabSetup _setup;
    private readonly string _compiler;
    private readonly string _oldLibrary;
    private readonly string _newLibrary;
    private string _version;

    protected SingleFileCollectorTests(PostgresApiFactory factory, CollectorLabSetup setup, string compiler, string oldLibrary, string newLibrary)
        : base(factory, setup)
    {
        _setup = setup;
        _compiler = _version = compiler;
        _oldLibrary = oldLibrary;
        _newLibrary = newLibrary;
    }

    protected override string RuntimeVersion() => _version;

    protected override async Task RunAsync()
    {
        string b101 = $"lab-{_setup.Language}-b101", b102 = $"lab-{_setup.Language}-b102", b103 = $"lab-{_setup.Language}-b103";
        _version = (await ToolAsync(_compiler, _compiler == "go" ? "version" : "--version")).Trim();
        foreach (var build in new[] { b101, b102, b103 })
        {
            await RegisterAsync(build, async label => JsonNode.Parse(await ToolAsync(Path.Combine(Out, "work", "manifest"),
                "--release", build, "--version", label, "--application-directory", Path.Combine(Out, build)))!);
        }

        // 6. The default policy does not list the method yet: the observation is kept but quarantined, and the log says so.
        var dir = await CopyAsync(b102, "policy");
        await LaunchAsync(Server(dir), request: true);
        ExpectQuarantine("6 policy without the method", await NextObservationAsync("6-method-not-in-policy"));
        await Task.Delay(500);
        var warned = ProcessLog().Contains("method_not_in_policy", StringComparison.Ordinal);
        Record("6 warning in the application's log", "method_not_in_policy", warned ? "method_not_in_policy" : "nothing", warned);
        Stop();
        await AllowMethodAsync();

        // 1. and 2.
        dir = await CopyAsync(b102, _setup.Node);
        await LaunchAsync(Server(dir), request: true);
        var first = await NextObservationAsync("1-startup");
        var names = string.Join(", ", (await PayloadAsync(first))["artifacts"]!.AsArray().Select(a => a!["name"]!.GetValue<string>()));
        ExpectRecognition("1 start b102", first, "verified_observation", b102, also: names == "shopd", alsoText: $"artifacts: {names}");
        var state = await NodeStateAsync();
        Record("1 node evidence", $"verified_observation, {b102}", state, state == $"verified_observation, {b102}");
        var second = await NextObservationAsync("2-heartbeat");
        var sameProcess = SameProcess(await PayloadAsync(first), await PayloadAsync(second));
        ExpectRecognition("2 heartbeat", second, "verified_observation", b102, also: sameProcess, alsoText: $"same processStartedAt: {Yes(sameProcess)}");

        // 3. The executable of b103 put in place of the running one, without a restart.
        await ReplaceAsync(b103, dir);
        var swapped = await NextObservationAsync("3-heartbeat-after-swap");
        if (Flagged(swapped).Length == 0)
        {
            // A heartbeat that was already on its way when the file changed.
            swapped = await NextObservationAsync("3-heartbeat-after-swap");
        }

        var page = await PageAsync();
        ExpectRecognition("3 swap without restart", swapped, "review_required", b102, also: Flagged(swapped) == "shopd" && Answers(page, "baseline", _newLibrary),
            alsoText: $"flagged {Flagged(swapped)}, app answers: {Page(page)}");

        // 4. The restart makes the update real. b103 has the version label of b102.
        Stop();
        await LaunchAsync(Server(dir), request: true);
        page = await PageAsync();
        ExpectRecognition("4 restart, b103 (label 2.0.1)", await NextObservationAsync("4-after-restart"), "verified_observation", b103,
            also: Answers(page, "hotfix", _oldLibrary), alsoText: $"app answers: {Page(page)}");

        // 5. Replaced between the start and the first look: b102 starts, and its file is already the one of b101 when it looks.
        Stop();
        dir = await CopyAsync(b102, $"{_setup.Node}-early");
        var early = Server(dir);
        early.Environment["LAB_LATE"] = "1500";
        var launch = LaunchAsync(early, request: false);
        await Task.Delay(700);
        await ReplaceAsync(b101, dir);
        await launch;
        var replaced = await NextObservationAsync("5-replaced-before-first-look");
        ExpectRecognition("5 replaced before the first look", replaced, "review_required", b102, also: Flagged(replaced) == "shopd",
            alsoText: $"flagged {Flagged(replaced)}");

        // 7. Back to the older, vulnerable release after b102.
        Stop();
        await LaunchAsync(Server(await CopyAsync(b102, $"{_setup.Node}-rollback")), request: true);
        ExpectRecognition("7 start b102 before the rollback", await NextObservationAsync("7-before-rollback"), "verified_observation", b102);
        Stop();
        dir = await CopyAsync(b101, $"{_setup.Node}-rollback");
        await LaunchAsync(Server(dir), request: true);
        ExpectRecognition("7 rollback to b101", await NextObservationAsync("7-rollback"), "verified_observation", b101);
        state = await NodeStateAsync();
        Record("7 node evidence", $"verified_observation, {b101}", state, state == $"verified_observation, {b101}");

        Stop();
        await ExpectOptOutAsync("8 opt-out", () => LaunchAsync(Server(dir), request: true, optOut: true));
    }

    private static bool Answers(string? page, string variant, string library) => page?.Contains($"{variant}, library {library},", StringComparison.Ordinal) == true;

    /// <summary>The page without the number of the process.</summary>
    private static string Page(string? page) => page?.Split(", process", 2)[0] ?? "nothing";

    /// <summary>A node's own copy of a build.</summary>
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

    /// <summary>Another file under the same name, the way an update does it: the running process keeps the old one.</summary>
    private async Task ReplaceAsync(string build, string dir)
    {
        var file = Path.Combine(dir, "shopd");
        await ToolAsync("cp", Path.Combine(Out, build, "shopd"), file + ".new");
        File.Move(file + ".new", file, overwrite: true);
    }

    private ProcessStartInfo Server(string dir)
    {
        var start = new ProcessStartInfo(Path.Combine(dir, "shopd")) { WorkingDirectory = dir };
        start.Environment["LAB_AFTORY"] = Aftory.ToString();
        return start;
    }
}

public sealed class GoCollectorTests(PostgresApiFactory factory) : SingleFileCollectorTests(factory, Setup, "go", "v0.3.7", "v0.3.8")
{
    private static readonly CollectorLabSetup Setup = new("go", "Go", Environment.GetEnvironmentVariable("AFTORY_LAB_GO"), "collector-sdk-native-v1", "g1", 9136);

    [Fact]
    public Task The_Go_collector_reports_the_running_file_as_written_in_EXPECTED() => RunLabAsync();
}

public sealed class RustCollectorTests(PostgresApiFactory factory) : SingleFileCollectorTests(factory, Setup, "rustc", "1.5.4", "1.5.5")
{
    private static readonly CollectorLabSetup Setup = new("rust", "Rust", Environment.GetEnvironmentVariable("AFTORY_LAB_RUST"), "collector-sdk-native-v1", "r1", 9137);

    [Fact]
    public Task The_Rust_collector_reports_the_running_file_as_written_in_EXPECTED() => RunLabAsync();
}
