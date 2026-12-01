// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Reflection;
using System.Security.Cryptography;

namespace Aftory.Lab.LabApp;

/// <summary>
/// Spike of "application-runtime-manifest-v1": what is actually loaded in THIS process.
///
/// The identity of each loaded assembly is its MVID (Module Version ID), read from the module
/// metadata already loaded in memory. Unlike a file hash, it does not change when the file on disk
/// is replaced without a restart (docs/05: a disk hash alone does not prove the active version).
/// File digests are taken once at start-up and compared with the disk on every request, so a swap
/// without restart is reported instead of hidden.
/// </summary>
internal sealed class RuntimeManifest
{
    public const string Method = "application-runtime-manifest-v1";

    private readonly string _baseDirectory = AppContext.BaseDirectory;
    private readonly DateTimeOffset _processStartedAt;
    private readonly Dictionary<string, string> _digestsAtStartup;

    public RuntimeManifest()
    {
        _processStartedAt = new DateTimeOffset(System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime(), TimeSpan.Zero);
        _digestsAtStartup = Directory.EnumerateFiles(_baseDirectory, "*.dll")
            .ToDictionary(f => Path.GetFileName(f), Sha256, StringComparer.OrdinalIgnoreCase);
    }

    public object Snapshot(string installationId, string nodeId)
    {
        var artifacts = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location)
                        && a.Location.StartsWith(_baseDirectory, StringComparison.Ordinal))
            .Select(a =>
            {
                var file = Path.GetFileName(a.Location);
                _digestsAtStartup.TryGetValue(file, out var atStartup);
                var onDiskNow = File.Exists(a.Location) ? Sha256(a.Location) : null;
                return new
                {
                    name = file,
                    assemblyVersion = a.GetName().Version?.ToString(),
                    informationalVersion = a.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
                    mvid = a.ManifestModule.ModuleVersionId.ToString(),
                    algorithm = "sha256",
                    digestAtStartup = atStartup,
                    diskChangedSinceStartup = atStartup is not null && onDiskNow != atStartup,
                };
            })
            .OrderBy(a => a.name, StringComparer.Ordinal)
            .ToList();

        return new
        {
            method = Method,
            installationExternalId = installationId,
            nodeExternalId = nodeId,
            processStartedAt = _processStartedAt,
            observedAt = DateTimeOffset.UtcNow,
            runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            artifacts,
        };
    }

    private static string Sha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }
}
