// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Platform;
using Aftory.UnitTests;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-103 acceptance (docs/84 §7): a customer reads its own installations, advisories, SBOM and VEX with a link that
/// expires and can be withdrawn, sees nothing of another customer or organisation and nothing it was not told, and every
/// use is in the audit.
/// </summary>
public class CustomerViewTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string Ghsa = "GHSA-5crp-9r3c-p9vr";
    private const string Internal = "Internal reasoning of the lab team";
    private const string View = "public/customer-view";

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

        var sbom = """{"bomFormat":"CycloneDX","specVersion":"1.6","version":1,"components":[{"type":"library","name":"Acme.Json","version":"1.2.0"}]}""";
        foreach (var r in releases.Values)
        {
            Assert.Equal(HttpStatusCode.Accepted, (await admin.PostAsync(U($"releases/{r}/sbom-imports"),
                new StringContent(sbom, Encoding.UTF8, "application/vnd.cyclonedx+json"))).StatusCode);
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

    private async Task<(HttpClient Client, string Id, string Code)> LinkAsync(Lab lab, string customer, bool sbom = true, bool vex = true)
    {
        var issued = await Json(await lab.Security.PostAsJsonAsync(U($"customers/{lab.Customers[customer]}/access-links"),
            new { label = $"IT team {customer}", lifetimeDays = 30, includeSbom = sbom, includeVex = vex }), HttpStatusCode.Created);
        return (Bearer(S(issued["code"])), S(issued["link"]!["id"]), S(issued["code"]));
    }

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
        var (a, _, code) = await LinkAsync(lab, "a");
        var (b, _, _) = await LinkAsync(lab, "b");
        var (c, _, _) = await LinkAsync(lab, "c");
        var affected = lab.Releases["lab-app-b101"];
        var repaired = lab.Releases["lab-app-b102"];

        // Before anybody told the customer: its installation and version, but not a word about the open vulnerabilities.
        var before = await Json(await a.GetAsync(U(View)));
        Assert.Equal(("Customer A", 1), (S(before["customer"]), N(before["installationsTotal"])));
        var installation = before["installations"]!.AsArray().Single()!;
        Assert.Equal(("lab-cust-a-prod", "Lab App", "production", "1.4.0", 1, 0, "supported"), (S(installation["externalId"]), S(installation["product"]), S(installation["environment"]),
            S(installation["versions"]!.AsArray().Single()), N(installation["nodes"]), N(installation["nodesNotConfirmed"]), S(installation["support"])));
        Assert.NotNull(installation["supportUntil"]);
        var release = before["releases"]!.AsArray().Single()!;
        Assert.Equal((affected.ToString(), "cyclonedx-json", 1), (S(release["id"]), S(release["sbomFormat"]), N(release["vexStatements"])));
        Assert.Empty(before["notices"]!.AsArray());
        Assert.DoesNotContain(Ghsa, before.ToJsonString(), StringComparison.Ordinal);
        var vex = await a.GetStringAsync(U($"{View}/releases/{affected}/vex"));
        Assert.Equal(["CVE-2026-20001"], JsonNode.Parse(vex)!["statements"]!.AsArray().Select(s => S(s!["vulnerability"]!["name"])));
        // Members see the same before they hand out a link, and how much is kept back.
        var preview = await Json(await lab.Viewer.GetAsync(U($"customers/{lab.Customers["a"]}/customer-view")));
        Assert.Equal((2, "Customer A"), (N(preview["assessmentsHeldBack"]), S(preview["view"]!["customer"])));

        // An approved notice is not a sent one.
        var notice = await SendNoticeAsync(lab);
        Assert.Empty((await Json(await a.GetAsync(U(View))))["notices"]!.AsArray());
        await Json(await lab.Admin.PostAsJsonAsync(U($"customer-notices/{notice}/send"), new { revision = 1 }), HttpStatusCode.Accepted);
        await DrainAsync();

        var told = await Json(await a.GetAsync(U(View)));
        var sent = told["notices"]!.AsArray().Single()!;
        Assert.Equal((Ghsa, "Lab App", false), (S(sent["vulnerability"]), S(sent["product"]), sent["followUp"]!.GetValue<bool>()));
        Assert.Contains("lab-cust-a-prod", S(sent["pl"]!["body"]), StringComparison.Ordinal);
        Assert.Equal(["lab-cust-a-prod:affected"], sent["installations"]!.AsArray().Select(i => $"{S(i!["installationExternalId"])}:{S(i["impact"])}"));
        // C was asked to check: nothing is confirmed there, and it is not reported as fine.
        var unclear = await Json(await c.GetAsync(U(View)));
        Assert.Equal("not_confirmed", S(unclear["notices"]![0]!["installations"]![0]!["impact"]));
        Assert.Equal(("unknown", 0), (S(unclear["installations"]![0]!["support"]), unclear["releases"]!.AsArray().Count));
        // B's installation was resolved, so it got no notice, and its approved "fixed" stays unsaid.
        var quiet = await Json(await b.GetAsync(U(View)));
        Assert.Empty(quiet["notices"]!.AsArray());
        Assert.Equal(0, N(quiet["releases"]![0]!["vexStatements"]));

        // The VEX document follows what was told, without the team's reasons and references; the other open one stays out.
        foreach (var (format, media) in new[] { ("openvex", "application/json"), ("cyclonedx", "application/vnd.cyclonedx+json") })
        {
            var file = await a.GetAsync(U($"{View}/releases/{affected}/vex?format={format}"));
            Assert.Equal((HttpStatusCode.OK, media), (file.StatusCode, file.Content.Headers.ContentType!.MediaType));
            var text = await file.Content.ReadAsStringAsync();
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
        Assert.DoesNotContain("Unsent draft", await a.GetStringAsync(U(View)), StringComparison.Ordinal);

        // Files: the customer's own version only.
        var sbom = await a.GetAsync(U($"{View}/releases/{affected}/sbom"));
        Assert.Contains("Acme.Json", await sbom.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(("attachment", "lab-app-lab-app-b101-sbom.cdx.json"), (sbom.Content.Headers.ContentDisposition!.DispositionType, sbom.Content.Headers.ContentDisposition.FileName));
        foreach (var path in new[] { $"releases/{repaired}/sbom", $"releases/{repaired}/vex", $"releases/{Guid.NewGuid()}/sbom" })
        {
            await Json(await a.GetAsync(U($"{View}/{path}")), HttpStatusCode.NotFound);
        }

        await Json(await a.GetAsync(U($"{View}/releases/{affected}/vex?format=pdf")), HttpStatusCode.BadRequest);

        // Nothing of the other customers, in any answer; nothing outside the view, with the same code.
        var everything = told.ToJsonString() + vex;
        foreach (var other in new[] { "cust-b", "cust-c", "Customer B", "Customer C", "Desk a", "IT team" })
        {
            Assert.DoesNotContain(other, everything, StringComparison.Ordinal);
        }

        foreach (var path in new[] { "customers", "installations", "me", $"customers/{lab.Customers["a"]}/access-links", $"releases/{affected}/vex" })
        {
            await Json(await a.GetAsync(U(path)), HttpStatusCode.Unauthorized);
        }

        // Every opening and every file is on record, and the code is nowhere.
        var audit = await AuditAsync(lab.Tenant, "customer_%");
        Assert.Contains(audit, r => r.StartsWith("customer_view.opened", StringComparison.Ordinal) && r.Contains(lab.Customers["a"].ToString(), StringComparison.Ordinal));
        Assert.Equal(4, audit.Count(r => r.StartsWith("customer_view.downloaded", StringComparison.Ordinal)));
        Assert.DoesNotContain(code, string.Join('\n', audit) + string.Join('\n', factory.Logs.Entries), StringComparison.Ordinal);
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
        var (b, _, _) = await LinkAsync(lab, "b");
        Assert.Empty((await Json(await b.GetAsync(U(View))))["advisories"]!.AsArray());

        var prepared = await Json(await lab.Admin.PostAsJsonAsync(U($"public-advisories/{id}/prepare"), new { revision = 1 }));
        await Json(await lab.Admin.PostAsJsonAsync(U($"public-advisories/{id}/publish"), new
        {
            revision = 2,
            sha256 = S(prepared["prepared"]!["sha256"]),
            signature = key.Sign(await lab.Admin.GetByteArrayAsync(U($"public-advisories/{id}/prepared/json"))),
        }));
        var view = await Json(await b.GetAsync(U(View)));
        var advisory = view["advisories"]!.AsArray().Single()!;
        var year = DateTimeOffset.UtcNow.Year;
        Assert.Equal(($"LAB-SA-{year}-0001", 1, $"https://lab.example.test/advisories/{year}/lab-sa-{year}-0001.html"), (S(advisory["trackingId"]), N(advisory["version"]), S(advisory["url"])));
        Assert.Equal(["lab-cust-b-prod:fixed"], advisory["installations"]!.AsArray().Select(i => $"{S(i!["installationExternalId"])}:{S(i["impact"])}"));
        Assert.Equal(1, N(view["releases"]![0]!["vexStatements"]));
        // A customer without the product has nothing to read.
        var (d, _, _) = await LinkAsync(lab, "d");
        Assert.Empty((await Json(await d.GetAsync(U(View))))["advisories"]!.AsArray());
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
        var (plain, plainId, plainCode) = await LinkAsync(lab, "a", sbom: false, vex: false);
        var release = (await Json(await plain.GetAsync(U(View))))["releases"]!.AsArray().Single()!;
        Assert.Null(release["sbomFormat"]);
        Assert.Null(release["vexStatements"]);
        await Json(await plain.GetAsync(U($"{View}/releases/{S(release["id"])}/sbom")), HttpStatusCode.NotFound);
        await Json(await plain.GetAsync(U($"{View}/releases/{S(release["id"])}/vex")), HttpStatusCode.NotFound);

        // The list never repeats the code and shows the last use.
        var list = await Json(await lab.Viewer.GetAsync(U(links)));
        Assert.DoesNotContain(plainCode, list.ToJsonString(), StringComparison.Ordinal);
        Assert.NotNull(list["items"]![0]!["lastUsedAt"]);

        // Withdrawn and expired links say so to whoever holds them; an unknown code gets the answer of an unknown path.
        await Json(await lab.Operator.PostAsync(U($"customer-access-links/{plainId}/revoke"), null), HttpStatusCode.Forbidden);
        Assert.False((await Json(await lab.Security.PostAsync(U($"customer-access-links/{plainId}/revoke"), null)))["active"]!.GetValue<bool>());
        await Json(await plain.GetAsync(U(View)), HttpStatusCode.Gone);
        var (expiring, expiringId, _) = await LinkAsync(lab, "a");
        await factory.ExecuteAsOwnerAsync($"UPDATE aftory.customer_access_links SET expires_at = now() - interval '1 second' WHERE id = '{expiringId}'");
        await Json(await expiring.GetAsync(U(View)), HttpStatusCode.Gone);
        foreach (var unknown in new[] { "aft_cus_" + new string('A', 43), "aft_pat_" + new string('A', 43), "x", plainCode[..^1] })
        {
            using var client = Bearer(unknown);
            var status = (await client.GetAsync(U(View))).StatusCode;
            Assert.True(status == HttpStatusCode.NotFound, $"{unknown[..Math.Min(8, unknown.Length)]}: {status}");
        }

        Assert.Equal(["revoked", "expired"], (await AuditAsync(lab.Tenant, "customer_access.denied")).Select(r => r.Contains("\"revoked\"", StringComparison.Ordinal) ? "revoked" : "expired"));

        // Archiving the customer ends its links for good.
        var (archived, _, _) = await LinkAsync(lab, "d");
        await Json(await archived.GetAsync(U(View)));
        await Json(await lab.Admin.PostAsJsonAsync(U($"customers/{lab.Customers["d"]}/archive"), new { reason = "Contract ended." }));
        await Json(await archived.GetAsync(U(View)), HttpStatusCode.Gone);
        await Json(await lab.Admin.PostAsJsonAsync(U($"customers/{lab.Customers["d"]}/access-links"), new { label = "x" }), HttpStatusCode.Conflict);
        await Json(await lab.Admin.PostAsJsonAsync(U($"customers/{lab.Customers["d"]}/reactivate"), new { reason = "Contract renewed." }));
        await Json(await archived.GetAsync(U(View)), HttpStatusCode.Gone);

        // Ten working links at most; the withdrawn and the expired one do not count.
        var made = await Task.WhenAll(Enumerable.Range(0, 12).Select(i => lab.Admin.PostAsJsonAsync(U(links), new { label = $"Link {i}" })));
        Assert.Equal((10, 2), (made.Count(r => r.StatusCode == HttpStatusCode.Created), made.Count(r => r.StatusCode == HttpStatusCode.Conflict)));
    }
}

/// <summary>An installation whose operator left the customer view off, which is the default.</summary>
public sealed class CustomerViewOffFactory : PostgresApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("CustomerView:Enabled", "false");
    }
}

