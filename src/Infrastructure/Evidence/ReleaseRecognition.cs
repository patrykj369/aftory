// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Evidence;

namespace Aftory.Infrastructure.Evidence;

/// <summary>
/// One artifact as a runtime observation reports it. <c>Loaded</c> is false when the sender says the process had not loaded
/// the file; recognition does not look at it.
/// </summary>
public sealed record ObservedArtifact(string Name, Guid? Mvid, string? Digest, bool DiskChangedSinceStartup, bool Loaded = true);

/// <summary>One artifact of a registered release.</summary>
public sealed record ReleaseArtifactIdentity(string Name, Guid? Mvid, string Digest);

public sealed record ReleaseCandidate(Guid ReleaseId, string ExternalId, IReadOnlyList<ReleaseArtifactIdentity> Artifacts);

public sealed record RecognitionResult(
    RecognitionStatus Status,
    ReleaseCandidate? Release,
    EvidenceQuality Quality,
    IReadOnlyList<string> Reasons,
    IReadOnlyList<string> FlaggedArtifacts);

/// <summary>
/// Release recognition v1 (FR-042, FR-043, lab/README.md conclusions 1, 3, 4 and 7). A release runs on a node only when
/// every artifact of that release is loaded with its identity: the MVID for .NET assemblies (unchanged by swapping the
/// file under a running process), the SHA-256 for anything without one. Extra loaded files do not matter; a missing or
/// different one rules the release out. The version label and the sender's claimed release are never used to decide.
/// Deterministic: the same observation and the same releases give the same result.
/// </summary>
public static class ReleaseRecognition
{
    public const string Algorithm = "release-recognition-v1";

    /// <remarks>
    /// <c>signedOffline</c>: an offline-runtime report whose signature by a registered key verified (PSCP-062) is recognised
    /// like a runtime observation. Whether it counts for a node is decided at evaluation time by the policy and the key's status.
    /// </remarks>
    public static RecognitionResult Recognise(string kind, IReadOnlyList<ObservedArtifact> observed, IReadOnlyList<ReleaseCandidate> candidates,
        string? claimedReleaseExternalId, bool signedOffline = false)
    {
        if (kind is not (EvidenceKinds.Runtime or EvidenceKinds.OfflineRuntime))
        {
            return new(RecognitionStatus.NotApplicable, null, EvidenceQuality.NotEvidence, [RecognitionReasons.KindCannotConfirmRuntime], []);
        }

        var byName = observed.GroupBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var matches = candidates.Where(c => c.Artifacts.Count > 0 && c.Artifacts.All(a => Matches(a, byName))).ToList();

        // A matching release whose artifacts all belong to another matching release is the same files: the larger one is
        // more specific and wins. Matches that do not nest are ambiguous.
        var best = matches.Where(m => matches.All(other => other == m || Contains(m, other))).ToList();
        if (matches.Count > 0 && best.Count == 0)
        {
            best = [.. matches.Take(2)];
        }
        var offline = kind == EvidenceKinds.OfflineRuntime && !signedOffline;
        var signed = kind == EvidenceKinds.OfflineRuntime && signedOffline;
        if (best.Count != 1)
        {
            List<string> reasons = [best.Count == 0 ? RecognitionReasons.NoReleaseMatches : RecognitionReasons.SeveralReleasesMatch];
            if (offline)
            {
                reasons.Add(RecognitionReasons.OfflineNotAuthorised);
            }
            else if (signed)
            {
                reasons.Add(RecognitionReasons.OfflineSignatureVerified);
            }

            return new(best.Count == 0 ? RecognitionStatus.Unknown : RecognitionStatus.Ambiguous, null, EvidenceQuality.Unverified, reasons, []);
        }

        var release = best[0];
        var result = new List<string> { RecognitionReasons.AllArtifactsMatch };
        var flagged = new SortedSet<string>(StringComparer.Ordinal);
        var review = false;
        foreach (var artifact in release.Artifacts)
        {
            var seen = byName[artifact.Name];
            if (seen.DiskChangedSinceStartup)
            {
                AddOnce(result, RecognitionReasons.DiskChangedSinceStartup);
                flagged.Add(artifact.Name);
                review = true;
            }

            if (seen.Digest is null)
            {
                AddOnce(result, RecognitionReasons.DigestUnreadable);
            }
            else if (artifact.Mvid is not null && !string.Equals(seen.Digest, artifact.Digest, StringComparison.OrdinalIgnoreCase))
            {
                // Same MVID, other bytes: re-signed, patched or tampered. The assembly is the release's, the file is not.
                AddOnce(result, RecognitionReasons.DigestDiffersFromRelease);
                flagged.Add(artifact.Name);
                review = true;
            }
        }

        if (claimedReleaseExternalId is not null && claimedReleaseExternalId != release.ExternalId)
        {
            result.Add(RecognitionReasons.ClaimedReleaseDiffers);
        }

        var quality = review ? EvidenceQuality.ReviewRequired : EvidenceQuality.VerifiedObservation;
        if (offline)
        {
            result.Add(RecognitionReasons.OfflineNotAuthorised);
            quality = EvidenceQuality.Unverified;
        }
        else if (signed)
        {
            result.Add(RecognitionReasons.OfflineSignatureVerified);
        }

        return new(RecognitionStatus.Recognised, release, quality, result, [.. flagged]);
    }

    private static bool Matches(ReleaseArtifactIdentity artifact, Dictionary<string, ObservedArtifact> observed) =>
        observed.TryGetValue(artifact.Name, out var seen)
        && (artifact.Mvid is { } mvid
            ? seen.Mvid == mvid
            : seen.Digest is not null && string.Equals(seen.Digest, artifact.Digest, StringComparison.OrdinalIgnoreCase));

    private static bool Contains(ReleaseCandidate outer, ReleaseCandidate inner) =>
        inner.Artifacts.All(i => outer.Artifacts.Any(o => string.Equals(o.Name, i.Name, StringComparison.OrdinalIgnoreCase) && o.Mvid == i.Mvid
            && string.Equals(o.Digest, i.Digest, StringComparison.OrdinalIgnoreCase)));

    private static void AddOnce(List<string> reasons, string reason)
    {
        if (!reasons.Contains(reason))
        {
            reasons.Add(reason);
        }
    }
}
