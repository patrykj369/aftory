// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>Action catalogue, constraints and gap coverage of a campaign (FR-051, T-PL-02 catalogue part, PSCP-031).</summary>
public class ActionCatalogTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string Ghsa = "GHSA-5crp-9r3c-p9vr";

    private sealed record Created(Guid Id);
    private sealed record AssessmentDto(Guid Id, int Revision);
    private sealed record ActionDto(Guid Id, string Name, string Type, string OwnerRef, string[] Resolutions, string CostMode, int ExpectedMinutes,
        int? WaitHours, bool RequiresCustomerContact, bool OfflineReport, Guid? ProductId, bool Active, int Revision);
    private sealed record ActionList(ActionDto[] Items);
    private sealed record RevisionDto(int Revision, JsonObject Changes, int ExpectedMinutes);
    private sealed record RevisionList(RevisionDto[] Items);
    private sealed record ConstraintDto(Guid Id, string Kind, Guid? CustomerId, bool InForce, string? RemovalReason);
    private sealed record ConstraintList(ConstraintDto[] Items);
    private sealed record CampaignRef(Guid Id);
    private sealed record CampaignDetail(CampaignRef Campaign);
    private sealed record ActionRef(Guid Id, string Name, int Revision);
    private sealed record Gap(Guid Id, Guid InstallationId, string InstallationExternalId, string Reason, string Resolution, string[] CoveredBy);
    private sealed record Candidate(string Id, ActionRef Action, Guid? InstallationId, string? InstallationExternalId, int Minutes, Guid[] GapIds);
    private sealed record Exclusion(ActionRef Action, Guid? InstallationId, string? InstallationExternalId, string Reason, Guid[] GapIds);
    private sealed record Totals(int Gaps, int Coverable, int Uncovered);
    private sealed record Coverage(Totals Totals, Gap[] Gaps, Candidate[] Candidates, Exclusion[] Exclusions, Guid[] UncoveredGapIds);

    private sealed record Lab(HttpClient Admin, HttpClient Viewer, Guid Product, Guid North, Guid South, Guid InstallationNorth, Guid InstallationSouth);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static async Task<T> Expect<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == status, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task<Lab> LabAsync()
    {
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        var client = await factory.SessionAsync(admin);
        var viewer = await factory.UserAsync("viewer");
        await factory.AddMemberAsync(tenant, viewer, Role.Viewer);
        var product = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App" }),
            HttpStatusCode.Created);
        var release = await Expect<Created>(await client.PostAsync(U($"/api/v1/products/{product.Id}/releases"),
            new StringContent(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "releases", "lab-app-b101.json")), Encoding.UTF8,
                "application/json")), HttpStatusCode.Created);
        var north = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "north", name = "Hospital North" }),
            HttpStatusCode.Created);
        var south = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "south", name = "Hospital South" }),
            HttpStatusCode.Created);
        var installations = new List<Guid>();
        foreach (var (externalId, customer) in new[] { ("north-prod", north.Id), ("south-prod", south.Id) })
        {
            var installation = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/installations"),
                new { externalId, customerId = customer, productId = product.Id, environment = "production" }), HttpStatusCode.Created);
            await Expect<Created>(await client.PostAsJsonAsync(U($"/api/v1/installations/{installation.Id}/nodes"), new { externalId = "n1", nodeType = "server" }),
                HttpStatusCode.Created);
            installations.Add(installation.Id);
        }

        // The vulnerability becomes known with an assessment (approved by the admin, who is also allowed to).
        var put = new HttpRequestMessage(HttpMethod.Put, U($"/api/v1/releases/{release.Id}/assessments/{Ghsa}"))
        {
            Content = JsonContent.Create(new { outcome = "affected", reason = "The vulnerable library is loaded.", evidenceRefs = new[] { "SEC-1" } }),
        };
        put.Headers.IfMatch.Add(new System.Net.Http.Headers.EntityTagHeaderValue("\"0\""));
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(put)).StatusCode);
        return new Lab(client, await factory.SessionAsync(viewer), product.Id, north.Id, south.Id, installations[0], installations[1]);
    }

    private static async Task<ActionDto> CreateActionAsync(Lab lab, object body) =>
        await Expect<ActionDto>(await lab.Admin.PostAsJsonAsync(U("/api/v1/actions"), body), HttpStatusCode.Created);

    [Fact]
    public async Task Actions_are_validated_and_every_cost_change_is_a_kept_revision()
    {
        var lab = await LabAsync();
        var body = new { name = "Monitoring export", type = "monitoring_read", ownerRef = "ops", costMode = "once", expectedMinutes = 30 };

        Assert.Equal(HttpStatusCode.Forbidden, (await lab.Viewer.PostAsJsonAsync(U("/api/v1/actions"), body)).StatusCode);
        foreach (var invalid in new object[]
        {
            new { name = "Negative", type = "monitoring_read", ownerRef = "ops", expectedMinutes = -5 },
            new { name = "Unknown", type = "monitoring_read", ownerRef = "ops", expectedMinutes = 5, resolutions = new[] { "fix_it" } },
            new { name = "No owner", type = "monitoring_read", expectedMinutes = 5 },
            new { name = "No type", ownerRef = "ops", expectedMinutes = 5 },
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.PostAsJsonAsync(U("/api/v1/actions"), invalid)).StatusCode);
        }

        var report = await CreateActionAsync(lab, new
        {
            name = "Customer report",
            type = "customer_report",
            ownerRef = "account-team",
            expectedMinutes = 60,
            productId = lab.Product
        });
        // The type suggests what it resolves and that it means contacting the customer.
        Assert.Equal(new[] { "confirm_topology", "measure_runtime" }, report.Resolutions);
        Assert.Equal((true, true, "per_installation", 1), (report.RequiresCustomerContact, report.OfflineReport, report.CostMode, report.Revision));
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Admin.PostAsJsonAsync(U("/api/v1/actions"),
            new { name = "Customer report", type = "customer_report", ownerRef = "x", expectedMinutes = 1 })).StatusCode);

        var updated = await Expect<ActionDto>(await lab.Admin.PatchAsJsonAsync(U($"/api/v1/actions/{report.Id}"),
            new { revision = 1, expectedMinutes = 45, clear = new[] { "productId" } }));
        Assert.Equal((45, (Guid?)null, 2), (updated.ExpectedMinutes, updated.ProductId, updated.Revision));
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Admin.PatchAsJsonAsync(U($"/api/v1/actions/{report.Id}"),
            new { revision = 1, expectedMinutes = 50 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.PatchAsJsonAsync(U($"/api/v1/actions/{report.Id}"),
            new { revision = 2, expectedMinutes = -1 })).StatusCode);
        // Saving the same values changes nothing and makes no revision.
        Assert.Equal(2, (await Expect<ActionDto>(await lab.Admin.PatchAsJsonAsync(U($"/api/v1/actions/{report.Id}"),
            new { revision = 2, expectedMinutes = 45 }))).Revision);

        var revisions = await Expect<RevisionList>(await lab.Viewer.GetAsync(U($"/api/v1/actions/{report.Id}/revisions")));
        Assert.Equal(new[] { (2, 45), (1, 60) }, revisions.Items.Select(r => (r.Revision, r.ExpectedMinutes)));
        Assert.Equal("[60,45]", revisions.Items[0].Changes["expectedMinutes"]!.ToJsonString());
        Assert.Single((await Expect<ActionList>(await lab.Viewer.GetAsync(U("/api/v1/actions")))).Items);

        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        foreach (var sql in new[]
        {
            "UPDATE aftory.catalog_action_revisions SET expected_minutes = 1",
            "DELETE FROM aftory.catalog_action_revisions",
            "TRUNCATE aftory.catalog_action_revisions",
        })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        }
    }

    [Fact]
    public async Task T_PL_02_coverage_shows_what_each_action_covers_and_why_a_contact_ban_excludes_one()
    {
        var lab = await LabAsync();
        var campaign = (await Expect<CampaignDetail>(await lab.Admin.PostAsJsonAsync(U("/api/v1/campaigns"),
            new { productId = lab.Product, vulnerabilityId = Ghsa, ownerRef = "security-lead" }), HttpStatusCode.Created)).Campaign.Id;
        var monitoring = await CreateActionAsync(lab, new
        {
            name = "Monitoring export",
            type = "monitoring_read",
            ownerRef = "ops",
            costMode = "once",
            expectedMinutes = 30
        });
        var report = await CreateActionAsync(lab, new { name = "Customer report", type = "customer_report", ownerRef = "account-team", expectedMinutes = 60 });
        var ban = await Expect<ConstraintDto>(await lab.Admin.PostAsJsonAsync(U("/api/v1/planning-constraints"),
            new { kind = "no_customer_contact", customerId = lab.South, reason = "Contact only through the service desk contract." }), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.PostAsJsonAsync(U("/api/v1/planning-constraints"),
            new { kind = "action_unavailable", customerId = lab.South, reason = "x" })).StatusCode);

        var coverage = await Expect<Coverage>(await lab.Viewer.GetAsync(U($"/api/v1/campaigns/{campaign}/coverage")));

        // Each installation lacks a runtime observation on its node and a confirmed topology.
        Assert.Equal(new Totals(4, 3, 1), coverage.Totals);
        var bulk = Assert.Single(coverage.Candidates, c => c.Action.Id == monitoring.Id);
        Assert.Equal((null, 30, 2), (bulk.InstallationId, bulk.Minutes, bulk.GapIds.Length));
        var north = Assert.Single(coverage.Candidates, c => c.Action.Id == report.Id);
        Assert.Equal(("north-prod", 60, 2), (north.InstallationExternalId, north.Minutes, north.GapIds.Length));
        var excluded = Assert.Single(coverage.Exclusions);
        Assert.Equal(("south-prod", "customer_contact_forbidden", 2), (excluded.InstallationExternalId, excluded.Reason, excluded.GapIds.Length));
        var uncovered = coverage.Gaps.Single(g => g.Id == Assert.Single(coverage.UncoveredGapIds));
        Assert.Equal(("south-prod", "topology_unconfirmed", "confirm_topology"), (uncovered.InstallationExternalId, uncovered.Reason, uncovered.Resolution));
        Assert.Equal(2, coverage.Gaps.Single(g => g.InstallationExternalId == "north-prod" && g.Resolution == "measure_runtime").CoveredBy.Length);

        // Removing the ban keeps it as history and makes the report usable for the south customer too.
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.PostAsJsonAsync(U($"/api/v1/planning-constraints/{ban.Id}/remove"), new { })).StatusCode);
        var removed = await Expect<ConstraintDto>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/planning-constraints/{ban.Id}/remove"),
            new { reason = "New contract allows direct contact." }));
        Assert.False(removed.InForce);
        Assert.Empty((await Expect<ConstraintList>(await lab.Viewer.GetAsync(U("/api/v1/planning-constraints")))).Items);
        Assert.Single((await Expect<ConstraintList>(await lab.Viewer.GetAsync(U("/api/v1/planning-constraints?includeRemoved=true")))).Items);
        var after = await Expect<Coverage>(await lab.Viewer.GetAsync(U($"/api/v1/campaigns/{campaign}/coverage")));
        Assert.Equal(new Totals(4, 4, 0), after.Totals);
        Assert.Empty(after.Exclusions);

        // An inactive action stays in the catalogue and is shown as excluded, never silently dropped.
        await Expect<ActionDto>(await lab.Admin.PatchAsJsonAsync(U($"/api/v1/actions/{monitoring.Id}"), new { revision = 1, active = false }));
        var inactive = await Expect<Coverage>(await lab.Viewer.GetAsync(U($"/api/v1/campaigns/{campaign}/coverage")));
        Assert.Equal(("action_inactive", 2), inactive.Exclusions.Where(e => e.Action.Id == monitoring.Id).Select(e => (e.Reason, e.GapIds.Length)).Single());
    }
}
