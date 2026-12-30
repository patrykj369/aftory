// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Aftory.Domain.Identity;
using Aftory.Domain.Notifications;
using Aftory.Infrastructure.Notifications;
using Aftory.Infrastructure.Platform;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Aftory.IntegrationTests;

/// <summary>
/// Outgoing webhooks (PSCP-086, docs/55): administrator only, hosts from the operator's allow-list, URL and secret
/// encrypted, HMAC-signed bodies without sensitive data, retries with a final failed state, and notifications for
/// reports, alerts and expiring results that are sent once per change.
/// </summary>
public class WebhookTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private sealed record Created(Guid Id);
    private sealed record Delivery(Guid Id, string EventType, string Status, int Attempts, int? LastStatusCode, string? LastError, DateTimeOffset? DeliveredAt);
    private sealed record Webhook(Guid Id, string Name, string UrlHint, string Host, string Format, string Language, string[] Topics, bool Enabled,
        bool HostAllowed, Delivery? LastDelivery);
    private sealed record WebhookList(Webhook[] Items, string[] AllowedHosts, bool AllowHttp, bool LinksConfigured, int MaxEndpoints);
    private sealed record WithSecret(Webhook Webhook, string Secret);
    private sealed record Deliveries(Delivery[] Items);
    private sealed record Problem(Dictionary<string, string[]>? Errors);

    private sealed record Lab(Guid Tenant, HttpClient Admin, HttpClient Security, HttpClient Viewer, Guid Product);

    public Task InitializeAsync() => factory.EnsureMigratedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Uri U(string path) => new(path, UriKind.Relative);

    private static string Url(string path) => $"https://{FakeWebhookReceiver.Host}{path}";

    private static async Task<T> Expect<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.True(response.StatusCode == status, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task<Lab> LabAsync()
    {
        var admin = await factory.UserAsync("admin");
        var tenant = await factory.TenantAsync(admin);
        var sm = await factory.UserAsync("security");
        await factory.AddMemberAsync(tenant, sm, Role.SecurityManager);
        var viewer = await factory.UserAsync("viewer");
        await factory.AddMemberAsync(tenant, viewer, Role.Viewer);
        var client = await factory.SessionAsync(admin);
        var product = await Expect<Created>(await client.PostAsJsonAsync(U("/api/v1/products"), new { externalId = "hook-app", name = "Hook App" }),
            HttpStatusCode.Created);
        return new(tenant, client, await factory.SessionAsync(sm), await factory.SessionAsync(viewer), product.Id);
    }

    private static async Task<WithSecret> CreateAsync(Lab lab, string path, string[] topics, string format = "generic", string name = "Ops")
        => await Expect<WithSecret>(await lab.Admin.PostAsJsonAsync(U("/api/v1/webhooks"),
            new { name, url = Url(path), format, language = "en", topics }), HttpStatusCode.Created);

    private async Task DrainAsync()
    {
        var runner = factory.Services.GetRequiredService<JobRunner>();
        var outbox = factory.Services.GetRequiredService<OutboxDispatcher>();
        while (await runner.RunDueAsync(20, CancellationToken.None) + await outbox.DispatchAsync(50, CancellationToken.None) > 0)
        {
        }
    }

    private Task<int> SweepAsync(Lab lab) =>
        factory.InTenantAsync(lab.Tenant, sp => sp.GetRequiredService<WebhookSignalEvaluator>().EvaluateAsync(CancellationToken.None));

    private static async Task<Delivery[]> DeliveriesAsync(Lab lab, Guid webhook) =>
        (await lab.Admin.GetFromJsonAsync<Deliveries>(U($"/api/v1/webhooks/{webhook}/deliveries")))!.Items;

    [Fact]
    public async Task Only_an_administrator_manages_webhooks_and_only_to_allowed_https_hosts()
    {
        var lab = await LabAsync();
        foreach (var other in new[] { lab.Security, lab.Viewer })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync(U("/api/v1/webhooks"))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync(U("/api/v1/webhooks"),
                new { name = "x", url = Url("/x"), topics = new[] { "alerts" } })).StatusCode);
        }

        foreach (var url in new[]
        {
            $"https://{FakeWebhookReceiver.OtherHost}/hook",          // not on the operator's list
            $"http://{FakeWebhookReceiver.Host}/hook",               // plain http without Webhooks:AllowHttp
            $"https://{FakeWebhookReceiver.Host}:8443/hook",         // another port than the listed one
            $"https://user:pw@{FakeWebhookReceiver.Host}/hook",      // credentials in the URL
            "https://169.254.169.254/latest/meta-data",              // cloud metadata
            "https://evil.test/?x=hooks.receiver.test",
            "/relative",
        })
        {
            var problem = await Expect<Problem>(await lab.Admin.PostAsJsonAsync(U("/api/v1/webhooks"),
                new { name = "bad", url, topics = new[] { "alerts" } }), HttpStatusCode.BadRequest);
            Assert.True(problem.Errors!.ContainsKey("url"), url);
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.PostAsJsonAsync(U("/api/v1/webhooks"),
            new { name = "bad", url = Url("/x"), topics = new[] { "everything" } })).StatusCode);
        // A subdomain matches a "*." entry, the bare domain does not.
        Assert.Equal(HttpStatusCode.Created, (await lab.Admin.PostAsJsonAsync(U("/api/v1/webhooks"),
            new { name = "slack", url = "https://a.slack.receiver.test/services/T/B/c", format = "slack", topics = new[] { "reports" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.PostAsJsonAsync(U("/api/v1/webhooks"),
            new { name = "slack2", url = "https://slack.receiver.test/services/T/B/c", topics = new[] { "reports" } })).StatusCode);

        var path = FakeWebhookReceiver.NewPath();
        var created = await CreateAsync(lab, path, ["reports", "alerts"]);
        Assert.StartsWith(WebhookSignature.Prefix, created.Secret, StringComparison.Ordinal);
        Assert.Equal($"https://{FakeWebhookReceiver.Host}/…", created.Webhook.UrlHint);
        Assert.Equal(["alerts", "reports"], created.Webhook.Topics);
        Assert.True(created.Webhook.HostAllowed);
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Admin.PostAsJsonAsync(U("/api/v1/webhooks"),
            new { name = "Ops", url = Url("/y"), topics = new[] { "alerts" } })).StatusCode);

        // The list never shows the path (the credential of a Slack or Teams URL) or the secret again.
        var listed = await lab.Admin.GetStringAsync(U("/api/v1/webhooks"));
        Assert.DoesNotContain(path, listed, StringComparison.Ordinal);
        Assert.DoesNotContain(created.Secret, listed, StringComparison.Ordinal);
        var list = (await lab.Admin.GetFromJsonAsync<WebhookList>(U("/api/v1/webhooks")))!;
        Assert.True(list.LinksConfigured);
        Assert.Contains(FakeWebhookReceiver.Host, list.AllowedHosts);

        // Stored encrypted only, and every change is in the audit.
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using (var command = new NpgsqlCommand(
            "SELECT count(*) FROM aftory.webhook_endpoints t WHERE strpos(t::text, @p) > 0 OR strpos(t::text, @s) > 0", connection))
        {
            command.Parameters.AddWithValue("p", path);
            command.Parameters.AddWithValue("s", created.Secret);
            Assert.Equal(0L, (long)(await command.ExecuteScalarAsync())!);
        }

        var rotated = await Expect<WithSecret>(await lab.Admin.PostAsync(U($"/api/v1/webhooks/{created.Webhook.Id}/secret"), null));
        Assert.NotEqual(created.Secret, rotated.Secret);
        var changed = await Expect<Webhook>(await lab.Admin.PatchAsJsonAsync(U($"/api/v1/webhooks/{created.Webhook.Id}"),
            new { enabled = false, language = "pl" }));
        Assert.False(changed.Enabled);
        Assert.Equal("pl", changed.Language);
        Assert.Equal(HttpStatusCode.BadRequest, (await lab.Admin.PatchAsJsonAsync(U($"/api/v1/webhooks/{created.Webhook.Id}"),
            new { url = $"https://{FakeWebhookReceiver.OtherHost}/x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await lab.Admin.DeleteAsync(U($"/api/v1/webhooks/{created.Webhook.Id}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await lab.Admin.GetAsync(U($"/api/v1/webhooks/{created.Webhook.Id}/deliveries"))).StatusCode);
        await using var audit = new NpgsqlCommand("SELECT array_agg(DISTINCT action) FROM aftory.audit_events WHERE tenant_id = @t AND action LIKE 'webhook.%'",
            connection);
        audit.Parameters.AddWithValue("t", lab.Tenant);
        var actions = (string[])(await audit.ExecuteScalarAsync())!;
        Assert.Equal(["webhook.changed", "webhook.created", "webhook.removed", "webhook.secret_rotated"], actions.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_test_message_is_signed_with_the_secret_and_links_into_aftory()
    {
        var lab = await LabAsync();
        var path = FakeWebhookReceiver.NewPath();
        var created = await CreateAsync(lab, path, []);
        Assert.Equal(HttpStatusCode.Accepted, (await lab.Admin.PostAsync(U($"/api/v1/webhooks/{created.Webhook.Id}/test"), null)).StatusCode);
        await DrainAsync();

        var received = Assert.Single(FakeWebhookReceiver.Instance.For(path));
        var timestamp = long.Parse(received.Headers["X-Aftory-Timestamp"], CultureInfo.InvariantCulture);
        Assert.True(WebhookSignature.Verify(created.Secret, timestamp, received.Body, received.Headers["X-Aftory-Signature"], DateTimeOffset.UtcNow,
            TimeSpan.FromMinutes(5)));
        Assert.False(WebhookSignature.Verify(created.Secret, timestamp, received.Body + " ", received.Headers["X-Aftory-Signature"], DateTimeOffset.UtcNow,
            TimeSpan.FromMinutes(5)));
        Assert.Equal("webhook.test", received.Headers["X-Aftory-Event"]);
        Assert.StartsWith("application/json", received.Headers["Content-Type"], StringComparison.Ordinal);
        var body = JsonNode.Parse(received.Body)!;
        Assert.Equal("webhook.test", body["type"]!.GetValue<string>());
        Assert.Equal(received.Headers["X-Aftory-Delivery"], body["id"]!.GetValue<string>());
        Assert.Equal("https://aftory.example.test/administration/notifications", body["link"]!.GetValue<string>());

        var delivery = Assert.Single(await DeliveriesAsync(lab, created.Webhook.Id));
        Assert.Equal("delivered", delivery.Status);
        Assert.Equal(200, delivery.LastStatusCode);
    }

    [Fact]
    public async Task A_failing_receiver_is_retried_then_marked_failed_and_a_refusal_is_not_retried()
    {
        var lab = await LabAsync();
        var path = FakeWebhookReceiver.NewPath();
        var created = await CreateAsync(lab, path, ["reports"]);
        FakeWebhookReceiver.Instance.Status[path] = HttpStatusCode.ServiceUnavailable;
        await lab.Admin.PostAsync(U($"/api/v1/webhooks/{created.Webhook.Id}/test"), null);
        await DrainAsync();
        var failed = Assert.Single(await DeliveriesAsync(lab, created.Webhook.Id));
        Assert.Equal("failed", failed.Status);
        Assert.Equal(3, failed.Attempts);
        Assert.Equal(503, failed.LastStatusCode);
        Assert.Equal(3, FakeWebhookReceiver.Instance.For(path).Count);
        // The same delivery id on every attempt, so a receiver can drop a repeat.
        Assert.Single(FakeWebhookReceiver.Instance.For(path).Select(r => r.Headers["X-Aftory-Delivery"]).Distinct());

        // Sent again by hand once the receiver works.
        FakeWebhookReceiver.Instance.Status[path] = HttpStatusCode.OK;
        Assert.Equal(HttpStatusCode.Accepted, (await lab.Admin.PostAsync(U($"/api/v1/webhooks/{created.Webhook.Id}/deliveries/{failed.Id}/retry"), null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await lab.Admin.PostAsync(U($"/api/v1/webhooks/{created.Webhook.Id}/deliveries/{failed.Id}/retry"), null)).StatusCode);
        await DrainAsync();
        Assert.Equal("delivered", Assert.Single(await DeliveriesAsync(lab, created.Webhook.Id)).Status);

        // 404 from Slack means the hook is gone: no point in trying again.
        var gone = FakeWebhookReceiver.NewPath();
        var other = await CreateAsync(lab, gone, ["reports"], name: "Gone");
        FakeWebhookReceiver.Instance.Status[gone] = HttpStatusCode.NotFound;
        await lab.Admin.PostAsync(U($"/api/v1/webhooks/{other.Webhook.Id}/test"), null);
        await DrainAsync();
        var refused = Assert.Single(await DeliveriesAsync(lab, other.Webhook.Id));
        Assert.Equal(("failed", 1, 404), (refused.Status, refused.Attempts, refused.LastStatusCode));
    }

    [Fact]
    public async Task A_new_report_is_announced_to_subscribed_endpoints_without_names_in_the_message()
    {
        var lab = await LabAsync();
        var generic = FakeWebhookReceiver.NewPath();
        var hook = await CreateAsync(lab, generic, ["reports"]);
        var teams = FakeWebhookReceiver.NewPath();
        await CreateAsync(lab, teams, ["reports"], "teams", "Teams");
        var alertsOnly = FakeWebhookReceiver.NewPath();
        await CreateAsync(lab, alertsOnly, ["alerts"], name: "Alerts only");
        var off = FakeWebhookReceiver.NewPath();
        var offHook = await CreateAsync(lab, off, ["reports"], name: "Off");
        await lab.Admin.PatchAsJsonAsync(U($"/api/v1/webhooks/{offHook.Webhook.Id}"), new { enabled = false });

        var report = await Expect<Created>(await lab.Admin.PostAsJsonAsync(U("/api/v1/fleet-reports"), new { productId = lab.Product }), HttpStatusCode.Created);
        await DrainAsync();

        var received = Assert.Single(FakeWebhookReceiver.Instance.For(generic));
        var body = JsonNode.Parse(received.Body)!;
        Assert.Equal("report.created", body["type"]!.GetValue<string>());
        Assert.Equal("fleet_report", body["data"]!["kind"]!.GetValue<string>());
        Assert.Equal(report.Id, body["data"]!["reportId"]!.GetValue<Guid>());
        Assert.Equal("https://aftory.example.test/fleet/reports", body["link"]!.GetValue<string>());
        Assert.DoesNotContain("Hook App", received.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("hook-app", received.Body, StringComparison.Ordinal);
        Assert.True(WebhookSignature.Verify(hook.Secret, long.Parse(received.Headers["X-Aftory-Timestamp"], CultureInfo.InvariantCulture), received.Body,
            received.Headers["X-Aftory-Signature"], DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5)));

        var card = JsonNode.Parse(Assert.Single(FakeWebhookReceiver.Instance.For(teams)).Body)!;
        Assert.Equal("application/vnd.microsoft.card.adaptive", card["attachments"]![0]!["contentType"]!.GetValue<string>());
        Assert.Empty(FakeWebhookReceiver.Instance.For(alertsOnly));
        Assert.Empty(FakeWebhookReceiver.Instance.For(off));
    }

    [Fact]
    public async Task An_alert_is_announced_once_when_it_appears_and_once_when_it_clears()
    {
        var lab = await LabAsync();
        var path = FakeWebhookReceiver.NewPath();
        var hook = await CreateAsync(lab, path, ["alerts"]);

        // A source that delivered evidence once and then went quiet for longer than its window: "silent".
        var source = (await Expect<JsonObject>(await lab.Admin.PostAsJsonAsync(U("/api/v1/sources"),
            new { name = "Quiet pipeline", type = "pipeline", allowedKinds = new[] { "pipeline" } }), HttpStatusCode.Created))["source"]!["id"]!.GetValue<Guid>();
        await factory.ExecuteAsOwnerAsync($"""
            UPDATE aftory.sources SET last_seen_at = now() - interval '3 days', status = 'active' WHERE id = '{source}'
            """);

        Assert.Equal(1, await SweepAsync(lab));
        Assert.Equal(0, await SweepAsync(lab));
        await DrainAsync();
        var raised = JsonNode.Parse(Assert.Single(FakeWebhookReceiver.Instance.For(path)).Body)!;
        Assert.Equal("alert.raised", raised["type"]!.GetValue<string>());
        Assert.Equal(WebhookAlerts.SourceSilent, raised["data"]!["code"]!.GetValue<string>());
        Assert.Equal(source, raised["data"]!["subjectId"]!.GetValue<Guid>());
        Assert.Equal($"https://aftory.example.test/integrations/sources/{source}", raised["link"]!.GetValue<string>());
        Assert.DoesNotContain("Quiet pipeline", raised.ToJsonString(), StringComparison.Ordinal);

        // Suspending the source ends "silent" (suspended is a decision, not an alert): told once as cleared.
        Assert.Equal(HttpStatusCode.OK, (await lab.Admin.PostAsJsonAsync(U($"/api/v1/sources/{source}/suspend"), new { reason = "Pipeline retired" })).StatusCode);
        Assert.Equal(1, await SweepAsync(lab));
        Assert.Equal(0, await SweepAsync(lab));
        await DrainAsync();
        var messages = FakeWebhookReceiver.Instance.For(path);
        Assert.Equal(2, messages.Count);
        Assert.Equal("alert.cleared", JsonNode.Parse(messages[1].Body)!["type"]!.GetValue<string>());

        // Nobody subscribed any more: the state is forgotten, so subscribing later does not announce old news as "cleared".
        await lab.Admin.PatchAsJsonAsync(U($"/api/v1/webhooks/{hook.Webhook.Id}"), new { topics = new[] { "reports" } });
        await SweepAsync(lab);
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var count = new NpgsqlCommand("SELECT count(*) FROM aftory.webhook_signals WHERE tenant_id = @t", connection);
        count.Parameters.AddWithValue("t", lab.Tenant);
        Assert.Equal(0L, (long)(await count.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task A_delivery_skipped_while_the_webhook_was_off_goes_out_when_sent_again()
    {
        var lab = await LabAsync();
        var path = FakeWebhookReceiver.NewPath();
        var hook = await CreateAsync(lab, path, ["reports"]);
        Assert.Equal(HttpStatusCode.Created, (await lab.Admin.PostAsJsonAsync(U("/api/v1/fleet-reports"), new { productId = lab.Product })).StatusCode);
        // The delivery and its job exist; the webhook goes off before the job runs.
        await factory.Services.GetRequiredService<OutboxDispatcher>().DispatchAsync(50, CancellationToken.None);
        await lab.Admin.PatchAsJsonAsync(U($"/api/v1/webhooks/{hook.Webhook.Id}"), new { enabled = false });
        await DrainAsync();
        var skipped = Assert.Single(await DeliveriesAsync(lab, hook.Webhook.Id));
        await lab.Admin.PatchAsJsonAsync(U($"/api/v1/webhooks/{hook.Webhook.Id}"), new { enabled = true });

        // Two clicks at once send it once.
        var retry = U($"/api/v1/webhooks/{hook.Webhook.Id}/deliveries/{skipped.Id}/retry");
        var clicks = await Task.WhenAll(lab.Admin.PostAsync(retry, null), lab.Admin.PostAsync(retry, null));
        Assert.Single(clicks, c => c.IsSuccessStatusCode);
        await DrainAsync();

        Assert.Equal("delivered", Assert.Single(await DeliveriesAsync(lab, hook.Webhook.Id)).Status);
        Assert.Single(FakeWebhookReceiver.Instance.For(path));
    }
}
