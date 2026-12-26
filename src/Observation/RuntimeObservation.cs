// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Aftory.Observation;

/// <summary>One assembly of the application as the measurement reports it.</summary>
public sealed record MeasuredArtifact(string Name, Guid? Mvid, string? Digest, bool? DiskChangedSinceStartup, bool Loaded);

/// <summary>Who the measurement is about, as the operator names it; Aftory checks it against the source's scope.</summary>
public sealed record MeasurementTarget(string InstallationExternalId, string NodeExternalId, string? ApplicationDirectory, string? ClaimedReleaseExternalId);

/// <summary>
/// Turns one look at a process into a runtime ingest event (docs/06 §4). What the process has loaded is reported from
/// its memory; the files on disk are only compared with it. The application's assemblies it has not loaded yet are
/// reported from disk with <c>loaded: false</c>, because those are the files it will load. Shared by the operator
/// measurement (aftory-measure, docs/39) and the Collector SDK (docs/41); each names its own method.
/// </summary>
public static class RuntimeObservation
{
    public static IReadOnlyList<MeasuredArtifact> Artifacts(ProcessSnapshot snapshot, string? applicationDirectory)
    {
        IReadOnlyList<string> appDirs = applicationDirectory is not null ? [Path.GetFullPath(applicationDirectory)] : snapshot.ApplicationDirectories;
        if (appDirs.Count == 0)
        {
            throw new MeasurementException("The application directory of the process is unknown; pass --app-dir.");
        }

        var artifacts = new List<MeasuredArtifact>();
        foreach (var assembly in snapshot.Assemblies.DistinctBy(a => a.Path, StringComparer.OrdinalIgnoreCase))
        {
            // A shadow copy is the application's although on IIS it lies under the framework's own directory.
            if (!IsShadowCopy(assembly.Path) && (snapshot.RuntimeDirectories.Any(d => Under(assembly.Path, d)) || !appDirs.Any(d => Under(assembly.Path, d))))
            {
                // The shared runtime and the GAC are not the vendor's release (lab/README.md, conclusion 7).
                continue;
            }

            artifacts.Add(Loaded(assembly, snapshot.StartedAt));
        }

        var names = artifacts.Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in appDirs.SelectMany(d => new[] { d, Path.Combine(d, "bin") }).Where(Directory.Exists))
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.dll"))
            {
                if (names.Contains(Path.GetFileName(file)) || OnDisk(file) is not { } disk)
                {
                    continue;
                }

                names.Add(disk.Name);
                artifacts.Add(disk);
            }
        }

        // ASP.NET loads one assembly in several application domains, from the original and from its copy: that is one fact.
        return [.. artifacts.Distinct().OrderBy(a => a.Name, StringComparer.Ordinal).ThenBy(a => a.Mvid)];
    }

    public static JsonObject Event(ProcessSnapshot snapshot, MeasurementTarget target, IReadOnlyList<MeasuredArtifact> artifacts, DateTimeOffset observedAt,
        string method, string eventIdPrefix)
    {
        var started = snapshot.StartedAt.ToUniversalTime();
        var observed = observedAt.ToUniversalTime();
        var evt = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["eventId"] = EventId(eventIdPrefix, target.NodeExternalId, started, observed),
            ["kind"] = "runtime",
            ["installationExternalId"] = target.InstallationExternalId,
            ["nodeExternalId"] = target.NodeExternalId,
            ["observedAt"] = Time(observed),
            ["processStartedAt"] = Time(started),
            ["method"] = method,
            ["runtime"] = snapshot.Runtime.Length <= 100 ? snapshot.Runtime : snapshot.Runtime[..100],
        };
        if (target.ClaimedReleaseExternalId is { } claimed)
        {
            evt["claimedReleaseExternalId"] = claimed;
        }

        var list = new JsonArray();
        foreach (var a in artifacts)
        {
            var item = new JsonObject { ["name"] = a.Name };
            if (a.Mvid is { } mvid)
            {
                item["mvid"] = mvid.ToString();
            }

            item["algorithm"] = "sha256";
            item["digest"] = a.Digest;
            if (a.DiskChangedSinceStartup is { } changed)
            {
                item["diskChangedSinceStartup"] = changed;
            }

            if (!a.Loaded)
            {
                item["loaded"] = false;
            }

            list.Add(item);
        }

        evt["artifacts"] = list;
        return evt;
    }

    /// <summary>
    /// One id per observation: node, process start and observation time (lab/README.md, conclusion 5). Observing the same
    /// process again is a new event; sending the same observation twice is the same one.
    /// </summary>
    public static string EventId(string prefix, string node, DateTimeOffset started, DateTimeOffset observed)
    {
        var id = string.Create(CultureInfo.InvariantCulture, $"{prefix}-{node}-{started.UtcTicks}-{observed.UtcTicks}");
        return id.Length <= 128 ? id : prefix + "-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..40];
    }

    /// <summary>
    /// A loaded assembly: the MVID is the one in memory. The file is compared with it: another MVID on disk means it was
    /// replaced after start-up, so the digest of the file the process started with is unknown and the change forces review.
    /// </summary>
    private static MeasuredArtifact Loaded(LoadedAssembly assembly, DateTimeOffset started)
    {
        var name = Path.GetFileName(assembly.Path);
        if (!File.Exists(assembly.Path))
        {
            return new(name, assembly.Mvid, null, true, true);
        }

        try
        {
            var bytes = File.ReadAllBytes(assembly.Path);
            var diskMvid = Mvid(bytes);
            var changed = assembly.Mvid is null ? (bool?)null : diskMvid != assembly.Mvid;
            // Same MVID, but written after the process started: the bytes may differ from what was loaded (re-signed or patched).
            // Two seconds of slack: on Linux the start time is only as exact as the kernel's boot time, a whole second.
            var rewritten = File.GetLastWriteTimeUtc(assembly.Path) > started.UtcDateTime.AddSeconds(2);
            var digest = changed == false && !rewritten ? Convert.ToHexStringLower(SHA256.HashData(bytes)) : null;
            return new(name, assembly.Mvid, digest, changed, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Unreadable file: the MVID from memory still decides; nothing is claimed about the disk.
            return new(name, assembly.Mvid, null, null, true);
        }
    }

    private static MeasuredArtifact? OnDisk(string file)
    {
        try
        {
            var bytes = File.ReadAllBytes(file);
            return Mvid(bytes) is { } mvid ? new(Path.GetFileName(file), mvid, Convert.ToHexStringLower(SHA256.HashData(bytes)), null, false) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The MVID of an assembly file; null for native libraries and modules that are not assemblies (same rule as the release manifest).</summary>
    private static Guid? Mvid(byte[] bytes)
    {
        try
        {
            using var pe = new PEReader(new MemoryStream(bytes, writable: false));
            if (!pe.HasMetadata)
            {
                return null;
            }

            var metadata = pe.GetMetadataReader();
            return metadata.IsAssembly ? metadata.GetGuid(metadata.GetModuleDefinition().Mvid) : null;
        }
        catch (BadImageFormatException)
        {
            return null;
        }
    }

    /// <summary>An ASP.NET copy of a file from the application's bin directory (.NET Framework on IIS); the process runs the copy.</summary>
    private static bool IsShadowCopy(string path) => path.Contains("Temporary ASP.NET Files", StringComparison.OrdinalIgnoreCase);

    private static bool Under(string path, string directory)
    {
        if (string.IsNullOrEmpty(directory))
        {
            return false;
        }

        var dir = Path.GetFullPath(directory);
        if (!Path.EndsInDirectorySeparator(dir))
        {
            dir += Path.DirectorySeparatorChar;
        }

        return Path.GetFullPath(path).StartsWith(dir, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    private static string Time(DateTimeOffset t) => t.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);
}
