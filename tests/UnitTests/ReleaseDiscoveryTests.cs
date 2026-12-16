// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Evidence;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Products;

namespace Aftory.UnitTests;

/// <summary>PSCP-064: what makes two field builds the same, and which registered release is closest to an unknown one.</summary>
public class ReleaseDiscoveryTests
{
    private static readonly Guid App = Guid.Parse("738130f5-8c77-4071-a2b4-4e5e7ce4dc6f");
    private static readonly Guid Lib = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly Guid Other = Guid.Parse("99999999-2222-3333-4444-555555555555");

    private static ObservedArtifact A(string name, Guid? mvid, string? digest = null, bool changed = false) => new(name, mvid, digest, changed);

    [Fact]
    public void The_fingerprint_ignores_order_case_and_digest_noise_where_an_mvid_decides()
    {
        var one = ReleaseDiscovery.Fingerprint([A("LabApp.dll", App, "aa"), A("Lib.dll", Lib, "bb"), A("appsettings.json", null, "CC")]);
        var two = ReleaseDiscovery.Fingerprint([A("appsettings.json", null, "cc"), A("lib.DLL", Lib, "other"), A("LabApp.dll", App, "aa", changed: true)]);
        Assert.Equal(one, two);
        Assert.Matches("^[0-9a-f]{64}$", one);
    }

    [Fact]
    public void Another_mvid_or_another_file_is_another_build()
    {
        var baseline = ReleaseDiscovery.Fingerprint([A("LabApp.dll", App), A("Lib.dll", Lib)]);
        Assert.NotEqual(baseline, ReleaseDiscovery.Fingerprint([A("LabApp.dll", Other), A("Lib.dll", Lib)]));
        Assert.NotEqual(baseline, ReleaseDiscovery.Fingerprint([A("LabApp.dll", App), A("Lib.dll", Lib), A("Extra.dll", Other)]));
        Assert.NotEqual(ReleaseDiscovery.Fingerprint([A("data.bin", null, "aa")]), ReleaseDiscovery.Fingerprint([A("data.bin", null, "ab")]));
    }

    [Fact]
    public void The_closest_release_is_the_one_with_the_largest_share_of_its_artifacts_present()
    {
        ObservedArtifact[] seen = [A("LabApp.dll", Other, "x"), A("Lib.dll", Lib, "y"), A("data.bin", null, "dd")];
        var b101 = new ReleaseCandidate(Guid.NewGuid(), "b101", [new("LabApp.dll", App, "1"), new("Lib.dll", Lib, "y"), new("data.bin", null, "dd")]);
        var b102 = new ReleaseCandidate(Guid.NewGuid(), "b102", [new("LabApp.dll", App, "1"), new("Lib.dll", Lib, "y"), new("data.bin", null, "ee"), new("New.dll", Other, "z")]);
        var unrelated = new ReleaseCandidate(Guid.NewGuid(), "x1", [new("Else.dll", Guid.NewGuid(), "q")]);

        var closest = ReleaseDiscovery.Closest(seen, [b102, unrelated, b101]);
        Assert.NotNull(closest);
        Assert.Equal(("b101", 2, 3), (closest.ReleaseExternalId, closest.Matching, closest.Total));
        Assert.Equal(["LabApp.dll"], closest.Differing);
        Assert.Null(ReleaseDiscovery.Closest(seen, [unrelated]));
    }

    [Fact]
    public void The_installed_base_kind_is_a_source_kind_but_not_evidence()
    {
        Assert.True(EvidenceKinds.IsKnown(EvidenceKinds.InstalledBase));
        Assert.False(EvidenceKinds.IsEvidence(EvidenceKinds.InstalledBase));
        Assert.All(EvidenceKinds.All.Where(k => k != EvidenceKinds.InstalledBase), k => Assert.True(EvidenceKinds.IsEvidence(k)));
    }
}
