// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Aftory.Domain.Products;

/// <summary>
/// One file of the build. <c>Components</c> are package URLs of the libraries the file is, or holds: a hint that says which
/// library runs (docs/108), never part of the identity.
/// </summary>
public sealed record ManifestArtifact(string Name, Guid? Mvid, string Algorithm, string Digest, IReadOnlyList<string>? Components = null);

/// <summary>
/// Release manifest v1 (contracts/schemas/release-manifest.v1.schema.json), validated by the
/// server with the same rules as the contract. Unknown fields are rejected, not ignored, so a
/// sender cannot smuggle server-owned values (AGENTS.md).
/// </summary>
public sealed partial record ReleaseManifest(
    string ReleaseExternalId,
    string VersionLabel,
    string? Identity,
    DateTimeOffset? PublishedAt,
    IReadOnlyList<ManifestArtifact> Artifacts)
{
    public const int MaxArtifacts = 5000;
    /// <summary>Libraries named for one file; a JAR with more than that inside says nothing useful about any of them.</summary>
    public const int MaxComponents = 200;

    private static readonly HashSet<string> RootFields = ["schemaVersion", "releaseExternalId", "versionLabel", "identity", "publishedAt", "artifacts"];
    private static readonly HashSet<string> ArtifactFields = ["name", "mvid", "algorithm", "digest", "components"];

    /// <summary>
    /// SHA-256 over the normalised manifest: artifacts sorted by name, MVID and time in one
    /// canonical form. The same build described with another key order, artifact order or time
    /// zone gives the same digest; any change of content does not. The libraries named for a file are left out: they are a
    /// hint, and a build sent again by a newer aftory-emit that names them is still the same build.
    /// </summary>
    public string Digest() => Sha256(writer =>
    {
        writer.WriteStartObject();
        WriteArtifacts(writer);
        if (Identity is not null)
        {
            writer.WriteString("identity", Identity);
        }

        if (PublishedAt is { } at)
        {
            writer.WriteString("publishedAt", at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture));
        }

        writer.WriteString("releaseExternalId", ReleaseExternalId);
        writer.WriteNumber("schemaVersion", 1);
        writer.WriteString("versionLabel", VersionLabel);
        writer.WriteEndObject();
    });

    /// <summary>
    /// SHA-256 over the artifacts alone. Two releases with the same artifact set would make
    /// runtime recognition ambiguous, so a product cannot register the same set twice.
    /// </summary>
    public string ArtifactSetDigest() => Sha256(writer =>
    {
        writer.WriteStartObject();
        WriteArtifacts(writer);
        writer.WriteEndObject();
    });

    private void WriteArtifacts(Utf8JsonWriter writer)
    {
        writer.WriteStartArray("artifacts");
        foreach (var a in Artifacts.OrderBy(a => a.Name, StringComparer.Ordinal))
        {
            writer.WriteStartObject();
            writer.WriteString("algorithm", a.Algorithm);
            writer.WriteString("digest", a.Digest);
            if (a.Mvid is { } mvid)
            {
                writer.WriteString("mvid", mvid.ToString("D"));
            }

            writer.WriteString("name", a.Name);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static string Sha256(Action<Utf8JsonWriter> write)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            write(writer);
        }

        return Convert.ToHexStringLower(SHA256.HashData(buffer.ToArray()));
    }

    public static ManifestParseResult Parse(JsonElement json)
    {
        var errors = new Errors();
        if (json.ValueKind != JsonValueKind.Object)
        {
            errors.Add("$", "Must be a JSON object.");
            return errors.Result();
        }

        foreach (var p in json.EnumerateObject().Where(p => !RootFields.Contains(p.Name)))
        {
            errors.Add(p.Name, "Unknown field.");
        }

        if (!json.TryGetProperty("schemaVersion", out var version) || version.ValueKind != JsonValueKind.Number
            || !version.TryGetInt32(out var v) || v != 1)
        {
            errors.Add("schemaVersion", "Must be 1.");
        }

        var externalId = RequiredString(json, "releaseExternalId", errors);
        if (externalId is not null && !IsExternalId(externalId))
        {
            errors.Add("releaseExternalId", "1–128 characters: letters, digits and . _ : / -, starting with a letter or digit.");
        }

        var label = RequiredString(json, "versionLabel", errors);
        if (label is not null && label.Length is < 1 or > 64)
        {
            errors.Add("versionLabel", "1–64 characters.");
        }

        string? identity = null;
        if (json.TryGetProperty("identity", out var identityJson))
        {
            identity = identityJson.ValueKind == JsonValueKind.String ? identityJson.GetString() : null;
            if (identity is null || identity.Length > 200)
            {
                errors.Add("identity", "A string of at most 200 characters.");
            }
        }

        DateTimeOffset? publishedAt = null;
        if (json.TryGetProperty("publishedAt", out var publishedJson))
        {
            publishedAt = publishedJson.ValueKind == JsonValueKind.String ? ParseTimestamp(publishedJson.GetString()!) : null;
            if (publishedAt is null)
            {
                errors.Add("publishedAt", "An RFC 3339 date-time with an explicit offset (Z or ±hh:mm).");
            }
        }

        var artifacts = new List<ManifestArtifact>();
        if (!json.TryGetProperty("artifacts", out var list) || list.ValueKind != JsonValueKind.Array)
        {
            errors.Add("artifacts", "Required array.");
        }
        else if (list.GetArrayLength() is < 1 or > MaxArtifacts)
        {
            errors.Add("artifacts", $"Between 1 and {MaxArtifacts} artifacts.");
        }
        else
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var i = 0;
            foreach (var item in list.EnumerateArray())
            {
                var artifact = ParseArtifact(item, $"artifacts[{i}]", errors);
                if (artifact is not null && !names.Add(artifact.Name))
                {
                    // File names on Windows are case-insensitive: two entries would describe one file.
                    errors.Add($"artifacts[{i}].name", "Listed more than once.");
                }
                else if (artifact is not null)
                {
                    artifacts.Add(artifact);
                }

                i++;
            }
        }

        return errors.Any
            ? errors.Result()
            : new ManifestParseResult(new ReleaseManifest(externalId!, label!, identity, publishedAt, artifacts), errors.Dictionary);
    }

    private static ManifestArtifact? ParseArtifact(JsonElement item, string at, Errors errors)
    {
        if (item.ValueKind != JsonValueKind.Object)
        {
            errors.Add(at, "Must be an object.");
            return null;
        }

        var before = errors.Count;
        foreach (var p in item.EnumerateObject().Where(p => !ArtifactFields.Contains(p.Name)))
        {
            errors.Add($"{at}.{p.Name}", "Unknown field.");
        }

        var name = RequiredString(item, "name", errors, at);
        if (name is not null && !IsArtifactName(name))
        {
            errors.Add($"{at}.name", "A file name of 1–260 characters without a path or control characters.");
        }

        Guid? mvid = null;
        if (item.TryGetProperty("mvid", out var mvidJson))
        {
            if (mvidJson.ValueKind == JsonValueKind.String && Guid.TryParseExact(mvidJson.GetString(), "D", out var parsed))
            {
                mvid = parsed;
            }
            else
            {
                errors.Add($"{at}.mvid", "A UUID.");
            }
        }

        var algorithm = RequiredString(item, "algorithm", errors, at);
        if (algorithm is not null && algorithm != "sha256")
        {
            errors.Add($"{at}.algorithm", "Only sha256 is supported in v1.");
        }

        var digest = RequiredString(item, "digest", errors, at);
        if (digest is not null && !Sha256Hex().IsMatch(digest))
        {
            errors.Add($"{at}.digest", "64 lower-case hexadecimal characters.");
        }

        List<string>? components = null;
        if (item.TryGetProperty("components", out var listed))
        {
            if (listed.ValueKind == JsonValueKind.Array && listed.GetArrayLength() <= MaxComponents && listed.EnumerateArray().All(IsPackageUrl))
            {
                components = [.. listed.EnumerateArray().Select(c => c.GetString()!).Distinct(StringComparer.Ordinal)];
            }
            else
            {
                errors.Add($"{at}.components", $"At most {MaxComponents} package URLs (pkg:type/name@version), each up to 500 characters.");
            }
        }

        return errors.Count == before ? new ManifestArtifact(name!, mvid, algorithm!, digest!, components) : null;
    }

    private static bool IsPackageUrl(JsonElement value) =>
        value.ValueKind == JsonValueKind.String && value.GetString() is { Length: <= 500 } text && PackageUrlPattern().IsMatch(text);

    private static string? RequiredString(JsonElement json, string field, Errors errors, string? at = null)
    {
        var key = at is null ? field : $"{at}.{field}";
        if (!json.TryGetProperty(field, out var value) || value.ValueKind != JsonValueKind.String)
        {
            errors.Add(key, "Required string.");
            return null;
        }

        return value.GetString();
    }

    public static bool IsExternalId(string value) => value.Length is >= 1 and <= 128 && ExternalIdPattern().IsMatch(value);

    private static bool IsArtifactName(string value) =>
        value.Length is >= 1 and <= 260 && !value.Any(c => c is '/' or '\\' || c < ' ');

    /// <summary>RFC 3339 with an explicit offset; a time without one is rejected, never guessed.</summary>
    public static DateTimeOffset? ParseTimestamp(string value) =>
        TimestampPattern().IsMatch(value)
        && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : null;

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._:/-]*$")]
    private static partial Regex ExternalIdPattern();

    [GeneratedRegex(@"^pkg:[a-z][a-z0-9.+-]*/[^\s\x00-\x1f]+$")]
    private static partial Regex PackageUrlPattern();

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex Sha256Hex();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}[Tt]\d{2}:\d{2}:\d{2}(\.\d{1,9})?([Zz]|[+-]\d{2}:\d{2})$")]
    private static partial Regex TimestampPattern();

    private sealed class Errors
    {
        public Dictionary<string, string[]> Dictionary { get; } = new(StringComparer.Ordinal);

        public int Count => Dictionary.Count + (Truncated ? 1 : 0);

        public bool Any => Count > 0;

        /// <summary>A manifest of 5000 broken artifacts gets a readable answer, not 5000 entries.</summary>
        public const int Limit = 50;

        public void Add(string key, string message)
        {
            if (Dictionary.TryGetValue(key, out var existing))
            {
                Dictionary[key] = [.. existing, message];
            }
            else if (Dictionary.Count < Limit)
            {
                Dictionary[key] = [message];
            }
            else
            {
                Truncated = true;
            }
        }

        public bool Truncated { get; private set; }

        public ManifestParseResult Result() => new(null, Dictionary);
    }
}

public sealed record ManifestParseResult(ReleaseManifest? Manifest, IReadOnlyDictionary<string, string[]> Errors);
