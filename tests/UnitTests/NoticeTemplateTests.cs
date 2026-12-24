// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Communications;
using Aftory.Infrastructure.Communications;

namespace Aftory.UnitTests;

/// <summary>PSCP-092 (docs/70): the deterministic notice template, per-customer text, text checks and the recipient rules.</summary>
public class NoticeTemplateTests
{
    private static NoticeFacts Facts(string? fix = "2.0.1", DateTimeOffset? due = null, string? summary = "Heap overflow in the parser.", bool followUp = false) =>
        new("CVE-2026-1234", ["GHSA-aaaa-bbbb-cccc", "CVE-2026-1234"], "Mail Gateway", summary, "https://advisories.example/GHSA-aaaa-bbbb-cccc", "critical", 9.8,
            ["1.4.0", "1.5.0"], fix, due, "security@vendor.example", followUp);

    private static RecipientInstallation Inst(string id, string inclusion, params string[] versions) =>
        new(Guid.NewGuid(), id, "production", inclusion == "affected" ? "affected" : "unknown", "r", versions, inclusion);

    private static RecipientCustomer Customer(string name, bool included, params RecipientInstallation[] installations) =>
        new(Guid.NewGuid(), name.ToLowerInvariant(), name, included, included ? Notices.CustomerReason(installations) : "resolved_by_evidence", null, installations,
            [new RecipientContact(Guid.NewGuid(), "Desk", "security", "en", "d…@x.test")], null);

    [Fact]
    public void The_template_says_only_what_the_facts_give_in_both_languages()
    {
        var content = Notices.Render(Facts(due: new DateTimeOffset(2027, 1, 15, 0, 0, 0, TimeSpan.Zero)));

        Assert.Equal("Security notice: CVE-2026-1234 in Mail Gateway", content.En.Subject);
        Assert.Equal("Komunikat bezpieczeństwa: CVE-2026-1234 w Mail Gateway", content.Pl.Subject);
        Assert.Contains("(also known as GHSA-aaaa-bbbb-cccc)", content.En.Body, StringComparison.Ordinal);
        Assert.Contains("critical, CVSS 9.8", content.En.Body, StringComparison.Ordinal);
        Assert.Contains("Source: https://advisories.example/GHSA-aaaa-bbbb-cccc", content.En.Body, StringComparison.Ordinal);
        Assert.Contains("1.4.0, 1.5.0", content.En.Body, StringComparison.Ordinal);
        Assert.Contains("Fix: version 2.0.1 contains a verified fix.", content.En.Body, StringComparison.Ordinal);
        Assert.Contains("update to version 2.0.1 by 2027-01-15", content.En.Body, StringComparison.Ordinal);
        Assert.Contains("aktualizacja do wersji 2.0.1 do 2027-01-15", content.Pl.Body, StringComparison.Ordinal);
        Assert.Contains("security@vendor.example", content.Pl.Body, StringComparison.Ordinal);
        Assert.Contains(Notices.InstallationsPlaceholder, content.En.Body, StringComparison.Ordinal);
        Assert.Contains(Notices.CustomerPlaceholder, content.Pl.Body, StringComparison.Ordinal);
        Assert.Null(Notices.Problem(content.En));
        Assert.Null(Notices.Problem(content.Pl));
        Assert.Equal(content, Notices.Render(Facts(due: new DateTimeOffset(2027, 1, 15, 0, 0, 0, TimeSpan.Zero))));
    }

