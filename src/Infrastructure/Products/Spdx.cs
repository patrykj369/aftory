// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using NJsonSchema;

namespace Aftory.Infrastructure.Products;

/// <summary>
/// SPDX 2.2 and 2.3 (FR-014): JSON validated against the official schemas pinned in
/// contracts/schemas/vendor/spdx, offline. Tag-value is first translated to the same JSON
/// (<see cref="SpdxTagValue"/>), so both serialisations obey the same schema rules.
/// Components are the packages the document lists, except the package(s) the document describes:
/// that is the subject, like metadata.component in CycloneDX.
/// </summary>
public sealed class SpdxValidator
{
    public static readonly IReadOnlyList<string> SupportedVersions = ["2.2", "2.3"];
    private const int MaxDepth = 64;
    private const string DocumentId = "SPDXRef-DOCUMENT";

    private readonly ConcurrentDictionary<string, Lazy<Task<JsonSchema>>> _schemas = new();
    private readonly string _schemaRoot;

    public SpdxValidator(string? schemaRoot = null) =>
        _schemaRoot = schemaRoot ?? Path.Combine(AppContext.BaseDirectory, "schemas", "spdx");

    public static IReadOnlyList<SbomIssue> PrecheckJson(ReadOnlyMemory<byte> document)
    {
        try
        {
            using var json = JsonDocument.Parse(document, new JsonDocumentOptions { MaxDepth = MaxDepth });
            return Header(json.RootElement, out _);
        }
        catch (JsonException)
        {
            return [new SbomIssue("$", "Not a valid JSON document (or nested deeper than 64 levels).")];
        }
    }

    public static IReadOnlyList<SbomIssue> PrecheckTagValue(ReadOnlyMemory<byte> document)
    {
        if (!SpdxTagValue.TryDecode(document, out var text))
        {
            return [new SbomIssue("$", "SPDX tag-value must be UTF-8 text.")];
        }

        var version = SpdxTagValue.FirstTag(text, "SPDXVersion");
        return version is null
            ? [new SbomIssue("SPDXVersion", "The document must start with SPDXVersion (SPDX tag-value).")]
            : VersionIssues(version, "SPDXVersion", out _);
    }

    public async Task<SbomAnalysis> AnalyzeJsonAsync(ReadOnlyMemory<byte> document, CancellationToken ct)
    {
        try
        {
            return await AnalyzeAsync(Encoding.UTF8.GetString(document.Span), ct);
        }
        catch (DecoderFallbackException)
        {
            return CycloneDxValidator.Rejected(new SbomIssue("$", "Not UTF-8 text."));
        }
    }

    public async Task<SbomAnalysis> AnalyzeTagValueAsync(ReadOnlyMemory<byte> document, CancellationToken ct)
    {
        var precheck = PrecheckTagValue(document);
        if (precheck.Count > 0)
        {
            return CycloneDxValidator.Rejected([.. precheck]);
        }

        SpdxTagValue.TryDecode(document, out var text);
        var (json, issues) = SpdxTagValue.ToJson(text);
        return issues.Count > 0
            ? CycloneDxValidator.Rejected([.. issues.Take(CycloneDxValidator.MaxIssues)])
            : await AnalyzeAsync(json!.ToJsonString(), ct);
    }

