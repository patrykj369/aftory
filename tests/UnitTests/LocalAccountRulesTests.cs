// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;
using Aftory.Infrastructure.Identity;
using Microsoft.Extensions.Configuration;

namespace Aftory.UnitTests;

/// <summary>PSCP-155: what a password must be, when an account waits, and when local accounts are on.</summary>
public class LocalAccountRulesTests
{
    [Theory]
    [InlineData("zielony rower stoi w kuchni")]
    [InlineData("correct horse battery staple")]
    [InlineData("Tr0ubadour&3 kociaki")]
    [InlineData("8f2c-91be-77da-0e34")]
    [InlineData("password managers are useful")]
    [InlineData("Źdźbło i żółw nad Wisłą")]
    public void A_long_password_of_its_own_is_fine(string password) =>
        Assert.Null(PasswordRules.Check(password, "anna.nowak@halvorn.example", "Anna Nowak"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Tr0ub4dor&3")]
    [InlineData("czternascie 14")]
    public void Fewer_than_fifteen_characters_are_too_short(string? password) => Assert.Equal(PasswordProblem.TooShort, PasswordRules.Check(password));

    [Fact]
    public void There_is_an_upper_limit_so_hashing_stays_bounded()
    {
        var phrase = string.Concat(Enumerable.Range(0, 60).Select(i => $"słowo{i} "));

        Assert.Equal(PasswordProblem.TooLong, PasswordRules.Check(phrase));
    }

    [Theory]
    [InlineData("aaaaaaaaaaaaaaaaaaaa")]
    [InlineData("abc1abc1abc1abc1")]
    [InlineData("123456789012345")]
    [InlineData("987654321098765")]
    [InlineData("qwertyuiopasdfghjkl")]
    [InlineData("password123456789")]
    [InlineData("P@ssw0rd!P@ssw0rd?")]
    [InlineData("Haslo-Haslo-Haslo!")]
    [InlineData("Hasło-Hasło-Hasło!")]
    [InlineData("Welcome to Aftory 2026!")]
    [InlineData("AftoryAdmin2026!!")]
    [InlineData("AnnaNowak-2026-12")]
    [InlineData("anna.nowak@halvorn.example")]
    [InlineData("2026-12-26 11:18:13")]
    public void Obvious_passwords_are_refused_whatever_their_length(string password) =>
        Assert.Equal(PasswordProblem.Guessable, PasswordRules.Check(password, "anna.nowak@halvorn.example", "Anna Nowak"));

    [Fact]
    public void Waiting_starts_at_the_fifth_failure_and_stays_within_a_quarter_of_an_hour()
    {
        Assert.Null(LocalAccount.WaitAfter(4));
        Assert.Equal(TimeSpan.FromMinutes(1), LocalAccount.WaitAfter(5));
        Assert.Equal(TimeSpan.FromMinutes(2), LocalAccount.WaitAfter(6));
        Assert.Equal(TimeSpan.FromMinutes(15), LocalAccount.WaitAfter(9));
        Assert.Equal(TimeSpan.FromMinutes(15), LocalAccount.WaitAfter(99));
    }

    [Theory]
    [InlineData(" Anna@Halvorn.Example ", "anna@halvorn.example")]
    [InlineData(" J.Kowalski-2 ", "j.kowalski-2")]
    [InlineData("a", null)]
    [InlineData(".anna", null)]
    [InlineData("łukasz", null)]
    [InlineData("anna nowak", null)]
    [InlineData("FIRMA\\jan", null)]
    [InlineData("anna@", null)]
    [InlineData("@halvorn.example", null)]
    [InlineData("a@b@c", null)]
    [InlineData("anna nowak@halvorn.example", null)]
    [InlineData(null, null)]
    public void A_login_is_an_email_address_or_a_short_name_in_lower_case(string? login, string? expected) => Assert.Equal(expected, LocalAccount.NormaliseLogin(login));

    [Theory]
    [InlineData(null, null, true)]
    [InlineData("", "", true)]
    [InlineData("https://idp.example", null, false)]
    [InlineData("https://idp.example", "", false)]
    [InlineData("https://idp.example", "true", true)]
    [InlineData(null, "false", false)]
    public void Local_accounts_are_on_by_default_only_without_an_identity_provider(string? authority, string? enabled, bool expected)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:Oidc:Authority"] = authority,
            ["Authentication:Oidc:ClientId"] = "aftory",
            ["Authentication:Local:Enabled"] = enabled,
        }).Build();

        Assert.Equal(expected, LocalAccountOptions.From(configuration).Enabled);
    }

    [Fact]
    public void An_invited_person_has_both_names_an_address_and_a_login()
    {
        var (person, _) = InvitedPerson.From(" Jan ", "Kowalski", "Jan@Halvorn.Example", null);
        Assert.Equal(new InvitedPerson("Jan", "Kowalski", "jan@halvorn.example", "jan@halvorn.example"), person);
        Assert.Equal("Jan Kowalski", person!.DisplayName);
        Assert.Equal("jkowalski", InvitedPerson.From("Jan", "Kowalski", "jan@halvorn.example", "JKowalski").Person!.Login);

        Assert.Equal("firstName", InvitedPerson.From(" ", "Kowalski", "jan@halvorn.example", null).Wrong);
        Assert.Equal("lastName", InvitedPerson.From("Jan", "Kowalski\r\nBcc: x", "jan@halvorn.example", null).Wrong);
        Assert.Equal("email", InvitedPerson.From("Jan", "Kowalski", "jan", null).Wrong);
        Assert.Equal("login", InvitedPerson.From("Jan", "Kowalski", "jan@halvorn.example", "jan kowalski").Wrong);
    }
}
