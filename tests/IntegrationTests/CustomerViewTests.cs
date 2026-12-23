// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.CustomerAccess;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.CustomerAccess;
using Aftory.Infrastructure.Platform;
using Aftory.UnitTests;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-103 acceptance (docs/84 §9), the whole way: Aftory encrypts and sends, a real portal in memory keeps, and the link's
/// key opens. A customer reads its own installations, notices, SBOM and VEX, sees nothing of another customer and nothing
/// it was not told, and the portal holds nothing it could read.
/// </summary>
public class CustomerViewTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string Ghsa = "GHSA-5crp-9r3c-p9vr";
    private const string Sbom = """{"bomFormat":"CycloneDX","specVersion":"1.6","version":1,"components":[{"type":"library","name":"Acme.Json","version":"1.2.0"}]}""";
    private const string Internal = "Internal reasoning of the lab team";

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private sealed record Lab(Guid Tenant, Guid AdminId, HttpClient Admin, HttpClient Security, HttpClient Operator, HttpClient Viewer, Guid Product,
        Dictionary<string, Guid> Releases, Dictionary<string, Guid> Customers);

    private static Uri U(string path) => new("/api/v1/" + path, UriKind.Relative);

    private static string S(JsonNode? node) => node!.GetValue<string>();

    private static int N(JsonNode? node) => node!.GetValue<int>();

    private static string At(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);

    private static string Fixture(string dir, string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", dir, name));

    private static async Task<JsonNode> Json(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{response.StatusCode} (expected {status}): {body}");
        return body.Length == 0 ? new JsonObject() : JsonNode.Parse(body)!;
    }

    private static async Task<Guid> New(HttpClient client, string path, object body) =>
        (await Json(await client.PostAsJsonAsync(U(path), body), HttpStatusCode.Created))["id"]!.GetValue<Guid>();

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

    private static async Task AssessAsync(HttpClient sm, Guid release, string vulnerability, string outcome)
    {
        var put = new HttpRequestMessage(HttpMethod.Put, U($"releases/{release}/assessments/{vulnerability}"))
        {
            Content = JsonContent.Create(new { outcome, reason = $"{Internal}: {outcome}.", evidenceRefs = new[] { "SEC-1" } }),
        };
        put.Headers.IfMatch.Add(new EntityTagHeaderValue("\"0\""));
        var draft = await Json(await sm.SendAsync(put));
        var approve = new HttpRequestMessage(HttpMethod.Post, U($"assessments/{S(draft["id"])}/approve"));
        approve.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{N(draft["revision"])}\""));
        await Json(await sm.SendAsync(approve));
    }

    /// <summary>Customer a runs the affected build with an SBOM, b the fixed one on a confirmed scope, c has no evidence; d has no installation.</summary>
    private async Task<Lab> LabAsync()
    {
        var adminId = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(adminId);
        var admin = await factory.SessionAsync(adminId, tenant);
        async Task<HttpClient> Member(string name, Role role)
        {
            var user = await factory.UserAsync(name);
            await factory.AddMemberAsync(tenant, user, role);
            return await factory.SessionAsync(user, tenant);
        }

        var sm = await Member("security", Role.SecurityManager);
        var product = await New(admin, "products", new { externalId = "lab-app", name = "Lab App" });
        var releases = new Dictionary<string, Guid>();
        foreach (var r in new[] { "lab-app-b101", "lab-app-b102" })
        {
            releases[r] = (await Json(await admin.PostAsync(U($"products/{product}/releases"),
                new StringContent(Fixture("releases", $"{r}.json"), Encoding.UTF8, "application/json")), HttpStatusCode.Created))["id"]!.GetValue<Guid>();
        }

        foreach (var r in releases.Values)
        {
            Assert.Equal(HttpStatusCode.Accepted, (await admin.PostAsync(U($"releases/{r}/sbom-imports"),
                new StringContent(Sbom, Encoding.UTF8, "application/vnd.cyclonedx+json"))).StatusCode);
        }

        // A new SBOM sends decisions back for review, so it is read before the decisions are made.
        await DrainAsync();
        await AssessAsync(sm, releases["lab-app-b101"], Ghsa, "affected");
        await AssessAsync(sm, releases["lab-app-b101"], "CVE-2026-20001", "not_affected");
        await AssessAsync(sm, releases["lab-app-b101"], "CVE-2026-20002", "affected");
        await AssessAsync(sm, releases["lab-app-b102"], Ghsa, "fixed");
        var customers = new Dictionary<string, Guid>();
        var installations = new Dictionary<string, Guid>();
        foreach (var k in new[] { "a", "b", "c", "d" })
        {
            customers[k] = await New(admin, "customers", new { externalId = $"cust-{k}", name = $"Customer {k.ToUpperInvariant()}" });
            if (k != "d")
            {
                installations[k] = await New(admin, "installations", new { externalId = $"lab-cust-{k}-prod", customerId = customers[k], productId = product, environment = "production" });
            }
        }

        await New(admin, $"installations/{installations["a"]}/nodes", new { externalId = "a1", nodeType = "server" });
        await New(admin, $"installations/{installations["b"]}/nodes", new { externalId = "b1", nodeType = "server" });
        var source = S((await Json(await admin.PostAsJsonAsync(U("sources"), new { name = "Lab collector", type = "collector", allowedKinds = new[] { "runtime" } }),
            HttpStatusCode.Created))["source"]!["id"]);
        await Json(await admin.PutAsJsonAsync(U($"sources/{source}/scope"), new { installationIds = new[] { installations["a"], installations["b"] }, nodeIds = Array.Empty<Guid>() }));
        await Json(await admin.PostAsync(U($"sources/{source}/activate"), null));
        using var collector = Bearer(S((await Json(await admin.PostAsync(U($"sources/{source}/credentials"), null), HttpStatusCode.Created))["token"]));
        foreach (var (build, installation, node) in new[] { ("b2", "lab-cust-a-prod", "a1"), ("a1", "lab-cust-b-prod", "b1") })
        {
            var doc = JsonNode.Parse(Fixture("lab-events", $"{build}.json"))!.AsObject();
            doc["eventId"] = $"m-{Guid.NewGuid():N}";
            doc["installationExternalId"] = installation;
            doc["nodeExternalId"] = node;
            doc["observedAt"] = At(DateTimeOffset.UtcNow.AddMinutes(-10));
            doc["processStartedAt"] = At(DateTimeOffset.UtcNow.AddMinutes(-15));
            await Json(await collector.PostAsync(U("ingest/events"), new StringContent(doc.ToJsonString(), Encoding.UTF8, "application/json")), HttpStatusCode.Accepted);
        }

        foreach (var k in new[] { "a", "b" })
        {
            await Json(await admin.PostAsJsonAsync(U($"installations/{installations[k]}/topology-observations"),
                new { nodeExternalIds = new[] { $"{k}1" }, confirmedAt = At(DateTimeOffset.UtcNow.AddMinutes(-1)), source = "customer-confirmation" }), HttpStatusCode.Created);
        }

        var policy = new HttpRequestMessage(HttpMethod.Put, U($"products/{product}/lifecycle-policy"))
        {
            Content = JsonContent.Create(new
            {
                effectiveFrom = DateTimeOffset.UtcNow,
                channels = new[] { new { name = "stable", isDefault = true, releases = new[] { new { releaseId = releases["lab-app-b101"], supportUntil = DateTimeOffset.UtcNow.AddYears(2) } },
                    recommendedReleaseId = releases["lab-app-b101"], allowedReleaseIds = Array.Empty<Guid>() } },
                exceptions = Array.Empty<object>(),
            }),
        };
        policy.Headers.IfMatch.Add(new EntityTagHeaderValue("\"0\""));
        Assert.True((await admin.SendAsync(policy)).IsSuccessStatusCode);
        await DrainAsync();
        return new(tenant, adminId, admin, sm, await Member("operator", Role.Operator), await Member("viewer", Role.Viewer), product, releases, customers);
    }

    private HttpClient Bearer(string token)
    {
        var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private sealed record Link(string Id, string Address)
    {
        public string Key => Address.Split('.')[^1];
    }

    private static async Task<Link> LinkAsync(Lab lab, string customer, bool sbom = true, bool vex = true)
    {
        var issued = await Json(await lab.Security.PostAsJsonAsync(U($"customers/{lab.Customers[customer]}/access-links"),
            new { label = $"IT team {customer}", lifetimeDays = 30, includeSbom = sbom, includeVex = vex }), HttpStatusCode.Created);
        return new(S(issued["link"]!["id"]), S(issued["address"]));
    }

    private Task<int> SyncAsync() => factory.Services.GetRequiredService<CustomerPortalSync>().RunDueAsync(CancellationToken.None);

    /// <summary>What the worker does over the next hours: every link is due again.</summary>
    private async Task<int> LaterAsync(Lab lab)
    {
        await factory.ExecuteAsOwnerAsync($"UPDATE aftory.customer_access_links SET published_at = published_at - interval '2 hours', retry_at = NULL WHERE tenant_id = '{lab.Tenant}'");
        return await SyncAsync();
    }

    private async Task<JsonNode> ReadAsync(Link link)
    {
        var (status, document) = await factory.Portal.OpenAsync(link.Address);
        Assert.Equal(HttpStatusCode.OK, status);
        return document!;
    }

    private async Task<HttpStatusCode> StatusAsync(Link link) => (await factory.Portal.OpenAsync(link.Address)).Status;

    private static async Task<JsonNode> StateAsync(Lab lab, string customer, Link link) =>
        (await Json(await lab.Viewer.GetAsync(U($"customers/{lab.Customers[customer]}/access-links"))))["items"]!.AsArray().Single(l => S(l!["id"]) == link.Id)!;

    private static string FileOf(JsonNode document, string type) => Encoding.UTF8.GetString(Convert.FromBase64String(S(document["files"]!.AsArray().Single(f => S(f!["type"]) == type)!["content"])));

    private static async Task<Guid> SendNoticeAsync(Lab lab)
    {
        foreach (var k in new[] { "a", "c" })
        {
            await Json(await lab.Admin.PostAsJsonAsync(U($"customers/{lab.Customers[k]}/security-contacts"), new
            {
                name = $"Desk {k}",
                email = $"desk-{Guid.NewGuid():N}@cust-{k}.test",
                role = "security",
                language = "en",
                verified = true,
                verificationNote = "Confirmed by phone.",
            }), HttpStatusCode.Created);
        }

        var settings = await Json(await lab.Admin.GetAsync(U("customer-notice-settings")));
        await Json(await lab.Admin.PutAsJsonAsync(U("customer-notice-settings"), new { senderIds = new[] { lab.AdminId }, revision = N(settings["revision"]) }));
        var created = await Json(await lab.Admin.PostAsJsonAsync(U("customer-notices"), new { productId = lab.Product, vulnerabilityId = Ghsa }), HttpStatusCode.Created);
        var id = created["notice"]!["id"]!.GetValue<Guid>();
        await Json(await lab.Admin.PostAsJsonAsync(U($"customer-notices/{id}/submit"), new { revision = 1 }));
        await Json(await lab.Admin.PostAsJsonAsync(U($"customer-notices/{id}/approve"), new { revision = 1, sha256 = S(created["current"]!["sha256"]) }));
        return id;
    }

    private async Task<List<string>> AuditAsync(Guid tenant, string like)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT action || ' ' || coalesce(details::text, '') FROM aftory.audit_events WHERE tenant_id = @t AND action LIKE @l ORDER BY id", connection);
        command.Parameters.AddWithValue("t", tenant);
        command.Parameters.AddWithValue("l", like);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync())
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }

    [Fact]
    public async Task A_customer_sees_its_own_installations_and_only_what_it_was_told()
    {
        factory.Logs.Recording = true;
        var lab = await LabAsync();
        var (a, b, c) = (await LinkAsync(lab, "a"), await LinkAsync(lab, "b"), await LinkAsync(lab, "c"));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(a));
        await SyncAsync();
        var affected = lab.Releases["lab-app-b101"];

        // Before anybody told the customer: its installation and version, but not a word about the open vulnerabilities.
        var before = await ReadAsync(a);
        var view = before["view"]!;
        Assert.Equal((1, "Customer A", 1), (N(before["version"]), S(view["customer"]), N(view["installationsTotal"])));
        var installation = view["installations"]!.AsArray().Single()!;
        Assert.Equal(("lab-cust-a-prod", "Lab App", "production", "1.4.0", 1, 0, "supported"), (S(installation["externalId"]), S(installation["product"]), S(installation["environment"]),
            S(installation["versions"]!.AsArray().Single()), N(installation["nodes"]), N(installation["nodesNotConfirmed"]), S(installation["support"])));
        Assert.NotNull(installation["supportUntil"]);
        Assert.NotNull(view["linkExpiresAt"]);
        var release = view["releases"]!.AsArray().Single()!;
        Assert.Equal((affected.ToString(), "cyclonedx-json", 1), (S(release["id"]), S(release["sbomFormat"]), N(release["vexStatements"])));
        Assert.Empty(view["notices"]!.AsArray());
        Assert.DoesNotContain(Ghsa, before.ToJsonString() + FileOf(before, "openvex") + FileOf(before, "cyclonedx"), StringComparison.Ordinal);
        Assert.Equal(["CVE-2026-20001"], JsonNode.Parse(FileOf(before, "openvex"))!["statements"]!.AsArray().Select(s => S(s!["vulnerability"]!["name"])));
        // Members see the same before they hand out a link, and how much is kept back.
        var preview = await Json(await lab.Viewer.GetAsync(U($"customers/{lab.Customers["a"]}/customer-view")));
        Assert.Equal((2, "Customer A"), (N(preview["assessmentsHeldBack"]), S(preview["view"]!["customer"])));

        // An approved notice is not a sent one.
        var notice = await SendNoticeAsync(lab);
        await LaterAsync(lab);
        Assert.Empty((await ReadAsync(a))["view"]!["notices"]!.AsArray());
        await Json(await lab.Admin.PostAsJsonAsync(U($"customer-notices/{notice}/send"), new { revision = 1 }), HttpStatusCode.Accepted);
        await DrainAsync();
        await LaterAsync(lab);

        var told = await ReadAsync(a);
        var sent = told["view"]!["notices"]!.AsArray().Single()!;
        Assert.Equal((Ghsa, "Lab App", false), (S(sent["vulnerability"]), S(sent["product"]), sent["followUp"]!.GetValue<bool>()));
        Assert.Contains("lab-cust-a-prod", S(sent["pl"]!["body"]), StringComparison.Ordinal);
        Assert.Equal(["lab-cust-a-prod:affected"], sent["installations"]!.AsArray().Select(i => $"{S(i!["installationExternalId"])}:{S(i["impact"])}"));
        // C was asked to check: nothing is confirmed there, and it is not reported as fine.
        var unclear = (await ReadAsync(c))["view"]!;
        Assert.Equal("not_confirmed", S(unclear["notices"]![0]!["installations"]![0]!["impact"]));
        Assert.Equal(("unknown", 0), (S(unclear["installations"]![0]!["support"]), unclear["releases"]!.AsArray().Count));
        // B's installation was resolved, so it got no notice, and its approved "fixed" stays unsaid.
        var quiet = (await ReadAsync(b))["view"]!;
        Assert.Empty(quiet["notices"]!.AsArray());
        Assert.Equal(0, N(quiet["releases"]![0]!["vexStatements"]));

        // The VEX documents follow what was told, without the team's reasons and references; the other open one stays out.
        foreach (var format in new[] { "openvex", "cyclonedx" })
        {
            var text = FileOf(told, format);
            Assert.Contains(Ghsa, text, StringComparison.Ordinal);
            foreach (var secret in new[] { "CVE-2026-20002", Internal, "SEC-1" })
            {
                Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
            }
        }

        // A draft written after sending is not what the customer was sent.
        var detail = await Json(await lab.Admin.GetAsync(U($"customer-notices/{notice}")));
        var content = detail["content"]!.DeepClone();
        content["en"]!["body"] = "Unsent draft words.";
        await Json(await lab.Admin.PutAsJsonAsync(U($"customer-notices/{notice}"), new { revision = N(detail["notice"]!["revision"]), content }));
        await LaterAsync(lab);
        Assert.DoesNotContain("Unsent draft", (await ReadAsync(a)).ToJsonString(), StringComparison.Ordinal);

        // Files: the customer's own version only, the SBOM byte for byte.
        Assert.All(told["files"]!.AsArray(), f => Assert.Equal(affected.ToString(), S(f!["releaseId"])));
        Assert.Equal(["cyclonedx", "openvex", "sbom"], told["files"]!.AsArray().Select(f => S(f!["type"])).Order(StringComparer.Ordinal));
        Assert.Equal(Sbom, FileOf(told, "sbom"));
        Assert.Equal("lab-app-lab-app-b101-sbom.cdx.json", S(told["files"]!.AsArray().Single(f => S(f!["type"]) == "sbom")!["fileName"]));

        // Nothing of the other customers, in any part.
        var everything = told["view"]!.ToJsonString() + string.Concat(told["files"]!.AsArray().Select(f => FileOf(told, S(f!["type"]))));
        foreach (var other in new[] { "cust-b", "cust-c", "Customer B", "Customer C", "Desk a", "IT team" })
        {
            Assert.DoesNotContain(other, everything, StringComparison.Ordinal);
        }

        // The portal got nothing readable: no names, no findings, no key; and neither the audit nor a log line has the key.
        var wire = string.Join('\n', factory.Portal.Line.Seen);
        foreach (var plain in new[] { "Customer A", "cust-a", "Lab App", "IT team", Ghsa, a.Key, lab.Tenant.ToString(), lab.Customers["a"].ToString() })
        {
            Assert.DoesNotContain(plain, wire, StringComparison.OrdinalIgnoreCase);
        }

        var audit = await AuditAsync(lab.Tenant, "customer_%");
        Assert.Contains(audit, r => r.StartsWith("customer_view.opened", StringComparison.Ordinal) && r.Contains(lab.Customers["a"].ToString(), StringComparison.Ordinal));
        Assert.Equal(3, audit.Count(r => r.StartsWith("customer_access.published", StringComparison.Ordinal)));
        Assert.DoesNotContain(a.Key, string.Join('\n', audit) + string.Join('\n', factory.Logs.Entries), StringComparison.Ordinal);
        Assert.True(N((await StateAsync(lab, "a", a))["opens"]) >= 3);
    }

    [Fact]
    public async Task A_published_advisory_reaches_every_customer_of_the_product()
    {
        var lab = await LabAsync();
        var key = new TestPgp();
        await Json(await lab.Admin.PutAsJsonAsync(U("public-advisory-settings"), new
        {
            revision = 0,
            publisherName = "Lab Org",
            publisherNamespace = "https://lab.example.test",
            baseUrl = "https://lab.example.test/advisories",
            idPrefix = "LAB-SA",
            signingKey = key.PublicKey,
        }));
        var notice = await SendNoticeAsync(lab);
        var id = S((await Json(await lab.Admin.PostAsJsonAsync(U("public-advisories"), new { noticeId = notice, language = "en" }), HttpStatusCode.Created))["advisory"]!["id"]);
        // A customer without the product has nothing to read.
        var (b, d) = (await LinkAsync(lab, "b"), await LinkAsync(lab, "d"));
        await SyncAsync();
        Assert.Empty((await ReadAsync(b))["view"]!["advisories"]!.AsArray());

        var prepared = await Json(await lab.Admin.PostAsJsonAsync(U($"public-advisories/{id}/prepare"), new { revision = 1 }));
        await Json(await lab.Admin.PostAsJsonAsync(U($"public-advisories/{id}/publish"), new
        {
            revision = 2,
            sha256 = S(prepared["prepared"]!["sha256"]),
            signature = key.Sign(await lab.Admin.GetByteArrayAsync(U($"public-advisories/{id}/prepared/json"))),
        }));
        await LaterAsync(lab);
        var view = (await ReadAsync(b))["view"]!;
        var advisory = view["advisories"]!.AsArray().Single()!;
        var year = DateTimeOffset.UtcNow.Year;
        Assert.Equal(($"LAB-SA-{year}-0001", 1, $"https://lab.example.test/advisories/{year}/lab-sa-{year}-0001.html"), (S(advisory["trackingId"]), N(advisory["version"]), S(advisory["url"])));
        Assert.Equal(["lab-cust-b-prod:fixed"], advisory["installations"]!.AsArray().Select(i => $"{S(i!["installationExternalId"])}:{S(i["impact"])}"));
        Assert.Equal(1, N(view["releases"]![0]!["vexStatements"]));
        Assert.Empty((await ReadAsync(d))["view"]!["advisories"]!.AsArray());
    }

    [Fact]
    public async Task A_link_expires_can_be_withdrawn_and_opens_only_what_it_was_made_for()
    {
        var lab = await LabAsync();
        var links = $"customers/{lab.Customers["a"]}/access-links";
        foreach (var client in new[] { lab.Operator, lab.Viewer })
        {
            await Json(await client.PostAsJsonAsync(U(links), new { label = "x" }), HttpStatusCode.Forbidden);
        }

        foreach (var bad in new object[] { new { label = " " }, new { label = new string('x', 101) }, new { label = "x", lifetimeDays = 3650 } })
        {
            await Json(await lab.Admin.PostAsJsonAsync(U(links), bad), HttpStatusCode.BadRequest);
        }

        await Json(await lab.Admin.PostAsJsonAsync(U($"customers/{Guid.NewGuid()}/access-links"), new { label = "x" }), HttpStatusCode.NotFound);
        var plain = await LinkAsync(lab, "a", sbom: false, vex: false);
        Assert.StartsWith(TestPortal.Url + "/#", plain.Address, StringComparison.Ordinal);
        Assert.Equal("waiting", S((await StateAsync(lab, "a", plain))["portal"]));
        await SyncAsync();
        var document = await ReadAsync(plain);
        var release = document["view"]!["releases"]!.AsArray().Single()!;
        Assert.Null(release["sbomFormat"]);
        Assert.Null(release["vexStatements"]);
        Assert.Empty(document["files"]!.AsArray());

        // The list never repeats the key. A link that is up to date is left alone.
        Assert.DoesNotContain(plain.Key, (await StateAsync(lab, "a", plain)).ToJsonString(), StringComparison.Ordinal);
        Assert.Equal("sent", S((await StateAsync(lab, "a", plain))["portal"]));
        Assert.Equal(0, await SyncAsync());

        // Withdrawn: gone from the portal with the next round, for good, and the key is forgotten here.
        await Json(await lab.Operator.PostAsync(U($"customer-access-links/{plain.Id}/revoke"), null), HttpStatusCode.Forbidden);
        var revoked = await Json(await lab.Security.PostAsync(U($"customer-access-links/{plain.Id}/revoke"), null));
        Assert.Equal((false, "removing"), (revoked["active"]!.GetValue<bool>(), S(revoked["portal"])));
        Assert.Equal(1, await SyncAsync());
        Assert.Equal(HttpStatusCode.Gone, await StatusAsync(plain));
        var ended = await StateAsync(lab, "a", plain);
        Assert.Equal(("removed", 1), (S(ended["portal"]), N(ended["opens"])));
        Assert.Single(await AuditAsync(lab.Tenant, "customer_view.opened"));
        Assert.Equal(0, await SyncAsync());

        // Expired: the portal stops by itself, without a word from Aftory, and Aftory still has it removed.
        var expiring = await LinkAsync(lab, "a");
        await SyncAsync();
        factory.Portal.Time.Ahead = TimeSpan.FromDays(31);
        Assert.Equal(HttpStatusCode.Gone, await StatusAsync(expiring));
        factory.Portal.Time.Ahead = TimeSpan.Zero;
        await factory.ExecuteAsOwnerAsync($"UPDATE aftory.customer_access_links SET expires_at = now() - interval '1 second' WHERE id = '{expiring.Id}'");
        Assert.Equal(1, await SyncAsync());
        Assert.Equal(HttpStatusCode.Gone, await StatusAsync(expiring));

        // Withdrawn before anything was sent: there is nothing to remove, and the portal is not asked.
        var unsent = await LinkAsync(lab, "a");
        var calls = factory.Portal.Line.Seen.Count;
        await Json(await lab.Security.PostAsync(U($"customer-access-links/{unsent.Id}/revoke"), null));
        Assert.Equal(1, await SyncAsync());
        Assert.Equal(calls, factory.Portal.Line.Seen.Count);

        // Archiving the customer ends its links for good.
        var archived = await LinkAsync(lab, "d");
        await SyncAsync();
        await ReadAsync(archived);
        await Json(await lab.Admin.PostAsJsonAsync(U($"customers/{lab.Customers["d"]}/archive"), new { reason = "Contract ended." }));
        await SyncAsync();
        Assert.Equal(HttpStatusCode.Gone, await StatusAsync(archived));
        await Json(await lab.Admin.PostAsJsonAsync(U($"customers/{lab.Customers["d"]}/access-links"), new { label = "x" }), HttpStatusCode.Conflict);
        await Json(await lab.Admin.PostAsJsonAsync(U($"customers/{lab.Customers["d"]}/reactivate"), new { reason = "Contract renewed." }));
        await SyncAsync();
        Assert.Equal(HttpStatusCode.Gone, await StatusAsync(archived));
        Assert.Equal(["customer_archived", "person", "person"], (await AuditAsync(lab.Tenant, "customer_access.revoked"))
            .Select(r => r.Contains("customer_archived", StringComparison.Ordinal) ? "customer_archived" : "person").Order(StringComparer.Ordinal));
        Assert.Equal(4, (await AuditAsync(lab.Tenant, "customer_access.removed")).Count);

        // Ten working links at most; the ended ones do not count.
        var made = await Task.WhenAll(Enumerable.Range(0, 12).Select(i => lab.Admin.PostAsJsonAsync(U(links), new { label = $"Link {i}" })));
        Assert.Equal((10, 2), (made.Count(r => r.StatusCode == HttpStatusCode.Created), made.Count(r => r.StatusCode == HttpStatusCode.Conflict)));
        Assert.Equal(10, await SyncAsync());
    }

    [Fact]
    public async Task A_portal_that_fails_is_named_and_a_withdrawal_waits_for_it()
    {
        var lab = await LabAsync();
        var line = factory.Portal.Line;
        var (first, second) = (await LinkAsync(lab, "a"), await LinkAsync(lab, "b"));
        async Task<(string Portal, string? Error)> State(string customer, Link link)
        {
            var state = await StateAsync(lab, customer, link);
            return (S(state["portal"]), state["lastError"]?.GetValue<string>());
        }

        async Task RetryNow() => await factory.ExecuteAsOwnerAsync("UPDATE aftory.customer_access_links SET retry_at = NULL");

        try
        {
            // One call finds out; both links say so, and neither is tried again at once.
            line.Instead = _ => null;
            var calls = line.Seen.Count;
            Assert.Equal(0, await SyncAsync());
            Assert.Equal(calls + 1, line.Seen.Count);
            Assert.Equal(("failed", "unreachable"), await State("a", first));
            Assert.Equal(("failed", "unreachable"), await State("b", second));
            await SyncAsync();
            Assert.Equal(calls + 1, line.Seen.Count);

            foreach (var (status, error) in new[]
                     {
                         (HttpStatusCode.Unauthorized, "token"), (HttpStatusCode.Found, "not_a_portal"), (HttpStatusCode.NotFound, "not_a_portal"),
                         (HttpStatusCode.RequestEntityTooLarge, "too_large"), (HttpStatusCode.BadGateway, "http_502"),
                     })
            {
                line.Instead = _ => new HttpResponseMessage(status);
                await RetryNow();
                await SyncAsync();
                Assert.Equal(("failed", error), await State("a", first));
            }

            // A web server that answers everything with a page is not a portal.
            line.Instead = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>hello</html>") };
            await RetryNow();
            await SyncAsync();
            Assert.Equal(("failed", "not_a_portal"), await State("a", first));

            line.Instead = null;
            await RetryNow();
            Assert.Equal(2, await SyncAsync());
            Assert.Equal(("sent", null), await State("a", first));

            // Withdrawn while the portal is away: it stays "removing" until the portal itself confirms.
            await Json(await lab.Security.PostAsync(U($"customer-access-links/{first.Id}/revoke"), null));
            foreach (var answer in new Func<HttpRequestMessage, HttpResponseMessage?>[]
                     {
                         _ => null, _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>hello</html>") },
                         _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { closed = false, opens = 0 }) },
                     })
            {
                line.Instead = answer;
                await RetryNow();
                await SyncAsync();
                Assert.Equal("removing", (await State("a", first)).Portal);
            }

            line.Instead = null;
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(first));
            await RetryNow();
            await SyncAsync();
            Assert.Equal(("removed", null), await State("a", first));
            Assert.Equal(HttpStatusCode.Gone, await StatusAsync(first));
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(second));
        }
        finally
        {
            line.Instead = null;
        }
    }

    [Fact]
    public async Task A_file_opens_with_its_code_and_is_on_record()
    {
        var lab = await LabAsync();
        var path = $"customers/{lab.Customers["a"]}/customer-view/export";
        foreach (var client in new[] { lab.Operator, lab.Viewer })
        {
            await Json(await client.PostAsJsonAsync(U(path), new { }), HttpStatusCode.Forbidden);
        }

        await Json(await lab.Admin.PostAsJsonAsync(U($"customers/{Guid.NewGuid()}/customer-view/export"), new { }), HttpStatusCode.NotFound);
        var calls = factory.Portal.Line.Seen.Count;
        var response = await lab.Security.PostAsJsonAsync(U(path), new { includeSbom = true, includeVex = true });
        Assert.True(response.Headers.CacheControl!.NoStore);
        var file = await Json(response);

        var opened = SnapshotSeal.Open(S(file["code"]), S(file["snapshot"]))!;
        var document = JsonNode.Parse(opened)!;
        Assert.Equal("Customer A", S(document["view"]!["customer"]));
        Assert.Null(document["view"]!["linkExpiresAt"]);
        Assert.Contains("Acme.Json", FileOf(document, "sbom"), StringComparison.Ordinal);
        Assert.Equal(S(file["sha256"]), Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(opened)));

        Assert.Equal(calls, factory.Portal.Line.Seen.Count);
        var audit = Assert.Single(await AuditAsync(lab.Tenant, "customer_view.exported"));
        Assert.Contains(S(file["sha256"]), audit, StringComparison.Ordinal);
        Assert.DoesNotContain(S(file["code"]), audit, StringComparison.Ordinal);

        // Without files unless asked.
        var bare = await Json(await lab.Security.PostAsJsonAsync(U(path), new { }));
        Assert.Empty(JsonNode.Parse(SnapshotSeal.Open(S(bare["code"]), S(bare["snapshot"]))!)!["files"]!.AsArray());
    }
}

