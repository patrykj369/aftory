// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Evidence;
using Aftory.Emitter;
using Aftory.Infrastructure.Evidence;
using Aftory.Measure;
using Aftory.Observation;
using MeasureCli = Aftory.Measure.Cli;

namespace Aftory.UnitTests;

/// <summary>
/// aftory-measure (FR-073, PSCP-042) on a real running .NET process: the MVID comes from the process memory, the file on
/// disk is only compared with it, and the process is neither restarted nor stopped by being measured.
/// </summary>
public sealed class MeasureTests : IDisposable
{
    private const string TargetDll = "Aftory.MeasureTarget.dll";
    private readonly DirectoryInfo _app = Directory.CreateTempSubdirectory("aftory-measure-");
    private readonly List<Process> _processes = [];

    public MeasureTests()
    {
        foreach (var name in new[] { TargetDll, "Aftory.MeasureTarget.runtimeconfig.json", "Aftory.MeasureTarget.deps.json" })
        {
            File.Copy(Path.Combine(AppContext.BaseDirectory, name), Path.Combine(_app.FullName, name));
        }

        // Shipped with the application but never loaded by it: reported from disk as not loaded yet.
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Aftory.Domain.dll"), Path.Combine(_app.FullName, "Aftory.Domain.dll"));
    }

