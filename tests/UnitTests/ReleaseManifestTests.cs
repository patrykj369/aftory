// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using System.Text.Json.Nodes;
using Aftory.Domain.Products;

namespace Aftory.UnitTests;

/// <summary>Server-side manifest rules must agree with the contract (contracts/schemas/release-manifest.v1).</summary>
public class ReleaseManifestTests
{
    private static string Fixture(string path) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", path));

    private static ManifestParseResult Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return ReleaseManifest.Parse(doc.RootElement);
    }

    private static JsonObject Lab(string id) => JsonNode.Parse(Fixture($"releases/{id}.json"))!.AsObject();

    [Theory]
    [InlineData("lab-app-b101")]
    [InlineData("lab-app-b102")]
    [InlineData("lab-app-b103")]
    public void Real_lab_manifests_are_accepted(string id)
    {
        var result = Parse(Fixture($"releases/{id}.json"));

        Assert.Empty(result.Errors);
        Assert.Equal(id, result.Manifest!.ReleaseExternalId);
        Assert.All(result.Manifest.Artifacts, a => Assert.NotNull(a.Mvid));
    }

    [Fact]
    public void The_contracts_invalid_manifest_is_rejected()
    {
        var result = Parse(Fixture("invalid/release-manifest-without-artifacts.json"));

        Assert.Null(result.Manifest);
        Assert.Contains("artifacts", result.Errors.Keys);
    }

    [Fact]
    public void The_libraries_of_a_file_are_read_and_never_part_of_the_identity()
    {
        var named = Parse(Fixture("valid/release-manifest-with-components.json"));
        Assert.Empty(named.Errors);
        Assert.Equal(["pkg:nuget/BouncyCastle.Cryptography@2.4.0"], named.Manifest!.Artifacts[1].Components!);
        Assert.Null(named.Manifest.Artifacts[0].Components);

        var plain = Lab("lab-app-b101");
        var before = Parse(plain.ToJsonString()).Manifest!;
        plain["artifacts"]![1]!["components"] = new JsonArray("pkg:nuget/Newtonsoft.Json@12.0.3");
        var after = Parse(plain.ToJsonString()).Manifest!;
        Assert.Equal((before.Digest(), before.ArtifactSetDigest()), (after.Digest(), after.ArtifactSetDigest()));

        var refused = Parse(Fixture("invalid/release-manifest-component-without-type.json"));
        Assert.Contains("artifacts[0].components", refused.Errors.Keys);
        plain["artifacts"]![1]!["components"] = new JsonArray([.. Enumerable.Range(0, ReleaseManifest.MaxComponents + 1).Select(i => (JsonNode)$"pkg:nuget/P{i}@1")]);
        Assert.Contains("artifacts[1].components", Parse(plain.ToJsonString()).Errors.Keys);
    }

    [Fact]
    public void Same_label_different_build_gives_different_identity()
    {
        var b102 = Parse(Fixture("releases/lab-app-b102.json")).Manifest!;
        var b103 = Parse(Fixture("releases/lab-app-b103.json")).Manifest!;

        Assert.Equal(b102.VersionLabel, b103.VersionLabel);
        Assert.NotEqual(b102.Digest(), b103.Digest());
        Assert.NotEqual(b102.ArtifactSetDigest(), b103.ArtifactSetDigest());
    }

    [Fact]
    public void Digest_ignores_key_order_artifact_order_and_time_zone()
    {
        var original = Lab("lab-app-b101");
        original["publishedAt"] = "2026-12-01T10:00:00Z";
        var reordered = new JsonObject
        {
            ["publishedAt"] = "2026-12-01T11:00:00+01:00",
            ["artifacts"] = new JsonArray(original["artifacts"]!.AsArray().Reverse().Select(a => (JsonNode)new JsonObject
            {
                ["digest"] = a!["digest"]!.GetValue<string>(),
                ["algorithm"] = "sha256",
                ["mvid"] = a["mvid"]!.GetValue<string>().ToUpperInvariant(),
                ["name"] = a["name"]!.GetValue<string>(),
            }).ToArray()),
            ["versionLabel"] = original["versionLabel"]!.GetValue<string>(),
            ["identity"] = original["identity"]!.GetValue<string>(),
            ["releaseExternalId"] = original["releaseExternalId"]!.GetValue<string>(),
            ["schemaVersion"] = 1,
        };

        Assert.Equal(Parse(original.ToJsonString()).Manifest!.Digest(), Parse(reordered.ToJsonString()).Manifest!.Digest());
    }

    [Fact]
    public void Any_content_change_changes_the_digest_but_the_label_leaves_the_artifact_set_alone()
    {
        var original = Parse(Lab("lab-app-b101").ToJsonString()).Manifest!;
        var relabelled = Lab("lab-app-b101");
        relabelled["versionLabel"] = "9.9.9";
        var changed = Parse(relabelled.ToJsonString()).Manifest!;

        Assert.NotEqual(original.Digest(), changed.Digest());
        Assert.Equal(original.ArtifactSetDigest(), changed.ArtifactSetDigest());
    }

    public static TheoryData<string, string> Broken => new()
    {
        { """{"schemaVersion":2}""", "schemaVersion" },
        { """{"tenantId":"x"}""", "tenantId" },
        { """{"releaseExternalId":"-starts-with-dash"}""", "releaseExternalId" },
        { """{"versionLabel":""}""", "versionLabel" },
        { """{"publishedAt":"2026-12-01T10:00:00"}""", "publishedAt" },
        { """{"artifacts":[{"name":"bin/LabApp.dll","algorithm":"sha256","digest":"0bd5277267e942464448f6f0478620554d1df5e61b71c40bd33f165f17b5ad76"}]}""", "artifacts[0].name" },
        { """{"artifacts":[{"name":"LabApp.dll","algorithm":"md5","digest":"0bd5277267e942464448f6f0478620554d1df5e61b71c40bd33f165f17b5ad76"}]}""", "artifacts[0].algorithm" },
        { """{"artifacts":[{"name":"LabApp.dll","algorithm":"sha256","digest":"0BD5277267E942464448F6F0478620554D1DF5E61B71C40BD33F165F17B5AD76"}]}""", "artifacts[0].digest" },
        { """{"artifacts":[{"name":"LabApp.dll","mvid":"not-a-guid","algorithm":"sha256","digest":"0bd5277267e942464448f6f0478620554d1df5e61b71c40bd33f165f17b5ad76"}]}""", "artifacts[0].mvid" },
        { """{"artifacts":[{"name":"LabApp.dll","verified":true,"algorithm":"sha256","digest":"0bd5277267e942464448f6f0478620554d1df5e61b71c40bd33f165f17b5ad76"}]}""", "artifacts[0].verified" },
        { """{"artifacts":[{"name":"LabApp.dll","algorithm":"sha256","digest":"0bd5277267e942464448f6f0478620554d1df5e61b71c40bd33f165f17b5ad76"},{"name":"labapp.DLL","algorithm":"sha256","digest":"99177a4cbe03625768d64a3d73392310372888f74c3eb271cf775e93057a38e6"}]}""", "artifacts[1].name" },
    };

    [Theory]
    [MemberData(nameof(Broken))]
    public void Broken_manifests_are_rejected_with_the_field_named(string patch, string field)
    {
        var manifest = Lab("lab-app-b101");
        foreach (var (key, value) in JsonNode.Parse(patch)!.AsObject())
        {
            manifest[key] = value?.DeepClone();
        }

        var result = Parse(manifest.ToJsonString());

        Assert.Null(result.Manifest);
        Assert.Contains(field, result.Errors.Keys);
    }

    [Fact]
    public void Thousands_of_broken_artifacts_give_a_bounded_answer()
    {
        var manifest = Lab("lab-app-b101");
        manifest["artifacts"] = new JsonArray(Enumerable.Range(0, 5000).Select(i => (JsonNode)new JsonObject { ["name"] = $"a{i}.dll" }).ToArray());

        var result = Parse(manifest.ToJsonString());

        Assert.Null(result.Manifest);
        Assert.True(result.Errors.Count <= 50);
    }
}