/// <summary>An installation without a customer portal, which is the default.</summary>
public sealed class NoCustomerPortalFactory : PostgresApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("CustomerPortal:Url", "");
        builder.UseSetting("CustomerPortal:Token", "");
    }
}

public class NoCustomerPortalTests(NoCustomerPortalFactory factory) : IClassFixture<NoCustomerPortalFactory>
{
    private static Uri U(string path) => new("/api/v1/" + path, UriKind.Relative);

    [Fact]
    public async Task Without_a_portal_no_link_is_made_nothing_is_sent_and_files_still_work()
    {
        await factory.EnsureMigratedAsync();
        var user = await factory.UserAsync("admin");
        var admin = await factory.SessionAsync(user, await factory.TenantAsync(user));
        var customer = (await (await admin.PostAsJsonAsync(U("customers"), new { externalId = "c-1", name = "C" })).Content.ReadFromJsonAsync<JsonObject>())!["id"]!.GetValue<Guid>();

        Assert.Null((await admin.GetFromJsonAsync<JsonObject>(U($"customers/{customer}/access-links")))!["portalUrl"]);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(U($"customers/{customer}/access-links"), new { label = "x" })).StatusCode);
        Assert.Equal(0, await factory.Services.GetRequiredService<CustomerPortalSync>().RunDueAsync(CancellationToken.None));
        Assert.Empty(factory.Portal.Line.Seen);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync(U($"customers/{customer}/customer-view/export"), new { })).StatusCode);
        // There is no way in for a customer, with or without a portal.
        using var outside = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        Assert.Equal(HttpStatusCode.NotFound, (await outside.GetAsync(U("public/customer-view"))).StatusCode);
    }
}
