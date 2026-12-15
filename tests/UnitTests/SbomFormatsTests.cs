// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using Aftory.Infrastructure.Products;

namespace Aftory.UnitTests;

/// <summary>
/// FR-014: SPDX 2.2/2.3 (JSON and tag-value) and CycloneDX XML, each checked against the official
/// schema offline and mapped to the same component list. Fixtures are real Syft and Trivy output
/// for the Java lab build b101 (lab/lab.sh sbom-formats).
/// </summary>
public class SbomFormatsTests
{
    private static readonly SbomValidator Validator = new(new CycloneDxValidator(), new CycloneDxXmlValidator(), new SpdxValidator());

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures", "sbom-formats", name));

    private static Task<SbomAnalysis> Analyze(string format, string text) => Validator.AnalyzeAsync(format, Encoding.UTF8.GetBytes(text), CancellationToken.None);

    private const string MinimalTagValue = """
        SPDXVersion: SPDX-2.3
        DataLicense: CC0-1.0
        SPDXID: SPDXRef-DOCUMENT
        DocumentName: shop
        DocumentNamespace: https://example.test/spdx/shop-1
        Creator: Tool: hand
        Created: 2026-12-15T10:00:00Z

        PackageName: shop
        SPDXID: SPDXRef-shop
        PackageVersion: 4.2.0
        PackageDownloadLocation: NOASSERTION
        PrimaryPackagePurpose: APPLICATION

        PackageName: log4j-core
        SPDXID: SPDXRef-log4j
        PackageVersion: 2.14.1
        PackageDownloadLocation: NOASSERTION
        PackageComment: <text>first line
        second line</text>
        ExternalRef: PACKAGE-MANAGER purl pkg:maven/org.apache.logging.log4j/log4j-core@2.14.1

        Relationship: SPDXRef-DOCUMENT DESCRIBES SPDXRef-shop
        Relationship: SPDXRef-shop DEPENDS_ON SPDXRef-log4j
        """;

    [Theory]
    [InlineData("lab-java-b101.syft.spdx.json", SbomFormats.SpdxJson, "2.3")]
    [InlineData("lab-java-b101.syft-2.2.spdx.json", SbomFormats.SpdxJson, "2.2")]
    [InlineData("lab-java-b101.trivy.spdx.json", SbomFormats.SpdxJson, "2.3")]
    [InlineData("lab-java-b101.syft.spdx", SbomFormats.SpdxTagValue, "2.3")]
    [InlineData("lab-java-b101.trivy.spdx", SbomFormats.SpdxTagValue, "2.3")]
    [InlineData("lab-java-b101.syft.cdx.xml", SbomFormats.CycloneDxXml, "1.7")]
    public async Task Real_tool_output_is_valid_and_lists_the_jars_by_purl(string file, string format, string version)
    {
        var document = Fixture(file);
        Assert.Empty(SbomValidator.Precheck(format, document));

        var result = await Validator.AnalyzeAsync(format, document, CancellationToken.None);

        Assert.True(result.Valid, string.Join("; ", result.Issues));
        Assert.Equal(version, result.SpecVersion);
        Assert.NotNull(result.GeneratedAt);
        var purls = result.Components.Select(c => c.Purl).Where(p => p is not null).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(["pkg:maven/aftory.lab/lab-java-app@2.0.0", "pkg:maven/org.apache.commons/commons-lang3@3.11", "pkg:maven/org.apache.commons/commons-text@1.9"], purls);
        Assert.Contains(result.Components, c => c.Purl == "pkg:maven/org.apache.commons/commons-text@1.9" && c.Version == "1.9" && c.Type == "library");
    }

    [Fact]
    public async Task Json_and_tag_value_of_the_same_spdx_document_give_the_same_components()
    {
        var json = await Validator.AnalyzeAsync(SbomFormats.SpdxJson, Fixture("lab-java-b101.syft.spdx.json"), CancellationToken.None);
        var tagValue = await Validator.AnalyzeAsync(SbomFormats.SpdxTagValue, Fixture("lab-java-b101.syft.spdx"), CancellationToken.None);

        Assert.Equal(json.Components.Select(c => (c.Name, c.Version, c.Purl, c.Type)), tagValue.Components.Select(c => (c.Name, c.Version, c.Purl, c.Type)));
    }

