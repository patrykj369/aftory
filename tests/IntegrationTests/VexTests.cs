// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.IntegrationTests;

/// <summary>
/// VEX import and export (PSCP-061, FR-035, T-SCA-01): a statement becomes at most a draft that a Security Manager must
/// approve, open drafts are never overwritten, a document that contradicts itself writes nothing, and export carries
/// approved assessments only.
/// </summary>
public class VexTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Created(Guid Id);
    private sealed record Item(int Index, string? VulnerabilityId, string? Status, string? Outcome, string Result, int? Revision, string? Problem);
    private sealed record Preview(string Format, string? DocumentId, string? Author, DateTimeOffset? IssuedAt, int Statements, Item[] Items);
    private sealed record Import(Guid Id, Guid ReleaseId, string Format, string FileName, string DocumentSha256, long Size, string? DocumentId,
        string? Author, DateTimeOffset? IssuedAt, int Statements, int DraftsCreated, Item[] Items, DateTimeOffset ImportedAt, Guid? ImportedBy);
    private sealed record ListOf<T>(T[] Items);
    private sealed record AssessmentDto(Guid Id, string VulnerabilityId, int Revision, string Outcome, string Reason, string[] EvidenceRefs, string Status);
    private sealed record Overview(string VulnerabilityId, string State, string EffectiveOutcome, AssessmentDto? Current, AssessmentDto? Latest);

    private sealed record Team(Guid Tenant, HttpClient Admin, HttpClient Operator, HttpClient Security, HttpClient Viewer, Guid Release);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static string Fixture(string dir, string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", dir, name));

    private static async Task<T> Expect<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == status, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task<Team> TeamAsync()
    {
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        var adminClient = await factory.SessionAsync(admin);
        var op = await factory.UserAsync("operator");
        await factory.AddMemberAsync(tenant, op, Role.Operator);
        var sec = await factory.UserAsync("security");
        await factory.AddMemberAsync(tenant, sec, Role.SecurityManager);
        var viewer = await factory.UserAsync("viewer");
        await factory.AddMemberAsync(tenant, viewer, Role.Viewer);
        var product = await Expect<Created>(await adminClient.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App" }),
            HttpStatusCode.Created);
        var release = await Expect<Created>(await adminClient.PostAsync(U($"/api/v1/products/{product.Id}/releases"),
            new StringContent(Fixture("releases", "lab-app-b101.json"), Encoding.UTF8, "application/json")), HttpStatusCode.Created);
        return new(tenant, adminClient, await factory.SessionAsync(op), await factory.SessionAsync(sec), await factory.SessionAsync(viewer), release.Id);
    }

    private static string OpenVex(params (string Id, string Status, string? Note)[] statements) => new JsonObject
    {
        ["@context"] = "https://openvex.dev/ns/v0.2.0",
        ["@id"] = "https://supplier.example/vex/lab-2026-0001",
        ["author"] = "Supplier Security Team",
        ["timestamp"] = "2026-12-10T08:00:00Z",
        ["version"] = 1,
        ["statements"] = new JsonArray([.. statements.Select(s => (JsonNode)new JsonObject
        {
            ["vulnerability"] = new JsonObject { ["name"] = s.Id },
            ["products"] = new JsonArray(new JsonObject { ["@id"] = "pkg:nuget/Lab.App@1.0.0" }),
            ["status"] = s.Status,
            ["justification"] = s.Status == "not_affected" ? "vulnerable_code_not_in_execute_path" : null,
            ["impact_statement"] = s.Note,
            ["action_statement"] = s.Status == "affected" ? "Update to 1.0.1." : null,
        })]),
    }.ToJsonString();

    private static Task<HttpResponseMessage> PostVexAsync(HttpClient client, Guid release, string document, bool dryRun = false,
        string mediaType = "application/json", string fileName = "supplier.openvex.json") =>
        client.PostAsync(U($"/api/v1/releases/{release}/vex?fileName={fileName}{(dryRun ? "&dryRun=true" : "")}"),
            new StringContent(document, Encoding.UTF8, mediaType));

    private static async Task<AssessmentDto> ReviseAsync(HttpClient client, Guid release, string vulnerability, int ifMatch, string outcome,
        params string[] evidence)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, U($"/api/v1/releases/{release}/assessments/{vulnerability}"))
        {
            Content = JsonContent.Create(new { outcome, reason = "Decided in Aftory after reading the code paths.", evidenceRefs = evidence }),
        };
        request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{ifMatch}\""));
        return await Expect<AssessmentDto>(await client.SendAsync(request));
    }

    private static async Task<AssessmentDto> ApproveAsync(HttpClient client, AssessmentDto draft)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, U($"/api/v1/assessments/{draft.Id}/approve"));
        request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{draft.Revision}\""));
        return await Expect<AssessmentDto>(await client.SendAsync(request));
    }

    private static async Task<Dictionary<string, Overview>> OverviewAsync(HttpClient client, Guid release) =>
        (await Expect<ListOf<Overview>>(await client.GetAsync(U($"/api/v1/releases/{release}/assessments")))).Items.ToDictionary(o => o.VulnerabilityId);

    private async Task<string[]> AuditActionsAsync(Guid tenant)
    {
        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        return await db.AuditEvents.IgnoreQueryFilters().Where(e => e.TenantId == tenant).Select(e => e.Action).ToArrayAsync();
    }

    [Fact]
    public async Task Imported_statements_are_drafts_that_close_nothing_until_a_security_manager_approves_them()
    {
        var team = await TeamAsync();
        var document = OpenVex(
            ("CVE-2099-1001", "not_affected", "The vulnerable parser is never called."),
            ("CVE-2099-1002", "affected", null),
            ("CVE-2099-1003", "under_investigation", null));

        // A preview reads the document and writes nothing.
        var preview = await Expect<Preview>(await PostVexAsync(team.Operator, team.Release, document, dryRun: true));
        Assert.Equal(("openvex", "Supplier Security Team", 3), (preview.Format, preview.Author, preview.Statements));
        Assert.All(preview.Items, i => Assert.Equal("draft_created", i.Result));
        Assert.Empty(await OverviewAsync(team.Viewer, team.Release));

        var import = await Expect<Import>(await PostVexAsync(team.Operator, team.Release, document), HttpStatusCode.Created);
        Assert.Equal((3, 3), (import.Statements, import.DraftsCreated));
        Assert.Equal(["not_affected", "affected", "unknown"], import.Items.Select(i => i.Outcome));
        Assert.All(import.Items, i => Assert.Equal(1, i.Revision));

        // T-SCA-01: an unapproved VEX statement does not confirm "not affected".
        var overview = await OverviewAsync(team.Viewer, team.Release);
        Assert.Equal(("draft", "unknown"), (overview["CVE-2099-1001"].State, overview["CVE-2099-1001"].EffectiveOutcome));
        var draft = overview["CVE-2099-1001"].Latest!;
        Assert.StartsWith("OpenVEX statement: not_affected (vulnerable_code_not_in_execute_path), from Supplier Security Team, issued 2026-12-10.",
            draft.Reason, StringComparison.Ordinal);
        Assert.Contains("never called", draft.Reason, StringComparison.Ordinal);
        Assert.Contains($"vex-import:{import.Id}", draft.EvidenceRefs);
        Assert.Contains("vex:https://supplier.example/vex/lab-2026-0001", draft.EvidenceRefs);

        await ApproveAsync(team.Security, draft);
        overview = await OverviewAsync(team.Viewer, team.Release);
        Assert.Equal(("approved", "not_affected"), (overview["CVE-2099-1001"].State, overview["CVE-2099-1001"].EffectiveOutcome));

        // The import is on record with its original, for everyone who can read the release.
        var history = await Expect<ListOf<Import>>(await team.Viewer.GetAsync(U($"/api/v1/releases/{team.Release}/vex/imports")));
        Assert.Equal(import.Id, Assert.Single(history.Items).Id);
        Assert.Equal(3, history.Items[0].Items.Length);
        var original = await team.Viewer.GetAsync(U($"/api/v1/vex-imports/{import.Id}/document"));
        Assert.Equal(HttpStatusCode.OK, original.StatusCode);
        Assert.Equal(document, await original.Content.ReadAsStringAsync());
        Assert.Contains("vex.imported", await AuditActionsAsync(team.Tenant));
    }

    [Fact]
    public async Task Import_keeps_open_drafts_skips_what_is_already_decided_and_refuses_contradictions()
    {
        var team = await TeamAsync();
        var same = await ApproveAsync(team.Security, await ReviseAsync(team.Operator, team.Release, "CVE-2099-2001", 0, "not_affected", "ticket SEC-1"));
        var different = await ApproveAsync(team.Security, await ReviseAsync(team.Operator, team.Release, "CVE-2099-2002", 0, "affected"));
        var open = await ReviseAsync(team.Operator, team.Release, "CVE-2099-2003", 0, "affected");

        var import = await Expect<Import>(await PostVexAsync(team.Operator, team.Release, OpenVex(
            ("CVE-2099-2001", "not_affected", "Not in the execute path."),
            ("CVE-2099-2002", "fixed", "Fixed in 1.0.1."),
            ("CVE-2099-2003", "not_affected", "Supplier says no."),
            ("CVE-2099-2004", "not_affected", "One product."),
            ("CVE-2099-2004", "affected", null),
            ("CVE-2099-2005", "not_affected", "Same status twice."),
            ("CVE-2099-2005", "not_affected", "For a second product."),
            ("not a cve", "not_affected", null),
            ("CVE-2099-2006", "maybe", null))), HttpStatusCode.Created);

        string Result(int index) => import.Items.Single(i => i.Index == index).Result;
        Assert.Equal("unchanged", Result(0));
        Assert.Equal("draft_created", Result(1));
        Assert.Equal("open_draft", Result(2));
        Assert.Equal(("ambiguous", "ambiguous"), (Result(3), Result(4)));
        Assert.Equal("draft_created", Result(5));
        Assert.DoesNotContain(import.Items, i => i.Index == 6); // the repeat with the same status is one decision
        Assert.Equal(("invalid", "invalid"), (Result(7), Result(8)));
        Assert.Contains("Unknown status \"maybe\"", import.Items.Single(i => i.Index == 8).Problem, StringComparison.Ordinal);
        Assert.Equal(2, import.DraftsCreated);

        var overview = await OverviewAsync(team.Viewer, team.Release);
        Assert.Equal(same.Revision, overview["CVE-2099-2001"].Latest!.Revision);
        // The approved decision still counts while the supplier's "fixed" waits as a draft.
        Assert.Equal(("draft", "affected"), (overview["CVE-2099-2002"].State, overview["CVE-2099-2002"].EffectiveOutcome));
        Assert.Equal(different.Id, overview["CVE-2099-2002"].Current!.Id);
        Assert.Equal(open.Id, overview["CVE-2099-2003"].Latest!.Id);
        Assert.False(overview.ContainsKey("CVE-2099-2004"));
    }

    [Fact]
    public async Task Export_carries_approved_assessments_only_and_reimports_as_unchanged()
    {
        var team = await TeamAsync();
        await ApproveAsync(team.Security, await ReviseAsync(team.Operator, team.Release, "CVE-2099-3001", 0, "not_affected", "analysis ANL-7"));
        await ApproveAsync(team.Security, await ReviseAsync(team.Operator, team.Release, "GHSA-5crp-9r3c-p9vr", 0, "fixed", "commit abc123"));
        await ApproveAsync(team.Security, await ReviseAsync(team.Operator, team.Release, "CVE-2099-3003", 0, "affected"));
        await ReviseAsync(team.Operator, team.Release, "CVE-2099-3004", 0, "not_affected", "draft only");

        var response = await team.Viewer.GetAsync(U($"/api/v1/releases/{team.Release}/vex"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("lab-app-lab-app-b101.openvex.json", response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName);
        var openVex = await response.Content.ReadAsStringAsync();
        var doc = JsonNode.Parse(openVex)!;
        Assert.Equal("https://openvex.dev/ns/v0.2.0", doc["@context"]!.GetValue<string>());
        var statements = doc["statements"]!.AsArray();
        Assert.Equal(["CVE-2099-3001", "CVE-2099-3003", "GHSA-5crp-9r3c-p9vr"], statements.Select(s => s!["vulnerability"]!["name"]!.GetValue<string>()));
        Assert.Equal(["not_affected", "affected", "fixed"], statements.Select(s => s!["status"]!.GetValue<string>()));
        Assert.Equal("pkg:generic/lab-app@lab-app-b101", statements[0]!["products"]![0]!["@id"]!.GetValue<string>());
        Assert.Contains("ANL-7", statements[0]!["status_notes"]!.GetValue<string>(), StringComparison.Ordinal);
        // The same decisions give the same document.
        Assert.Equal(openVex, await team.Viewer.GetStringAsync(U($"/api/v1/releases/{team.Release}/vex?format=openvex")));

        var cdx = JsonNode.Parse(await team.Viewer.GetStringAsync(U($"/api/v1/releases/{team.Release}/vex?format=cyclonedx")))!;
        Assert.Equal(("CycloneDX", "1.6"), (cdx["bomFormat"]!.GetValue<string>(), cdx["specVersion"]!.GetValue<string>()));
        Assert.Equal(["not_affected", "exploitable", "resolved"], cdx["vulnerabilities"]!.AsArray().Select(v => v!["analysis"]!["state"]!.GetValue<string>()));

        // Our own export read back changes nothing.
        foreach (var (document, media) in new[] { (openVex, "application/json"), (cdx.ToJsonString(), "application/vnd.cyclonedx+json") })
        {
            var again = await Expect<Import>(await PostVexAsync(team.Operator, team.Release, document, mediaType: media), HttpStatusCode.Created);
            Assert.All(again.Items, i => Assert.Equal("unchanged", i.Result));
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await team.Viewer.GetAsync(U($"/api/v1/releases/{team.Release}/vex?format=spdx"))).StatusCode);
        Assert.Equal(3, (await AuditActionsAsync(team.Tenant)).Count(a => a == "vex.exported"));
    }

    [Fact]
    public async Task Reads_cyclonedx_vex_analysis()
    {
        var team = await TeamAsync();
        var document = new JsonObject
        {
            ["bomFormat"] = "CycloneDX",
            ["specVersion"] = "1.5",
            ["serialNumber"] = "urn:uuid:3e671687-395b-41f5-a30f-a58921a69b79",
            ["version"] = 1,
            ["metadata"] = new JsonObject { ["timestamp"] = "2026-12-09T10:00:00Z", ["supplier"] = new JsonObject { ["name"] = "Upstream Ltd" } },
            ["vulnerabilities"] = new JsonArray(
                new JsonObject
                {
                    ["id"] = "CVE-2099-4001",
                    ["analysis"] = new JsonObject { ["state"] = "false_positive", ["detail"] = "The scanner matched the wrong package." },
                    ["affects"] = new JsonArray(new JsonObject { ["ref"] = "lab-app" }),
                },
                new JsonObject
                {
                    ["id"] = "CVE-2099-4002",
                    ["analysis"] = new JsonObject { ["state"] = "resolved", ["response"] = new JsonArray("update") },
                },
                new JsonObject { ["id"] = "CVE-2099-4003" }),
        }.ToJsonString();

        var import = await Expect<Import>(await PostVexAsync(team.Operator, team.Release, document, mediaType: "application/vnd.cyclonedx+json",
            fileName: "upstream.cdx.json"), HttpStatusCode.Created);
        Assert.Equal(("cyclonedx", "Upstream Ltd", "urn:uuid:3e671687-395b-41f5-a30f-a58921a69b79"), (import.Format, import.Author, import.DocumentId));
        Assert.Equal(["not_affected", "fixed", null], import.Items.Select(i => i.Outcome));
        Assert.Equal(["draft_created", "draft_created", "invalid"], import.Items.Select(i => i.Result));
        var overview = await OverviewAsync(team.Viewer, team.Release);
        Assert.Contains("Response: update", overview["CVE-2099-4002"].Latest!.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Refuses_bad_documents_and_keeps_each_organisation_to_its_own_releases()
    {
        var team = await TeamAsync();
        var other = await TeamAsync();

        var invalid = await PostVexAsync(team.Operator, team.Release, "{ not json");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Contains("Not JSON", await invalid.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var unknown = await PostVexAsync(team.Operator, team.Release, """{"spdxVersion":"SPDX-2.3"}""");
        Assert.Contains("Neither OpenVEX", await unknown.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var empty = await PostVexAsync(team.Operator, team.Release, """{"@context":"https://openvex.dev/ns/v0.2.0","statements":[]}""");
        Assert.Contains("1 to 10000 statements", await empty.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await PostVexAsync(team.Operator, team.Release, OpenVex(("CVE-2099-5001", "fixed", null)),
            mediaType: "text/plain")).StatusCode);
        Assert.Equal(3, (await AuditActionsAsync(team.Tenant)).Count(a => a == "vex.refused"));

        var document = OpenVex(("CVE-2099-5001", "fixed", "Fixed upstream."));
        Assert.Equal(HttpStatusCode.Forbidden, (await PostVexAsync(team.Viewer, team.Release, document)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostVexAsync(team.Operator, other.Release, document)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await team.Viewer.GetAsync(U($"/api/v1/releases/{other.Release}/vex"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await team.Viewer.GetAsync(U($"/api/v1/releases/{other.Release}/vex/imports"))).StatusCode);

        var theirs = await Expect<Import>(await PostVexAsync(other.Operator, other.Release, document), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.NotFound, (await team.Viewer.GetAsync(U($"/api/v1/vex-imports/{theirs.Id}/document"))).StatusCode);
        Assert.Empty(await OverviewAsync(team.Viewer, team.Release));
    }
}
