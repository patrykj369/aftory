// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Runtime.InteropServices;
using Aftory.Observation;

namespace Aftory.Collector;

/// <summary>
/// Looks at the process it runs in: every assembly loaded in any load context, with the MVID of the module the runtime
/// actually loaded (in memory), not of the file now on disk. Reads nothing else: no other process, no environment,
/// no configuration, no request or business data (FR-076).
/// </summary>
public sealed class InProcessReader(DateTimeOffset? processStartedAt = null) : IProcessReader
{
    private readonly Lazy<DateTimeOffset> _started = new(() => processStartedAt ?? ProcessStart.Of(Environment.ProcessId));

    public ProcessSnapshot Read(int processId)
    {
        if (processId != Environment.ProcessId)
        {
            throw new MeasurementException("The Collector SDK only observes its own process.");
        }

        var assemblies = new List<LoadedAssembly>();
        var inMemory = 0;
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic || string.IsNullOrEmpty(assembly.Location))
            {
                // Emitted or loaded from bytes: there is no file a release manifest could name.
                inMemory++;
                continue;
            }

            assemblies.Add(new LoadedAssembly(assembly.Location, assembly.ManifestModule.ModuleVersionId));
        }

        return new ProcessSnapshot(processId, _started.Value, RuntimeInformation.FrameworkDescription, [SharedRuntimeDirectory()], [AppContext.BaseDirectory],
            assemblies, inMemory);
    }

    /// <summary>The whole shared framework (Microsoft.NETCore.App, Microsoft.AspNetCore.App ...): not the vendor's release.</summary>
    private static string SharedRuntimeDirectory()
    {
        var core = Path.GetDirectoryName(typeof(object).Assembly.Location) ?? "";
        // .../shared/Microsoft.NETCore.App/10.0.x: two levels up is "shared". A self-contained app has the runtime in its
        // own directory: then nothing is skipped, because the runtime's files are part of what the vendor published and
        // the release manifest built from the publish directory names them too.
        var shared = Directory.GetParent(core)?.Parent;
        return shared is { Name: "shared" } ? shared.FullName : core == Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory) ? "" : core;
    }
}
