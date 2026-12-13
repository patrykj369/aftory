// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Findings;
using Aftory.Infrastructure.Findings;

namespace Aftory.UnitTests;

/// <summary>Reading and writing VEX documents (PSCP-061): OpenVEX and CycloneDX VEX.</summary>
public class VexDocumentsTests
{
    private static readonly VexExportSubject Subject = new("Lab Org", "lab-app", "Lab App", "lab-app-b101", new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));

    private static readonly VexExportStatement[] Statements =
    [
        new("CVE-2099-0001", AssessmentOutcome.NotAffected, "The vulnerable parser is never called.", ["analysis ANL-7"],
            new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero)),
        new("CVE-2099-0002", AssessmentOutcome.Affected, "Update to b102.", [], new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero)),
        new("GHSA-5crp-9r3c-p9vr", AssessmentOutcome.Fixed, "Fixed by the dependency update.", ["commit abc123"],
            new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero)),
        new("CVE-2099-0004", AssessmentOutcome.Unknown, "Waiting for the supplier.", [], new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero)),
    ];

    private static (VexDocument? Document, IReadOnlyList<VexIssue> Issues) Read(string json) => VexDocuments.Read(Encoding.UTF8.GetBytes(json));

    [Fact]
    public void Reads_openvex_statements_and_maps_every_status()
    {
        var (doc, issues) = Read("""
            {
              "@context": "https://openvex.dev/ns/v0.2.0",
              "@id": "urn:example:vex:1",
              "author": "Supplier",
              "timestamp": "2026-12-10T08:00:00Z",
              "version": 1,
              "statements": [
                { "vulnerability": { "name": "CVE-2099-0001" }, "products": [{ "@id": "pkg:nuget/Lab@1" }], "status": "not_affected",
                  "justification": "component_not_present", "impact_statement": "Not shipped." },
                { "vulnerability": "CVE-2099-0002", "products": ["pkg:nuget/Lab@1"], "status": "affected", "action_statement": "Update." },
                { "vulnerability": { "name": "CVE-2099-0003" }, "status": "fixed" },
                { "vulnerability": { "name": "CVE-2099-0004" }, "status": "under_investigation", "status_notes": "Looking." },
                { "vulnerability": { "name": "CVE-2099-0005" }, "status": "wontfix" },
                { "status": "fixed" },
                7
              ]
            }
            """);
        Assert.Empty(issues);
        Assert.NotNull(doc);
        Assert.Equal((VexFormat.Openvex, "urn:example:vex:1", "Supplier"), (doc.Format, doc.DocumentId, doc.Author));
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero), doc.IssuedAt);
        Assert.Equal(
            [AssessmentOutcome.NotAffected, AssessmentOutcome.Affected, AssessmentOutcome.Fixed, AssessmentOutcome.Unknown, null, AssessmentOutcome.Fixed, null],
            doc.Statements.Select(s => s.Outcome));
        Assert.Equal(["pkg:nuget/Lab@1"], doc.Statements[0].Products);
        Assert.Equal(["pkg:nuget/Lab@1"], doc.Statements[1].Products);
        Assert.Equal(("component_not_present", "Not shipped."), (doc.Statements[0].Justification, doc.Statements[0].Detail));
        Assert.Null(doc.Statements[0].Problem);
        Assert.Contains("Unknown status \"wontfix\"", doc.Statements[4].Problem, StringComparison.Ordinal);
        Assert.Contains("vulnerability identifier", doc.Statements[5].Problem, StringComparison.Ordinal);
        Assert.Equal("Not an object.", doc.Statements[6].Problem);
    }

    [Fact]
    public void Reads_cyclonedx_analysis_states()
    {
        var (doc, issues) = Read("""
            {
              "bomFormat": "CycloneDX", "specVersion": "1.6", "serialNumber": "urn:uuid:3e671687-395b-41f5-a30f-a58921a69b79", "version": 1,
              "metadata": { "timestamp": "2026-12-09T10:00:00Z", "authors": [{ "name": "Upstream PSIRT" }] },
              "vulnerabilities": [
                { "id": "CVE-2099-0001", "analysis": { "state": "not_affected", "justification": "code_not_reachable", "detail": "Unreachable." } },
                { "id": "CVE-2099-0002", "analysis": { "state": "false_positive" } },
                { "id": "CVE-2099-0003", "analysis": { "state": "exploitable", "response": ["update", "workaround_available"] }, "affects": [{ "ref": "app" }] },
                { "id": "CVE-2099-0004", "analysis": { "state": "resolved_with_pedigree" } },
                { "id": "CVE-2099-0005", "analysis": { "state": "in_triage" } },
                { "id": "CVE-2099-0006" }
              ]
            }
            """);
        Assert.Empty(issues);
        Assert.NotNull(doc);
        Assert.Equal((VexFormat.Cyclonedx, "Upstream PSIRT"), (doc.Format, doc.Author));
        Assert.Equal(
            [AssessmentOutcome.NotAffected, AssessmentOutcome.NotAffected, AssessmentOutcome.Affected, AssessmentOutcome.Fixed, AssessmentOutcome.Unknown, null],
            doc.Statements.Select(s => s.Outcome));
        Assert.Equal("Response: update, workaround_available", doc.Statements[2].Detail);
        Assert.Equal(["app"], doc.Statements[2].Products);
        Assert.Contains("without analysis", doc.Statements[5].Problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("nope", "$", "Not JSON")]
    [InlineData("[]", "$", "Not an object")]
    [InlineData("""{"spdxVersion":"SPDX-2.3"}""", "$", "Neither OpenVEX")]
    [InlineData("""{"@context":"https://example.com/ns"}""", "$.@context", "Unknown context")]
    [InlineData("""{"@context":"https://openvex.dev/ns/v0.2.0"}""", "$.statements", "Missing")]
    [InlineData("""{"@context":"https://openvex.dev/ns/v0.2.0","statements":[]}""", "$.statements", "1 to 10000")]
    [InlineData("""{"bomFormat":"CycloneDX","specVersion":"1.3","vulnerabilities":[{}]}""", "$.specVersion", "1.4 to 1.7")]
    [InlineData("""{"bomFormat":"CycloneDX","specVersion":"1.6","components":[]}""", "$.vulnerabilities", "Missing")]
    public void Refuses_documents_that_are_not_vex(string json, string path, string message)
    {
        var (doc, issues) = Read(json);
        Assert.Null(doc);
        var issue = Assert.Single(issues);
        Assert.Equal(path, issue.Path);
        Assert.Contains(message, issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Writes_openvex_that_reads_back_to_the_same_decisions()
    {
        var bytes = VexDocuments.WriteOpenVex(Subject, Statements);
        Assert.Equal(bytes, VexDocuments.WriteOpenVex(Subject, Statements));
        var json = JsonNode.Parse(bytes)!;
        Assert.Equal("Lab Org", json["author"]!.GetValue<string>());
        Assert.Equal("2026-12-05T10:00:00Z", json["timestamp"]!.GetValue<string>());
        Assert.Matches("^urn:aftory:vex:[0-9a-f]{8}-[0-9a-f]{4}-8[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$", json["@id"]!.GetValue<string>());
        var first = json["statements"]![0]!;
        Assert.Equal("The vulnerable parser is never called.", first["impact_statement"]!.GetValue<string>());
        Assert.Equal("Evidence: analysis ANL-7", first["status_notes"]!.GetValue<string>());
        Assert.Equal("Update to b102.", json["statements"]![1]!["action_statement"]!.GetValue<string>());
        Assert.Equal("Fixed by the dependency update.\nEvidence: commit abc123", json["statements"]![2]!["status_notes"]!.GetValue<string>());

        var (doc, _) = VexDocuments.Read(bytes);
        Assert.Equal(Statements.Select(s => (s.VulnerabilityId, (AssessmentOutcome?)s.Outcome)), doc!.Statements.Select(s => (s.VulnerabilityId!, s.Outcome)));
        Assert.All(doc.Statements, s => Assert.Equal(["pkg:generic/lab-app@lab-app-b101"], s.Products));
    }

    [Fact]
    public void Writes_cyclonedx_vex_that_reads_back_to_the_same_decisions()
    {
        var bytes = VexDocuments.WriteCycloneDx(Subject, Statements);
        Assert.Equal(bytes, VexDocuments.WriteCycloneDx(Subject, Statements));
        var json = JsonNode.Parse(bytes)!;
        Assert.Matches("^urn:uuid:[0-9a-f]{8}-[0-9a-f]{4}-8[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$", json["serialNumber"]!.GetValue<string>());
        Assert.Equal("pkg:generic/lab-app@lab-app-b101", json["metadata"]!["component"]!["bom-ref"]!.GetValue<string>());
        Assert.Equal(["not_affected", "exploitable", "resolved", "in_triage"],
            json["vulnerabilities"]!.AsArray().Select(v => v!["analysis"]!["state"]!.GetValue<string>()));

        var (doc, _) = VexDocuments.Read(bytes);
        Assert.Equal(("Lab Org", VexFormat.Cyclonedx), (doc!.Author, doc.Format));
        Assert.Equal(Statements.Select(s => (s.VulnerabilityId, (AssessmentOutcome?)s.Outcome)), doc.Statements.Select(s => (s.VulnerabilityId!, s.Outcome)));
    }

    [Fact]
    public void A_release_without_approved_decisions_exports_an_empty_document_dated_by_the_release()
    {
        var json = JsonNode.Parse(VexDocuments.WriteOpenVex(Subject, []))!;
        Assert.Empty(json["statements"]!.AsArray());
        Assert.Equal("2026-12-01T09:00:00Z", json["timestamp"]!.GetValue<string>());
    }

    /// <summary>
    /// The example exports in contracts/fixtures/vex are what the code writes; the contract test validates them against
    /// the official OpenVEX and CycloneDX 1.6 schemas. With AFTORY_WRITE_DOCS=1 the files are rewritten for review.
    /// </summary>
    [Fact]
    public void Contract_examples_match_the_writer()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Aftory.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        foreach (var (name, bytes) in new[]
                 {
                     ("lab-app-b101.openvex.json", VexDocuments.WriteOpenVex(Subject, Statements)),
                     ("lab-app-b101.vex.cdx.json", VexDocuments.WriteCycloneDx(Subject, Statements)),
                 })
        {
            var path = Path.Combine(dir.FullName, "contracts", "fixtures", "vex", name);
            var expected = Encoding.UTF8.GetString(bytes) + "\n";
            if (Environment.GetEnvironmentVariable("AFTORY_WRITE_DOCS") == "1")
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, expected);
                continue;
            }

            Assert.True(File.Exists(path) && File.ReadAllText(path) == expected,
                $"{name} differs from the writer. Run the unit tests with AFTORY_WRITE_DOCS=1 and review the diff.");
        }
    }
}
