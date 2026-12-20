// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Advisories;
using Aftory.Domain.Alerts;
using Aftory.Domain.Notifications;
using Aftory.Infrastructure.Alerts;

namespace Aftory.UnitTests;

/// <summary>PSCP-091: how urgent an alert is, which change tells people again, quiet hours and what a message may say (docs/69).</summary>
public class AlertRulesTests
{
    [Theory]
    [InlineData(AdvisorySeverity.Medium, 9.8, false, null, AlertPriority.Immediate, "cvss_critical")]
    [InlineData(AdvisorySeverity.Critical, null, false, null, AlertPriority.Immediate, "severity_critical")]
    [InlineData(AdvisorySeverity.Low, 3.1, true, null, AlertPriority.Immediate, "kev")]
    [InlineData(AdvisorySeverity.Medium, 7.5, false, null, AlertPriority.High, "cvss_high")]
    [InlineData(AdvisorySeverity.High, null, false, null, AlertPriority.High, "severity_high")]
    [InlineData(AdvisorySeverity.Medium, 5.0, false, 0.97, AlertPriority.High, "epss_high")]
    [InlineData(AdvisorySeverity.Medium, 5.0, false, 0.94, AlertPriority.Normal, null)]
    [InlineData(AdvisorySeverity.Unknown, null, false, null, AlertPriority.Normal, "no_score")]
    public void Priority_follows_the_fixed_policy_and_names_its_reasons(AdvisorySeverity severity, double? cvss, bool kev, double? epss, AlertPriority expected,
        string? reason)
    {
        var (priority, reasons) = AlertPolicy.Evaluate(new AlertFacts(severity, cvss, kev, epss));
        Assert.Equal(expected, priority);
        if (reason is null)
        {
            Assert.Empty(reasons);
        }
        else
        {
            Assert.Contains(reason, reasons);
        }
    }

    [Fact]
    public void A_missing_score_is_not_treated_as_harmless()
    {
        // Unknown severity and no score: normal priority, and the reason says why, so the alert is not silently dropped.
        var (priority, reasons) = AlertPolicy.Evaluate(new AlertFacts(AdvisorySeverity.Unknown, null, false, null));
        Assert.Equal(AlertPriority.Normal, priority);
        Assert.Equal(["no_score"], reasons);
        // Every reason of the most urgent level is kept.
        Assert.Equal(["cvss_critical", "severity_critical", "kev"], AlertPolicy.Evaluate(new AlertFacts(AdvisorySeverity.Critical, 9.1, true, 0.99)).Reasons);
    }

    private static SecurityAlert Alert(AlertPriority priority, bool kev, int releases, AlertState state = AlertState.New) => new()
    {
        AdvisoryId = Guid.NewGuid(),
        ProductId = Guid.NewGuid(),
        VulnerabilityId = "CVE-2026-0001",
        Priority = priority,
        Kev = kev,
        Releases = releases,
        State = state,
    };

    [Fact]
    public void Only_a_change_that_makes_things_worse_tells_people_again()
    {
        Assert.Equal("raised", AlertPolicy.Change(null, AlertPriority.Normal, false, 1));
        Assert.Equal("reopened", AlertPolicy.Change(Alert(AlertPriority.High, false, 1, AlertState.Resolved), AlertPriority.Normal, false, 1));
        Assert.Equal("priority_raised", AlertPolicy.Change(Alert(AlertPriority.High, false, 1), AlertPriority.Immediate, false, 1));
        Assert.Equal("kev_added", AlertPolicy.Change(Alert(AlertPriority.Immediate, false, 1), AlertPriority.Immediate, true, 1));
        Assert.Equal("scope_widened", AlertPolicy.Change(Alert(AlertPriority.High, false, 1), AlertPriority.High, false, 3));
        // Less urgent, fewer releases or nothing new: quiet.
        Assert.Null(AlertPolicy.Change(Alert(AlertPriority.Immediate, true, 3), AlertPriority.High, true, 3));
        Assert.Null(AlertPolicy.Change(Alert(AlertPriority.High, false, 3), AlertPriority.High, false, 2));
        Assert.Null(AlertPolicy.Change(Alert(AlertPriority.High, true, 3, AlertState.Acknowledged), AlertPriority.High, true, 3));
    }

    private static AlertRule Rule(string? from = null, string? to = null, string zone = "UTC") =>
        new() { Name = "r", QuietFrom = from, QuietTo = to, TimeZone = zone, MinPriority = AlertPriority.High };

    [Fact]
    public void A_rule_covers_its_products_and_priorities_only_while_enabled()
    {
        var product = Guid.NewGuid();
        var rule = Rule();
        Assert.True(AlertPolicy.Covers(rule, product, AlertPriority.Immediate));
        Assert.True(AlertPolicy.Covers(rule, product, AlertPriority.High));
        Assert.False(AlertPolicy.Covers(rule, product, AlertPriority.Normal));
        rule.ProductIds = [Guid.NewGuid()];
        Assert.False(AlertPolicy.Covers(rule, product, AlertPriority.Immediate));
        rule.ProductIds = [product];
        rule.Enabled = false;
        Assert.False(AlertPolicy.Covers(rule, product, AlertPriority.Immediate));
    }

