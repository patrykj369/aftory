// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Aftory.Infrastructure.Platform;
using NJsonSchema;
using NJsonSchema.Validation;

namespace Aftory.Infrastructure.Products;

public sealed record SbomIssue(string Path, string Message)
{
    // Both can quote the document, and the zero character would stop the refusal itself from being stored.
    public string Path { get; init; } = Storable(Path);

    public string Message { get; init; } = Storable(Message);

    private static string Storable(string text) => text.Replace('\0', '\uFFFD');
}

public sealed record SbomComponentInfo(string? BomRef, string Type, string? Group, string Name, string? Version, string? Purl, string? Cpe = null);

public sealed record SbomAnalysis(
    IReadOnlyList<SbomIssue> Issues,
    string? SpecVersion,
    string? SerialNumber,
    int? BomVersion,
    string? SubjectName,
    string? SubjectVersion,
    DateTimeOffset? GeneratedAt,
    IReadOnlyList<SbomComponentInfo> Components)
{
    public bool Valid => Issues.Count == 0;
}

/// <summary>
/// CycloneDX JSON validation against the official schemas pinned in
/// contracts/schemas/vendor/cyclonedx (FR-012). Everything is local: no schema or reference is
/// fetched from the network. Supported versions are explicit; anything else is rejected, not guessed.
/// </summary>
public sealed class CycloneDxValidator
{
    public const string Format = "cyclonedx-json";
    public const int MaxComponents = 50_000;
    public const int MaxIssues = 50;
    private const int MaxDepth = 64;

    public static readonly IReadOnlyList<string> SupportedVersions = ["1.6", "1.7"];

    private readonly ConcurrentDictionary<string, Lazy<Task<JsonSchema>>> _schemas = new();
    private readonly string _schemaRoot;

    public CycloneDxValidator(string? schemaRoot = null) =>
        _schemaRoot = schemaRoot ?? Path.Combine(AppContext.BaseDirectory, "schemas", "cyclonedx");

    /// <summary>
    /// Cheap checks done before the document is stored and queued: JSON, format and a supported
    /// version. The full schema validation runs in the worker.
    /// </summary>
    public static IReadOnlyList<SbomIssue> Precheck(ReadOnlyMemory<byte> document)
    {
        try
        {
            using var json = StrictJson.Parse(document, MaxDepth);
            return Header(json.RootElement, out _);
        }
        catch (JsonException)
        {
            return [new SbomIssue("$", "Not a valid JSON document (or nested deeper than 64 levels).")];
        }
    }

    public async Task<SbomAnalysis> AnalyzeAsync(ReadOnlyMemory<byte> document, CancellationToken ct)
    {
        JsonDocument json;
        try
        {
            json = StrictJson.Parse(document, MaxDepth);
        }
        catch (JsonException)
        {
            return Rejected(new SbomIssue("$", "Not a valid JSON document (or nested deeper than 64 levels)."));
        }

        using (json)
        {
            var root = json.RootElement;
            var header = Header(root, out var version);
            if (header.Count > 0)
            {
                return Rejected([.. header]);
            }

            var schema = await _schemas.GetOrAdd(version!, v => new Lazy<Task<JsonSchema>>(() => LoadAsync(v))).Value.WaitAsync(ct);
            var errors = schema.Validate(Encoding.UTF8.GetString(document.Span));
            if (errors.Count > 0)
            {
                return Rejected([.. SchemaIssues.Leaves(errors).Take(MaxIssues)]);
            }

            var components = new List<SbomComponentInfo>();
            if (root.TryGetProperty("components", out var list) && !Flatten(list, components))
            {
                return Rejected(new SbomIssue("components", $"More than {MaxComponents} components; split the SBOM or raise the limit."));
            }

            var subject = root.TryGetProperty("metadata", out var metadata) && metadata.TryGetProperty("component", out var c) ? c : default;
            return new SbomAnalysis(
                [],
                version,
                Text(root, "serialNumber"),
                root.TryGetProperty("version", out var v) && v.TryGetInt32(out var n) ? n : null,
                subject.ValueKind == JsonValueKind.Object ? Text(subject, "name") : null,
                subject.ValueKind == JsonValueKind.Object ? Text(subject, "version") : null,
                metadata.ValueKind == JsonValueKind.Object && Text(metadata, "timestamp") is { } ts
                    && DateTimeOffset.TryParse(ts, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : null,
                components);
        }
    }

    private static List<SbomIssue> Header(JsonElement root, out string? version)
    {
        version = null;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return [new SbomIssue("$", "A CycloneDX document is a JSON object.")];
        }

        if (Text(root, "bomFormat") != "CycloneDX")
        {
            return [new SbomIssue("bomFormat", root.TryGetProperty("spdxVersion", out _)
                ? $"Must be \"CycloneDX\". This looks like SPDX JSON: send it as {SbomFormats.SpdxJsonMediaType}."
                : "Must be \"CycloneDX\" for CycloneDX JSON.")];
        }

        version = Text(root, "specVersion");
        return version is not null && SupportedVersions.Contains(version)
            ? []
            : [new SbomIssue("specVersion", $"Supported versions: {string.Join(", ", SupportedVersions)}. Got: {version ?? "none"}.")];
    }