    private async Task<SbomAnalysis> AnalyzeAsync(string text, CancellationToken ct)
    {
        JsonDocument json;
        try
        {
            json = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = MaxDepth });
        }
        catch (JsonException)
        {
            return CycloneDxValidator.Rejected(new SbomIssue("$", "Not a valid JSON document (or nested deeper than 64 levels)."));
        }

        using (json)
        {
            var root = json.RootElement;
            var header = Header(root, out var version);
            if (header.Count > 0)
            {
                return CycloneDxValidator.Rejected([.. header]);
            }

            var schema = await _schemas.GetOrAdd(version!, v => new Lazy<Task<JsonSchema>>(() =>
                JsonSchema.FromFileAsync(Path.Combine(_schemaRoot, v, "spdx-schema.json")))).Value.WaitAsync(ct);
            var errors = schema.Validate(text);
            if (errors.Count > 0)
            {
                return CycloneDxValidator.Rejected([.. SchemaIssues.Leaves(errors).Take(CycloneDxValidator.MaxIssues)]);
            }

            var described = Described(root);
            JsonElement? subject = null;
            var components = new List<SbomComponentInfo>();
            if (root.TryGetProperty("packages", out var packages))
            {
                foreach (var p in packages.EnumerateArray())
                {
                    if (described.Contains(Text(p, "SPDXID") ?? ""))
                    {
                        subject = described.Count == 1 ? p : null;
                        continue;
                    }

                    if (components.Count >= CycloneDxValidator.MaxComponents)
                    {
                        return CycloneDxValidator.Rejected(new SbomIssue("packages", $"More than {CycloneDxValidator.MaxComponents} packages; split the SBOM or raise the limit."));
                    }

                    components.Add(new SbomComponentInfo(Text(p, "SPDXID"), Type(Text(p, "primaryPackagePurpose")), null,
                        Text(p, "name") ?? "", Text(p, "versionInfo"), Purl(p), Cpe(p)));
                }
            }

            var creation = root.GetProperty("creationInfo");
            return new SbomAnalysis(
                [],
                version,
                Text(root, "documentNamespace"),
                null,
                subject is { } s ? Text(s, "name") : null,
                subject is { } v2 ? Text(v2, "versionInfo") : null,
                Text(creation, "created") is { } created
                    && DateTimeOffset.TryParse(created, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null,
                components);
        }
    }

    private static List<SbomIssue> Header(JsonElement root, out string? version)
    {
        version = null;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return [new SbomIssue("$", "An SPDX JSON document is a JSON object.")];
        }

        if (root.TryGetProperty("bomFormat", out _))
        {
            return [new SbomIssue("spdxVersion", $"This looks like CycloneDX: send it as {SbomFormats.CycloneDxJsonMediaType}.")];
        }

        if (root.TryGetProperty("@context", out _))
        {
            return [new SbomIssue("spdxVersion", "SPDX 3 (JSON-LD) is not supported yet. Send SPDX 2.3 or 2.2 JSON.")];
        }

        return Text(root, "spdxVersion") is { } declared
            ? VersionIssues(declared, "spdxVersion", out version)
            : [new SbomIssue("spdxVersion", "Required property is missing.")];
    }

    private static List<SbomIssue> VersionIssues(string declared, string path, out string? version)
    {
        version = declared.StartsWith("SPDX-", StringComparison.Ordinal) ? declared[5..] : null;
        if (version is not null && SupportedVersions.Contains(version))
        {
            return [];
        }

        version = null;
        return [new SbomIssue(path, $"Supported versions: SPDX-{string.Join(", SPDX-", SupportedVersions)}. Got: {declared}.")];
    }

    /// <summary>What the document is about: documentDescribes plus DESCRIBES / DESCRIBED_BY relationships of the document.</summary>
    private static HashSet<string> Described(JsonElement root)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (root.TryGetProperty("documentDescribes", out var describes))
        {
            foreach (var id in describes.EnumerateArray())
            {
                ids.Add(id.GetString()!);
            }
        }

        var self = Text(root, "SPDXID") ?? DocumentId;
        if (root.TryGetProperty("relationships", out var relationships))
        {
            foreach (var r in relationships.EnumerateArray())
            {
                var type = Text(r, "relationshipType");
                if (type == "DESCRIBES" && Text(r, "spdxElementId") == self && Text(r, "relatedSpdxElement") is { } described)
                {
                    ids.Add(described);
                }
                else if (type == "DESCRIBED_BY" && Text(r, "relatedSpdxElement") == self && Text(r, "spdxElementId") is { } element)
                {
                    ids.Add(element);
                }
            }
        }

        return ids;
    }

    /// <summary>The first purl external reference; SPDX 2.2 tools write the category with an underscore or a hyphen.</summary>
    private static string? Purl(JsonElement package)
    {
        if (!package.TryGetProperty("externalRefs", out var refs))
        {
            return null;
        }

        foreach (var r in refs.EnumerateArray())
        {
            if (Text(r, "referenceType") == "purl" && Text(r, "referenceCategory") is "PACKAGE-MANAGER" or "PACKAGE_MANAGER")
            {
                return Text(r, "referenceLocator");
            }
        }

        return null;
    }

    /// <summary>The first CPE external reference, 2.3 before 2.2.</summary>
    private static string? Cpe(JsonElement package) =>
        package.TryGetProperty("externalRefs", out var refs)
            ? refs.EnumerateArray().Where(r => Text(r, "referenceCategory") == "SECURITY" && Text(r, "referenceType") is "cpe23Type" or "cpe22Type")
                .OrderBy(r => Text(r, "referenceType") == "cpe23Type" ? 0 : 1).Select(r => Text(r, "referenceLocator")).FirstOrDefault()
            : null;

    /// <summary>SPDX primary package purpose in the CycloneDX component type vocabulary used by the rest of Aftory.</summary>
    private static string Type(string? purpose) => purpose switch
    {
        "APPLICATION" => "application",
        "FRAMEWORK" => "framework",
        "CONTAINER" => "container",
        "OPERATING_SYSTEM" or "OPERATING-SYSTEM" => "operating-system",
        "DEVICE" => "device",
        "FIRMWARE" => "firmware",
        "FILE" => "file",
        _ => "library",
    };

    private static string? Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}