/// <summary>An operator who lets one address make three requests a minute.</summary>
public sealed class CustomerViewLimitFactory : PostgresApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("CustomerView:RequestsPerAddressPerMinute", "3");
    }
}

public class CustomerViewSwitchTests(CustomerViewOffFactory off, CustomerViewLimitFactory limited)
    : IClassFixture<CustomerViewOffFactory>, IClassFixture<CustomerViewLimitFactory>
{
    private static Uri U(string path) => new("/api/v1/" + path, UriKind.Relative);

    [Fact]
    public async Task Switched_off_no_link_is_made_and_none_opens()
    {
        Assert.False(new Infrastructure.CustomerAccess.CustomerViewOptions().Enabled);
        await off.EnsureMigratedAsync();
        var user = await off.UserAsync("admin");
        var admin = await off.SessionAsync(user, await off.TenantAsync(user));
        var customer = (await (await admin.PostAsJsonAsync(U("customers"), new { externalId = "c-1", name = "C" })).Content.ReadFromJsonAsync<JsonObject>())!["id"]!.GetValue<Guid>();
        Assert.False((await admin.GetFromJsonAsync<JsonObject>(U($"customers/{customer}/access-links")))!["enabled"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(U($"customers/{customer}/access-links"), new { label = "x" })).StatusCode);

        var code = Domain.CustomerAccess.CustomerAccessRules.Create();
        var tenant = (await admin.GetFromJsonAsync<JsonObject>(U("me")))!["memberships"]![0]!["tenantId"]!.GetValue<Guid>();
        await off.ExecuteAsOwnerAsync($"""
            INSERT INTO aftory.customer_access_links (id, tenant_id, customer_id, label, code_hash, prefix, include_sbom, include_vex, created_at, created_by, expires_at)
            VALUES ('{Guid.NewGuid()}', '{tenant}', '{customer}', 'x', '{Domain.CustomerAccess.CustomerAccessRules.Hash(code)}', 'aft_cus_xxxx', true, true, now(), '{user}', now() + interval '1 day')
            """);
        using var client = off.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", code);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(U("public/customer-view"))).StatusCode);
    }

    [Fact]
    public async Task One_address_cannot_try_codes_without_end()
    {
        await limited.EnsureMigratedAsync();
        using var client = limited.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var statuses = new List<HttpStatusCode>();
        HttpResponseMessage? last = null;
        for (var i = 0; i < 4; i++)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Domain.CustomerAccess.CustomerAccessRules.Create());
            last = await client.GetAsync(U("public/customer-view"));
            statuses.Add(last.StatusCode);
        }

        Assert.Equal([HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.TooManyRequests], statuses);
        Assert.NotNull(last!.Headers.RetryAfter);
    }
}
