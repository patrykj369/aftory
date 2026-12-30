// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Infrastructure.Identity;
using Microsoft.Extensions.Configuration;

namespace Aftory.UnitTests;

/// <summary>PSCP-156: the settings of the Windows domain, the names people type and the attempts Aftory allows (docs/105 §6).</summary>
public class DomainRulesTests
{
    private static DomainOptions Options(string? name, string? controllers = null) => DomainOptions.From(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Authentication:Domain:Name"] = name, ["Authentication:Domain:Controllers"] = controllers }).Build());

    [Fact]
    public void The_domain_name_alone_is_enough()
    {
        Assert.False(Options("").Enabled);
        Assert.Equal([new DomainController("firma.local", 636)], Options(" Firma.Local. ").Controllers);
        Assert.Equal([new("dc1.firma.local", 636), new("dc2.firma.local", 3269)], Options("firma.local", "ldaps://dc1.firma.local, dc2.firma.local:3269").Controllers);
    }

    [Theory]
    [InlineData("firma local", null)]
    [InlineData("firma.local", "ldap://dc1.firma.local")]
    [InlineData("firma.local", "https://dc1.firma.local")]
    [InlineData("firma.local", "ldaps://dc1.firma.local/dc=firma")]
    public void Anything_that_is_no_domain_or_goes_without_TLS_stops_the_start(string name, string? controllers) =>
        Assert.Throws<InvalidOperationException>(() => Options(name, controllers));

    [Theory]
    [InlineData("jan", "jan@firma.local")]
    [InlineData(" jan@firma.pl ", "jan@firma.pl")]
    [InlineData("FIRMA\\jan", "FIRMA\\jan")]
    [InlineData("A\\B\\jan", null)]
    [InlineData("jan\0", null)]
    [InlineData("  ", null)]
    [InlineData(null, null)]
    public void A_login_reads_the_way_people_write_it_in_Windows(string? typed, string? sent) => Assert.Equal(sent, DomainDirectory.BindName(typed, "firma.local"));

    [Fact]
    public void One_person_has_four_attempts_in_a_quarter_of_an_hour_whichever_way_the_name_is_written()
    {
        var attempts = new DomainAttempts();
        var now = new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
        foreach (var name in new[] { "jan@firma.local", "FIRMA\\Jan", "JAN@firma.pl" })
        {
            Assert.True(attempts.Begin(DomainAttempts.Key(name), now));
        }

        attempts.TakeBack("jan");
        Assert.True(attempts.Begin("jan", now));
        Assert.True(attempts.Begin("jan", now));
        Assert.False(attempts.Begin("jan", now.AddMinutes(14)));
        Assert.True(attempts.Begin("ewa", now));
        Assert.True(attempts.Begin("jan", now.AddMinutes(15)));
        attempts.Succeeded("jan");
        Assert.All(Enumerable.Range(0, DomainAttempts.Limit), _ => Assert.True(attempts.Begin("jan", now.AddMinutes(15))));
    }

    [Fact]
    public void Two_names_the_domain_has_shown_to_be_one_person_share_their_attempts()
    {
        var attempts = new DomainAttempts();
        var now = new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
        attempts.Same(DomainAttempts.Key("jan.kowalski@firma.local"), DomainAttempts.Key("FIRMA\\jkowal"));

        for (var i = 0; i < DomainAttempts.Limit; i++)
        {
            Assert.True(attempts.Begin(i % 2 == 0 ? "jan.kowalski" : "jkowal", now));
        }

        Assert.False(attempts.Begin("jan.kowalski", now));
        Assert.False(attempts.Begin("jkowal", now));
        attempts.Succeeded("jan.kowalski");
        Assert.True(attempts.Begin("jkowal", now));
    }
}
