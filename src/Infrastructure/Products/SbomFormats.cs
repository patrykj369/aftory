// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Infrastructure.Products;

/// <summary>
/// The SBOM formats a release accepts (FR-012, FR-014). The format is named by the request's media
/// type, never guessed from the content: the same bytes always go through the same validator.
/// </summary>
public static class SbomFormats
{
    public const string CycloneDxJson = "cyclonedx-json";
    public const string CycloneDxXml = "cyclonedx-xml";
    public const string SpdxJson = "spdx-json";
    public const string SpdxTagValue = "spdx-tag-value";

    public const string CycloneDxJsonMediaType = "application/vnd.cyclonedx+json";
    public const string CycloneDxXmlMediaType = "application/vnd.cyclonedx+xml";
    public const string SpdxJsonMediaType = "application/spdx+json";
    public const string SpdxTagValueMediaType = "text/spdx";

    public const string Accepted =
        $"CycloneDX JSON ({CycloneDxJsonMediaType} or application/json), CycloneDX XML ({CycloneDxXmlMediaType}), " +
        $"SPDX JSON ({SpdxJsonMediaType}) or SPDX tag-value ({SpdxTagValueMediaType})";

    /// <summary>The format named by a Content-Type header (parameters such as charset ignored); null when not accepted.</summary>
    public static string? FromContentType(string? contentType) =>
        contentType?.Split(';')[0].Trim().ToLowerInvariant() switch
        {
            CycloneDxJsonMediaType or "application/json" => CycloneDxJson,
            CycloneDxXmlMediaType => CycloneDxXml,
            SpdxJsonMediaType => SpdxJson,
            SpdxTagValueMediaType => SpdxTagValue,
            _ => null,
        };

    public static string MediaType(string format) => format switch
    {
        CycloneDxXml => CycloneDxXmlMediaType,
        SpdxJson => SpdxJsonMediaType,
        SpdxTagValue => SpdxTagValueMediaType,
        _ => CycloneDxJsonMediaType,
    };

    public static string FileExtension(string format) => format switch
    {
        CycloneDxXml => ".cdx.xml",
        SpdxJson => ".spdx.json",
        SpdxTagValue => ".spdx",
        _ => ".cdx.json",
    };
}

/// <summary>One entry point for every SBOM format: the request's cheap precheck and the worker's full validation.</summary>
public sealed class SbomValidator(CycloneDxValidator cycloneDxJson, CycloneDxXmlValidator cycloneDxXml, SpdxValidator spdx)
{
    public static IReadOnlyList<SbomIssue> Precheck(string format, ReadOnlyMemory<byte> document) => format switch
    {
        SbomFormats.CycloneDxJson => CycloneDxValidator.Precheck(document),
        SbomFormats.CycloneDxXml => CycloneDxXmlValidator.Precheck(document),
        SbomFormats.SpdxJson => SpdxValidator.PrecheckJson(document),
        SbomFormats.SpdxTagValue => SpdxValidator.PrecheckTagValue(document),
        _ => [new SbomIssue("$", $"Unknown SBOM format {format}.")],
    };

    public Task<SbomAnalysis> AnalyzeAsync(string format, ReadOnlyMemory<byte> document, CancellationToken ct) => format switch
    {
        SbomFormats.CycloneDxJson => cycloneDxJson.AnalyzeAsync(document, ct),
        SbomFormats.CycloneDxXml => Task.FromResult(cycloneDxXml.Analyze(document)),
        SbomFormats.SpdxJson => spdx.AnalyzeJsonAsync(document, ct),
        SbomFormats.SpdxTagValue => spdx.AnalyzeTagValueAsync(document, ct),
        _ => Task.FromResult(CycloneDxValidator.Rejected(new SbomIssue("$", $"Unknown SBOM format {format}."))),
    };
}
