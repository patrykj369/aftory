// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text;
using System.Text.Json.Nodes;
using Aftory.Domain.Evidence;
using Aftory.Infrastructure.Evidence;

namespace Aftory.UnitTests;

/// <summary>Release recognition v1 on the lab's real builds and measurements (FR-042/043, T-EV-01–03, lab/README.md).</summary>
public class ReleaseRecognitionTests
{
    private static readonly IngestEventValidator Validator = new();

    private static string Fixture(string dir, string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", dir, name));

    private static readonly IReadOnlyList<ReleaseCandidate> LabReleases = [.. new[] { "lab-app-b101", "lab-app-b102", "lab-app-b103" }.Select(Release)];

    private static ReleaseCandidate Release(string externalId)
    {
        var doc = JsonNode.Parse(Fixture("releases", $"{externalId}.json"))!;
        return new ReleaseCandidate(Guid.NewGuid(), externalId, [.. doc["artifacts"]!.AsArray().Select(a => new ReleaseArtifactIdentity(
            a!["name"]!.GetValue<string>(), a["mvid"] is { } m ? Guid.Parse(m.GetValue<string>()) : null, a["digest"]!.GetValue<string>()))]);
    }

    private static async Task<IngestEvent> Event(string dir, string name) =>
        (await Validator.ParseAsync(Encoding.UTF8.GetBytes(Fixture(dir, name)), CancellationToken.None)).Event!;

    private static async Task<RecognitionResult> Recognise(string dir, string name)
    {
        var evt = await Event(dir, name);
        return ReleaseRecognition.Recognise(evt.Kind, evt.Artifacts, LabReleases, evt.ClaimedReleaseExternalId);
    }

    [Theory]
    [InlineData("a1.json", "lab-app-b102")]
    [InlineData("b1.json", "lab-app-b102")]
    [InlineData("b2.json", "lab-app-b101")]
    [InlineData("c1.json", "lab-app-b103")] // labelled 1.4.1 like b102, but a different build (T-REG-01)
    public async Task Lab_measurements_are_recognised_as_in_the_spike(string node, string release)
    {
        var result = await Recognise("lab-events", node);

        Assert.Equal((RecognitionStatus.Recognised, release, EvidenceQuality.VerifiedObservation), (result.Status, result.Release!.ExternalId, result.Quality));
        Assert.Equal([RecognitionReasons.AllArtifactsMatch], result.Reasons);
    }

    [Fact]
    public async Task A_file_swapped_without_restart_keeps_the_running_release_but_needs_review()
    {
        var result = await Recognise("lab-swap-1", "a1.json");

        Assert.Equal((RecognitionStatus.Recognised, "lab-app-b102", EvidenceQuality.ReviewRequired), (result.Status, result.Release!.ExternalId, result.Quality));
        Assert.Contains(RecognitionReasons.DiskChangedSinceStartup, result.Reasons);
        Assert.Equal(["LabApp.dll"], result.FlaggedArtifacts);
    }

    [Fact]
    public async Task A_mix_of_files_after_restart_matches_no_release()
    {
        var result = await Recognise("lab-swap-2", "a1.json");

        Assert.Equal((RecognitionStatus.Unknown, EvidenceQuality.Unverified), (result.Status, result.Quality));
        Assert.Null(result.Release);
        Assert.Equal([RecognitionReasons.NoReleaseMatches], result.Reasons);
    }

    [Fact]
    public async Task Disk_hashes_alone_do_not_identify_a_running_release()
    {
        // T-EV-03: the right files on disk, but no MVIDs from a running process.
        var evt = await Event("lab-events", "a1.json");
        var hashesOnly = evt.Artifacts.Select(a => a with { Mvid = null }).ToList();

        var result = ReleaseRecognition.Recognise(evt.Kind, hashesOnly, LabReleases, null);

        Assert.Equal(RecognitionStatus.Unknown, result.Status);
        Assert.Equal(EvidenceQuality.Unverified, result.Quality);
    }

    [Fact]
    public async Task A_missing_artifact_rules_the_release_out()
    {
        var evt = await Event("lab-events", "a1.json");

        var result = ReleaseRecognition.Recognise(evt.Kind, [.. evt.Artifacts.Where(a => a.Name != "Newtonsoft.Json.dll")], LabReleases, null);

        Assert.Equal(RecognitionStatus.Unknown, result.Status);
    }

    [Fact]
    public async Task Same_mvid_with_other_bytes_needs_review_and_an_unreadable_digest_is_only_noted()
    {
        var evt = await Event("lab-events", "a1.json");
        var patched = evt.Artifacts.Select(a => a.Name == "LabApp.dll" ? a with { Digest = new string('f', 64) } : a with { Digest = null }).ToList();

        var result = ReleaseRecognition.Recognise(evt.Kind, patched, LabReleases, null);

        Assert.Equal((RecognitionStatus.Recognised, EvidenceQuality.ReviewRequired), (result.Status, result.Quality));
        Assert.Contains(RecognitionReasons.DigestDiffersFromRelease, result.Reasons);
        Assert.Contains(RecognitionReasons.DigestUnreadable, result.Reasons);
        Assert.Equal(["LabApp.dll"], result.FlaggedArtifacts);
    }

    [Fact]
    public async Task The_claimed_release_is_reported_but_never_decides()
    {
        var evt = await Event("lab-events", "c1.json");

        var result = ReleaseRecognition.Recognise(evt.Kind, evt.Artifacts, LabReleases, "lab-app-b102");

        Assert.Equal("lab-app-b103", result.Release!.ExternalId);
        Assert.Contains(RecognitionReasons.ClaimedReleaseDiffers, result.Reasons);
        Assert.Equal(EvidenceQuality.VerifiedObservation, result.Quality);
    }

    [Fact]
    public async Task An_offline_report_is_recognised_but_stays_unverified()
    {
        var evt = await Event("lab-events", "a1.json");

        var result = ReleaseRecognition.Recognise(EvidenceKinds.OfflineRuntime, evt.Artifacts, LabReleases, null);

        Assert.Equal((RecognitionStatus.Recognised, EvidenceQuality.Unverified), (result.Status, result.Quality));
        Assert.Contains(RecognitionReasons.OfflineNotAuthorised, result.Reasons);
    }

    [Theory]
    [InlineData("ingest-download.json")]
    [InlineData("ingest-manual.json")]
    [InlineData("ingest-pipeline-deployment.json")]
    [InlineData("ingest-change-rollback.json")]
    public async Task Downloads_declarations_pipelines_and_changes_are_never_evidence_of_the_running_state(string fixture)
    {
        // T-EV-01
        var result = await Recognise("events", fixture);

        Assert.Equal((RecognitionStatus.NotApplicable, EvidenceQuality.NotEvidence), (result.Status, result.Quality));
        Assert.Equal([RecognitionReasons.KindCannotConfirmRuntime], result.Reasons);
    }

    [Fact]
    public void A_release_contained_in_a_larger_matching_release_loses_to_it_and_unrelated_matches_are_ambiguous()
    {
        var a = new ReleaseArtifactIdentity("App.dll", Guid.NewGuid(), new string('1', 64));
        var b = new ReleaseArtifactIdentity("Lib.dll", Guid.NewGuid(), new string('2', 64));
        var c = new ReleaseArtifactIdentity("Other.dll", Guid.NewGuid(), new string('3', 64));
        var small = new ReleaseCandidate(Guid.NewGuid(), "small", [a]);
        var large = new ReleaseCandidate(Guid.NewGuid(), "large", [a, b]);
        var other = new ReleaseCandidate(Guid.NewGuid(), "other", [c]);
        var loaded = new[] { a, b, c }.Select(x => new ObservedArtifact(x.Name, x.Mvid, x.Digest, false)).ToList();

        var nested = ReleaseRecognition.Recognise(EvidenceKinds.Runtime, loaded, [small, large], null);
        var unrelated = ReleaseRecognition.Recognise(EvidenceKinds.Runtime, loaded, [large, other], null);

        Assert.Equal("large", nested.Release!.ExternalId);
        Assert.Equal((RecognitionStatus.Ambiguous, EvidenceQuality.Unverified), (unrelated.Status, unrelated.Quality));
    }
}
