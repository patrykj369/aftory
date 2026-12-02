// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Campaigns;
using Aftory.Infrastructure.Platform;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>Campaigns: scope with revisions, new installations, target release and tasks (FR-060, FR-061, T-CAM-02, PSCP-030).</summary>
public class CampaignTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string Ghsa = "GHSA-5crp-9r3c-p9vr";

    private sealed record Created(Guid Id);
    private sealed record AssessmentDto(Guid Id, int Revision);
    private sealed record CampaignDto(Guid Id, Guid ProductId, string ProductName, string VulnerabilityId, string Title, string OwnerRef,
        Guid? TargetReleaseId, DateTimeOffset? DueAt, string Status, int ScopeRevision);
    private sealed record NamedRef(Guid Id, string Name);
    private sealed record ExposureRow(Guid InstallationId, string InstallationExternalId, NamedRef Customer, NamedRef Product, string State, string Reason);
    private sealed record ScopeRow(ExposureRow Exposure, string InclusionReason, int IncludedInRevision);
    private sealed record Excluded(Guid InstallationId, string InstallationExternalId, string? Reason);
    private sealed record ReleaseRef(Guid Id, string ExternalId, string VersionLabel);
    private sealed record TaskDto(Guid Id, Guid? InstallationId, string Type, string Title, string Status, string? Result, DateTimeOffset? CompletedAt);
    private sealed record ClosureUnit(Guid InstallationId, string InstallationExternalId, string State, Guid? ExceptionId, string Verdict);
    private sealed record Closure(string? Result, bool ReviewRequired, int Verified, int Excepted, ClosureUnit[] Blocking, Guid[] NewInstallationIds);
    private sealed record ExceptionDto(Guid Id, Guid InstallationId, string Reason, DateTimeOffset ExpiresAt, bool InForce, DateTimeOffset? RevokedAt);
    private sealed record Detail(CampaignDto Campaign, ReleaseRef? TargetRelease, Dictionary<string, int> Totals, ScopeRow[] Installations,
        Excluded[] Excluded, ExposureRow[] NewInstallations, TaskDto[] Tasks, string Algorithm, int PolicyRevision, Closure Closure, ExceptionDto[] Exceptions);
    private sealed record Communication(Guid Id, Guid InstallationId, string Channel, string? RecipientRef, DateTimeOffset OccurredAt, string Outcome);
    private sealed record CommunicationList(Communication[] Items);
    private sealed record StatusEvent(string Status, string PreviousStatus, string Reason, string[] Causes, Guid? ActorId, ClosureUnit[] Units);
    private sealed record StatusHistory(StatusEvent[] Items);
    private sealed record Blocked(ClosureUnit[] Blocking, Guid[] NewInstallationIds);
    private sealed record Summary(CampaignDto Campaign, int Included, int Excluded, int OpenTasks);
    private sealed record CampaignList(Summary[] Items);
    private sealed record ScopeEvent(int Revision, string Action, Guid[] InstallationIds, string? Reason);
    private sealed record History(ScopeEvent[] Items);

    private sealed record Lab(Guid Tenant, HttpClient Admin, HttpClient Security, HttpClient Viewer, Guid Product, Guid Customer,
        Dictionary<string, Guid> Releases, Guid[] Installations);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static string Fixture(string dir, string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", dir, name));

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
        var sm = await factory.UserAsync("security");
        await factory.AddMemberAsync(tenant, sm, Role.SecurityManager);
        var viewer = await factory.UserAsync("viewer");
        await factory.AddMemberAsync(tenant, viewer, Role.Viewer);
        var product = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App" }),
            HttpStatusCode.Created);
        var releases = new Dictionary<string, Guid>();
        foreach (var r in new[] { "lab-app-b101", "lab-app-b102" })
        {
            releases[r] = (await Expect<Created>(await client.PostAsync(U($"/api/v1/products/{product.Id}/releases"),
                new StringContent(Fixture("releases", $"{r}.json"), Encoding.UTF8, "application/json")), HttpStatusCode.Created)).Id;
        }

        var customer = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "cust-a", name = "Customer A" }),
            HttpStatusCode.Created);
        var lab = new Lab(tenant, client, await factory.SessionAsync(sm), await factory.SessionAsync(viewer), product.Id, customer.Id, releases, []);
        var installations = new[] { await InstallationAsync(lab, "lab-a-prod"), await InstallationAsync(lab, "lab-a-test") };
        lab = lab with { Installations = installations };
        // The vulnerability becomes known to the tenant with its first assessment; b101 stays affected.
        await AssessAsync(lab, "lab-app-b101", "affected");
        return lab;
    }

    private static async Task<Guid> InstallationAsync(Lab lab, string externalId) =>
        (await Expect<Created>(await lab.Admin.PostAsJsonAsync(U("/api/v1/installations"),
            new { externalId, customerId = lab.Customer, productId = lab.Product, environment = "production" }), HttpStatusCode.Created)).Id;

    private static async Task AssessAsync(Lab lab, string release, string outcome)
    {
        var put = new HttpRequestMessage(HttpMethod.Put, U($"/api/v1/releases/{lab.Releases[release]}/assessments/{Ghsa}"))
        {
            Content = JsonContent.Create(new { outcome, reason = $"Lab assessment of {release}: {outcome}.", evidenceRefs = new[] { "SEC-1" } }),
        };
        put.Headers.IfMatch.Add(new EntityTagHeaderValue("\"0\""));
        var draft = await Expect<AssessmentDto>(await lab.Security.SendAsync(put));
        var approve = new HttpRequestMessage(HttpMethod.Post, U($"/api/v1/assessments/{draft.Id}/approve"));
        approve.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{draft.Revision}\""));
        await Expect<AssessmentDto>(await lab.Security.SendAsync(approve));
    }

    private static Task<HttpResponseMessage> CreateAsync(HttpClient client, Lab lab, object? extra = null)
    {
        var body = new JsonObject { ["productId"] = lab.Product, ["vulnerabilityId"] = Ghsa, ["ownerRef"] = "security-lead" };
        if (extra is not null)
        {
            foreach (var (key, value) in JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(extra))!.AsObject())
            {
                body[key] = value?.DeepClone();
            }
        }

        return client.PostAsJsonAsync(U("/api/v1/campaigns"), body);
    }

    private static async Task<Detail> GetAsync(HttpClient client, Guid campaign) =>
        await Expect<Detail>(await client.GetAsync(U($"/api/v1/campaigns/{campaign}")));

    [Fact]
    public async Task A_campaign_takes_every_installation_of_the_product_and_shows_each_live_state()
    {
        var lab = await LabAsync();

        var detail = await Expect<Detail>(await CreateAsync(lab.Admin, lab), HttpStatusCode.Created);

        Assert.Equal(("open", 1, Ghsa, "Lab App"), (detail.Campaign.Status, detail.Campaign.ScopeRevision, detail.Campaign.VulnerabilityId,
            detail.Campaign.ProductName));
        Assert.Equal($"{Ghsa} in Lab App", detail.Campaign.Title);
        Assert.Equal(lab.Installations.Order(), detail.Installations.Select(i => i.Exposure.InstallationId).Order());
        Assert.All(detail.Installations, i => Assert.Equal(("initial_scope", 1), (i.InclusionReason, i.IncludedInRevision)));
        // No nodes and no topology: the evidence engine says partial, never fixed, and the totals add up to the scope.
        Assert.All(detail.Installations, i => Assert.Equal("partial", i.Exposure.State));
        Assert.Equal(2, detail.Totals.Values.Sum());
        Assert.Empty(detail.NewInstallations);
        Assert.Equal("installation-aggregation-v1", detail.Algorithm);

        var list = await Expect<CampaignList>(await lab.Viewer.GetAsync(U("/api/v1/campaigns")));
        Assert.Equal((detail.Campaign.Id, 2, 0, 0), (list.Items.Single().Campaign.Id, list.Items.Single().Included, list.Items.Single().Excluded,
            list.Items.Single().OpenTasks));
    }

    [Fact]
    public async Task One_running_campaign_per_product_and_vulnerability_and_only_writers_create_one()
    {
        var lab = await LabAsync();

        Assert.Equal(HttpStatusCode.Forbidden, (await CreateAsync(lab.Viewer, lab)).StatusCode);
        await Expect<Detail>(await CreateAsync(lab.Admin, lab), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.Conflict, (await CreateAsync(lab.Security, lab)).StatusCode);
    }

    [Fact]
    public async Task Inputs_are_checked_against_the_organisation()
    {
        var lab = await LabAsync();
        var other = await LabAsync();

        var unknown = await lab.Admin.PostAsJsonAsync(U("/api/v1/campaigns"),
            new { productId = lab.Product, vulnerabilityId = "CVE-2099-0001", ownerRef = "security-lead" });
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Contains("vulnerabilityId", await unknown.Content.ReadAsStringAsync());

        // Another tenant's product and installation are not addressable (FR-001).
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.PostAsJsonAsync(U("/api/v1/campaigns"),
            new { productId = other.Product, vulnerabilityId = Ghsa, ownerRef = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await CreateAsync(lab.Admin, lab, new { installationIds = new[] { other.Installations[0] } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.PostAsJsonAsync(U("/api/v1/campaigns"),
            new { productId = lab.Product, vulnerabilityId = Ghsa })).StatusCode);

        var created = await Expect<Detail>(await CreateAsync(lab.Admin, lab), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.GetAsync(U($"/api/v1/campaigns/{created.Campaign.Id}"))).StatusCode);
    }

    [Fact]
    public async Task The_target_release_needs_an_approved_fixed_assessment()
    {
        var lab = await LabAsync();

        var affected = await CreateAsync(lab.Admin, lab, new { targetReleaseId = lab.Releases["lab-app-b101"] });
        Assert.Equal(HttpStatusCode.BadRequest, affected.StatusCode);
        Assert.Contains("targetReleaseId", await affected.Content.ReadAsStringAsync());

        var detail = await Expect<Detail>(await CreateAsync(lab.Admin, lab), HttpStatusCode.Created);
        Assert.Null(detail.TargetRelease);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.PatchAsJsonAsync(U($"/api/v1/campaigns/{detail.Campaign.Id}"),
            new { targetReleaseId = lab.Releases["lab-app-b102"].ToString() })).StatusCode);

        await AssessAsync(lab, "lab-app-b102", "fixed");
        var updated = await Expect<Detail>(await lab.Admin.PatchAsJsonAsync(U($"/api/v1/campaigns/{detail.Campaign.Id}"),
            new { targetReleaseId = lab.Releases["lab-app-b102"].ToString(), dueAt = "2027-01-31T00:00:00Z" }));
        Assert.Equal("lab-app-b102", updated.TargetRelease!.ExternalId);
        Assert.Equal(new DateTimeOffset(2027, 1, 31, 0, 0, 0, TimeSpan.Zero), updated.Campaign.DueAt);

        var cleared = await Expect<Detail>(await lab.Admin.PatchAsJsonAsync(U($"/api/v1/campaigns/{detail.Campaign.Id}"),
            new { targetReleaseId = "", dueAt = "" }));
        Assert.Null(cleared.TargetRelease);
        Assert.Null(cleared.Campaign.DueAt);
    }

    [Fact]
    public async Task T_CAM_02_a_new_installation_is_signalled_until_someone_includes_or_excludes_it()
    {
        var lab = await LabAsync();
        var detail = await Expect<Detail>(await CreateAsync(lab.Admin, lab, new { installationIds = new[] { lab.Installations[0] } }), HttpStatusCode.Created);
        var campaign = detail.Campaign.Id;
        // The installation left out at creation and one registered later both show up as new, with their live state.
        var late = await InstallationAsync(lab, "lab-a-late");
        detail = await GetAsync(lab.Viewer, campaign);
        Assert.Equal(new[] { lab.Installations[1], late }.Order(), detail.NewInstallations.Select(n => n.InstallationId).Order());
        Assert.All(detail.NewInstallations, n => Assert.Equal("partial", n.State));
        Assert.Equal(1, detail.Totals.Values.Sum());

        var included = await Expect<Detail>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/scope/include"),
            new { scopeRevision = 1, installationIds = new[] { late } }));
        Assert.Equal(2, included.Campaign.ScopeRevision);
        Assert.Equal(("added_by_user", 2), included.Installations.Where(i => i.Exposure.InstallationId == late)
            .Select(i => (i.InclusionReason, i.IncludedInRevision)).Single());

        // A stale revision is refused; an exclusion needs a reason and stays listed.
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Admin.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/scope/exclude"),
            new { scopeRevision = 1, installationIds = new[] { lab.Installations[1] }, reason = "Test system" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/scope/exclude"),
            new { scopeRevision = 2, installationIds = new[] { lab.Installations[1] } })).StatusCode);
        var excluded = await Expect<Detail>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/scope/exclude"),
            new { scopeRevision = 2, installationIds = new[] { lab.Installations[1] }, reason = "Test system, rebuilt from the fixed image" }));
        Assert.Empty(excluded.NewInstallations);
        Assert.Equal(("lab-a-test", "Test system, rebuilt from the fixed image"), (excluded.Excluded.Single().InstallationExternalId,
            excluded.Excluded.Single().Reason));
        Assert.Equal(2, excluded.Installations.Length);

        // Excluding it again changes nothing, and the history keeps every revision.
        var again = await Expect<Detail>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/scope/exclude"),
            new { scopeRevision = 3, installationIds = new[] { lab.Installations[1] }, reason = "again" }));
        Assert.Equal(3, again.Campaign.ScopeRevision);
        var history = await Expect<History>(await lab.Viewer.GetAsync(U($"/api/v1/campaigns/{campaign}/scope-history")));
        Assert.Equal(new[] { (3, "excluded"), (2, "included"), (1, "created") }, history.Items.Select(e => (e.Revision, e.Action)));
        Assert.Equal(new[] { lab.Installations[0] }, history.Items[^1].InstallationIds);

        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        foreach (var sql in new[]
        {
            "UPDATE aftory.campaign_scope_events SET reason = 'rewritten'",
            "DELETE FROM aftory.campaign_scope_events",
            "TRUNCATE aftory.campaign_scope_events",
        })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        }
    }

    [Fact]
    public async Task Tasks_track_coordination_and_a_finished_task_does_not_change()
    {
        var lab = await LabAsync();
        var detail = await Expect<Detail>(await CreateAsync(lab.Admin, lab, new { installationIds = new[] { lab.Installations[0] } }), HttpStatusCode.Created);
        var campaign = detail.Campaign.Id;

        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/tasks"),
            new { type = "update", title = "Update", installationId = lab.Installations[1] })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/tasks"),
            new { type = "repair", title = "Update" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lab.Viewer.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/tasks"),
            new { type = "contact", title = "Call the customer" })).StatusCode);

        var task = await Expect<TaskDto>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/tasks"),
            new { type = "update", title = "Install b102", installationId = lab.Installations[0], ownerRef = "field-team" }), HttpStatusCode.Created);
        Assert.Equal(("open", "update"), (task.Status, task.Type));

        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.PatchAsJsonAsync(U($"/api/v1/campaign-tasks/{task.Id}"), new { status = "done" })).StatusCode);
        var done = await Expect<TaskDto>(await lab.Admin.PatchAsJsonAsync(U($"/api/v1/campaign-tasks/{task.Id}"),
            new { status = "done", result = "Installed during the maintenance window." }));
        Assert.Equal("done", done.Status);
        Assert.NotNull(done.CompletedAt);
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Admin.PatchAsJsonAsync(U($"/api/v1/campaign-tasks/{task.Id}"),
            new { status = "open" })).StatusCode);

        // A finished task is never evidence: the installation's state is still the evidence engine's.
        var after = await GetAsync(lab.Viewer, campaign);
        Assert.Equal("partial", after.Installations.Single().Exposure.State);
        Assert.Equal("done", after.Tasks.Single().Status);
    }

    private static string In(TimeSpan delta) => (DateTimeOffset.UtcNow + delta).ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public async Task T_CAM_01_verified_closure_is_refused_while_units_are_partial_and_exceptions_close_apart_until_one_is_revoked()
    {
        var lab = await LabAsync();
        var campaign = (await Expect<Detail>(await CreateAsync(lab.Admin, lab), HttpStatusCode.Created)).Campaign.Id;
        var (prod, test) = (lab.Installations[0], lab.Installations[1]);

        // Both installations are partial (no nodes, no topology): no closure of any kind, and the response names them.
        var detail = await GetAsync(lab.Viewer, campaign);
        Assert.Equal((null, false, 0, 2), (detail.Closure.Result, detail.Closure.ReviewRequired, detail.Closure.Verified, detail.Closure.Blocking.Length));
        Assert.Equal(HttpStatusCode.Forbidden, (await lab.Viewer.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/close"), new { reason = "Done" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Security.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/close"), new { })).StatusCode);
        var refused = await lab.Security.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/close"), new { reason = "Everything updated" });
        Assert.Equal((HttpStatusCode)422, refused.StatusCode);
        var blocked = (await refused.Content.ReadFromJsonAsync<Blocked>())!;
        Assert.Equal(new[] { prod, test }.Order(), blocked.Blocking.Select(b => b.InstallationId).Order());
        Assert.All(blocked.Blocking, b => Assert.Equal(("partial", "blocking"), (b.State, b.Verdict)));

        // Communication is recorded, never sent, and confirms nothing.
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/communications"),
            new { installationId = prod, channel = "email", occurredAt = In(TimeSpan.FromDays(1)), outcome = "Will update" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/communications"),
            new { installationId = prod, channel = "fax", occurredAt = In(-TimeSpan.FromHours(1)), outcome = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lab.Viewer.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/communications"),
            new { installationId = prod, channel = "email", occurredAt = In(-TimeSpan.FromHours(1)), outcome = "x" })).StatusCode);
        var said = await Expect<Communication>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/communications"),
            new
            {
                installationId = prod,
                channel = "phone",
                recipientRef = "crm:contact-42",
                occurredAt = In(-TimeSpan.FromHours(2)),
                outcome = "Customer will install b102 in the Friday window."
            }), HttpStatusCode.Created);
        Assert.Equal(("phone", "crm:contact-42"), (said.Channel, said.RecipientRef));
        Assert.Single((await Expect<CommunicationList>(await lab.Viewer.GetAsync(U($"/api/v1/campaigns/{campaign}/communications")))).Items);
        Assert.Equal(2, (await GetAsync(lab.Viewer, campaign)).Closure.Blocking.Length);

        // Exceptions: a security decision with a reason and an end, one in force per installation.
        var body = new { installationId = prod, reason = "Customer accepted the risk until the next maintenance window.", expiresAt = In(TimeSpan.FromDays(30)) };
        var operatorUser = await factory.UserAsync("operator");
        await factory.AddMemberAsync(lab.Tenant, operatorUser, Role.Operator);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await factory.SessionAsync(operatorUser)).PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/exceptions"),
            body)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Security.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/exceptions"),
            new { installationId = prod, reason = "short", expiresAt = In(TimeSpan.FromDays(30)) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Security.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/exceptions"),
            new { installationId = prod, reason = "Accepted risk for a while.", expiresAt = In(-TimeSpan.FromDays(1)) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Security.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/exceptions"),
            new { installationId = prod, reason = "Accepted risk for a while.", expiresAt = In(TimeSpan.FromDays(400)) })).StatusCode);
        var first = await Expect<ExceptionDto>(await lab.Security.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/exceptions"), body), HttpStatusCode.Created);
        Assert.True(first.InForce);
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Security.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/exceptions"), body)).StatusCode);

        // One unit excepted, one still partial: still no closure.
        detail = await GetAsync(lab.Viewer, campaign);
        Assert.Equal((null, 1, test), (detail.Closure.Result, detail.Closure.Excepted, Assert.Single(detail.Closure.Blocking).InstallationId));
        Assert.Equal((HttpStatusCode)422, (await lab.Security.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/close"), new { reason = "x" })).StatusCode);

        await Expect<ExceptionDto>(await lab.Security.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/exceptions"),
            new { installationId = test, reason = "Test system, isolated network, accepted until rebuild.", expiresAt = In(TimeSpan.FromDays(14)) }),
            HttpStatusCode.Created);
        var closed = await Expect<Detail>(await lab.Security.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/close"),
            new { reason = "Both systems wait for their windows; risk accepted." }));
        Assert.Equal(("closed_with_exceptions", false), (closed.Campaign.Status, closed.Closure.ReviewRequired));
        // The exception never changes the technical state.
        Assert.All(closed.Installations, i => Assert.Equal("partial", i.Exposure.State));
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Security.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/close"), new { reason = "again" })).StatusCode);

        // Revoking one exception breaks the closure: shown at once on read, and the review reopens it.
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Security.PostAsJsonAsync(U($"/api/v1/campaign-exceptions/{first.Id}/revoke"), new { })).StatusCode);
        await Expect<ExceptionDto>(await lab.Security.PostAsJsonAsync(U($"/api/v1/campaign-exceptions/{first.Id}/revoke"),
            new { reason = "The customer withdrew the acceptance." }));
        Assert.True((await GetAsync(lab.Viewer, campaign)).Closure.ReviewRequired);
        var sweep = factory.Services.GetRequiredService<CampaignReviewSweep>();
        Assert.True(await sweep.SweepAsync(CancellationToken.None) >= 1);
        var reopened = await GetAsync(lab.Viewer, campaign);
        Assert.Equal(("reopened", false), (reopened.Campaign.Status, reopened.Closure.ReviewRequired));
        await DrainAsync();
        var history = await Expect<StatusHistory>(await lab.Viewer.GetAsync(U($"/api/v1/campaigns/{campaign}/status-history")));
        Assert.Equal(new[] { ("reopened", "closed_with_exceptions"), ("closed_with_exceptions", "open") },
            history.Items.Select(e => (e.Status, e.PreviousStatus)));
        Assert.Null(history.Items[0].ActorId);
        Assert.Equal(["exception_lapsed", "installation_not_resolved"], history.Items[0].Causes);
        Assert.All(history.Items[1].Units, u => Assert.Equal("exception", u.Verdict));

        // Only a closed campaign reopens by hand; the history and communications are never rewritten.
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Admin.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/reopen"), new { reason = "x" })).StatusCode);
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        foreach (var sql in new[]
        {
            "UPDATE aftory.campaign_status_events SET reason = 'rewritten'",
            "DELETE FROM aftory.campaign_status_events",
            "TRUNCATE aftory.campaign_status_events",
            "UPDATE aftory.campaign_communications SET outcome = 'rewritten'",
            "DELETE FROM aftory.campaign_communications",
        })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        }
    }

    private async Task DrainAsync()
    {
        var runner = factory.Services.GetRequiredService<JobRunner>();
        var outbox = factory.Services.GetRequiredService<OutboxDispatcher>();
        while (await runner.RunDueAsync(20, CancellationToken.None) + await outbox.DispatchAsync(50, CancellationToken.None) > 0)
        {
        }
    }
}