    internal static SbomAnalysis Rejected(params SbomIssue[] issues) => new(issues, null, null, null, null, null, null, []);

    private Task<JsonSchema> LoadAsync(string version) =>
        JsonSchema.FromFileAsync(Path.Combine(_schemaRoot, version, $"bom-{version}.schema.json"));

    private static bool Flatten(JsonElement list, List<SbomComponentInfo> into)
    {
        if (list.ValueKind != JsonValueKind.Array)
        {
            return true;
        }

        foreach (var c in list.EnumerateArray())
        {
            if (into.Count >= MaxComponents)
            {
                return false;
            }

            into.Add(new SbomComponentInfo(Text(c, "bom-ref"), Text(c, "type") ?? "library", Text(c, "group"), Text(c, "name") ?? "", Text(c, "version"), Text(c, "purl"),
                Text(c, "cpe")));
            if (c.TryGetProperty("components", out var nested) && !Flatten(nested, into))
            {
                return false;
            }
        }

        return true;
    }

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}

/// <summary>Turns JSON Schema validation errors into readable issues with a dotted path.</summary>
internal static class SchemaIssues
{
    /// <summary>The innermost errors say what is actually wrong; the wrappers (oneOf, array item) only say where.</summary>
    public static IEnumerable<SbomIssue> Leaves(IEnumerable<ValidationError> errors)
    {
        foreach (var error in errors)
        {
            if (error is ChildSchemaValidationError child && child.Errors.Count > 0)
            {
                // For oneOf/anyOf report the branch with the fewest problems: usually the intended one.
                var best = child.Errors.Values.OrderBy(e => e.Count).First();
                var nested = Leaves(best).ToList();
                if (nested.Count > 0)
                {
                    foreach (var issue in nested)
                    {
                        yield return issue;
                    }

                    continue;
                }
            }

            var path = (error.Path ?? "#").TrimStart('#', '/');
            if (error.Property is { } property && !path.EndsWith(property, StringComparison.Ordinal))
            {
                path = path.Length == 0 ? property : $"{path}.{property}";
            }

            yield return new SbomIssue(path.Length == 0 ? "$" : path.Replace('/', '.'), Describe(error.Kind));
        }
    }

    private static string Describe(ValidationErrorKind kind) => kind switch
    {
        ValidationErrorKind.PropertyRequired => "Required property is missing.",
        ValidationErrorKind.NoAdditionalPropertiesAllowed => "Property is not allowed by the schema.",
        ValidationErrorKind.NotInEnumeration => "Value is not one of the allowed values.",
        ValidationErrorKind.PatternMismatch => "Value does not match the required pattern.",
        ValidationErrorKind.StringExpected => "Must be a string.",
        ValidationErrorKind.IntegerExpected => "Must be an integer.",
        ValidationErrorKind.NumberExpected => "Must be a number.",
        ValidationErrorKind.ArrayExpected => "Must be an array.",
        ValidationErrorKind.ObjectExpected => "Must be an object.",
        ValidationErrorKind.BooleanExpected => "Must be true or false.",
        _ => $"Schema rule violated: {kind}.",
    };
}