    [Fact]
    public void Quiet_hours_cross_midnight_follow_the_rules_time_zone_and_its_daylight_saving()
    {
        // Saturday 2026-12-19 02:30 UTC is 03:30 in Warsaw (CET): inside 22:00-07:00, ends 07:00 CET = 06:00 UTC.
        var night = new DateTimeOffset(2026, 12, 19, 2, 30, 0, TimeSpan.Zero);
        Assert.Equal(new DateTimeOffset(2026, 12, 19, 6, 0, 0, TimeSpan.Zero), AlertPolicy.QuietUntil(Rule("22:00", "07:00", "Europe/Warsaw"), night));
        // 21:30 UTC is 22:30 in Warsaw: quiet until tomorrow 07:00 local.
        var evening = new DateTimeOffset(2026, 12, 19, 21, 30, 0, TimeSpan.Zero);
        Assert.Equal(new DateTimeOffset(2026, 12, 20, 6, 0, 0, TimeSpan.Zero), AlertPolicy.QuietUntil(Rule("22:00", "07:00", "Europe/Warsaw"), evening));
        // Summer time (CEST, +2): 07:00 local is 05:00 UTC.
        var summer = new DateTimeOffset(2026, 7, 4, 1, 0, 0, TimeSpan.Zero);
        Assert.Equal(new DateTimeOffset(2026, 7, 4, 5, 0, 0, TimeSpan.Zero), AlertPolicy.QuietUntil(Rule("22:00", "07:00", "Europe/Warsaw"), summer));
        // Daytime, no window, an empty window or nonsense: not quiet.
        Assert.Null(AlertPolicy.QuietUntil(Rule("22:00", "07:00", "Europe/Warsaw"), new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero)));
        Assert.Null(AlertPolicy.QuietUntil(Rule(), night));
        Assert.Null(AlertPolicy.QuietUntil(Rule("08:00", "08:00"), night));
        Assert.Null(AlertPolicy.QuietUntil(Rule("25:00", "07:00"), night));
        // An unknown zone counts as UTC.
        Assert.Equal(new DateTimeOffset(2026, 12, 19, 7, 0, 0, TimeSpan.Zero), AlertPolicy.QuietUntil(Rule("22:00", "07:00", "Mars/Olympus"), night));
        // A window inside one day.
        Assert.Equal(new DateTimeOffset(2026, 12, 19, 3, 0, 0, TimeSpan.Zero), AlertPolicy.QuietUntil(Rule("02:00", "03:00"), night));
    }

    [Theory]
    [InlineData("in_app", AlertChannel.InApp)]
    [InlineData("webhook", AlertChannel.Webhook)]
    [InlineData("email", AlertChannel.Email)]
    [InlineData("sms", AlertChannel.Sms)]
    public void Channel_names_round_trip(string wire, AlertChannel channel)
    {
        Assert.Equal(channel, AlertWire.ParseChannel(wire));
        Assert.Equal(wire, AlertWire.Channel(channel));
        Assert.Null(AlertWire.ParseChannel("pager"));
        Assert.Null(AlertWire.ParsePriority("urgent"));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("pl")]
    public void A_message_says_how_urgent_and_where_to_look_but_names_nothing(string language)
    {
        var link = "https://aftory.example.test/security-alerts/0190f0e8-0000-7000-8000-000000000001";
        var m = AlertMessage.ForAlert(language, AlertPriority.Immediate, "kev_added", 3, link, escalation: true);
        foreach (var text in new[] { m.Subject, m.Body, m.Text })
        {
            Assert.DoesNotContain("CVE-", text, StringComparison.Ordinal);
            Assert.DoesNotContain("GHSA-", text, StringComparison.Ordinal);
        }

        Assert.Contains(link, m.Body, StringComparison.Ordinal);
        Assert.Contains(link, m.Text, StringComparison.Ordinal);
        Assert.Contains("3", m.Text, StringComparison.Ordinal);
        Assert.Contains(language == "pl" ? "natychmiastowy" : "immediate", m.Subject, StringComparison.Ordinal);
        Assert.Contains(language == "pl" ? "Nikt jeszcze" : "Nobody has acknowledged", m.Body, StringComparison.Ordinal);
        // An SMS stays within two segments.
        Assert.True(m.Text.Length <= 306, m.Text);
        Assert.Contains(language == "pl" ? "kod 123456" : "code 123456", AlertMessage.ForCode(language, "123456", 15).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void An_address_is_shown_only_as_a_hint()
    {
        Assert.Equal("a…@example.test", AlertService.Hint(AlertChannel.Email, "alice.smith@example.test"));
        Assert.Equal("…200", AlertService.Hint(AlertChannel.Sms, "+48600100200"));
        Assert.Equal("…", AlertService.Hint(AlertChannel.Email, "@x"));
    }

    [Fact]
    public void A_channel_is_available_only_when_the_operator_set_it_up()
    {
        var none = new AlertOptions();
        Assert.True(none.Available(AlertChannel.InApp));
        Assert.True(none.Available(AlertChannel.Webhook));
        Assert.False(none.Available(AlertChannel.Email));
        Assert.False(none.Available(AlertChannel.Sms));
        var set = new AlertOptions { Smtp = new SmtpOptions { Host = "relay.lan", From = "aftory@lan" }, Sms = new SmsOptions { Url = "https://sms.lan/send" } };
        Assert.True(set.Available(AlertChannel.Email));
        Assert.True(set.Available(AlertChannel.Sms));
        // A gateway over plain http is not used: the message and its link would travel in clear text.
        Assert.False(new AlertOptions { Sms = new SmsOptions { Url = "http://sms.lan/send" } }.Available(AlertChannel.Sms));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("pl")]
    public void A_webhook_title_for_a_security_alert_names_no_vulnerability(string language)
    {
        var title = WebhookTexts.Title(new WebhookEvent("vulnerability.alert", DateTimeOffset.UnixEpoch,
            new Dictionary<string, object?> { ["priority"] = "immediate", ["change"] = "raised", ["releases"] = 2, ["stage"] = "escalation" }, "/security-alerts/x"), language);
        Assert.False(string.IsNullOrWhiteSpace(title));
        Assert.DoesNotContain("CVE", title, StringComparison.Ordinal);
    }
}
