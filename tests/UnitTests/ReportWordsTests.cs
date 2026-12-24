// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Reflection;
using Aftory.Domain.Campaigns;
using Aftory.Domain.Evidence;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Products;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Reports;

namespace Aftory.UnitTests;

/// <summary>A printed report is read by people: every code Aftory can store has words in both languages (docs/53 §3).</summary>
public class ReportWordsTests
{
    private static IEnumerable<string> Wire<T>() where T : struct, Enum => Enum.GetValues<T>().Select(v => SnakeEnumPublic.ToWire(v));

    private static IEnumerable<string> Constants(Type type) =>
        type.GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!);

    [Fact]
    public void Every_stored_code_has_words_in_both_languages()
    {
        var expected = new Dictionary<string, IEnumerable<string>>
        {
            ["state"] = Wire<InstallationState>(),
            ["gap"] = Constants(typeof(GapReasons)),
            ["campaign"] = Wire<CampaignStatus>(),
            ["task"] = Wire<CampaignTaskType>(),
            ["task_status"] = Wire<CampaignTaskStatus>(),
            ["channel"] = Wire<CommunicationChannel>(),
            ["source"] = Wire<SourceType>(),
            ["validation"] = Wire<EvidenceValidation>(),
            ["environment"] = Wire<InstallationEnvironment>(),
            ["unit"] = Wire<UnitStatus>(),
            ["support"] = Wire<SupportState>(),
            ["update"] = Wire<UpdateState>(),
            ["freshness"] = Wire<Freshness>(),
            ["consistency"] = Wire<Consistency>(),
            ["cadence"] = Wire<ReportCadence>(),
            ["fleet"] = Constants(typeof(FleetReasons)).Concat(Constants(typeof(LifecycleReasons))),
        };

        var missing = expected.SelectMany(g => g.Value.Select(code => $"{g.Key}.{code}")).Where(key => !ReportWords.Codes.ContainsKey(key)).ToList();
        Assert.Empty(missing);
        Assert.All(ReportWords.Codes.Values, w =>
        {
            Assert.False(string.IsNullOrWhiteSpace(w.En));
            Assert.False(string.IsNullOrWhiteSpace(w.Pl));
            Assert.DoesNotContain("_", w.En + w.Pl, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void A_code_without_words_is_printed_as_it_is_and_only_two_languages_exist()
    {
        var pl = new ReportWords("pl");
        Assert.Equal("Podatna", pl.Code("state", "affected"));
        Assert.Equal("brand_new_code", pl.Code("state", "brand_new_code"));
        Assert.Equal("n1: Ostatnia obserwacja wygasła", pl.Gap("n1", "observation_stale"));
        Assert.Equal(("en", "en", "pl", null), (ReportWords.Parse(null), ReportWords.Parse("en"), ReportWords.Parse("pl"), ReportWords.Parse("de")));
        Assert.Equal(("page 1 of 2", "strona 1 z 2"), (new ReportWords("en").PageNumber(1, 2), pl.PageNumber(1, 2)));
        Assert.Equal("2026-12-24 01:10 UTC", ReportWords.Time(new DateTimeOffset(2026, 12, 24, 2, 10, 50, TimeSpan.FromHours(1))));
    }
}