/// <summary>
/// SPDX 2.x tag-value translated to the equivalent SPDX JSON (spec annex "tag-value format"), so
/// the official JSON schema decides validity. Unknown tags are rejected with their line, not dropped:
/// a silently skipped tag could hide what the producer meant. Snippets are not translated; such a
/// document is rejected with advice to send SPDX JSON.
/// </summary>
public static class SpdxTagValue
{
    private enum Scope
    {
        Document,
        Package,
        File,
        License,
        Annotation,
        Review,
    }

    private static readonly Dictionary<string, string> DocumentFields = new(StringComparer.Ordinal)
    {
        ["SPDXVersion"] = "spdxVersion",
        ["DataLicense"] = "dataLicense",
        ["DocumentName"] = "name",
        ["DocumentNamespace"] = "documentNamespace",
        ["DocumentComment"] = "comment",
    };

    private static readonly Dictionary<string, string> CreationFields = new(StringComparer.Ordinal)
    {
        ["LicenseListVersion"] = "licenseListVersion",
        ["Created"] = "created",
        ["CreatorComment"] = "comment",
    };

    private static readonly Dictionary<string, string> PackageFields = new(StringComparer.Ordinal)
    {
        ["PackageVersion"] = "versionInfo",
        ["PackageFileName"] = "packageFileName",
        ["PackageSupplier"] = "supplier",
        ["PackageOriginator"] = "originator",
        ["PackageDownloadLocation"] = "downloadLocation",
        ["PackageHomePage"] = "homepage",
        ["PackageSourceInfo"] = "sourceInfo",
        ["PackageLicenseConcluded"] = "licenseConcluded",
        ["PackageLicenseDeclared"] = "licenseDeclared",
        ["PackageLicenseComments"] = "licenseComments",
        ["PackageCopyrightText"] = "copyrightText",
        ["PackageSummary"] = "summary",
        ["PackageDescription"] = "description",
        ["PackageComment"] = "comment",
        ["ReleaseDate"] = "releaseDate",
        ["BuiltDate"] = "builtDate",
        ["ValidUntilDate"] = "validUntilDate",
    };

    private static readonly Dictionary<string, string> PackageLists = new(StringComparer.Ordinal)
    {
        ["PackageLicenseInfoFromFiles"] = "licenseInfoFromFiles",
        ["PackageAttributionText"] = "attributionTexts",
    };

