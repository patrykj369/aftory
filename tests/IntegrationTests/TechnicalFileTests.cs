// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Platform;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-102 acceptance (docs/83 §7): a list with the gaps, a place for the risk assessment and the end of support, and a ZIP
/// with a SHA-256 manifest that says what it does not contain.
/// </summary>
public class TechnicalFileTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string Cve = "CVE-2026-10102";

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private sealed record Lab(Guid Tenant, HttpClient Admin, HttpClient Security, HttpClient Operator, HttpClient Viewer, Guid Product, Guid Release, Guid Other);

    private static Uri U(string path) => new("/api/v1/" + path, UriKind.Relative);

    private static async Task<JsonNode> Json(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{response.StatusCode} (expected {status}): {body}");
        return body.Length == 0 ? new JsonObject() : JsonNode.Parse(body)!;
    }

    private static string S(JsonNode? node) => node!.GetValue<string>();

    private static int N(JsonNode? node) => node!.GetValue<int>();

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

        var product = (await Json(await admin.PostAsJsonAsync(U("products"), new { externalId = "lab-app", name = "Lab App" }), HttpStatusCode.Created))["id"]!.GetValue<Guid>();
        return new(tenant, admin, await Member("security", Role.SecurityManager), await Member("operator", Role.Operator), await Member("viewer", Role.Viewer), product,
            await ReleaseAsync(admin, product, "rel-1", "1.4.0"), await ReleaseAsync(admin, product, "rel-2", "1.5.0"));
    }

    private static Task<HttpResponseMessage> AddAsync(HttpClient client, Guid release, (string Name, string Value)[] fields, string? fileName = null, byte[]? file = null)
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, value) in fields)
        {
            form.Add(new StringContent(value), name);
        }

        if (file is not null)
        {
            form.Add(new ByteArrayContent(file), "file", fileName!);
        }

        return client.PostAsync(U($"releases/{release}/technical-documents"), form);
    }

    private static (string, string)[] New(string kind, string form = "file", string scope = "product", string title = "Dokument", params (string, string)[] more) =>
        [("form", form), ("kind", kind), ("scope", scope), ("title", title), .. more];

    private static string Item(JsonNode overview, string code)
    {
        var item = overview["items"]!.AsArray().Single(i => S(i!["code"]) == code)!;
        return $"{S(item["state"])}:{S(item["reason"])}";
    }

    private static async Task<JsonNode> OverviewAsync(HttpClient client, Guid release) => await Json(await client.GetAsync(U($"releases/{release}/technical-file")));

    private static async Task<Dictionary<string, byte[]>> UnpackAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(("application/zip", "attachment"), (response.Content.Headers.ContentType!.MediaType, response.Content.Headers.ContentDisposition!.DispositionType));
        await using var zip = new ZipArchive(new MemoryStream(await response.Content.ReadAsByteArrayAsync()), ZipArchiveMode.Read);
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var entry in zip.Entries)
        {
            using var content = new MemoryStream();
            await using var stream = await entry.OpenAsync();
            await stream.CopyToAsync(content);
            files.Add(entry.FullName, content.ToArray());
        }

        return files;
    }

    private static async Task ApproveAsync(HttpClient sm, Guid release, string cve, string outcome)
    {
        var put = new HttpRequestMessage(HttpMethod.Put, U($"releases/{release}/assessments/{cve}")) { Content = JsonContent.Create(new { outcome, reason = "Reviewed by the lab team.", evidenceRefs = new[] { "SEC-1" } }) };
        put.Headers.IfMatch.Add(new EntityTagHeaderValue("\"0\""));
        var draft = await Json(await sm.SendAsync(put));
        var approve = new HttpRequestMessage(HttpMethod.Post, U($"assessments/{S(draft["id"])}/approve"));
        approve.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{N(draft["revision"])}\""));
        await Json(await sm.SendAsync(approve));
    }

    [Fact]
    public async Task The_list_shows_the_gaps_and_follows_what_people_record()
    {
        var lab = await LabAsync();
        var empty = await OverviewAsync(lab.Viewer, lab.Release);
        Assert.Equal(17, empty["items"]!.AsArray().Count);
        Assert.Equal(14, empty["items"]!.AsArray().Count(i => S(i!["state"]) == "missing"));
        Assert.Equal("missing:not_in_policy", Item(empty, "support_period"));
        // No verdict anywhere in the answer.
        Assert.DoesNotContain("compliant", empty.ToJsonString(), StringComparison.OrdinalIgnoreCase);

        // The end of support comes from the product's support policy, the one place it is kept.
        var until = DateTimeOffset.UtcNow.AddYears(6);
        var policy = new HttpRequestMessage(HttpMethod.Put, U($"products/{lab.Product}/lifecycle-policy"))
        {
            Content = JsonContent.Create(new
            {
                effectiveFrom = DateTimeOffset.UtcNow,
                channels = new[] { new { name = "stable", isDefault = true, releases = new[] { new { releaseId = lab.Release, supportUntil = until } }, recommendedReleaseId = lab.Release,
                    allowedReleaseIds = Array.Empty<Guid>() } },
                exceptions = Array.Empty<object>(),
            }),
        };
        policy.Headers.IfMatch.Add(new EntityTagHeaderValue("\"0\""));
        Assert.True((await lab.Admin.SendAsync(policy)).IsSuccessStatusCode);
        await ApproveAsync(lab.Security, lab.Release, Cve, "affected");
        await Json(await AddAsync(lab.Operator, lab.Release, New("risk_assessment", title: "Ocena ryzyka", more: ("date", "2026-12-01")), "Ocena ryzyka.md", "# Ryzyka"u8.ToArray()),
            HttpStatusCode.Created);
        await Json(await AddAsync(lab.Security, lab.Release, New("test_reports", "not_applicable", "release", more: ("note", "Raport jest częścią oceny ryzyka."))), HttpStatusCode.Created);

        var filled = await OverviewAsync(lab.Viewer, lab.Release);
        Assert.Equal("ready:end_date_set", Item(filled, "support_period"));
        Assert.Equal("ready:document_added", Item(filled, "risk_assessment"));
        Assert.Equal("not_applicable:not_applicable", Item(filled, "test_reports"));
        Assert.Equal("attention:affected", Item(filled, "known_vulnerabilities"));
        // A product document counts for every release, a release document only for its own.
        var other = await OverviewAsync(lab.Viewer, lab.Other);
        Assert.Equal(("ready:document_added", "missing:no_document"), (Item(other, "risk_assessment"), Item(other, "test_reports")));
    }

    [Fact]
    public async Task A_document_keeps_its_versions_and_comes_back_byte_for_byte()
    {
        var lab = await LabAsync();
        var first = "# Architektura v1"u8.ToArray();
        var added = await Json(await AddAsync(lab.Operator, lab.Release, New("architecture", title: "Architektura"), "../../Architektura.md", first), HttpStatusCode.Created);
        var document = added["documents"]![0]!;
        var id = S(document["id"]);
        Assert.Equal(("Architektura.md", "product"), (S(document["current"]!["fileName"]), S(document["scope"])));

        await Json(await AddAsync(lab.Operator, lab.Release, [("documentId", id), ("form", "link"), ("url", "https://docs.example.test/arch")]), HttpStatusCode.Created);
        await Json(await AddAsync(lab.Operator, lab.Release, [("documentId", id), ("form", "withdrawn"), ("note", "Nieaktualne")]), HttpStatusCode.Forbidden);
        await Json(await AddAsync(lab.Security, lab.Release, [("documentId", id), ("form", "withdrawn")]), HttpStatusCode.BadRequest);
        var last = await Json(await AddAsync(lab.Security, lab.Release, [("documentId", id), ("form", "withdrawn"), ("note", "Nieaktualne")]), HttpStatusCode.Created);
        Assert.Equal("missing:no_document", Item(last, "architecture"));
        Assert.Equal(["3:withdrawn", "2:link", "1:file"], last["documents"]![0]!["versions"]!.AsArray().Select(v => $"{N(v!["version"])}:{S(v["form"])}"));

        var file = await lab.Viewer.GetAsync(U($"technical-documents/{S(last["documents"]![0]!["versions"]![2]!["id"])}/file"));
        Assert.Equal(first, await file.Content.ReadAsByteArrayAsync());
        Assert.Equal(("application/octet-stream", "attachment"), (file.Content.Headers.ContentType!.MediaType, file.Content.Headers.ContentDisposition!.DispositionType));
        Assert.Equal("nosniff", file.Headers.GetValues("X-Content-Type-Options").Single());
        // A version without a file has nothing to download.
        await Json(await lab.Viewer.GetAsync(U($"technical-documents/{S(last["documents"]![0]!["versions"]![1]!["id"])}/file")), HttpStatusCode.NotFound);

        await using var db = new NpgsqlConnection(factory.ConnectionString);
        await db.OpenAsync();
        foreach (var sql in new[] { "UPDATE aftory.technical_documents SET title = 'x'", "DELETE FROM aftory.technical_documents", "TRUNCATE aftory.technical_files" })
        {
            await using var command = new NpgsqlCommand(sql, db);
            await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        }
    }

    [Fact]
    public async Task What_does_not_fit_is_refused_with_the_field()
    {
        var lab = await LabAsync();
        async Task Refused(string field, HttpClient client, (string, string)[] fields, string? name = null, byte[]? file = null) =>
            Assert.Contains($"\"{field}\"", (await Json(await AddAsync(client, lab.Release, fields, name, file), HttpStatusCode.BadRequest))["errors"]!.ToJsonString(), StringComparison.Ordinal);
        var text = "text"u8.ToArray();
        await Refused("file", lab.Admin, New("architecture"));
        await Refused("file", lab.Admin, New("architecture"), "a.exe", text);
        await Refused("file", lab.Admin, New("architecture"), "a.html", text);
        await Refused("file", lab.Admin, New("architecture"), "a.pdf", text);
        await Refused("file", lab.Admin, New("architecture"), "a.txt", []);
        await Refused("file", lab.Admin, New("architecture", "link", more: ("url", "https://docs.example.test/a")), "a.txt", text);
        await Refused("url", lab.Admin, New("architecture", "link", more: ("url", "http://docs.example.test/a")));
        await Refused("form", lab.Admin, New("risk_assessment", "not_applicable", more: ("note", "Nie")));
        await Refused("note", lab.Admin, New("standards", "not_applicable"));
        await Refused("kind", lab.Admin, New("marketing"), "a.txt", text);
        await Refused("scope", lab.Admin, New("architecture", scope: "everyone"), "a.txt", text);
        await Refused("date", lab.Admin, New("architecture", more: ("date", "2999-01-01")), "a.txt", text);
        await Refused("tenantId", lab.Admin, New("architecture", more: ("tenantId", lab.Tenant.ToString())), "a.txt", text);
        await Refused("documentId", lab.Admin, [("documentId", Guid.NewGuid().ToString()), ("form", "file")], "a.txt", text);
        await Json(await AddAsync(lab.Viewer, lab.Release, New("architecture"), "a.txt", text), HttpStatusCode.Forbidden);
        await Json(await lab.Viewer.PostAsJsonAsync(U($"releases/{lab.Release}/technical-files"), new { language = "pl" }), HttpStatusCode.Forbidden);
        await Json(await AddAsync(lab.Admin, Guid.NewGuid(), New("architecture"), "a.txt", text), HttpStatusCode.NotFound);
        await Json(await lab.Admin.PostAsJsonAsync(U($"releases/{lab.Release}/technical-documents"), new { form = "file" }), HttpStatusCode.UnsupportedMediaType);
        Assert.Empty((await OverviewAsync(lab.Admin, lab.Release))["documents"]!.AsArray());
    }

    [Fact]
    public async Task A_package_proves_its_files_and_says_what_it_does_not_contain()
    {
        var lab = await LabAsync();
        await ApproveAsync(lab.Security, lab.Release, Cve, "not_affected");
        var risk = "# Ryzyka"u8.ToArray();
        await Json(await AddAsync(lab.Operator, lab.Release, New("risk_assessment", title: "Ocena <ryzyka>"), "Ocena ryzyka.md", risk), HttpStatusCode.Created);
        // The same name again, for this release only: both are in the package, under different names.
        await Json(await AddAsync(lab.Operator, lab.Release, New("risk_assessment", scope: "release", title: "Dodatek"), "Ocena ryzyka.md", "# Dodatek"u8.ToArray()), HttpStatusCode.Created);
        await Json(await AddAsync(lab.Operator, lab.Release, New("test_reports", "link", title: "Raporty", more: ("url", "https://docs.example.test/tests"))), HttpStatusCode.Created);
        await Json(await AddAsync(lab.Security, lab.Release, New("standards", "not_applicable", more: ("note", "Opis rozwiązań jest w architekturze."))), HttpStatusCode.Created);

        var created = await Json(await lab.Operator.PostAsJsonAsync(U($"releases/{lab.Release}/technical-files"), new { language = "pl" }), HttpStatusCode.Created);
        var download = await lab.Viewer.GetAsync(U($"technical-files/{S(created["id"])}/download"));
        var files = await UnpackAsync(download);
        Assert.Equal("lab-app-rel-1-technical-file-1.zip", download.Content.Headers.ContentDisposition!.FileName);
        Assert.Equal(["SHA256SUMS", "aftory/readiness.json", "aftory/release.json", "aftory/support.json", "aftory/vulnerabilities.json", "documents/risk_assessment/v1-Ocena_ryzyka-2.md",
            "documents/risk_assessment/v1-Ocena_ryzyka.md", "index.html", "manifest.json", "vex/release.openvex.json", "vex/release.vex.cdx.json"], files.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(risk, files["documents/risk_assessment/v1-Ocena_ryzyka.md"]);

        // Every file is in the manifest and in SHA256SUMS with the sum it really has.
        var manifest = JsonNode.Parse(files["manifest.json"])!;
        Assert.Equal(S(created["manifestSha256"]), Convert.ToHexStringLower(SHA256.HashData(files["manifest.json"])));
        var listed = manifest["files"]!.AsArray().ToDictionary(f => S(f!["path"]), f => S(f!["sha256"]));
        Assert.Equal(files.Keys.Except(["manifest.json", "SHA256SUMS"]).Order(), listed.Keys.Order());
        Assert.All(listed, f => Assert.Equal(f.Value, Convert.ToHexStringLower(SHA256.HashData(files[f.Key]))));
        var sums = Encoding.UTF8.GetString(files["SHA256SUMS"]).Split('\n', StringSplitOptions.RemoveEmptyEntries).ToDictionary(l => l[66..], l => l[..64]);
        Assert.Equal(files.Count - 1, sums.Count);
        Assert.All(sums, s => Assert.Equal(s.Value, Convert.ToHexStringLower(SHA256.HashData(files[s.Key]))));

        // What is not there is named: gaps, the link and the point that does not apply, with the reason.
        var gaps = manifest["notContained"]!.AsArray().Select(g => $"{S(g!["code"])}:{S(g["reason"])}").ToList();
        Assert.Contains("sbom:no_sbom", gaps);
        Assert.Contains("declaration_of_conformity:no_document", gaps);
        Assert.Contains("test_reports:link_only", gaps);
        Assert.Contains("standards:not_applicable", gaps);
        Assert.NotEmpty(manifest["limits"]!.AsArray());
        Assert.Contains("Nie jest stwierdzeniem zgodności", S(manifest["statement"]), StringComparison.Ordinal);
        var page = Encoding.UTF8.GetString(files["index.html"]);
        Assert.Contains("Ocena &lt;ryzyka&gt;", page, StringComparison.Ordinal);
        Assert.Contains("https://docs.example.test/tests", page, StringComparison.Ordinal);

        // The ZIP was put together next to the documents and is gone again.
        Assert.Empty(Directory.GetFiles(Path.Combine(factory.Services.GetRequiredService<StorageOptions>().RawPath, lab.Tenant.ToString("N")), ".download-*"));

        // Later work changes nothing in a package that exists.
        await Json(await AddAsync(lab.Operator, lab.Release, New("architecture"), "a.txt", "later"u8.ToArray()), HttpStatusCode.Created);
        var again = await UnpackAsync(await lab.Viewer.GetAsync(U($"technical-files/{S(created["id"])}/download")));
        Assert.Equal(files.Keys, again.Keys);
        Assert.All(files, f => Assert.Equal(f.Value, again[f.Key]));
        Assert.Equal(2, N((await Json(await lab.Admin.PostAsJsonAsync(U($"releases/{lab.Release}/technical-files"), new { language = "en" }), HttpStatusCode.Created))["number"]));

        var audit = (await Json(await lab.Admin.GetAsync(U("tenant/audit?limit=100")))).ToJsonString();
        Assert.Contains("technical_file.exported", audit, StringComparison.Ordinal);
        Assert.Contains("technical_document.added", audit, StringComparison.Ordinal);
        Assert.DoesNotContain("docs.example.test", audit, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_damaged_file_stops_the_download()
    {
        var lab = await LabAsync();
        var secret = Encoding.UTF8.GetBytes($"# {Guid.NewGuid()}");
        var added = await Json(await AddAsync(lab.Admin, lab.Release, New("architecture"), "a.md", secret), HttpStatusCode.Created);
        var package = await Json(await lab.Admin.PostAsJsonAsync(U($"releases/{lab.Release}/technical-files"), new { language = "en" }), HttpStatusCode.Created);
        var sha256 = Convert.ToHexStringLower(SHA256.HashData(secret));
        var path = Path.Combine(factory.Services.GetRequiredService<StorageOptions>().RawPath, lab.Tenant.ToString("N"), sha256[..2], sha256);
        File.SetAttributes(path, FileAttributes.Normal);
        await File.WriteAllTextAsync(path, "changed");

        await Json(await lab.Viewer.GetAsync(U($"technical-files/{S(package["id"])}/download")), HttpStatusCode.InternalServerError);
        await Json(await lab.Viewer.GetAsync(U($"technical-documents/{S(added["documents"]![0]!["current"]!["id"])}/file")), HttpStatusCode.InternalServerError);
    }
}
