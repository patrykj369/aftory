// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Json;
using System.Text;
using Aftory.Infrastructure.Platform;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-088: native scanner reports through the findings import (docs/57). The real Trivy, OSV-Scanner and SARIF runs
/// of lab/fixtures/scanners (Trivy, Grype, OSV-Scanner) go in as sent and come out as the same findings as Aftory's own format would give.
/// </summary>
public class ScannerImportTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Product(Guid Id);
    private sealed record Release(Guid Id);
    private sealed record Issue(string Path, string Message);
    private sealed record Counts(int Reported, int New, int SeenAgain, int NoLongerReported, int Ignored);
    private sealed record Scanner(string Name, string? Version, string? Database);
    private sealed record Import(Guid Id, string SourceImportId, string Format, string Status, Counts? Counts, Issue[] Errors, Scanner? Scanner);
    private sealed record Component(string Name, string Version, string? Purl);
    private sealed record FindingDto(string VulnerabilityId, string[] Aliases, string Severity, string Scanner, Component Component);
    private sealed record FindingPage(FindingDto[] Items);
    private sealed record Problem(Dictionary<string, string[]>? Errors);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static byte[] Lab(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures", "scanners", name));

    private static ByteArrayContent Body(byte[] bytes, string mediaType = "application/json")
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(mediaType);
        return content;
    }

    private async Task<(HttpClient Client, Guid Release)> ReleaseAsync()
    {
        var admin = await factory.UserAsync("admin");
        await factory.TenantAsync(admin);
        var client = await factory.SessionAsync(admin);
        var product = (await (await client.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App" })).Content.ReadFromJsonAsync<Product>())!;
        var release = await client.PostAsync(U($"/api/v1/products/{product.Id}/releases"),
            new StringContent(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "releases", "lab-app-b101.json")), Encoding.UTF8, "application/json"));
        return (client, (await release.Content.ReadFromJsonAsync<Release>())!.Id);
    }

    private async Task<Import> ImportAsync(HttpClient client, Guid release, string format, string file, string mediaType = "application/json",
        HttpStatusCode expected = HttpStatusCode.Accepted)
    {
        var response = await client.PostAsync(U($"/api/v1/releases/{release}/finding-imports?format={format}"), Body(Lab(file), mediaType));
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        var import = (await response.Content.ReadFromJsonAsync<Import>())!;
        await factory.Services.GetRequiredService<JobRunner>().RunDueAsync(20, CancellationToken.None);
        return (await client.GetFromJsonAsync<Import>(U($"/api/v1/finding-imports/{import.Id}")))!;
    }

    [Fact]
    public async Task Trivy_osv_scanner_and_sarif_reports_become_findings_of_the_release()
    {
        var (client, release) = await ReleaseAsync();

        var trivy = await ImportAsync(client, release, "trivy", "trivy-b101.json");
        var osv = await ImportAsync(client, release, "osv_scanner", "osv-scanner-b101.json");
        var sarif = await ImportAsync(client, release, "sarif", "trivy-fs-mixed.sarif", "application/sarif+json");
        var grype = await ImportAsync(client, release, "grype", "grype-b101.json");

        Assert.Equal(("accepted", "trivy", "Trivy", "0.77.0"), (trivy.Status, trivy.Format, trivy.Scanner!.Name, trivy.Scanner.Version));
        Assert.Matches("^trivy-[0-9a-f]{16}$", trivy.SourceImportId);
        Assert.Equal(1, trivy.Counts!.New);
        Assert.Equal(("accepted", "osv_scanner"), (osv.Status, osv.Format));
        Assert.Equal(("accepted", 2), (sarif.Status, sarif.Counts!.Ignored));
        Assert.Equal(("accepted", "grype", "v6.1.10 built 2026-12-14T06:33:18Z"), (grype.Status, grype.Format, grype.Scanner!.Database));
        var findings = (await client.GetFromJsonAsync<FindingPage>(U($"/api/v1/releases/{release}/findings")))!.Items;
        // Scanner is part of a finding's identity (docs/23), and so is the component: Trivy's SARIF names the package without a purl,
        // so it stays a finding of its own next to the one from Trivy's JSON (docs/57 §3).
        Assert.Equal(4, findings.Length);
        Assert.Contains(findings, f => f.Scanner == "Trivy" && f.VulnerabilityId == "CVE-2024-21907" && f.Aliases.Contains("GHSA-5crp-9r3c-p9vr")
            && f.Component.Purl == "pkg:nuget/Newtonsoft.Json@12.0.3");
        Assert.Contains(findings, f => f.Scanner == "Trivy" && f.VulnerabilityId == "CVE-2024-21907" && f.Component.Purl is null);
        Assert.Contains(findings, f => f.Scanner == "Grype" && f.VulnerabilityId == "GHSA-5crp-9r3c-p9vr" && f.Aliases.Contains("CVE-2024-21907"));
        Assert.Contains(findings, f => f.Scanner == "OSV-Scanner" && f.VulnerabilityId == "GHSA-5crp-9r3c-p9vr" && f.Aliases.Contains("CVE-2024-21907"));
        Assert.All(findings, f => Assert.Equal(("Newtonsoft.Json", "12.0.3", "high"), (f.Component.Name, f.Component.Version, f.Severity)));

        // The original is kept byte for byte.
        var document = await client.GetByteArrayAsync(U($"/api/v1/finding-imports/{trivy.Id}/document"));
        Assert.Equal(Lab("trivy-b101.json"), document);
    }

    [Fact]
    public async Task The_same_file_is_the_same_import_and_a_new_scan_drops_what_it_no_longer_reports()
    {
        var (client, release) = await ReleaseAsync();
        var first = await ImportAsync(client, release, "trivy", "trivy-b101.json");

        var again = await ImportAsync(client, release, "trivy", "trivy-b101.json", expected: HttpStatusCode.OK);
        Assert.Equal(first.Id, again.Id);

        // A clean Trivy scan of the same release: the finding is flagged "no longer reported", never fixed.
        var clean = await ImportAsync(client, release, "trivy", "trivy-b102.json");
        Assert.Equal(("accepted", 1), (clean.Status, clean.Counts!.NoLongerReported));
    }

    [Fact]
    public async Task Wrong_formats_are_refused_before_anything_is_stored()
    {
        var (client, release) = await ReleaseAsync();
        async Task<Problem> Refused(string query, byte[] body, string mediaType = "application/json")
        {
            var response = await client.PostAsync(U($"/api/v1/releases/{release}/finding-imports{query}"), Body(body, mediaType));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<Problem>())!;
        }

        Assert.Contains("format", (await Refused("?format=snyk", Lab("trivy-b101.json"))).Errors!.Keys);
        Assert.Contains("$", (await Refused("?format=grype", Lab("trivy-b101.json"))).Errors!.Keys);
        Assert.Contains("importId", (await Refused("?format=trivy&importId=%20bad", Lab("trivy-b101.json"))).Errors!.Keys);
        Assert.Contains("importId", (await Refused("?importId=x", Lab("trivy-b101.json"))).Errors!.Keys);
        var wrongType = await client.PostAsync(U($"/api/v1/releases/{release}/finding-imports?format=trivy"), Body(Lab("trivy-b101.json"), "application/sarif+json"));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, wrongType.StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<FindingPage>(U($"/api/v1/releases/{release}/finding-imports")))!.Items);
    }

    [Fact]
    public async Task A_named_import_id_makes_a_rescan_a_conflict_not_a_silent_overwrite()
    {
        var (client, release) = await ReleaseAsync();
        var first = await client.PostAsync(U($"/api/v1/releases/{release}/finding-imports?format=sarif&importId=nightly-2026-12-14"), Body(Lab("trivy-b101.sarif")));
        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);

        var other = await client.PostAsync(U($"/api/v1/releases/{release}/finding-imports?format=sarif&importId=nightly-2026-12-14"), Body(Lab("osv-scanner-b101.sarif")));
        Assert.Equal(HttpStatusCode.Conflict, other.StatusCode);
    }
}
