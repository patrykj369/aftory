// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Aftory.Domain.Advisories;
using Aftory.Domain.Identity;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Advisories;
using Aftory.Infrastructure.Alerts;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Platform;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-091 acceptance (docs/64 §3 and §6, docs/69 §7): T-VI-04 a critical advisory at night reaches the chosen people
/// and roles on their channels through test receivers (a recording SMTP relay, SMS gateway and webhook receiver), once,
/// with retries, fallback, acknowledgement and escalation, and nothing about the product in what leaves; T-VI-07 the
/// audit trail from publication to acknowledgement, no access across organisations and no address in logs or rows.
/// The whole chain runs: an OSV mirror record, an SBOM, correlation, alert evaluation and delivery jobs. No network.
/// </summary>
public partial class AlertTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Created(Guid Id);
    private sealed record Hook(Created Webhook, string Secret);
    private sealed record AdvisoryRef(string Identifier, string Severity);
    private sealed record Alert(Guid Id, string VulnerabilityId, string Priority, string[] PriorityReasons, string State, int Revision, int Releases, bool Kev,
        Guid ProductId, string ProductName, Guid? OwnerId, string? ResolvedReason, AdvisoryRef Advisory);
    private sealed record AlertPage(Alert[] Items, int Total);
    private sealed record Event(string Kind, int Revision, string Priority, Guid? Actor, string? Note);
    private sealed record Delivery(Guid Id, int Revision, string Stage, string Channel, Guid? UserId, Guid? WebhookEndpointId, string Status, int Attempts,
        DateTimeOffset? NotBefore, string? LastError, Guid? FallbackFor);
    private sealed record Scope(string ReleaseExternalId, string ComponentName, string State, string Assessment, string Outcome);
    private sealed record Detail(Alert Alert, Event[] Events, Delivery[] Deliveries, Scope[] Scope, Linked[] Linked);
    private sealed record Linked(string VulnerabilityId, int AssessedReleases);
    private sealed record NoticeRef(string Origin, Guid? AdvisoryId);
    private sealed record NoticeText(string Subject, string Body);
    private sealed record NoticeContent(NoticeText En, NoticeText Pl);
    private sealed record NoticeView(NoticeRef Notice, NoticeContent Content, Linked[] Linked);
    private sealed record Rule(Guid Id, string Name, int Revision);
    private sealed record Contact(string Channel, string Hint, DateTimeOffset? VerifiedAt, bool CodePending, bool Available);
    private sealed record Contacts(Contact[] Items);
    private sealed record Status(ChannelRow[] Channels, int EnabledRules, Dictionary<string, int> Open);
    private sealed record ChannelRow(string Channel, bool Available, int Sent, int Failed, int Unavailable, int Waiting);

    private sealed record Person(Guid Id, HttpClient Client, string Email, string Phone);

    private sealed record Org(Guid Tenant, Person Admin, Guid Product, Guid Release, string ReleaseExternalId);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static async Task<T> Expect<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == status, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static string Unique(string prefix) => $"{prefix}{Guid.NewGuid():N}"[..(prefix.Length + 12)];

    private static string Phone() => "+4860" + Random.Shared.Next(1000000, 9999999).ToString(System.Globalization.CultureInfo.InvariantCulture);

    // ---- the chain: SBOM, advisory, correlation, alerts -----------------------------------------------------------------

    private static string Sbom(string package, string version) => new JsonObject
    {
        ["bomFormat"] = "CycloneDX",
        ["specVersion"] = "1.6",
        ["version"] = 1,
        ["serialNumber"] = $"urn:uuid:{Guid.NewGuid()}",
        ["metadata"] = new JsonObject { ["component"] = new JsonObject { ["type"] = "application", ["bom-ref"] = "app", ["name"] = "lab-app", ["version"] = "1.4.0" } },
        ["components"] = new JsonArray(new JsonObject
        {
            ["type"] = "library",
            ["bom-ref"] = $"{package}@{version}",
            ["name"] = package,
            ["version"] = version,
            ["purl"] = $"pkg:nuget/{package}@{version}",
        }),
    }.ToJsonString();

    private static string Osv(string id, string package, string severity, string aliases = "[]")
    {
        var modified = DateTimeOffset.UtcNow.AddMinutes(-5).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);
        return new JsonObject
        {
            ["id"] = id,
            ["modified"] = modified,
            ["aliases"] = JsonNode.Parse(aliases),
            ["summary"] = $"Remote code execution in {package}",
            ["affected"] = new JsonArray(new JsonObject
            {
                ["package"] = new JsonObject { ["ecosystem"] = "NuGet", ["name"] = package },
                ["ranges"] = new JsonArray(new JsonObject { ["type"] = "ECOSYSTEM", ["events"] = JsonNode.Parse("""[{"introduced":"0"},{"fixed":"2.0.0"}]""") }),
            }),
            ["database_specific"] = new JsonObject { ["severity"] = severity },
        }.ToJsonString();
    }

    /// <summary>A product with one release whose SBOM lists <paramref name="package"/> at <paramref name="version"/>.</summary>
    private async Task<(Guid Product, Guid Release, string ExternalId)> ProductAsync(HttpClient admin, string name, string package, string version)
    {
        var product = await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/products"), new { externalId = Unique("app-"), name }), HttpStatusCode.Created);
        var manifest = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "releases", "lab-app-b101.json")))!;
        var externalId = Unique("rel-");
        manifest["releaseExternalId"] = externalId;
        var release = await Expect<Created>(await admin.PostAsync(U($"/api/v1/products/{product.Id}/releases"),
            new StringContent(manifest.ToJsonString(), Encoding.UTF8, "application/json")), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.Accepted, (await admin.PostAsync(U($"/api/v1/releases/{release.Id}/sbom-imports"),
            new StringContent(Sbom(package, version), Encoding.UTF8, "application/vnd.cyclonedx+json"))).StatusCode);
        await DrainAsync();
        return (product.Id, release.Id, externalId);
    }

    private async Task<Org> OrgAsync(string package, string version)
    {
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        var person = new Person(admin, await factory.SessionAsync(admin, tenant), $"{Unique("admin-")}@mail.test", Phone());
        var (product, release, externalId) = await ProductAsync(person.Client, Unique("Product "), package, version);
        return new(tenant, person, product, release, externalId);
    }

    private async Task<Person> MemberAsync(Guid tenant, string name, Role role)
    {
        var user = await factory.UserAsync(name);
        await factory.AddMemberAsync(tenant, user, role);
        return new(user, await factory.SessionAsync(user, tenant), $"{Unique(name + "-")}@mail.test", Phone());
    }

    /// <summary>The advisory arrives in the local mirror; then what the worker does every minute, until no job is left.</summary>
    private async Task PublishAsync(params (string Id, string Json)[] records)
    {
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"aftory-mirror-{Guid.NewGuid():N}")).FullName;
        foreach (var (id, json) in records)
        {
            await File.WriteAllTextAsync(Path.Combine(dir, $"{id}.json"), json);
        }

        var sync = new AdvisorySync(factory.Services.GetRequiredService<IServiceScopeFactory>(), new AdvisoryOptions { MirrorPath = dir },
            new AdvisoryTransport(new FakeOsvFeed()), factory.Services.GetRequiredService<IClock>(), NullLogger<AdvisorySync>.Instance);
        Assert.Equal(AdvisorySyncOutcome.Succeeded, (await sync.RunSourceAsync("mirror", CancellationToken.None)).Outcome);
        await factory.Services.GetRequiredService<AdvisoryCorrelationScheduler>().EnqueueDueAsync(CancellationToken.None);
        await DrainAsync();
    }

    /// <summary>Runs jobs and the outbox until nothing is due; retries in the test host wait milliseconds.</summary>
    private async Task DrainAsync()
    {
        var runner = factory.Services.GetRequiredService<JobRunner>();
        var outbox = factory.Services.GetRequiredService<OutboxDispatcher>();
        for (var idle = 0; idle < 3;)
        {
            if (await runner.RunDueAsync(50, CancellationToken.None) + await outbox.DispatchAsync(50, CancellationToken.None) > 0)
            {
                idle = 0;
            }
            else
            {
                idle++;
                await Task.Delay(30);
            }
        }
    }

    /// <summary>Makes the organisation's waiting jobs of a type due now, as if the minutes had passed.</summary>
    private async Task DueNowAsync(Guid tenant, string type)
    {
        await factory.ExecuteAsOwnerAsync($"UPDATE aftory.jobs SET run_after = now() - interval '1 second' WHERE tenant_id = '{tenant}' AND type = '{type}' AND state = 'queued'");
        await DrainAsync();
    }

    private async Task<long> CountAsync(string sql, Guid tenant)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("t", tenant);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    // ---- people, addresses, rules --------------------------------------------------------------------------------------

    [GeneratedRegex(@"\b(\d{6})\b")]
    private static partial Regex CodePattern();

    /// <summary>Adds and confirms an address with the code the fake relay or gateway received.</summary>
    private static async Task ConfirmAsync(Person person, string channel)
    {
        var address = channel == "email" ? person.Email : person.Phone;
        var added = await Expect<Contact>(await person.Client.PutAsJsonAsync(U($"/api/v1/me/alert-contacts/{channel}"), new { address }));
        Assert.True(added.CodePending);
        Assert.DoesNotContain(address, added.Hint, StringComparison.Ordinal);
        var text = channel == "email" ? FakeSmtpServer.Text(FakeSmtpServer.Instance.To(address)[^1]) : FakeSmsGateway.Instance.To(address)[^1].Text;
        var code = CodePattern().Match(text).Groups[1].Value;
        var confirmed = await Expect<Contact>(await person.Client.PostAsJsonAsync(U($"/api/v1/me/alert-contacts/{channel}/confirm"), new { code }));
        Assert.NotNull(confirmed.VerifiedAt);
    }

    private static async Task<Rule> RuleAsync(HttpClient admin, object body) =>
        await Expect<Rule>(await admin.PostAsJsonAsync(U("/api/v1/alert-rules"), body), HttpStatusCode.Created);

    private static async Task<Alert[]> AlertsAsync(HttpClient client, string state = "new,acknowledged,resolved") =>
        (await client.GetFromJsonAsync<AlertPage>(U($"/api/v1/security-alerts?state={state}")))!.Items;

    private static async Task<Detail> DetailAsync(HttpClient client, Guid id) => (await client.GetFromJsonAsync<Detail>(U($"/api/v1/security-alerts/{id}")))!;

    private static string Window(int hoursBefore, int hoursAfter, out string to)
    {
        var now = DateTimeOffset.UtcNow;
        to = now.AddHours(hoursAfter).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        return now.AddHours(-hoursBefore).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
    }

    private sealed record Named(Guid Id, string? Name);
    private sealed record ShiftRow(Named Person, DateTimeOffset From, DateTimeOffset? To, bool Substitute);
    private sealed record TeamRow(Guid Id, string Name, Named? Lead, Named[] Members, Named[] Products, ShiftRow[] Shifts, Named[] Substitutes, int OpenAlerts, int Unacknowledged, int Revision);
    private sealed record TeamList(TeamRow[] Items, Named[] ProductsWithoutTeam);
    private sealed record TeamAlert(Guid Id, string State, int Revision, Guid? OwnerId, Guid? TeamId, string? TeamName, Due[] Deadlines);
    private sealed record Due(string Step, DateTimeOffset DueAt, string State);
    private sealed record TeamEvent(string Kind, int Revision, Guid? Actor, Guid? TeamId, int? Step, string? Deadline, string? Note);
    private sealed record Coming(int Step, DateTimeOffset At, string[] People);
    private sealed record TeamAlertDetail(TeamAlert Alert, TeamEvent[] Events, Delivery[] Deliveries, Coming[] Upcoming);

    /// <summary>
    /// PSCP-146 and 147 (docs/101): the alert goes to the person on call of the team that owns the product, climbs step by step
    /// while nobody takes it, and starts again with the team it is handed over to, with the reason in the history.
    /// </summary>
    [Fact]
    public async Task An_alert_reaches_the_team_on_call_escalates_in_steps_and_can_be_handed_over_to_another_team()
    {
        var package = Unique("Acme.Team");
        var a = await OrgAsync(package, "1.2.0");
        var lead = await MemberAsync(a.Tenant, "lena", Role.SecurityManager);
        var first = await MemberAsync(a.Tenant, "bob", Role.Operator);
        var second = await MemberAsync(a.Tenant, "sue", Role.Operator);
        var dev = await MemberAsync(a.Tenant, "dan", Role.Operator);
        var viewer = await MemberAsync(a.Tenant, "vic", Role.Viewer);
        var admin = a.Admin.Client;
        Task<HttpResponseMessage> Create(object body, HttpClient? by = null) => (by ?? admin).PostAsJsonAsync(U("/api/v1/teams"), body);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-2)).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        object Psirt() => new
        {
            name = "PSIRT",
            leadId = lead.Id,
            memberIds = new[] { lead.Id, first.Id, second.Id },
            productIds = new[] { a.Product },
            rotation = new[] { first.Id, second.Id },
            shiftDays = 7,
            rotationStart = today,
            timeZone = "Europe/Warsaw",
        };
        var psirt = await Expect<TeamRow>(await Create(Psirt()), HttpStatusCode.Created);
        Assert.Equal((first.Id, second.Id), (psirt.Shifts[0].Person.Id, psirt.Shifts[1].Person.Id));
        var devs = await Expect<TeamRow>(await Create(new { name = "Development", memberIds = new[] { dev.Id }, rotation = new[] { dev.Id }, rotationStart = today }), HttpStatusCode.Created);

        Assert.Equal(HttpStatusCode.Forbidden, (await Create(Psirt(), lead.Client)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Create(Psirt())).StatusCode); // the name is taken
        Assert.Equal(HttpStatusCode.BadRequest, (await Create(new { name = "Other", memberIds = new[] { dev.Id }, productIds = new[] { a.Product } })).StatusCode); // one team per product
        Assert.Equal(HttpStatusCode.BadRequest, (await Create(new { name = "Other", memberIds = new[] { dev.Id }, rotation = new[] { first.Id } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Create(new { name = "Other", memberIds = new[] { Guid.NewGuid() } })).StatusCode);

        var step = new { afterMinutes = 15, responsibleTeam = true, reach = "lead" };
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(U("/api/v1/alert-rules"),
            new { name = "Wrong", responsibleTeam = true, channels = new[] { "in_app" }, escalation = new object[] { step, step } })).StatusCode);
        await RuleAsync(admin, new
        {
            name = "The team",
            minPriority = "normal",
            responsibleTeam = true,
            channels = new[] { "in_app" },
            escalation = new object[] { step, new { afterMinutes = 60, roles = new[] { "administrator" } } },
        });

        var osv = Unique("OSV-TEAM-");
        await PublishAsync((osv, Osv(osv, package, "CRITICAL")));
        var id = Assert.Single(await AlertsAsync(admin)).Id;
        async Task<TeamAlertDetail> Get(HttpClient? by = null) => (await (by ?? admin).GetFromJsonAsync<TeamAlertDetail>(U($"/api/v1/security-alerts/{id}")))!;
        var raised = await Get();
        Assert.Equal((psirt.Id, "PSIRT", "new"), (raised.Alert.TeamId!.Value, raised.Alert.TeamName, raised.Alert.State));
        Assert.Equal([(first.Id, "initial")], raised.Deliveries.Select(d => (d.UserId!.Value, d.Stage)));

        Assert.Equal([(1, 1), (2, 1)], raised.Upcoming.Select(u => (u.Step, u.People.Length)));
        Assert.Equal(45, Math.Round((raised.Upcoming[1].At - raised.Upcoming[0].At).TotalMinutes));

        // Nobody takes it: the lead hears first, then the administrators.
        await DueNowAsync(a.Tenant, "alerts.escalate");
        var climbed = await Get();
        Assert.Equal([1, 2], climbed.Events.Where(e => e.Kind == "escalated").Select(e => e.Step!.Value).Order());
        Assert.Contains(climbed.Deliveries, d => d.UserId == lead.Id && d.Stage == "escalation");
        Assert.Contains(climbed.Deliveries, d => d.UserId == a.Admin.Id && d.Stage == "escalation_2");
        Assert.Equal(3, climbed.Deliveries.Length);

        // Handing over: with a reason, to another team, by somebody who answers for alerts.
        Task<HttpResponseMessage> HandOver(HttpClient by, Guid team, string? note) => by.PostAsJsonAsync(U($"/api/v1/security-alerts/{id}/hand-over"), new { teamId = team, note });
        await Expect<Alert>(await first.Client.PostAsJsonAsync(U($"/api/v1/security-alerts/{id}/acknowledge"), new { takeOwnership = true }));
        Assert.Equal(HttpStatusCode.Forbidden, (await HandOver(viewer.Client, devs.Id, "x")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await HandOver(first.Client, devs.Id, " ")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await HandOver(first.Client, Guid.NewGuid(), "x")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await HandOver(first.Client, psirt.Id, "x")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await HandOver(first.Client, devs.Id, "The parser is theirs.")).StatusCode);
        var handed = await Get();
        Assert.Equal((devs.Id, "new", 2, (Guid?)null), (handed.Alert.TeamId!.Value, handed.Alert.State, handed.Alert.Revision, handed.Alert.OwnerId));
        var over = Assert.Single(handed.Events, e => e.Kind == "handed_over");
        Assert.Equal((first.Id, devs.Id, "The parser is theirs."), (over.Actor!.Value, over.TeamId!.Value, over.Note));
        Assert.Equal([dev.Id], handed.Deliveries.Where(d => d.Revision == 2).Select(d => d.UserId!.Value));

        // The new team has no lead, so its step reaches every member; the same evaluation again changes nothing.
        await DueNowAsync(a.Tenant, "alerts.escalate");
        Assert.Equal([(dev.Id, "escalation"), (dev.Id, "initial"), (a.Admin.Id, "escalation_2")],
            (await Get()).Deliveries.Where(d => d.Revision == 2).Select(d => (d.UserId!.Value, d.Stage)).OrderBy(d => d.Item1 == a.Admin.Id).ThenBy(d => d.Item2));
        var listed = (await admin.GetFromJsonAsync<TeamList>(U("/api/v1/teams")))!;
        Assert.Equal([("Development", 1, 1), ("PSIRT", 0, 0)], listed.Items.Select(t => (t.Name, t.OpenAlerts, t.Unacknowledged)));
        Assert.Empty(listed.ProductsWithoutTeam);
        Assert.Equal(id, Assert.Single((await admin.GetFromJsonAsync<AlertPage>(U($"/api/v1/security-alerts?teamId={devs.Id}")))!.Items).Id);
        Assert.Empty((await admin.GetFromJsonAsync<AlertPage>(U($"/api/v1/security-alerts?teamId={psirt.Id}")))!.Items);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync(U($"/api/v1/teams/{devs.Id}"))).StatusCode);

        // A member of the team says who stands in; somebody outside it cannot.
        var standIn = new { userId = lead.Id, from = DateTimeOffset.UtcNow.AddMinutes(-1), to = DateTimeOffset.UtcNow.AddDays(1) };
        Assert.Equal(HttpStatusCode.BadRequest, (await dev.Client.PostAsJsonAsync(U($"/api/v1/teams/{psirt.Id}/substitutes"), standIn)).StatusCode);
        var replaced = await Expect<TeamRow>(await second.Client.PostAsJsonAsync(U($"/api/v1/teams/{psirt.Id}/substitutes"), standIn));
        Assert.Equal((lead.Id, true), (replaced.Shifts[0].Person.Id, replaced.Shifts[0].Substitute));
        Assert.Equal(HttpStatusCode.NoContent, (await second.Client.DeleteAsync(U($"/api/v1/teams/{psirt.Id}/substitutes/{Assert.Single(replaced.Substitutes).Id}"))).StatusCode);
        Assert.Equal(first.Id, (await viewer.Client.GetFromJsonAsync<TeamList>(U("/api/v1/teams")))!.Items.Single(t => t.Id == psirt.Id).Shifts[0].Person.Id);

        // Another organisation sees none of it and cannot name these teams.
        var b = await OrgAsync(Unique("Acme.Else"), "1.0.0");
        Assert.Empty((await b.Admin.Client.GetFromJsonAsync<TeamList>(U("/api/v1/teams")))!.Items);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Admin.Client.PutAsJsonAsync(U($"/api/v1/teams/{psirt.Id}"), new { name = "Mine" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Admin.Client.PostAsJsonAsync(U("/api/v1/alert-rules"),
            new { name = "Theirs", teamIds = new[] { psirt.Id }, channels = new[] { "in_app" } })).StatusCode);
    }

    /// <summary>PSCP-194: two people saving at the same moment from the same revision cannot overwrite each other: one is told to load it again.</summary>
    [Fact]
    public async Task Only_one_of_many_simultaneous_changes_of_a_team_is_kept()
    {
        var a = await OrgAsync(Unique("Acme.Once"), "1.0.0");
        var admin = a.Admin.Client;
        var team = await Expect<TeamRow>(await admin.PostAsJsonAsync(U("/api/v1/teams"), new { name = "Once", memberIds = new[] { a.Admin.Id } }), HttpStatusCode.Created);

        var answers = await Task.WhenAll(Enumerable.Range(0, 12).Select(i =>
            admin.PutAsJsonAsync(U($"/api/v1/teams/{team.Id}"), new { name = $"Once {i}", memberIds = new[] { a.Admin.Id }, revision = 1 })));

        Assert.Single(answers, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(11, answers.Count(r => r.StatusCode == HttpStatusCode.Conflict));
    }

    /// <summary>
    /// PSCP-149 (docs/104 §3.5): the rules run for the whole organisation, a person whose access is limited to other products
    /// gets nothing and the history says so, and an alert that nobody chosen may see goes to those who answer for security.
    /// </summary>
    [Fact]
    public async Task An_alert_skips_people_limited_to_other_products_and_says_so()
    {
        var package = Unique("Acme.Limit");
        var a = await OrgAsync(package, "1.2.0");
        var admin = a.Admin.Client;
        var (other, _, _) = await ProductAsync(admin, Unique("Other "), Unique("Acme.Quiet"), "1.0.0");
        var sees = await MemberAsync(a.Tenant, "sam", Role.Operator);
        var limited = await MemberAsync(a.Tenant, "lia", Role.Operator);
        var later = await MemberAsync(a.Tenant, "leo", Role.Operator);
        async Task Limit(Person person, Guid product) =>
            Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync(U($"/api/v1/tenant/members/{person.Id}/products"), new { productIds = new[] { product } })).StatusCode);
        await Limit(sees, a.Product);
        await Limit(limited, other);
        await ConfirmAsync(later, "email");
        var everybody = new[] { sees.Id, limited.Id, later.Id };
        var rule = await RuleAsync(admin, new { name = "Operators", minPriority = "normal", userIds = everybody, channels = new[] { "in_app", "email" } });

        var osv = Unique("OSV-LIMIT-");
        await PublishAsync((osv, Osv(osv, package, "CRITICAL")));
        var id = Assert.Single(await AlertsAsync(admin)).Id;
        var detail = await DetailAsync(admin, id);
        Assert.Equal("outside_products", Assert.Single(detail.Deliveries, d => d.UserId == limited.Id && d.Channel == "in_app").Status);
        Assert.Contains(detail.Deliveries, d => d.UserId == sees.Id && d.Channel == "in_app" && d.Status == "sent");
        Assert.DoesNotContain(detail.Deliveries, d => d.UserId == limited.Id && d.Status == "sent");
        Assert.DoesNotContain(detail.Deliveries, d => d.UserId == a.Admin.Id); // somebody chosen sees it, so nobody steps in
        Assert.Empty(await AlertsAsync(limited.Client));
        Assert.Equal(HttpStatusCode.NotFound, (await limited.Client.GetAsync(U($"/api/v1/security-alerts/{id}"))).StatusCode);
        Assert.Equal(id, Assert.Single(await AlertsAsync(sees.Client)).Id);

        // Only people who may not see the product are chosen: the administrator steps in instead of silence.
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync(U($"/api/v1/alert-rules/{rule.Id}"))).StatusCode);
        await RuleAsync(admin, new { name = "Lia", minPriority = "normal", userIds = new[] { limited.Id }, channels = new[] { "in_app" } });
        var (_, _, _) = await ProductAsync(admin, Unique("Third "), package + ".More", "1.2.0");
        var second = Unique("OSV-LIMIT-");
        await PublishAsync((second, Osv(second, package + ".More", "CRITICAL")));
        var raised = await DetailAsync(admin, (await AlertsAsync(admin)).Single(x => x.Id != id).Id);
        Assert.Equal([("outside_products", limited.Id), ("sent", a.Admin.Id)], raised.Deliveries.Select(d => (d.Status, d.UserId!.Value)).OrderBy(d => d.Status, StringComparer.Ordinal));
    }

    private sealed record CustomersRow(int Affected, int Undecided, int Total);
    private sealed record CountedAlert(Guid Id, string VulnerabilityId, string Priority, string State, CustomersRow? Customers);
    private sealed record CountedPage(CountedAlert[] Items);
    private sealed record CountedDetail(CountedAlert Alert);

    /// <summary>
    /// PSCP-172 (docs/113): an alert says how many customers it concerns, and one that concerns nobody any more stands below
    /// those that do, also when its priority is higher. Missing evidence counts as undecided, never as nobody.
    /// </summary>
    [Fact]
    public async Task An_alert_counts_its_customers_and_one_that_concerns_nobody_stands_last()
    {
        var urgent = Unique("Acme.Empty");
        var plain = Unique("Acme.Used");
        var a = await OrgAsync(urgent, "1.2.0");
        var admin = a.Admin.Client;
        var (used, _, _) = await ProductAsync(admin, Unique("Used "), plain, "1.2.0");
        var (first, second) = (Unique("OSV-NOBODY-"), Unique("OSV-USED-"));
        await PublishAsync((first, Osv(first, urgent, "CRITICAL")), (second, Osv(second, plain, "MODERATE")));
        async Task<CountedAlert[]> List(HttpClient by) => (await by.GetFromJsonAsync<CountedPage>(U("/api/v1/security-alerts")))!.Items;

        // Nobody has either product yet, so only the priority speaks.
        Assert.Equal([(first, 0), (second, 0)], (await List(admin)).Select(x => (x.VulnerabilityId, x.Customers!.Total)));

        // Two installations at one customer and nothing measured: one customer, undecided.
        var customer = await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "north", name = "North" }), HttpStatusCode.Created);
        foreach (var externalId in new[] { "north-prod", "north-test" })
        {
            await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/installations"),
                new { externalId, customerId = customer.Id, productId = used, environment = "production" }), HttpStatusCode.Created);
        }

        var items = await List(admin);
        Assert.Equal([second, first], items.Select(x => x.VulnerabilityId));
        Assert.Equal(new CustomersRow(0, 1, 1), items[0].Customers);
        Assert.Equal(new CustomersRow(0, 0, 0), items[1].Customers);

        // A closed alert is not counted in the list, but its page still says it.
        await Expect<Alert>(await admin.PostAsJsonAsync(U($"/api/v1/security-alerts/{items[1].Id}/resolve"), new { note = "No customer has it." }));
        var closed = Assert.Single((await admin.GetFromJsonAsync<CountedPage>(U("/api/v1/security-alerts?state=resolved")))!.Items);
        Assert.Null(closed.Customers);
        Assert.Equal(0, (await admin.GetFromJsonAsync<CountedDetail>(U($"/api/v1/security-alerts/{closed.Id}")))!.Alert.Customers!.Total);

        // Customers of another organisation never enter the count.
        var b = await OrgAsync(plain, "1.2.0");
        await PublishAsync((second, Osv(second, plain, "MODERATE")));
        Assert.All(await List(b.Admin.Client), x => Assert.Equal(0, x.Customers!.Total));
    }

    private sealed record FlowRow(Guid Id, string Name, bool Enabled, int Revision, int RunsIn30Days);
    private sealed record FlowPage(FlowRow[] Items);
    private sealed record FlowOutcome(string Kind, string Outcome, int People, string? Reason);
    private sealed record FlowRunRow(string Trigger, Guid AlertId, FlowOutcome[] Results);
    private sealed record FlowRuns(FlowRunRow[] Items);
    private sealed record FlowPreview(int EventsIn30Days);

    [Fact]
    public async Task A_flow_does_its_actions_once_per_event_in_order_and_keeps_what_came_of_them()
    {
        var package = Unique("Acme.Flow");
        var a = await OrgAsync(package, "1.2.0");
        var manager = await MemberAsync(a.Tenant, "lena", Role.SecurityManager);
        var dev = await MemberAsync(a.Tenant, "dan", Role.Operator);
        var admin = a.Admin.Client;
        var team = await Expect<TeamRow>(await admin.PostAsJsonAsync(U("/api/v1/teams"), new { name = "Development", memberIds = new[] { dev.Id }, rotation = new[] { dev.Id } }), HttpStatusCode.Created);
        var hookPath = FakeWebhookReceiver.NewPath();
        var hook = (await Expect<Hook>(await admin.PostAsJsonAsync(U("/api/v1/webhooks"),
            new { name = "Build system", url = $"https://{FakeWebhookReceiver.Host}{hookPath}", format = "generic", topics = new[] { "reports" } }), HttpStatusCode.Created)).Webhook;
        var body = new
        {
            name = "Urgent goes to development",
            triggers = new[] { "raised" },
            minPriority = "immediate",
            actions = new object[]
            {
                new { kind = "notify", userIds = new[] { manager.Id } },
                new { kind = "hand_over", teamId = team.Id },
                new { kind = "webhook", webhookId = hook.Id },
                new { kind = "propose_notice" },
            },
        };
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.Client.PostAsJsonAsync(U("/api/v1/alert-flows"), body)).StatusCode);
        foreach (var wrong in new object[]
        {
            new { name = "x", triggers = new[] { "handed_over" }, actions = new[] { new { kind = "propose_notice" } } },
            new { name = "x", triggers = new[] { "raised" }, actions = Array.Empty<object>() },
            new { name = "x", triggers = new[] { "raised" }, actions = new[] { new { kind = "reboot" } } },
            new { name = "x", triggers = new[] { "raised" }, actions = new[] { new { kind = "notify" } } },
            new { name = "x", triggers = new[] { "raised" }, actions = new[] { new { kind = "hand_over", teamId = Guid.NewGuid() } } },
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(U("/api/v1/alert-flows"), wrong)).StatusCode);
        }

        var flow = await Expect<FlowRow>(await admin.PostAsJsonAsync(U("/api/v1/alert-flows"), body), HttpStatusCode.Created);
        var osv = Unique("OSV-FLOW-");
        await PublishAsync((osv, Osv(osv, package, "CRITICAL")));
        await DrainAsync();
        var id = Assert.Single(await AlertsAsync(admin)).Id;
        async Task<TeamAlertDetail> Get() => (await admin.GetFromJsonAsync<TeamAlertDetail>(U($"/api/v1/security-alerts/{id}")))!;

        var alert = await Get();
        Assert.Equal((team.Id, 2), (alert.Alert.TeamId!.Value, alert.Alert.Revision));
        Assert.Equal("Urgent goes to development", Assert.Single(alert.Events, e => e.Kind == "handed_over" && e.Actor is null).Note);
        Assert.Contains(alert.Deliveries, d => d.UserId == manager.Id && d.Stage.StartsWith("flow_", StringComparison.Ordinal));
        Assert.Contains(alert.Deliveries, d => d.UserId == dev.Id && d.Stage == "initial");
        var run = Assert.Single((await manager.Client.GetFromJsonAsync<FlowRuns>(U($"/api/v1/alert-flows/{flow.Id}/runs")))!.Items);
        Assert.Equal((id, "raised"), (run.AlertId, run.Trigger));
        Assert.Equal([("notify", "done", 1), ("hand_over", "done", 1), ("webhook", "done", 0), ("propose_notice", "done", 0)], run.Results.Select(r => (r.Kind, r.Outcome, r.People)));
        // The webhook listens to reports only, and still gets what the flow sends it, without names or identifiers.
        var sent = Assert.Single(FakeWebhookReceiver.Instance.For(hookPath));
        Assert.DoesNotContain(package, sent.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(osv, sent.Body, StringComparison.Ordinal);

        // The same job again does nothing; a team a flow uses stays; a preview counts what already happened.
        await factory.ExecuteAsOwnerAsync($"UPDATE aftory.jobs SET state = 'queued', attempts = 0, run_after = now() - interval '1 second' WHERE tenant_id = '{a.Tenant}' AND type = 'flows.run'");
        await DrainAsync();
        Assert.Equal(1, Assert.Single((await admin.GetFromJsonAsync<FlowPage>(U("/api/v1/alert-flows")))!.Items).RunsIn30Days);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync(U($"/api/v1/teams/{team.Id}"))).StatusCode);
        Assert.Equal(1, (await Expect<FlowPreview>(await admin.PostAsJsonAsync(U("/api/v1/alert-flows/preview"), new { triggers = new[] { "raised", "resolved" } }))).EventsIn30Days);
        Assert.Equal(0, (await Expect<FlowPreview>(await admin.PostAsJsonAsync(U("/api/v1/alert-flows/preview"), new { triggers = new[] { "raised" }, onlyKev = true }))).EventsIn30Days);

        // Switched off, it does nothing more.
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync(U($"/api/v1/alert-flows/{flow.Id}"), new { enabled = false, revision = flow.Revision })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(U($"/api/v1/alert-flows/{flow.Id}"), new { enabled = true, revision = flow.Revision })).StatusCode);
        var second = Unique("OSV-FLOW-");
        await PublishAsync((second, Osv(second, package, "CRITICAL")));
        await DrainAsync();
        Assert.Single((await admin.GetFromJsonAsync<FlowRuns>(U($"/api/v1/alert-flows/{flow.Id}/runs")))!.Items);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync(U($"/api/v1/alert-flows/{flow.Id}"))).StatusCode);
    }

    [Fact]
    public async Task Response_times_warn_whoever_answers_before_and_after_a_deadline_once_and_stop_when_the_step_is_done()
    {
        var package = Unique("Acme.Due");
        var a = await OrgAsync(package, "1.2.0");
        var lead = await MemberAsync(a.Tenant, "lena", Role.SecurityManager);
        var first = await MemberAsync(a.Tenant, "bob", Role.Operator);
        var admin = a.Admin.Client;
        await Expect<TeamRow>(await admin.PostAsJsonAsync(U("/api/v1/teams"), new
        {
            name = "PSIRT",
            leadId = lead.Id,
            memberIds = new[] { lead.Id, first.Id },
            productIds = new[] { a.Product },
            rotation = new[] { first.Id },
            rotationStart = "2026-01-01",
        }), HttpStatusCode.Created);
        var osv = Unique("OSV-DUE-");
        await PublishAsync((osv, Osv(osv, package, "CRITICAL")));
        var id = Assert.Single(await AlertsAsync(admin)).Id;
        async Task<TeamAlertDetail> Get() => (await admin.GetFromJsonAsync<TeamAlertDetail>(U($"/api/v1/security-alerts/{id}")))!;
        Task<HttpResponseMessage> Set(HttpClient by, int revision, params object[] items) => by.PutAsJsonAsync(U("/api/v1/response-targets"), new { items, revision });

        // Nothing is measured until the organisation says so.
        Assert.Empty((await Get()).Alert.Deadlines);
        await SweepAsync(a.Tenant);
        Assert.Empty((await Get()).Deliveries);
        var immediate = new { priority = "immediate", acknowledgeHours = 4, assessHours = 24, closeHours = 168 };
        Assert.Equal(HttpStatusCode.Forbidden, (await Set(lead.Client, 0, immediate)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Set(admin, 0, new { priority = "immediate", acknowledgeHours = 24, assessHours = 4 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Set(admin, 0, immediate, immediate)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Set(admin, 0, immediate)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Set(admin, 0, immediate)).StatusCode);
        Assert.Equal([("acknowledge", "on_time"), ("assess", "on_time"), ("close", "on_time")], (await Get()).Alert.Deadlines.Select(d => (d.Step, d.State)));

        // The clock runs on: three and a half of the four hours are gone. The person on call hears it once.
        await AgeAsync(a.Tenant, 3.5);
        await SweepAsync(a.Tenant);
        await SweepAsync(a.Tenant);
        var near = await Get();
        Assert.Equal((first.Id, "near_acknowledge", "in_app"), Assert.Single(near.Deliveries.Select(d => (d.UserId!.Value, d.Stage, d.Channel))));
        Assert.Equal("acknowledge", Assert.Single(near.Events, e => e.Kind == "deadline_near").Deadline);

        // Missed: the lead hears it. Acknowledging in the end stops that deadline, not the next ones.
        await AgeAsync(a.Tenant, 1);
        await SweepAsync(a.Tenant);
        Assert.Contains((await Get()).Deliveries, d => d.UserId == lead.Id && d.Stage == "missed_acknowledge");
        await Expect<Alert>(await first.Client.PostAsJsonAsync(U($"/api/v1/security-alerts/{id}/acknowledge"), new { takeOwnership = true }));
        Assert.Equal(["done", "on_time", "on_time"], (await Get()).Alert.Deadlines.Select(d => d.State));
        await AgeAsync(a.Tenant, 30);
        await SweepAsync(a.Tenant);
        var late = await Get();
        Assert.Equal([first.Id, lead.Id], late.Deliveries.Where(d => d.Stage == "missed_assess").Select(d => d.UserId!.Value).OrderBy(u => u == lead.Id));
        Assert.Equal(["missed", "on_time"], late.Alert.Deadlines.Skip(1).Select(d => d.State));

        // An organisation that only now sets its times: what had passed before is marked, nobody gets a message about it.
        var before = late.Deliveries.Length;
        await AgeAsync(a.Tenant, 200);
        Assert.Equal(HttpStatusCode.OK, (await Set(admin, 1, immediate)).StatusCode);
        await SweepAsync(a.Tenant);
        var marked = await Get();
        Assert.Contains(marked.Events, e => e.Kind == "deadline_missed" && e.Deadline == "close");
        Assert.Equal(before, marked.Deliveries.Length);
        Assert.Equal(HttpStatusCode.OK, (await Set(admin, 2)).StatusCode);
        Assert.Empty((await Get()).Alert.Deadlines);
    }

    private async Task SweepAsync(Guid tenant)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantScope>().Enter(tenant);
        await scope.ServiceProvider.GetRequiredService<AlertDeadlineMonitor>().RunAsync(CancellationToken.None);
    }

    /// <summary>Lets the alerts of the organisation, and its response times, be older by so many hours.</summary>
    private Task AgeAsync(Guid tenant, double hours) => factory.ExecuteAsOwnerAsync(FormattableString.Invariant(
        $"UPDATE aftory.security_alerts SET clock_from = clock_from - interval '{hours} hours', waiting_since = waiting_since - interval '{hours} hours' WHERE tenant_id = '{tenant}'; UPDATE aftory.response_targets SET updated_at = updated_at - interval '{hours} hours' WHERE tenant_id = '{tenant}'"));

    [Fact]
    public async Task T_VI_04_a_critical_advisory_at_night_reaches_the_chosen_people_on_their_channels_once_and_nobody_else()
    {
        var package = Unique("Acme.Parser");
        var a = await OrgAsync(package, "1.2.0");
        var bob = await MemberAsync(a.Tenant, "bob", Role.SecurityManager);
        var carol = await MemberAsync(a.Tenant, "carol", Role.Viewer);
        var erin = await MemberAsync(a.Tenant, "erin", Role.Operator);
        var (otherProduct, _, _) = await ProductAsync(a.Admin.Client, "Other product", Unique("Clean.Lib"), "1.0.0");
        await ConfirmAsync(bob, "email");
        await ConfirmAsync(bob, "sms");
        await ConfirmAsync(carol, "email");
        await ConfirmAsync(erin, "email");

        // Another organisation with the same vulnerable package and its own on-call person.
        var b = await OrgAsync(package, "1.0.0");
        await ConfirmAsync(b.Admin, "email");
        await RuleAsync(b.Admin.Client, new { name = "B on call", roles = new[] { "administrator" }, channels = new[] { "in_app", "email" } });

        // Webhook endpoint for Teams-like delivery, subscribed to security alerts.
        var hookPath = FakeWebhookReceiver.NewPath();
        var hook = (await Expect<Hook>(await a.Admin.Client.PostAsJsonAsync(U("/api/v1/webhooks"),
            new { name = "SOC channel", url = $"https://{FakeWebhookReceiver.Host}{hookPath}", format = "teams", language = "en", topics = new[] { "vulnerabilities" } }),
            HttpStatusCode.Created)).Webhook;

        // It is night: the quiet window holds now. Immediate alerts are never held.
        var from = Window(2, 2, out var to);
        await RuleAsync(a.Admin.Client, new
        {
            name = "Night duty",
            minPriority = "immediate",
            roles = new[] { "security-manager" },
            userIds = new[] { a.Admin.Id },
            channels = new[] { "in_app", "email", "sms", "webhook" },
            quietFrom = from,
            quietTo = to,
            timeZone = "UTC",
        });
        // Overlaps with the first for Bob: he still gets one email.
        await RuleAsync(a.Admin.Client, new { name = "Security team mail", minPriority = "high", userIds = new[] { bob.Id }, channels = new[] { "email" } });
        // Carol has no confirmed number: her SMS falls back to email.
        await RuleAsync(a.Admin.Client, new { name = "Carol SMS", userIds = new[] { carol.Id }, channels = new[] { "sms" }, fallback = "email" });
        // Erin follows another product only.
        await RuleAsync(a.Admin.Client, new { name = "Other product", productIds = new[] { otherProduct }, userIds = new[] { erin.Id }, channels = new[] { "email" } });

        // The mail server is shared with tests that run at the same time: only what went to the people of this test counts.
        var people = new[] { a.Admin, b.Admin, bob, carol, erin };
        List<string> Mails() => [.. people.SelectMany(p => FakeSmtpServer.Instance.To(p.Email)).Select(FakeSmtpServer.Text)];
        var before = people.ToDictionary(p => p.Email, p => FakeSmtpServer.Instance.To(p.Email).Count);
        var id = Unique("OSV-ALERT-");
        await PublishAsync((id, Osv(id, package, "CRITICAL")));

        var alert = Assert.Single(await AlertsAsync(a.Admin.Client));
        Assert.Equal(("immediate", "new", a.Product, 1), (alert.Priority, alert.State, alert.ProductId, alert.Releases));
        Assert.Contains("severity_critical", alert.PriorityReasons);
        var detail = await DetailAsync(a.Admin.Client, alert.Id);
        Assert.Equal("raised", Assert.Single(detail.Events).Kind);
        Assert.Equal(a.ReleaseExternalId, Assert.Single(detail.Scope).ReleaseExternalId);

        Delivery[] Of(Person p) => [.. detail.Deliveries.Where(d => d.UserId == p.Id)];
        // Bob: in the app, one email (two rules), SMS. Nothing held for quiet hours.
        Assert.Equal(["email:sent", "in_app:sent", "sms:sent"], Of(bob).Select(d => $"{d.Channel}:{d.Status}").Order().ToArray());
        // The administrator has no confirmed email: said so, nothing pretended.
        Assert.Contains(Of(a.Admin), d => d.Channel == "email" && d.Status == "unavailable" && d.LastError!.Contains("No confirmed address", StringComparison.Ordinal));
        // Carol: SMS unavailable, email sent instead.
        var carolSms = Assert.Single(Of(carol), d => d.Channel == "sms");
        Assert.Equal("unavailable", carolSms.Status);
        Assert.Equal(carolSms.Id, Assert.Single(Of(carol), d => d.Channel == "email" && d.Status == "sent").FallbackFor);
        Assert.Empty(Of(erin));
        Assert.DoesNotContain(detail.Deliveries, d => d.Status == "deferred");
        Assert.Equal("sent", Assert.Single(detail.Deliveries, d => d.Channel == "webhook").Status);
        Assert.Equal(hook.Id, Assert.Single(detail.Deliveries, d => d.Channel == "webhook").WebhookEndpointId);

        // What actually left: one email each for Bob and Carol, one SMS for Bob, none for Erin; the other organisation's
        // person got only their own organisation's alert.
        Assert.Single(FakeSmtpServer.Instance.To(bob.Email).Skip(1)); // the first one was the confirmation code
        Assert.Single(FakeSmtpServer.Instance.To(carol.Email).Skip(1));
        Assert.Single(FakeSmsGateway.Instance.To(bob.Phone).Skip(1));
        Assert.Single(FakeSmtpServer.Instance.To(erin.Email)); // only the code
        Assert.Single(FakeSmtpServer.Instance.To(b.Admin.Email).Skip(1));
        var bAlert = Assert.Single(await AlertsAsync(b.Admin.Client));
        Assert.NotEqual(alert.Id, bAlert.Id);
        Assert.Equal(b.Product, bAlert.ProductId);
        Assert.Equal(FakeSmsGateway.Authorization, FakeSmsGateway.Instance.To(bob.Phone)[^1].Authorization);

        // Nothing about the product, release, component, vulnerability or organisation in what left; the link needs a sign-in.
        var sent = people.SelectMany(p => FakeSmtpServer.Instance.To(p.Email).Skip(before[p.Email])).Select(FakeSmtpServer.Text)
            .Concat([FakeSmsGateway.Instance.To(bob.Phone)[^1].Text])
            .Concat(FakeWebhookReceiver.Instance.For(hookPath).Select(r => r.Body)).ToList();
        Assert.True(sent.Count >= 4);
        foreach (var secret in new[] { package, id, alert.VulnerabilityId, alert.ProductName, a.ReleaseExternalId, a.Tenant.ToString(), "Remote code execution" })
        {
            Assert.All(sent, s => Assert.DoesNotContain(secret, s, StringComparison.OrdinalIgnoreCase));
        }

        Assert.All(sent, s => Assert.Contains($"/security-alerts/{(s.Contains(bAlert.Id.ToString(), StringComparison.Ordinal) ? bAlert.Id : alert.Id)}", s,
            StringComparison.Ordinal));
        Assert.NotNull(JsonNode.Parse(Assert.Single(FakeWebhookReceiver.Instance.For(hookPath)).Body));

        // Replaying everything (a full correlation, a second evaluation) tells nobody again.
        var deliveries = await CountAsync("SELECT count(*) FROM aftory.alert_deliveries WHERE tenant_id = @t", a.Tenant);
        var mails = Mails().Count;
        await factory.InTenantAsync(a.Tenant, async sp =>
        {
            await sp.GetRequiredService<AdvisoryMonitoring>().RequestFullAsync(CancellationToken.None);
            return 0;
        });
        await factory.Services.GetRequiredService<AdvisoryCorrelationScheduler>().EnqueueDueAsync(CancellationToken.None);
        await DrainAsync();
        Assert.Equal(deliveries, await CountAsync("SELECT count(*) FROM aftory.alert_deliveries WHERE tenant_id = @t", a.Tenant));
        Assert.Equal(mails, Mails().Count);
        Assert.Equal(1, (await DetailAsync(a.Admin.Client, alert.Id)).Alert.Revision);
    }

    [Fact]
    public async Task T_VI_04_retries_failures_quiet_hours_acknowledgement_and_escalation()
    {
        var package = Unique("Acme.Codec");
        var a = await OrgAsync(package, "1.0.0");
        var sm = await MemberAsync(a.Tenant, "sam", Role.SecurityManager);
        var op = await MemberAsync(a.Tenant, "olga", Role.Operator);
        await ConfirmAsync(sm, "email");
        await ConfirmAsync(sm, "sms");
        await ConfirmAsync(op, "email");
        await ConfirmAsync(a.Admin, "email");

        // The gateway is busy twice, then accepts; the relay refuses the operator's mailbox for good.
        FakeSmsGateway.Instance.Answer(sm.Phone, HttpStatusCode.ServiceUnavailable, HttpStatusCode.ServiceUnavailable);
        FakeSmtpServer.Instance.Refused[op.Email] = true;
        await RuleAsync(a.Admin.Client, new
        {
            name = "On call",
            minPriority = "high",
            roles = new[] { "security-manager", "operator" },
            channels = new[] { "in_app", "email", "sms" },
            fallback = "in_app",
            escalation = new[] { new { afterMinutes = 15, roles = new[] { "administrator" } } },
        });
        // High alerts wait for the morning on email and SMS.
        var from = Window(1, 3, out var to);
        await RuleAsync(a.Admin.Client, new { name = "Quiet", minPriority = "high", userIds = new[] { a.Admin.Id }, channels = new[] { "email" }, quietFrom = from, quietTo = to });

        var immediate = Unique("OSV-CRIT-");
        var high = Unique("OSV-HIGH-");
        var package2 = Unique("Acme.Other");
        var (product2, _, _) = await ProductAsync(a.Admin.Client, "Second", package2, "1.0.0");
        await PublishAsync((immediate, Osv(immediate, package, "CRITICAL")), (high, Osv(high, package2, "HIGH")));

        var alerts = await AlertsAsync(a.Admin.Client);
        Assert.Equal(["immediate", "high"], alerts.Select(x => x.Priority).ToArray());
        var crit = alerts[0];
        var hi = alerts[1];
        Assert.Equal(product2, hi.ProductId);

        var critDetail = await DetailAsync(a.Admin.Client, crit.Id);
        // Both alerts went to the same number; the two refusals were retried, and each message went out once.
        var hiDetail0 = await DetailAsync(a.Admin.Client, hi.Id);
        var texts = critDetail.Deliveries.Concat(hiDetail0.Deliveries).Where(d => d.UserId == sm.Id && d.Channel == "sms").ToList();
        Assert.Equal(2, texts.Count);
        Assert.All(texts, d => Assert.Equal("sent", d.Status));
        Assert.Equal(4, texts.Sum(d => d.Attempts));
        Assert.Equal(2, FakeSmsGateway.Instance.To(sm.Phone).Count - 1);
        var refused = Assert.Single(critDetail.Deliveries, d => d.UserId == op.Id && d.Channel == "email");
        Assert.Equal(("failed", 1), (refused.Status, refused.Attempts));
        Assert.Contains("550", refused.LastError, StringComparison.Ordinal);
        // The operator's in-app alert already exists, so the fallback adds nothing twice.
        Assert.Single(critDetail.Deliveries, d => d.UserId == op.Id && d.Channel == "in_app");

        // The high alert's email to the administrator waits for the end of the quiet window.
        var waiting = Assert.Single((await DetailAsync(a.Admin.Client, hi.Id)).Deliveries, d => d.UserId == a.Admin.Id && d.Channel == "email" && d.Stage == "initial");
        Assert.Equal("deferred", waiting.Status);
        Assert.True(waiting.NotBefore > DateTimeOffset.UtcNow.AddHours(2));

        // The operator acknowledges the high alert and takes it before its escalation is due.
        await Expect<Alert>(await op.Client.PostAsJsonAsync(U($"/api/v1/security-alerts/{hi.Id}/acknowledge"), new { takeOwnership = true }));

        // Nobody acknowledges the critical one: after 15 minutes the administrators hear about it; the high one escalates to nobody.
        var adminMails = FakeSmtpServer.Instance.To(a.Admin.Email).Count;
        await DueNowAsync(a.Tenant, "alerts.escalate");
        critDetail = await DetailAsync(a.Admin.Client, crit.Id);
        Assert.Contains(critDetail.Events, e => e.Kind == "escalated");
        Assert.Contains(critDetail.Deliveries, d => d.Stage == "escalation" && d.UserId == a.Admin.Id && d.Channel == "email" && d.Status == "sent");
        Assert.Equal(adminMails + 1, FakeSmtpServer.Instance.To(a.Admin.Email).Count);
        Assert.Contains("Nobody has acknowledged it yet", FakeSmtpServer.Text(FakeSmtpServer.Instance.To(a.Admin.Email)[^1]), StringComparison.Ordinal);
        // Running it again does not escalate twice.
        await factory.ExecuteAsOwnerAsync($"UPDATE aftory.jobs SET state = 'queued', run_after = now() WHERE tenant_id = '{a.Tenant}' AND type = 'alerts.escalate'");
        await DrainAsync();
        Assert.Single((await DetailAsync(a.Admin.Client, crit.Id)).Events, e => e.Kind == "escalated");

        // The held email is not sent in the morning: the alert was acknowledged meanwhile.
        await DueNowAsync(a.Tenant, "alert.deliver");
        var hiDetail = await DetailAsync(a.Admin.Client, hi.Id);
        Assert.Equal(("acknowledged", op.Id), (hiDetail.Alert.State, hiDetail.Alert.OwnerId));
        Assert.DoesNotContain(hiDetail.Events, e => e.Kind == "escalated");
        Assert.Equal("cancelled", Assert.Single(hiDetail.Deliveries, d => d.Id == waiting.Id).Status);
        Assert.Equal(["acknowledged", "owner", "raised"], hiDetail.Events.Select(e => e.Kind).Order().ToArray());

        // A viewer cannot acknowledge; an operator cannot close; a Security Manager closes with a note.
        var viewer = await MemberAsync(a.Tenant, "vic", Role.Viewer);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.Client.PostAsJsonAsync(U($"/api/v1/security-alerts/{crit.Id}/acknowledge"), new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await op.Client.PostAsJsonAsync(U($"/api/v1/security-alerts/{crit.Id}/resolve"), new { note = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await sm.Client.PostAsJsonAsync(U($"/api/v1/security-alerts/{crit.Id}/resolve"), new { note = " " })).StatusCode);
        var closed = await Expect<Alert>(await sm.Client.PostAsJsonAsync(U($"/api/v1/security-alerts/{crit.Id}/resolve"), new { note = "Component removed in the hotfix" }));
        Assert.Equal(("resolved", "by_person"), (closed.State, closed.ResolvedReason));

        // The match is still open, so the next evaluation opens it again and tells people again: a person's closing does
        // not hide a live match.
        await factory.InTenantAsync(a.Tenant, async sp =>
        {
            await sp.GetRequiredService<Aftory.Infrastructure.Alerts.AlertTrigger>().QueueAsync(CancellationToken.None);
            await sp.GetRequiredService<Aftory.Infrastructure.Persistence.AftoryDbContext>().SaveChangesAsync();
            return 0;
        });
        await DrainAsync();
        var reopened = await DetailAsync(a.Admin.Client, crit.Id);
        Assert.Equal(("new", 2), (reopened.Alert.State, reopened.Alert.Revision));
        Assert.Contains(reopened.Events, e => e.Kind == "reopened" && e.Revision == 2);
        Assert.Contains(reopened.Deliveries, d => d.Revision == 2 && d.UserId == sm.Id && d.Channel == "email" && d.Status == "sent");

        // The channel counts the status page shows.
        var status = (await a.Admin.Client.GetFromJsonAsync<Status>(U("/api/v1/alerting")))!;
        Assert.True(status.Channels.Single(c => c.Channel == "email").Failed >= 1);
        Assert.Equal(1, status.Open["immediate"]);
    }

    [Fact]
    public async Task T_VI_07_audit_from_publication_to_acknowledgement_and_nothing_crosses_organisations()
    {
        factory.Logs.Recording = true;
        var package = Unique("Acme.Zip");
        var a = await OrgAsync(package, "1.1.0");
        var sm = await MemberAsync(a.Tenant, "sue", Role.SecurityManager);
        await ConfirmAsync(sm, "email");
        var rule = await RuleAsync(a.Admin.Client, new { name = "SM", roles = new[] { "security-manager" }, channels = new[] { "in_app", "email" } });
        var id = Unique("OSV-AUD-");
        await PublishAsync((id, Osv(id, package, "CRITICAL")));
        var alert = Assert.Single(await AlertsAsync(sm.Client));
        await Expect<Alert>(await sm.Client.PostAsJsonAsync(U($"/api/v1/security-alerts/{alert.Id}/acknowledge"), new { takeOwnership = false }));

        // From publication to acknowledgement, in order, with who did what.
        var detail = await DetailAsync(sm.Client, alert.Id);
        Assert.Equal(["raised", "acknowledged"], detail.Events.OrderBy(e => e.Kind == "acknowledged").Select(e => e.Kind).ToArray());
        Assert.Equal(sm.Id, detail.Events.Single(e => e.Kind == "acknowledged").Actor);
        Assert.Null(detail.Events.Single(e => e.Kind == "raised").Actor);
        Assert.Contains(detail.Deliveries, d => d.UserId == sm.Id && d.Channel == "email" && d.Status == "sent");
        foreach (var action in new[] { "alert_rule.created", "security_alert.acknowledged" })
        {
            Assert.Equal(1, await CountAsync($"SELECT count(*) FROM aftory.audit_events WHERE tenant_id = @t AND action = '{action}'", a.Tenant));
        }

        Assert.True(await CountAsync("SELECT count(*) FROM aftory.audit_events WHERE action = 'alert_contact.confirmed' AND object_id = @t::text", sm.Id) == 1);
        Assert.True(await CountAsync("SELECT count(*) FROM aftory.advisory_match_events e JOIN aftory.advisory_matches m ON m.id = e.match_id WHERE m.tenant_id = @t", a.Tenant) > 0);

        // Another organisation's administrator cannot see, acknowledge, close, or route it, and changing a rule needs the
        // current revision.
        var b = await OrgAsync(Unique("Clean.Pkg"), "1.0.0");
        Assert.Empty(await AlertsAsync(b.Admin.Client));
        Assert.Equal(HttpStatusCode.NotFound, (await b.Admin.Client.GetAsync(U($"/api/v1/security-alerts/{alert.Id}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Admin.Client.PostAsJsonAsync(U($"/api/v1/security-alerts/{alert.Id}/acknowledge"), new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Admin.Client.PostAsJsonAsync(U($"/api/v1/security-alerts/{alert.Id}/resolve"), new { note = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Admin.Client.PutAsJsonAsync(U($"/api/v1/alert-rules/{rule.Id}"), new { enabled = false })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Admin.Client.DeleteAsync(U($"/api/v1/alert-rules/{rule.Id}"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Admin.Client.PostAsJsonAsync(U("/api/v1/alert-rules"),
            new { name = "Steal", userIds = new[] { sm.Id }, channels = new[] { "email" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Admin.Client.PostAsJsonAsync(U("/api/v1/alert-rules"),
            new { name = "Steal", roles = new[] { "administrator" }, productIds = new[] { a.Product }, channels = new[] { "email" } })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await a.Admin.Client.PutAsJsonAsync(U($"/api/v1/alert-rules/{rule.Id}"), new { enabled = false, revision = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sm.Client.PostAsJsonAsync(U("/api/v1/alert-rules"), new { name = "x", roles = new[] { "viewer" }, channels = new[] { "in_app" } }))
            .StatusCode);

        // Addresses: only the person's own, stored encrypted, never in logs; codes expire after five wrong tries.
        var stored = await CountAsync($"SELECT count(*) FROM aftory.alert_contacts WHERE user_id = @t AND address_protected LIKE '%{sm.Email[..8]}%'", sm.Id);
        Assert.Equal(0, stored);
        factory.Logs.Recording = false;
        Assert.DoesNotContain(factory.Logs.Entries, m => m.Contains(sm.Email, StringComparison.OrdinalIgnoreCase) || m.Contains(FakeSmsGateway.Authorization, StringComparison.Ordinal));
        var mine = (await sm.Client.GetFromJsonAsync<Contacts>(U("/api/v1/me/alert-contacts")))!.Items;
        Assert.Equal("email", Assert.Single(mine, c => c.VerifiedAt is not null).Channel);
        Assert.All((await b.Admin.Client.GetFromJsonAsync<Contacts>(U("/api/v1/me/alert-contacts")))!.Items, c => Assert.True(c.Hint.Length == 0 && c.VerifiedAt is null));
        var phone = Phone();
        Assert.Equal(HttpStatusCode.BadRequest, (await sm.Client.PutAsJsonAsync(U("/api/v1/me/alert-contacts/sms"), new { address = "600 100 200" })).StatusCode);
        await Expect<Contact>(await sm.Client.PutAsJsonAsync(U("/api/v1/me/alert-contacts/sms"), new { address = $"{phone[..3]} {phone[3..6]}-{phone[6..]}" }));
        Assert.Single(FakeSmsGateway.Instance.To(phone));
        // One code a minute.
        Assert.Equal(HttpStatusCode.Conflict, (await sm.Client.PutAsJsonAsync(U("/api/v1/me/alert-contacts/sms"), new { address = phone })).StatusCode);
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await sm.Client.PostAsJsonAsync(U("/api/v1/me/alert-contacts/sms/confirm"), new { code = "000000x" })).StatusCode);
        }

        var right = CodePattern().Match(FakeSmsGateway.Instance.To(phone)[^1].Text).Groups[1].Value;
        Assert.Equal(HttpStatusCode.Conflict, (await sm.Client.PostAsJsonAsync(U("/api/v1/me/alert-contacts/sms/confirm"), new { code = right })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await sm.Client.PostAsync(U("/api/v1/me/alert-contacts/sms/test"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await sm.Client.PostAsync(U("/api/v1/me/alert-contacts/email/test"), null)).StatusCode);

        // History and alerts refuse rewriting, even from SQL.
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        foreach (var sql in new[] { "UPDATE aftory.security_alert_events SET kind = 'x'", "DELETE FROM aftory.security_alert_events", "DELETE FROM aftory.security_alerts" })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
            Assert.Contains("rejected", error.MessageText, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task An_alert_says_that_its_releases_are_already_assessed_under_the_other_identifier()
    {
        var package = Unique("Acme.Linked");
        var org = await OrgAsync(package, "1.2.0");
        var number = Random.Shared.Next(100000, 999999);
        var (cve, osv) = ($"CVE-2026-{number}", $"OSV-2026-{number}");

        // The team assessed the release under the identifier its scanner uses, before the monitoring knew the advisory.
        var put = new HttpRequestMessage(HttpMethod.Put, U($"/api/v1/releases/{org.Release}/assessments/{osv}"))
        {
            Content = JsonContent.Create(new { outcome = "affected", reason = "Shipped and reachable from the import endpoint.", evidenceRefs = Array.Empty<string>() }),
        };
        put.Headers.IfMatch.ParseAdd("\"0\"");
        var draft = await Expect<Created>(await org.Admin.Client.SendAsync(put));
        var security = await MemberAsync(org.Tenant, "security", Role.SecurityManager);
        var approve = new HttpRequestMessage(HttpMethod.Post, U($"/api/v1/assessments/{draft.Id}/approve"));
        approve.Headers.IfMatch.ParseAdd("\"1\"");
        await Expect<Created>(await security.Client.SendAsync(approve));

        await PublishAsync((osv, Osv(osv, package, "HIGH", $"[\"{cve}\"]")));
        var alert = Assert.Single(await AlertsAsync(org.Admin.Client));
        Assert.Equal(cve, alert.VulnerabilityId);
        var before = await DetailAsync(org.Admin.Client, alert.Id);
        Assert.Equal([new Linked(osv, 1)], before.Linked);
        // Nobody confirmed the two as one vulnerability, so under the alert's own identifier the release is still to assess.
        Assert.Equal(("unassessed", "unknown"), (before.Scope.Single().Assessment, before.Scope.Single().Outcome));

        // A draft changes what waits, an approval what counts (PSCP-140).
        var own = new HttpRequestMessage(HttpMethod.Put, U($"/api/v1/releases/{org.Release}/assessments/{cve}"))
        {
            Content = JsonContent.Create(new { outcome = "affected", reason = "The same decision as for the other identifier.", evidenceRefs = Array.Empty<string>() }),
        };
        own.Headers.IfMatch.ParseAdd("\"0\"");
        var waiting = await Expect<Created>(await org.Admin.Client.SendAsync(own));
        var drafted = (await DetailAsync(org.Admin.Client, alert.Id)).Scope.Single();
        Assert.Equal(("draft", "unknown"), (drafted.Assessment, drafted.Outcome));
        var decide = new HttpRequestMessage(HttpMethod.Post, U($"/api/v1/assessments/{waiting.Id}/approve"));
        decide.Headers.IfMatch.ParseAdd("\"1\"");
        await Expect<Created>(await security.Client.SendAsync(decide));
        var decided = (await DetailAsync(org.Admin.Client, alert.Id)).Scope.Single();
        Assert.Equal(("approved", "affected"), (decided.Assessment, decided.Outcome));

        // A notice a person starts from it quotes the advisory monitoring matched, and points to the same decision (PSCP-122).
        var notice = await Expect<NoticeView>(await org.Admin.Client.PostAsJsonAsync(U("/api/v1/customer-notices"),
            new { productId = org.Product, vulnerabilityId = cve }), HttpStatusCode.Created);
        Assert.Equal(("manual", true), (notice.Notice.Origin, notice.Notice.AdvisoryId is not null));
        Assert.Contains($"Remote code execution in {package}", notice.Content.En.Body, StringComparison.Ordinal);
        Assert.Contains($"also known as {osv}", notice.Content.En.Body, StringComparison.Ordinal);
        Assert.Equal([new Linked(osv, 1)], notice.Linked);
    }
}
