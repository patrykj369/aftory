// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.CustomerScans;
using Aftory.Infrastructure.InstalledBase;
using Aftory.Infrastructure.Platform;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// T-SCAN-03 (PSCP-169, docs/112), the whole way: a customer's list comes in, every row gets the answer that the evidence and
/// the approved assessments carry, and a reply stays what the customer was told.
/// </summary>
public class CustomerScanTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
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

        await DrainAsync();
        return new(tenant, adminId, admin, sm, await Member("operator", Role.Operator), await Member("viewer", Role.Viewer), product, releases, customers);
    }

    private HttpClient Bearer(string token)
    {
        var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, Guid customer, string list, string query = "")
    {
        using var content = new ByteArrayContent(Encoding.UTF8.GetBytes(list));
        content.Headers.ContentType = new("application/octet-stream");
        return await client.PostAsync(U($"customer-scans?customerId={customer}&title=scan.csv{query}"), content);
    }

    private static async Task<string> AddAsync(HttpClient client, Guid customer, string list) => S((await Json(await SendAsync(client, customer, list), HttpStatusCode.Created))["id"]);

    private const string List = """
        CVE,Package,Installed version,Severity,Host
        GHSA-5crp-9r3c-p9vr,Acme.Json,1.2.0,High,srv-secret
        CVE-2026-20001,Acme.Json,1.2.0,Low,srv-secret
        CVE-2026-20002,Acme.Json,1.2.0,Critical,srv-secret
        CVE-2026-20003,curl,8.1,High,srv-secret
        CVE-2026-20004,Acme.Json,1.2.0,High,srv-secret
        CVE-2026-20005,Acme.Json,1.1.0,High,srv-secret
        """;

    private static IEnumerable<string> Kinds(JsonNode scan) => scan["rows"]!.AsArray().Select(r => S(r!["kind"]) + (r["reason"] is { } reason ? ":" + S(reason) : ""));

    [Fact]
    public async Task Every_row_gets_the_answer_that_the_evidence_and_the_assessments_carry()
    {
        var lab = await LabAsync();
        var scan = await Json(await lab.Viewer.GetAsync(U($"customer-scans/{await AddAsync(lab.Operator, lab.Customers["a"], List)}")));

        Assert.Equal(["update_available", "not_affected", "affected", "not_included", "checking:not_assessed", "checking:other_library_version"], Kinds(scan));
        var first = scan["rows"]![0]!;
        Assert.True(first["confirmed"]!.GetValue<bool>());
        Assert.Contains("which you run. It is fixed in Lab App", S(first["text"]!["en"]), StringComparison.Ordinal);
        Assert.Equal(lab.Releases["lab-app-b102"].ToString(), S(first["targets"]![0]!["id"]));
        Assert.Equal((1, 2), (N(scan["updates"]![0]!["closes"]), N(scan["updates"]![0]!["affected"])));
        // The customer is never shown the internal reasoning; the organisation sees it beside the sentence.
        Assert.Contains(Internal, S(first["assessmentReason"]), StringComparison.Ordinal);
        Assert.DoesNotContain(Internal, S(first["text"]!["en"]) + S(first["text"]!["pl"]), StringComparison.Ordinal);
        // The names of the customer's machines were in the file and are kept nowhere.
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var kept = new NpgsqlCommand($"SELECT count(*) FROM aftory.customer_scans s WHERE tenant_id = '{lab.Tenant}' AND s::text LIKE '%Acme.Json%' AND s::text NOT LIKE '%srv-secret%'", connection);
        Assert.Equal(1L, await kept.ExecuteScalarAsync());
    }

    [Fact]
    public async Task A_customer_on_the_fixed_version_hears_so_and_one_without_evidence_hears_that_it_is_checked()
    {
        var lab = await LabAsync();
        async Task<JsonNode> Scan(string customer) => await Json(await lab.Viewer.GetAsync(U($"customer-scans/{await AddAsync(lab.Security, lab.Customers[customer], Ghsa)}")));

        Assert.Equal(["fixed"], Kinds(await Scan("b")));
        Assert.Equal(["checking:version_unknown"], Kinds(await Scan("c")));
        Assert.Equal(["checking:no_installation"], Kinds(await Scan("d")));
    }

    [Fact]
    public async Task A_reply_is_kept_as_it_was_and_a_later_assessment_shows_as_a_change()
    {
        var lab = await LabAsync();
        var id = await AddAsync(lab.Operator, lab.Customers["a"], List);
        Assert.Equal(HttpStatusCode.NoContent, (await lab.Operator.PutAsJsonAsync(U($"customer-scans/{id}/notes"), new { row = 4, text = "=1+1 <b>ours</b>" })).StatusCode);
        var reply = await Json(await lab.Operator.PostAsync(U($"customer-scans/{id}/replies"), null));
        Assert.Equal(1, N(reply["number"]));
        // Asking again without a change gives the same reply.
        Assert.Equal(S(reply["id"]), S((await Json(await lab.Operator.PostAsync(U($"customer-scans/{id}/replies"), null)))["id"]));
        Assert.Empty((await Json(await lab.Viewer.GetAsync(U("customer-scans/changes"))))["items"]!.AsArray());

        await AssessAsync(lab.Security, lab.Releases["lab-app-b101"], "CVE-2026-20004", "affected");

        var scan = await Json(await lab.Viewer.GetAsync(U($"customer-scans/{id}")));
        Assert.Equal("affected", S(scan["rows"]![4]!["kind"]));
        Assert.Equal(["checking"], scan["rows"]!.AsArray().Where(r => r!["before"] is not null).Select(r => S(r!["before"])));
        Assert.Equal(1, N((await Json(await lab.Viewer.GetAsync(U("customer-scans/changes"))))["items"]![0]!["changed"]));

        var html = await lab.Viewer.GetAsync(U($"customer-scan-replies/{S(reply["id"])}/document?format=html&lang=pl"));
        var page = await html.Content.ReadAsStringAsync();
        Assert.Contains("sandbox", string.Join(' ', html.Headers.GetValues("Content-Security-Policy")), StringComparison.Ordinal);
        Assert.Contains("Sprawdzamy tę pozycję", page, StringComparison.Ordinal);
        Assert.Contains("&lt;b&gt;ours", page, StringComparison.Ordinal);
        Assert.DoesNotContain(Internal, page, StringComparison.Ordinal);
        var book = await (await lab.Viewer.GetAsync(U($"customer-scan-replies/{S(reply["id"])}/document?format=xlsx&lang=en"))).Content.ReadAsByteArrayAsync();
        var rows = Assert.Single(Workbooks.ReadSheets(book, 20, 100, 5));
        Assert.Equal(7, rows.Count);
        Assert.Equal(("CVE-2026-20003", "Not part of the product", "=1+1 <b>ours</b>"), (rows[4][1], rows[4][5], rows[4][7]));
        Assert.Equal("Being checked", rows[5][5]);

        Assert.Equal(2, N((await Json(await lab.Security.PostAsync(U($"customer-scans/{id}/replies"), null)))["number"]));
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Admin.DeleteAsync(U($"customer-scans/{id}"))).StatusCode);
        await Assert.ThrowsAsync<PostgresException>(() => factory.ExecuteAsOwnerAsync($"UPDATE aftory.customer_scan_replies SET number = 9 WHERE scan_id = '{id}'"));
    }

    [Fact]
    public async Task The_longest_list_is_answered_row_by_row()
    {
        var lab = await LabAsync();
        var list = "cve,package,version\n" + string.Concat(Enumerable.Range(0, 5000).Select(i => $"CVE-2025-{10000 + i},library-{i % 900},1.{i}\n"));
        var scan = await Json(await lab.Viewer.GetAsync(U($"customer-scans/{await AddAsync(lab.Operator, lab.Customers["a"], list)}")));
        Assert.Equal(5000, Kinds(scan).Count(k => k == "not_included"));
    }

    [Fact]
    public async Task Bad_input_is_refused_with_a_reason_and_a_viewer_changes_nothing()
    {
        var lab = await LabAsync();
        Assert.Equal("no_identifiers", S((await Json(await SendAsync(lab.Operator, lab.Customers["a"], "Good morning"), HttpStatusCode.BadRequest))["errors"]!["file"]![0]));
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(lab.Operator, Guid.NewGuid(), List)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(lab.Operator, lab.Customers["a"], List, $"&productId={Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await lab.Operator.PostAsync(U($"customer-scans?customerId={lab.Customers["a"]}"), new StringContent(List))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(lab.Viewer, lab.Customers["a"], List)).StatusCode);

        var id = await AddAsync(lab.Operator, lab.Customers["a"], List);
        Assert.Equal(HttpStatusCode.Forbidden, (await lab.Viewer.PostAsync(U($"customer-scans/{id}/replies"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Operator.PutAsJsonAsync(U($"customer-scans/{id}/notes"), new { row = 99, text = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Operator.PutAsJsonAsync(U($"customer-scans/{id}/notes"), new { row = 1, text = new string('x', 1001) })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await lab.Operator.DeleteAsync(U($"customer-scans/{id}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await lab.Operator.GetAsync(U($"customer-scans/{id}"))).StatusCode);
    }

    [Fact]
    public async Task A_vulnerability_our_own_scanner_reported_is_never_called_absent_whatever_the_library_is_called()
    {
        var lab = await LabAsync();
        var b101 = lab.Releases["lab-app-b101"];
        var sbom = """{"bomFormat":"CycloneDX","specVersion":"1.6","version":2,"components":[{"type":"library","group":"org.bouncycastle","name":"bcprov-jdk18on","version":"1.77","purl":"pkg:maven/org.bouncycastle/bcprov-jdk18on@1.77"},{"type":"library","name":"Acme.Json","version":"1.2.0"}]}""";
        Assert.Equal(HttpStatusCode.Accepted, (await lab.Admin.PostAsync(U($"releases/{b101}/sbom-imports"), new StringContent(sbom, Encoding.UTF8, "application/vnd.cyclonedx+json"))).StatusCode);
        await DrainAsync();
        var doc = JsonNode.Parse(Fixture("findings", "findings-import-b101.json"))!.AsObject();
        doc["importId"] = "own-scanner";
        doc["findings"] = new JsonArray(new JsonObject
        {
            ["vulnerabilityId"] = "CVE-2024-29857",
            ["severity"] = "high",
            ["component"] = new JsonObject { ["purl"] = "pkg:maven/org.bouncycastle/bcprov-jdk18on@1.77", ["name"] = "bcprov-jdk18on", ["version"] = "1.77" },
        });
        Assert.Equal(HttpStatusCode.Accepted, (await lab.Admin.PostAsync(U($"releases/{b101}/finding-imports"), new StringContent(doc.ToJsonString(), Encoding.UTF8, "application/json"))).StatusCode);
        await DrainAsync();

        const string list = "CVE,Package,Installed version\nCVE-2024-29857,Legion crypto,1.77\nCVE-2024-29858,Bouncy Castle,1.77\nCVE-2024-29859,Legion crypto,1.77\n";
        var scan = await Json(await lab.Viewer.GetAsync(U($"customer-scans/{await AddAsync(lab.Operator, lab.Customers["a"], list)}")));

        Assert.Equal(["checking:not_assessed", "checking:not_assessed", "not_included"], Kinds(scan));
    }

    [Fact]
    public async Task A_customer_with_more_installations_than_one_reply_reads_is_told_so_instead_of_good_news()
    {
        var lab = await LabAsync();
        await factory.ExecuteAsOwnerAsync($"""
            INSERT INTO aftory.installations SELECT (jsonb_populate_record(i, jsonb_build_object('id', gen_random_uuid(), 'external_id', 'many-' || g))).*
              FROM aftory.installations i, generate_series(1, {ScanAnswers.MaxInstallations}) g WHERE i.tenant_id = '{lab.Tenant}' AND i.external_id = 'lab-cust-a-prod'
            """);

        var scan = await Json(await lab.Viewer.GetAsync(U($"customer-scans/{await AddAsync(lab.Operator, lab.Customers["a"], "CVE,Package,Installed version\nCVE-2026-29999,Unknown thing,1.0\n")}")));

        Assert.StartsWith("checking:", Assert.Single(Kinds(scan)), StringComparison.Ordinal);
        Assert.Equal(ScanAnswers.MaxInstallations, N(scan["installations"]));
    }

    [Fact]
    public async Task Lists_find_a_name_typed_without_Polish_marks()
    {
        var adminId = await factory.UserAsync("admin");
        var admin = await factory.SessionAsync(adminId, await factory.TenantAsync(adminId));
        await New(admin, "customers", new { externalId = "c-1", name = "Szpital Świerk" });
        await New(admin, "products", new { externalId = "p-1", name = "Żółty Łącznik" });

        foreach (var (path, typed) in new[] { ("customers", "swierk"), ("customers", "ŚWIERK"), ("products", "zolty lacznik"), ("products", "Żółty") })
        {
            Assert.Single((await Json(await admin.GetAsync(U($"{path}?q={Uri.EscapeDataString(typed)}"))))["items"]!.AsArray());
        }
    }
}
