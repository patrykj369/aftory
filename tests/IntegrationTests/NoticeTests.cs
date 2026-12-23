// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Advisories;
using Aftory.Domain.Identity;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Advisories;
using Aftory.Infrastructure.Platform;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-092 acceptance (docs/64 §4 and §6, docs/70 §8). T-VI-05: a critical match proposes exactly one notice with the
/// right customers, unknowns to check and missing contacts shown, and nothing is queued for sending before a person's
/// explicit order, not after a replay, a restart, an API attempt or the approval. T-VI-06: after the order, the recording
/// relay gets one message per allowed contact with only that customer's installations; other organisations and
/// excluded customers get nothing; a change of text, recipients or contacts withdraws the approval; parallel orders,
/// cancellation and a partial failure send nothing unauthorised. T-VI-07: history, audit, no address in rows or logs,
/// no access across organisations, communication never changes an installation's state.
/// </summary>
public class NoticeTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string Ghsa = "GHSA-5crp-9r3c-p9vr";

    private sealed record Created(Guid Id);
    private sealed record SourceRef(Guid Id);
    private sealed record SourceDetail(SourceRef Source);
    private sealed record Issued(string Token);
    private sealed record Receipt(string Validation);
    private sealed record AssessmentDto(Guid Id, int Revision);

    private sealed record Contact(Guid Id, Guid CustomerId, string? ExternalId, string Name, string Language, string Hint, string? Email, string Status, bool Current,
        DateTimeOffset? VerifiedAt, int Revision);
    private sealed record ContactList(Contact[] Items, int ValidityDays);

    private sealed record Notice(Guid Id, Guid ProductId, string VulnerabilityId, Guid? AdvisoryId, Guid? CampaignId, string State, int Revision, string Origin,
        string? Priority, int? ApprovedRevision, string? ApprovedSha256, int? SentRevision);
    private sealed record Summary(Notice Notice, string Kind, int Customers, int Contacts, int MissingContacts);
    private sealed record NoticeList(Summary[] Items);
    private sealed record Revision(int Number, string Kind, string Sha256, bool TemplateText, Guid? Author);
    private sealed record Text(string Subject, string Body);
    private sealed record Content(Text En, Text Pl);
    private sealed record Installation(Guid InstallationId, string ExternalId, string State, string Inclusion, string[] Versions);
    private sealed record RContact(Guid ContactId, string Name, string Language);
    private sealed record Customer(Guid CustomerId, string ExternalId, string Name, bool Included, string Reason, string? Note, Installation[] Installations,
        RContact[] Contacts, string? ContactProblem);
    private sealed record Recipients(Customer[] Customers, bool Truncated);
    private sealed record Event(string Kind, int Revision, Guid? Actor, string? Note, string? Sha256);
    private sealed record Delivery(Guid Id, int Revision, Guid CustomerId, Guid ContactId, string Language, string Status, int Attempts, int Round, string? LastError);
    private sealed record Detail(Notice Notice, Revision Current, Content Content, Recipients Recipients, bool ScopeChanged, bool EmailAvailable, bool MaySend,
        Revision[] Revisions, Event[] Events, Delivery[] Deliveries);
    private sealed record Settings(Guid[] SenderIds, bool TwoPersonApproval, bool AutoPropose, string ProposeFrom, int Revision, bool EmailAvailable);
    private sealed record CampaignCommunication(Guid InstallationId, string Channel, string? RecipientRef, string Outcome);
    private sealed record CampaignCommunications(CampaignCommunication[] Items);
    private sealed record Exposure(string State, string Reason);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static string Fixture(string dir, string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", dir, name));

    private static string At(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);

    private static string Unique(string prefix) => $"{prefix}{Guid.NewGuid():N}"[..(prefix.Length + 12)];

    private static async Task<T> Expect<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == status, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task Status(HttpResponseMessage response, HttpStatusCode status) =>
        Assert.True(response.StatusCode == status, $"{response.StatusCode} (expected {status}): {await response.Content.ReadAsStringAsync()}");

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

    private async Task<long> CountAsync(string sql, Guid tenant)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("t", tenant);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private static async Task<Detail> GetAsync(HttpClient client, Guid notice) => await Expect<Detail>(await client.GetAsync(U($"/api/v1/customer-notices/{notice}")));

    private static async Task<Guid> CustomerAsync(HttpClient admin, string externalId) =>
        (await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/customers"), new { externalId, name = $"Customer {externalId}" }), HttpStatusCode.Created)).Id;

    private static async Task<Guid> InstallationAsync(HttpClient admin, Guid customer, Guid product, string externalId) =>
        (await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/installations"),
            new { externalId, customerId = customer, productId = product, environment = "production" }), HttpStatusCode.Created)).Id;

    private static async Task<Contact> ContactAsync(HttpClient client, Guid customer, string email, string language = "en", bool verified = true, string? externalId = null) =>
        await Expect<Contact>(await client.PostAsJsonAsync(U($"/api/v1/customers/{customer}/security-contacts"), new
        {
            name = $"Security desk {language}",
            email,
            role = "security",
            language,
            externalId,
            verified,
            verificationNote = verified ? "Confirmed by phone with the customer's IT lead." : null,
        }), HttpStatusCode.Created);

    private static async Task SendersAsync(HttpClient admin, params Guid[] senders)
    {
        var current = (await admin.GetFromJsonAsync<Settings>(U("/api/v1/customer-notice-settings")))!;
        await Expect<Settings>(await admin.PutAsJsonAsync(U("/api/v1/customer-notice-settings"), new { senderIds = senders, revision = current.Revision }));
    }

    private static async Task<Detail> ReviewAsync(HttpClient author, HttpClient approver, Guid notice)
    {
        var d = await GetAsync(author, notice);
        await Expect<Detail>(await author.PostAsJsonAsync(U($"/api/v1/customer-notices/{notice}/submit"), new { revision = d.Notice.Revision }));
        return await Expect<Detail>(await approver.PostAsJsonAsync(U($"/api/v1/customer-notices/{notice}/approve"),
            new { revision = d.Notice.Revision, sha256 = d.Current.Sha256 }));
    }

    private static FakeSmtpServer Relay => FakeSmtpServer.Instance;

    // ---- T-VI-05: a proposal from monitoring, and nothing goes out before a person's order -----------------------------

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

    private static string Osv(string id, string package, string severity, string aliases = "[]") => new JsonObject
    {
        ["id"] = id,
        ["modified"] = At(DateTimeOffset.UtcNow.AddMinutes(-5)),
        ["aliases"] = JsonNode.Parse(aliases),
        ["summary"] = $"Remote code execution in {package}",
        ["affected"] = new JsonArray(new JsonObject
        {
            ["package"] = new JsonObject { ["ecosystem"] = "NuGet", ["name"] = package },
            ["ranges"] = new JsonArray(new JsonObject { ["type"] = "ECOSYSTEM", ["events"] = JsonNode.Parse("""[{"introduced":"0"},{"fixed":"2.0.0"}]""") }),
        }),
        ["references"] = new JsonArray(new JsonObject { ["type"] = "ADVISORY", ["url"] = $"https://advisories.example/{id}" }),
        ["database_specific"] = new JsonObject { ["severity"] = severity },
    }.ToJsonString();

    private async Task PublishAsync(string id, string json)
    {
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"aftory-mirror-{Guid.NewGuid():N}")).FullName;
        await File.WriteAllTextAsync(Path.Combine(dir, $"{id}.json"), json);
        var sync = new AdvisorySync(factory.Services.GetRequiredService<IServiceScopeFactory>(), new AdvisoryOptions { MirrorPath = dir },
            new AdvisoryTransport(new FakeOsvFeed()), factory.Services.GetRequiredService<IClock>(), NullLogger<AdvisorySync>.Instance);
        Assert.Equal(AdvisorySyncOutcome.Succeeded, (await sync.RunSourceAsync("mirror", CancellationToken.None)).Outcome);
        await CorrelateAsync();
    }

    private async Task CorrelateAsync()
    {
        await factory.Services.GetRequiredService<AdvisoryCorrelationScheduler>().EnqueueDueAsync(CancellationToken.None);
        await DrainAsync();
    }

    [Fact]
    public async Task T_VI_05_a_critical_match_proposes_one_notice_and_nothing_is_sent_without_an_explicit_order()
    {
        var package = Unique("Acme.Mail");
        var adminId = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(adminId);
        var admin = await factory.SessionAsync(adminId, tenant);
        var operatorId = await factory.UserAsync("operator");
        await factory.AddMemberAsync(tenant, operatorId, Role.Operator);
        var op = await factory.SessionAsync(operatorId, tenant);
        var viewerId = await factory.UserAsync("viewer");
        await factory.AddMemberAsync(tenant, viewerId, Role.Viewer);
        var viewer = await factory.SessionAsync(viewerId, tenant);

        var product = await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/products"), new { externalId = Unique("app-"), name = "Mail Gateway" }), HttpStatusCode.Created);
        var manifest = JsonNode.Parse(Fixture("releases", "lab-app-b101.json"))!;
        manifest["releaseExternalId"] = Unique("rel-");
        var release = await Expect<Created>(await admin.PostAsync(U($"/api/v1/products/{product.Id}/releases"),
            new StringContent(manifest.ToJsonString(), Encoding.UTF8, "application/json")), HttpStatusCode.Created);
        await Status(await admin.PostAsync(U($"/api/v1/releases/{release.Id}/sbom-imports"),
            new StringContent(Sbom(package, "1.2.0"), Encoding.UTF8, "application/vnd.cyclonedx+json")), HttpStatusCode.Accepted);
        var withContact = await CustomerAsync(admin, Unique("c-"));
        var withoutContact = await CustomerAsync(admin, Unique("c-"));
        await InstallationAsync(admin, withContact, product.Id, Unique("inst-"));
        await InstallationAsync(admin, withoutContact, product.Id, Unique("inst-"));
        var email = $"{Unique("sec-")}@customer-a.test";
        await ContactAsync(admin, withContact, email);
        await DrainAsync();

        var id = Unique("OSV-NOTICE-");
        await PublishAsync(id, Osv(id, package, "CRITICAL"));

        // One proposal, a draft, from monitoring.
        var list = (await viewer.GetFromJsonAsync<NoticeList>(U("/api/v1/customer-notices")))!.Items;
        var summary = Assert.Single(list);
        Assert.Equal(("draft", "proposed", "immediate", 1), (summary.Notice.State, summary.Notice.Origin, summary.Notice.Priority, summary.Notice.Revision));
        Assert.Equal((2, 1, 1), (summary.Customers, summary.Contacts, summary.MissingContacts));
        var detail = await GetAsync(viewer, summary.Notice.Id);
        Assert.Equal(id, detail.Notice.VulnerabilityId);
        // No runtime data: both installations are unknowns to check, never left out; the one without a contact says so.
        var a = detail.Recipients.Customers.Single(c => c.CustomerId == withContact);
        var b = detail.Recipients.Customers.Single(c => c.CustomerId == withoutContact);
        Assert.Equal((true, "to_verify", 1, (string?)null), (a.Included, a.Reason, a.Contacts.Length, a.ContactProblem));
        Assert.Equal((true, "to_verify", 0, "no_contact"), (b.Included, b.Reason, b.Contacts.Length, b.ContactProblem));
        Assert.Contains(id, detail.Content.En.Subject, StringComparison.Ordinal);
        Assert.Contains($"https://advisories.example/{id}", detail.Content.En.Body, StringComparison.Ordinal);
        Assert.Contains("no verified fix", detail.Content.En.Body, StringComparison.Ordinal);
        Assert.Contains("nie ma jeszcze zweryfikowanej poprawki", detail.Content.Pl.Body, StringComparison.Ordinal);
        Assert.Contains("proposed", detail.Events.Select(e => e.Kind));

        // A full replay of correlation and alerts changes nothing: still one notice, same revision.
        await CorrelateAsync();
        await PublishAsync(id, Osv(id, package, "CRITICAL"));
        Assert.Single((await admin.GetFromJsonAsync<NoticeList>(U("/api/v1/customer-notices")))!.Items);
        Assert.Equal(1, (await GetAsync(admin, summary.Notice.Id)).Notice.Revision);

        // Nobody can send a draft: not through the API, not by approving, not by restarting the worker.
        await SendersAsync(admin, adminId);
        await Status(await admin.PostAsJsonAsync(U($"/api/v1/customer-notices/{summary.Notice.Id}/send"), new { revision = 1 }), HttpStatusCode.Conflict);
        await Status(await admin.PostAsJsonAsync(U($"/api/v1/customer-notices/{summary.Notice.Id}/approve"), new { revision = 1, sha256 = detail.Current.Sha256 }),
            HttpStatusCode.Conflict);
        await Status(await viewer.PostAsJsonAsync(U($"/api/v1/customer-notices/{summary.Notice.Id}/submit"), new { revision = 1 }), HttpStatusCode.Forbidden);
        await Expect<Detail>(await op.PostAsJsonAsync(U($"/api/v1/customer-notices/{summary.Notice.Id}/submit"), new { revision = 1 }));
        await Status(await op.PostAsJsonAsync(U($"/api/v1/customer-notices/{summary.Notice.Id}/approve"), new { revision = 1, sha256 = detail.Current.Sha256 }),
            HttpStatusCode.Forbidden);
        var approved = await Expect<Detail>(await admin.PostAsJsonAsync(U($"/api/v1/customer-notices/{summary.Notice.Id}/approve"),
            new { revision = 1, sha256 = detail.Current.Sha256 }));
        Assert.Equal(("approved", 1), (approved.Notice.State, approved.Notice.ApprovedRevision));
        Assert.NotNull(approved.Notice.CampaignId);
        await DrainAsync();
        await DrainAsync();
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM aftory.jobs WHERE tenant_id = @t AND type = 'notice.deliver'", tenant));
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM aftory.communication_deliveries WHERE tenant_id = @t", tenant));
        Assert.Empty(Relay.To(email));
        Assert.Equal("approved", (await GetAsync(admin, summary.Notice.Id)).Notice.State);
    }

    // ---- T-VI-06/07: the explicit send of an approved revision -----------------------------------------------------------

    private sealed record Lab(Guid Tenant, Guid AdminId, HttpClient Admin, Guid SecurityId, HttpClient Security, HttpClient Viewer, Guid Product,
        Dictionary<string, Guid> Customers, Dictionary<string, Guid> Installations, HttpClient Collector);

    /// <summary>
    /// Four customers of one product: A runs the affected build (b101), B runs the fixed build (b102) on a confirmed
    /// scope, C has no runtime data, D asked not to be contacted.
    /// </summary>
    private async Task<Lab> LabAsync()
    {
        var adminId = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(adminId);
        var admin = await factory.SessionAsync(adminId, tenant);
        var smId = await factory.UserAsync("security");
        await factory.AddMemberAsync(tenant, smId, Role.SecurityManager);
        var viewerId = await factory.UserAsync("viewer");
        await factory.AddMemberAsync(tenant, viewerId, Role.Viewer);
        var sm = await factory.SessionAsync(smId, tenant);
        var product = await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App" }), HttpStatusCode.Created);
        var releases = new Dictionary<string, Guid>();
        foreach (var r in new[] { "lab-app-b101", "lab-app-b102" })
        {
            releases[r] = (await Expect<Created>(await admin.PostAsync(U($"/api/v1/products/{product.Id}/releases"),
                new StringContent(Fixture("releases", $"{r}.json"), Encoding.UTF8, "application/json")), HttpStatusCode.Created)).Id;
        }

        await AssessAsync(sm, releases["lab-app-b101"], "affected");
        await AssessAsync(sm, releases["lab-app-b102"], "fixed");
        var customers = new Dictionary<string, Guid>();
        var installations = new Dictionary<string, Guid>();
        foreach (var k in new[] { "a", "b", "c", "d" })
        {
            customers[k] = await CustomerAsync(admin, $"cust-{k}");
            installations[k] = await InstallationAsync(admin, customers[k], product.Id, $"lab-cust-{k}-prod");
        }

        foreach (var (k, node) in new[] { ("a", "a1"), ("b", "b1") })
        {
            await Expect<Created>(await admin.PostAsJsonAsync(U($"/api/v1/installations/{installations[k]}/nodes"), new { externalId = node, nodeType = "server" }),
                HttpStatusCode.Created);
        }

        var source = (await Expect<SourceDetail>(await admin.PostAsJsonAsync(U("/api/v1/sources"),
            new { name = "Lab collector", type = "collector", allowedKinds = new[] { "runtime" } }), HttpStatusCode.Created)).Source.Id;
        await Expect<JsonObject>(await admin.PutAsJsonAsync(U($"/api/v1/sources/{source}/scope"),
            new { installationIds = new[] { installations["a"], installations["b"] }, nodeIds = Array.Empty<Guid>() }));
        await Expect<JsonObject>(await admin.PostAsync(U($"/api/v1/sources/{source}/activate"), null));
        var token = (await Expect<Issued>(await admin.PostAsync(U($"/api/v1/sources/{source}/credentials"), null), HttpStatusCode.Created)).Token;
        var collector = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        collector.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var lab = new Lab(tenant, adminId, admin, smId, sm, await factory.SessionAsync(viewerId, tenant), product.Id, customers, installations, collector);
        // a1 measured with b101 (affected); b1 measured with b102 (fixed), its scope confirmed by the customer.
        await MeasureAsync(lab, "b2", "lab-cust-a-prod", "a1");
        await MeasureAsync(lab, "a1", "lab-cust-b-prod", "b1");
        await Expect<JsonObject>(await admin.PostAsJsonAsync(U($"/api/v1/installations/{installations["b"]}/topology-observations"),
            new { nodeExternalIds = new[] { "b1" }, confirmedAt = At(DateTimeOffset.UtcNow.AddMinutes(-1)), source = "customer-confirmation" }), HttpStatusCode.Created);
        await DrainAsync();
        return lab;
    }

    private static async Task AssessAsync(HttpClient sm, Guid release, string outcome)
    {
        var put = new HttpRequestMessage(HttpMethod.Put, U($"/api/v1/releases/{release}/assessments/{Ghsa}"))
        {
            Content = JsonContent.Create(new { outcome, reason = $"Lab assessment: {outcome}.", evidenceRefs = new[] { "SEC-1" } }),
        };
        put.Headers.IfMatch.Add(new EntityTagHeaderValue("\"0\""));
        var draft = await Expect<AssessmentDto>(await sm.SendAsync(put));
        var approve = new HttpRequestMessage(HttpMethod.Post, U($"/api/v1/assessments/{draft.Id}/approve"));
        approve.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{draft.Revision}\""));
        await Expect<AssessmentDto>(await sm.SendAsync(approve));
    }

    private static async Task MeasureAsync(Lab lab, string build, string installation, string node)
    {
        var doc = JsonNode.Parse(Fixture("lab-events", $"{build}.json"))!.AsObject();
        var now = DateTimeOffset.UtcNow;
        doc["eventId"] = Unique("m-");
        doc["installationExternalId"] = installation;
        doc["nodeExternalId"] = node;
        doc["observedAt"] = At(now.AddMinutes(-10));
        doc["processStartedAt"] = At(now.AddMinutes(-15));
        Assert.Equal("accepted", (await Expect<Receipt>(await lab.Collector.PostAsync(U("/api/v1/ingest/events"),
            new StringContent(doc.ToJsonString(), Encoding.UTF8, "application/json")), HttpStatusCode.Accepted)).Validation);
    }

    [Fact]
    public async Task T_VI_06_the_explicit_send_writes_once_to_each_allowed_contact_and_nothing_else()
    {
        factory.Logs.Recording = true;
        var lab = await LabAsync();
        var aEn = $"{Unique("a-en-")}@cust-a.test";
        var aPl = $"{Unique("a-pl-")}@cust-a.test";
        var bMail = $"{Unique("b-")}@cust-b.test";
        var cMail = $"{Unique("c-")}@cust-c.test";
        var dMail = $"{Unique("d-")}@cust-d.test";
        var contactAEn = await ContactAsync(lab.Admin, lab.Customers["a"], aEn, "en", externalId: "crm-17");
        var contactAPl = await ContactAsync(lab.Security, lab.Customers["a"], aPl, "pl");
        await ContactAsync(lab.Admin, lab.Customers["b"], bMail);
        var contactC = await ContactAsync(lab.Admin, lab.Customers["c"], cMail, verified: false);
        var contactD = await ContactAsync(lab.Admin, lab.Customers["d"], dMail);
        await Expect<Contact>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/customer-contacts/{contactD.Id}/status"),
            new { status = "do_not_contact", note = "Customer D asked not to receive notices." }));
        // The same CRM id again updates the contact instead of adding a second one.
        var again = await Expect<Contact>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/customers/{lab.Customers["a"]}/security-contacts"),
            new { name = "Security desk (CRM)", email = aEn, externalId = "crm-17" }));
        Assert.Equal((contactAEn.Id, "Security desk (CRM)"), (again.Id, again.Name));
        // A viewer sees hints, never addresses.
        var seen = (await lab.Viewer.GetFromJsonAsync<ContactList>(U($"/api/v1/customers/{lab.Customers["a"]}/security-contacts")))!;
        Assert.All(seen.Items, c => Assert.Null(c.Email));
        Assert.Contains(seen.Items, c => c.Hint == $"{aEn[0]}…@cust-a.test");

        // Another organisation with the same customers and a contact of its own.
        var other = await LabAsync();
        var otherMail = $"{Unique("x-")}@cust-a.test";
        await ContactAsync(other.Admin, other.Customers["a"], otherMail);

        var created = await Expect<Detail>(await lab.Security.PostAsJsonAsync(U("/api/v1/customer-notices"), new { productId = lab.Product, vulnerabilityId = Ghsa }),
            HttpStatusCode.Created);
        var id = created.Notice.Id;
        Assert.Equal(("draft", "manual"), (created.Notice.State, created.Notice.Origin));
        await Status(await lab.Security.PostAsJsonAsync(U("/api/v1/customer-notices"), new { productId = lab.Product, vulnerabilityId = Ghsa }), HttpStatusCode.OK);
        var r = created.Recipients.Customers.ToDictionary(c => c.ExternalId);
        Assert.Equal((true, "affected", 2), (r["cust-a"].Included, r["cust-a"].Reason, r["cust-a"].Contacts.Length));
        Assert.Equal(["1.4.0"], r["cust-a"].Installations.Single().Versions);
        Assert.Equal((false, "resolved_by_evidence", "evidence_fixed"), (r["cust-b"].Included, r["cust-b"].Reason, r["cust-b"].Installations.Single().Inclusion));
        Assert.Equal((true, "to_verify", "unverified"), (r["cust-c"].Included, r["cust-c"].Reason, r["cust-c"].ContactProblem));
        Assert.Equal((true, "do_not_contact"), (r["cust-d"].Included, r["cust-d"].ContactProblem));
        Assert.Contains("1.4.1", created.Content.En.Body, StringComparison.Ordinal);

        // Confirming C's contact changes the recipients: the page says so, and a new revision picks it up. D is excluded by a person, with a reason.
        await Expect<Contact>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/customer-contacts/{contactC.Id}/verify"), new { note = "Confirmed in the support portal." }));
        Assert.True((await GetAsync(lab.Security, id)).ScopeChanged);
        var body = created.Content.En.Body.Replace("Hello {{customer}},", "Hello {{customer}}, <script>alert(1)</script>", StringComparison.Ordinal);
        await Status(await lab.Security.PutAsJsonAsync(U($"/api/v1/customer-notices/{id}"), new { revision = 1, content = new { en = new { subject = "x\ny", body }, pl = created.Content.Pl } }),
            HttpStatusCode.BadRequest);
        await Status(await lab.Security.PutAsJsonAsync(U($"/api/v1/customer-notices/{id}"), new { revision = 1, content = new { en = new { subject = "{{secret}}", body }, pl = created.Content.Pl } }),
            HttpStatusCode.BadRequest);
        var revised = await Expect<Detail>(await lab.Security.PutAsJsonAsync(U($"/api/v1/customer-notices/{id}"), new
        {
            revision = 1,
            content = new { en = created.Content.En with { Body = body }, pl = created.Content.Pl },
            overrides = new { exclude = new[] { new { customerId = lab.Customers["d"], reason = "Customer D asked not to receive notices." } }, include = Array.Empty<object>() },
            note = "Added the CRM contact and excluded D.",
        }));
        Assert.Equal((2, "draft", false), (revised.Notice.Revision, revised.Notice.State, revised.ScopeChanged));
        Assert.Single(revised.Recipients.Customers.Single(c => c.ExternalId == "cust-c").Contacts);
        Assert.Equal(("excluded_by_person", false), (revised.Recipients.Customers.Single(c => c.ExternalId == "cust-d").Reason,
            revised.Recipients.Customers.Single(c => c.ExternalId == "cust-d").Included));
        await Status(await lab.Security.PutAsJsonAsync(U($"/api/v1/customer-notices/{id}"), new { revision = 1, note = "stale edit" }), HttpStatusCode.Conflict);

        // Approval names one exact revision. Editing after it withdraws it.
        await Expect<Detail>(await lab.Security.PostAsJsonAsync(U($"/api/v1/customer-notices/{id}/submit"), new { revision = 2 }));
        await Status(await lab.Security.PostAsJsonAsync(U($"/api/v1/customer-notices/{id}/approve"), new { revision = 2, sha256 = created.Current.Sha256 }),
            HttpStatusCode.Conflict);
        var approved = await Expect<Detail>(await lab.Security.PostAsJsonAsync(U($"/api/v1/customer-notices/{id}/approve"), new { revision = 2, sha256 = revised.Current.Sha256 }));
        Assert.Equal(revised.Current.Sha256, approved.Notice.ApprovedSha256);
        var edited = await Expect<Detail>(await lab.Security.PutAsJsonAsync(U($"/api/v1/customer-notices/{id}"), new
        {
            revision = 2,
            content = new { en = revised.Content.En with { Subject = revised.Content.En.Subject + " (corrected)" }, pl = revised.Content.Pl },
        }));
        Assert.Equal(("draft", (int?)null), (edited.Notice.State, edited.Notice.ApprovedRevision));
        Assert.Contains(edited.Events, e => e.Kind == "approval_invalidated");
        await ReviewAsync(lab.Security, lab.Security, id);

        // A changed contact after approval: the send is refused and the approval no longer holds.
        await Expect<Contact>(await lab.Admin.PutAsJsonAsync(U($"/api/v1/customer-contacts/{contactC.Id}"), new { language = "pl", revision = 2 }));
        await SendersAsync(lab.Admin, lab.AdminId);
        await Status(await lab.Admin.PostAsJsonAsync(U($"/api/v1/customer-notices/{id}/send"), new { revision = 3 }), HttpStatusCode.Conflict);
        var stale = await GetAsync(lab.Admin, id);
        Assert.Equal("stale", stale.Notice.State);
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM aftory.communication_deliveries WHERE tenant_id = @t", lab.Tenant));
        await Expect<Detail>(await lab.Security.PutAsJsonAsync(U($"/api/v1/customer-notices/{id}"), new { revision = 3, note = "Recipients refreshed." }));
        var final = await ReviewAsync(lab.Security, lab.Security, id);
        Assert.Equal(4, final.Notice.ApprovedRevision);

        // Only people on the list of senders may send.
        await Status(await lab.Security.PostAsJsonAsync(U($"/api/v1/customer-notices/{id}/send"), new { revision = 4 }), HttpStatusCode.Forbidden);
        await Status(await lab.Viewer.PostAsJsonAsync(U($"/api/v1/customer-notices/{id}/send"), new { revision = 4 }), HttpStatusCode.Forbidden);

        // Two presses at once: one send.
        Relay.Refused[aPl] = true;
        var presses = await Task.WhenAll(lab.Admin.PostAsJsonAsync(U($"/api/v1/customer-notices/{id}/send"), new { revision = 4 }),
            lab.Admin.PostAsJsonAsync(U($"/api/v1/customer-notices/{id}/send"), new { revision = 4 }));
        Assert.Equal([HttpStatusCode.Accepted, HttpStatusCode.Conflict], presses.Select(p => p.StatusCode).Order().ToArray());
        await DrainAsync();

        // One message per allowed contact, each to one address only, each with only its own customer's installations.
        var toAEn = Assert.Single(Relay.To(aEn));
        var toC = Assert.Single(Relay.To(cMail));
        Assert.Equal([aEn], toAEn.To);
        Assert.Equal([cMail], toC.To);
        Assert.Empty(Relay.To(aPl));
        Assert.Empty(Relay.To(bMail));
        Assert.Empty(Relay.To(dMail));
        Assert.Empty(Relay.To(otherMail));
        var textA = FakeSmtpServer.Text(toAEn);
        var textC = FakeSmtpServer.Text(toC);
        Assert.Contains("lab-cust-a-prod", textA, StringComparison.Ordinal);
        Assert.Contains("Customer cust-a", textA, StringComparison.Ordinal);
        Assert.DoesNotContain("lab-cust-c-prod", textA, StringComparison.Ordinal);
        Assert.DoesNotContain("lab-cust-b-prod", textA, StringComparison.Ordinal);
        Assert.Contains("lab-cust-c-prod", textC, StringComparison.Ordinal);
        Assert.DoesNotContain("lab-cust-a-prod", textC, StringComparison.Ordinal);
        Assert.Contains("Komunikat bezpieczeństwa", textC, StringComparison.Ordinal); // C's contact reads Polish now.
        Assert.Contains("<script>alert(1)</script>", textA, StringComparison.Ordinal); // Plain text: shown as typed, never markup.
        Assert.Contains("Content-Type: text/plain", toAEn.Data, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("text/html", toAEn.Data, StringComparison.OrdinalIgnoreCase);

        var sent = await GetAsync(lab.Admin, id);
        Assert.Equal("partial_failed", sent.Notice.State);
        Assert.Equal(["failed", "sent", "sent"], sent.Deliveries.Select(d => d.Status).Order().ToArray());
        var failed = sent.Deliveries.Single(d => d.Status == "failed");
        Assert.Equal((contactAPl.Id, "SMTP 550: the relay refused the recipient."), (failed.ContactId, failed.LastError));

        // A failed delivery is sent again only on a sender's order; nothing else is repeated.
        await Status(await lab.Security.PostAsJsonAsync(U($"/api/v1/customer-notices/{id}/deliveries/{failed.Id}/retry"), new { }), HttpStatusCode.Forbidden);
        var sentOne = sent.Deliveries.First(d => d.Status == "sent");
        await Status(await lab.Admin.PostAsJsonAsync(U($"/api/v1/customer-notices/{id}/deliveries/{sentOne.Id}/retry"), new { }), HttpStatusCode.Conflict);
        Relay.Refused.TryRemove(aPl, out _);
        await Status(await lab.Admin.PostAsJsonAsync(U($"/api/v1/customer-notices/{id}/deliveries/{failed.Id}/retry"), new { }), HttpStatusCode.Accepted);
        await DrainAsync();
        Assert.Single(Relay.To(aPl));
        Assert.Contains("Państwa instalacje", FakeSmtpServer.Text(Relay.To(aPl)[0]), StringComparison.Ordinal);
        Assert.Single(Relay.To(aEn));
        var done = await GetAsync(lab.Admin, id);
        Assert.Equal("sent", done.Notice.State);

        // The campaign register records what was told, per installation; the installation's state stays the evidence's.
        Assert.NotNull(done.Notice.CampaignId);
        var register = (await lab.Viewer.GetFromJsonAsync<CampaignCommunications>(U($"/api/v1/campaigns/{done.Notice.CampaignId}/communications")))!.Items;
        Assert.Contains(register, c => c.InstallationId == lab.Installations["a"] && c.Channel == "email" && c.Outcome.Contains("accepted by the mail server", StringComparison.Ordinal));
        Assert.Contains(register, c => c.InstallationId == lab.Installations["a"] && c.Outcome.Contains("not delivered", StringComparison.Ordinal));
        Assert.DoesNotContain(register, c => c.InstallationId == lab.Installations["b"] || c.InstallationId == lab.Installations["d"]);
        Assert.All(register, c => Assert.DoesNotContain("@", c.RecipientRef ?? "", StringComparison.Ordinal));
        var exposure = await Expect<Exposure>(await lab.Viewer.GetAsync(U($"/api/v1/installations/{lab.Installations["a"]}/exposure?vulnerabilityId={Ghsa}")));
        Assert.Equal("affected", exposure.State);

        // T-VI-07: the trail from proposal to sending, audit, nothing readable from another organisation.
        var kinds = done.Events.Select(e => e.Kind).ToList();
        foreach (var k in new[] { "created", "revised", "submitted", "approved", "approval_invalidated", "send_requested", "delivery_sent", "delivery_failed",
            "retry_requested", "campaign_linked", "finished" })
        {
            Assert.Contains(k, kinds);
        }

        Assert.Equal(final.Current.Sha256, done.Events.Last(e => e.Kind == "send_requested").Sha256);
        foreach (var action in new[] { "customer_notice.created", "customer_notice.approved", "customer_notice.send_requested", "customer_contact.created",
            "customer_contact.verified", "customer_contact.status_changed" })
        {
            Assert.True(await CountAsync($"SELECT count(*) FROM aftory.audit_events WHERE tenant_id = @t AND action = '{action}'", lab.Tenant) > 0, action);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.GetAsync(U($"/api/v1/customer-notices/{id}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.PostAsJsonAsync(U($"/api/v1/customer-notices/{id}/cancel"), new { note = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.PutAsJsonAsync(U($"/api/v1/customer-contacts/{contactC.Id}"), new { name = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.GetAsync(U($"/api/v1/customers/{lab.Customers["a"]}/security-contacts"))).StatusCode);
        Assert.Empty((await other.Admin.GetFromJsonAsync<NoticeList>(U("/api/v1/customer-notices")))!.Items);

        // Addresses are stored encrypted and never logged.
        Assert.Equal(0, await CountAsync($"SELECT count(*) FROM aftory.customer_security_contacts WHERE tenant_id = @t AND (address_protected LIKE '%cust-a.test%' OR hint = '{aEn}')", lab.Tenant));
        factory.Logs.Recording = false;
        Assert.DoesNotContain(factory.Logs.Entries, m => m.Contains(aEn, StringComparison.OrdinalIgnoreCase) || m.Contains(aPl, StringComparison.OrdinalIgnoreCase)
            || m.Contains(cMail, StringComparison.OrdinalIgnoreCase));

        // History refuses rewriting.
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        foreach (var sql in new[] { "UPDATE aftory.communication_revisions SET content = 'x'", "DELETE FROM aftory.communication_events",
            "DELETE FROM aftory.customer_communications", "DELETE FROM aftory.communication_deliveries", "DELETE FROM aftory.customer_security_contacts" })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
            Assert.Contains("rejected", error.MessageText, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task T_VI_06_cancelling_and_a_withdrawn_contact_stop_emails_that_have_not_left()
    {
        var adminId = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(adminId);
        var admin = await factory.SessionAsync(adminId, tenant);
        var product = await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App" }), HttpStatusCode.Created);
        var release = (await Expect<Created>(await admin.PostAsync(U($"/api/v1/products/{product.Id}/releases"),
            new StringContent(Fixture("releases", "lab-app-b101.json"), Encoding.UTF8, "application/json")), HttpStatusCode.Created)).Id;
        var smId = await factory.UserAsync("security");
        await factory.AddMemberAsync(tenant, smId, Role.SecurityManager);
        var sm = await factory.SessionAsync(smId, tenant);
        await AssessAsync(sm, release, "affected");
        var first = await CustomerAsync(admin, "cust-1");
        var second = await CustomerAsync(admin, "cust-2");
        await InstallationAsync(admin, first, product.Id, "inst-1");
        await InstallationAsync(admin, second, product.Id, "inst-2");
        var one = $"{Unique("one-")}@cust-1.test";
        var two = $"{Unique("two-")}@cust-2.test";
        await ContactAsync(admin, first, one);
        var withdrawn = await ContactAsync(admin, second, two);
        await SendersAsync(admin, adminId);
        var settings = (await admin.GetFromJsonAsync<Settings>(U("/api/v1/customer-notice-settings")))!;
        Assert.True(settings.EmailAvailable);

        // Two-person approval: the author cannot approve their own revision.
        await Expect<Settings>(await admin.PutAsJsonAsync(U("/api/v1/customer-notice-settings"), new { twoPersonApproval = true, revision = settings.Revision }));
        var notice = await Expect<Detail>(await admin.PostAsJsonAsync(U("/api/v1/customer-notices"), new { productId = product.Id, vulnerabilityId = Ghsa }),
            HttpStatusCode.Created);
        var revised = await Expect<Detail>(await admin.PutAsJsonAsync(U($"/api/v1/customer-notices/{notice.Notice.Id}"), new { revision = 1, useTemplate = true, note = "x" }));
        Assert.Equal(1, revised.Notice.Revision); // The template again is the same text: no new revision.
        await Expect<Detail>(await admin.PutAsJsonAsync(U($"/api/v1/customer-notices/{notice.Notice.Id}"),
            new { revision = 1, content = new { en = notice.Content.En with { Body = notice.Content.En.Body + "\nAdmin." }, pl = notice.Content.Pl } }));
        await Expect<Detail>(await admin.PostAsJsonAsync(U($"/api/v1/customer-notices/{notice.Notice.Id}/submit"), new { revision = 2 }));
        var current = await GetAsync(admin, notice.Notice.Id);
        await Status(await admin.PostAsJsonAsync(U($"/api/v1/customer-notices/{notice.Notice.Id}/approve"), new { revision = 2, sha256 = current.Current.Sha256 }),
            HttpStatusCode.Forbidden);
        await Expect<Detail>(await sm.PostAsJsonAsync(U($"/api/v1/customer-notices/{notice.Notice.Id}/approve"), new { revision = 2, sha256 = current.Current.Sha256 }));

        // The relay is busy for the first contact; the second contact is withdrawn before the worker gets to it.
        Relay.Busy[one] = 100;
        await Status(await admin.PostAsJsonAsync(U($"/api/v1/customer-notices/{notice.Notice.Id}/send"), new { revision = 2 }), HttpStatusCode.Accepted);
        await Expect<Contact>(await admin.PostAsJsonAsync(U($"/api/v1/customer-contacts/{withdrawn.Id}/status"), new { status = "do_not_contact", note = "Asked to stop." }));
        var runner = factory.Services.GetRequiredService<JobRunner>();
        // One job at a time until both had their first turn: the test host retries after milliseconds, so a longer run could
        // use up every attempt of the busy one on a slow machine.
        var midway = await GetAsync(admin, notice.Notice.Id);
        for (var i = 0; i < 50 && midway.Deliveries.Any(d => d.Status == "queued"); i++)
        {
            await runner.RunDueAsync(1, CancellationToken.None);
            midway = await GetAsync(admin, notice.Notice.Id);
        }

        Assert.Equal("retrying", midway.Deliveries.Single(d => d.ContactId != withdrawn.Id).Status);
        Assert.Equal(("cancelled", "The contact is no longer active and confirmed."),
            (midway.Deliveries.Single(d => d.ContactId == withdrawn.Id).Status, midway.Deliveries.Single(d => d.ContactId == withdrawn.Id).LastError));

        // Editing while it is being sent is refused; cancelling stops the waiting email.
        await Status(await admin.PutAsJsonAsync(U($"/api/v1/customer-notices/{notice.Notice.Id}"), new { revision = 2, note = "x" }), HttpStatusCode.Conflict);
        var cancelled = await Expect<Detail>(await sm.PostAsJsonAsync(U($"/api/v1/customer-notices/{notice.Notice.Id}/cancel"), new { note = "Wrong fix version." }));
        Assert.Equal("cancelled", cancelled.Notice.State);
        Relay.Busy.TryRemove(one, out _);
        await factory.ExecuteAsOwnerAsync($"UPDATE aftory.jobs SET run_after = now() - interval '1 second' WHERE tenant_id = '{tenant}' AND type = 'notice.deliver' AND state = 'queued'");
        await DrainAsync();
        Assert.Empty(Relay.To(one));
        Assert.Empty(Relay.To(two));
        Assert.All((await GetAsync(admin, notice.Notice.Id)).Deliveries, d => Assert.Equal("cancelled", d.Status));
        Assert.Equal(HttpStatusCode.Conflict, (await sm.PostAsJsonAsync(U($"/api/v1/customer-notices/{notice.Notice.Id}/cancel"), new { note = "again" })).StatusCode);
    }
}