    [Fact]
    public async Task The_described_package_is_the_subject_and_not_a_component()
    {
        var result = await Analyze(SbomFormats.SpdxTagValue, MinimalTagValue);

        Assert.True(result.Valid, string.Join("; ", result.Issues));
        Assert.Equal(("shop", "4.2.0"), (result.SubjectName, result.SubjectVersion));
        Assert.Equal("https://example.test/spdx/shop-1", result.SerialNumber);
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero), result.GeneratedAt);
        var component = Assert.Single(result.Components);
        Assert.Equal(("SPDXRef-log4j", "log4j-core", "2.14.1", "pkg:maven/org.apache.logging.log4j/log4j-core@2.14.1"),
            (component.BomRef, component.Name, component.Version, component.Purl));
    }

    [Fact]
    public async Task Several_described_packages_leave_the_subject_unknown()
    {
        var result = await Analyze(SbomFormats.SpdxTagValue, MinimalTagValue + "\nRelationship: SPDXRef-DOCUMENT DESCRIBES SPDXRef-log4j\n");

        Assert.True(result.Valid, string.Join("; ", result.Issues));
        Assert.Null(result.SubjectName);
        Assert.Empty(result.Components);
    }

    [Theory]
    [InlineData("FooBar: x", "line 14", "Unknown or misplaced tag FooBar.")]
    [InlineData("SnippetSPDXID: SPDXRef-s1", "line 14", "SPDX snippets are not supported in tag-value. Send the document as SPDX JSON.")]
    [InlineData("PackageVersion: 9", "line 14", "PackageVersion appears twice for the same element.")]
    [InlineData("ExternalRef: purl-only", "line 14", "ExternalRef must be \"CATEGORY type locator\".")]
    public async Task Tag_value_problems_are_reported_with_their_line(string extra, string path, string message)
    {
        var text = MinimalTagValue.Replace("PrimaryPackagePurpose: APPLICATION", "PrimaryPackagePurpose: APPLICATION\n" + extra, StringComparison.Ordinal);

        var issue = Assert.Single((await Analyze(SbomFormats.SpdxTagValue, text)).Issues);

        Assert.Equal((path, message), (issue.Path, issue.Message));
    }

    [Fact]
    public async Task A_tag_value_package_without_download_location_fails_the_official_schema()
    {
        var result = await Analyze(SbomFormats.SpdxTagValue, MinimalTagValue.Replace("PackageDownloadLocation: NOASSERTION\nPrimaryPackagePurpose", "PrimaryPackagePurpose", StringComparison.Ordinal));

        Assert.Contains(result.Issues, i => i.Path.StartsWith("packages", StringComparison.Ordinal) && i.Message == "Required property is missing.");
    }

    [Theory]
    [InlineData(SbomFormats.SpdxJson, "{not json", "$")]
    [InlineData(SbomFormats.SpdxJson, """{"bomFormat":"CycloneDX","specVersion":"1.6"}""", "spdxVersion")]
    [InlineData(SbomFormats.SpdxJson, """{"@context":"https://spdx.org/rdf/3.0.1/spdx-context.jsonld","@graph":[]}""", "spdxVersion")]
    [InlineData(SbomFormats.SpdxJson, """{"spdxVersion":"SPDX-2.1"}""", "spdxVersion")]
    [InlineData(SbomFormats.SpdxTagValue, "DataLicense: CC0-1.0\nSPDXVersion: SPDX-2.3", "SPDXVersion")]
    [InlineData(SbomFormats.SpdxTagValue, "SPDXVersion: SPDX-3.0", "SPDXVersion")]
    [InlineData(SbomFormats.CycloneDxXml, "<bom xmlns=\"http://cyclonedx.org/schema/bom/1.5\"/>", "specVersion")]
    [InlineData(SbomFormats.CycloneDxXml, "<sbom/>", "$")]
    [InlineData(SbomFormats.CycloneDxXml, "<bom", "line 1:5")]
    [InlineData(SbomFormats.CycloneDxJson, """{"spdxVersion":"SPDX-2.3"}""", "bomFormat")]
    public void Precheck_rejects_what_the_named_format_does_not_accept(string format, string text, string path) =>
        Assert.Equal(path, Assert.Single(SbomValidator.Precheck(format, Encoding.UTF8.GetBytes(text))).Path);

    [Fact]
    public void Spdx_json_sent_as_cyclonedx_is_told_where_to_go() =>
        Assert.Contains(SbomFormats.SpdxJsonMediaType, Assert.Single(SbomValidator.Precheck(SbomFormats.CycloneDxJson, Encoding.UTF8.GetBytes("""{"spdxVersion":"SPDX-2.3"}"""))).Message, StringComparison.Ordinal);

    [Fact]
    public async Task Cyclonedx_xml_with_an_external_entity_is_refused_without_reading_it()
    {
        const string xxe = """
            <?xml version="1.0"?>
            <!DOCTYPE bom [<!ENTITY x SYSTEM "file:///etc/passwd">]>
            <bom xmlns="http://cyclonedx.org/schema/bom/1.6" version="1"><components><component type="library"><name>&x;</name></component></components></bom>
            """;

        Assert.NotEmpty(SbomValidator.Precheck(SbomFormats.CycloneDxXml, Encoding.UTF8.GetBytes(xxe)));
        Assert.False((await Analyze(SbomFormats.CycloneDxXml, xxe)).Valid);
    }

    [Fact]
    public async Task Cyclonedx_xml_against_the_xsd_reports_the_line()
    {
        const string bad = """
            <bom xmlns="http://cyclonedx.org/schema/bom/1.6" version="1">
              <components><component type="spaceship"><name>x</name></component></components>
            </bom>
            """;

        var result = await Analyze(SbomFormats.CycloneDxXml, bad);

        Assert.False(result.Valid);
        Assert.StartsWith("line 2:", result.Issues[0].Path, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cyclonedx_xml_flattens_nested_components_like_json()
    {
        const string nested = """
            <bom xmlns="http://cyclonedx.org/schema/bom/1.6" serialNumber="urn:uuid:3e671687-395b-41f5-a30f-a58921a69b79" version="3">
              <metadata><timestamp>2026-12-15T10:00:00Z</timestamp><component type="application"><name>shop</name><version>4.2.0</version></component></metadata>
              <components>
                <component type="framework" bom-ref="a"><group>org.example</group><name>outer</name><version>1</version><purl>pkg:maven/org.example/outer@1</purl>
                  <components><component type="library" bom-ref="b"><name>inner</name><version>2</version></component></components>
                </component>
              </components>
            </bom>
            """;

        var result = await Analyze(SbomFormats.CycloneDxXml, nested);

        Assert.True(result.Valid, string.Join("; ", result.Issues));
        Assert.Equal(("1.6", 3, "shop", "4.2.0"), (result.SpecVersion, result.BomVersion, result.SubjectName, result.SubjectVersion));
        Assert.Equal(["outer", "inner"], result.Components.Select(c => c.Name));
        Assert.Equal(("org.example", "framework", "pkg:maven/org.example/outer@1"), (result.Components[0].Group, result.Components[0].Type, result.Components[0].Purl));
    }

    [Theory]
    [InlineData("application/vnd.cyclonedx+json", SbomFormats.CycloneDxJson)]
    [InlineData("application/json; charset=utf-8", SbomFormats.CycloneDxJson)]
    [InlineData("application/vnd.cyclonedx+xml", SbomFormats.CycloneDxXml)]
    [InlineData("application/spdx+json", SbomFormats.SpdxJson)]
    [InlineData("TEXT/SPDX", SbomFormats.SpdxTagValue)]
    [InlineData("application/xml", null)]
    [InlineData("text/plain", null)]
    [InlineData(null, null)]
    public void The_media_type_names_the_format(string? contentType, string? format) =>
        Assert.Equal(format, SbomFormats.FromContentType(contentType));
}
