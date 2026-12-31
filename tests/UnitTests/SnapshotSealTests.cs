// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aftory.Domain.CustomerAccess;
using Aftory.Infrastructure.CustomerAccess;

namespace Aftory.UnitTests;

/// <summary>PSCP-103: what leaves Aftory opens with its own key only, and the page outside reads what Aftory writes (docs/84 §4).</summary>
public class SnapshotSealTests
{
    [Fact]
    public void Only_the_same_key_opens_it_and_no_two_seals_are_alike()
    {
        var document = Encoding.UTF8.GetBytes("""{"customer":"Nordwind"}""");
        var key = SnapshotSeal.NewLinkSecret();

        var first = SnapshotSeal.Seal(key, document);
        var second = SnapshotSeal.Seal(key, document);

        Assert.Equal(document, SnapshotSeal.Open(key, first));
        Assert.NotEqual(first, second);
        Assert.Null(SnapshotSeal.Open(SnapshotSeal.NewLinkSecret(), first));
    }

    [Fact]
    public void Any_changed_part_makes_it_unreadable()
    {
        var key = SnapshotSeal.NewLinkSecret();
        var parts = SnapshotSeal.Seal(key, RandomNumberGenerator.GetBytes(200)).Split('.');
        for (var i = 0; i < parts.Length; i++)
        {
            var changed = (string[])parts.Clone();
            changed[i] = parts[i].Length == 0 ? "AAAA" : (parts[i][0] == 'A' ? 'B' : 'A') + parts[i][1..];
            Assert.Null(SnapshotSeal.Open(key, string.Join('.', changed)));
        }

        Assert.Null(SnapshotSeal.Open(key, "not a snapshot"));
    }

    [Fact]
    public void Keys_codes_and_slots_have_the_promised_form()
    {
        Assert.Matches("^[A-Za-z0-9_-]{43}$", SnapshotSeal.NewLinkSecret());
        Assert.Matches("^([0-9A-HJKMNP-TV-Z]{4}-){5}[0-9A-HJKMNP-TV-Z]{4}$", SnapshotSeal.NewFileCode());
        Assert.Matches("^[0-9a-f]{32}$", SnapshotSeal.NewPortalId());
    }

    /// <summary>
    /// The page has its own implementation (src/Web/src/viewer/seal.ts); both open this file. With AFTORY_WRITE_DOCS=1 it is
    /// written anew. A change that the page cannot read needs a new <see cref="SnapshotDocument.CurrentVersion"/>.
    /// </summary>
    [Fact]
    public void Contract_example_opens_and_matches_the_writer()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Aftory.slnx")))
        {
            dir = dir.Parent;
        }

        var path = Path.Combine(dir!.FullName, "contracts", "fixtures", "customer-view", "snapshot.v1.json");
        var document = Example().ToJson();
        if (Environment.GetEnvironmentVariable("AFTORY_WRITE_DOCS") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var example = new JsonObject { ["code"] = Code, ["sealed"] = SnapshotSeal.Seal(Code, document), ["document"] = JsonNode.Parse(document) };
            File.WriteAllText(path, example.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n");
        }

        var stored = JsonNode.Parse(File.ReadAllText(path))!;
        var opened = SnapshotSeal.Open(stored["code"]!.GetValue<string>(), stored["sealed"]!.GetValue<string>());

        Assert.NotNull(opened);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(opened), stored["document"]));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(document), stored["document"]), "The writer changed: see the comment on this test.");
    }

    /// <summary>Six groups from the alphabet of file codes, plainly not random.</summary>
    private const string Code = "TEST-TEST-TEST-TEST-TEST-TEST";

    private static SnapshotDocument Example()
    {
        var at = new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
        var release = new Guid("11111111-1111-4111-8111-111111111111");
        var view = new CustomerViewDto("Lab Org", "Nordwind Żółć", at, at.AddDays(90), 2,
            [
                new("nw-prod", "Lab App", "production", ["1.4.0"], 3, 1, "supported", new DateTimeOffset(2028, 1, 31, 0, 0, 0, TimeSpan.Zero)),
                new("nw-test", "Lab App", "test", [], 0, 0, "unknown", null),
            ],
            [new(release, "Lab App", "1.4.0", "cyclonedx-json", 2)],
            [
                new("CVE-2026-1", "Lab App", at.AddDays(-3), false, new("Update Lab App", "Hello Nordwind"),
                    new("Zaktualizuj Lab App", "Dzień dobry <b>Nordwind</b>"),
                    [new("nw-prod", "affected", at.AddDays(2)), new("nw-test", "not_confirmed", null)]),
            ],
            [
                new("LAB-SA-2026-0001", "CVE-2026-2", "Lab App", "Older issue", "en", 1, at.AddDays(-52), "https://lab.example.test/2026/lab-sa-2026-0001.html",
                    [new("nw-prod", "fixed", null)]),
            ],
            [
                new("LAB-77", "Lab App", at.AddDays(-1), false, new("Import drops a line", "Hello Nordwind"), new("Import gubi pozycję", "Dzień dobry Nordwind"),
                    [new("nw-prod", "release_with_fault", at.AddDays(2)), new("nw-test", "not_confirmed", null)]),
            ]);
        return new(SnapshotDocument.CurrentVersion, view,
            [new(release, "openvex", "lab-app-1.4.0.openvex.json", "application/json", Encoding.UTF8.GetBytes("""{"statements":[]}"""))],
            [new(release, "sbom")]);
    }
}
