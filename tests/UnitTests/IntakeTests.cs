// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Intake;
using Aftory.Domain.Notifications;
using Aftory.Infrastructure.Intake;

namespace Aftory.UnitTests;

/// <summary>Vulnerability reports (PSCP-099, docs/81): answer times, security.txt (RFC 9116), the policy template and text from outside.</summary>
public class IntakeTests
{
    private static readonly DateTimeOffset Received = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private static VulnerabilityReport Report(bool contact = true) => new()
    {
        Id = Guid.CreateVersion7(),
        Reference = "VR-23456789",
        Channel = ReportChannel.Email,
        Title = "Lab",
        Description = "Lab",
        ContactGiven = contact,
        ReceivedAt = Received,
        AcknowledgeBy = Received.AddDays(5),
        DecideBy = Received.AddDays(30),
    };

    private static ReportStep Step(ReportStepType type, DateTimeOffset at) => new() { Id = Guid.CreateVersion7(), Type = type, OccurredAt = at, RecordedAt = at };

    [Fact]
    public void A_new_report_waits_for_an_acknowledgement_and_a_decision()
    {
        var clock = ReportClocks.Compute(Report(), [], Received.AddDays(1));

        Assert.Equal(ReportStatus.New, clock.Status);
        Assert.Equal((AnswerState.Due, AnswerState.Due), (clock.Acknowledgement.State, clock.Decision.State));
        Assert.Equal(Received.AddDays(5), clock.NextDueAt);
        Assert.True(clock.IsOpen);

        var late = ReportClocks.Compute(Report(), [], Received.AddDays(5).AddSeconds(1));
        Assert.Equal((AnswerState.Overdue, AnswerState.Due), (late.Acknowledgement.State, late.Decision.State));
        Assert.Equal(AnswerState.Due, ReportClocks.Compute(Report(), [], Received.AddDays(5)).Acknowledgement.State);
    }

    [Fact]
    public void Without_a_contact_nobody_can_be_answered_and_only_the_decision_is_due()
    {
        var clock = ReportClocks.Compute(Report(contact: false), [], Received.AddDays(6));

        Assert.Equal(AnswerState.NoContact, clock.Acknowledgement.State);
        Assert.Equal(Received.AddDays(30), clock.NextDueAt);
    }

    [Fact]
    public void Any_message_to_the_reporter_acknowledges_and_the_first_decision_counts_for_its_time()
    {
        ReportStep[] steps = [Step(ReportStepType.MoreInfoRequested, Received.AddDays(2)), Step(ReportStepType.Rejected, Received.AddDays(10)),
            Step(ReportStepType.Accepted, Received.AddDays(40))];
        var clock = ReportClocks.Compute(Report(), steps, Received.AddDays(41));

        Assert.Equal(ReportStatus.Accepted, clock.Status);
        Assert.Equal((AnswerState.DoneOnTime, AnswerState.DoneOnTime), (clock.Acknowledgement.State, clock.Decision.State));
        Assert.Equal(Received.AddDays(10), clock.Decision.DoneAt);
        Assert.Null(clock.NextDueAt);
        Assert.Null(clock.ReporterInformedAt);
        Assert.Equal(ReportStatus.InReview, ReportClocks.Compute(Report(), steps[..1], Received.AddDays(3)).Status);

        // The same steps in another order give the same clock.
        Assert.Equal(clock, ReportClocks.Compute(Report(), steps.Reverse(), Received.AddDays(41)));
    }

    [Fact]
    public void The_reporter_is_informed_only_by_a_message_after_the_latest_decision()
    {
        ReportStep[] before = [Step(ReportStepType.ReporterInformed, Received.AddDays(1)), Step(ReportStepType.Accepted, Received.AddDays(2))];
        Assert.Null(ReportClocks.Compute(Report(), before, Received.AddDays(3)).ReporterInformedAt);

        var after = ReportClocks.Compute(Report(), [.. before, Step(ReportStepType.ReporterInformed, Received.AddDays(3)), Step(ReportStepType.Closed, Received.AddDays(4))],
            Received.AddDays(50));
        Assert.Equal(Received.AddDays(3), after.ReporterInformedAt);
        Assert.Equal(Received.AddDays(4), after.ClosedAt);
        Assert.False(after.IsOpen);
        Assert.Null(after.NextDueAt);
    }