    private static readonly Dictionary<string, string> FileFields = new(StringComparer.Ordinal)
    {
        ["LicenseConcluded"] = "licenseConcluded",
        ["LicenseComments"] = "licenseComments",
        ["FileCopyrightText"] = "copyrightText",
        ["FileComment"] = "comment",
        ["FileNotice"] = "noticeText",
    };

    private static readonly Dictionary<string, string> FileLists = new(StringComparer.Ordinal)
    {
        ["FileType"] = "fileTypes",
        ["LicenseInfoInFile"] = "licenseInfoInFiles",
        ["FileContributor"] = "fileContributors",
        ["FileAttributionText"] = "attributionTexts",
        ["FileDependency"] = "fileDependencies",
    };

    private static readonly Dictionary<string, string> LicenseFields = new(StringComparer.Ordinal)
    {
        ["ExtractedText"] = "extractedText",
        ["LicenseName"] = "name",
        ["LicenseComment"] = "comment",
    };

    public static bool TryDecode(ReadOnlyMemory<byte> document, out string text)
    {
        try
        {
            text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(document.Span).TrimStart('﻿');
            return true;
        }
        catch (DecoderFallbackException)
        {
            text = "";
            return false;
        }
    }

    /// <summary>The value of the first tag of the document (comments and blank lines skipped) when it is <paramref name="tag"/>.</summary>
    public static string? FirstTag(string text, string tag)
    {
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            var colon = trimmed.IndexOf(':', StringComparison.Ordinal);
            return colon > 0 && trimmed[..colon].Trim() == tag ? trimmed[(colon + 1)..].Trim() : null;
        }