    public void Dispose()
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
        var ready = await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal($"ready {process.Id}", ready);
        return process;
    }

    private static async Task<string> EchoAsync(Process process, string line)
    {
        await process.StandardInput.WriteLineAsync(line);
        await process.StandardInput.FlushAsync();
        return (await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)))!;
    }

    private async Task<(int Exit, JsonObject? Event, string Error)> MeasureAsync(Process process, IProcessReader? reader = null, params string[] extra)
    {
        var file = Path.Combine(_app.FullName, $"event-{Guid.NewGuid():N}.json");
        var error = new StringWriter();
        string[] args = ["--installation", "lab-cust-a-prod", "--node", "a1", "--pid", process.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "--out", file, .. extra];
        var exit = await MeasureCli.RunAsync(args, TextWriter.Null, error, reader ?? new ClrProcessReader(), () => DateTimeOffset.UtcNow, CancellationToken.None);
        return (exit, File.Exists(file) ? JsonNode.Parse(await File.ReadAllTextAsync(file))!.AsObject() : null, error.ToString());
    }

    private static async Task<IngestEvent> ValidAsync(JsonObject evt)
    {
        var (parsed, issues) = await new IngestEventValidator().ParseAsync(Encoding.UTF8.GetBytes(evt.ToJsonString()), CancellationToken.None);
        Assert.Empty(issues);
        return parsed!;
    }

    private ReleaseCandidate Release(string id)
    {
        var manifest = ReleaseManifestBuilder.Build(id, "1.0.0", _app.FullName);
        return new ReleaseCandidate(Guid.NewGuid(), id, [.. manifest["artifacts"]!.AsArray().Select(a => new ReleaseArtifactIdentity(
            (string)a!["name"]!, Guid.Parse((string)a["mvid"]!), (string)a["digest"]!))]);
    }

    /// <summary>A rebuild of the target: the same file with another MVID, put in place the way a deployment does.</summary>
    private Guid ReplaceTarget(Guid mvid)
    {
        var path = Path.Combine(_app.FullName, TargetDll);
        var bytes = File.ReadAllBytes(path);
        var old = mvid.ToByteArray();
        var at = bytes.AsSpan().IndexOf(old);
        Assert.True(at >= 0);
        var replacement = Guid.NewGuid();
        replacement.ToByteArray().CopyTo(bytes, at);
        File.WriteAllBytes(path + ".new", bytes);
        // Renamed away, never overwritten in place: Windows keeps a loaded image locked, Linux keeps the old inode mapped.
        File.Move(path, path + ".old");
        File.Move(path + ".new", path);
        return replacement;
    }

    [Fact]
    public async Task A_running_process_is_measured_from_its_memory_and_keeps_running()
    {
        var process = await StartAsync();
        var startedAt = process.StartTime;
        var release = Release("app-b1");

        var (exit, evt, error) = await MeasureAsync(process);
        Assert.True(exit == 0, error);
        var parsed = await ValidAsync(evt!);
        Assert.Equal(("runtime", RuntimeMeasurement.Method), (parsed.Kind, parsed.Method));
        Assert.StartsWith(".NET ", (string)evt!["runtime"]!, StringComparison.Ordinal);

        // The application's own assemblies only: the shared runtime is not the vendor's release.
        Assert.Equal(["Aftory.Domain.dll", TargetDll], parsed.Artifacts.Select(a => a.Name));
        var target = parsed.Artifacts.Single(a => a.Name == TargetDll);
        var expected = release.Artifacts.Single(a => a.Name == TargetDll);
        Assert.Equal((expected.Mvid, expected.Digest, false), (target.Mvid, target.Digest, target.DiskChangedSinceStartup));
        var notLoaded = evt["artifacts"]!.AsArray().Single(a => (string)a!["name"]! == "Aftory.Domain.dll")!;
        Assert.False((bool)notLoaded["loaded"]!);

        // Measured, not touched: same process, same start, still answering.
        Assert.False(process.HasExited);
        process.Refresh();
        Assert.Equal(startedAt, process.StartTime);
        Assert.Equal("echo after", await EchoAsync(process, "after"));

        // Measuring again is a new observation of the same process: same start, new event id.
        var (_, second, _) = await MeasureAsync(process);
        Assert.Equal((string?)evt["processStartedAt"], (string?)second!["processStartedAt"]);
        Assert.NotEqual((string?)evt["eventId"], (string?)second["eventId"]);

        var recognition = ReleaseRecognition.Recognise(parsed.Kind, parsed.Artifacts, [release], null);
        Assert.Equal((RecognitionStatus.Recognised, EvidenceQuality.VerifiedObservation), (recognition.Status, recognition.Quality));
    }

    [Fact]
    public async Task A_file_replaced_without_restart_is_reported_as_loaded_and_forces_review_until_the_restart()
    {
        var process = await StartAsync();
        var before = Release("app-b1");
        var original = before.Artifacts.Single(a => a.Name == TargetDll).Mvid!.Value;
        var replacement = ReplaceTarget(original);
        var after = Release("app-b2");

        // The process still runs the old code: memory says b1, the disk says b2.
        var (_, evt, _) = await MeasureAsync(process);
        var swapped = await ValidAsync(evt!);
        var target = swapped.Artifacts.Single(a => a.Name == TargetDll);
        Assert.Equal((original, (string?)null, true), (target.Mvid, target.Digest, target.DiskChangedSinceStartup));
        var recognition = ReleaseRecognition.Recognise(swapped.Kind, swapped.Artifacts, [before, after], null);
        Assert.Equal(("app-b1", EvidenceQuality.ReviewRequired), (recognition.Release?.ExternalId, recognition.Quality));
        Assert.Contains(RecognitionReasons.DiskChangedSinceStartup, recognition.Reasons);
        Assert.Equal([TargetDll], recognition.FlaggedArtifacts);
        Assert.Equal("echo still", await EchoAsync(process, "still"));

        // Only a restart loads the new build; the next measurement says so without review.
        process.Kill();
        await process.WaitForExitAsync();
        var restarted = await StartAsync();
        var (_, again, _) = await MeasureAsync(restarted);
        var fresh = await ValidAsync(again!);
        Assert.Equal((replacement, false), (fresh.Artifacts.Single(a => a.Name == TargetDll).Mvid, fresh.Artifacts.Single(a => a.Name == TargetDll).DiskChangedSinceStartup));
        var now = ReleaseRecognition.Recognise(fresh.Kind, fresh.Artifacts, [before, after], null);
        Assert.Equal(("app-b2", EvidenceQuality.VerifiedObservation), (now.Release?.ExternalId, now.Quality));
        Assert.NotEqual(swapped.EventId, fresh.EventId);
    }

    /// <summary>What .NET Framework says about an application domain, seen on Windows 11 (lab/measure-windows.ps1).</summary>
    [Theory]
    [InlineData("file:///C:/Apps/Vendor app #1 100%25/", @"C:\Apps\Vendor app #1 100%25\")]
    [InlineData("file://server/share/app/", @"\\server\share\app\")]
    [InlineData(@"C:\inetpub\site\", @"C:\inetpub\site\")]
    [InlineData("file:///C:/Windows/System32/inetsrv/", null)]
    [InlineData(@"c:\windows\system32\inetsrv\", null)]
    [InlineData(@"C:\WindowsApps\vendor\", @"C:\WindowsApps\vendor\")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void The_directory_of_an_application_domain_is_a_path_and_never_the_hosts_own(string? applicationBase, string? expected) =>
        Assert.Equal(expected, ClrProcessReader.ApplicationDirectory(applicationBase, @"C:\Windows"));

    [Fact]
    public void A_shadow_copy_counts_as_the_application_although_IIS_keeps_it_under_the_framework()
    {
        var framework = Path.Combine(_app.FullName, "Microsoft.NET");
        var copies = Directory.CreateDirectory(Path.Combine(framework, "Framework64", "v4.0.30319", "Temporary ASP.NET Files", "root", "assembly", "dl3"));
        var copy = Path.Combine(copies.FullName, TargetDll);
        File.Copy(Path.Combine(_app.FullName, TargetDll), copy);
        var mvid = Release("app-b1").Artifacts.Single(a => a.Name == TargetDll).Mvid;
        var snapshot = new ProcessSnapshot(1, DateTimeOffset.UtcNow.AddMinutes(1), ".NET Framework 4.8", [framework], [_app.FullName],
            // The site's host is loaded twice, from the original and from the copy; the event names it once.
            [new(copy, mvid), new(Path.Combine(_app.FullName, TargetDll), mvid), new(Path.Combine(framework, "mscorlib.dll"), Guid.NewGuid())], 0);

        var artifacts = RuntimeObservation.Artifacts(snapshot, null);
        Assert.Equal(["Aftory.Domain.dll", TargetDll], artifacts.Select(a => a.Name));
        Assert.Equal((mvid, true, false), (artifacts[1].Mvid, artifacts[1].Loaded, artifacts[1].DiskChangedSinceStartup));
    }

    [Theory]
    [InlineData(true, true, "aftory-measure-x86.exe")]
    [InlineData(false, false, "aftory-measure.exe")]
    [InlineData(true, false, null)]
    [InlineData(false, true, null)]
    public void Another_bitness_names_the_file_to_take(bool targetIs32Bit, bool toolIs64Bit, string? file)
    {
        var advice = ProcessArchitecture.Advice(7, targetIs32Bit, toolIs64Bit);
        Assert.Equal(file is null, advice is null);
        Assert.Contains(file ?? "", advice ?? "", StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_self_contained_application_is_measured_with_the_runtime_it_brings_along()
    {
        // The layout of "dotnet publish --self-contained": the host and the whole runtime next to the application.
        var shared = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var hostfxr = Directory.EnumerateFiles(Path.Combine(shared, "..", "..", "..", "host", "fxr"), "*hostfxr*", SearchOption.AllDirectories)
            .Single(f => f.Contains(Path.GetFileName(shared), StringComparison.Ordinal));
        foreach (var file in Directory.EnumerateFiles(shared).Append(hostfxr))
        {
            File.Copy(file, Path.Combine(_app.FullName, Path.GetFileName(file)), overwrite: true);
        }

        var version = Path.GetFileName(shared);
        await File.WriteAllTextAsync(Path.Combine(_app.FullName, "Aftory.MeasureTarget.runtimeconfig.json"),
            $$$"""{"runtimeOptions":{"tfm":"net10.0","includedFrameworks":[{"name":"Microsoft.NETCore.App","version":"{{{version}}}"}]}}""");
        // The runtime's own list of files says where the host finds it; the application itself needs no entry.
        File.Move(Path.Combine(_app.FullName, "Microsoft.NETCore.App.deps.json"), Path.Combine(_app.FullName, "Aftory.MeasureTarget.deps.json"), overwrite: true);
        var host = Path.Combine(_app.FullName, OperatingSystem.IsWindows() ? "Aftory.MeasureTarget.exe" : "Aftory.MeasureTarget");
        File.Copy(Path.Combine(AppContext.BaseDirectory, Path.GetFileName(host)), host);

        var process = Process.Start(new ProcessStartInfo(host) { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false })!;
        _processes.Add(process);
        Assert.Equal($"ready {process.Id}", await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(30)));

        var (exit, evt, error) = await MeasureAsync(process);
        Assert.True(exit == 0, error);
        Assert.Equal($".NET {version}", (string?)evt!["runtime"]);
        var parsed = await ValidAsync(evt);
        Assert.Contains(parsed.Artifacts, a => a.Name == "System.Private.CoreLib.dll");
        var recognition = ReleaseRecognition.Recognise(parsed.Kind, parsed.Artifacts, [Release("app-b1")], null);
        Assert.Equal((RecognitionStatus.Recognised, EvidenceQuality.VerifiedObservation), (recognition.Status, recognition.Quality));
    }

    private sealed class Refusing : IProcessReader
    {
        public ProcessSnapshot Read(int processId) => throw new MeasurementException($"Process {processId}: access denied.");
    }

    [Fact]
    public async Task No_access_or_no_process_writes_no_event()
    {
        var process = await StartAsync();
        var (exit, evt, error) = await MeasureAsync(process, new Refusing());
        Assert.Equal((3, (JsonObject?)null), (exit, evt));
        Assert.Contains("not measured", error, StringComparison.Ordinal);

        process.Kill();
        await process.WaitForExitAsync();
        var (gone, none, _) = await MeasureAsync(process);
        Assert.Equal((3, (JsonObject?)null), (gone, none));

        // An application directory without any loaded assembly is not a measurement either.
        var elsewhere = Directory.CreateTempSubdirectory("aftory-measure-empty-");
        try
        {
            var running = await StartAsync();
            var (outside, nothing, why) = await MeasureAsync(running, null, "--app-dir", elsewhere.FullName);
            Assert.Equal((3, (JsonObject?)null), (outside, nothing));
            Assert.Contains("no assembly", why, StringComparison.Ordinal);
        }
        finally
        {
            elsewhere.Delete();
        }
    }

    [Theory]
    [InlineData("--installation", "i", "--pid", "1")]
    [InlineData("--installation", "i", "--node", "n", "--pid", "1", "--process", "dotnet")]
    [InlineData("--installation", "i", "--node", "n", "--pid", "1", "--token", "aft_token")]
    [InlineData("--installation", "i", "--node", "n", "--pid", "one")]
    public async Task Misuse_is_refused_before_any_process_is_read(params string[] args)
    {
        var reader = new Counting();
        Assert.Equal(2, await MeasureCli.RunAsync(args, TextWriter.Null, TextWriter.Null, reader, () => DateTimeOffset.UtcNow, CancellationToken.None));
        Assert.Equal(0, reader.Reads);
    }

    private sealed class Counting : IProcessReader
    {
        public int Reads { get; private set; }

        public ProcessSnapshot Read(int processId)
        {
            Reads++;
            throw new MeasurementException("not expected");
        }
    }

    [Fact]
    public async Task With_a_signing_key_the_measurement_is_an_offline_runtime_event_in_a_signed_envelope()
    {
        var process = await StartAsync();
        var (privatePem, publicPem) = OfflineSigning.NewKeyPair();
        var keyFile = Path.Combine(_app.FullName, "site.key");
        await File.WriteAllTextAsync(keyFile, privatePem);
        var keyId = Guid.NewGuid();

        var (exit, envelope, error) = await MeasureAsync(process, null, "--sign-key", keyFile, "--key-id", keyId.ToString());
        Assert.True(exit == 0, error);
        var (parsed, issues) = SignedReport.Parse(Encoding.UTF8.GetBytes(envelope!.ToJsonString()), 1 << 20);
        Assert.Empty(issues);
        var key = new OfflineReportKey
        {
            Id = keyId,
            Name = "site",
            Algorithm = OfflineReportKey.EcdsaP256Sha256,
            PublicKey = OfflineReports.PublicKey(publicPem)!,
            Fingerprint = new string('0', 64),
        };
        Assert.True(OfflineReports.Verify(key, parsed!));
        var evt = await ValidAsync(JsonNode.Parse(parsed!.Payload)!.AsObject());
        Assert.Equal(EvidenceKinds.OfflineRuntime, evt.Kind);
        Assert.StartsWith("offline-a1-", evt.EventId, StringComparison.Ordinal);

        // Both or neither: a key without its id cannot be signed for.
        Assert.Equal(2, (await MeasureAsync(process, null, "--sign-key", keyFile)).Exit);
    }

    /// <summary>T-SEC-08: the tool reads and writes a file. It cannot send, listen or take commands.</summary>
    [Fact]
    public void The_measurement_tool_has_no_network_code()
    {
        var references = typeof(MeasureCli).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();
        Assert.DoesNotContain(references, r => r.StartsWith("System.Net", StringComparison.Ordinal) || r.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
        Assert.DoesNotContain(references, r => r.StartsWith("aftory-emit", StringComparison.Ordinal));
    }
}
