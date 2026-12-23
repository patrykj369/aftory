// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Aftory.UnitTests;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-100 acceptance (docs/82 §7): a public advisory comes only from an approved notice, names no customer, passes the
/// CSAF schema, is published by a person with a signature of exactly the prepared bytes, and a published version stays
/// as it is while a correction becomes the next one.
/// </summary>
public class PublicAdvisoryTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string Ghsa = "GHSA-5crp-9r3c-p9vr";
    private const string Customer = "Nordwind Logistics";

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private sealed record Lab(Guid Tenant, HttpClient Admin, HttpClient Security, HttpClient Operator, HttpClient Viewer, Guid Product, Guid Notice, TestPgp Key);

    private static Uri U(string path) => new("/api/v1/" + path, UriKind.Relative);

    private static async Task<JsonNode> Json(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{response.StatusCode} (expected {status}): {body}");
        return body.Length == 0 ? new JsonObject() : JsonNode.Parse(body)!;
    }

    private static string S(JsonNode? node) => node!.GetValue<string>();

    private static int N(JsonNode? node) => node!.GetValue<int>();

    private static async Task<Guid> New(HttpClient client, string path, object body) =>
        (await Json(await client.PostAsJsonAsync(U(path), body), HttpStatusCode.Created))["id"]!.GetValue<Guid>();

    private static async Task<Guid> ReleaseAsync(HttpClient admin, Guid product, string id, string version)
    {
        var manifest = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["releaseExternalId"] = id,
            ["versionLabel"] = version,
            ["identity"] = "every listed assembly loaded with the listed MVID",
            ["artifacts"] = new JsonArray(new JsonObject
            {
                ["name"] = "App.dll",
                ["mvid"] = Guid.NewGuid().ToString(),
                ["algorithm"] = "sha256",
                ["digest"] = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)),
            }),
        };
        return (await Json(await admin.PostAsync(U($"products/{product}/releases"), new StringContent(manifest.ToJsonString(), Encoding.UTF8, "application/json")),
            HttpStatusCode.Created))["id"]!.GetValue<Guid>();
    }

    private static async Task AssessAsync(HttpClient sm, Guid release, string outcome, int revision = 0)
    {
        var put = new HttpRequestMessage(HttpMethod.Put, U($"releases/{release}/assessments/{Ghsa}"))
        {
            Content = JsonContent.Create(new { outcome, reason = $"{Customer} asked about this.", evidenceRefs = new[] { "SEC-1" } }),
        };
        put.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{revision}\""));
        var draft = await Json(await sm.SendAsync(put));
        var approve = new HttpRequestMessage(HttpMethod.Post, U($"assessments/{S(draft["id"])}/approve"));
        approve.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{N(draft["revision"])}\""));
        await Json(await sm.SendAsync(approve));
    }

    private static async Task ApproveNoticeAsync(HttpClient client, Guid notice)
    {
        var d = await Json(await client.GetAsync(U($"customer-notices/{notice}")));
        var revision = N(d["notice"]!["revision"]);
        await Json(await client.PostAsJsonAsync(U($"customer-notices/{notice}/submit"), new { revision }));
        await Json(await client.PostAsJsonAsync(U($"customer-notices/{notice}/approve"), new { revision, sha256 = S(d["current"]!["sha256"]) }));
    }

    private static object Settings(TestPgp key, int revision = 0) => new
    {
        revision,
        publisherName = "Lab Org",
        publisherNamespace = "https://lab.example.test",
        baseUrl = "https://lab.example.test/advisories",
        idPrefix = "LAB-SA",
        contactDetails = "security@lab.example.test",
        signingKey = key.PublicKey,
    };

    /// <summary>One customer on an affected version, a fixed version, and a notice whose first revision is approved.</summary>
    private async Task<Lab> LabAsync(bool approve = true, bool configure = true)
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
        await AssessAsync(sm, await ReleaseAsync(admin, product, "rel-1", "1.4.0"), "affected");
        await AssessAsync(sm, await ReleaseAsync(admin, product, "rel-2", "1.4.1"), "fixed");
        var customer = await New(admin, "customers", new { externalId = "nordwind-01", name = Customer });
        await New(admin, "installations", new { externalId = "nordwind-prod", customerId = customer, productId = product, environment = "production" });
        await New(admin, $"customers/{customer}/security-contacts", new
        {
            name = "Night shift desk",
            email = "desk@nordwind.test",
            role = "security",
            language = "en",
            verified = true,
            verificationNote = "Confirmed by phone.",
        });
        var notice = (await Json(await admin.PostAsJsonAsync(U("customer-notices"), new { productId = product, vulnerabilityId = Ghsa }),
            HttpStatusCode.Created))["notice"]!["id"]!.GetValue<Guid>();
        if (approve)
        {
            await ApproveNoticeAsync(sm, notice);
        }

        var key = new TestPgp();
        if (configure)
        {
            await Json(await admin.PutAsJsonAsync(U("public-advisory-settings"), Settings(key)));
        }

        return new Lab(tenant, admin, sm, await Member("operator", Role.Operator), await Member("viewer", Role.Viewer), product, notice, key);
    }

    private static object Text(JsonNode detail, string? description = null, Guid[]? leftOut = null, string[]? allowed = null, string? remediation = null) => new
    {
        revision = N(detail["advisory"]!["revision"]),
        title = S(detail["text"]!["title"]),
        description = description ?? S(detail["text"]!["description"]),
        remediation = remediation ?? S(detail["text"]!["remediation"]),
        remediationText = S(detail["text"]!["remediationText"]),
        leftOutReleases = leftOut ?? [],
        allowedWords = allowed ?? [],
    };

    private static string[] Issues(JsonNode detail) => [.. detail["issues"]!.AsArray().Select(i => $"{S(i!["code"])}:{i["subject"]?.GetValue<string>()}")];

    private static async Task<(JsonNode Detail, byte[] Document)> PrepareAsync(HttpClient client, string id, string? summary = null)
    {
        var d = await Json(await client.GetAsync(U($"public-advisories/{id}")));
        var prepared = await Json(await client.PostAsJsonAsync(U($"public-advisories/{id}/prepare"), new { revision = N(d["advisory"]!["revision"]), summary }));
        var file = await client.GetAsync(U($"public-advisories/{id}/prepared/json"));
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        return (prepared, await file.Content.ReadAsByteArrayAsync());
    }

    private static object Publish(JsonNode prepared, string? signature) =>
        new { revision = N(prepared["advisory"]!["revision"]), sha256 = S(prepared["prepared"]!["sha256"]), signature };

    [Fact]
    public async Task An_advisory_is_signed_outside_published_by_a_person_and_never_changes()
    {
        var lab = await LabAsync();
        var created = await Json(await lab.Operator.PostAsJsonAsync(U("public-advisories"), new { noticeId = lab.Notice, language = "en" }), HttpStatusCode.Created);
        var id = S(created["advisory"]!["id"]);
        var trackingId = $"LAB-SA-{DateTimeOffset.UtcNow.Year}-0001";
        Assert.Equal((trackingId, "draft"), (S(created["advisory"]!["trackingId"]), S(created["advisory"]!["state"])));
        Assert.Empty(Issues(created));
        Assert.Equal(["1.4.0:affected:assessment", "1.4.1:fixed:assessment"],
            created["releases"]!.AsArray().Select(r => $"{S(r!["version"])}:{S(r["outcome"])}:{S(r["basis"])}"));
        Assert.Equal("Update to version 1.4.1.", S(created["text"]!["remediationText"]));
        // The same notice has one advisory.
        Assert.Equal(id, S((await Json(await lab.Admin.PostAsJsonAsync(U("public-advisories"), new { noticeId = lab.Notice, language = "pl" })))["advisory"]!["id"]));

        var (prepared, document) = await PrepareAsync(lab.Operator, id);
        Assert.Equal(S(prepared["prepared"]!["sha256"]), Convert.ToHexStringLower(SHA256.HashData(document)));
        Assert.Equal("prepared", S(prepared["advisory"]!["state"]));
        var page = await (await lab.Viewer.GetAsync(U($"public-advisories/{id}/prepared/html"))).Content.ReadAsStringAsync();
        Assert.Contains(trackingId, page, StringComparison.Ordinal);

        // Preparing is not publishing: nothing is there, and nobody without the right or a good signature gets further.
        Assert.Equal(HttpStatusCode.NotFound, (await lab.Viewer.GetAsync(U($"public-advisories/{id}/versions/1/json"))).StatusCode);
        var signature = lab.Key.Sign(document);
        foreach (var client in new[] { lab.Operator, lab.Viewer })
        {
            await Json(await client.PostAsJsonAsync(U($"public-advisories/{id}/publish"), Publish(prepared, signature)), HttpStatusCode.Forbidden);
        }

        foreach (var bad in new[] { null, "", new TestPgp().Sign(document), lab.Key.Sign([.. document, 32]) })
        {
            Assert.Contains("signature", (await Json(await lab.Security.PostAsJsonAsync(U($"public-advisories/{id}/publish"), Publish(prepared, bad)),
                HttpStatusCode.BadRequest)).ToJsonString(), StringComparison.Ordinal);
        }

        await Json(await lab.Security.PostAsJsonAsync(U($"public-advisories/{id}/publish"),
            new { revision = N(prepared["advisory"]!["revision"]), sha256 = new string('0', 64), signature }), HttpStatusCode.Conflict);
        var published = await Json(await lab.Security.PostAsJsonAsync(U($"public-advisories/{id}/publish"), Publish(prepared, signature)));
        Assert.Equal(("published", 1), (S(published["advisory"]!["state"]), N(published["advisory"]!["publishedVersion"])));
        Assert.False(published["differsFromPublished"]!.GetValue<bool>());

        async Task<HttpResponseMessage> File(int version, string kind) => await lab.Viewer.GetAsync(U($"public-advisories/{id}/versions/{version}/{kind}"));
        var name = trackingId.ToLowerInvariant();
        var json = await File(1, "json");
        Assert.Equal(document, await json.Content.ReadAsByteArrayAsync());
        Assert.Equal($"{name}.json", json.Content.Headers.ContentDisposition!.FileName);
        Assert.Equal($"{Convert.ToHexStringLower(SHA256.HashData(document))}  {name}.json\n", await (await File(1, "sha256")).Content.ReadAsStringAsync());
        Assert.Equal($"{Convert.ToHexStringLower(SHA512.HashData(document))}  {name}.json\n", await (await File(1, "sha512")).Content.ReadAsStringAsync());
        Assert.Null(Infrastructure.PublicAdvisories.OpenPgp.SignatureProblem(lab.Key.PublicKey, document, await (await File(1, "asc")).Content.ReadAsStringAsync(), DateTimeOffset.UtcNow));
        var html = await File(1, "html");
        Assert.Equal("attachment", html.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal(HttpStatusCode.NotFound, (await File(1, "exe")).StatusCode);
        foreach (var text in new[] { Encoding.UTF8.GetString(document), await html.Content.ReadAsStringAsync() })
        {
            Assert.DoesNotContain("nordwind", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Night shift", text, StringComparison.OrdinalIgnoreCase);
        }

        // A correction: a new version with its own reason; the first one is untouched, also in the database.
        var edited = await Json(await lab.Operator.PutAsJsonAsync(U($"public-advisories/{id}"), Text(published, "The parser now stops at depth 64.")));
        Assert.True(edited["differsFromPublished"]!.GetValue<bool>());
        await Json(await lab.Operator.PostAsJsonAsync(U($"public-advisories/{id}/prepare"), new { revision = N(edited["advisory"]!["revision"]) }), HttpStatusCode.BadRequest);
        var (second, next) = await PrepareAsync(lab.Operator, id, "Clearer description.");
        await Json(await lab.Security.PostAsJsonAsync(U($"public-advisories/{id}/publish"), Publish(second, signature)), HttpStatusCode.BadRequest);
        published = await Json(await lab.Security.PostAsJsonAsync(U($"public-advisories/{id}/publish"), Publish(second, lab.Key.Sign(next))));
        Assert.Equal([2, 1], published["versions"]!.AsArray().Select(v => N(v!["number"])));
        var tracking = JsonNode.Parse(next)!["document"]!["tracking"]!;
        Assert.Equal(("2", trackingId, 2), (S(tracking["version"]), S(tracking["id"]), tracking["revision_history"]!.AsArray().Count));
        Assert.Equal(document, await (await File(1, "json")).Content.ReadAsByteArrayAsync());
        await Json(await lab.Admin.DeleteAsync(U($"public-advisories/{id}")), HttpStatusCode.Conflict);
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        foreach (var sql in new[] { "UPDATE aftory.public_advisory_versions SET html = ''", "DELETE FROM aftory.public_advisory_versions", "TRUNCATE aftory.public_advisory_versions" })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        }

        await using var audit = new NpgsqlCommand("SELECT string_agg(action, ',' ORDER BY id) FROM aftory.audit_events WHERE tenant_id = @t AND action LIKE 'public_advisory.%'", connection);
        audit.Parameters.AddWithValue("t", lab.Tenant);
        Assert.Equal("public_advisory.settings_changed,public_advisory.created,public_advisory.prepared,public_advisory.published,public_advisory.edited,public_advisory.prepared,public_advisory.published",
            (string)(await audit.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Only_an_approved_notice_and_unchanged_facts_reach_the_public()
    {
        var lab = await LabAsync(approve: false, configure: false);
        async Task<JsonNode> Create(HttpStatusCode status) =>
            await Json(await lab.Security.PostAsJsonAsync(U("public-advisories"), new { noticeId = lab.Notice, language = "pl" }), status);
        Assert.Contains("administrator", S((await Create(HttpStatusCode.Conflict))["detail"]), StringComparison.Ordinal);
        await Json(await lab.Admin.PutAsJsonAsync(U("public-advisory-settings"), Settings(lab.Key)));
        Assert.Contains("approved", S((await Create(HttpStatusCode.Conflict))["detail"]), StringComparison.Ordinal);
        await ApproveNoticeAsync(lab.Security, lab.Notice);
        var id = S((await Create(HttpStatusCode.Created))["advisory"]!["id"]);

        // The approval is withdrawn by an edit of the notice after the document was prepared.
        var (prepared, document) = await PrepareAsync(lab.Security, id);
        var notice = await Json(await lab.Security.GetAsync(U($"customer-notices/{lab.Notice}")));
        var content = notice["content"]!.DeepClone();
        content["en"]!["body"] = S(content["en"]!["body"]) + "\nMore.";
        await Json(await lab.Security.PutAsJsonAsync(U($"customer-notices/{lab.Notice}"), new { revision = N(notice["notice"]!["revision"]), content }));
        await Json(await lab.Security.PostAsJsonAsync(U($"public-advisories/{id}/publish"), Publish(prepared, lab.Key.Sign(document))), HttpStatusCode.Conflict);
        Assert.Contains("notice_not_approved:", Issues(await Json(await lab.Viewer.GetAsync(U($"public-advisories/{id}")))));
        await ApproveNoticeAsync(lab.Security, lab.Notice);

        // An assessment changes after preparing: the signed document would be out of date.
        (prepared, document) = await PrepareAsync(lab.Security, id);
        await AssessAsync(lab.Security, await ReleaseAsync(lab.Admin, lab.Product, "rel-0", "1.3.0"), "not_affected");
        await Json(await lab.Security.PostAsJsonAsync(U($"public-advisories/{id}/publish"), Publish(prepared, lab.Key.Sign(document))), HttpStatusCode.Conflict);

        // Two builds of one version with different outcomes, and a fix nobody can install.
        var twin = await ReleaseAsync(lab.Admin, lab.Product, "rel-2b", "1.4.1");
        await AssessAsync(lab.Security, twin, "affected");
        var detail = await Json(await lab.Viewer.GetAsync(U($"public-advisories/{id}")));
        Assert.Equal(["version_conflict:1.4.1"], Issues(detail));
        await Json(await lab.Security.PostAsJsonAsync(U($"public-advisories/{id}/prepare"), new { revision = N(detail["advisory"]!["revision"]) }), HttpStatusCode.Conflict);
        detail = await Json(await lab.Security.PutAsJsonAsync(U($"public-advisories/{id}"), Text(detail, leftOut: [twin])));
        Assert.Empty(Issues(detail));
        var built = detail["releases"]!.AsArray().Single(r => S(r!["outcome"]) == "fixed")!["releaseId"]!.GetValue<Guid>();
        detail = await Json(await lab.Security.PutAsJsonAsync(U($"public-advisories/{id}"), Text(detail, leftOut: [twin, built])));
        Assert.Equal(["fix_without_version:"], Issues(detail));
        await Json(await lab.Security.PutAsJsonAsync(U($"public-advisories/{id}"), Text(detail, leftOut: [Guid.NewGuid()])), HttpStatusCode.BadRequest);
        (_, document) = await PrepareAfterAsync(lab, id, Text(detail, leftOut: [twin, built], remediation: "none_available"));
        Assert.DoesNotContain("1.4.1", JsonNode.Parse(document)!["product_tree"]!.ToJsonString(), StringComparison.Ordinal);
    }

    private static async Task<(JsonNode Detail, byte[] Document)> PrepareAfterAsync(Lab lab, string id, object text)
    {
        await Json(await lab.Security.PutAsJsonAsync(U($"public-advisories/{id}"), text));
        return await PrepareAsync(lab.Security, id);
    }

    [Fact]
    public async Task Customer_data_stops_the_publication_and_a_second_person_is_needed_when_the_organisation_says_so()
    {
        var lab = await LabAsync();
        var detail = await Json(await lab.Security.PostAsJsonAsync(U("public-advisories"), new { noticeId = lab.Notice, language = "en" }), HttpStatusCode.Created);
        var id = S(detail["advisory"]!["id"]);
        detail = await Json(await lab.Security.PutAsJsonAsync(U($"public-advisories/{id}"),
            Text(detail, $"Found at {Customer.ToUpperInvariant()} on NORDWIND-PROD by Night shift desk, desk@nordwind.test. {{{{customer}}}}")));
        Assert.Equal(["customer_data:Night shift desk", "customer_data:Nordwind Logistics", "customer_data:desk@nordwind.test", "customer_data:nordwind-prod", "customer_data:{{"],
            Issues(detail).Order(StringComparer.Ordinal));
        await Json(await lab.Security.PostAsJsonAsync(U($"public-advisories/{id}/prepare"), new { revision = N(detail["advisory"]!["revision"]) }), HttpStatusCode.Conflict);
        // A summary is public as well.
        detail = await Json(await lab.Security.PutAsJsonAsync(U($"public-advisories/{id}"), Text(detail, $"Works with {Customer}.", allowed: [Customer])));
        Assert.Empty(Issues(detail));
        await Json(await lab.Security.PostAsJsonAsync(U($"public-advisories/{id}/prepare"),
            new { revision = N(detail["advisory"]!["revision"]), summary = "Asked for by desk@nordwind.test" }), HttpStatusCode.Conflict);

        var notices = await Json(await lab.Admin.GetAsync(U("customer-notice-settings")));
        await Json(await lab.Admin.PutAsJsonAsync(U("customer-notice-settings"), new { twoPersonApproval = true, revision = N(notices["revision"]) }));
        var (prepared, document) = await PrepareAsync(lab.Security, id);
        await Json(await lab.Security.PostAsJsonAsync(U($"public-advisories/{id}/publish"), Publish(prepared, lab.Key.Sign(document))), HttpStatusCode.Forbidden);
        await Json(await lab.Admin.PostAsJsonAsync(U($"public-advisories/{id}/publish"), Publish(prepared, lab.Key.Sign(document))));
    }

    [Fact]
    public async Task Settings_take_only_a_public_key_and_only_from_an_administrator()
    {
        var lab = await LabAsync(configure: false);
        Assert.False((await Json(await lab.Viewer.GetAsync(U("public-advisory-settings"))))["configured"]!.GetValue<bool>());
        await Json(await lab.Security.PutAsJsonAsync(U("public-advisory-settings"), Settings(lab.Key)), HttpStatusCode.Forbidden);
        var good = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(Settings(lab.Key)))!.AsObject();
        foreach (var (field, value) in new[] { ("publisherName", ""), ("publisherNamespace", "http://lab.example.test"), ("baseUrl", "https://lab.example.test/?a=1"),
            ("idPrefix", "1 x"), ("signingKey", lab.Key.PublicKey.Replace("PUBLIC", "PRIVATE", StringComparison.Ordinal)), ("signingKey", "nothing") })
        {
            var bad = good.DeepClone().AsObject();
            bad[field] = value;
            Assert.Contains(field, (await Json(await lab.Admin.PutAsJsonAsync(U("public-advisory-settings"), bad), HttpStatusCode.BadRequest)).ToJsonString(), StringComparison.Ordinal);
        }

        var saved = await Json(await lab.Admin.PutAsJsonAsync(U("public-advisory-settings"), good));
        Assert.Equal(("https://lab.example.test/advisories/", 1), (S(saved["baseUrl"]), N(saved["revision"])));
        Assert.Equal("Lab Org Security <security@example.test>", S(saved["signingKeyUserIds"]![0]));
        await Json(await lab.Admin.PutAsJsonAsync(U("public-advisory-settings"), good), HttpStatusCode.Conflict);

        // A draft nothing was published from can go away; another organisation never sees any of it.
        var id = S((await Json(await lab.Operator.PostAsJsonAsync(U("public-advisories"), new { noticeId = lab.Notice, language = "pl" }), HttpStatusCode.Created))["advisory"]!["id"]);
        var other = await LabAsync();
        await Json(await other.Admin.GetAsync(U($"public-advisories/{id}")), HttpStatusCode.NotFound);
        await Json(await other.Admin.PostAsJsonAsync(U("public-advisories"), new { noticeId = lab.Notice, language = "en" }), HttpStatusCode.BadRequest);
        await Json(await lab.Viewer.DeleteAsync(U($"public-advisories/{id}")), HttpStatusCode.Forbidden);
        Assert.Equal(HttpStatusCode.NoContent, (await lab.Operator.DeleteAsync(U($"public-advisories/{id}"))).StatusCode);
        Assert.Empty((await Json(await lab.Viewer.GetAsync(U("public-advisories"))))["items"]!.AsArray());
    }
}
