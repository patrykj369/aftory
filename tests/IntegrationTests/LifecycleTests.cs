// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// Release lifecycle through the API (FR-025/027, T-FLEET-01, PSCP-046): no policy is an explicit unknown, end of support
/// and deadlines follow the policy and the time asked, channels and exceptions apply, the right revision is used, and end
/// of support never turns into a vulnerability.
/// </summary>
public class LifecycleTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Created(Guid Id);
    private sealed record SourceRef(Guid Id);
    private sealed record Detail(SourceRef Source);
    private sealed record Issued(string Token);
    private sealed record Receipt(string Validation);
    private sealed record Verdict(string? Channel, string SupportState, string UpdateState, string[] Reasons, int? PolicyRevision, DateTimeOffset? SupportUntil,
        Guid? RecommendedReleaseId, DateTimeOffset? UpdateDeadline, DateTimeOffset? ExceptionUntil);
    private sealed record ReleaseRef(Guid Id, string ReleaseExternalId, string VersionLabel);
    private sealed record Row(ReleaseRef Release, Verdict[] Channels);
    private sealed record ProductLifecycle(Guid ProductId, int? PolicyRevision, string[] Channels, Row[] Releases, DateTimeOffset EvaluatedAt);
    private sealed record Policy(Guid Id, int Revision, DateTimeOffset EffectiveFrom, bool InEffect, Guid? ApprovedBy);
    private sealed record PolicyView(Policy? InEffect, int LatestRevision, Policy[] Revisions);
    private sealed record NodeLifecycle(Guid NodeId, string NodeExternalId, string EvidenceState, ReleaseRef? Release, Verdict Verdict);
    private sealed record InstallationLifecycle(Guid InstallationId, string? Channel, string SupportState, string UpdateState, int? PolicyRevision,
        NodeLifecycle[] Nodes);
    private sealed record Installation(Guid Id, string? Channel);

    private sealed record Lab(Guid Tenant, HttpClient Admin, HttpClient Security, HttpClient Operator, HttpClient Viewer, Guid Product, Guid B101, Guid B102,
        Guid Installation, HttpClient Collector);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static string Fixture(string dir, string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", dir, name));

    private static string At(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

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
        var sm = await factory.UserAsync("security");
        await factory.AddMemberAsync(tenant, sm, Role.SecurityManager);
        var op = await factory.UserAsync("operator");
        await factory.AddMemberAsync(tenant, op, Role.Operator);
        var viewer = await factory.UserAsync("viewer");
        await factory.AddMemberAsync(tenant, viewer, Role.Viewer);
        var product = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "lab-app", name = "Lab App" }), HttpStatusCode.Created);
        var releases = new Dictionary<string, Guid>();
        foreach (var r in new[] { "lab-app-b101", "lab-app-b102" })
        {
            releases[r] = (await Expect<Created>(await client.PostAsync(U($"/api/v1/products/{product.Id}/releases"),
                new StringContent(Fixture("releases", $"{r}.json"), Encoding.UTF8, "application/json")), HttpStatusCode.Created)).Id;
        }

        var customer = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/customers"), new { externalId = "cust-a", name = "Customer A" }),
            HttpStatusCode.Created);
        var installation = (await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/installations"),
            new { externalId = "lab-cust-a-prod", customerId = customer.Id, productId = product.Id, environment = "production" }), HttpStatusCode.Created)).Id;
        foreach (var node in new[] { "a1", "a2" })
        {
            await Expect<Created>(await client.PostAsJsonAsync(U($"/api/v1/installations/{installation}/nodes"), new { externalId = node, nodeType = "server" }),
                HttpStatusCode.Created);
        }

        var source = (await Expect<Detail>(await client.PostAsJsonAsync(U("/api/v1/sources"),
            new { name = "Lab collector", type = "collector", allowedKinds = new[] { "runtime" } }), HttpStatusCode.Created)).Source.Id;
        await Expect<JsonObject>(await client.PutAsJsonAsync(U($"/api/v1/sources/{source}/scope"), new { installationIds = new[] { installation }, nodeIds = Array.Empty<Guid>() }));
        await Expect<JsonObject>(await client.PostAsync(U($"/api/v1/sources/{source}/activate"), null));
        var token = (await Expect<Issued>(await client.PostAsync(U($"/api/v1/sources/{source}/credentials"), null), HttpStatusCode.Created)).Token;
        var collector = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        collector.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return new Lab(tenant, client, await factory.SessionAsync(sm), await factory.SessionAsync(op), await factory.SessionAsync(viewer), product.Id,
            releases["lab-app-b101"], releases["lab-app-b102"], installation, collector);
    }

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, Guid product, object body, string? ifMatch)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, U($"/api/v1/products/{product}/lifecycle-policy")) { Content = JsonContent.Create(body) };
        if (ifMatch is not null)
        {
            request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{ifMatch}\""));
        }

        return client.SendAsync(request);
    }

    private static async Task<ProductLifecycle> ProductAsync(HttpClient client, Guid product, DateTimeOffset? at = null) =>
        await Expect<ProductLifecycle>(await client.GetAsync(U($"/api/v1/products/{product}/lifecycle{(at is { } t ? $"?at={Uri.EscapeDataString(At(t))}" : "")}")));

    private static async Task<InstallationLifecycle> InstallationAsync(HttpClient client, Guid installation, DateTimeOffset? at = null) =>
        await Expect<InstallationLifecycle>(await client.GetAsync(
            U($"/api/v1/installations/{installation}/lifecycle{(at is { } t ? $"?at={Uri.EscapeDataString(At(t))}" : "")}")));

    private static Verdict Of(ProductLifecycle view, Guid release, string channel)
    {
        var row = view.Releases.Single(r => r.Release.Id == release);
        return row.Channels.Single(c => c.Channel == channel);
    }

    private async Task<List<string?>> AuditAsync(Guid tenant, string action)
    {
        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        return await db.AuditEvents.Where(a => a.TenantId == tenant && a.Action == action).OrderBy(a => a.OccurredAt).Select(a => a.Details).ToListAsync();
    }

    private async Task DrainAsync()
    {
        var runner = factory.Services.GetRequiredService<JobRunner>();
        var outbox = factory.Services.GetRequiredService<OutboxDispatcher>();
        while (await runner.RunDueAsync(20, CancellationToken.None) + await outbox.DispatchAsync(50, CancellationToken.None) > 0)
        {
        }
    }

    [Fact]
    public async Task Without_a_policy_everything_is_unknown_and_a_revision_decides_eol_deadlines_and_channels()
    {
        var lab = await LabAsync();
        var now = DateTimeOffset.UtcNow;

        // No policy: an explicit unknown, never "supported" (T-FLEET-01).
        var get = await lab.Viewer.GetAsync(U($"/api/v1/products/{lab.Product}/lifecycle-policy"));
        Assert.Equal("\"0\"", get.Headers.ETag?.Tag);
        var empty = await Expect<PolicyView>(get);
        Assert.Null(empty.InEffect);
        Assert.Empty(empty.Revisions);
        var none = await ProductAsync(lab.Viewer, lab.Product);
        Assert.Null(none.PolicyRevision);
        Assert.All(none.Releases, r => Assert.Equal(("unknown", "unknown", "no_policy"),
            (r.Channels.Single().SupportState, r.Channels.Single().UpdateState, r.Channels.Single().Reasons.Single())));

        var deadline = now.AddDays(30);
        var body = new
        {
            channels = new object[]
            {
                new
                {
                    name = "stable", isDefault = true,
                    releases = new object[] { new { releaseId = lab.B101, supportUntil = now.AddDays(-1) }, new { releaseId = lab.B102, supportUntil = (DateTimeOffset?)null } },
                    recommendedReleaseId = lab.B102, allowedReleaseIds = Array.Empty<Guid>(), updateDeadline = deadline,
                },
                new
                {
                    name = "lts", isDefault = false,
                    releases = new object[] { new { releaseId = lab.B101, supportUntil = now.AddDays(60) } },
                    recommendedReleaseId = lab.B101, allowedReleaseIds = Array.Empty<Guid>(), updateDeadline = (DateTimeOffset?)null,
                },
            },
            exceptions = Array.Empty<object>(),
            note = "Support of b101 on stable ended; b102 is the target.",
        };

        // Only an Administrator or a Security Manager approves a policy, and only against the revision they saw.
        Assert.Equal((HttpStatusCode)428, (await PutAsync(lab.Admin, lab.Product, body, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PutAsync(lab.Operator, lab.Product, body, "0")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PutAsync(lab.Viewer, lab.Product, body, "0")).StatusCode);
        var put = await PutAsync(lab.Security, lab.Product, body, "0");
        Assert.Equal("\"1\"", put.Headers.ETag?.Tag);
        var first = await Expect<Policy>(put);
        Assert.Equal(1, first.Revision);
        Assert.NotNull(first.ApprovedBy);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await PutAsync(lab.Admin, lab.Product, body, "0")).StatusCode);

        var view = await ProductAsync(lab.Viewer, lab.Product);
        Assert.Equal(1, view.PolicyRevision);
        Assert.Equal(["stable", "lts"], view.Channels);
        var b101Stable = Of(view, lab.B101, "stable");
        Assert.Equal(("eol", "update_due"), (b101Stable.SupportState, b101Stable.UpdateState));
        Assert.Equal(["support_ended", "before_deadline"], b101Stable.Reasons);
        Assert.Equal(1, b101Stable.PolicyRevision);
        var b102Stable = Of(view, lab.B102, "stable");
        Assert.Equal(("supported", "current"), (b102Stable.SupportState, b102Stable.UpdateState));
        var b101Lts = Of(view, lab.B101, "lts");
        Assert.Equal(("supported", "current"), (b101Lts.SupportState, b101Lts.UpdateState));
        Assert.Contains("support_ends_within_90_days", b101Lts.Reasons);
        // b102 is not in the lts channel: unknown, not compared by version text.
        var b102Lts = Of(view, lab.B102, "lts");
        Assert.Equal(("unknown", "unknown", "release_not_in_policy"), (b102Lts.SupportState, b102Lts.UpdateState, b102Lts.Reasons.Single()));

        // Time passes without any job: after the deadline the update is overdue; after the lts end, b101 is EOL there.
        var later = await ProductAsync(lab.Viewer, lab.Product, now.AddDays(61));
        Assert.Equal(("eol", "overdue"), (Of(later, lab.B101, "stable").SupportState, Of(later, lab.B101, "stable").UpdateState));
        Assert.Equal("eol", Of(later, lab.B101, "lts").SupportState);

        // End of support is a policy fact: no vulnerability field, no findings, no exposure.
        var raw = await lab.Viewer.GetStringAsync(U($"/api/v1/products/{lab.Product}/lifecycle"));
        Assert.DoesNotContain("vulnerab", raw, StringComparison.OrdinalIgnoreCase);
        await using (var scope = factory.Services.CreateCrossTenantScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
            Assert.False(await db.Findings.IgnoreQueryFilters().AnyAsync(f => f.TenantId == lab.Tenant));
        }

        // A scheduled revision: until it takes effect revision 1 still applies, afterwards revision 2.
        var effective = now.AddDays(10);
        var scheduled = await Expect<Policy>(await PutAsync(lab.Admin, lab.Product, new
        {
            effectiveFrom = effective,
            channels = new object[]
            {
                new
                {
                    name = "stable", isDefault = true,
                    releases = new object[] { new { releaseId = lab.B101, supportUntil = now.AddDays(-1) }, new { releaseId = lab.B102, supportUntil = (DateTimeOffset?)null } },
                    recommendedReleaseId = lab.B102, allowedReleaseIds = new[] { lab.B101 }, updateDeadline = (DateTimeOffset?)null,
                },
            },
        }, "1"));
        Assert.Equal(2, scheduled.Revision);
        Assert.False(scheduled.InEffect);
        Assert.Equal(1, (await ProductAsync(lab.Viewer, lab.Product)).PolicyRevision);
        var policyNow = await Expect<PolicyView>(await lab.Viewer.GetAsync(U($"/api/v1/products/{lab.Product}/lifecycle-policy")));
        Assert.Equal((1, 2), (policyNow.InEffect!.Revision, policyNow.LatestRevision));
        var afterSwitch = await ProductAsync(lab.Viewer, lab.Product, effective.AddMinutes(1));
        Assert.Equal(2, afterSwitch.PolicyRevision);
        Assert.Equal(["stable"], afterSwitch.Channels);
        // An allowed release whose support ended is still not a place to stay.
        Assert.Equal("update_due", Of(afterSwitch, lab.B101, "stable").UpdateState);

        // Every revision is audited and kept.
        var audit = await AuditAsync(lab.Tenant, "release_lifecycle_policy.revised");
        Assert.Equal(2, audit.Count);
        Assert.Contains("\"revision\": 2", audit[1]);
    }

    [Fact]
    public async Task Invalid_policies_are_refused_with_the_field_named()
    {
        var lab = await LabAsync();
        var otherProduct = await Expect<Created>(await lab.Admin.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "other", name = "Other" }),
            HttpStatusCode.Created);
        var otherRelease = (await Expect<Created>(await lab.Admin.PostAsync(U($"/api/v1/products/{otherProduct.Id}/releases"),
            new StringContent(Fixture("releases", "lab-app-b101.json"), Encoding.UTF8, "application/json")), HttpStatusCode.Created)).Id;

        static object Channel(string name, bool isDefault, Guid release, Guid? recommended = null, DateTimeOffset? deadline = null) => new
        {
            name,
            isDefault,
            releases = new object[] { new { releaseId = release } },
            recommendedReleaseId = recommended,
            updateDeadline = deadline,
        };

        async Task Refused(object body, string field)
        {
            var response = await PutAsync(lab.Admin, lab.Product, body, "0");
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, text);
            Assert.Contains($"\"{field}\"", text);
        }

        await Refused(new { channels = Array.Empty<object>() }, "channels");
        await Refused(new { channels = new[] { Channel("stable", true, lab.B101), Channel("lts", true, lab.B101) } }, "channels");
        await Refused(new { channels = new[] { Channel("Stable!", true, lab.B101) } }, "channels[0].name");
        await Refused(new { channels = new[] { Channel("stable", true, lab.B101), Channel("stable", false, lab.B102) } }, "channels[1].name");
        await Refused(new { channels = new[] { Channel("stable", true, otherRelease) } }, "channels[0].releases[0].releaseId");
        await Refused(new { channels = new[] { Channel("stable", true, lab.B101, recommended: lab.B102) } }, "channels[0].recommendedReleaseId");
        await Refused(new { channels = new[] { Channel("stable", true, lab.B101, deadline: DateTimeOffset.UtcNow.AddDays(1)) } }, "channels[0].updateDeadline");
        await Refused(new { effectiveFrom = DateTimeOffset.UtcNow.AddDays(-1), channels = new[] { Channel("stable", true, lab.B101) } }, "effectiveFrom");
        await Refused(new
        {
            channels = new[] { Channel("stable", true, lab.B101) },
            exceptions = new[] { new { installationId = lab.Installation, releaseId = lab.B101, until = DateTimeOffset.UtcNow.AddDays(-1), reason = "late" } },
        }, "exceptions[0].until");
        await Refused(new
        {
            channels = new[] { Channel("stable", true, lab.B101) },
            exceptions = new[] { new { installationId = Guid.NewGuid(), releaseId = lab.B101, until = DateTimeOffset.UtcNow.AddDays(1), reason = "x" } },
        }, "exceptions[0].installationId");

        // Unknown fields are refused like everywhere in Aftory.
        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(lab.Admin, lab.Product,
            new { channels = new[] { Channel("stable", true, lab.B101) }, minimumVersion = "1.2" }, "0")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PutAsync(lab.Admin, Guid.NewGuid(), new { channels = new[] { Channel("stable", true, lab.B101) } }, "0")).StatusCode);
        Assert.Empty(await AuditAsync(lab.Tenant, "release_lifecycle_policy.revised"));
    }

    [Fact]
    public async Task An_installation_is_judged_on_its_channel_from_verified_evidence_only_and_exceptions_never_change_support()
    {
        var lab = await LabAsync();
        var now = DateTimeOffset.UtcNow;

        // a1 runs b102 (verified runtime observation); a2 has no evidence.
        var evt = JsonNode.Parse(Fixture("lab-events", "a1.json"))!.AsObject();
        evt["eventId"] = "lifecycle-a1";
        evt["installationExternalId"] = "lab-cust-a-prod";
        evt["nodeExternalId"] = "a1";
        evt["observedAt"] = At(now.AddMinutes(-2));
        evt["processStartedAt"] = At(now.AddMinutes(-10));
        Assert.Equal("accepted", (await Expect<Receipt>(await lab.Collector.PostAsync(U("/api/v1/ingest/events"),
            new StringContent(evt.ToJsonString(), Encoding.UTF8, "application/json")), HttpStatusCode.Accepted)).Validation);
        await DrainAsync();

        var before = await InstallationAsync(lab.Viewer, lab.Installation);
        Assert.Equal(("unknown", "unknown", (int?)null), (before.SupportState, before.UpdateState, before.PolicyRevision));
        Assert.All(before.Nodes, n => Assert.Equal("no_policy", n.Verdict.Reasons.Single()));

        // b102 is out of support on stable; b101 is the target and the deadline has passed.
        var policy = new
        {
            channels = new object[]
            {
                new
                {
                    name = "stable", isDefault = true,
                    releases = new object[] { new { releaseId = lab.B101 }, new { releaseId = lab.B102, supportUntil = now.AddDays(-5) } },
                    recommendedReleaseId = lab.B101, updateDeadline = now.AddDays(-1),
                },
            },
        };
        await Expect<Policy>(await PutAsync(lab.Admin, lab.Product, policy, "0"));
        var judged = await InstallationAsync(lab.Viewer, lab.Installation);
        var a1 = judged.Nodes.Single(n => n.NodeExternalId == "a1");
        var a2 = judged.Nodes.Single(n => n.NodeExternalId == "a2");
        Assert.Equal(("verified_observation", lab.B102), (a1.EvidenceState, a1.Release!.Id));
        Assert.Equal(("eol", "overdue", "stable"), (a1.Verdict.SupportState, a1.Verdict.UpdateState, a1.Verdict.Channel));
        Assert.Equal(("missing", "release_unknown"), (a2.EvidenceState, a2.Verdict.Reasons.Single()));
        Assert.Null(a2.Release);
        // A known problem is never hidden behind the unknown node.
        Assert.Equal(("eol", "overdue", (int?)1), (judged.SupportState, judged.UpdateState, judged.PolicyRevision));

        // A dated exception covers the update, not the support state.
        var until = now.AddDays(14);
        await Expect<Policy>(await PutAsync(lab.Security, lab.Product, new
        {
            policy.channels,
            exceptions = new[] { new { installationId = lab.Installation, releaseId = lab.B102, until, reason = "Hospital change freeze until the audit." } },
        }, "1"));
        var excepted = (await InstallationAsync(lab.Viewer, lab.Installation)).Nodes.Single(n => n.NodeExternalId == "a1").Verdict;
        Assert.Equal(("eol", "excepted"), (excepted.SupportState, excepted.UpdateState));
        Assert.Equal(until.ToUnixTimeMilliseconds(), excepted.ExceptionUntil!.Value.ToUnixTimeMilliseconds());
        var expired = (await InstallationAsync(lab.Viewer, lab.Installation, until.AddMinutes(1))).Nodes.Single(n => n.NodeExternalId == "a1").Verdict;
        Assert.Equal("overdue", expired.UpdateState);
        Assert.Contains("exception_expired", expired.Reasons);

        // A channel the policy does not have is unknown; clearing it returns to the default channel.
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.PatchAsJsonAsync(U($"/api/v1/installations/{lab.Installation}"), new { channel = "LTS!" })).StatusCode);
        var moved = await Expect<Installation>(await lab.Operator.PatchAsJsonAsync(U($"/api/v1/installations/{lab.Installation}"), new { channel = "lts" }));
        Assert.Equal("lts", moved.Channel);
        var onLts = await InstallationAsync(lab.Viewer, lab.Installation);
        Assert.Equal(("unknown", "unknown", "lts"), (onLts.SupportState, onLts.UpdateState, onLts.Channel));
        Assert.All(onLts.Nodes, n => Assert.Equal("channel_not_in_policy", n.Verdict.Reasons.Single()));
        Assert.Null((await Expect<Installation>(await lab.Operator.PatchAsJsonAsync(U($"/api/v1/installations/{lab.Installation}"), new { channel = "" }))).Channel);
        Assert.Equal("excepted", (await InstallationAsync(lab.Viewer, lab.Installation)).Nodes.Single(n => n.NodeExternalId == "a1").Verdict.UpdateState);
    }

    [Theory]
    [InlineData("UPDATE aftory.release_lifecycle_policies SET note = 'rewritten afterwards'")]
    [InlineData("UPDATE aftory.release_lifecycle_policies SET effective_from = effective_from - interval '30 days'")]
    [InlineData("DELETE FROM aftory.release_lifecycle_policies")]
    [InlineData("TRUNCATE aftory.release_lifecycle_policies")]
    public async Task Revisions_cannot_be_rewritten_even_with_direct_sql(string sql)
    {
        var lab = await LabAsync();
        await Expect<Policy>(await PutAsync(lab.Admin, lab.Product, new
        {
            channels = new[] { new { name = "stable", isDefault = true, releases = new[] { new { releaseId = lab.B101 } } } },
        }, "0"));
        await using var scope = factory.Services.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(sql));
    }

    [Fact]
    public async Task Another_tenant_sees_no_policy_and_cannot_write_one()
    {
        var lab = await LabAsync();
        var otherAdmin = await factory.UserAsync("other-admin");
        await factory.TenantAsync(otherAdmin);
        var other = await factory.SessionAsync(otherAdmin);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(U($"/api/v1/products/{lab.Product}/lifecycle-policy"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(U($"/api/v1/products/{lab.Product}/lifecycle"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(U($"/api/v1/installations/{lab.Installation}/lifecycle"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PutAsync(other, lab.Product,
            new { channels = new[] { new { name = "stable", isDefault = true, releases = new[] { new { releaseId = lab.B101 } } } } }, "0")).StatusCode);
    }
}
