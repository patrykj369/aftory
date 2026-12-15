// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Aftory.Emitter;

/// <summary>
/// Release manifest v1 of a published build (contracts/schemas/release-manifest.v1.schema.json): every .NET assembly
/// in the publish directory with its MVID and SHA-256. Computed from the files that are shipped, never by a rebuild,
/// because another SDK can produce other MVIDs (lab/README.md, conclusion 2).
/// </summary>
public static class ReleaseManifestBuilder
{
    public const string Identity = "every listed assembly loaded with the listed MVID";
    public const string JvmIdentity = "every listed JAR loaded with the listed SHA-256";

    public static JsonObject Build(string releaseExternalId, string versionLabel, string publishDirectory, DateTimeOffset? publishedAt = null)
    {
        var artifacts = new JsonArray();
        foreach (var file in Directory.EnumerateFiles(publishDirectory, "*.dll").OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal))
        {
            using var stream = File.OpenRead(file);
            // Native libraries, and files that only carry the .dll name, have no MVID and are not part of the identity.
            if (Mvid(stream) is not { } mvid)
            {
                continue;
            }

            stream.Position = 0;
            artifacts.Add(new JsonObject
            {
                ["name"] = Path.GetFileName(file),
                ["mvid"] = mvid.ToString(),
                ["algorithm"] = "sha256",
                ["digest"] = Convert.ToHexStringLower(SHA256.HashData(stream)),
            });
        }

        if (artifacts.Count == 0)
        {
            throw new InvalidOperationException($"No .NET assembly in '{publishDirectory}'. Point --publish-dir at the published output.");
        }

        return Manifest(releaseExternalId, versionLabel, Identity, artifacts, publishedAt);
    }

    /// <summary>
    /// Release manifest v1 of a JVM build (PSCP-089, docs/58 §3): every JAR and WAR under the directory, at any depth,
    /// by file name and SHA-256, the identity the Collector SDK for the JVM reports. The collector's own JAR is left out,
    /// as the collector leaves it out of what it reports. Two different files with the same name are refused: Aftory
    /// matches artifacts by name, so the release could never be recognised.
    /// </summary>
    public static JsonObject BuildJvm(string releaseExternalId, string versionLabel, string directory, DateTimeOffset? publishedAt = null)
    {
        var byName = new SortedDictionary<string, (string Digest, string Path)>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".war", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal))
        {
            if (IsCollectorAgent(file))
            {
                continue;
            }

            string digest;
            using (var stream = File.OpenRead(file))
            {
                digest = Convert.ToHexStringLower(SHA256.HashData(stream));
            }

            var name = Path.GetFileName(file);
            if (byName.TryGetValue(name, out var other))
            {
                if (other.Digest != digest)
                {
                    throw new InvalidOperationException($"Two different files are named '{name}' ({other.Path}, {file}); Aftory matches JARs by name.");
                }

                continue;
            }

            byName[name] = (digest, file);
        }

        if (byName.Count == 0)
        {
            throw new InvalidOperationException($"No JAR in '{directory}'. Point --publish-dir at the directory the application runs from.");
        }

        var artifacts = new JsonArray();
        foreach (var (name, (digest, _)) in byName)
        {
            artifacts.Add(new JsonObject { ["name"] = name, ["algorithm"] = "sha256", ["digest"] = digest });
        }

        return Manifest(releaseExternalId, versionLabel, JvmIdentity, artifacts, publishedAt);
    }

    private static JsonObject Manifest(string releaseExternalId, string versionLabel, string identity, JsonArray artifacts, DateTimeOffset? publishedAt)
    {
        var manifest = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["releaseExternalId"] = releaseExternalId,
            ["versionLabel"] = versionLabel,
            ["identity"] = identity,
        };
        if (publishedAt is { } at)
        {
            manifest["publishedAt"] = at.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);
        }

        manifest["artifacts"] = artifacts;
        return manifest;
    }

    private static Guid? Mvid(FileStream stream)
    {
        try
        {
            using var pe = new PEReader(stream, PEStreamOptions.LeaveOpen);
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

    /// <summary>The Collector SDK for the JVM itself (Premain-Class aftory.collector.Agent): not part of the vendor's release.</summary>
    private static bool IsCollectorAgent(string file)
    {
        try
        {
            using var zip = ZipFile.OpenRead(file);
            var entry = zip.GetEntry("META-INF/MANIFEST.MF");
            if (entry is null || entry.Length > 64 * 1024)
            {
                return false;
            }

            using var reader = new StreamReader(entry.Open());
            return reader.ReadToEnd().Split('\n').Any(l => l.TrimEnd('\r') == "Premain-Class: aftory.collector.Agent");
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }
}
