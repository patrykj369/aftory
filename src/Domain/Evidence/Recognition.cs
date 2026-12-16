// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;

namespace Aftory.Domain.Evidence;

/// <summary>Which registered release an observation shows running (FR-042). The version label never decides it.</summary>
public enum RecognitionStatus
{
    /// <summary>Exactly one release of the installation's product has every artifact loaded with its identity.</summary>
    Recognised = 1,
    /// <summary>No release matches: an unregistered build, a mix of files, or a manifest missing artifacts.</summary>
    Unknown,
    /// <summary>Several releases match equally well; Aftory does not pick one.</summary>
    Ambiguous,
    /// <summary>The kind carries no artifact identities to recognise (pipeline, manual, change, download).</summary>
    NotApplicable,
}

/// <summary>
/// What an observation is worth as evidence of the running state (FR-043, docs/05 §4.2). Only
/// <see cref="VerifiedObservation"/> can later confirm a fix; every other class says why it cannot.
/// </summary>
public enum EvidenceQuality
{
    /// <summary>Runtime observation by an accepted method, release recognised, no files changed under the process.</summary>
    VerifiedObservation = 1,
    /// <summary>Release recognised, but a file changed on disk since start-up or its digest differs from the release.</summary>
    ReviewRequired,
    /// <summary>Runtime data that does not identify a release, or an offline report without a verified signature.</summary>
    Unverified,
    /// <summary>Pipeline, download, manual or change: a signal or a hint, never evidence of the running state.</summary>
    NotEvidence,
}

/// <summary>Reasons behind a recognition and its quality, in wire spelling (docs/27).</summary>
public static class RecognitionReasons
{
    public const string AllArtifactsMatch = "all_artifacts_match";
    public const string NoReleaseMatches = "no_release_matches";
    public const string SeveralReleasesMatch = "several_releases_match";
    public const string DiskChangedSinceStartup = "disk_changed_since_startup";
    public const string DigestDiffersFromRelease = "digest_differs_from_release";
    public const string DigestUnreadable = "digest_unreadable";
    public const string ClaimedReleaseDiffers = "claimed_release_differs";
    public const string OfflineNotAuthorised = "offline_not_authorised";
    /// <summary>An offline report signed by a registered key that verified on upload (PSCP-062); the policy decides whether it counts.</summary>
    public const string OfflineSignatureVerified = "offline_signature_verified";
    public const string KindCannotConfirmRuntime = "kind_cannot_confirm_runtime";
}

/// <summary>
/// The recognition of one accepted observation under one algorithm version. Append-only: a later recognition
/// (for example after a release is registered) is a new row, the newest one counts.
/// </summary>
public sealed class ObservationRecognition : ITenantOwned
{
    public Guid Id { get; init; }
    public Guid TenantId { get; init; }
    public Guid ObservationId { get; init; }
    public required string Algorithm { get; init; }
    public RecognitionStatus Status { get; init; }
    public Guid? ReleaseId { get; init; }
    public EvidenceQuality Quality { get; init; }
    public List<string> Reasons { get; init; } = [];
    /// <summary>Artifact names behind review reasons (changed on disk, digest differs); names only, no paths.</summary>
    public List<string> FlaggedArtifacts { get; init; } = [];
    public DateTimeOffset RecognisedAt { get; init; }
}
