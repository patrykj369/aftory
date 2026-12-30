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
        Excluded[] Excluded, ExposureRow[] NewInstallations, TaskDto[] Tasks, string Algorithm, int PolicyRevision, Closure Closure, ExceptionDto[] Exceptions, ReleaseRef[] TargetCandidates);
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
        Assert.Empty(detail.TargetCandidates);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.PatchAsJsonAsync(U($"/api/v1/campaigns/{detail.Campaign.Id}"),
            new { targetReleaseId = lab.Releases["lab-app-b102"].ToString() })).StatusCode);

        await AssessAsync(lab, "lab-app-b102", "fixed");
        var updated = await Expect<Detail>(await lab.Admin.PatchAsJsonAsync(U($"/api/v1/campaigns/{detail.Campaign.Id}"),
            new { targetReleaseId = lab.Releases["lab-app-b102"].ToString(), dueAt = "2027-01-31T00:00:00Z" }));
        Assert.Equal("lab-app-b102", updated.TargetRelease!.ExternalId);
        // The affected release is never offered as a target.
        Assert.Equal(["lab-app-b102"], updated.TargetCandidates.Select(c => c.ExternalId));
        Assert.Equal(new DateTimeOffset(2027, 1, 31, 0, 0, 0, TimeSpan.Zero), updated.Campaign.DueAt);

        var cleared = await Expect<Detail>(await lab.Admin.PatchAsJsonAsync(U($"/api/v1/campaigns/{detail.Campaign.Id}"),
            new { targetReleaseId = "", dueAt = "" }));
        Assert.Null(cleared.TargetRelease);
        Assert.Null(cleared.Campaign.DueAt);
    }

    [Fact]
    public async Task A_notice_names_the_build_when_the_affected_and_the_fixed_one_share_a_version()
    {
        var lab = await LabAsync();
        // b103 is another build with the same label 1.4.1 as b102 (T-REG-01).
        lab.Releases["lab-app-b103"] = (await Expect<Created>(await lab.Admin.PostAsync(U($"/api/v1/products/{lab.Product}/releases"),
            new StringContent(Fixture("releases", "lab-app-b103.json"), Encoding.UTF8, "application/json")), HttpStatusCode.Created)).Id;
        await AssessAsync(lab, "lab-app-b102", "fixed");
        await AssessAsync(lab, "lab-app-b103", "affected");

        var notice = await Expect<JsonObject>(await lab.Security.PostAsJsonAsync(U("/api/v1/customer-notices"),
            new { productId = lab.Product, vulnerabilityId = Ghsa }), HttpStatusCode.Created);

        var en = notice["content"]!["en"]!["body"]!.GetValue<string>();
        var pl = notice["content"]!["pl"]!["body"]!.GetValue<string>();
        Assert.Contains("we know are affected: 1.4.0, 1.4.1 (lab-app-b103)", en, StringComparison.Ordinal);
        Assert.Contains("update to version 1.4.1 (lab-app-b102).", en, StringComparison.Ordinal);
        Assert.Contains("aktualizacja do wersji 1.4.1 (lab-app-b102).", pl, StringComparison.Ordinal);
        // A person entered this vulnerability and no advisory stands behind it, so no source is quoted.
        Assert.DoesNotContain("the source", en, StringComparison.Ordinal);
        Assert.DoesNotContain("źródł", pl, StringComparison.Ordinal);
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

    private sealed record ReportDto(Guid Id, Guid CampaignId, string CampaignStatus, int ScopeRevision, int PolicyRevision, int Installations, string Sha256);
    private sealed record ReportList(ReportDto[] Items);
    private sealed record EvaluationScope(string VulnerabilityId, Guid InstallationId);
    private sealed record EvaluationReason(string Code);
    private sealed record EvaluationDto(Guid Id, EvaluationScope Scope, string State, EvaluationReason[] Reasons, int PolicyRevision, Guid ReportId,
        Guid CampaignId);
    private sealed record OverviewCampaign(Guid Id, string Status, int Installations, Dictionary<string, int> Totals, int Blocking, int NewInstallations,
        bool ReviewRequired);
    private sealed record OverviewDto(OverviewCampaign[] Campaigns, Dictionary<string, int> Totals);

    [Fact]
    public async Task T_CAM_02_a_report_is_a_frozen_snapshot_with_its_hash_and_takes_nothing_unsafe_out()
    {
        var lab = await LabAsync();
        // A customer name written to break a spreadsheet and a page (T-SEC-05).
        const string evil = "=HYPERLINK(\"http://x.invalid\")<script>alert(1)</script>";
        var customer = await Expect<Created>(await lab.Admin.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "cust-evil", name = evil }),
            HttpStatusCode.Created);
        var hostile = (await Expect<Created>(await lab.Admin.PostAsJsonAsync(U("/api/v1/installations"),
            new { externalId = "lab-evil", customerId = customer.Id, productId = lab.Product, environment = "production" }), HttpStatusCode.Created)).Id;
        var campaign = (await Expect<Detail>(await CreateAsync(lab.Admin, lab, new { installationIds = new[] { lab.Installations[0], hostile } }),
            HttpStatusCode.Created)).Campaign.Id;
        await Expect<Communication>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/communications"),
            new { installationId = hostile, channel = "email", recipientRef = "crm:contact-42", occurredAt = In(-TimeSpan.FromHours(1)), outcome = "<b>Call</b> back" }),
            HttpStatusCode.Created);

        // Taking a report out is limited; seeing that reports exist is not.
        Assert.Equal(HttpStatusCode.Forbidden, (await lab.Viewer.PostAsync(U($"/api/v1/campaigns/{campaign}/reports"), null)).StatusCode);
        var report = await Expect<ReportDto>(await lab.Admin.PostAsync(U($"/api/v1/campaigns/{campaign}/reports"), null), HttpStatusCode.Created);
        Assert.Equal((2, "open", 1), (report.Installations, report.CampaignStatus, report.ScopeRevision));
        Assert.Matches("^[0-9a-f]{64}$", report.Sha256);
        Assert.Equal(report.Id, Assert.Single((await Expect<ReportList>(await lab.Viewer.GetAsync(U($"/api/v1/campaigns/{campaign}/reports")))).Items).Id);
        // A viewer may take out what it can read (owner decision 2026-12-09, docs/47 §6); making a report stays with the workers.
        Assert.Equal(HttpStatusCode.OK, (await lab.Viewer.GetAsync(U($"/api/v1/campaign-reports/{report.Id}/export?format=json"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.GetAsync(U($"/api/v1/campaign-reports/{report.Id}/export?format=xml"))).StatusCode);

        var json = await lab.Admin.GetAsync(U($"/api/v1/campaign-reports/{report.Id}/export?format=json"));
        Assert.Equal(HttpStatusCode.OK, json.StatusCode);
        var bytes = await json.Content.ReadAsByteArrayAsync();
        Assert.Equal(report.Sha256, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)));
        Assert.Equal(report.Sha256, json.Headers.GetValues("X-Aftory-Report-Sha256").Single());
        var text = Encoding.UTF8.GetString(bytes);
        var document = JsonNode.Parse(text)!;
        Assert.Contains("not a statement that any installation is secure in general", document["statement"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(report.PolicyRevision, document["basis"]!["policyRevision"]!.GetValue<int>());
        Assert.Equal(2, document["totals"]!["partial"]!.GetValue<int>());
        Assert.Equal(2, document["uncertainty"]!["unresolved"]!.GetValue<int>());
        Assert.Equal("lab-a-test", document["newInstallations"]![0]!["externalId"]!.GetValue<string>());
        // Who was contacted may name a person: the reference stays in the platform (T-SEC-04).
        Assert.DoesNotContain("crm:contact-42", text, StringComparison.Ordinal);
        Assert.Equal("<b>Call</b> back", document["communications"]![0]!["outcome"]!.GetValue<string>());

        // A stored evaluation can be looked up by id.
        var evaluationId = document["installations"]![0]!["evaluationId"]!.GetValue<Guid>();
        var evaluation = await Expect<EvaluationDto>(await lab.Viewer.GetAsync(U($"/api/v1/evaluations/{evaluationId}")));
        Assert.Equal((Ghsa, "partial", report.Id, campaign), (evaluation.Scope.VulnerabilityId, evaluation.State, evaluation.ReportId, evaluation.CampaignId));
        Assert.Single(evaluation.Reasons);
        Assert.Equal(HttpStatusCode.NotFound, (await lab.Viewer.GetAsync(U($"/api/v1/evaluations/{Guid.NewGuid()}"))).StatusCode);

        var csv = await lab.Admin.GetAsync(U($"/api/v1/campaign-reports/{report.Id}/export?format=csv"));
        Assert.Equal("text/csv", csv.Content.Headers.ContentType!.MediaType);
        var lines = (await csv.Content.ReadAsStringAsync()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(string.Join(',', CampaignReports.CsvColumns), lines[0]);
        Assert.Equal(3, lines.Length);
        Assert.Contains("\"'=HYPERLINK(\"\"http://x.invalid\"\")<script>alert(1)</script>\"", lines.Single(l => l.Contains("lab-evil", StringComparison.Ordinal)),
            StringComparison.Ordinal);

        var html = await lab.Admin.GetAsync(U($"/api/v1/campaign-reports/{report.Id}/export?format=html"));
        var page = await html.Content.ReadAsStringAsync();
        Assert.Equal("text/html", html.Content.Headers.ContentType!.MediaType);
        Assert.DoesNotContain("<script", page, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<b>", page, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;", page, StringComparison.Ordinal);
        Assert.Contains("sandbox", html.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
        Assert.Contains(report.Sha256, page, StringComparison.Ordinal);
        var polish = await (await lab.Viewer.GetAsync(U($"/api/v1/campaign-reports/{report.Id}/export?format=html&lang=pl"))).Content.ReadAsStringAsync();
        Assert.Contains("<html lang=\"pl\">", polish, StringComparison.Ordinal);
        Assert.Contains(report.Sha256, polish, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", polish, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await lab.Admin.GetAsync(U($"/api/v1/campaign-reports/{report.Id}/export?format=html&lang=de"))).StatusCode);

        // A later installation changes the live campaign and the overview, not the report already taken.
        await InstallationAsync(lab, "lab-a-late");
        Assert.Equal(bytes, await (await lab.Admin.GetAsync(U($"/api/v1/campaign-reports/{report.Id}/export?format=json"))).Content.ReadAsByteArrayAsync());
        var second = await Expect<ReportDto>(await lab.Admin.PostAsync(U($"/api/v1/campaigns/{campaign}/reports"), null), HttpStatusCode.Created);
        Assert.NotEqual(report.Sha256, second.Sha256);
        var overview = await Expect<OverviewDto>(await lab.Viewer.GetAsync(U("/api/v1/overview")));
        var row = Assert.Single(overview.Campaigns);
        Assert.Equal((campaign, 2, 2, 2, false), (row.Id, row.Installations, row.NewInstallations, row.Blocking, row.ReviewRequired));
        Assert.Equal(2, overview.Totals["partial"]);

        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        async Task<long> CountAsync(string sql)
        {
            await using var command = new NpgsqlCommand(sql, connection);
            command.Parameters.AddWithValue("t", lab.Tenant);
            return (long)(await command.ExecuteScalarAsync())!;
        }

        // Four by the administrator and two by the viewer.
        Assert.Equal(6, await CountAsync("SELECT count(*) FROM aftory.audit_events WHERE tenant_id = @t AND action = 'campaign.report_exported'"));
        Assert.Equal(2, await CountAsync("SELECT count(*) FROM aftory.audit_events WHERE tenant_id = @t AND action = 'campaign.report_created'"));
        foreach (var sql in new[]
        {
            "UPDATE aftory.campaign_reports SET content = '{}'",
            "DELETE FROM aftory.campaign_reports",
            "TRUNCATE aftory.campaign_reports CASCADE",
            "UPDATE aftory.report_evaluations SET state = 'fixed'",
        })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        }

        // Bytes changed behind the platform's back are never handed out.
        await using (var tamper = new NpgsqlCommand(
            "ALTER TABLE aftory.campaign_reports DISABLE TRIGGER campaign_reports_immutable; " +
            "UPDATE aftory.campaign_reports SET content = replace(content, 'partial', 'fixed') WHERE id = @id; " +
            "ALTER TABLE aftory.campaign_reports ENABLE TRIGGER campaign_reports_immutable;", connection))
        {
            tamper.Parameters.AddWithValue("id", report.Id);
            await tamper.ExecuteNonQueryAsync();
        }

        Assert.Equal(HttpStatusCode.InternalServerError, (await lab.Admin.GetAsync(U($"/api/v1/campaign-reports/{report.Id}/export?format=csv"))).StatusCode);
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM aftory.audit_events WHERE tenant_id = @t AND action = 'campaign.report_exported' AND outcome = 'failed'"));
    }

    private async Task DrainAsync()
    {
        var runner = factory.Services.GetRequiredService<JobRunner>();
        var outbox = factory.Services.GetRequiredService<OutboxDispatcher>();
        while (await runner.RunDueAsync(20, CancellationToken.None) + await outbox.DispatchAsync(50, CancellationToken.None) > 0)
        {
        }
    }

    [Fact]
    public async Task A_campaign_with_nobody_left_in_scope_closes_without_claiming_a_verification()
    {
        var lab = await LabAsync();
        var d = await Expect<Detail>(await CreateAsync(lab.Admin, lab), HttpStatusCode.Created);
        var url = $"/api/v1/campaigns/{d.Campaign.Id}";
        Assert.Equal(HttpStatusCode.OK, (await lab.Security.PostAsJsonAsync(U($"{url}/scope/exclude"),
            new { scopeRevision = 1, installationIds = lab.Installations, reason = "Not ours any more" })).StatusCode);

        Assert.Equal("closed_without_scope", (await GetAsync(lab.Security, d.Campaign.Id)).Closure.Result);
        Assert.Equal(HttpStatusCode.OK, (await lab.Security.PostAsJsonAsync(U($"{url}/close"), new { reason = "Nobody left" })).StatusCode);
        Assert.Equal("closed_without_scope", (await GetAsync(lab.Security, d.Campaign.Id)).Campaign.Status);
    }
}
