// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Campaigns;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// Customer evidence pack (PSCP-084, docs/53): one frozen snapshot per customer with the denominator, the unknown and
/// the evidence, taken out as JSON, CSV, HTML or PDF by any member, a viewer included.
/// </summary>
public class EvidencePackTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string Ghsa = "GHSA-5crp-9r3c-p9vr";

    private sealed record Created(Guid Id);
    private sealed record AssessmentDto(Guid Id, int Revision);
    private sealed record CampaignDto(Guid Id);
    private sealed record Detail(CampaignDto Campaign);
    private sealed record PackDto(Guid Id, Guid CustomerId, int Campaigns, int Installations, string Sha256, DateTimeOffset CreatedAt, Guid? CreatedBy);
    private sealed record PackList(PackDto[] Items);

    private sealed record Lab(Guid Tenant, HttpClient Admin, HttpClient Operator, HttpClient Viewer, Guid Product, Guid CustomerA, Guid CustomerB);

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
        var op = await factory.UserAsync("operator");
        await factory.AddMemberAsync(tenant, op, Role.Operator);
        var sm = await factory.UserAsync("security");
        await factory.AddMemberAsync(tenant, sm, Role.SecurityManager);
        var viewer = await factory.UserAsync("viewer");
        await factory.AddMemberAsync(tenant, viewer, Role.Viewer);
        var product = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App" }),
            HttpStatusCode.Created);
        var release = await Expect<Created>(await client.PostAsync(U($"/api/v1/products/{product.Id}/releases"),
            new StringContent(Fixture("releases", "lab-app-b101.json"), Encoding.UTF8, "application/json")), HttpStatusCode.Created);
        var a = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "cust-a", name = "Szpital Południowy" }),
            HttpStatusCode.Created);
        var b = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "cust-b", name = "Customer B" }),
            HttpStatusCode.Created);
        var lab = new Lab(tenant, client, await factory.SessionAsync(op), await factory.SessionAsync(viewer), product.Id, a.Id, b.Id);

        // The vulnerability becomes known with its first approved assessment; b101 is affected.
        var security = await factory.SessionAsync(sm);
        var put = new HttpRequestMessage(HttpMethod.Put, U($"/api/v1/releases/{release.Id}/assessments/{Ghsa}"))
        {
            Content = JsonContent.Create(new { outcome = "affected", reason = "Lab assessment.", evidenceRefs = new[] { "SEC-1" } }),
        };
        put.Headers.IfMatch.Add(new EntityTagHeaderValue("\"0\""));
        var draft = await Expect<AssessmentDto>(await security.SendAsync(put));
        var approve = new HttpRequestMessage(HttpMethod.Post, U($"/api/v1/assessments/{draft.Id}/approve"));
        approve.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{draft.Revision}\""));
        await Expect<AssessmentDto>(await security.SendAsync(approve));
        return lab;
    }

    private static async Task<Guid> InstallationAsync(Lab lab, Guid customer, string externalId) =>
        (await Expect<Created>(await lab.Admin.PostAsJsonAsync(U("/api/v1/installations"),
            new { externalId, customerId = customer, productId = lab.Product, environment = "production" }), HttpStatusCode.Created)).Id;

    [Fact]
    public async Task A_pack_holds_only_the_customer_with_its_denominator_and_unknown_and_never_changes()
    {
        var lab = await LabAsync();
        await InstallationAsync(lab, lab.CustomerA, "a-prod");
        await InstallationAsync(lab, lab.CustomerA, "a-test");
        await InstallationAsync(lab, lab.CustomerB, "b-prod");
        await Expect<Detail>(await lab.Admin.PostAsJsonAsync(U("/api/v1/campaigns"),
            new { productId = lab.Product, vulnerabilityId = Ghsa, ownerRef = "security-lead" }), HttpStatusCode.Created);
        // Reached by no campaign: counted in the denominator and listed as not evaluated.
        await InstallationAsync(lab, lab.CustomerA, "a-late");

        Assert.Equal(HttpStatusCode.Forbidden, (await lab.Viewer.PostAsync(U($"/api/v1/customers/{lab.CustomerA}/evidence-packs"), null)).StatusCode);
        var pack = await Expect<PackDto>(await lab.Operator.PostAsync(U($"/api/v1/customers/{lab.CustomerA}/evidence-packs"), null), HttpStatusCode.Created);
        Assert.Equal((lab.CustomerA, 1, 3), (pack.CustomerId, pack.Campaigns, pack.Installations));
        Assert.Matches("^[0-9a-f]{64}$", pack.Sha256);
        Assert.Equal(pack.Id, Assert.Single((await Expect<PackList>(await lab.Viewer.GetAsync(U($"/api/v1/customers/{lab.CustomerA}/evidence-packs")))).Items).Id);
        Assert.Equal(pack.Sha256, (await Expect<PackDto>(await lab.Viewer.GetAsync(U($"/api/v1/evidence-packs/{pack.Id}")))).Sha256);
        Assert.Empty((await Expect<PackList>(await lab.Viewer.GetAsync(U($"/api/v1/customers/{lab.CustomerB}/evidence-packs")))).Items);

        var json = await lab.Viewer.GetAsync(U($"/api/v1/evidence-packs/{pack.Id}/export?format=json"));
        Assert.Equal(HttpStatusCode.OK, json.StatusCode);
        var bytes = await json.Content.ReadAsByteArrayAsync();
        Assert.Equal(pack.Sha256, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)));
        Assert.Equal(pack.Sha256, json.Headers.GetValues("X-Aftory-Report-Sha256").Single());
        var text = Encoding.UTF8.GetString(bytes);
        var document = JsonNode.Parse(text)!;
        Assert.Contains("not a statement that any installation is secure in general", document["statement"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("Szpital Południowy", document["customer"]!["name"]!.GetValue<string>());
        var denominator = document["denominator"]!;
        Assert.Equal((3, 2, 1, 1, 0), (denominator["installations"]!.GetValue<int>(), denominator["inCampaigns"]!.GetValue<int>(),
            denominator["notInAnyCampaign"]!.GetValue<int>(), denominator["campaigns"]!.GetValue<int>(), denominator["campaignsLeftOut"]!.GetValue<int>()));
        var campaign = document["campaigns"]![0]!;
        // No nodes, no topology: nothing is verified and every result is counted as unresolved, never dropped.
        Assert.Equal((2, 0, 2), (campaign["inScope"]!.GetValue<int>(), campaign["verified"]!.GetValue<int>(), campaign["unresolved"]!.GetValue<int>()));
        Assert.All(campaign["results"]!.AsArray(), r => Assert.Equal("partial", r!["state"]!.GetValue<string>()));
        Assert.All(campaign["results"]!.AsArray(), r => Assert.NotNull(r!["inScopeSince"]));
        Assert.Equal("a-late", Assert.Single(campaign["newInstallations"]!.AsArray())!["externalId"]!.GetValue<string>());
        Assert.DoesNotContain("b-prod", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Customer B", text, StringComparison.Ordinal);

        var csv = await lab.Viewer.GetAsync(U($"/api/v1/evidence-packs/{pack.Id}/export?format=csv"));
        Assert.Equal("text/csv", csv.Content.Headers.ContentType!.MediaType);
        var lines = (await csv.Content.ReadAsStringAsync()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(string.Join(',', EvidencePacks.CsvColumns), lines[0]);
        Assert.Equal(4, lines.Length);
        Assert.Contains(lines, l => l.Contains("a-late", StringComparison.Ordinal) && l.Contains("not_evaluated", StringComparison.Ordinal));

        var html = await lab.Viewer.GetAsync(U($"/api/v1/evidence-packs/{pack.Id}/export?format=html"));
        var page = await html.Content.ReadAsStringAsync();
        Assert.Equal("text/html", html.Content.Headers.ContentType!.MediaType);
        Assert.DoesNotContain("<script", page, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("sandbox", html.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
        Assert.Contains(pack.Sha256, page, StringComparison.Ordinal);

        var pdf = await lab.Viewer.GetAsync(U($"/api/v1/evidence-packs/{pack.Id}/export?format=pdf"));
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType!.MediaType);
        var pdfBytes = await pdf.Content.ReadAsByteArrayAsync();
        Assert.StartsWith("%PDF-1.7", Encoding.ASCII.GetString(pdfBytes, 0, 8), StringComparison.Ordinal);
        Assert.EndsWith(".pdf", pdf.Content.Headers.ContentDisposition!.FileName!.Trim('"'), StringComparison.Ordinal);
        Assert.Equal(pdfBytes, await (await lab.Admin.GetAsync(U($"/api/v1/evidence-packs/{pack.Id}/export?format=pdf"))).Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Viewer.GetAsync(U($"/api/v1/evidence-packs/{pack.Id}/export?format=xml"))).StatusCode);
        // The printed pack in Polish; the JSON stays the stored document whatever the language.
        var polish = await lab.Viewer.GetAsync(U($"/api/v1/evidence-packs/{pack.Id}/export?format=html&lang=pl"));
        Assert.Contains("<html lang=\"pl\">", await polish.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.EndsWith("-pl.html", polish.Content.Headers.ContentDisposition!.FileName!.Trim('"'), StringComparison.Ordinal);
        Assert.Equal(await lab.Viewer.GetByteArrayAsync(U($"/api/v1/evidence-packs/{pack.Id}/export?format=json")),
            await lab.Viewer.GetByteArrayAsync(U($"/api/v1/evidence-packs/{pack.Id}/export?format=json&lang=pl")));
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Viewer.GetAsync(U($"/api/v1/evidence-packs/{pack.Id}/export?format=pdf&lang=de"))).StatusCode);

        // Later changes reach the next pack, not the one already taken.
        await InstallationAsync(lab, lab.CustomerA, "a-later");
        Assert.Equal(bytes, await (await lab.Viewer.GetAsync(U($"/api/v1/evidence-packs/{pack.Id}/export?format=json"))).Content.ReadAsByteArrayAsync());
        var second = await Expect<PackDto>(await lab.Admin.PostAsync(U($"/api/v1/customers/{lab.CustomerA}/evidence-packs"), null), HttpStatusCode.Created);
        Assert.Equal(4, second.Installations);
        Assert.NotEqual(pack.Sha256, second.Sha256);

        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        async Task<long> CountAsync(string sql)
        {
            await using var command = new NpgsqlCommand(sql, connection);
            command.Parameters.AddWithValue("t", lab.Tenant);
            return (long)(await command.ExecuteScalarAsync())!;
        }

        Assert.Equal(2, await CountAsync("SELECT count(*) FROM aftory.audit_events WHERE tenant_id = @t AND action = 'customer.evidence_pack_created'"));
        Assert.Equal(9, await CountAsync("SELECT count(*) FROM aftory.audit_events WHERE tenant_id = @t AND action = 'customer.evidence_pack_exported'"));
        foreach (var sql in new[]
        {
            "UPDATE aftory.customer_evidence_packs SET content = '{}'",
            "DELETE FROM aftory.customer_evidence_packs",
            "TRUNCATE aftory.customer_evidence_packs",
        })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        }

        // Bytes changed behind the platform's back are never handed out, and the attempt is audited.
        await using (var tamper = new NpgsqlCommand(
            "ALTER TABLE aftory.customer_evidence_packs DISABLE TRIGGER customer_evidence_packs_immutable; " +
            "UPDATE aftory.customer_evidence_packs SET content = replace(content, 'partial', 'fixed') WHERE id = @id; " +
            "ALTER TABLE aftory.customer_evidence_packs ENABLE TRIGGER customer_evidence_packs_immutable;", connection))
        {
            tamper.Parameters.AddWithValue("id", pack.Id);
            await tamper.ExecuteNonQueryAsync();
        }

        Assert.Equal(HttpStatusCode.InternalServerError, (await lab.Viewer.GetAsync(U($"/api/v1/evidence-packs/{pack.Id}/export?format=pdf"))).StatusCode);
        Assert.Equal(1, await CountAsync(
            "SELECT count(*) FROM aftory.audit_events WHERE tenant_id = @t AND action = 'customer.evidence_pack_exported' AND outcome = 'failed'"));
    }

    [Fact]
    public async Task Another_organisations_customer_and_pack_are_not_found()
    {
        var lab = await LabAsync();
        var other = await LabAsync();
        var pack = await Expect<PackDto>(await other.Admin.PostAsync(U($"/api/v1/customers/{other.CustomerA}/evidence-packs"), null), HttpStatusCode.Created);
        // A customer with no installations still gets a pack: an empty denominator is stated, not hidden.
        Assert.Equal((0, 0), (pack.Installations, pack.Campaigns));

        Assert.Equal(HttpStatusCode.NotFound, (await lab.Admin.PostAsync(U($"/api/v1/customers/{other.CustomerA}/evidence-packs"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await lab.Admin.GetAsync(U($"/api/v1/customers/{other.CustomerA}/evidence-packs"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await lab.Admin.GetAsync(U($"/api/v1/evidence-packs/{pack.Id}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await lab.Viewer.GetAsync(U($"/api/v1/evidence-packs/{pack.Id}/export?format=json"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await lab.Admin.PostAsync(U($"/api/v1/customers/{Guid.NewGuid()}/evidence-packs"), null)).StatusCode);
    }
}
