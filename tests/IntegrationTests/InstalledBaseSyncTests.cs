// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Platform;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-064 (docs/62): a CRM, ITSM or CMDB sends the installed base through the CSV contract with a source credential,
/// matched by external id only; and the builds running at customers that no registered release matches.
/// </summary>
public sealed class InstalledBaseSyncTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Created(Guid Id);
    private sealed record SourceRef(Guid Id, string[] AllowedKinds, bool ApplyInstalledBase);
    private sealed record Detail(SourceRef Source);
    private sealed record Issued(string Token);
    private sealed record Counts(int New, int Changed, int Unchanged, int Rejected);
    private sealed record Import(Guid Id, string Status, int ErrorCount, Guid? SourceId, Guid? JobId);
    private sealed record Customer(string ExternalId, string Name, string? CrmRef);
    private sealed record CustomerPage(Customer[] Items);
    private sealed record Problem(string? Detail, Dictionary<string, string[]>? Errors);
    private sealed record Artifact(string Name, Guid? Mvid, string? Digest);
    private sealed record Closest(string ReleaseExternalId, int Matching, int Total, string[] Differing);
    private sealed record Build(string Fingerprint, Artifact[] Artifacts, string[] ClaimedReleaseExternalIds, int Observations, int Nodes, int CurrentOnNodes,
        string[] Installations, string? RegisteredAs, Closest? Closest);
    private sealed record Discovery(int Days, int Scanned, bool Truncated, Build[] Items);

    private const string CustomersHeader = "customer_external_id,customer_name,crm_ref\n";
    private const string InstallationsHeader =
        "installation_external_id,customer_external_id,product_external_id,environment,process_owner_ref,topology_confirmed_at,topology_source\n";

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static string Fixture(string dir, string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", dir, name));

    private static async Task<T> Expect<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == status, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private HttpClient Bearer(string token)
    {
        var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private async Task DrainAsync()
    {
        var runner = factory.Services.GetRequiredService<JobRunner>();
        var outbox = factory.Services.GetRequiredService<OutboxDispatcher>();
        while (await runner.RunDueAsync(20, CancellationToken.None) + await outbox.DispatchAsync(50, CancellationToken.None) > 0)
        {
        }
    }

    private static MultipartFormDataContent Files(string customers, string? installations = null)
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, text) in new[] { ("customers", customers), ("installations", installations) })
        {
            if (text is not null)
            {
                var part = new ByteArrayContent(Encoding.UTF8.GetBytes(text));
                part.Headers.ContentType = new("text/csv");
                form.Add(part, name, $"{name}.csv");
            }
        }

        return form;
    }

    private static async Task<(Guid Id, string Token)> CrmAsync(HttpClient admin, string[] kinds, bool apply = false)
    {
        var source = (await Expect<Detail>(await admin.PostAsJsonAsync(U("/api/v1/sources"),
            new { name = $"CRM {Guid.NewGuid():N}", type = "other", allowedKinds = kinds, applyInstalledBase = apply }), HttpStatusCode.Created)).Source.Id;
        await Expect<JsonObject>(await admin.PostAsync(U($"/api/v1/sources/{source}/activate"), null));
        return (source, (await Expect<Issued>(await admin.PostAsync(U($"/api/v1/sources/{source}/credentials"), null), HttpStatusCode.Created)).Token);
    }

    private async Task<(HttpClient Admin, HttpClient Viewer, Guid Product)> TenantAsync()
    {
        var adminUser = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(adminUser);
        var admin = await factory.SessionAsync(adminUser);
        var viewer = await factory.UserAsync("viewer");
        await factory.AddMemberAsync(tenant, viewer, Role.Viewer);
        var product = await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App" }), HttpStatusCode.Created);
        return (admin, await factory.SessionAsync(viewer), product.Id);
    }

    [Fact]
    public async Task A_CRM_sends_the_installed_base_as_a_preview_that_a_person_commits_and_the_same_export_again_is_the_same_import()
    {
        var (admin, _, _) = await TenantAsync();

        // A source that only sends the installed base describes no node, so it needs no scope to be activated.
        var (crmId, token) = await CrmAsync(admin, ["installed-base"]);
        var crm = Bearer(token);
        var export = Files(CustomersHeader + "crm-0001,Synthetic Customer A,ACC-1\ncrm-0002,Synthetic Customer B,ACC-2\n",
            InstallationsHeader + "crm-0001-prod,crm-0001,lab-app,production,ops-a,,\n");
        var first = await Expect<Import>(await crm.PostAsync(U("/api/v1/integration/installed-base"), export), HttpStatusCode.Created);
        Assert.Equal(("previewed", 0, crmId), (first.Status, first.ErrorCount, first.SourceId!.Value));
        Assert.Empty((await Expect<CustomerPage>(await admin.GetAsync(U("/api/v1/customers")))).Items);

        // The nightly export did not change: the same import comes back, nothing new to review.
        var again = await Expect<Import>(await crm.PostAsync(U("/api/v1/integration/installed-base"),
            Files(CustomersHeader + "crm-0001,Synthetic Customer A,ACC-1\ncrm-0002,Synthetic Customer B,ACC-2\n",
                InstallationsHeader + "crm-0001-prod,crm-0001,lab-app,production,ops-a,,\n")));
        Assert.Equal(first.Id, again.Id);

        await Expect<JsonObject>(await admin.PostAsync(U($"/api/v1/installation-imports/{first.Id}/commit"), null), HttpStatusCode.Accepted);
        await DrainAsync();
        var customers = (await Expect<CustomerPage>(await admin.GetAsync(U("/api/v1/customers")))).Items;
        Assert.Equal(["crm-0001", "crm-0002"], customers.Select(c => c.ExternalId).Order(StringComparer.Ordinal));

        // A renamed customer in the CRM is a change of the same customer, matched by its id, never a new one by name.
        var renamed = await Expect<Import>(await crm.PostAsync(U("/api/v1/integration/installed-base"),
            Files(CustomersHeader + "crm-0001,Synthetic Customer A Ltd,ACC-1\ncrm-0002,Synthetic Customer B,ACC-2\n")), HttpStatusCode.Created);
        Assert.NotEqual(first.Id, renamed.Id);
        var listed = await admin.GetStringAsync(U($"/api/v1/installation-imports/{renamed.Id}"));
        Assert.Contains("\"kind\":\"changed\"", listed, StringComparison.Ordinal);
        Assert.Contains("\"externalId\":\"crm-0001\"", listed, StringComparison.Ordinal);
        Assert.DoesNotContain("\"kind\":\"new\"", listed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_administrator_may_let_previews_without_errors_apply_and_a_preview_with_errors_still_waits()
    {
        var (admin, _, _) = await TenantAsync();
        var bad = await Expect<Problem>(await admin.PostAsJsonAsync(U("/api/v1/sources"),
            new { name = "CRM wrong", type = "other", allowedKinds = new[] { "runtime" }, applyInstalledBase = true }), HttpStatusCode.BadRequest);
        Assert.Contains("applyInstalledBase", bad.Errors!.Keys);

        var (_, token) = await CrmAsync(admin, ["installed-base"], apply: true);
        var crm = Bearer(token);
        var applied = await Expect<Import>(await crm.PostAsync(U("/api/v1/integration/installed-base"),
            Files(CustomersHeader + "crm-0100,Synthetic Customer C,\n")), HttpStatusCode.Created);
        Assert.Equal("committing", applied.Status);
        await DrainAsync();
        Assert.Contains((await Expect<CustomerPage>(await admin.GetAsync(U("/api/v1/customers")))).Items, c => c.ExternalId == "crm-0100");

        var broken = await Expect<Import>(await crm.PostAsync(U("/api/v1/integration/installed-base"),
            Files(CustomersHeader + "crm-0101,Synthetic Customer D,\n", InstallationsHeader + "crm-0101-prod,crm-0101,no-such-product,production,,,\n")),
            HttpStatusCode.Created);
        Assert.Equal(("previewed", true), (broken.Status, broken.ErrorCount > 0));
        await DrainAsync();
        Assert.DoesNotContain((await Expect<CustomerPage>(await admin.GetAsync(U("/api/v1/customers")))).Items, c => c.ExternalId == "crm-0101");
    }

    [Fact]
    public async Task Only_an_active_source_allowed_the_installed_base_may_send_it_and_it_cannot_send_events_with_that_kind()
    {
        var (admin, _, _) = await TenantAsync();
        var customer = await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "c-x", name = "X" }), HttpStatusCode.Created);
        var product = (await Expect<JsonObject>(await admin.GetAsync(U("/api/v1/products"))))["items"]![0]!["id"]!.GetValue<Guid>();
        var installation = await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/installations"),
            new { externalId = "c-x-prod", customerId = customer.Id, productId = product, environment = "production" }), HttpStatusCode.Created);

        // A collector source with a scope is still not a CRM.
        var collector = (await Expect<Detail>(await admin.PostAsJsonAsync(U("/api/v1/sources"),
            new { name = "Collector", type = "collector", allowedKinds = new[] { "runtime" } }), HttpStatusCode.Created)).Source.Id;
        await Expect<JsonObject>(await admin.PutAsJsonAsync(U($"/api/v1/sources/{collector}/scope"),
            new { installationIds = new[] { installation.Id }, nodeIds = Array.Empty<Guid>() }));
        await Expect<JsonObject>(await admin.PostAsync(U($"/api/v1/sources/{collector}/activate"), null));
        var collectorToken = (await Expect<Issued>(await admin.PostAsync(U($"/api/v1/sources/{collector}/credentials"), null), HttpStatusCode.Created)).Token;
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Bearer(collectorToken).PostAsync(U("/api/v1/integration/installed-base"), Files(CustomersHeader + "crm-1,A,\n"))).StatusCode);

        // A source with evidence kinds and installed-base still needs a scope.
        var mixed = (await Expect<Detail>(await admin.PostAsJsonAsync(U("/api/v1/sources"),
            new { name = "Mixed", type = "other", allowedKinds = new[] { "installed-base", "runtime" } }), HttpStatusCode.Created)).Source.Id;
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync(U($"/api/v1/sources/{mixed}/activate"), null)).StatusCode);

        var (crmId, token) = await CrmAsync(admin, ["installed-base"]);
        var crm = Bearer(token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") })
            .PostAsync(U("/api/v1/integration/installed-base"), Files(CustomersHeader + "crm-1,A,\n"))).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType,
            (await crm.PostAsync(U("/api/v1/integration/installed-base"), new StringContent("{}", Encoding.UTF8, "application/json"))).StatusCode);

        // The kind is not an evidence kind: an event claiming it fails the ingest contract.
        var evt = JsonNode.Parse(Fixture("lab-events", "a1.json"))!.AsObject();
        evt["kind"] = "installed-base";
        evt["installationExternalId"] = "c-x-prod";
        Assert.Equal(HttpStatusCode.BadRequest,
            (await crm.PostAsync(U("/api/v1/ingest/events"), new StringContent(evt.ToJsonString(), Encoding.UTF8, "application/json"))).StatusCode);

        await Expect<JsonObject>(await admin.PostAsJsonAsync(U($"/api/v1/sources/{crmId}/suspend"), new { reason = "CRM migration" }));
        Assert.Equal(HttpStatusCode.Forbidden, (await crm.PostAsync(U("/api/v1/integration/installed-base"), Files(CustomersHeader + "crm-1,A,\n"))).StatusCode);
        var audit = await admin.GetStringAsync(U("/api/v1/tenant/audit?limit=200"));
        Assert.Contains("installed_base.denied", audit, StringComparison.Ordinal);
    }

    /// <summary>The lab's events with today's times, so the discovery window holds them.</summary>
    private static StringContent Event(string node, string eventId, int minutesAgo)
    {
        var evt = JsonNode.Parse(Fixture("lab-events", $"{node}.json"))!.AsObject();
        var observed = DateTimeOffset.UtcNow.AddMinutes(-minutesAgo);
        evt["eventId"] = eventId;
        evt["observedAt"] = observed.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        evt["processStartedAt"] = observed.AddMinutes(-1).ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        return new StringContent(evt.ToJsonString(), Encoding.UTF8, "application/json");
    }

    [Fact]
    public async Task Builds_seen_at_customers_without_a_registered_release_are_listed_until_someone_registers_one()
    {
        var (admin, viewer, product) = await TenantAsync();
        foreach (var release in new[] { "lab-app-b101", "lab-app-b102" })
        {
            await Expect<Created>(await admin.PostAsync(U($"/api/v1/products/{product}/releases"),
                new StringContent(Fixture("releases", $"{release}.json"), Encoding.UTF8, "application/json")), HttpStatusCode.Created);
        }

        var customer = await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "lab", name = "Lab" }), HttpStatusCode.Created);
        var installations = new List<Guid>();
        foreach (var (installation, nodes) in new[] { ("lab-cust-a-prod", new[] { "a1" }), ("lab-cust-c-test", ["c1"]) })
        {
            var id = (await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/installations"),
                new { externalId = installation, customerId = customer.Id, productId = product, environment = "production" }), HttpStatusCode.Created)).Id;
            installations.Add(id);
            foreach (var node in nodes)
            {
                await Expect<Created>(await admin.PostAsJsonAsync(U($"/api/v1/installations/{id}/nodes"), new { externalId = node, nodeType = "server" }),
                    HttpStatusCode.Created);
            }
        }

        var source = (await Expect<Detail>(await admin.PostAsJsonAsync(U("/api/v1/sources"),
            new { name = "Lab collector", type = "collector", allowedKinds = new[] { "runtime" } }), HttpStatusCode.Created)).Source.Id;
        await Expect<JsonObject>(await admin.PutAsJsonAsync(U($"/api/v1/sources/{source}/scope"), new { installationIds = installations, nodeIds = Array.Empty<Guid>() }));
        await Expect<JsonObject>(await admin.PostAsync(U($"/api/v1/sources/{source}/activate"), null));
        var collector = Bearer((await Expect<Issued>(await admin.PostAsync(U($"/api/v1/sources/{source}/credentials"), null), HttpStatusCode.Created)).Token);

        // a1 runs the registered b102; c1 runs b103, which nobody registered, and reports it twice.
        foreach (var (node, id, ago) in new[] { ("a1", "disc-a1", 30), ("c1", "disc-c1-1", 20), ("c1", "disc-c1-2", 10) })
        {
            await Expect<JsonObject>(await collector.PostAsync(U("/api/v1/ingest/events"), Event(node, id, ago)), HttpStatusCode.Accepted);
        }

        var found = await Expect<Discovery>(await viewer.GetAsync(U($"/api/v1/products/{product}/release-discovery")));
        var build = Assert.Single(found.Items);
        Assert.Equal((30, 3, false), (found.Days, found.Scanned, found.Truncated));
        Assert.Equal((2, 1, 1, null), (build.Observations, build.Nodes, build.CurrentOnNodes, build.RegisteredAs));
        Assert.Equal(["lab-cust-c-test"], build.Installations);
        Assert.Contains(build.Artifacts, a => a.Name == "LabApp.dll" && a.Mvid is not null);
        Assert.NotNull(build.Closest);
        Assert.Contains("LabApp.dll", build.Closest.Differing);
        Assert.True(build.Closest.Matching < build.Closest.Total);

        // Registering the build from its manifest: the next measurement will be recognised, and discovery says so.
        await Expect<Created>(await admin.PostAsync(U($"/api/v1/products/{product}/releases"),
            new StringContent(Fixture("releases", "lab-app-b103.json"), Encoding.UTF8, "application/json")), HttpStatusCode.Created);
        var after = Assert.Single((await Expect<Discovery>(await viewer.GetAsync(U($"/api/v1/products/{product}/release-discovery")))).Items);
        Assert.Equal((build.Fingerprint, "lab-app-b103"), (after.Fingerprint, after.RegisteredAs));

        await Expect<JsonObject>(await collector.PostAsync(U("/api/v1/ingest/events"), Event("c1", "disc-c1-3", 1)), HttpStatusCode.Accepted);
        var now = Assert.Single((await Expect<Discovery>(await viewer.GetAsync(U($"/api/v1/products/{product}/release-discovery")))).Items);
        Assert.Equal(0, now.CurrentOnNodes);

        Assert.Equal(HttpStatusCode.BadRequest, (await viewer.GetAsync(U($"/api/v1/products/{product}/release-discovery?days=0"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await viewer.GetAsync(U($"/api/v1/products/{Guid.NewGuid()}/release-discovery"))).StatusCode);
    }
}
