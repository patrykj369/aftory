// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>Assessments of releases (FR-031/032, T-SCA-01/02): drafts, approval by a Security Manager, revisions and review.</summary>
public class AssessmentTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string Ghsa = "GHSA-5crp-9r3c-p9vr";

    private sealed record Product(Guid Id);
    private sealed record Release(Guid Id);
    private sealed record AssessmentDto(Guid Id, string VulnerabilityId, int Revision, string Outcome, string Reason, string[] EvidenceRefs, string Status,
        Guid? SbomRevisionId, DateTimeOffset? ApprovedAt, string? ReviewReason);
    private sealed record Counts(int Reported, int NotReported);
    private sealed record Overview(string VulnerabilityId, string State, string EffectiveOutcome, Counts Findings, string? HighestSeverity,
        AssessmentDto? Current, AssessmentDto? Latest, LinkedAssessment[] Linked);
    private sealed record LinkedAssessment(string VulnerabilityId, AssessmentDto? Approved, bool Confirmed);
    private sealed record Linked(string VulnerabilityId, int AssessedReleases);
    private sealed record Exposures(Linked[] Linked);
    private sealed record ListOf<T>(T[] Items);
    private sealed record History(string VulnerabilityId, int LatestRevision, AssessmentDto[] Revisions);

    private sealed record Named(Guid Id, string Name);
    private sealed record PageOf(int Total, string? NextCursor);
    private sealed record Known(string VulnerabilityId, string? Severity, Named[] Products, int Releases, int ToAssess, int Affected, int Fixed,
        int NotAffected, DateTimeOffset? LastReportedAt, Named[] OpenCampaigns, Linked[] Linked);
    private sealed record KnownList(Known[] Items, PageOf Page, int All, int ToAssess);

    private sealed record Team(Guid Tenant, HttpClient Admin, HttpClient Operator, HttpClient Security, Guid Release);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static string Fixture(string dir, string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", dir, name));

    private async Task<Team> TeamAsync()
    {
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        var adminClient = await factory.SessionAsync(admin);
        var op = await factory.UserAsync("operator");
        await factory.AddMemberAsync(tenant, op, Role.Operator);
        var sec = await factory.UserAsync("security");
        await factory.AddMemberAsync(tenant, sec, Role.SecurityManager);
        var product = (await (await adminClient.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App" })).Content.ReadFromJsonAsync<Product>())!;
        var release = await adminClient.PostAsync(U($"/api/v1/products/{product.Id}/releases"),
            new StringContent(Fixture("releases", "lab-app-b101.json"), Encoding.UTF8, "application/json"));
        return new(tenant, adminClient, await factory.SessionAsync(op), await factory.SessionAsync(sec), (await release.Content.ReadFromJsonAsync<Release>())!.Id);
    }

    private async Task DrainAsync()
    {
        var runner = factory.Services.GetRequiredService<JobRunner>();
        var outbox = factory.Services.GetRequiredService<OutboxDispatcher>();
        while (await runner.RunDueAsync(20, CancellationToken.None) + await outbox.DispatchAsync(50, CancellationToken.None) > 0)
        {
        }
    }

    private async Task FindingsAsync(HttpClient client, Guid release, string importId, string scannedAt, bool withGhsa = true)
    {
        var doc = JsonNode.Parse(Fixture("findings", "findings-import-b101.json"))!.AsObject();
        doc["importId"] = importId;
        doc["scannedAt"] = scannedAt;
        if (!withGhsa)
        {
            doc["findings"] = new JsonArray();
        }

        var response = await client.PostAsync(U($"/api/v1/releases/{release}/finding-imports"), new StringContent(doc.ToJsonString(), Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        await DrainAsync();
    }

    private async Task SbomAsync(HttpClient client, Guid release, string id)
    {
        await client.PostAsync(U($"/api/v1/releases/{release}/sbom-imports"),
            new StringContent(Fixture("sbom", $"{id}.cdx.json"), Encoding.UTF8, "application/vnd.cyclonedx+json"));
        await DrainAsync();
    }

    private static async Task<HttpResponseMessage> ReviseAsync(HttpClient client, Guid release, string vulnerability, string? ifMatch, string outcome,
        string reason = "Analysed the call paths: the vulnerable API is not reachable.", params string[] evidence)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, U($"/api/v1/releases/{release}/assessments/{vulnerability}"))
        {
            Content = JsonContent.Create(new { outcome, reason, evidenceRefs = evidence }),
        };
        if (ifMatch is not null)
        {
            request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{ifMatch}\""));
        }

        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> ApproveAsync(HttpClient client, Guid assessment, int? revision)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, U($"/api/v1/assessments/{assessment}/approve"));
        if (revision is { } r)
        {
            request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{r}\""));
        }

        return await client.SendAsync(request);
    }

    private static async Task<AssessmentDto> Read(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<AssessmentDto>())!;
    }

    private static async Task<Overview> OverviewAsync(HttpClient client, Guid release, string vulnerability = Ghsa) =>
        (await client.GetFromJsonAsync<ListOf<Overview>>(U($"/api/v1/releases/{release}/assessments")))!.Items.Single(o => o.VulnerabilityId == vulnerability);

    [Fact]
    public async Task A_finding_with_an_unaccepted_not_affected_draft_still_counts_as_unknown()
    {
        var team = await TeamAsync();
        await FindingsAsync(team.Admin, team.Release, "sca-1", "2026-12-01T10:04:00Z");

        var before = await OverviewAsync(team.Security, team.Release);
        var draft = await Read(await ReviseAsync(team.Operator, team.Release, Ghsa, "0", "not_affected", evidence: "VEX statement from the vendor, ticket SEC-12"));
        var pending = await OverviewAsync(team.Security, team.Release);

        Assert.Equal(("unassessed", "unknown", 1, "high"), (before.State, before.EffectiveOutcome, before.Findings.Reported, before.HighestSeverity));
        Assert.Equal(("draft", 1, "not_affected"), (draft.Status, draft.Revision, draft.Outcome));
        Assert.Equal(("draft", "unknown"), (pending.State, pending.EffectiveOutcome)); // T-SCA-01: not accepted, so no "not affected"

        Assert.Equal(HttpStatusCode.Forbidden, (await ApproveAsync(team.Operator, draft.Id, 1)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ApproveAsync(team.Admin, draft.Id, 1)).StatusCode); // admin is not a Security Manager by default
        var approved = await Read(await ApproveAsync(team.Security, draft.Id, 1));
        var after = await OverviewAsync(team.Operator, team.Release);

        Assert.Equal("approved", approved.Status);
        Assert.NotNull(approved.ApprovedAt);
        Assert.Equal(("approved", "not_affected"), (after.State, after.EffectiveOutcome));
        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        Assert.True(await db.OutboxMessages.IgnoreQueryFilters().AnyAsync(m => m.TenantId == team.Tenant && m.Type == "assessment.approved"));
    }

    [Fact]
    public async Task Revisions_supersede_each_other_and_concurrent_edits_are_refused()
    {
        var team = await TeamAsync();

        Assert.Equal((HttpStatusCode)428, (await ReviseAsync(team.Security, team.Release, Ghsa, null, "affected")).StatusCode);
        var r1 = await Read(await ReviseAsync(team.Security, team.Release, Ghsa, "0", "affected"));
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await ReviseAsync(team.Operator, team.Release, Ghsa, "0", "unknown")).StatusCode);
        var r2 = await Read(await ReviseAsync(team.Operator, team.Release, Ghsa, "1", "unknown", "Not enough information yet; asked the team."));

        Assert.Equal(HttpStatusCode.Conflict, (await ApproveAsync(team.Security, r1.Id, 1)).StatusCode); // superseded draft
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await ApproveAsync(team.Security, r2.Id, 1)).StatusCode);
        Assert.Equal((HttpStatusCode)428, (await ApproveAsync(team.Security, r2.Id, null)).StatusCode);
        await Read(await ApproveAsync(team.Security, r2.Id, 2));
        Assert.Equal(HttpStatusCode.Conflict, (await ApproveAsync(team.Security, r2.Id, 2)).StatusCode); // already approved
        var r3 = await Read(await ReviseAsync(team.Security, team.Release, Ghsa, "2", "fixed", "Upgraded Newtonsoft.Json to 13.0.3 in this build.", "commit 4f2a9c1"));
        await Read(await ApproveAsync(team.Security, r3.Id, 3));

        var response = await team.Operator.GetAsync(U($"/api/v1/releases/{team.Release}/assessments/{Ghsa}"));
        var history = (await response.Content.ReadFromJsonAsync<History>())!;
        Assert.Equal("\"3\"", response.Headers.ETag!.Tag);
        Assert.Equal(["approved", "superseded", "superseded"], history.Revisions.Select(r => r.Status));
        Assert.Equal(["fixed", "unknown", "affected"], history.Revisions.Select(r => r.Outcome));
        Assert.Equal(("approved", "fixed"), ((await OverviewAsync(team.Admin, team.Release)).State, (await OverviewAsync(team.Admin, team.Release)).EffectiveOutcome));
    }

    [Theory]
    [InlineData("not_affected", "No reachable call path in our code.", 0, "evidenceRefs")]
    [InlineData("fixed", "Upgraded the library.", 0, "evidenceRefs")]
    [InlineData("affected", "short", 0, "reason")]
    [InlineData("exploitable", "Analysed the code paths carefully.", 0, "outcome")]
    [InlineData("affected", "Analysed the code paths carefully.", 21, "evidenceRefs")]
    public async Task Decisions_need_a_reason_and_closing_ones_need_evidence(string outcome, string reason, int evidence, string field)
    {
        var team = await TeamAsync();

        var response = await ReviseAsync(team.Security, team.Release, Ghsa, "0", outcome, reason, [.. Enumerable.Range(0, evidence).Select(i => $"ref-{i}")]);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(field, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_vulnerability_can_be_assessed_before_any_scanner_reports_it_but_ids_are_checked()
    {
        var team = await TeamAsync();

        await Read(await ReviseAsync(team.Security, team.Release, "CVE-2026-12345", "0", "unknown", "Customer asked; checking whether we ship the library."));
        var bad = await ReviseAsync(team.Security, team.Release, "not-an-id", "0", "unknown", "Customer asked about this one.");

        var overview = await OverviewAsync(team.Operator, team.Release, "CVE-2026-12345");
        Assert.Equal((0, "draft"), (overview.Findings.Reported, overview.State));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await team.Admin.GetAsync(U($"/api/v1/releases/{team.Release}/assessments/not-an-id"))).StatusCode);
    }

    [Fact]
    public async Task A_new_sbom_revision_sends_approved_assessments_back_to_review_and_blocks_old_drafts()
    {
        var team = await TeamAsync();
        await SbomAsync(team.Admin, team.Release, "lab-app-b101");
        var approved = await Read(await ReviseAsync(team.Security, team.Release, Ghsa, "0", "affected", "Newtonsoft.Json 12.0.3 is shipped and the parser is used."));
        await Read(await ApproveAsync(team.Security, approved.Id, 1));
        var draft = await Read(await ReviseAsync(team.Security, team.Release, "CVE-2025-0001", "0", "affected", "The component is in this release's SBOM."));

        await SbomAsync(team.Admin, team.Release, "lab-app-b102");

        var flagged = await OverviewAsync(team.Security, team.Release);
        Assert.Equal(("review_required", "unknown", "sbom_changed"), (flagged.State, flagged.EffectiveOutcome, flagged.Current!.ReviewReason));
        Assert.Equal("affected", flagged.Current.Outcome); // the decision stays visible as history
        var stale = await ApproveAsync(team.Security, draft.Id, 1);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Contains("SBOM", await stale.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var revised = await Read(await ReviseAsync(team.Security, team.Release, Ghsa, "1", "affected", "Still shipped in the new SBOM revision."));
        await Read(await ApproveAsync(team.Security, revised.Id, 2));
        Assert.Equal(("approved", "affected"), ((await OverviewAsync(team.Security, team.Release)).State, (await OverviewAsync(team.Security, team.Release)).EffectiveOutcome));
    }

    [Fact]
    public async Task A_finding_dropped_by_a_newer_scan_never_makes_anything_fixed()
    {
        var team = await TeamAsync();
        await FindingsAsync(team.Admin, team.Release, "scan-1", "2026-12-01T08:00:00Z");
        var affected = await Read(await ReviseAsync(team.Security, team.Release, Ghsa, "0", "affected", "Shipped and reachable from the import endpoint."));
        await Read(await ApproveAsync(team.Security, affected.Id, 1));

        await FindingsAsync(team.Admin, team.Release, "scan-2", "2026-12-01T09:00:00Z", withGhsa: false);

        var overview = await OverviewAsync(team.Security, team.Release);
        Assert.Equal(("review_required", "unknown", "finding_not_reported"), (overview.State, overview.EffectiveOutcome, overview.Current!.ReviewReason));
        Assert.Equal((0, 1), (overview.Findings.Reported, overview.Findings.NotReported));
        Assert.NotEqual("fixed", overview.EffectiveOutcome);
    }

    [Fact]
    public async Task Another_tenant_cannot_see_or_decide()
    {
        var team = await TeamAsync();
        var draft = await Read(await ReviseAsync(team.Security, team.Release, Ghsa, "0", "affected", "Shipped and reachable from the import endpoint."));
        var other = await TeamAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await other.Security.GetAsync(U($"/api/v1/releases/{team.Release}/assessments"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Security.GetAsync(U($"/api/v1/releases/{team.Release}/assessments/{Ghsa}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ReviseAsync(other.Security, team.Release, Ghsa, "1", "fixed", "Trying to overwrite someone else.", "x")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ApproveAsync(other.Security, draft.Id, 1)).StatusCode);
    }

    [Theory]
    [InlineData("UPDATE aftory.assessments SET outcome = 'fixed'")]
    [InlineData("UPDATE aftory.assessments SET reason = 'rewritten afterwards'")]
    [InlineData("DELETE FROM aftory.assessments")]
    public async Task Decisions_cannot_be_rewritten_even_with_direct_sql(string sql)
    {
        var team = await TeamAsync();
        await Read(await ReviseAsync(team.Security, team.Release, Ghsa, "0", "affected", "Shipped and reachable from the import endpoint."));
        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();

        await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(sql));
    }

    private static async Task<KnownList> KnownAsync(HttpClient client, string query = "") =>
        (await client.GetFromJsonAsync<KnownList>(U($"/api/v1/vulnerabilities{query}")))!;

    [Fact]
    public async Task The_list_of_vulnerabilities_counts_releases_and_only_an_approved_definite_assessment_decides_one()
    {
        var team = await TeamAsync();
        Assert.Equal((0, 0), ((await KnownAsync(team.Operator)).All, (await KnownAsync(team.Operator)).ToAssess));
        await FindingsAsync(team.Admin, team.Release, "sca-1", "2026-12-01T10:04:00Z");
        await SbomAsync(team.Admin, team.Release, "lab-app-b101");
        var products = (await team.Admin.GetFromJsonAsync<ListOf<Named>>(U("/api/v1/products")))!.Items;
        var second = (await (await team.Admin.PostAsync(U($"/api/v1/products/{products[0].Id}/releases"),
            new StringContent(Fixture("releases", "lab-app-b102.json"), Encoding.UTF8, "application/json"))).Content.ReadFromJsonAsync<Release>())!.Id;

        async Task<Known> Row() => (await KnownAsync(team.Operator, $"?q={Ghsa.ToLowerInvariant()}")).Items.Single();
        static (int, int, int, int, int) Counts(Known k) => (k.Releases, k.ToAssess, k.Affected, k.Fixed, k.NotAffected);

        var reported = await Row();
        Assert.Equal((1, 1, 0, 0, 0), Counts(reported));
        Assert.Equal(("Lab App", true, true), (reported.Products.Single().Name, reported.Severity is not null, reported.LastReportedAt is not null));

        // A draft decides nothing; its approval does. The fixed release was never reported and still counts once it is assessed.
        var affected = await Read(await ReviseAsync(team.Security, team.Release, Ghsa, "0", "affected", "Shipped and reachable from the import endpoint."));
        Assert.Equal((1, 1, 0, 0, 0), Counts(await Row()));
        await Read(await ApproveAsync(team.Security, affected.Id, 1));
        var fix = await Read(await ReviseAsync(team.Security, second, Ghsa, "0", "fixed", "13.0.3 replaces the vulnerable version.", "sbom:lab-app-b102"));
        await Read(await ApproveAsync(team.Security, fix.Id, 1));
        Assert.Equal((2, 0, 1, 1, 0), Counts(await Row()));
        Assert.DoesNotContain((await KnownAsync(team.Operator, "?filter=to_assess")).Items, k => k.VulnerabilityId == Ghsa);
        Assert.Contains((await KnownAsync(team.Operator, "?filter=affected")).Items, k => k.VulnerabilityId == Ghsa);

        // A new SBOM sends the assessment of the first release back to review, so it is undecided again.
        await SbomAsync(team.Admin, team.Release, "lab-app-b102");
        Assert.Equal((2, 1, 0, 1, 0), Counts(await Row()));

        // Another organisation sees nothing of this, and a foreign product id shows nothing either.
        var other = await TeamAsync();
        Assert.Equal(0, (await KnownAsync(other.Admin)).All);
        Assert.Equal(0, (await KnownAsync(other.Admin, $"?productId={products[0].Id}")).All);
        foreach (var bad in new[] { "?filter=open", "?cursor=nope", $"?q={new string('a', 101)}" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await team.Operator.GetAsync(U($"/api/v1/vulnerabilities{bad}"))).StatusCode);
        }
    }

    [Fact]
    public async Task Identifiers_a_source_links_are_shown_with_the_decision_under_the_other_one_and_stay_apart()
    {
        const string Cve = "CVE-2024-21907", Umbrella = "GHSA-aaaa-bbbb-cccc", First = "CVE-2026-700001", Second = "CVE-2026-700002";
        var team = await TeamAsync();
        await FindingsAsync(team.Admin, team.Release, "sca-1", "2026-12-01T10:04:00Z");

        // A second scanner names the same vulnerability by its CVE; an umbrella advisory covers two different CVEs.
        static JsonObject Entry(string id, params string[] aliases) => new()
        {
            ["vulnerabilityId"] = id,
            ["component"] = new JsonObject { ["purl"] = "pkg:nuget/Newtonsoft.Json@12.0.3", ["name"] = "Newtonsoft.Json", ["version"] = "12.0.3" },
            ["severity"] = "high",
            ["aliases"] = new JsonArray([.. aliases.Select(a => (JsonNode)a)]),
        };
        var doc = JsonNode.Parse(Fixture("findings", "findings-import-b101.json"))!.AsObject();
        doc["importId"] = "other-1";
        doc["scanner"] = new JsonObject { ["name"] = "Other scanner", ["version"] = "1.0" };
        doc["findings"] = new JsonArray(Entry(Cve, Ghsa, "CVE-2026-799999"), Entry(Umbrella, First, Second), Entry(First), Entry(Second));
        Assert.Equal(HttpStatusCode.Accepted, (await team.Admin.PostAsync(U($"/api/v1/releases/{team.Release}/finding-imports"),
            new StringContent(doc.ToJsonString(), Encoding.UTF8, "application/json"))).StatusCode);
        await DrainAsync();

        async Task<Dictionary<string, Known>> List() => (await KnownAsync(team.Operator)).Items.ToDictionary(k => k.VulnerabilityId);
        var list = await List();
        Assert.Equal([new Linked(Ghsa, 0)], list[Cve].Linked); // an alias nothing here is recorded under is no link
        Assert.Equal([new Linked(Cve, 0)], list[Ghsa].Linked);
        Assert.Equal([new Linked(First, 0), new Linked(Second, 0)], list[Umbrella].Linked);
        Assert.Equal([new Linked(Umbrella, 0)], list[First].Linked); // two aliases of one advisory are not the same vulnerability

        // A draft is no decision. Once approved it shows under the other identifier and still decides nothing there.
        var draft = await Read(await ReviseAsync(team.Security, team.Release, Ghsa, "0", "affected", "Shipped and reachable from the import endpoint."));
        Assert.Equal(0, (await List())[Cve].Linked.Single().AssessedReleases);
        await Read(await ApproveAsync(team.Security, draft.Id, 1));
        list = await List();
        Assert.Equal((1, 1, 0), (list[Cve].Linked.Single().AssessedReleases, list[Cve].ToAssess, list[Cve].Affected));
        Assert.Equal((0, 1), (list[Ghsa].ToAssess, list[Ghsa].Affected));
        Assert.Equal([new Linked(Ghsa, 1)],
            (await team.Operator.GetFromJsonAsync<Exposures>(U($"/api/v1/exposures?vulnerabilityId={Cve}")))!.Linked);

        var overview = (await team.Operator.GetFromJsonAsync<ListOf<Overview>>(U($"/api/v1/releases/{team.Release}/assessments")))!.Items;
        var row = overview.Single(o => o.VulnerabilityId == Cve);
        Assert.Equal(("unknown", Ghsa, "affected"), (row.EffectiveOutcome, row.Linked.Single().VulnerabilityId, row.Linked.Single().Approved!.Outcome));
        Assert.Null(overview.Single(o => o.VulnerabilityId == Ghsa).Linked.Single().Approved);

        // Another organisation that knows only the CVE learns neither the link nor the decision.
        var other = await TeamAsync();
        doc["importId"] = "other-2";
        doc["findings"] = new JsonArray(Entry(Cve));
        await other.Admin.PostAsync(U($"/api/v1/releases/{other.Release}/finding-imports"), new StringContent(doc.ToJsonString(), Encoding.UTF8, "application/json"));
        await DrainAsync();
        Assert.Empty((await KnownAsync(other.Admin)).Items.Single().Linked);
    }
}