    [Fact]
    public void Without_a_verified_fix_date_or_description_nothing_is_invented()
    {
        var facts = Facts(fix: null, summary: null) with { Severity = null, CvssScore = null, SourceUrl = null, AffectedVersions = [], ReplyTo = null };
        var en = Notices.Render("en", facts);
        var pl = Notices.Render("pl", facts);

        Assert.Contains("there is no verified fix yet", en.Body, StringComparison.Ordinal);
        Assert.Contains("the source gives no description.", en.Body, StringComparison.Ordinal);
        Assert.Contains("the source gives no severity.", en.Body, StringComparison.Ordinal);
        Assert.Contains("still being established.", en.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("Source:", en.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("Target date", en.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("http", en.Body, StringComparison.Ordinal);
        Assert.Contains("Questions: reply to this message.", en.Body, StringComparison.Ordinal);
        Assert.Contains("nie ma jeszcze zweryfikowanej poprawki", pl.Body, StringComparison.Ordinal);
        // No advisory at all: nothing is said about a source, and the rest of the text stays.
        var none = Notices.Render("en", facts with { HasSource = false }).Body;
        Assert.DoesNotContain("the source", none, StringComparison.Ordinal);
        Assert.Contains("in Mail Gateway.", none, StringComparison.Ordinal);
        Assert.StartsWith("Security notice update:", Notices.Render("en", facts with { FollowUp = true }).Subject, StringComparison.Ordinal);
    }

    [Fact]
    public void A_customer_reads_only_its_own_installations_that_need_action()
    {
        var text = Notices.Render("en", Facts());
        var acme = Customer("Acme", true, Inst("acme-prod", "affected", "1.4.0"), Inst("acme-test", "to_verify"), Inst("acme-dr", "evidence_fixed", "2.0.1"));
        var personal = Notices.Personalise(text, acme, "en");

        Assert.Contains("Hello Acme,", personal.Body, StringComparison.Ordinal);
        Assert.Contains("- acme-prod (production): version 1.4.0; affected", personal.Body, StringComparison.Ordinal);
        Assert.Contains("- acme-test (production): version not known; we have no current information", personal.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("acme-dr", personal.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("{{", personal.Body, StringComparison.Ordinal);
        var pl = Notices.Personalise(Notices.Render("pl", Facts()), acme, "pl");
        Assert.Contains("- acme-prod (produkcja): wersja 1.4.0; podatna", pl.Body, StringComparison.Ordinal);
        Assert.Contains("- acme-test (produkcja): wersja nieznana;", pl.Body, StringComparison.Ordinal);
        // Two nodes with two builds: both are named, and the severity of a Polish text is a Polish word.
        var mixed = Customer("Acme", true, Inst("acme-prod", "affected", "1.4.0", "1.4.1"));
        Assert.Contains("(production): versions 1.4.0, 1.4.1; affected", Notices.Personalise(text, mixed, "en").Body, StringComparison.Ordinal);
        Assert.Contains("(produkcja): wersje 1.4.0, 1.4.1; podatna", Notices.Personalise(Notices.Render("pl", Facts()), mixed, "pl").Body, StringComparison.Ordinal);
        Assert.Contains("Waga według źródła: wysoka", Notices.Render("pl", Facts() with { Severity = "high" }).Body, StringComparison.Ordinal);
        Assert.Contains("Severity from the source: high", Notices.Render("en", Facts() with { Severity = "high" }).Body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "body", "required")]
    [InlineData("Line\nbreak", "body", "one line")]
    [InlineData("Subject", "Hello {{name}}", "Unknown placeholder {{name}}")]
    [InlineData("About {{installations}}", "body", "belongs in the body")]
    public void Text_problems_are_named(string subject, string body, string expected) =>
        Assert.Contains(expected, Notices.Problem(new NoticeText(subject, body)), StringComparison.Ordinal);

    [Theory]
    [InlineData("affected", false, "affected")]
    [InlineData("fixed", true, "evidence_fixed")]
    [InlineData("not_affected", false, "evidence_not_affected")]
    [InlineData("out_of_scope", false, "out_of_scope")]
    [InlineData("unknown", true, "potentially_affected")]
    [InlineData("partial", false, "to_verify")]
    [InlineData("stale", false, "to_verify")]
    public void Missing_data_never_leaves_an_installation_out(string state, bool matched, string expected) =>
        Assert.Equal(expected, Notices.Inclusion(state, matched));

    [Fact]
    public void A_persons_decision_wins_and_changes_the_fingerprint()
    {
        var affected = Customer("Acme", true, Inst("a", "affected"));
        var fixedOne = Customer("Fixed", false, Inst("f", "evidence_fixed"));
        var before = new RecipientList([affected, fixedOne], false);
        var applied = Notices.Apply([affected, fixedOne],
            new RecipientOverrides([new CustomerOverride(affected.CustomerId, "Asked to be called instead.")], [new CustomerOverride(fixedOne.CustomerId, "Wants a copy.")]));

        Assert.Equal(("excluded_by_person", false, "Asked to be called instead."), (applied[0].Reason, applied[0].Included, applied[0].Note));
        Assert.Equal(("added_by_person", true), (applied[1].Reason, applied[1].Included));
        var after = new RecipientList(applied, false);
        Assert.NotEqual(Notices.Fingerprint(before), Notices.Fingerprint(after));
        Assert.Equal(Notices.Fingerprint(before), Notices.Fingerprint(new RecipientList([fixedOne, affected], false)));
        Assert.NotEqual(Notices.Fingerprint(before), Notices.Fingerprint(before with { Truncated = true }));
        Assert.True(Notices.Widens(after, before));
        Assert.False(Notices.Widens(new RecipientList([affected with { Included = false }, fixedOne], false), before));
    }

    [Fact]
    public void A_changed_contact_or_state_kind_changes_the_fingerprint()
    {
        var c = Customer("Acme", true, Inst("a", "to_verify"));
        var list = new RecipientList([c], false);
        var language = new RecipientList([c with { Contacts = [c.Contacts[0] with { Language = "pl" }] }], false);
        var affectedNow = new RecipientList([c with { Installations = [c.Installations[0] with { Inclusion = "affected" }] }], false);

        Assert.NotEqual(Notices.Fingerprint(list), Notices.Fingerprint(language));
        Assert.NotEqual(Notices.Fingerprint(list), Notices.Fingerprint(affectedNow));
        Assert.Equal(1, list.Deliverable);
    }

    [Theory]
    [InlineData("security@Customer.Example", "security@customer.example")]
    [InlineData(" desk@x.test ", "desk@x.test")]
    [InlineData("Desk <desk@x.test>", null)]
    [InlineData("a@x.test, b@x.test", null)]
    [InlineData("a@x.test\r\nBcc: b@x.test", null)]
    [InlineData("nobody", null)]
    [InlineData("a@localhost", null)]
    public void Contact_addresses_are_one_plain_address(string input, string? expected) => Assert.Equal(expected, CustomerContacts.Normalise(input));

    [Fact]
    public void The_hint_keeps_the_first_letter_and_the_domain() => Assert.Equal("s…@customer.example", CustomerContacts.Hint("security@customer.example"));
}
