// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Aftory.Domain.Integrations;
using Aftory.Infrastructure.Campaigns;
using Aftory.Infrastructure.Integrations;
using Aftory.Infrastructure.Platform;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.IntegrationTests;

/// <summary>
/// T-INT-01 and PSCP-044: the whole workflow on the lab, end to end. Aftory listens on 127.0.0.1 (real Kestrel, real
/// PostgreSQL); the three real lab builds run as processes on this machine; every input takes the vendor's own path:
/// aftory-emit for the CI/CD contract, the Collector SDK inside the running application, aftory-measure with
/// aftory-emit for the operator, Dependency-Track (the live lab server when AFTORY_LAB_DTRACK_URL names it, otherwise its
/// recorded answers). Decisions (assessment, exception, closure) are a person's, through the API as the UI makes them.
/// </summary>
/// <remarks>
/// Runs only from <c>lab/lab.sh e2e</c>, which builds the tools and sets AFTORY_LAB_E2E to the lab directory; without it
/// there is nothing to run and the test returns. The expected results were written first: lab/EXPECTED.md. The actual
/// results are written to lab/fixtures/e2e/ (one directory per Dependency-Track mode) and every divergence fails the test.
/// </remarks>
public sealed class LabE2ETests : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string Ghsa = "GHSA-5crp-9r3c-p9vr";
    private const string Product = "lab-app";
    private const string InstA = "lab-cust-a-prod";
    private const string InstB = "lab-cust-b-prod";
    private const string InstC = "lab-cust-c-test";
    private const string InstD = "lab-cust-d-prod";
    private static readonly string? LabDir = Environment.GetEnvironmentVariable("AFTORY_LAB_E2E");
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(90);

    /// <summary>
    /// Clock tolerance of the evidence policy for this run. With the default 300 s an observation less than five minutes after
    /// a deployment is order_ambiguous (docs/28, step 3) and confirms nothing; the lab shortens the wait, never the rule.
    /// </summary>
    private const int ToleranceSeconds = 20;

    private readonly PostgresApiFactory _factory;
    private readonly List<Result> _results = [];
    private readonly Dictionary<string, LabNode> _nodes = [];
    private readonly Dictionary<string, Guid> _installations = [];
    private readonly Dictionary<string, Guid> _releases = [];
    private Uri _base = null!;
    private string _out = null!;

    private sealed record Result(string Step, string Expected, string Actual, bool Ok);

    /// <summary>One application node of the lab: its own directory, port and, while it runs, its process.</summary>
    private sealed class LabNode(string id, string installation, int port, string dir)
    {
        public string Id { get; } = id;
        public string Installation { get; } = installation;
        public int Port { get; } = port;
        public string Dir { get; } = dir;
        public Guid NodeId { get; set; }
        public Process? Process { get; set; }
    }

    public LabE2ETests(PostgresApiFactory factory)
    {
        _factory = factory;
        if (LabDir is not null)
        {
            // Real HTTP on the loopback interface: the tools and the lab processes reach Aftory as they would in production.
            _factory.UseKestrel(o => o.Listen(IPAddress.Loopback, 0));
        }
    }

    public async Task InitializeAsync()
    {
        if (LabDir is null)
        {
            return;
        }

        await _factory.EnsureMigratedAsync();
        var addresses = _factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;
        _base = new Uri(addresses.First());
        _out = Path.Combine(LabDir, "out", "e2e");
    }

    public Task DisposeAsync()
    {
        foreach (var node in _nodes.Values)
        {
            Stop(node);
        }

        return Task.CompletedTask;
    }

    [Fact]
    public async Task The_whole_workflow_runs_on_the_lab_as_written_in_EXPECTED()
    {
        if (LabDir is null)
        {
            return;
        }

        try
        {
            await RunAsync();
        }
        catch (Exception e)
        {
            _results.Add(new Result("run", "the scenario runs to the end", $"stopped: {e.GetType().Name}: {e.Message}", false));
            throw;
        }
        finally
        {
            await WriteResultsAsync();
        }

        var failed = _results.Where(r => !r.Ok).ToList();
        Assert.True(failed.Count == 0, string.Join(Environment.NewLine, failed.Select(r => $"{r.Step}: expected {r.Expected}, got {r.Actual}")));
    }

    private async Task RunAsync()
    {
        var dtrackLive = FakeDependencyTrack.LiveBaseUrl is not null && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AFTORY_LAB_DTRACK_KEY"));

        // Organisation: an administrator and a Security Manager, the product, and the installed base from the CSV import.
        var adminUser = await _factory.UserAsync("admin");
        var tenant = await _factory.TenantAsync(adminUser);
        var admin = await SessionAsync(adminUser);
        var smUser = await _factory.UserAsync("security");
        await _factory.AddMemberAsync(tenant, smUser, Role.SecurityManager);
        var security = await SessionAsync(smUser);
        var product = (await Json(await admin.PostAsJsonAsync(U("/api/v1/products"), new { externalId = Product, name = "Lab App" }), HttpStatusCode.Created))["id"]!
            .GetValue<Guid>();
        await ImportInstalledBaseAsync(admin);

        // Sources, each scoped to what it may speak for (EXPECTED: d1 has none).
        var pipeline = await SourceAsync(admin, "Azure DevOps lab-app", "pipeline", ["pipeline"], installations: [InstA, InstB, InstC]);
        var collector = await SourceAsync(admin, "Lab App collector SDK", "collector", ["runtime"], nodes: ["a1", "b1", "b2"]);
        var operatorSource = await SourceAsync(admin, "Operator measurement", "other", ["runtime"], nodes: ["c1"]);

        var policy = await admin.GetAsync(U("/api/v1/evidence-policy"));
        var current = (await Json(policy))["current"]!;
        using (var put = new HttpRequestMessage(HttpMethod.Put, U("/api/v1/evidence-policy")))
        {
            put.Content = JsonContent.Create(new
            {
                runtimeValidityHours = current["runtimeValidityHours"]!.GetValue<int>(),
                futureToleranceSeconds = ToleranceSeconds,
                conflictWindowMinutes = current["conflictWindowMinutes"]!.GetValue<int>(),
                runtimeMethods = current["runtimeMethods"]!.AsArray().Select(m => m!.GetValue<string>()).ToArray(),
                note = "Lab E2E: shorter clock tolerance so a run takes minutes, not hours.",
            });
            put.Headers.IfMatch.Add(policy.Headers.ETag!);
            var revised = await Json(await admin.SendAsync(put));
            Record("0 evidence policy", $"clock tolerance {ToleranceSeconds} s as a new revision", $"revision {revised["revision"]}, tolerance {revised["futureToleranceSeconds"]} s",
                revised["futureToleranceSeconds"]!.GetValue<int>() == ToleranceSeconds);
        }

        // 1. Build: manifests from the published files, SBOMs; Dependency-Track; the Security Manager's assessment.
        foreach (var (build, label) in new[] { ("lab-app-b101", "1.4.0"), ("lab-app-b102", "1.4.1"), ("lab-app-b103", "1.4.1") })
        {
            var manifest = Path.Combine(_out, "work", $"{build}.json");
            await EmitOkAsync(pipeline.Token, "manifest", "--release", build, "--version", label, "--publish-dir", Publish(build), "--out", manifest);
            // Without "components": a hint of aftory-emit that is not part of the identity and that the lab tool does not write (docs/108).
            var emitted = JsonNode.Parse(await File.ReadAllTextAsync(manifest))!;
            foreach (var artifact in emitted["artifacts"]!.AsArray())
            {
                artifact!.AsObject().Remove("components");
            }

            var same = JsonNode.DeepEquals(emitted,
                JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(LabDir!, "fixtures", "releases", $"{build}.json"))));
            Record($"1 manifest {build}", "identical to fixtures/releases", same ? "identical" : "differs (another SDK?)", same);
            await EmitOkAsync(pipeline.Token, "release", "--product", Product, "--manifest", manifest);
            await EmitOkAsync(pipeline.Token, "sbom", "--product", Product, "--release", build, "--file", Path.Combine(LabDir!, "fixtures", "sbom", $"{build}.cdx.json"));
        }

        var releases = (await Json(await admin.GetAsync(U($"/api/v1/products/{product}/releases"))))["items"]!.AsArray();
        foreach (var r in releases)
        {
            _releases[r!["releaseExternalId"]!.GetValue<string>()] = r["id"]!.GetValue<Guid>();
        }

        Record("1 releases", "b101, b102, b103 registered", string.Join(", ", _releases.Keys.Order()), _releases.Count == 3);

        var dtKey = dtrackLive ? Environment.GetEnvironmentVariable("AFTORY_LAB_DTRACK_KEY")! : null;
        FakeDependencyTrack.Scenario? recorded = null;
        if (dtKey is null)
        {
            (dtKey, recorded) = FakeDependencyTrack.Instance.NewKey();
        }

        var dtUrl = dtrackLive ? FakeDependencyTrack.LiveBaseUrl! : FakeDependencyTrack.BaseUrl + "/";
        await Json(await admin.PutAsJsonAsync(U("/api/v1/integrations/dependency-track"), new { baseUrl = dtUrl, apiKey = dtKey }));
        var projects = (await Json(await admin.GetAsync(U("/api/v1/integrations/dependency-track/projects"))))["items"]!.AsArray();
        var mappings = new Dictionary<string, Guid>();
        foreach (var build in _releases.Keys)
        {
            var project = projects.Single(p => p!["name"]!.GetValue<string>() == Product && p["version"]?.GetValue<string>() == build)!;
            var mapping = await Json(await admin.PostAsJsonAsync(U("/api/v1/integrations/dependency-track/mappings"),
                new { projectUuid = project["uuid"]!.GetValue<Guid>(), releaseId = _releases[build] }), HttpStatusCode.Created);
            mappings[build] = mapping["id"]!.GetValue<Guid>();
            await Json(await admin.PostAsync(U($"/api/v1/dependency-track-mappings/{mappings[build]}/approve"), null));
        }

        await DrainAsync();
        foreach (var build in _releases.Keys.Order())
        {
            var found = await FindingIdsAsync(admin, build);
            var expected = build == "lab-app-b102" ? "" : Ghsa;
            Record($"1 Dependency-Track {build}", expected == "" ? "no finding" : expected, found == "" ? "no finding" : found, found == expected);
        }

        await AssessAsync(security, "lab-app-b101", "affected");
        await AssessAsync(security, "lab-app-b103", "affected");
        await AssessAsync(security, "lab-app-b102", "fixed");

        // 2. Deployments reported by the pipeline, nothing measured yet: a change is never proof of what runs.
        var run = $"lab-e2e-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}";
        foreach (var (inst, node, build) in new[] { (InstA, "a1", "lab-app-b102"), (InstB, "b1", "lab-app-b102"), (InstB, "b2", "lab-app-b101"),
                     (InstC, "c1", "lab-app-b103") })
        {
            await EmitOkAsync(pipeline.Token, "deployment", "--installation", inst, "--node", node, "--release", build, "--run", run, "--system", "lab-pipeline");
        }

        await DrainAsync();
        var states = new List<string>();
        foreach (var inst in new[] { InstA, InstB, InstC, InstD })
        {
            states.Add($"{inst[9..]}={(await ExposureAsync(admin, inst))["state"]!.GetValue<string>()}");
        }

        Record("2 deployments only (T-EV-01)", "no installation fixed", string.Join(", ", states), states.All(s => !s.EndsWith("=fixed", StringComparison.Ordinal)));

        // 3. Runtime: three processes with the Collector SDK, one measured by the operator; d1 runs but nobody may observe it.
        Start(_nodes["a1"], "lab-app-b102", collector.Token);
        Start(_nodes["b1"], "lab-app-b102", collector.Token);
        Start(_nodes["b2"], "lab-app-b101", collector.Token);
        Start(_nodes["c1"], "lab-app-b103", null);
        Start(_nodes["d1"], "lab-app-b101", null);
        await PastToleranceAsync();
        await MeasureAsync(_nodes["c1"], operatorSource.Token);

        await ExpectStateAsync(admin, "3 runtime A", InstA, "fixed");
        await ExpectStateAsync(admin, "3 runtime B (partial rollout, b2 on b101)", InstB, "affected", e => NodeRelease(e, "b2") == "lab-app-b101");
        await ExpectStateAsync(admin, "3 runtime C (b103, not b102, label 1.4.1)", InstC, "affected", e => NodeRelease(e, "c1") == "lab-app-b103");
        var d = await ExposureAsync(admin, InstD);
        var dState = d["state"]!.GetValue<string>();
        var dGaps = Gaps(d, "d1");
        Record("3 runtime D (no source)", "not fixed/not_affected, gap runtime_observation_missing on d1", $"{dState}; gaps {dGaps}",
            dState is not ("fixed" or "not_affected") && dGaps.Contains("runtime_observation_missing", StringComparison.Ordinal));

        // 4. Campaign with target b102: verified closure refused while B, C and D are open.
        var campaign = await Json(await admin.PostAsJsonAsync(U("/api/v1/campaigns"),
            new { productId = product, vulnerabilityId = Ghsa, ownerRef = "security-lead", targetReleaseId = _releases["lab-app-b102"] }), HttpStatusCode.Created);
        var campaignId = campaign["campaign"]!["id"]!.GetValue<Guid>();
        Record("4 campaign scope", "4 installations", $"{campaign["installations"]!.AsArray().Count} installations", campaign["installations"]!.AsArray().Count == 4);
        var refused = await security.PostAsJsonAsync(U($"/api/v1/campaigns/{campaignId}/close"), new { reason = "Everything updated." });
        var blocking = refused.StatusCode == (HttpStatusCode)422
            ? string.Join(", ", JsonNode.Parse(await refused.Content.ReadAsStringAsync())!["blocking"]!.AsArray()
                .Select(b => b!["installationExternalId"]!.GetValue<string>()[9..]).Order())
            : "";
        Record("4 closure refused", "422, blocking b-prod, c-test, d-prod", $"{(int)refused.StatusCode}, blocking {blocking}",
            refused.StatusCode == (HttpStatusCode)422 && blocking == "b-prod, c-test, d-prod");

        // 5. Visible synchronisation errors: a pipeline outside its scope, Dependency-Track down.
        var denied = await EmitAsync(pipeline.Token, "deployment", "--installation", InstD, "--node", "d1", "--release", "lab-app-b102", "--run", run,
            "--system", "lab-pipeline");
        var health = await Json(await admin.GetAsync(U($"/api/v1/sources/{pipeline.Id}/health")));
        var denial = health["lastDenial"]?["reason"]?.GetValue<string>();
        Record("5 pipeline outside scope", "refused 403, last denial on the source", $"exit {denied.Exit}, {FirstLine(denied.Error)}; last denial {denial ?? "none"}",
            denied.Exit != 0 && denied.Error.Contains("403", StringComparison.Ordinal) && denial is not null);
        Record("5 d1 unchanged", "no evidence on d1", Gaps(await ExposureAsync(admin, InstD), "d1"),
            Gaps(await ExposureAsync(admin, InstD), "d1").Contains("runtime_observation_missing", StringComparison.Ordinal));

        if (recorded is not null)
        {
            var b101 = mappings["lab-app-b101"];
            recorded.Status = HttpStatusCode.ServiceUnavailable;
            var failed = await SyncNowAsync(tenant, b101);
            var status = (await Json(await admin.GetAsync(U("/api/v1/integrations/status"))))["dependencyTrack"]!["mappings"]!.AsArray()
                .Single(m => m!["mappingId"]!.GetValue<Guid>() == b101)!;
            var findings = await FindingIdsAsync(admin, "lab-app-b101");
            Record("5 Dependency-Track down", "sync failed, error in status, findings unchanged",
                $"{failed?.Outcome.ToString().ToLowerInvariant()}; status {status["state"]}, error {status["lastError"]}; findings {findings}",
                failed?.Outcome == SyncOutcome.Failed && status["lastError"] is not null && findings == Ghsa);
            recorded.Status = null;
            recorded.AnalysisShiftMs = 60_000;
            var back = await SyncNowAsync(tenant, b101);
            Record("5 Dependency-Track back", "imported", back?.Outcome.ToString().ToLowerInvariant() ?? "none", back?.Outcome == SyncOutcome.Imported);
        }
        else
        {
            Record("5 Dependency-Track down", "only with the recorded answers", "skipped: live server", true);
        }

        // 6. Update. b2: deployment, files on disk without a restart (review), then the restart. c1: deployment, restart, measurement.
        await EmitOkAsync(pipeline.Token, "deployment", "--installation", InstB, "--node", "b2", "--release", "lab-app-b102", "--run", run + "-u", "--system",
            "lab-pipeline");
        Deploy(_nodes["b2"], "lab-app-b102");
        // EXPECTED named the gap evidence_needs_review; docs/28 gives a node on review that runs a release assessed affected the
        // state affected, and an affected node has no gaps. What EXPECTED asked for is checked: b2 on review, B not fixed.
        await ExpectStateAsync(admin, "6 b2 files swapped, no restart", InstB, null,
            e => NodeEvidence(e, "b2") == "review_required" && e["state"]!.GetValue<string>() != "fixed",
            "not fixed, b2 on review (review_required)");
        Restart(_nodes["b2"], collector.Token);
        await ExpectStateAsync(admin, "6 b2 restarted on b102", InstB, "fixed");

        await EmitOkAsync(pipeline.Token, "deployment", "--installation", InstC, "--node", "c1", "--release", "lab-app-b102", "--run", run + "-u", "--system",
            "lab-pipeline");
        Deploy(_nodes["c1"], "lab-app-b102");
        Restart(_nodes["c1"], null);
        await PastToleranceAsync();
        await MeasureAsync(_nodes["c1"], operatorSource.Token);
        await ExpectStateAsync(admin, "6 c1 restarted on b102, measured", InstC, "fixed");

        // 7. D: an exception by the Security Manager, then the closure.
        await Json(await security.PostAsJsonAsync(U($"/api/v1/campaigns/{campaignId}/exceptions"), new
        {
            installationId = _installations[InstD],
            reason = "No runtime source agreed with customer D; risk accepted until the next maintenance window.",
            expiresAt = (DateTimeOffset.UtcNow + TimeSpan.FromDays(30)).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
        }), HttpStatusCode.Created);
        var closed = await security.PostAsJsonAsync(U($"/api/v1/campaigns/{campaignId}/close"), new { reason = "A, B and C verified on b102; D excepted." });
        var closedBody = JsonNode.Parse(await closed.Content.ReadAsStringAsync())!;
        var closedStatus = closed.IsSuccessStatusCode ? closedBody["campaign"]!["status"]!.GetValue<string>() : $"{(int)closed.StatusCode}";
        var closure = closed.IsSuccessStatusCode ? closedBody["closure"]! : null;
        var dAfter = (await ExposureAsync(admin, InstD))["state"]!.GetValue<string>();
        Record("7 closure", "closed_with_exceptions, 3 verified, 1 excepted, D state unchanged",
            $"{closedStatus}, {closure?["verified"]} verified, {closure?["excepted"]} excepted, D {dAfter}",
            closedStatus == "closed_with_exceptions" && closure?["verified"]?.GetValue<int>() == 3 && closure["excepted"]?.GetValue<int>() == 1 && dAfter == dState);

        // 8. Rollback of a1 to b101: affected again, the closed campaign reopens on review.
        await EmitOkAsync(pipeline.Token, "deployment", "--installation", InstA, "--node", "a1", "--release", "lab-app-b101", "--run", run + "-r", "--system",
            "lab-pipeline");
        Deploy(_nodes["a1"], "lab-app-b101");
        Restart(_nodes["a1"], collector.Token);
        await ExpectStateAsync(admin, "8 rollback a1 to b101", InstA, "affected", e => NodeRelease(e, "a1") == "lab-app-b101");
        // The review runs as the worker processes the node's new evaluation; the periodic sweep is the safety net.
        await _factory.Services.GetRequiredService<CampaignReviewSweep>().SweepAsync(CancellationToken.None);
        await DrainAsync();
        var reopened = (await Json(await admin.GetAsync(U($"/api/v1/campaigns/{campaignId}"))))["campaign"]!["status"]!.GetValue<string>();
        var events = (await Json(await admin.GetAsync(U($"/api/v1/campaigns/{campaignId}/status-history"))))["items"]!.AsArray();
        var history = events.Select(e => $"{e!["previousStatus"]}->{e["status"]}").Reverse().ToList();
        var causes = events.Count == 0 ? "" : string.Join(", ", events[0]!["causes"]!.AsArray().Select(c => c!.GetValue<string>()));
        var actor = events.Count == 0 ? "nobody" : events[0]!["actorId"] is null ? "the system" : "a person";
        Record("8 campaign reopened", "reopened on review; history keeps the closure",
            $"status {reopened} by {actor} ({causes}), history {string.Join(", ", history)}",
            reopened == "reopened" && history.SequenceEqual(["open->closed_with_exceptions", "closed_with_exceptions->reopened"]));

        // 9. Reports: the campaign snapshot with its hash, and the fleet snapshot with d1 as a gap.
        var report = await Json(await admin.PostAsync(U($"/api/v1/campaigns/{campaignId}/reports"), null), HttpStatusCode.Created);
        var export = await admin.GetAsync(U($"/api/v1/campaign-reports/{report["id"]}/export?format=json"));
        var bytes = await export.Content.ReadAsByteArrayAsync();
        var hashOk = Convert.ToHexStringLower(SHA256.HashData(bytes)) == report["sha256"]!.GetValue<string>();
        await File.WriteAllBytesAsync(Path.Combine(Results, "campaign-report.json"), bytes);
        var doc = JsonNode.Parse(bytes)!;
        var rows = doc["installations"]!.AsArray().ToDictionary(i => i!["externalId"]!.GetValue<string>(), i => i!["state"]!.GetValue<string>());
        var rowText = string.Join(", ", rows.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => $"{r.Key[9..]}={r.Value}"));
        Record("9 campaign report", "hash matches; A affected, B and C fixed, D unresolved", $"hash {(hashOk ? "matches" : "differs")}; {rowText}",
            hashOk && rows[InstA] == "affected" && rows[InstB] == "fixed" && rows[InstC] == "fixed" && rows[InstD] is not ("fixed" or "not_affected"));

        var fleet = await Json(await admin.PostAsJsonAsync(U("/api/v1/fleet-reports"), new { productId = product }), HttpStatusCode.Created);
        var fleetExport = await admin.GetAsync(U($"/api/v1/fleet-reports/{fleet["id"]}/export?format=json"));
        var fleetBytes = await fleetExport.Content.ReadAsByteArrayAsync();
        await File.WriteAllBytesAsync(Path.Combine(Results, "fleet-report.json"), fleetBytes);
        var fleetDoc = JsonNode.Parse(fleetBytes)!;
        var gaps = fleetDoc["gaps"]!.AsArray().Select(g => g!["externalId"]!.GetValue<string>()).Order().ToList();
        var currentD = fleetDoc["installations"]!.AsArray().Single(i => i!["externalId"]!.GetValue<string>() == InstD)!["freshness"]!.GetValue<string>();
        Record("9 fleet report", "4 installations, d-prod a gap, never current",
            $"{fleetDoc["totals"]!["installations"]} installations, gaps {string.Join(", ", gaps.Select(g => g[9..]))}, d-prod freshness {currentD}",
            fleetDoc["totals"]!["installations"]!.GetValue<int>() == 4 && gaps.Contains(InstD) && currentD != "fresh");
    }

    // ---- organisation -------------------------------------------------------------------------------------------------

    private async Task ImportInstalledBaseAsync(HttpClient admin)
    {
        var confirmed = (DateTimeOffset.UtcNow - TimeSpan.FromHours(1)).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        var customers = "customer_external_id,customer_name,crm_ref\nlab-cust-a,Customer A,\nlab-cust-b,Customer B,\nlab-cust-c,Customer C,\nlab-cust-d,Customer D,\n";
        var installations = new StringBuilder("installation_external_id,customer_external_id,product_external_id,environment,process_owner_ref,topology_confirmed_at,topology_source\n");
        foreach (var (inst, customer, env) in new[] { (InstA, "lab-cust-a", "production"), (InstB, "lab-cust-b", "production"), (InstC, "lab-cust-c", "test"),
                     (InstD, "lab-cust-d", "production") })
        {
            installations.Append(CultureInfo.InvariantCulture, $"{inst},{customer},{Product},{env},ops-lab,{confirmed},customer-confirmation\n");
        }

        var nodes = new StringBuilder("node_external_id,installation_external_id,node_type,role,status\n");
        var port = 9121;
        foreach (var (node, inst) in new[] { ("a1", InstA), ("b1", InstB), ("b2", InstB), ("c1", InstC), ("d1", InstD) })
        {
            nodes.Append(CultureInfo.InvariantCulture, $"{node},{inst},server,app,active\n");
            _nodes[node] = new LabNode(node, inst, port++, Path.Combine(_out, "nodes", node));
        }

        using var form = new MultipartFormDataContent();
        foreach (var (name, text) in new[] { ("customers", customers), ("installations", installations.ToString()), ("nodes", nodes.ToString()) })
        {
            var part = new ByteArrayContent(Encoding.UTF8.GetBytes(text));
            part.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
            form.Add(part, name, $"{name}.csv");
        }

        var preview = await Json(await admin.PostAsync(U("/api/v1/installation-imports"), form), HttpStatusCode.Created);
        Record("0 import preview", "no errors", $"{preview["errorCount"]} errors", preview["errorCount"]!.GetValue<int>() == 0);
        await Json(await admin.PostAsync(U($"/api/v1/installation-imports/{preview["id"]}/commit"), null), HttpStatusCode.Accepted);
        await DrainAsync();

        foreach (var i in (await Json(await admin.GetAsync(U("/api/v1/installations"))))["items"]!.AsArray())
        {
            var id = i!["id"]!.GetValue<Guid>();
            _installations[i["externalId"]!.GetValue<string>()] = id;
            foreach (var n in (await Json(await admin.GetAsync(U($"/api/v1/installations/{id}/nodes"))))["items"]!.AsArray())
            {
                _nodes[n!["externalId"]!.GetValue<string>()].NodeId = n["id"]!.GetValue<Guid>();
            }
        }

        var topology = (await Json(await admin.GetAsync(U("/api/v1/installations"))))["items"]!.AsArray()
            .Select(i => i!["topology"]!["state"]!.GetValue<string>()).Distinct().ToList();
        Record("0 installed base", "4 installations, 5 nodes, topology confirmed", $"{_installations.Count} installations, " +
            $"{_nodes.Values.Count(n => n.NodeId != Guid.Empty)} nodes, topology {string.Join("/", topology)}",
            _installations.Count == 4 && _nodes.Values.All(n => n.NodeId != Guid.Empty) && topology.SequenceEqual(["confirmed"]));
    }

    private async Task<(Guid Id, string Token)> SourceAsync(HttpClient admin, string name, string type, string[] kinds, string[]? installations = null,
        string[]? nodes = null)
    {
        var id = (await Json(await admin.PostAsJsonAsync(U("/api/v1/sources"), new { name, type, allowedKinds = kinds }), HttpStatusCode.Created))["source"]!["id"]!
            .GetValue<Guid>();
        await Json(await admin.PutAsJsonAsync(U($"/api/v1/sources/{id}/scope"), new
        {
            installationIds = (installations ?? []).Select(i => _installations[i]).ToArray(),
            nodeIds = (nodes ?? []).Select(n => _nodes[n].NodeId).ToArray(),
        }));
        await Json(await admin.PostAsync(U($"/api/v1/sources/{id}/activate"), null));
        var token = (await Json(await admin.PostAsync(U($"/api/v1/sources/{id}/credentials"), null), HttpStatusCode.Created))["token"]!.GetValue<string>();
        return (id, token);
    }

    private static async Task AssessAsync(HttpClient security, string release, string outcome, Dictionary<string, Guid> releases)
    {
        using var put = new HttpRequestMessage(HttpMethod.Put, U($"/api/v1/releases/{releases[release]}/assessments/{Ghsa}"))
        {
            Content = JsonContent.Create(new { outcome, reason = $"Lab E2E assessment of {release}: {outcome}.", evidenceRefs = new[] { "LAB-E2E" } }),
        };
        put.Headers.IfMatch.Add(new EntityTagHeaderValue("\"0\""));
        var draft = await Json(await security.SendAsync(put));
        using var approve = new HttpRequestMessage(HttpMethod.Post, U($"/api/v1/assessments/{draft["id"]}/approve"));
        approve.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{draft["revision"]}\""));
        await Json(await security.SendAsync(approve));
    }

    private Task AssessAsync(HttpClient security, string release, string outcome) => AssessAsync(security, release, outcome, _releases);

    // ---- reading Aftory -----------------------------------------------------------------------------------------------

    private async Task<JsonNode> ExposureAsync(HttpClient admin, string installation) =>
        await Json(await admin.GetAsync(U($"/api/v1/installations/{_installations[installation]}/exposure?vulnerabilityId={Ghsa}")));

    private static string? NodeRelease(JsonNode exposure, string node) =>
        exposure["nodes"]!.AsArray().Single(n => n!["externalId"]!.GetValue<string>() == node)!["release"]?["externalId"]?.GetValue<string>();

    private static string? NodeEvidence(JsonNode exposure, string node) =>
        exposure["nodes"]!.AsArray().Single(n => n!["externalId"]!.GetValue<string>() == node)!["evidenceState"]?.GetValue<string>();

    private static string Gaps(JsonNode exposure, string node) =>
        string.Join(", ", exposure["gaps"]!.AsArray().Where(g => g!["nodeExternalId"]?.GetValue<string>() == node).Select(g => g!["reason"]!.GetValue<string>()));

    private static async Task<string> FindingIdsAsync(HttpClient admin, string build, Dictionary<string, Guid> releases) =>
        string.Join(", ", (await Json(await admin.GetAsync(U($"/api/v1/releases/{releases[build]}/findings"))))["items"]!.AsArray()
            .Select(f => f!["vulnerabilityId"]!.GetValue<string>()).Distinct().Order());

    private Task<string> FindingIdsAsync(HttpClient admin, string build) => FindingIdsAsync(admin, build, _releases);

    /// <summary>
    /// Waits, as the worker keeps processing, until the installation reaches the expected state (and the extra condition),
    /// then records what was really there. A node's evidence arrives on its own schedule: start-up, heartbeat, measurement.
    /// </summary>
    private async Task ExpectStateAsync(HttpClient admin, string step, string installation, string? state, Func<JsonNode, bool>? also = null,
        string? expected = null)
    {
        var until = DateTimeOffset.UtcNow + Patience;
        JsonNode exposure;
        bool ok;
        do
        {
            await DrainAsync();
            exposure = await ExposureAsync(admin, installation);
            ok = (state is null || exposure["state"]!.GetValue<string>() == state) && (also?.Invoke(exposure) ?? true);
            if (!ok)
            {
                await Task.Delay(1000);
            }
        }
        while (!ok && DateTimeOffset.UtcNow < until);

        var nodes = string.Join("; ", exposure["nodes"]!.AsArray().Select(n =>
            $"{n!["externalId"]} {n["state"]} ({n["release"]?["externalId"]?.GetValue<string>() ?? "no release"}, {n["evidenceState"]})"));
        Record(step, expected ?? $"{installation[9..]} {state}", $"{exposure["state"]} ({exposure["reason"]}); {nodes}", ok);
    }

    /// <summary>The operator measures a while after the deployment, past the clock tolerance, as the policy requires.</summary>
    private static Task PastToleranceAsync() => Task.Delay(TimeSpan.FromSeconds(ToleranceSeconds + 5));

    private async Task DrainAsync()
    {
        var runner = _factory.Services.GetRequiredService<JobRunner>();
        var outbox = _factory.Services.GetRequiredService<OutboxDispatcher>();
        while (await runner.RunDueAsync(20, CancellationToken.None) + await outbox.DispatchAsync(50, CancellationToken.None) > 0)
        {
        }
    }

    private Task<DependencyTrackSync?> SyncNowAsync(Guid tenant, Guid mapping) =>
        _factory.InTenantAsync(tenant, sp => sp.GetRequiredService<DependencyTrackService>().SyncAsync(mapping, CancellationToken.None));

    // ---- the lab: processes, deployments, tools -----------------------------------------------------------------------

    private static string Publish(string build) => Path.Combine(LabDir!, "out", build, "publish");

    /// <summary>A fresh node directory with the build's files, then the process.</summary>
    private void Start(LabNode node, string build, string? collectorToken)
    {
        if (Directory.Exists(node.Dir))
        {
            Directory.Delete(node.Dir, recursive: true);
        }

        Directory.CreateDirectory(node.Dir);
        foreach (var file in Directory.EnumerateFiles(Publish(build)))
        {
            File.Copy(file, Path.Combine(node.Dir, Path.GetFileName(file)));
        }

        Launch(node, collectorToken);
    }

    /// <summary>
    /// What a deployment tool does without a restart: each new file is put next to the running one and renamed into place,
    /// the old one moved aside (still mapped by the process), as in lab.sh measure and collector.
    /// </summary>
    private static void Deploy(LabNode node, string build)
    {
        foreach (var file in Directory.EnumerateFiles(Publish(build)))
        {
            var target = Path.Combine(node.Dir, Path.GetFileName(file));
            File.Copy(file, target + ".new", overwrite: true);
            if (File.Exists(target))
            {
                File.Move(target, target + ".old", overwrite: true);
            }

            File.Move(target + ".new", target);
        }
    }

    private void Restart(LabNode node, string? collectorToken)
    {
        Stop(node);
        Launch(node, collectorToken);
    }

    private void Launch(LabNode node, string? collectorToken)
    {
        var start = new ProcessStartInfo("dotnet", ["LabApp.dll"])
        {
            WorkingDirectory = node.Dir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.Environment["ASPNETCORE_URLS"] = $"http://127.0.0.1:{node.Port}";
        start.Environment["Logging__LogLevel__Default"] = "Warning";
        start.Environment["LAB_INSTALLATION_ID"] = node.Installation;
        start.Environment["LAB_NODE_ID"] = node.Id;
        if (collectorToken is not null)
        {
            start.Environment["DOTNET_STARTUP_HOOKS"] = Path.Combine(_out, "hook", "Aftory.Lab.CollectorHook.dll");
            start.Environment["AFTORY_LAB_COLLECTOR_URL"] = _base.ToString();
            start.Environment["AFTORY_COLLECTOR_TOKEN"] = collectorToken;
            start.Environment["AFTORY_LAB_HEARTBEAT_SECONDS"] = "10";
        }

        var process = Process.Start(start)!;
        process.OutputDataReceived += (_, _) => { };
        process.ErrorDataReceived += (_, _) => { };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        node.Process = process;
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        var until = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < until)
        {
            try
            {
                // The first request loads Newtonsoft.Json into the process, as real traffic would.
                if (http.GetAsync(new Uri($"http://127.0.0.1:{node.Port}/")).GetAwaiter().GetResult().IsSuccessStatusCode)
                {
                    return;
                }
            }
            catch (HttpRequestException)
            {
            }
            catch (TaskCanceledException)
            {
            }

            Thread.Sleep(300);
        }

        throw new InvalidOperationException($"Lab node {node.Id} did not start on port {node.Port}.");
    }

    private static void Stop(LabNode node)
    {
        if (node.Process is { } p)
        {
            if (!p.HasExited)
            {
                p.Kill(entireProcessTree: true);
                p.WaitForExit(10_000);
            }

            p.Dispose();
            node.Process = null;
        }
    }

    /// <summary>The operator measures the running process once with aftory-measure and sends the event with aftory-emit.</summary>
    private async Task MeasureAsync(LabNode node, string token)
    {
        var file = Path.Combine(_out, "work", $"measure-{node.Id}-{DateTimeOffset.UtcNow:HHmmssfff}.json");
        var measured = await ToolAsync(Path.Combine(_out, "tools", "measure", "aftory-measure.dll"), null,
            "--installation", node.Installation, "--node", node.Id, "--pid", node.Process!.Id.ToString(CultureInfo.InvariantCulture), "--out", file);
        Assert.True(measured.Exit == 0, measured.Error);
        await EmitOkAsync(token, "event", "--file", file);
    }

    private async Task EmitOkAsync(string token, params string[] args)
    {
        var result = await EmitAsync(token, args);
        Assert.True(result.Exit == 0, $"aftory-emit {args[0]}: {result.Error}");
    }

    private Task<(int Exit, string Output, string Error)> EmitAsync(string token, params string[] args) =>
        ToolAsync(Path.Combine(_out, "tools", "emit", "aftory-emit.dll"), token, args);

    /// <summary>Runs a built tool as its own process; the source credential only in the environment, as in a pipeline.</summary>
    private async Task<(int Exit, string Output, string Error)> ToolAsync(string dll, string? token, params string[] args)
    {
        Directory.CreateDirectory(Path.Combine(_out, "work"));
        var start = new ProcessStartInfo("dotnet", [dll, .. args]) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.Environment["AFTORY_URL"] = _base.ToString().TrimEnd('/');
        if (token is not null)
        {
            start.Environment["AFTORY_TOKEN"] = token;
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await output, await error);
    }

    // ---- HTTP ---------------------------------------------------------------------------------------------------------

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static async Task<JsonNode> Json(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri}: {(int)response.StatusCode} {body}");
        return JsonNode.Parse(body)!;
    }

    /// <summary>
    /// A browser-like session over plain HTTP on the loopback interface. The session cookie is Secure, so a cookie container
    /// would not send it back over http; this jar does, which is all a browser behind the bundled TLS proxy would do.
    /// </summary>
    private async Task<HttpClient> SessionAsync(Guid userId)
    {
        var client = new HttpClient(new CookieJar { InnerHandler = new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false } }) { BaseAddress = _base };
        (await client.GetAsync(U($"{PostgresApiFactory.TestSignInPath}?userId={userId}"))).EnsureSuccessStatusCode();
        var csrf = await Json(await client.GetAsync(U("/api/v1/auth/csrf")));
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf["token"]!.GetValue<string>());
        return client;
    }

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

    // ---- results ------------------------------------------------------------------------------------------------------

    /// <summary>One directory per Dependency-Track mode, so a run with the live server does not replace the recorded one.</summary>
    private static string Results => Directory.CreateDirectory(Path.Combine(LabDir!, "fixtures", "e2e",
        FakeDependencyTrack.LiveBaseUrl is null ? "recorded-dtrack" : "live-dtrack")).FullName;

    private void Record(string step, string expected, string actual, bool ok) => _results.Add(new Result(step, expected, actual, ok));

    private static string FirstLine(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "";

    private async Task WriteResultsAsync()
    {
        var md = new StringBuilder();
        md.AppendLine("# Lab E2E: wynik przebiegu (PSCP-044)");
        md.AppendLine();
        var dtrack = FakeDependencyTrack.LiveBaseUrl is null ? "nagrane odpowiedzi lab/fixtures/dtrack (serwer 4.14.1)" : "żywy serwer z lab/dtrack.sh";
        md.AppendLine(CultureInfo.InvariantCulture, $"Przebieg {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm} UTC, .NET {Environment.Version}, {Environment.OSVersion.Platform}.");
        md.AppendLine(CultureInfo.InvariantCulture, $"Dependency-Track: {dtrack}. Oczekiwania zapisane przed przebiegiem: [EXPECTED.md](../../../EXPECTED.md).");
        md.AppendLine();
        md.AppendLine(CultureInfo.InvariantCulture, $"Zgodne z oczekiwaniem: {_results.Count(r => r.Ok)} z {_results.Count}.");
        md.AppendLine();
        md.AppendLine("| Krok | Oczekiwane | Rzeczywiste | Zgodne |");
        md.AppendLine("|---|---|---|---|");
        foreach (var r in _results)
        {
            md.AppendLine(CultureInfo.InvariantCulture, $"| {Cell(r.Step)} | {Cell(r.Expected)} | {Cell(r.Actual)} | {(r.Ok ? "tak" : "**nie**")} |");
        }

        await File.WriteAllTextAsync(Path.Combine(Results, "results.md"), md.ToString());
    }

    private static string Cell(string text) => text.Replace("|", "\\|", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
}
