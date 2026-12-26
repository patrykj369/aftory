// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;
using Aftory.Infrastructure.Notifications;

namespace Aftory.UnitTests;

/// <summary>PSCP-158: where an organisation's mailbox may be, and what the messages about accounts say (docs/106).</summary>
public class MailRulesTests
{
    private static readonly InvitedPerson Jan = new("Jan", "Kowalski", "jan@halvorn.example", "jkowalski");
    private static readonly DateTimeOffset Until = new(2027, 1, 2, 13, 5, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("", "smtp.firma.pl", 587, true)]
    [InlineData("", "smtp.firma.pl", 5432, false)]
    [InlineData("", "smtp.firma.pl", 465, false)]
    [InlineData("smtp.firma.pl", "smtp.firma.pl", 25, true)]
    [InlineData("smtp.firma.pl", "smtp.other.pl", 587, false)]
    [InlineData("*.firma.pl", "smtp.firma.pl", 587, true)]
    [InlineData("*.firma.pl", "smtpfirma.pl", 587, false)]
    [InlineData("relay.lan:1025", "relay.lan", 1025, true)]
    [InlineData("relay.lan:1025", "relay.lan", 587, false)]
    [InlineData("relay.lan", "relay.lan", 1025, false)]
    public void Only_mail_ports_and_the_operators_servers_can_be_entered(string allowed, string host, int port, bool ok) =>
        Assert.Equal(ok, new MailOptions { AllowedHosts = allowed }.Allows(host, port));

    [Fact]
    public void An_invitation_names_the_login_and_says_what_to_do_with_the_link()
    {
        const string link = "https://aftory.example/invite#token=abc";
        var text = MailTexts.Invitation("pl", "Halvorn", Jan, "Anna Nowak", MailTexts.Entry.NewPassword, link, Until);
        Assert.Equal("Zaproszenie do Aftory: Halvorn", text.Subject);
        Assert.Contains("Anna Nowak zaprasza Cię", text.Body, StringComparison.Ordinal);
        Assert.Contains("Twój login: jkowalski", text.Body, StringComparison.Ordinal);
        Assert.Contains("ustaw hasło", text.Body, StringComparison.Ordinal);
        Assert.Contains($"\n{link}\n", text.Body, StringComparison.Ordinal);
        Assert.Contains("2027-01-02 13:05 UTC", text.Body, StringComparison.Ordinal);

        var known = MailTexts.Invitation("en", "Halvorn", Jan, null, MailTexts.Entry.ExistingAccount, link, Until).Body;
        Assert.Contains("sign in with the password you have", known, StringComparison.Ordinal);
        // Where nobody has a password in Aftory, the login of an account in Aftory would only confuse.
        var company = MailTexts.Invitation("en", "Halvorn", Jan, null, MailTexts.Entry.CompanySignIn, link, Until).Body;
        Assert.DoesNotContain("jkowalski", company, StringComparison.Ordinal);
        Assert.Contains("company account", company, StringComparison.Ordinal);
    }
}
