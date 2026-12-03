// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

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

        var manifest = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["releaseExternalId"] = releaseExternalId,
            ["versionLabel"] = versionLabel,
            ["identity"] = Identity,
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
}
