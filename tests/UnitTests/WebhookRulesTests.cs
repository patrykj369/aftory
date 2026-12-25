// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json.Nodes;
using Aftory.Domain.Notifications;
using Aftory.Infrastructure.Notifications;

namespace Aftory.UnitTests;

/// <summary>PSCP-086: where a webhook may point, how it is signed and what its message says (docs/55).</summary>
public class WebhookRulesTests
{
    private static readonly IReadOnlyList<string> Allow = WebhookUrls.ParseAllowList("hooks.slack.com, *.webhook.office.com;alerts.lan:8443 HOOKS.Example.com");

    [Fact]
    public void The_allow_list_is_split_lower_cased_and_deduplicated()
    {
        Assert.Equal(["hooks.slack.com", "*.webhook.office.com", "alerts.lan:8443", "hooks.example.com"], Allow);
        Assert.Empty(WebhookUrls.ParseAllowList(null));
        Assert.Empty(WebhookUrls.ParseAllowList(" , ;"));
    }

    [Theory]
    [InlineData("https://hooks.slack.com/services/T/B/x", true)]
    [InlineData("https://HOOKS.SLACK.COM/services/T/B/x", true)]
    [InlineData("https://hooks.slack.com:443/x", true)]
    [InlineData("https://hooks.slack.com:8443/x", false)]
    [InlineData("https://evil-hooks.slack.com/x", false)]
    [InlineData("https://hooks.slack.com.evil.test/x", false)]
    [InlineData("https://prod-12.westeurope.webhook.office.com/x", true)]
    [InlineData("https://webhook.office.com/x", false)]
    [InlineData("https://evilwebhook.office.com/x", false)]
    [InlineData("https://alerts.lan:8443/hook", true)]
    [InlineData("https://alerts.lan/hook", false)]
    [InlineData("https://hooks.example.com/x", true)]
    public void Only_listed_hosts_and_ports_are_allowed(string url, bool allowed)
    {
        var (target, error) = WebhookUrls.Parse(url, allowHttp: false);
        Assert.Null(error);
        Assert.Equal(allowed, WebhookUrls.IsAllowed(target!.Host, target.Port, target.Url.Scheme, Allow));
    }

    [Theory]
    [InlineData("http://hooks.slack.com/x")]
    [InlineData("ftp://hooks.slack.com/x")]
    [InlineData("https://user:secret@hooks.slack.com/x")]
    [InlineData("https://hooks.slack.com/x#frag")]
    [InlineData("/relative/path")]
    [InlineData("")]
    [InlineData(null)]
    public void Urls_that_are_not_plain_https_are_refused(string? url) => Assert.NotNull(WebhookUrls.Parse(url, allowHttp: false).Error);

    [Fact]
    public void Plain_http_needs_the_operator_and_then_uses_port_80()
    {
        var (target, error) = WebhookUrls.Parse("http://alerts.lan/hook", allowHttp: true);
        Assert.Null(error);
        Assert.True(WebhookUrls.IsAllowed(target!.Host, target.Port, target.Url.Scheme, ["alerts.lan"]));
        Assert.False(WebhookUrls.IsAllowed(target.Host, 443, "https", ["alerts.lan:80"]));
    }

    [Fact]
    public void The_hint_shows_scheme_host_and_port_but_never_the_path_or_query()
    {
        Assert.Equal("https://hooks.slack.com/…", WebhookUrls.Parse("https://hooks.slack.com/services/T0/B0/secret", false).Target!.Hint);
        Assert.Equal("https://alerts.lan:8443/…", WebhookUrls.Parse("https://alerts.lan:8443/x?sig=abc", false).Target!.Hint);
    }

    [Fact]
    public void The_signature_covers_timestamp_and_body_and_ages_out()
    {
        var secret = WebhookSignature.NewSecret();
        Assert.StartsWith("whsec_", secret, StringComparison.Ordinal);
        Assert.NotEqual(secret, WebhookSignature.NewSecret());
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var header = WebhookSignature.Sign(secret, now.ToUnixTimeSeconds(), """{"a":1}""");
        Assert.Matches("^v1=[0-9a-f]{64}$", header);
        Assert.True(WebhookSignature.Verify(secret, now.ToUnixTimeSeconds(), """{"a":1}""", header, now, TimeSpan.FromMinutes(5)));
        Assert.False(WebhookSignature.Verify(secret, now.ToUnixTimeSeconds(), """{"a":2}""", header, now, TimeSpan.FromMinutes(5)));
        Assert.False(WebhookSignature.Verify(secret, now.ToUnixTimeSeconds() + 1, """{"a":1}""", header, now, TimeSpan.FromMinutes(5)));
        Assert.False(WebhookSignature.Verify("whsec_other", now.ToUnixTimeSeconds(), """{"a":1}""", header, now, TimeSpan.FromMinutes(5)));
        Assert.False(WebhookSignature.Verify(secret, now.ToUnixTimeSeconds(), """{"a":1}""", header, now.AddMinutes(6), TimeSpan.FromMinutes(5)));
        Assert.False(WebhookSignature.Verify(secret, now.ToUnixTimeSeconds(), """{"a":1}""", null, now, TimeSpan.FromMinutes(5)));
        // Known answer: HMAC-SHA256("whsec_test", "1800000000.{}").
        Assert.Equal("v1=" + Convert.ToHexStringLower(System.Security.Cryptography.HMACSHA256.HashData("whsec_test"u8.ToArray(), "1800000000.{}"u8.ToArray())),
            WebhookSignature.Sign("whsec_test", 1_800_000_000, "{}"));
    }