        return null;
    }

    public static (JsonObject? Json, List<SbomIssue> Issues) ToJson(string text)
    {
        var issues = new List<SbomIssue>();
        var doc = new JsonObject();
        var creation = new JsonObject();
        var packages = new JsonArray();
        var files = new JsonArray();
        var licenses = new JsonArray();
        var relationships = new JsonArray();
        var annotations = new List<(JsonObject Annotation, string? Target, int Line)>();
        var reviews = new JsonArray();
        var externalDocuments = new JsonArray();
        var scope = Scope.Document;
        JsonObject current = doc;
        JsonObject? lastRelationship = null;
        JsonObject? lastExternalRef = null;

        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var number = i + 1;
            var line = lines[i];
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                issues.Add(Line(number, "Expected \"Tag: value\"."));
                continue;
            }

            var tag = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            if (value.StartsWith("<text>", StringComparison.Ordinal))
            {
                var collected = new StringBuilder(value["<text>".Length..]);
                var start = number;
                while (!collected.ToString().Contains("</text>", StringComparison.Ordinal) && ++i < lines.Length)
                {
                    collected.Append('\n').Append(lines[i]);
                }

                var full = collected.ToString();
                var end = full.IndexOf("</text>", StringComparison.Ordinal);
                if (end < 0)
                {
                    issues.Add(Line(start, "<text> is not closed by </text>."));
                    break;
                }

                value = full[..end];
            }

            void Set(JsonObject target, string field)
            {
                if (target.ContainsKey(field))
                {
                    issues.Add(Line(number, $"{tag} appears twice for the same element."));
                    return;
                }

                target[field] = value;
            }

            void Add(JsonObject target, string field, JsonNode item)
            {
                if (target[field] is not JsonArray list)
                {
                    target[field] = list = [];
                }

                list.Add(item);
            }

            switch (tag)
            {
                case "SPDXID":
                    Set(current, "SPDXID");
                    break;
                case var t when scope == Scope.Document && DocumentFields.TryGetValue(t, out var field):
                    Set(doc, field);
                    break;
                case var t when CreationFields.TryGetValue(t, out var field):
                    Set(creation, field);
                    break;
                case "Creator":
                    Add(creation, "creators", value);
                    break;
                case "ExternalDocumentRef":
                    if (Parts(value, 3) is [var id, var uri, var checksum] && Checksum(checksum) is { } sum)
                    {
                        externalDocuments.Add(new JsonObject { ["externalDocumentId"] = id, ["spdxDocument"] = uri, ["checksum"] = sum });
                    }
                    else
                    {
                        issues.Add(Line(number, "ExternalDocumentRef must be \"DocumentRef-id uri ALGORITHM: value\"."));
                    }

                    break;
                case "PackageName":
                    scope = Scope.Package;
                    current = new JsonObject { ["name"] = value };
                    packages.Add(current);
                    lastExternalRef = null;
                    break;
                case var t when scope == Scope.Package && PackageFields.TryGetValue(t, out var field):
                    Set(current, field);
                    break;
                case var t when scope == Scope.Package && PackageLists.TryGetValue(t, out var field):
                    Add(current, field, value);
                    break;
                case "FilesAnalyzed" when scope == Scope.Package:
                    if (value is "true" or "false")
                    {
                        current["filesAnalyzed"] = value == "true";
                    }
                    else
                    {
                        issues.Add(Line(number, "FilesAnalyzed must be true or false."));
                    }

                    break;
                case "PrimaryPackagePurpose" when scope == Scope.Package:
                    current["primaryPackagePurpose"] = value.Replace('-', '_');
                    break;
                case "PackageVerificationCode" when scope == Scope.Package:
                    current["packageVerificationCode"] = VerificationCode(value);
                    break;
                case "PackageChecksum" when scope == Scope.Package:
                case "FileChecksum" when scope == Scope.File:
                    if (Checksum(value) is { } checksumNode)
                    {
                        Add(current, "checksums", checksumNode);
                    }
                    else
                    {
                        issues.Add(Line(number, $"{tag} must be \"ALGORITHM: value\"."));
                    }

                    break;
                case "ExternalRef" when scope == Scope.Package:
                    if (Parts(value, 3) is [var category, var type, var locator])
                    {
                        lastExternalRef = new JsonObject { ["referenceCategory"] = category.Replace('_', '-'), ["referenceType"] = type, ["referenceLocator"] = locator };
                        Add(current, "externalRefs", lastExternalRef);
                    }
                    else
                    {
                        issues.Add(Line(number, "ExternalRef must be \"CATEGORY type locator\"."));
                    }

                    break;
                case "ExternalRefComment" when lastExternalRef is not null:
                    lastExternalRef["comment"] = value;
                    break;
                case "FileName":
                    scope = Scope.File;
                    current = new JsonObject { ["fileName"] = value };
                    files.Add(current);
                    break;
                case var t when scope == Scope.File && FileFields.TryGetValue(t, out var field):
                    Set(current, field);
                    break;
                case var t when scope == Scope.File && FileLists.TryGetValue(t, out var field):
                    Add(current, field, value);
                    break;
                case "LicenseID":
                    scope = Scope.License;
                    current = new JsonObject { ["licenseId"] = value };
                    licenses.Add(current);
                    break;
                case var t when scope == Scope.License && LicenseFields.TryGetValue(t, out var field):
                    Set(current, field);
                    break;
                case "LicenseCrossReference" when scope == Scope.License:
                    Add(current, "seeAlsos", value);
                    break;
                case "Relationship":
                    if (Parts(value, 3) is [var element, var relationshipType, var related])
                    {
                        lastRelationship = new JsonObject { ["spdxElementId"] = element, ["relationshipType"] = relationshipType, ["relatedSpdxElement"] = related };
                        relationships.Add(lastRelationship);
                    }
                    else
                    {
                        issues.Add(Line(number, "Relationship must be \"SPDXRef-a TYPE SPDXRef-b\"."));
                    }

                    break;
                case "RelationshipComment" when lastRelationship is not null:
                    lastRelationship["comment"] = value;
                    break;
                case "Annotator":
                    scope = Scope.Annotation;
                    current = new JsonObject { ["annotator"] = value };
                    annotations.Add((current, null, number));
                    break;
                case "AnnotationDate" when scope == Scope.Annotation:
                    Set(current, "annotationDate");
                    break;
                case "AnnotationType" when scope == Scope.Annotation:
                    Set(current, "annotationType");
                    break;
                case "AnnotationComment" when scope == Scope.Annotation:
                    Set(current, "comment");
                    break;
                case "SPDXREF" when scope == Scope.Annotation:
                    annotations[^1] = (annotations[^1].Annotation, value, annotations[^1].Line);
                    break;
                case "Reviewer":
                    scope = Scope.Review;
                    current = new JsonObject { ["reviewer"] = value };
                    reviews.Add(current);
                    break;
                case "ReviewDate" when scope == Scope.Review:
                    Set(current, "reviewDate");
                    break;
                case "ReviewComment" when scope == Scope.Review:
                    Set(current, "comment");
                    break;
                case var t when t.StartsWith("Snippet", StringComparison.Ordinal) || t == "LicenseInfoInSnippet":
                    issues.Add(Line(number, "SPDX snippets are not supported in tag-value. Send the document as SPDX JSON."));
                    break;
                default:
                    issues.Add(Line(number, $"Unknown or misplaced tag {tag}."));
                    break;
            }
        }

        if (issues.Count > 0)
        {
            return (null, issues);
        }

        doc["creationInfo"] = creation;
        Attach(doc, "externalDocumentRefs", externalDocuments);
        Attach(doc, "packages", packages);
        Attach(doc, "files", files);
        Attach(doc, "hasExtractedLicensingInfos", licenses);
        Attach(doc, "relationships", relationships);
        Attach(doc, "revieweds", reviews);

        // An annotation belongs to the element SPDXREF names (JSON nests it there).
        var elements = packages.Concat(files).OfType<JsonObject>().Where(e => e["SPDXID"] is not null)
            .GroupBy(e => (string)e["SPDXID"]!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var (annotation, target, number) in annotations)
        {
            JsonObject? owner = target is null ? null
                : target == (string?)doc["SPDXID"] ? doc
                : elements.GetValueOrDefault(target);
            if (owner is null)
            {
                issues.Add(Line(number, "The annotation's SPDXREF names no element of this document."));
                continue;
            }

            if (owner["annotations"] is not JsonArray list)
            {
                owner["annotations"] = list = [];
            }

            list.Add(annotation);
        }

        return issues.Count > 0 ? (null, issues) : (doc, issues);
    }

    private static void Attach(JsonObject doc, string field, JsonArray list)
    {
        if (list.Count > 0)
        {
            doc[field] = list;
        }
    }

    private static string[] Parts(string value, int count) =>
        value.Split(' ', count, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static JsonObject? Checksum(string value)
    {
        var colon = value.IndexOf(':', StringComparison.Ordinal);
        return colon > 0 && value[(colon + 1)..].Trim() is { Length: > 0 } hash
            ? new JsonObject { ["algorithm"] = value[..colon].Trim(), ["checksumValue"] = hash }
            : null;
    }

    /// <summary>"hex" or "hex (excludes: a, b)".</summary>
    private static JsonObject VerificationCode(string value)
    {
        var open = value.IndexOf('(', StringComparison.Ordinal);
        var code = new JsonObject { ["packageVerificationCodeValue"] = (open < 0 ? value : value[..open]).Trim() };
        if (open >= 0)
        {
            var inner = value[(open + 1)..].TrimEnd(')', ' ');
            var colon = inner.IndexOf(':', StringComparison.Ordinal);
            var excluded = new JsonArray();
            foreach (var file in (colon >= 0 ? inner[(colon + 1)..] : inner).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                excluded.Add(file);
            }

            code["packageVerificationCodeExcludedFiles"] = excluded;
        }

        return code;
    }

    private static SbomIssue Line(int number, string message) => new(string.Create(CultureInfo.InvariantCulture, $"line {number}"), message);
}
