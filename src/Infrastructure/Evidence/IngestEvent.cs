// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Aftory.Infrastructure.Platform;
using Aftory.Infrastructure.Products;
using NJsonSchema;

namespace Aftory.Infrastructure.Evidence;

/// <summary>The fields of an ingest event the server acts on; the whole body is kept as <see cref="CanonicalPayload"/>.</summary>
public sealed record IngestEvent(
    string EventId,
    string Kind,
    string InstallationExternalId,
    string NodeExternalId,
    DateTimeOffset ObservedAt,
    DateTimeOffset? ProcessStartedAt,
    string? Method,
    string? ClaimedReleaseExternalId,
    string? ChangeType,
    IReadOnlyList<ObservedArtifact> Artifacts,
    string CanonicalPayload,
    string ContentHash);

/// <summary>
/// Ingest event v1 (contracts/schemas/ingest-event.v1.schema.json, FR-041/070), checked against the contract schema
/// itself so the API and the contract tests cannot disagree. A body that fails is rejected whole: nothing of it is
/// stored, and fields the server owns (tenant, source, receivedAt, verified) fail the schema.
/// </summary>
public sealed partial class IngestEventValidator
{
    public const int MaxIssues = 20;
    private const int MaxDepth = 16;

    private readonly Lazy<Task<JsonSchema>> _schema;

    public IngestEventValidator(string? schemaRoot = null)
    {
        var root = schemaRoot ?? Path.Combine(AppContext.BaseDirectory, "schemas", "aftory");
        _schema = new(() => JsonSchema.FromFileAsync(Path.Combine(root, "ingest-event.v1.schema.json")));
    }

    public async Task<(IngestEvent? Event, IReadOnlyList<SbomIssue> Issues)> ParseAsync(ReadOnlyMemory<byte> body, CancellationToken ct)
    {
        JsonDocument json;
        try
        {
            json = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = MaxDepth });
        }
        catch (JsonException)
        {
            return (null, [new("$", "Not a valid JSON document (or nested deeper than 16 levels).")]);
        }

        using (json)
        {
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return (null, [new("$", "An ingest event is a JSON object.")]);
            }

            var schema = await _schema.Value.WaitAsync(ct);
            var errors = schema.Validate(Encoding.UTF8.GetString(body.Span));
            var issues = SchemaIssues.Leaves(errors).ToList();

            // NJsonSchema does not evaluate const, if/then or propertyNames (draft 2019+). Those rules of the
            // contract are repeated here; the unit tests run every contract fixture so the two cannot drift apart.
            ContractRules(root, issues);

            var observedAt = TimeOf(root, "observedAt", issues);
            var processStartedAt = TimeOf(root, "processStartedAt", issues);
            if (issues.Count > 0)
            {
                return (null, [.. issues.DistinctBy(i => (i.Path, i.Message)).Take(MaxIssues)]);
            }

            var canonical = CanonicalJson.Serialize(root);
            var change = root.TryGetProperty("change", out var c) ? Text(c, "type") : null;
            return (new IngestEvent(
                Text(root, "eventId")!,
                Text(root, "kind")!,
                Text(root, "installationExternalId")!,
                Text(root, "nodeExternalId")!,
                observedAt!.Value,
                processStartedAt,
                Text(root, "method"),
                Text(root, "claimedReleaseExternalId"),
                change,
                ArtifactsOf(root),
                canonical,
                Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))), []);
        }
    }

    private static void ContractRules(JsonElement root, List<SbomIssue> issues)
    {
        foreach (var p in root.EnumerateObject())
        {
            if (ServerOwned.Contains(p.Name))
            {
                issues.Add(new(p.Name, "Set by the server, never accepted from a sender."));
            }
        }

        if (!root.TryGetProperty("schemaVersion", out var v) || v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out var n) || n != 1)
        {
            issues.Add(new("schemaVersion", "Must be 1."));
        }

        var artifacts = root.TryGetProperty("artifacts", out var a) && a.ValueKind == JsonValueKind.Array ? a.GetArrayLength() : 0;
        if (artifacts > 0)
        {
            var i = 0;
            foreach (var artifact in a.EnumerateArray())
            {
                if (artifact.ValueKind == JsonValueKind.Object && Text(artifact, "algorithm") != "sha256")
                {
                    issues.Add(new($"artifacts[{i}].algorithm", "Must be sha256."));
                }

                i++;
            }
        }

        void Require(string name, string why)
        {
            if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                issues.Add(new(name, why));
            }
        }

        switch (Text(root, "kind"))
        {
            case "runtime" or "offline-runtime":
                Require("method", "Required for runtime observations.");
                if (artifacts == 0)
                {
                    issues.Add(new("artifacts", "A runtime observation needs at least one artifact."));
                }

                if (Text(root, "kind") == "runtime")
                {
                    Require("processStartedAt", "Required for runtime observations (restart detection).");
                }

                break;
            case "download":
                if (artifacts == 0)
                {
                    issues.Add(new("artifacts", "A download needs at least one artifact."));
                }

                break;
            case "pipeline":
                Require("pipeline", "Required for pipeline events: runId, stage and result.");
                break;
            case "change":
                Require("change", "Required for change events.");
                break;
            case "manual":
                Require("manual", "Required for manual declarations.");
                break;
        }
    }

    private static readonly HashSet<string> ServerOwned =
        new(["tenantId", "tenant_id", "sourceId", "source_id", "receivedAt", "verified", "trusted", "status", "evaluation"], StringComparer.Ordinal);

    /// <summary>RFC 3339 with an explicit offset; the schema's format check alone does not insist on the offset.</summary>
    private static DateTimeOffset? TimeOf(JsonElement root, string name, List<SbomIssue> issues)
    {
        if (!root.TryGetProperty(name, out var v))
        {
            return null;
        }

        if (v.ValueKind == JsonValueKind.String && v.GetString() is { } s && Timestamp().IsMatch(s)
            && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
        {
            return t.ToUniversalTime();
        }

        issues.Add(new(name, "An RFC 3339 time with an offset, for example 2026-12-01T10:04:00Z."));
        return null;
    }

    internal static List<ObservedArtifact> ArtifactsOf(JsonElement root)
    {
        if (!root.TryGetProperty("artifacts", out var list) || list.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return [.. list.EnumerateArray().Select(a => new ObservedArtifact(
            Text(a, "name")!,
            Text(a, "mvid") is { } m && Guid.TryParse(m, out var mvid) ? mvid : null,
            Text(a, "digest")?.ToLowerInvariant(),
            a.TryGetProperty("diskChangedSinceStartup", out var changed) && changed.ValueKind == JsonValueKind.True,
            !(a.TryGetProperty("loaded", out var loaded) && loaded.ValueKind == JsonValueKind.False)))];
    }

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d{1,9})?(Z|[+-]\d{2}:\d{2})$")]
    private static partial Regex Timestamp();
}
