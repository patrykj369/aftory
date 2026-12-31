// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.CustomerAccess;
using Aftory.Infrastructure.Platform;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// T-SEC-01 over every path (PSCP-050): organisation B holds one of every kind of record the API can name, and an
/// administrator of organisation A calls every route with B's identifiers. No call may succeed, none may show anything of
/// B, and afterwards not a single row of B in any table has changed. The routes come from the running application
/// (<see cref="RouteSecurityTests.Routes"/>), so a new route without an identifier mapping fails here until it is covered.
/// </summary>
public class CrossTenantSweepTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string Ghsa = "GHSA-5crp-9r3c-p9vr";
    private const string ProductB = "iso-tenant-b-app";
    private const string Marker = "Isolation-B";

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static string Fixture(string dir, string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", dir, name));

    private static async Task<JsonNode> Json(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri}: {(int)response.StatusCode} {body}");
        return JsonNode.Parse(body)!;
    }

    /// <summary>The record's id, at the top or inside the one wrapping object the API answered with.</summary>
    private static string Id(JsonNode node, string? wrapper = null)
    {
        var holder = wrapper is null ? node : node[wrapper];
        if (holder?["id"] is { } id)
        {
            return id.GetValue<Guid>().ToString();
        }

        // One wrapping object, e.g. { "import": { "id": ... }, "job": ... }: the first object with an id.
        return holder!.AsObject().Select(p => p.Value?["id"]).First(v => v is not null)!.GetValue<Guid>().ToString();
    }

    private async Task DrainAsync()
    {
        var runner = factory.Services.GetRequiredService<JobRunner>();
        var outbox = factory.Services.GetRequiredService<OutboxDispatcher>();
        while (await runner.RunDueAsync(20, CancellationToken.None) + await outbox.DispatchAsync(50, CancellationToken.None) > 0)
        {
        }
    }

    private static HttpRequestMessage WithRevision(HttpMethod method, string path, object body, string revision = "0")
    {
        var request = new HttpRequestMessage(method, U(path)) { Content = JsonContent.Create(body) };
        request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{revision}\""));
        return request;
    }

    private static string In(TimeSpan delta) => (DateTimeOffset.UtcNow + delta).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

    /// <summary>
    /// Organisation B with one record of every kind a route can name. Keys are "segment:parameter", the path segment
    /// just before the parameter, because the same parameter name means different records on different routes.
    /// </summary>
    private async Task<(Guid Tenant, Dictionary<string, string> Ids)> SeedAsync()
    {
        var ids = new Dictionary<string, string>();
        var adminUser = await factory.UserAsync("admin-b");
        var tenant = await factory.TenantAsync(adminUser);
        var smUser = await factory.UserAsync("security-b");
        await factory.AddMemberAsync(tenant, smUser, Role.SecurityManager);
        ids["members:userId"] = smUser.ToString();
        var admin = await factory.SessionAsync(adminUser);
        // PSCP-159: an invitation for a named person, still open.
        ids["invitations:invitationId"] = Id(await Json(await admin.PostAsJsonAsync(U("/api/v1/tenant/invitations"),
            new { firstName = Marker, lastName = "Invited", email = $"{Guid.NewGuid():N}@mail.test", roles = new[] { "viewer" } }), HttpStatusCode.Created));
        var sm = await factory.SessionAsync(smUser);
        ids["secret:csrf-token"] = admin.DefaultRequestHeaders.GetValues("X-CSRF-TOKEN").Single();

        var product = Id(await Json(await admin.PostAsJsonAsync(U("/api/v1/products"), new { externalId = ProductB, name = $"{Marker} product" }),
            HttpStatusCode.Created));
        ids["products:productId"] = product;
        var releases = new Dictionary<string, string>();
        foreach (var build in new[] { "lab-app-b101", "lab-app-b102" })
        {
            releases[build] = Id(await Json(await admin.PostAsync(U($"/api/v1/products/{product}/releases"),
                new StringContent(Fixture("releases", $"{build}.json"), Encoding.UTF8, "application/json")), HttpStatusCode.Created));
        }

        ids["releases:releaseId"] = releases["lab-app-b101"];
        await Json(await admin.PostAsync(U($"/api/v1/releases/{releases["lab-app-b101"]}/sbom-imports"),
            new StringContent(Fixture("sbom", "lab-app-b101.cdx.json"), Encoding.UTF8, "application/vnd.cyclonedx+json")), HttpStatusCode.Accepted);
        var findings = await Json(await admin.PostAsync(U($"/api/v1/releases/{releases["lab-app-b101"]}/finding-imports"),
            new StringContent(Fixture("findings", "findings-import-b101.json"), Encoding.UTF8, "application/json")), HttpStatusCode.Accepted);
        ids["finding-imports:importId"] = Id(findings);
        await DrainAsync();
        ids["sbom-revisions:revisionId"] = Id((await Json(await admin.GetAsync(U($"/api/v1/releases/{releases["lab-app-b101"]}/sbom-revisions"))))["items"]![0]!);
        // PSCP-090: an advisory from a mirror matches the b101 SBOM; the match and its revision are this tenant's.
        var mirror = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"aftory-mirror-{Guid.NewGuid():N}")).FullName;
        File.Copy(Path.Combine(AppContext.BaseDirectory, "fixtures", "osv", "GHSA-5crp-9r3c-p9vr.json"), Path.Combine(mirror, "GHSA-5crp-9r3c-p9vr.json"));
        await new Aftory.Infrastructure.Advisories.AdvisorySync(factory.Services.GetRequiredService<IServiceScopeFactory>(),
                new Aftory.Infrastructure.Advisories.AdvisoryOptions { MirrorPath = mirror }, new Aftory.Infrastructure.Advisories.AdvisoryTransport(),
                factory.Services.GetRequiredService<Aftory.Domain.Time.IClock>(), Microsoft.Extensions.Logging.Abstractions.NullLogger<Aftory.Infrastructure.Advisories.AdvisorySync>.Instance)
            .RunSourceAsync("mirror", CancellationToken.None);
        await factory.Services.GetRequiredService<Aftory.Infrastructure.Advisories.AdvisoryCorrelationScheduler>().EnqueueDueAsync(CancellationToken.None);
        await DrainAsync();
        ids["advisory-matches:matchId"] = Id((await Json(await admin.GetAsync(U($"/api/v1/advisory-matches?releaseId={releases["lab-app-b101"]}"))))["items"]![0]!);
        ids["revisions:revision"] = "1";
        // PSCP-091: the match raised a security alert; a rule routes it.
        ids["security-alerts:alertId"] = Id((await Json(await admin.GetAsync(U("/api/v1/security-alerts"))))["items"]![0]!);
        ids["alert-rules:ruleId"] = Id(await Json(await admin.PostAsJsonAsync(U("/api/v1/alert-rules"),
            new { name = $"{Marker} on call", roles = new[] { "administrator" }, channels = new[] { "in_app" } }), HttpStatusCode.Created));
        // PSCP-146: a team, and who stands in for its person on call.
        var me = (string)(await Json(await admin.GetAsync(U("/api/v1/me"))))["user"]!["id"]!;
        ids["teams:teamId"] = Id(await Json(await admin.PostAsJsonAsync(U("/api/v1/teams"), new { name = $"{Marker} team", memberIds = new[] { me } }), HttpStatusCode.Created));
        ids["substitutes:substituteId"] = (string)(await Json(await admin.PostAsJsonAsync(U($"/api/v1/teams/{ids["teams:teamId"]}/substitutes"),
            new { userId = me, from = DateTimeOffset.UtcNow, to = DateTimeOffset.UtcNow.AddDays(1) })))["substitutes"]![0]!["id"]!;
        // PSCP-150: a flow that notifies.
        ids["alert-flows:flowId"] = Id(await Json(await admin.PostAsJsonAsync(U("/api/v1/alert-flows"), new
        {
            name = $"{Marker} flow",
            triggers = new[] { "raised" },
            actions = new[] { new { kind = "notify", roles = new[] { "administrator" } } },
        }), HttpStatusCode.Created));
        var kev = new ByteArrayContent(Encoding.UTF8.GetBytes(
            """{"catalogVersion":"b","vulnerabilities":[{"cveID":"CVE-2024-21907","dateAdded":"2024-01-03"}]}"""));
        kev.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        ids["imports:importId"] = Id((await Json(await admin.PostAsync(U("/api/v1/exploit-data/kev"), kev), HttpStatusCode.Created))["import"]!);
        var vex = new StringContent(
            """{"@context":"https://openvex.dev/ns/v0.2.0","statements":[{"vulnerability":{"name":"CVE-2024-21907"},"status":"under_investigation"}]}""",
            Encoding.UTF8, "application/json");
        ids["vex-imports:importId"] = Id(await Json(await admin.PostAsync(U($"/api/v1/releases/{releases["lab-app-b101"]}/vex"), vex), HttpStatusCode.Created));

        var (key, _) = FakeDependencyTrack.Instance.NewKey();
        await Json(await admin.PutAsJsonAsync(U("/api/v1/integrations/dependency-track"), new { baseUrl = FakeDependencyTrack.BaseUrl + "/", apiKey = key }));
        ids["secret:dependency-track-key"] = key;
        var mapping = Id(await Json(await admin.PostAsJsonAsync(U("/api/v1/integrations/dependency-track/mappings"),
            new { projectUuid = Guid.Parse("4da5b5be-658f-4ffd-92b9-953afa36e549"), releaseId = releases["lab-app-b101"] }), HttpStatusCode.Created));
        ids["dependency-track-mappings:mappingId"] = mapping;
        await Json(await admin.PostAsync(U($"/api/v1/dependency-track-mappings/{mapping}/approve"), null));
        await DrainAsync();

        foreach (var (build, outcome) in new[] { ("lab-app-b101", "affected"), ("lab-app-b102", "fixed") })
        {
            using var put = WithRevision(HttpMethod.Put, $"/api/v1/releases/{releases[build]}/assessments/{Ghsa}",
                new { outcome, reason = $"{Marker} assessment {outcome}.", evidenceRefs = new[] { "ISO-B" } });
            var draft = await Json(await sm.SendAsync(put));
            ids.TryAdd("assessments:assessmentId", Id(draft));
            using var approve = new HttpRequestMessage(HttpMethod.Post, U($"/api/v1/assessments/{Id(draft)}/approve"));
            approve.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{draft["revision"]}\""));
            await Json(await sm.SendAsync(approve));
        }

        // PSCP-176: a known issue with an approved decision and a link.
        var issue = Id(await Json(await admin.PostAsJsonAsync(U("/api/v1/known-issues"), new
        {
            productId = product,
            externalId = "ISO-B-1",
            content = new { category = "functional", severity = "high", title = $"{Marker} issue", symptoms = $"{Marker} symptoms of the issue" },
        }), HttpStatusCode.Created));
        ids["known-issues:issueId"] = issue;
        await Json(await admin.PutAsJsonAsync(U($"/api/v1/known-issues/{issue}/assessments"), new
        {
            approve = true,
            issueRevision = 1,
            items = new[] { new { releaseId = releases["lab-app-b101"], revision = 0, outcome = "affected", reason = $"{Marker} decision" } },
        }));
        ids["references:referenceId"] = Id(await Json(await admin.PostAsJsonAsync(U($"/api/v1/known-issues/{issue}/references"),
            new { system = "other", key = "ISO-B", url = "https://tickets.example.com/ISO-B" }), HttpStatusCode.Created));

        var customer = Id(await Json(await admin.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "iso-b-cust", name = $"{Marker} customer" }),
            HttpStatusCode.Created));
        ids["customers:customerId"] = customer;
        using (var form = new MultipartFormDataContent())
        {
            var csv = new ByteArrayContent(Encoding.UTF8.GetBytes(
                "installation_external_id,customer_external_id,product_external_id,environment,process_owner_ref,topology_confirmed_at,topology_source\n" +
                $"iso-b-imported,iso-b-cust,{ProductB},production,ops,,\n"));
            csv.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
            form.Add(csv, "installations", "installations.csv");
            var preview = await Json(await admin.PostAsync(U("/api/v1/installation-imports"), form), HttpStatusCode.Created);
            ids["installation-imports:importId"] = Id(preview);
            var committed = await Json(await admin.PostAsync(U($"/api/v1/installation-imports/{Id(preview)}/commit"), null), HttpStatusCode.Accepted);
            ids["jobs:jobId"] = Id(committed, "job");
            await DrainAsync();
        }

        var installation = Id(await Json(await admin.PostAsJsonAsync(U("/api/v1/installations"),
            new { externalId = "iso-b-prod", customerId = customer, productId = product, environment = "production" }), HttpStatusCode.Created));
        ids["installations:installationId"] = installation;
        var node = Id(await Json(await admin.PostAsJsonAsync(U($"/api/v1/installations/{installation}/nodes"), new { externalId = "iso-b-1", nodeType = "server" }),
            HttpStatusCode.Created));
        ids["nodes:nodeId"] = node;
        await Json(await admin.PostAsJsonAsync(U($"/api/v1/installations/{installation}/topology-observations"),
            new { nodeExternalIds = new[] { "iso-b-1" }, confirmedAt = In(-TimeSpan.FromHours(1)), source = "customer-confirmation" }), HttpStatusCode.Created);

        var source = Id(await Json(await admin.PostAsJsonAsync(U("/api/v1/sources"),
            new { name = $"{Marker} collector", type = "collector", allowedKinds = new[] { "runtime", "offline-runtime" } }), HttpStatusCode.Created), "source");
        ids["sources:sourceId"] = source;
        using (var offlineKey = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256))
        {
            ids["offline-keys:keyId"] = Id(await Json(await admin.PostAsJsonAsync(U($"/api/v1/sources/{source}/offline-keys"),
                new { name = $"{Marker} offline key", publicKey = offlineKey.ExportSubjectPublicKeyInfoPem() }), HttpStatusCode.Created));
        }

        await Json(await admin.PutAsJsonAsync(U($"/api/v1/sources/{source}/scope"), new { installationIds = new[] { installation }, nodeIds = Array.Empty<Guid>() }));
        await Json(await admin.PostAsync(U($"/api/v1/sources/{source}/activate"), null));
        var issued = await Json(await admin.PostAsync(U($"/api/v1/sources/{source}/credentials"), null), HttpStatusCode.Created);
        ids["credentials:credentialId"] = Id(issued, "credential");
        var mapped = await Json(await admin.PostAsJsonAsync(U($"/api/v1/sources/{source}/node-identities"), new { externalRef = "host-iso-b", nodeId = node }),
            HttpStatusCode.Created);
        ids["node-identities:mappingId"] = Id(mapped["nodeIdentities"]![0]!);
        var evt = JsonNode.Parse(Fixture("events", "ingest-collector-sdk.json"))!;
        evt["installationExternalId"] = "iso-b-prod";
        evt["nodeExternalId"] = "iso-b-1";
        evt["eventId"] = "iso-b-event-1";
        var bearer = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        ids["secret:source-token"] = issued["token"]!.GetValue<string>();
        bearer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ids["secret:source-token"]);
        var receipt = await Json(await bearer.PostAsync(U("/api/v1/ingest/events"), new StringContent(evt.ToJsonString(), Encoding.UTF8, "application/json")),
            HttpStatusCode.Accepted);
        ids["evidence:evidenceId"] = receipt["evidenceId"]!.GetValue<Guid>().ToString();
        ids["observations:observationId"] = ids["evidence:evidenceId"];
        await DrainAsync();

        ids["actions:actionId"] = Id(await Json(await admin.PostAsJsonAsync(U("/api/v1/actions"),
            new { name = $"{Marker} report", type = "customer_report", ownerRef = "account-team", expectedMinutes = 60, productId = product }), HttpStatusCode.Created));
        ids["planning-constraints:constraintId"] = Id(await Json(await admin.PostAsJsonAsync(U("/api/v1/planning-constraints"),
            new { kind = "no_customer_contact", customerId = customer, reason = $"{Marker}: contact only through the service desk." }), HttpStatusCode.Created));

        var campaign = Id(await Json(await admin.PostAsJsonAsync(U("/api/v1/campaigns"), new { productId = product, vulnerabilityId = Ghsa, ownerRef = "security-lead" }),
            HttpStatusCode.Created), "campaign");
        ids["campaigns:campaignId"] = campaign;
        ids["campaign-tasks:taskId"] = Id(await Json(await admin.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/tasks"),
            new { type = "contact", title = $"{Marker} call", installationId = installation }), HttpStatusCode.Created));
        ids["campaign-exceptions:exceptionId"] = Id(await Json(await sm.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/exceptions"),
            new { installationId = installation, reason = $"{Marker}: accepted until the next window.", expiresAt = In(TimeSpan.FromDays(30)) }), HttpStatusCode.Created));
        var neighbour = (await Json(await admin.GetAsync(U($"/api/v1/installations?customerId={customer}"))))["items"]!.AsArray().Select(i => Id(i!)).First(i => i != installation);
        ids["links:linkId"] = (await Json(await admin.PostAsJsonAsync(U($"/api/v1/installations/{installation}/links"), new { usesInstallationId = neighbour })))["uses"]![0]!["id"]!.GetValue<Guid>().ToString();
        ids["upgrade-plans:upgradePlanId"] = Id((await Json(await admin.PostAsJsonAsync(U($"/api/v1/customers/{customer}/upgrade-plans"),
            new { targetReleaseId = releases["lab-app-b102"] }), HttpStatusCode.Created))["summary"]!);
        using (var channels = new HttpRequestMessage(HttpMethod.Put, U($"/api/v1/products/{product}/lifecycle-policy")))
        {
            channels.Content = JsonContent.Create(new
            {
                channels = releases.Values.Select((r, n) => new { name = $"line-{n}", isDefault = n == 0, releases = new[] { new { releaseId = r } }, allowedReleaseIds = Array.Empty<Guid>() }),
                exceptions = Array.Empty<object>(),
            });
            channels.Headers.IfMatch.Add(new EntityTagHeaderValue("\"0\""));
            await Json(await admin.SendAsync(channels));
        }

        var compared = await Json(await admin.PostAsJsonAsync(U("/api/v1/patch-strategies"), new { productId = product, vulnerabilityId = Ghsa, title = $"{Marker} comparison" }), HttpStatusCode.Created);
        ids["patch-strategies:comparisonId"] = Id(compared["summary"]!);
        ids["patch-decisions:decisionId"] = Id(await Json(await sm.PostAsJsonAsync(U($"/api/v1/patch-strategies/{Id(compared["summary"]!)}/approve"),
            new { strategyKey = compared["document"]!["strategies"]![0]!["key"], reason = $"{Marker} decision", inputSha256 = compared["summary"]!["inputSha256"] })), "decision");
        await Json(await admin.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/communications"),
            new { installationId = installation, channel = "email", occurredAt = In(-TimeSpan.FromHours(1)), outcome = $"{Marker} informed" }), HttpStatusCode.Created);
        ids["customer-contacts:contactId"] = Id(await Json(await admin.PostAsJsonAsync(U($"/api/v1/customers/{customer}/security-contacts"),
            new { name = $"{Marker} desk", email = "desk@iso-b.test", verified = true, verificationNote = $"{Marker} confirmed" }), HttpStatusCode.Created));
        ids["customer-notices:noticeId"] = Id(await Json(await admin.PostAsJsonAsync(U("/api/v1/customer-notices"), new { productId = product, vulnerabilityId = Ghsa }),
            HttpStatusCode.Created), "notice");
        ids["plans:planId"] = Id(await Json(await admin.PostAsJsonAsync(U($"/api/v1/campaigns/{campaign}/plans"), new { }), HttpStatusCode.Accepted), "plan");
        await DrainAsync();
        var report = Id(await Json(await admin.PostAsync(U($"/api/v1/campaigns/{campaign}/reports"), null), HttpStatusCode.Created));
        ids["campaign-reports:reportId"] = report;
        var document = await Json(await admin.GetAsync(U($"/api/v1/campaign-reports/{report}/export?format=json")));
        ids["evaluations:evaluationId"] = document["installations"]![0]!["evaluationId"]!.GetValue<Guid>().ToString();
        ids["evidence-packs:packId"] = Id(await Json(await admin.PostAsync(U($"/api/v1/customers/{customer}/evidence-packs"), null), HttpStatusCode.Created));
        ids["cra-cases:caseId"] = Id(await Json(await admin.PostAsJsonAsync(U("/api/v1/cra-cases"),
            new { vulnerabilityId = Ghsa, productId = product, awareAt = In(-TimeSpan.FromHours(1)), awarenessSource = "researcher", awarenessNote = $"{Marker} report" }),
            HttpStatusCode.Created));

        ids["vulnerability-reports:reportId"] = Id(await Json(await admin.PostAsJsonAsync(U("/api/v1/vulnerability-reports"),
            new { channel = "email", receivedAt = In(-TimeSpan.FromHours(1)), title = $"{Marker} report", description = $"{Marker} text", reporterContact = "b@example.test" }),
            HttpStatusCode.Created));

        var noticeDetail = await Json(await admin.GetAsync(U($"/api/v1/customer-notices/{ids["customer-notices:noticeId"]}")));
        await Json(await admin.PostAsJsonAsync(U($"/api/v1/customer-notices/{ids["customer-notices:noticeId"]}/submit"), new { revision = 1 }));
        await Json(await admin.PostAsJsonAsync(U($"/api/v1/customer-notices/{ids["customer-notices:noticeId"]}/approve"),
            new { revision = 1, sha256 = noticeDetail["current"]!["sha256"]!.GetValue<string>() }));
        var signing = new Aftory.UnitTests.TestPgp();
        await Json(await admin.PutAsJsonAsync(U("/api/v1/public-advisory-settings"), new
        {
            revision = 0,
            publisherName = $"{Marker} publisher",
            publisherNamespace = "https://iso-b.test/",
            baseUrl = "https://iso-b.test/advisories/",
            idPrefix = "ISO-B",
            signingKey = signing.PublicKey,
        }));
        ids["public-advisories:publicAdvisoryId"] = Id(await Json(await admin.PostAsJsonAsync(U("/api/v1/public-advisories"),
            new { noticeId = ids["customer-notices:noticeId"], language = "en" }), HttpStatusCode.Created), "advisory");
        // One published version and a prepared one, so that every file route has something it must not show.
        var advisory = $"/api/v1/public-advisories/{ids["public-advisories:publicAdvisoryId"]}";
        var prepared = await Json(await admin.PostAsJsonAsync(U($"{advisory}/prepare"), new { revision = 1 }));
        await Json(await admin.PostAsJsonAsync(U($"{advisory}/publish"), new
        {
            revision = 2,
            sha256 = prepared["prepared"]!["sha256"]!.GetValue<string>(),
            signature = signing.Sign(await admin.GetByteArrayAsync(U($"{advisory}/prepared/json"))),
        }));
        await Json(await admin.PostAsJsonAsync(U($"{advisory}/prepare"), new { revision = 3, summary = "Second" }));
        ids["prepared:kind"] = "json";
        ids["versions:number"] = "1";
        ids["{number:int}:kind"] = "json";

        var technical = new MultipartFormDataContent { { new StringContent("file"), "form" }, { new StringContent("risk_assessment"), "kind" }, { new StringContent("product"), "scope" },
            { new StringContent("Sweep risk assessment"), "title" }, { new ByteArrayContent("# Risks"u8.ToArray()), "file", "risks.md" } };
        ids["technical-documents:technicalDocumentId"] = (await Json(await admin.PostAsync(U($"/api/v1/releases/{releases["lab-app-b101"]}/technical-documents"), technical),
            HttpStatusCode.Created))["documents"]![0]!["current"]!["id"]!.GetValue<string>();
        ids["technical-files:technicalFileId"] = Id(await Json(await admin.PostAsJsonAsync(U($"/api/v1/releases/{releases["lab-app-b101"]}/technical-files"), new { language = "en" }),
            HttpStatusCode.Created));

        // The public form's address is itself the way in, so there is no "other organisation's" one to refuse; here forms are off
        // (VulnerabilityReportTests has them on).
        ids["vulnerability-form:formKey"] = new string('b', 32);

        var (jiraToken, _) = FakeJira.Instance.NewSite(cloud: false);
        ids["secret:jira-token"] = jiraToken;
        await Json(await admin.PutAsJsonAsync(U("/api/v1/integrations/jira"),
            new { baseUrl = FakeJira.BaseUrl, deployment = "data_center", token = jiraToken, projectKey = "SEC" }));
        ids["jira-links:linkId"] = Id(await Json(await admin.PostAsync(U($"/api/v1/campaign-tasks/{ids["campaign-tasks:taskId"]}/jira-issue"), null)));

        var hookPath = FakeWebhookReceiver.NewPath();
        var hook = await Json(await admin.PostAsJsonAsync(U("/api/v1/webhooks"),
            new { name = $"{Marker} hook", url = $"https://{FakeWebhookReceiver.Host}{hookPath}", topics = new[] { "reports" } }), HttpStatusCode.Created);
        ids["webhooks:webhookId"] = Id(hook, "webhook");
        ids["secret:webhook-secret"] = hook["secret"]!.GetValue<string>();
        ids["secret:webhook-url-path"] = hookPath;
        ids["deliveries:deliveryId"] = Id(await Json(await admin.PostAsync(U($"/api/v1/webhooks/{ids["webhooks:webhookId"]}/test"), null), HttpStatusCode.Accepted));
        await DrainAsync();

        var apiToken = await Json(await admin.PostAsJsonAsync(U("/api/v1/api-tokens"), new { name = $"{Marker} script" }), HttpStatusCode.Created);
        ids["api-tokens:tokenId"] = Id(apiToken, "apiToken");
        ids["secret:api-token"] = apiToken["token"]!.GetValue<string>();
        using (var reader = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") }))
        {
            reader.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ids["secret:api-token"]);
            await Json(await reader.GetAsync(U("/api/v1/products")));
        }

        // PSCP-103: a link to B's customer whose snapshot went out, and a file, so that both keys had every chance to reach a log line or a row.
        var customerLink = await Json(await admin.PostAsJsonAsync(U($"/api/v1/customers/{customer}/access-links"),
            new { label = $"{Marker} link", includeSbom = true, includeVex = true }), HttpStatusCode.Created);
        ids["customer-access-links:linkId"] = Id(customerLink, "link");
        ids["secret:customer-link"] = customerLink["address"]!.GetValue<string>().Split('.')[^1];
        Assert.True(await factory.Services.GetRequiredService<CustomerPortalSync>().RunDueAsync(CancellationToken.None) > 0);
        ids["secret:customer-file"] = (await Json(await admin.PostAsJsonAsync(U($"/api/v1/customers/{customer}/customer-view/export"),
            new { includeSbom = true, includeVex = true })))["code"]!.GetValue<string>();

        // PSCP-169: a list from B's customer and the reply to it.
        using (var list = new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes($"cve,package\nCVE-2026-20001,{Marker} library\n")))
        {
            list.Headers.ContentType = new("application/octet-stream");
            ids["customer-scans:scanId"] = Id(await Json(await admin.PostAsync(U($"/api/v1/customer-scans?customerId={customer}&title={Marker}"), list), HttpStatusCode.Created));
        }

        ids["customer-scan-replies:replyId"] = Id(await Json(await admin.PostAsync(U($"/api/v1/customer-scans/{ids["customer-scans:scanId"]}/replies"), null)));

        ids["fleet-report-schedules:scheduleId"] = Id(await Json(await admin.PostAsJsonAsync(U("/api/v1/fleet-report-schedules"),
            new { name = $"{Marker} weekly", productId = product, cadence = "weekly", timeOfDay = "07:00", dayOfWeek = 1, timeZone = "Europe/Warsaw" }),
            HttpStatusCode.Created));
        ids["fleet-reports:reportId"] = Id(await Json(await admin.PostAsJsonAsync(U("/api/v1/fleet-reports"), new { productId = product }), HttpStatusCode.Created));
        var invitation = await Json(await admin.PostAsJsonAsync(U("/api/v1/tenant/invitations"), IdentityFixture.Invitation("viewer")), HttpStatusCode.Created);
        ids["secret:invitation-token"] = invitation["token"]!.GetValue<string>();
        await Json(await (await factory.SessionAsync(await factory.UserAsync("viewer-b"))).PostAsJsonAsync(U("/api/v1/invitations/accept"),
            new { token = ids["secret:invitation-token"] }));

        // PSCP-097: the record a question is about comes in the query; B's campaign must look as if it did not exist.
        ids["data-questions:question"] = $"campaign_blockers?campaignId={campaign}";
        // PSCP-098: the same for a summary's report; the stage of CRA material is a fixed word.
        ids["report-briefs:subject"] = $"fleet_report?reportId={ids["fleet-reports:reportId"]}";
        ids["report-material:stage"] = "early_warning";
        ids["integration-product:productExternalId"] = ProductB;
        ids["integration-release:releaseExternalId"] = "lab-app-b101";
        // AI is off in this test host (docs/71): B's administrator's task is written as the worker would have kept it.
        var aiTask = Guid.NewGuid();
        await factory.ExecuteAsOwnerAsync($$"""
            INSERT INTO aftory.ai_tasks (id, tenant_id, requested_by, feature, feature_version, refs, settings_revision, provider, language, state, attempts,
                max_attempts, run_after, result, created_at, finished_at, expires_at)
            VALUES ('{{aiTask}}', '{{tenant}}', '{{adminUser}}', 'connection_test', 1, '{}', 1, 'fake', 'en', 'completed', 1, 3, now(), '{"text":"{{Marker}}"}',
                now(), now(), now() + interval '30 days')
            """);
        ids["tasks:taskId"] = aiTask.ToString();
        // B's own outside AI adapter (PSCP-095), written as the API would have stored it (the key only encrypted).
        var aiProfile = Guid.NewGuid();
        await factory.ExecuteAsOwnerAsync($"""
            INSERT INTO aftory.ai_profiles (id, tenant_id, name, type, base_url, model, key_protected, key_updated_at, revision, created_at, created_by,
                updated_at, updated_by)
            VALUES ('{aiProfile}', '{tenant}', 'iso-b', 'openai', 'https://llm.iso-b.test/v1', 'iso-b-model', 'not-a-key', now(), 1, now(), '{adminUser}',
                now(), '{adminUser}')
            """);
        ids["profiles:profileId"] = aiProfile.ToString();
        // PSCP-121: two of B's records a person confirmed as one vulnerability.
        ids["vulnerability-identities:identityId"] = Guid.NewGuid().ToString();
        await factory.ExecuteAsOwnerAsync($"""
            INSERT INTO aftory.vulnerabilities (id, tenant_id, identifier, namespace, first_seen_at)
            SELECT gen_random_uuid(), '{tenant}', x, 'OTHER', now() FROM unnest(ARRAY['ISOB-1', 'ISOB-2']) AS x;
            INSERT INTO aftory.vulnerability_identities (id, tenant_id, vulnerability_id, primary_id, reason, confirmed_at)
            SELECT '{ids["vulnerability-identities:identityId"]}', '{tenant}', a.id, b.id, '{Marker} same', now()
              FROM aftory.vulnerabilities a JOIN aftory.vulnerabilities b ON b.tenant_id = a.tenant_id AND b.identifier = 'ISOB-1'
             WHERE a.tenant_id = '{tenant}' AND a.identifier = 'ISOB-2';
            """);
        return (tenant, ids);
    }

    /// <summary>Rows of the tenant in every table that has a tenant_id column.</summary>
    private async Task<Dictionary<string, long>> RowsAsync(Guid tenant)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        var tables = new List<string>();
        await using (var list = new NpgsqlCommand(
            "SELECT table_name FROM information_schema.columns WHERE table_schema = 'aftory' AND column_name = 'tenant_id' ORDER BY table_name", connection))
        await using (var reader = await list.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                tables.Add(reader.GetString(0));
            }
        }

        var counts = new Dictionary<string, long>();
        foreach (var table in tables)
        {
            await using var count = new NpgsqlCommand($"SELECT count(*) FROM aftory.\"{table}\" WHERE tenant_id = @t", connection);
            count.Parameters.AddWithValue("t", tenant);
            counts[table] = (long)(await count.ExecuteScalarAsync())!;
        }

        return counts;
    }

    private static string Segment(string template, string parameter)
    {
        var parts = template.Split('/');
        var at = Array.FindIndex(parts, p => p.StartsWith("{" + parameter, StringComparison.Ordinal));
        return parameter switch
        {
            "productExternalId" => "integration-product",
            "releaseExternalId" => "integration-release",
            "userId" => "members",
            _ => parts[at - 1],
        };
    }

    /// <summary>
    /// T-SEC-04 over the same walk through the product: the Dependency-Track key, the source token, the invitation
    /// token and the CSRF token never reach a log line (any level, exceptions and scopes included) and are never
    /// stored as they are. Tokens are kept as hashes and the key encrypted, so no row holds the plain value.
    /// </summary>
    [Fact]
    public async Task Secrets_used_across_the_product_never_reach_the_logs_or_a_database_row()
    {
        factory.Logs.Recording = true;
        Dictionary<string, string> ids;
        try
        {
            (_, ids) = await SeedAsync();
        }
        finally
        {
            factory.Logs.Recording = false;
        }

        var secrets = ids.Where(p => p.Key.StartsWith("secret:", StringComparison.Ordinal)).ToDictionary(p => p.Key, p => p.Value);
        Assert.Equal(10, secrets.Count);
        Assert.All(secrets.Values, s => Assert.True(s.Length >= 20, "A secret this short would match by chance."));
        var logs = factory.Logs.Entries.ToList();
        Assert.True(logs.Count > 100, $"Only {logs.Count} log entries captured.");
        Assert.Contains(logs, l => l.Contains("/api/v1/ingest/events", StringComparison.Ordinal));
        Assert.Contains(logs, l => l.Contains(ids["products:productId"], StringComparison.Ordinal));
        var inLogs = secrets.Where(s => logs.Any(l => l.Contains(s.Value, StringComparison.Ordinal))).Select(s => s.Key).ToList();
        Assert.Empty(inLogs);

        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        var tables = new List<string>();
        await using (var list = new NpgsqlCommand("SELECT table_name FROM information_schema.tables WHERE table_schema = 'aftory' AND table_type = 'BASE TABLE'", connection))
        await using (var reader = await list.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                tables.Add(reader.GetString(0));
            }
        }

        // The marker is written in plain text on purpose: it proves the search would find a value that is there.
        var inRows = new List<string>();
        foreach (var table in tables)
        {
            foreach (var (name, value) in secrets.Append(new("control", Marker)))
            {
                await using var count = new NpgsqlCommand($"SELECT count(*) FROM aftory.\"{table}\" t WHERE strpos(t::text, @s) > 0", connection);
                count.Parameters.AddWithValue("s", value);
                if ((long)(await count.ExecuteScalarAsync())! > 0)
                {
                    inRows.Add($"{name} in {table}");
                }
            }
        }

        Assert.True(tables.Count > 50, $"Only {tables.Count} tables found.");
        Assert.Contains("control in products", inRows);
        Assert.DoesNotContain(inRows, r => !r.StartsWith("control ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Every_route_with_an_identifier_of_another_organisation_answers_as_if_it_did_not_exist_and_changes_nothing()
    {
        var (tenantB, ids) = await SeedAsync();
        var adminA = await factory.UserAsync("admin-a");
        var tenantA = await factory.TenantAsync(adminA);
        var clientA = await factory.SessionAsync(adminA);
        var sourceA = Id(await Json(await clientA.PostAsJsonAsync(U("/api/v1/sources"),
            new { name = "A pipeline", type = "pipeline", allowedKinds = new[] { "pipeline", "runtime" } }), HttpStatusCode.Created), "source");
        var productA = Id(await Json(await clientA.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "a-app", name = "A app" }), HttpStatusCode.Created));
        var customerA = Id(await Json(await clientA.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "a-cust", name = "A customer" }), HttpStatusCode.Created));
        var installationA = Id(await Json(await clientA.PostAsJsonAsync(U("/api/v1/installations"),
            new { externalId = "a-prod", customerId = customerA, productId = productA, environment = "production" }), HttpStatusCode.Created));
        await Json(await clientA.PutAsJsonAsync(U($"/api/v1/sources/{sourceA}/scope"), new { installationIds = new[] { installationA }, nodeIds = Array.Empty<Guid>() }));
        await Json(await clientA.PostAsync(U($"/api/v1/sources/{sourceA}/activate"), null));
        var bearerA = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        bearerA.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            (await Json(await clientA.PostAsync(U($"/api/v1/sources/{sourceA}/credentials"), null), HttpStatusCode.Created))["token"]!.GetValue<string>());
        var before = await RowsAsync(tenantB);
        var secrets = ids.Values.Where(v => Guid.TryParse(v, out _)).Append(Marker).ToList();

        // Import templates are the same blank files for every organisation, so they hold nothing to isolate.
        var routes = RouteSecurityTests.Routes(factory.Services)
            .Where(r => r.Template.Contains('{', StringComparison.Ordinal) && !r.Template.Contains("/templates/", StringComparison.Ordinal))
            // A person's own alert addresses (/me/alert-contacts/{channel}) belong to no organisation: nothing to cross.
            .Where(r => r.Access != "session").ToList();
        var missing = new List<string>();
        var failures = new List<string>();
        foreach (var route in routes)
        {
            var used = new List<string>();
            var path = route.Path((template, parameter) =>
            {
                if (parameter == "vulnerabilityId")
                {
                    return Ghsa;
                }

                var key = $"{Segment(template, parameter)}:{parameter}";
                if (!ids.TryGetValue(key, out var value))
                {
                    missing.Add($"{route.Key} needs {key}");
                    return Guid.NewGuid().ToString();
                }

                used.Add(value);
                return value;
            });
            using var request = new HttpRequestMessage(new HttpMethod(route.Method), U(path));
            if (route.Writes)
            {
                request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
                request.Headers.IfMatch.Add(new EntityTagHeaderValue("\"1\""));
            }

            using var response = await (route.Access == "source" ? bearerA : clientA).SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            var leaked = secrets.Where(s => !used.Contains(s) && body.Contains(s, StringComparison.OrdinalIgnoreCase)).ToList();
            if (response.IsSuccessStatusCode || leaked.Count > 0)
            {
                failures.Add($"{route.Key} -> {(int)response.StatusCode}{(leaked.Count > 0 ? $", shows {string.Join(", ", leaked)}" : "")}");
            }
        }

        Assert.Empty(missing);
        Assert.Empty(failures);
        var after = await RowsAsync(tenantB);
        Assert.Equal(before, after);
        Assert.Contains(before, t => t.Key == "observations" && t.Value > 0);
        Assert.NotEqual(tenantA, tenantB);
    }
}
