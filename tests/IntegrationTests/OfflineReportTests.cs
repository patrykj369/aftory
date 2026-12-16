// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Platform;
using Aftory.Measure;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.IntegrationTests;

/// <summary>
/// Signed offline reports (FR-047, PSCP-062, docs/60): a key registered for a source, a report signed on the operator's
/// machine and uploaded by a member, rotation with a grace period, revocation, replay, and the policy switch that decides
/// whether such a report counts as runtime evidence at all.
/// </summary>
public sealed class OfflineReportTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Created(Guid Id);
    private sealed record SourceRef(Guid Id);
    private sealed record Detail(SourceRef Source);
    private sealed record Key(Guid Id, Guid SourceId, string Status, string Fingerprint, string PublicKey, DateTimeOffset? AcceptUntil, DateTimeOffset? LastUsedAt,
        bool VerifiesNow);
    private sealed record KeyList(Key[] Items);
    private sealed record Receipt(Guid EvidenceId, string EventId, Guid? KeyId, string Validation);
    private sealed record Problem(string? Reason, Dictionary<string, string[]>? Errors);
    private sealed record RecognitionDto(string Status, string? ReleaseExternalId, string Quality, string[] Reasons);
    private sealed record ObservationDto(Guid Id, string Kind, Guid? OfflineKeyId, RecognitionDto? Recognition);
    private sealed record EvidenceDetail(ObservationDto Observation);
    private sealed record ReleaseRef(string ExternalId);
    private sealed record Evidence(string State, ReleaseRef? Release, Guid[] InputObservationIds);
    private sealed record NodeDetail(Evidence Current);
    private sealed record Policy(int Revision, bool SignedOfflineReports);
    private sealed record PolicyView(Policy Current);

    private sealed record Lab(HttpClient Admin, HttpClient Operator, HttpClient Viewer, Guid Source, Guid Node);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static string Fixture(string dir, string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", dir, name));

    private static string At(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<T> Expect<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == status, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task DrainAsync()
    {
        var runner = factory.Services.GetRequiredService<JobRunner>();
        var outbox = factory.Services.GetRequiredService<OutboxDispatcher>();
        while (await runner.RunDueAsync(20, CancellationToken.None) + await outbox.DispatchAsync(50, CancellationToken.None) > 0)
        {
        }
    }

    private async Task<Lab> LabAsync(params string[] kinds)
    {
        var adminUser = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(adminUser);
        var admin = await factory.SessionAsync(adminUser);
        var operatorUser = await factory.UserAsync("operator");
        await factory.AddMemberAsync(tenant, operatorUser, Role.Operator);
        var viewerUser = await factory.UserAsync("viewer");
        await factory.AddMemberAsync(tenant, viewerUser, Role.Viewer);
        var product = await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App" }), HttpStatusCode.Created);
        await Expect<Created>(await admin.PostAsync(U($"/api/v1/products/{product.Id}/releases"),
            new StringContent(Fixture("releases", "lab-app-b102.json"), Encoding.UTF8, "application/json")), HttpStatusCode.Created);
        var customer = await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "cust-a", name = "Customer A" }),
            HttpStatusCode.Created);
        var installation = (await Expect<Created>(await admin.PostAsJsonAsync(U("/api/v1/installations"),
            new { externalId = "lab-cust-a-prod", customerId = customer.Id, productId = product.Id, environment = "production" }), HttpStatusCode.Created)).Id;
        var node = (await Expect<Created>(await admin.PostAsJsonAsync(U($"/api/v1/installations/{installation}/nodes"), new { externalId = "a1", nodeType = "server" }),
            HttpStatusCode.Created)).Id;
        var source = (await Expect<Detail>(await admin.PostAsJsonAsync(U("/api/v1/sources"),
            new { name = "Air-gapped site", type = "other", allowedKinds = kinds.Length == 0 ? ["offline-runtime"] : kinds }), HttpStatusCode.Created)).Source.Id;
        await Expect<JsonObject>(await admin.PutAsJsonAsync(U($"/api/v1/sources/{source}/scope"), new { installationIds = new[] { installation }, nodeIds = Array.Empty<Guid>() }));
        await Expect<JsonObject>(await admin.PostAsync(U($"/api/v1/sources/{source}/activate"), null));
        return new Lab(admin, await factory.SessionAsync(operatorUser), await factory.SessionAsync(viewerUser), source, node);
    }

    private static async Task<(Key Key, string PrivatePem)> RegisterAsync(Lab lab, string name = "site key")
    {
        var (privatePem, publicPem) = OfflineSigning.NewKeyPair();
        var key = await Expect<Key>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/sources/{lab.Source}/offline-keys"), new { name, publicKey = publicPem }),
            HttpStatusCode.Created);
        return (key, privatePem);
    }

    /// <summary>The lab measurement of build b102 on node a1, as aftory-measure --sign-key writes it before signing.</summary>
    private static byte[] OfflineEvent(string eventId, TimeSpan ago, string kind = "offline-runtime")
    {
        var doc = JsonNode.Parse(Fixture("lab-events", "a1.json"))!.AsObject();
        var now = DateTimeOffset.UtcNow;
        doc["kind"] = kind;
        doc["eventId"] = eventId;
        doc["installationExternalId"] = "lab-cust-a-prod";
        doc["nodeExternalId"] = "a1";
        doc["observedAt"] = At(now - ago);
        doc["processStartedAt"] = At(now - ago - TimeSpan.FromMinutes(5));
        doc["method"] = "operator-process-memory-v1";
        return Encoding.UTF8.GetBytes(doc.ToJsonString());
    }

    private static Task<HttpResponseMessage> UploadAsync(HttpClient client, string report) =>
        client.PostAsync(U("/api/v1/offline-reports"), new StringContent(report, Encoding.UTF8, SignedReport.MediaType));

    private static async Task<string?> RefusalAsync(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.Forbidden) =>
        (await Expect<Problem>(response, status)).Reason;

    private static async Task<Evidence> NodeAsync(Lab lab) =>
        (await Expect<NodeDetail>(await lab.Admin.GetAsync(U($"/api/v1/nodes/{lab.Node}/evidence-state")))).Current;

    private static async Task SignedOfflineReportsAsync(Lab lab, bool on)
    {
        var current = (await Expect<PolicyView>(await lab.Admin.GetAsync(U("/api/v1/evidence-policy")))).Current;
        using var revise = new HttpRequestMessage(HttpMethod.Put, U("/api/v1/evidence-policy"))
        {
            Content = JsonContent.Create(new
            {
                runtimeValidityHours = 24,
                futureToleranceSeconds = 300,
                conflictWindowMinutes = 60,
                runtimeMethods = new[] { "application-runtime-manifest-v1", "operator-process-memory-v1" },
                signedOfflineReports = on,
            }),
        };
        revise.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{current.Revision}\""));
        Assert.Equal(on, (await Expect<Policy>(await lab.Admin.SendAsync(revise))).SignedOfflineReports);
    }

    [Fact]
    public async Task A_signed_report_counts_only_when_the_policy_allows_it_and_stops_counting_when_its_key_is_revoked()
    {
        var lab = await LabAsync();
        var (key, privatePem) = await RegisterAsync(lab);
        Assert.Equal(("active", true), (key.Status, key.VerifiesNow));
        Assert.Matches("^[0-9a-f]{64}$", key.Fingerprint);
        Assert.Contains("BEGIN PUBLIC KEY", key.PublicKey, StringComparison.Ordinal);

        var report = OfflineSigning.Sign(OfflineEvent("offline-1", TimeSpan.FromHours(1)), privatePem, key.Id);
        var receipt = await Expect<Receipt>(await UploadAsync(lab.Operator, report), HttpStatusCode.Accepted);
        Assert.Equal((key.Id, "accepted"), (receipt.KeyId, receipt.Validation));
        await DrainAsync();

        var detail = await Expect<EvidenceDetail>(await lab.Admin.GetAsync(U($"/api/v1/evidence/{receipt.EvidenceId}")));
        Assert.Equal(("offline-runtime", key.Id), (detail.Observation.Kind, detail.Observation.OfflineKeyId));
        Assert.Equal(("recognised", "lab-app-b102", "verified_observation"),
            (detail.Observation.Recognition!.Status, detail.Observation.Recognition.ReleaseExternalId, detail.Observation.Recognition.Quality));
        Assert.Contains("offline_signature_verified", detail.Observation.Recognition.Reasons);

        // Off by default: the report is stored and recognised, but the node does not lean on it.
        Assert.Equal("missing", (await NodeAsync(lab)).State);
        await SignedOfflineReportsAsync(lab, true);
        await DrainAsync();
        var counted = await NodeAsync(lab);
        Assert.Equal(("verified_observation", "lab-app-b102"), (counted.State, counted.Release?.ExternalId));
        Assert.Contains(receipt.EvidenceId, counted.InputObservationIds);
        var used = (await Expect<KeyList>(await lab.Admin.GetAsync(U($"/api/v1/sources/{lab.Source}/offline-keys")))).Items.Single();
        Assert.NotNull(used.LastUsedAt);

        // Replay: the same report again changes nothing; the same event id with other content is a conflict.
        var again = await Expect<Receipt>(await UploadAsync(lab.Operator, report));
        Assert.Equal(receipt.EvidenceId, again.EvidenceId);
        var altered = OfflineSigning.Sign(OfflineEvent("offline-1", TimeSpan.FromMinutes(30)), privatePem, key.Id);
        Assert.Equal(HttpStatusCode.Conflict, (await UploadAsync(lab.Operator, altered)).StatusCode);

        // A key compromised: everything it signed stops counting, also what came before, and it signs nothing new.
        await Expect<Key>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/offline-keys/{key.Id}/revoke"), new { reason = "Laptop with the key was lost." }));
        await DrainAsync();
        Assert.Equal("missing", (await NodeAsync(lab)).State);
        var late = OfflineSigning.Sign(OfflineEvent("offline-2", TimeSpan.FromMinutes(10)), privatePem, key.Id);
        Assert.Equal(OfflineReportRefusals.KeyRevoked, await RefusalAsync(await UploadAsync(lab.Operator, late)));
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Admin.PostAsJsonAsync(U($"/api/v1/offline-keys/{key.Id}/retire"), new { graceDays = 5 })).StatusCode);

        // The revoked public key can never come back under a new id.
        var publicPem = key.PublicKey;
        Assert.Equal(HttpStatusCode.Conflict,
            (await lab.Admin.PostAsJsonAsync(U($"/api/v1/sources/{lab.Source}/offline-keys"), new { name = "again", publicKey = publicPem })).StatusCode);
    }

    [Fact]
    public async Task A_tampered_report_a_foreign_key_and_a_wrong_kind_are_refused_and_nothing_is_stored()
    {
        var lab = await LabAsync();
        var (key, privatePem) = await RegisterAsync(lab);
        var other = await LabAsync();
        var (foreignKey, foreignPem) = await RegisterAsync(other);

        var report = JsonNode.Parse(OfflineSigning.Sign(OfflineEvent("offline-t", TimeSpan.FromHours(1)), privatePem, key.Id))!.AsObject();
        var payload = Encoding.UTF8.GetString(Convert.FromBase64String(report["payload"]!.GetValue<string>())).Replace("\"a1\"", "\"a2\"", StringComparison.Ordinal);
        report["payload"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(payload));
        Assert.Equal(OfflineReportRefusals.SignatureInvalid, await RefusalAsync(await UploadAsync(lab.Admin, report.ToJsonString())));

        // A signature cannot be moved to another key id, even with the same private key bytes behind it.
        var moved = JsonNode.Parse(OfflineSigning.Sign(OfflineEvent("offline-m", TimeSpan.FromHours(1)), privatePem, key.Id))!.AsObject();
        var (second, _) = await RegisterAsync(lab, "second key");
        moved["keyId"] = second.Id.ToString();
        Assert.Equal(OfflineReportRefusals.SignatureInvalid, await RefusalAsync(await UploadAsync(lab.Admin, moved.ToJsonString())));

        // Another organisation's key does not exist here.
        var foreign = OfflineSigning.Sign(OfflineEvent("offline-f", TimeSpan.FromHours(1)), foreignPem, foreignKey.Id);
        Assert.Equal(OfflineReportRefusals.UnknownKey, await RefusalAsync(await UploadAsync(lab.Admin, foreign)));

        // A live runtime event wrapped and signed by hand is not an offline report.
        var runtime = OfflineEvent("offline-r", TimeSpan.FromHours(1), kind: "runtime");
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(privatePem);
        var signature = ecdsa.SignData(SignedReport.SignedBytes(key.Id, runtime), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        var wrapped = new JsonObject
        {
            ["format"] = SignedReport.Format,
            ["keyId"] = key.Id.ToString(),
            ["algorithm"] = "ecdsa-p256-sha256",
            ["payload"] = Convert.ToBase64String(runtime),
            ["signature"] = Convert.ToBase64String(signature),
        };
        var invalid = await Expect<Problem>(await UploadAsync(lab.Admin, wrapped.ToJsonString()), HttpStatusCode.BadRequest);
        Assert.Contains("payload.kind", invalid.Errors!.Keys);

        Assert.Equal(HttpStatusCode.BadRequest, (await UploadAsync(lab.Admin, "{\"format\":\"aftory-signed-report-v1\"}")).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType,
            (await lab.Admin.PostAsync(U("/api/v1/offline-reports"), new StringContent(foreign, Encoding.UTF8, "text/plain"))).StatusCode);

        var keys = (await Expect<KeyList>(await lab.Admin.GetAsync(U($"/api/v1/sources/{lab.Source}/offline-keys")))).Items;
        Assert.All(keys, k => Assert.Null(k.LastUsedAt));
    }

    [Fact]
    public async Task A_retired_key_signs_until_its_grace_period_ends_and_a_new_key_takes_over()
    {
        var lab = await LabAsync();
        var (old, oldPem) = await RegisterAsync(lab, "2026 key");
        var (gone, gonePem) = await RegisterAsync(lab, "short key");
        var (fresh, freshPem) = await RegisterAsync(lab, "2027 key");

        var retired = await Expect<Key>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/offline-keys/{old.Id}/retire"), new { graceDays = 30 }));
        Assert.Equal(("retired", true), (retired.Status, retired.VerifiesNow));
        Assert.True(retired.AcceptUntil > DateTimeOffset.UtcNow.AddDays(29));
        await Expect<Receipt>(await UploadAsync(lab.Admin, OfflineSigning.Sign(OfflineEvent("offline-old", TimeSpan.FromHours(2)), oldPem, old.Id)),
            HttpStatusCode.Accepted);

        var ended = await Expect<Key>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/offline-keys/{gone.Id}/retire"), new { graceDays = 0 }));
        Assert.False(ended.VerifiesNow);
        Assert.Equal(OfflineReportRefusals.KeyRetired,
            await RefusalAsync(await UploadAsync(lab.Admin, OfflineSigning.Sign(OfflineEvent("offline-gone", TimeSpan.FromHours(1)), gonePem, gone.Id))));

        await Expect<Receipt>(await UploadAsync(lab.Admin, OfflineSigning.Sign(OfflineEvent("offline-new", TimeSpan.FromHours(1)), freshPem, fresh.Id)),
            HttpStatusCode.Accepted);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.PostAsJsonAsync(U($"/api/v1/offline-keys/{fresh.Id}/retire"), new { graceDays = 91 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Admin.PostAsJsonAsync(U($"/api/v1/offline-keys/{old.Id}/retire"), new { graceDays = 1 })).StatusCode);
    }

    [Fact]
    public async Task Only_suitable_public_keys_on_suitable_sources_are_registered_and_only_members_who_may_upload_do()
    {
        var lab = await LabAsync();
        using var rsa = RSA.Create(2048);
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        using var p256 = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        foreach (var pem in new[] { rsa.ExportSubjectPublicKeyInfoPem(), p384.ExportSubjectPublicKeyInfoPem(), p256.ExportPkcs8PrivateKeyPem(), "not a key" })
        {
            var refused = await Expect<Problem>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/sources/{lab.Source}/offline-keys"), new { name = "k", publicKey = pem }),
                HttpStatusCode.BadRequest);
            Assert.Contains("publicKey", refused.Errors!.Keys);
        }

        var (key, privatePem) = await RegisterAsync(lab);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await lab.Operator.PostAsJsonAsync(U($"/api/v1/sources/{lab.Source}/offline-keys"), new { name = "k", publicKey = p256.ExportSubjectPublicKeyInfoPem() }))
            .StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lab.Operator.PostAsJsonAsync(U($"/api/v1/offline-keys/{key.Id}/revoke"), new { reason = "no" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lab.Viewer.GetAsync(U($"/api/v1/sources/{lab.Source}/offline-keys"))).StatusCode);
        var report = OfflineSigning.Sign(OfflineEvent("offline-v", TimeSpan.FromHours(1)), privatePem, key.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await UploadAsync(lab.Viewer, report)).StatusCode);

        for (var i = 0; i < 4; i++)
        {
            await RegisterAsync(lab, $"key {i}");
        }

        var sixth = await Expect<Problem>(await lab.Admin.PostAsJsonAsync(U($"/api/v1/sources/{lab.Source}/offline-keys"),
            new { name = "sixth", publicKey = OfflineSigning.NewKeyPair().PublicPem }), HttpStatusCode.BadRequest);
        Assert.NotEmpty(sixth.Errors!);

        var live = await LabAsync("runtime");
        Assert.Equal(HttpStatusCode.BadRequest, (await live.Admin.PostAsJsonAsync(U($"/api/v1/sources/{live.Source}/offline-keys"),
            new { name = "k", publicKey = OfflineSigning.NewKeyPair().PublicPem })).StatusCode);
    }
}
