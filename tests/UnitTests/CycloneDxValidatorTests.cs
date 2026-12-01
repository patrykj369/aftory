// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using System.Text.Json.Nodes;
using Aftory.Infrastructure.Products;

namespace Aftory.UnitTests;

/// <summary>FR-012: CycloneDX JSON checked against the official schemas pinned in the repository, offline.</summary>
public class CycloneDxValidatorTests
{
    private static readonly CycloneDxValidator Validator = new();

    private static JsonObject Lab(string id) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "sbom", $"{id}.cdx.json")))!.AsObject();

    private static Task<SbomAnalysis> Analyze(JsonNode doc) => Validator.AnalyzeAsync(Encoding.UTF8.GetBytes(doc.ToJsonString()), CancellationToken.None);

    private static JsonObject AsVersion16(JsonObject doc)
    {
        doc["specVersion"] = "1.6";
        doc["$schema"] = "http://cyclonedx.org/schema/bom-1.6.schema.json";
        return doc;
    }

    [Theory]
    [InlineData("lab-app-b101")]
    [InlineData("lab-app-b102")]
    [InlineData("lab-app-b103")]
    public async Task Real_lab_sboms_are_valid_in_17_and_16(string id)
    {
        var v17 = await Analyze(Lab(id));
        var v16 = await Analyze(AsVersion16(Lab(id)));

        Assert.True(v17.Valid, string.Join("; ", v17.Issues));
        Assert.True(v16.Valid, string.Join("; ", v16.Issues));
        Assert.Equal("1.7", v17.SpecVersion);
        Assert.Equal("lab-app", v17.SubjectName);
        Assert.Contains(v17.Components, c => c.Name == "Newtonsoft.Json" && c.Purl!.StartsWith("pkg:nuget/Newtonsoft.Json@", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("{not json", "$")]
    [InlineData("[]", "$")]
    [InlineData("""{"bomFormat":"SPDX","specVersion":"1.6"}""", "bomFormat")]
    [InlineData("""{"bomFormat":"CycloneDX","specVersion":"1.5"}""", "specVersion")]
    [InlineData("""{"bomFormat":"CycloneDX"}""", "specVersion")]
    public void Precheck_rejects_what_is_not_supported_cyclonedx(string json, string path)
    {
        var issues = CycloneDxValidator.Precheck(Encoding.UTF8.GetBytes(json));

        Assert.Equal(path, Assert.Single(issues).Path);
    }

    [Fact]
    public void Precheck_accepts_a_supported_header_and_leaves_the_rest_to_the_schema() =>
        Assert.Empty(CycloneDxValidator.Precheck(Encoding.UTF8.GetBytes("""{"bomFormat":"CycloneDX","specVersion":"1.7","whatever":1}""")));

    [Fact]
    public async Task A_component_of_an_unknown_type_is_rejected_with_its_location()
    {
        var doc = Lab("lab-app-b101");
        doc["components"]![0]!["type"] = "spaceship";

        var result = await Analyze(doc);

        Assert.False(result.Valid);
        Assert.Contains(result.Issues, i => i.Path.StartsWith("components[0]", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Unknown_top_level_fields_are_rejected()
    {
        var doc = Lab("lab-app-b101");
        doc["tenantId"] = "someone-else";

        var result = await Analyze(doc);

        Assert.Contains(result.Issues, i => i.Path == "tenantId");
    }

    [Fact]
    public async Task An_invalid_spdx_licence_id_is_caught_through_the_referenced_spdx_schema()
    {
        var doc = Lab("lab-app-b101");
        doc["components"]![0]!["licenses"] = new JsonArray(new JsonObject { ["license"] = new JsonObject { ["id"] = "NOT-A-LICENCE" } });

        Assert.False((await Analyze(doc)).Valid);
    }

    [Fact]
    public async Task Nested_components_are_flattened_in_document_order()
    {
        var doc = Lab("lab-app-b101");
        doc["components"] = new JsonArray(
            new JsonObject
            {
                ["type"] = "library",
                ["name"] = "outer",
                ["components"] = new JsonArray(new JsonObject { ["type"] = "file", ["name"] = "inner" }),
            },
            new JsonObject { ["type"] = "library", ["name"] = "second" });
        doc.Remove("dependencies");

        var result = await Analyze(doc);

        Assert.True(result.Valid, string.Join("; ", result.Issues));
        Assert.Equal(["outer", "inner", "second"], result.Components.Select(c => c.Name));
    }

    [Fact]
    public async Task A_document_with_thousands_of_errors_gives_a_bounded_answer()
    {
        var doc = Lab("lab-app-b101");
        doc["components"] = new JsonArray(Enumerable.Range(0, 500).Select(_ => (JsonNode)new JsonObject { ["type"] = "nope", ["name"] = 1 }).ToArray());
        doc.Remove("dependencies");

        var result = await Analyze(doc);

        Assert.InRange(result.Issues.Count, 1, CycloneDxValidator.MaxIssues);
    }
}
