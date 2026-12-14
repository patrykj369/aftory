// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Platform;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// PSCP-052, the closed pilot (docs/50). The demo kit (deploy/demo/demo.sh) runs as a real process against Aftory on
/// 127.0.0.1, after the onboarding steps an administrator does in the web interface, and the result is the one docs/50 §4
/// promises. The end-of-pilot purge removes one organisation entirely and leaves every other one as it was.
/// </summary>
public sealed class PilotTests : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string Ghsa = "GHSA-5crp-9r3c-p9vr";
    private static readonly string Kit = FindKit();
    private readonly PostgresApiFactory _factory;
    private Uri _base = null!;

    /// <summary>Factories already switched to Kestrel: xUnit builds the class once per test, the fixture once per class.</summary>
    private static readonly HashSet<PostgresApiFactory> OnKestrel = [];

    public PilotTests(PostgresApiFactory factory)
    {
        _factory = factory;
        lock (OnKestrel)
        {
            if (OnKestrel.Add(factory))
            {
                // Real HTTP on the loopback interface: demo.sh reaches Aftory as it would on a pilot server.
                _factory.UseKestrel(o => o.Listen(IPAddress.Loopback, 0));
            }
        }
    }

    public async Task InitializeAsync()
    {
        await _factory.EnsureMigratedAsync();
        _base = new Uri(_factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Demo_kit_gives_the_exposure_docs_50_describes_and_can_be_sent_twice()
    {
        var demo = await OnboardDemoAsync("demo-a");

        // As docs/50 §4: A runs the fixed build, B is partly updated, C runs the vulnerable b103 despite the 1.4.1 label,
        // D has no source and stays unknown, never "not affected".
        var states = await StatesAsync(demo);
        Assert.Equal("fixed", states["lab-cust-a-prod"]);
        Assert.Equal("affected", states["lab-cust-b-prod"]);
        Assert.Equal("affected", states["lab-cust-c-test"]);
        Assert.Equal("unknown", states["lab-cust-d-prod"]);

        var again = await DemoAsync(demo.PipelineToken, demo.CollectorToken, "send");
        Assert.True(again.Exit == 0, again.Error);
        Assert.Contains("release lab-app-b101: already known", again.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(demo.PipelineToken, again.Output + again.Error, StringComparison.Ordinal);
        await DrainAsync();
        Assert.Equal(states, await StatesAsync(demo));
    }

    /// <summary>
    /// PSCP-086 on the demo kit's real evidence: the fixed result of customer A expires within the overview's 7 days and is
    /// announced once; a CRA case whose 24-hour early warning has passed raises one critical alert. No names in either.
    /// </summary>
    [Fact]
    public async Task Expiring_fixed_results_and_a_missed_cra_deadline_are_announced_once_to_a_webhook()
    {
        var demo = await OnboardDemoAsync("demo-hooks");
        var product = (await Json(await demo.Client.GetAsync(U("/api/v1/products"))))["items"]![0]!["id"]!.GetValue<Guid>();
        await Json(await demo.Client.PostAsJsonAsync(U("/api/v1/campaigns"), new { productId = product, vulnerabilityId = Ghsa, ownerRef = "security-lead" }),
            HttpStatusCode.Created);
        var awareAt = DateTimeOffset.UtcNow.AddHours(-30).ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);
        var craCase = (await Json(await demo.Client.PostAsJsonAsync(U("/api/v1/cra-cases"),
            new { vulnerabilityId = Ghsa, productId = product, awareAt, awarenessSource = "researcher" }), HttpStatusCode.Created))["id"]!.GetValue<Guid>();
        var path = FakeWebhookReceiver.NewPath();
        await Json(await demo.Client.PostAsJsonAsync(U("/api/v1/webhooks"),
            new { name = "Expiry", url = $"https://{FakeWebhookReceiver.Host}{path}", topics = new[] { "evidence_expiring", "alerts" } }), HttpStatusCode.Created);

        Task<int> SweepAsync() => _factory.InTenantAsync(demo.Tenant,
            sp => sp.GetRequiredService<Aftory.Infrastructure.Notifications.WebhookSignalEvaluator>().EvaluateAsync(CancellationToken.None));
        Assert.True(await SweepAsync() >= 2);
        Assert.Equal(0, await SweepAsync());
        await DrainAsync();

        var bodies = FakeWebhookReceiver.Instance.For(path).Select(r => JsonNode.Parse(r.Body)!).ToList();
        var expiring = Assert.Single(bodies, b => b["type"]!.GetValue<string>() == "evidence.expiring");
        Assert.True(expiring["data"]!["expiring"]!.GetValue<int>() >= 1);
        Assert.Equal(expiring["data"]!["expiring"]!.GetValue<int>(), expiring["data"]!["new"]!.GetValue<int>());
        Assert.Equal(1, expiring["data"]!["campaigns"]!.GetValue<int>());
        var missed = Assert.Single(bodies, b => b["data"]?["code"]?.GetValue<string>() == "cra_deadline_missed");
        Assert.Equal(("alert.raised", "early_warning", "critical"), (missed["type"]!.GetValue<string>(), missed["data"]!["stage"]!.GetValue<string>(),
            missed["data"]!["severity"]!.GetValue<string>()));
        Assert.Equal($"https://aftory.example.test/cra/{craCase}", missed["link"]!.GetValue<string>());
        var all = string.Join('\n', bodies.Select(b => b.ToJsonString()));
        Assert.DoesNotContain("lab-cust", all, StringComparison.Ordinal);
        Assert.DoesNotContain(Ghsa, all, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Purge_removes_one_organisation_its_history_and_documents_and_nothing_else()
    {
        var gone = await OnboardDemoAsync("purge-me");
        var kept = await OnboardDemoAsync("keep-me");
        var keptBefore = await RowsAsync(kept.Tenant);
        var goneDir = Path.Combine(_factory.RawPath, gone.Tenant.ToString("N"));
        Assert.True(Directory.EnumerateFiles(goneDir, "*", SearchOption.AllDirectories).Any());
        Assert.True((await RowsAsync(gone.Tenant)).Values.Sum() > 0);

        // Refused without the repeated slug, and the files are not removed while the organisation exists.
        var output = new StringWriter();
        Assert.Equal(2, await Aftory.Api.Commands.PurgeTenantCommand.RunAsync(_factory.Services, ["purge-tenant", "purge-me"], output));
        Assert.Equal(2, await Aftory.Api.Commands.PurgeTenantCommand.RunAsync(_factory.Services, ["purge-tenant", "purge-me", "--confirm", "keep-me"], output));
        Assert.Equal(1, await Aftory.Api.Commands.PurgeTenantCommand.RunFilesAsync(_factory.Services, ["purge-tenant-files", gone.Tenant.ToString()], output));
        Assert.True(Directory.Exists(goneDir));

        output = new StringWriter();
        Assert.Equal(0, await Aftory.Api.Commands.PurgeTenantCommand.RunAsync(_factory.Services, ["purge-tenant", "purge-me", "--confirm", "purge-me"], output));
        Assert.Contains($"tenant-id={gone.Tenant}", output.ToString(), StringComparison.Ordinal);
        Assert.Equal(0, await Aftory.Api.Commands.PurgeTenantCommand.RunFilesAsync(_factory.Services, ["purge-tenant-files", gone.Tenant.ToString()], output));
        Assert.False(Directory.Exists(goneDir));

        Assert.All(await RowsAsync(gone.Tenant), t => Assert.True(t.Value == 0, $"{t.Key}: {t.Value} rows left"));
        Assert.Equal(keptBefore, await RowsAsync(kept.Tenant));
        Assert.Equal(0L, await ScalarAsync("SELECT count(*) FROM aftory.tenants WHERE slug = 'purge-me'"));
        Assert.Equal(0L, await ScalarAsync($"SELECT count(*) FROM aftory.users WHERE id IN ('{gone.Admin}', '{gone.Security}')"));
        Assert.Equal(2L, await ScalarAsync($"SELECT count(*) FROM aftory.users WHERE id IN ('{kept.Admin}', '{kept.Security}')"));
        Assert.Equal(1L, await ScalarAsync(
            $"SELECT count(*) FROM aftory.audit_events WHERE tenant_id IS NULL AND action = 'tenant.purged' AND object_id = '{gone.Tenant}'"));

        // The other organisation still works, and its documents still verify.
        Assert.Equal("affected", (await StatesAsync(kept))["lab-cust-b-prod"]);
        await using var scope = _factory.Services.CreateCrossTenantScope();
        var (_, problems) = await scope.ServiceProvider.GetRequiredService<RawDocumentStore>().VerifyAllAsync(CancellationToken.None);
        Assert.Empty(problems);

        // History guards are back on: the runtime role still cannot delete history.
        await using var runtime = new NpgsqlConnection(_factory.RuntimeConnectionString);
        await runtime.OpenAsync();
        await using (var cross = new NpgsqlCommand("SELECT set_config('aftory.cross_tenant', 'on', false)", runtime))
        {
            await cross.ExecuteNonQueryAsync();
        }

        Assert.True(await ScalarAsync($"SELECT count(*) FROM aftory.observations WHERE tenant_id = '{kept.Tenant}'") > 0);
        await using var delete = new NpgsqlCommand($"DELETE FROM aftory.observations WHERE tenant_id = '{kept.Tenant}'", runtime);
        await Assert.ThrowsAsync<PostgresException>(() => delete.ExecuteNonQueryAsync());
        Assert.Equal(1, await Aftory.Api.Commands.PurgeTenantCommand.RunAsync(_factory.Services, ["purge-tenant", "purge-me", "--confirm", "purge-me"], new StringWriter()));
    }

    // ---- onboarding as docs/50 §4 describes it ------------------------------------------------------------------------

    private sealed record Demo(Guid Tenant, Guid Admin, Guid Security, HttpClient Client, string PipelineToken, string CollectorToken,
        Dictionary<string, Guid> Installations);

    private async Task<Demo> OnboardDemoAsync(string slug)
    {
        var adminUser = await _factory.UserAsync($"{slug}-admin");
        var tenant = await _factory.TenantAsync(adminUser, slug);
        var securityUser = await _factory.UserAsync($"{slug}-security");
        await _factory.AddMemberAsync(tenant, securityUser, Role.SecurityManager);
        var admin = await SessionAsync(adminUser);
        var security = await SessionAsync(securityUser);

        // 1. Product, then the installed base from the files demo.sh prepare writes.
        var product = (await Json(await admin.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App (demo)" }), HttpStatusCode.Created))["id"]!
            .GetValue<Guid>();
        var dir = Directory.CreateTempSubdirectory("aftory-demo-").FullName;
        var prepared = await DemoAsync(null, null, "prepare", dir);
        Assert.True(prepared.Exit == 0, prepared.Error);
        using (var form = new MultipartFormDataContent())
        {
            foreach (var name in new[] { "customers", "installations", "nodes" })
            {
                var part = new ByteArrayContent(await File.ReadAllBytesAsync(Path.Combine(dir, $"{name}.csv")));
                part.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
                form.Add(part, name, $"{name}.csv");
            }

            var preview = await Json(await admin.PostAsync(U("/api/v1/installation-imports"), form), HttpStatusCode.Created);
            Assert.Equal(0, preview["errorCount"]!.GetValue<int>());
            await Json(await admin.PostAsync(U($"/api/v1/installation-imports/{preview["id"]}/commit"), null), HttpStatusCode.Accepted);
        }

        Directory.Delete(dir, recursive: true);
        await DrainAsync();
        var installations = (await Json(await admin.GetAsync(U("/api/v1/installations"))))["items"]!.AsArray()
            .ToDictionary(i => i!["externalId"]!.GetValue<string>(), i => i!["id"]!.GetValue<Guid>());
        Assert.Equal(4, installations.Count);

        // 2. Two sources for A, B and C; D gets none.
        Guid[] scope = [installations["lab-cust-a-prod"], installations["lab-cust-b-prod"], installations["lab-cust-c-test"]];
        var pipeline = await SourceAsync(admin, "Demo pipeline", "pipeline", ["pipeline"], scope);
        var collector = await SourceAsync(admin, "Demo collector", "collector", ["runtime"], scope);

        // 3. The producer's side.
        var sent = await DemoAsync(pipeline, collector, "send");
        Assert.True(sent.Exit == 0, sent.Output + sent.Error);
        await DrainAsync();

        // 4. Findings and the Security Manager's assessments.
        var releases = (await Json(await admin.GetAsync(U($"/api/v1/products/{product}/releases"))))["items"]!.AsArray()
            .ToDictionary(r => r!["releaseExternalId"]!.GetValue<string>(), r => r!["id"]!.GetValue<Guid>());
        foreach (var build in new[] { "lab-app-b101", "lab-app-b103" })
        {
            var doc = await File.ReadAllTextAsync(Path.Combine(Kit, "findings", $"{build}.json"));
            await Json(await admin.PostAsync(U($"/api/v1/releases/{releases[build]}/finding-imports"), new StringContent(doc, Encoding.UTF8, "application/json")),
                HttpStatusCode.Accepted);
        }

        await DrainAsync();
        foreach (var (build, outcome) in new[] { ("lab-app-b101", "affected"), ("lab-app-b103", "affected"), ("lab-app-b102", "fixed") })
        {
            using var put = new HttpRequestMessage(HttpMethod.Put, U($"/api/v1/releases/{releases[build]}/assessments/{Ghsa}"))
            {
                Content = JsonContent.Create(new { outcome, reason = $"Demo assessment of {build}.", evidenceRefs = new[] { "DEMO" } }),
            };
            put.Headers.IfMatch.Add(new EntityTagHeaderValue("\"0\""));
            var draft = await Json(await security.SendAsync(put));
            using var approve = new HttpRequestMessage(HttpMethod.Post, U($"/api/v1/assessments/{draft["id"]}/approve"));
            approve.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{draft["revision"]}\""));
            await Json(await security.SendAsync(approve));
        }

        await DrainAsync();
        return new Demo(tenant, adminUser, securityUser, admin, pipeline, collector, installations);
    }

    private static async Task<Dictionary<string, string>> StatesAsync(Demo demo)
    {
        var states = new Dictionary<string, string>();
        foreach (var (externalId, id) in demo.Installations)
        {
            states[externalId] = (await Json(await demo.Client.GetAsync(U($"/api/v1/installations/{id}/exposure?vulnerabilityId={Ghsa}"))))["state"]!
                .GetValue<string>();
        }

        return states;
    }

    private static async Task<string> SourceAsync(HttpClient admin, string name, string type, string[] kinds, Guid[] installations)
    {
        var id = (await Json(await admin.PostAsJsonAsync(U("/api/v1/sources"), new { name, type, allowedKinds = kinds }), HttpStatusCode.Created))["source"]!["id"]!
            .GetValue<Guid>();
        await Json(await admin.PutAsJsonAsync(U($"/api/v1/sources/{id}/scope"), new { installationIds = installations, nodeIds = Array.Empty<Guid>() }));
        await Json(await admin.PostAsync(U($"/api/v1/sources/{id}/activate"), null));
        return (await Json(await admin.PostAsync(U($"/api/v1/sources/{id}/credentials"), null), HttpStatusCode.Created))["token"]!.GetValue<string>();
    }

    /// <summary>The kit as an operator runs it: its own process, the tokens only in the environment.</summary>
    private async Task<(int Exit, string Output, string Error)> DemoAsync(string? pipeline, string? collector, params string[] args)
    {
        var start = new ProcessStartInfo("bash", [Path.Combine(Kit, "demo.sh"), .. args])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
        };
        start.Environment["AFTORY_URL"] = _base.ToString().TrimEnd('/');
        if (pipeline is not null)
        {
            start.Environment["AFTORY_DEMO_PIPELINE_TOKEN"] = pipeline;
            start.Environment["AFTORY_DEMO_COLLECTOR_TOKEN"] = collector;
        }

        using var process = Process.Start(start)!;
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await output, await error);
    }

    private async Task<Dictionary<string, long>> RowsAsync(Guid tenant)
    {
        await using var connection = new NpgsqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        var tables = new List<string>();
        await using (var list = new NpgsqlCommand("""
            SELECT c.table_name FROM information_schema.columns c
              JOIN information_schema.tables t ON t.table_schema = c.table_schema AND t.table_name = c.table_name
             WHERE c.table_schema = 'aftory' AND c.column_name = 'tenant_id' AND t.table_type = 'BASE TABLE' ORDER BY 1
            """, connection))
        await using (var reader = await list.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                tables.Add(reader.GetString(0));
            }
        }

        var rows = new Dictionary<string, long>();
        foreach (var table in tables)
        {
            await using var count = new NpgsqlCommand($"SELECT count(*) FROM aftory.\"{table}\" WHERE tenant_id = '{tenant}'", connection);
            rows[table] = (long)(await count.ExecuteScalarAsync())!;
        }

        return rows;
    }

    private async Task<long> ScalarAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private async Task DrainAsync()
    {
        var runner = _factory.Services.GetRequiredService<JobRunner>();
        var outbox = _factory.Services.GetRequiredService<OutboxDispatcher>();
        while (await runner.RunDueAsync(20, CancellationToken.None) + await outbox.DispatchAsync(50, CancellationToken.None) > 0)
        {
        }
    }

    private static string FindKit()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var kit = Path.Combine(dir.FullName, "deploy", "demo");
            if (File.Exists(Path.Combine(kit, "demo.sh")))
            {
                return kit;
            }
        }

        throw new InvalidOperationException("deploy/demo not found above the test output directory.");
    }

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static async Task<JsonNode> Json(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri}: {(int)response.StatusCode} {body}");
        return JsonNode.Parse(body)!;
    }

    private async Task<HttpClient> SessionAsync(Guid userId)
    {
        var client = new HttpClient(new CookieJar { InnerHandler = new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false } }) { BaseAddress = _base };
        (await client.GetAsync(U($"{PostgresApiFactory.TestSignInPath}?userId={userId}"))).EnsureSuccessStatusCode();
        var csrf = await Json(await client.GetAsync(U("/api/v1/auth/csrf")));
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf["token"]!.GetValue<string>());
        return client;
    }

    /// <summary>The session cookie is Secure; over loopback HTTP this jar sends it back, as the bundled TLS proxy would.</summary>
    private sealed class CookieJar : DelegatingHandler
    {
        private readonly Dictionary<string, string> _cookies = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (_cookies.Count > 0)
            {
                request.Headers.Add("Cookie", string.Join("; ", _cookies.Select(c => $"{c.Key}={c.Value}")));
            }

            var response = await base.SendAsync(request, cancellationToken);
            if (response.Headers.TryGetValues("Set-Cookie", out var values))
            {
                foreach (var pair in values.Select(v => v.Split(';')[0]))
                {
                    var eq = pair.IndexOf('=', StringComparison.Ordinal);
                    _cookies[pair[..eq]] = pair[(eq + 1)..];
                }
            }

            return response;
        }
    }
}
