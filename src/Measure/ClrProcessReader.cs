// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Collections.Immutable;
using System.Diagnostics;
using System.Reflection.Metadata;
using System.Runtime.InteropServices;
using Aftory.Observation;
using Microsoft.Diagnostics.Runtime;

namespace Aftory.Measure;

/// <summary>
/// Reads a live .NET process through the runtime's own debugging library (DAC) with ClrMD, the way a debugger does,
/// without suspending, injecting into or restarting it. The MVID of each module is read from the metadata in the
/// process memory, so a file replaced on disk after start-up does not change it (lab/README.md, conclusions 1 and 4).
/// Only the DAC next to the runtime the process uses is loaded: no symbol server, no download, no network.
/// </summary>
public sealed class ClrProcessReader : IProcessReader
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, IntPtr> Pinned = new(StringComparer.Ordinal);
    private const string SingleFile = "An application published as a single file has no assembly files to compare; publish it as a folder to measure it.";
    private static readonly string[] DacNames = ["mscordaccore.dll", "libmscordaccore.so", "libmscordaccore.dylib", "mscordacwks.dll"];

    public ProcessSnapshot Read(int processId)
    {
        var started = StartTime(processId);
        if (ProcessArchitecture.Mismatch(processId) is { } mismatch)
        {
            throw new MeasurementException(mismatch);
        }

        ProcessSnapshot snapshot;
        try
        {
            snapshot = ReadModules(processId, started);
        }
        catch (MeasurementException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new MeasurementException($"Could not read process {processId}: {ex.Message}", ex);
        }

        // The same process before and after the read, or the read says nothing: a restart in between would mix two processes.
        if (StartTime(processId) != started)
        {
            throw new MeasurementException($"Process {processId} restarted during the measurement; measure again.");
        }

        return snapshot;
    }

    private static ProcessSnapshot ReadModules(int processId, DateTimeOffset started)
    {
        using var target = DataTarget.AttachToProcess(processId, suspend: false);
        target.SetSymbolPath(string.Empty);
        if (target.ClrVersions.IsDefaultOrEmpty)
        {
            throw new MeasurementException($"Process {processId} runs no .NET runtime that can be read from outside. {SingleFile}");
        }

        var assemblies = new List<LoadedAssembly>();
        var runtimeDirectories = new List<string>();
        var applicationDirectories = new List<string>();
        var runtimeNames = new List<string>();
        var inMemory = 0;
        foreach (var clr in target.ClrVersions)
        {
            var runtimeDirectory = Path.GetDirectoryName(clr.ModuleInfo.FileName) ?? "";
            if (IsSelfContained(clr, runtimeDirectory))
            {
                // The runtime lies next to the application because the vendor published it that way: its files are part of the
                // release, and the manifest built from the publish directory names them too (same rule as the Collector SDK).
                applicationDirectories.Add(runtimeDirectory);
            }
            else
            {
                runtimeDirectories.AddRange(SharedDirectories(clr, runtimeDirectory));
            }

            runtimeNames.Add(RuntimeName(clr, runtimeDirectory));
            using var runtime = CreateRuntime(clr, runtimeDirectory, processId);
            foreach (var domain in runtime.AppDomains)
            {
                if (ApplicationDirectory(domain.ApplicationBase, Environment.GetFolderPath(Environment.SpecialFolder.Windows)) is { } directory)
                {
                    applicationDirectories.Add(directory);
                }
            }

            foreach (var module in runtime.EnumerateModules())
            {
                if (module.IsDynamic || string.IsNullOrEmpty(module.Name) || !Path.IsPathFullyQualified(module.Name))
                {
                    // Emitted or loaded from bytes: running code without a file, so nothing to match. Counted, not hidden.
                    inMemory++;
                    continue;
                }

                assemblies.Add(new LoadedAssembly(module.Name, Mvid(target, module)));
            }
        }

        if (applicationDirectories.Count == 0
            && assemblies.FirstOrDefault(a => !runtimeDirectories.Any(d => a.Path.StartsWith(d, StringComparison.OrdinalIgnoreCase))) is { } entry)
        {
            // .NET (Core) does not keep an application base the DAC can read. The first module loaded from outside the shared
            // framework is the application itself (dotnet app.dll, app.exe, or the in-process IIS host), so its directory is.
            applicationDirectories.Add(Path.GetDirectoryName(entry.Path)!);
        }

        if (applicationDirectories.Count == 0 && inMemory > 0)
        {
            throw new MeasurementException($"Process {processId} has loaded no application assembly from a file. {SingleFile}");
        }

        return new ProcessSnapshot(processId, started, string.Join(", ", runtimeNames.Distinct()), [.. runtimeDirectories.Distinct()],
            [.. applicationDirectories.Distinct(StringComparer.OrdinalIgnoreCase)], assemblies, inMemory);
    }

    /// <summary>
    /// The directory of an application domain. .NET Framework keeps it as an address (file:///C:/App/), with nothing escaped, so
    /// it is taken apart as text. A domain based in Windows is the host's own (inetsrv for an IIS worker process), not the vendor's.
    /// </summary>
    internal static string? ApplicationDirectory(string? applicationBase, string windowsDirectory)
    {
        if (string.IsNullOrEmpty(applicationBase))
        {
            return null;
        }

        var path = applicationBase;
        if (path.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            path = path["file:".Length..].Replace('/', '\\');
            // file:///C:/App is a drive, file://server/share a network path.
            path = path.StartsWith(@"\\\", StringComparison.Ordinal) ? path[3..] : path;
        }

        return windowsDirectory.Length > 0 && path.StartsWith(windowsDirectory + '\\', StringComparison.OrdinalIgnoreCase) ? null : path;
    }

    /// <summary>.NET (Core) that does not run from a shared framework: .../shared/Microsoft.NETCore.App/10.0.x.</summary>
    private static bool IsSelfContained(ClrInfo clr, string runtimeDirectory) =>
        clr.Flavor == ClrFlavor.Core && Path.GetFileName(Path.GetDirectoryName(runtimeDirectory)) != "Microsoft.NETCore.App";

    /// <summary>
    /// Directories that belong to the platform, not to the vendor's release: the whole shared framework of .NET (also
    /// Microsoft.AspNetCore.App next to Microsoft.NETCore.App), and for .NET Framework the framework and the GAC.
    /// </summary>
    private static IEnumerable<string> SharedDirectories(ClrInfo clr, string runtimeDirectory)
    {
        yield return runtimeDirectory;
        var frameworkFolder = Path.GetDirectoryName(runtimeDirectory);
        if (Path.GetFileName(frameworkFolder) == "Microsoft.NETCore.App" && Path.GetDirectoryName(frameworkFolder) is { } shared)
        {
            yield return shared;
        }

        if (clr.Flavor == ClrFlavor.Desktop && Environment.GetFolderPath(Environment.SpecialFolder.Windows) is { Length: > 0 } windows)
        {
            yield return Path.Combine(windows, "Microsoft.NET");
            yield return Path.Combine(windows, "assembly");
        }
    }

    private static ClrRuntime CreateRuntime(ClrInfo clr, string runtimeDirectory, int processId)
    {
        var dac = DacNames.Select(n => Path.Combine(runtimeDirectory, n)).FirstOrDefault(File.Exists)
            ?? throw new MeasurementException($"Process {processId}: no debugging library (DAC) next to its runtime in {runtimeDirectory}.");
        // Kept loaded for the life of this process: the DAC leaves thread-exit handlers behind, and unloading it when the
        // runtime object is disposed makes the next exiting thread jump into unmapped code (seen on Linux).
        Pinned.GetOrAdd(dac, NativeLibrary.Load);
        try
        {
            return clr.CreateRuntime(dac);
        }
        catch (Exception ex) when (!OperatingSystem.IsWindows() && ex is ClrDiagnosticsException or InvalidOperationException or IOException)
        {
            // Outside Windows ClrMD cannot read the runtime's version to compare, so the DAC from the runtime's own
            // directory is taken as the matching one.
            return clr.CreateRuntime(dac, ignoreMismatch: true);
        }
    }

    /// <summary>The MVID from the module's metadata in the process memory; null when the memory could not be read whole.</summary>
    private static Guid? Mvid(DataTarget target, ClrModule module)
    {
        if (module.MetadataAddress == 0 || module.MetadataLength is <= 0 or > 64 * 1024 * 1024)
        {
            return null;
        }

        var buffer = new byte[module.MetadataLength];
        if (target.DataReader.Read(module.MetadataAddress, buffer) != buffer.Length)
        {
            return null;
        }

        try
        {
            using var provider = MetadataReaderProvider.FromMetadataImage(ImmutableArray.Create(buffer));
            var reader = provider.GetMetadataReader();
            return reader.GetGuid(reader.GetModuleDefinition().Mvid);
        }
        catch (BadImageFormatException)
        {
            return null;
        }
    }

    private static string RuntimeName(ClrInfo clr, string runtimeDirectory)
    {
        // What ClrMD reports is the version of a file: "10.0.926.27113" for .NET 10.0.9 on Windows, 0.0 elsewhere. The shared
        // runtime's directory is named after its version; a self-contained application has it in the core library it brings along.
        var version = clr.Flavor == ClrFlavor.Desktop ? clr.Version.ToString()
            : IsSelfContained(clr, runtimeDirectory) ? CoreLibraryVersion(runtimeDirectory)
            : Path.GetFileName(runtimeDirectory);
        return (clr.Flavor == ClrFlavor.Desktop ? $".NET Framework {version}" : $".NET {version}").TrimEnd();
    }

    private static string CoreLibraryVersion(string runtimeDirectory)
    {
        var file = Path.Combine(runtimeDirectory, "System.Private.CoreLib.dll");
        return File.Exists(file) ? FileVersionInfo.GetVersionInfo(file).ProductVersion?.Split("-servicing")[0].Split('+')[0] ?? "" : "";
    }

    private static DateTimeOffset StartTime(int processId) => ProcessStart.Of(processId);
}