    private static WebhookDelivery Delivery(string type, string data, string link = "/") => new()
    {
        Id = Guid.Parse("01938000-0000-7000-8000-000000000001"),
        EventType = type,
        Payload = $$"""{"type":"{{type}}","occurredAt":"2026-12-14T10:00:00+00:00","data":{{data}},"linkPath":"{{link}}"}""",
    };

    private static WebhookEndpoint Endpoint(WebhookFormat format, string language = "en") => new()
    {
        Name = "x",
        UrlProtected = "",
        UrlHint = "https://hooks.slack.com/…",
        Host = "hooks.slack.com",
        Language = language,
        Format = format,
        SecretProtected = "",
    };

    private static readonly WebhookOptions Options = new() { PublicUrl = "https://aftory.example.com/" };

    [Fact]
    public void The_generic_body_carries_the_event_and_a_full_link()
    {
        var body = JsonNode.Parse(WebhookBodies.Render(Delivery("report.created", """{"kind":"fleet_report","trigger":"scheduled"}""", "/fleet/reports"),
            Endpoint(WebhookFormat.Generic), "demo", Options))!;
        Assert.Equal("01938000-0000-7000-8000-000000000001", body["id"]!.GetValue<string>());
        Assert.Equal("report.created", body["type"]!.GetValue<string>());
        Assert.Equal("demo", body["organization"]!.GetValue<string>());
        Assert.Equal("fleet_report", body["data"]!["kind"]!.GetValue<string>());
        Assert.Equal("https://aftory.example.com/fleet/reports", body["link"]!.GetValue<string>());
        Assert.Equal("A new scheduled installation report is ready.", body["text"]!.GetValue<string>());
    }

    [Fact]
    public void Slack_gets_text_with_a_link_and_teams_an_adaptive_card_in_the_chosen_language()
    {
        var slack = JsonNode.Parse(WebhookBodies.Render(Delivery("alert.raised", """{"code":"cra_deadline_soon","hours":6}""", "/cra/1"),
            Endpoint(WebhookFormat.Slack, "pl"), "demo", Options))!;
        Assert.Equal("Aftory: Termin zgłoszenia CRA mija za mniej niż 6 h. <https://aftory.example.com/cra/1|Otwórz w Aftory>", slack["text"]!.GetValue<string>());
        Assert.Single(slack.AsObject());

        var teams = JsonNode.Parse(WebhookBodies.Render(Delivery("alert.cleared", """{"code":"source_silent"}"""), Endpoint(WebhookFormat.Teams), "demo",
            Options))!;
        var card = teams["attachments"]![0]!["content"]!;
        Assert.Equal("AdaptiveCard", card["type"]!.GetValue<string>());
        Assert.Equal("Resolved: An evidence source has stopped sending events.", card["body"]![1]!["text"]!.GetValue<string>());
        Assert.Equal("https://aftory.example.com/", card["actions"]![0]!["url"]!.GetValue<string>());
    }

    [Fact]
    public void Without_a_public_url_messages_have_no_link()
    {
        var slack = JsonNode.Parse(WebhookBodies.Render(Delivery("webhook.test", "{}"), Endpoint(WebhookFormat.Slack), null, new WebhookOptions()))!;
        Assert.Equal("Aftory: Test message from Aftory: the webhook works.", slack["text"]!.GetValue<string>());
        var teams = JsonNode.Parse(WebhookBodies.Render(Delivery("webhook.test", "{}"), Endpoint(WebhookFormat.Teams), null, new WebhookOptions()))!;
        Assert.Null(teams["attachments"]![0]!["content"]!["actions"]);
    }

    [Fact]
    public void Expiring_results_are_counted_with_the_first_date()
    {
        var e = new WebhookEvent("evidence.expiring", DateTimeOffset.UnixEpoch, new Dictionary<string, object?>
        {
            ["expiring"] = 12,
            ["new"] = 3,
            ["earliestValidUntil"] = new DateTimeOffset(2026, 12, 18, 9, 30, 0, TimeSpan.Zero),
        }, "/");
        Assert.Equal("Fixed or not-affected results expiring within 7 days: 12 (3 new), the first on 2026-12-18 09:30 UTC.", WebhookTexts.Title(e, "en"));
        Assert.StartsWith("Wyniki „naprawiona” lub „niepodatna”", WebhookTexts.Title(e, "pl"), StringComparison.Ordinal);
    }

    [Fact]
    public void Only_the_cra_warning_is_a_reminder_that_never_clears()
    {
        Assert.True(WebhookAlerts.IsReminder(WebhookAlerts.CraDeadlineSoon));
        Assert.False(WebhookAlerts.IsReminder(WebhookAlerts.CraDeadlineMissed));
        Assert.False(WebhookAlerts.IsReminder(WebhookAlerts.SourceSilent));
        Assert.Equal("critical", WebhookAlerts.Severity(WebhookAlerts.CraDeadlineMissed));
        Assert.Equal("warning", WebhookAlerts.Severity(WebhookAlerts.SourceSilent));
        Assert.Equal("alert:cra_deadline_soon:cra_case:abc:early_warning",
            WebhookSignalEvaluator.AlertKey(WebhookAlerts.CraDeadlineSoon, "cra_case", "abc", "early_warning"));
    }
}