    [Theory]
    [InlineData("security@example.com", "mailto:security@example.com")]
    [InlineData(" mailto:security@example.com ", "mailto:security@example.com")]
    [InlineData("+48-22-555-01-00", "tel:+48-22-555-01-00")]
    [InlineData("tel:+48225550100", "tel:+48225550100")]
    [InlineData("https://example.com/security", "https://example.com/security")]
    [InlineData("http://example.com/security", null)]
    [InlineData("https://user:pw@example.com/", null)]
    [InlineData("security@example.com\nPolicy: https://evil.example", null)]
    [InlineData("security@example.com?bcc=x@evil.example", null)]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("22 555 01 00", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void A_contact_is_an_email_a_phone_number_or_an_https_address(string? value, string? expected) =>
        Assert.Equal(expected, DisclosureContacts.Normalise(value));

    [Fact]
    public void Security_txt_follows_rfc_9116()
    {
        var settings = new IntakeSettings
        {
            Contacts = ["mailto:security@example.com", "tel:+48225550100"],
            SecurityTxtExpiresAt = new DateTimeOffset(2027, 6, 1, 2, 0, 0, TimeSpan.FromHours(2)),
            Languages = ["pl", "en"],
            PolicyUrl = "https://example.com/security/policy",
            CanonicalUrl = "https://example.com/.well-known/security.txt",
            EncryptionUrl = "https://example.com/key.asc",
            AcknowledgmentsUrl = "https://example.com/thanks",
        };

        Assert.Equal("""
            Contact: mailto:security@example.com
            Contact: tel:+48225550100
            Contact: https://aftory.example.com/report/abc
            Expires: 2027-06-01T00:00:00Z
            Encryption: https://example.com/key.asc
            Acknowledgments: https://example.com/thanks
            Preferred-Languages: pl, en
            Canonical: https://example.com/.well-known/security.txt
            Policy: https://example.com/security/policy

            """.ReplaceLineEndings("\n"), SecurityTxt.Render(settings, "https://aftory.example.com/report/abc"));

        // A form on plain http or without a public address is no valid Contact, so the file leaves it out.
        Assert.DoesNotContain("report", SecurityTxt.Render(settings, "http://aftory.lan/report/abc"), StringComparison.Ordinal);
        Assert.DoesNotContain("report", SecurityTxt.Render(settings, "/report/abc"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("pl", "w ciągu 1 dnia", "w ciągu 21 dni")]
    [InlineData("en", "within 1 day.", "within 21 days.")]
    public void The_policy_template_carries_the_organisations_contacts_and_times(string language, string acknowledge, string decide)
    {
        var settings = new IntakeSettings { Contacts = ["mailto:security@example.com"], AcknowledgeDays = 1, DecisionDays = 21 };

        var policy = DisclosurePolicy.Render("Lab <b>[Vendor]</b>", settings, null, language);

        Assert.Contains("- security@example.com", policy, StringComparison.Ordinal);
        Assert.Contains(acknowledge, policy, StringComparison.Ordinal);
        Assert.Contains(decide, policy, StringComparison.Ordinal);
        Assert.DoesNotContain("<b>", policy, StringComparison.Ordinal);
        Assert.DoesNotContain('{', policy);
        // Aftory promises nothing for the organisation: legal and personal data parts stay open for it to write.
        Assert.True(policy.Count(c => c == '[') >= 6);
    }

    [Fact]
    public void Text_from_outside_keeps_its_lines_and_loses_hidden_characters()
    {
        Assert.Equal("a\nb\tc", VulnerabilityReports.Clean(" a\r\nb\tc\0\u0007 ", lines: true));
        Assert.Equal("a b", VulnerabilityReports.Clean("a\nb"));
        Assert.Equal("evil.exe", VulnerabilityReports.Clean("evil\u202E.\u2066exe"));
        Assert.Equal("<script>alert(1)</script>", VulnerabilityReports.Clean("<script>alert(1)</script>"));
        Assert.Null(VulnerabilityReports.Clean("\0 \u200E"));
        Assert.Null(VulnerabilityReports.Clean(null));
    }

    [Fact]
    public void A_new_report_is_a_reminder_and_a_late_answer_clears()
    {
        Assert.True(WebhookAlerts.IsReminder(WebhookAlerts.ReportReceived));
        Assert.True(WebhookAlerts.IsReminder(WebhookAlerts.SecurityTxtExpiring));
        Assert.False(WebhookAlerts.IsReminder(WebhookAlerts.ReportAnswerOverdue));
    }
}
