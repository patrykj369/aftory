// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Infrastructure.Planning;

namespace Aftory.UnitTests;

/// <summary>A drill calls a release clear only when that is known (PSCP-145, docs/100).</summary>
public class DrillTests
{
    [Theory]
    [InlineData(null, null, "clear")]
    [InlineData("13.0.1", null, "hit")]
    [InlineData("12.0.3", "13.0.1", "hit")]
    [InlineData("13.0.1", "13.0.1", "clear")]
    [InlineData("13.0.1,12.0.3", "13.0.1", "hit")]
    [InlineData("?", "13.0.1", "undecided")]
    [InlineData("?", null, "hit")]
    [InlineData("not-a-version", "13.0.1", "undecided")]
    public void A_release_is_judged_by_the_versions_it_ships(string? versions, string? fixedIn, string expected)
    {
        var shipped = versions is null ? [] : versions.Split(',').Select(v => v == "?" ? null : v).ToArray();
        Assert.Equal(expected, Drills.Verdict(new DrillQuestion("NuGet", "Newtonsoft.Json", null, fixedIn), shipped));
    }

    [Fact]
    public void Versions_before_the_first_affected_one_are_clear()
        => Assert.Equal("clear", Drills.Verdict(new DrillQuestion("NuGet", "Newtonsoft.Json", "13.0.0", null), ["12.0.3"]));
}
