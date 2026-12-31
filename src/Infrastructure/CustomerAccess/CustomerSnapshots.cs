// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using System.Text.Json;
using Aftory.Domain.CustomerAccess;
using Aftory.Infrastructure.Persistence.Configurations;

namespace Aftory.Infrastructure.CustomerAccess;

public sealed record InstallationDto(string ExternalId, string Product, string Environment, IReadOnlyList<string> Versions, int Nodes, int NodesNotConfirmed,
    string Support, DateTimeOffset? SupportUntil);

public sealed record ReleaseDto(Guid Id, string Product, string Version, string? SbomFormat, int? VexStatements);

public sealed record ImpactDto(string InstallationExternalId, string Impact, DateTimeOffset? ValidUntil);

public sealed record TextDto(string Subject, string Body);

public sealed record NoticeDto(string Vulnerability, string Product, DateTimeOffset SentAt, bool FollowUp, TextDto En, TextDto Pl, IReadOnlyList<ImpactDto> Installations);

public sealed record AdvisoryDto(string TrackingId, string Vulnerability, string Product, string Title, string Language, int Version, DateTimeOffset ReleasedAt,
    string Url, IReadOnlyList<ImpactDto> Installations);

public sealed record IssueStandingDto(string InstallationExternalId, string Standing, DateTimeOffset? ValidUntil);

public sealed record KnownIssueDto(string Number, string Product, DateTimeOffset SentAt, bool FollowUp, TextDto En, TextDto Pl,
    IReadOnlyList<IssueStandingDto> Installations);

/// <summary>The view on the wire: the same in the preview for members and in a snapshot.</summary>
public sealed record CustomerViewDto(string Organisation, string Customer, DateTimeOffset AsOf, DateTimeOffset? LinkExpiresAt, int InstallationsTotal,
    IReadOnlyList<InstallationDto> Installations, IReadOnlyList<ReleaseDto> Releases, IReadOnlyList<NoticeDto> Notices, IReadOnlyList<AdvisoryDto> Advisories,
    // Added later: a page that does not know this list shows the rest, so the version of the snapshot stays.
    IReadOnlyList<KnownIssueDto> KnownIssues)
{
    public static CustomerViewDto From(CustomerView v, DateTimeOffset? expiresAt) => new(v.Organisation, v.Customer, v.AsOf, expiresAt, v.InstallationsTotal,
        [.. v.Installations.Select(i => new InstallationDto(i.ExternalId, i.Product, SnakeEnumPublic.ToWire(i.Environment), i.Versions, i.Nodes, i.NodesNotConfirmed,
            SnakeEnumPublic.ToWire(i.Support), i.SupportUntil))],
        [.. v.Releases.Select(r => new ReleaseDto(r.Id, r.Product, r.Version, r.SbomFormat, r.VexStatements))],
        [.. v.Notices.Select(n => new NoticeDto(n.Vulnerability, n.Product, n.SentAt, n.FollowUp, new(n.En.Subject, n.En.Body), new(n.Pl.Subject, n.Pl.Body),
            Rows(n.Installations)))],
        [.. v.Advisories.Select(a => new AdvisoryDto(a.TrackingId, a.Vulnerability, a.Product, a.Title, a.Language, a.Version, a.ReleasedAt, a.Url, Rows(a.Installations)))],
        [.. v.KnownIssues.Select(k => new KnownIssueDto(k.Number, k.Product, k.SentAt, k.FollowUp, new(k.En.Subject, k.En.Body), new(k.Pl.Subject, k.Pl.Body),
            [.. k.Installations.Select(r => new IssueStandingDto(r.InstallationExternalId, r.Standing, r.ValidUntil))]))]);

    private static List<ImpactDto> Rows(IReadOnlyList<CustomerImpactRow> rows) =>
        [.. rows.Select(r => new ImpactDto(r.InstallationExternalId, SnakeEnumPublic.ToWire(r.Impact), r.ValidUntil))];
}

public sealed record SnapshotFileDto(Guid ReleaseId, string Type, string FileName, string MediaType, byte[] Content);

/// <summary>
/// What is encrypted (docs/84 §4). <see cref="Version"/> changes when an older page could misread a newer snapshot: the portal
/// is updated on its own, so the page says that it is too old instead of showing half of it.
/// </summary>
public sealed record SnapshotDocument(int Version, CustomerViewDto View, IReadOnlyList<SnapshotFileDto> Files, IReadOnlyList<CustomerFileLeftOut> LeftOut)
{
    public const int CurrentVersion = 1;

    public byte[] ToJson() => JsonSerializer.SerializeToUtf8Bytes(this, JsonSerializerOptions.Web);
}

public sealed record SealedSnapshot(string Content, string Sha256, int Files, DateTimeOffset AsOf);

/// <summary>Builds and encrypts the snapshot of one customer. The plain document exists only in memory.</summary>
public sealed class CustomerSnapshots(CustomerViews views)
{
    public async Task<SealedSnapshot?> SealAsync(Guid customerId, bool sbom, bool vex, DateTimeOffset? expiresAt, string secret, CancellationToken ct)
    {
        if (await views.SnapshotAsync(customerId, sbom, vex, ct) is not { } snapshot)
        {
            return null;
        }

        var document = new SnapshotDocument(SnapshotDocument.CurrentVersion, CustomerViewDto.From(snapshot.View, expiresAt),
            [.. snapshot.Files.Select(f => new SnapshotFileDto(f.ReleaseId, f.Type, f.FileName, f.MediaType, f.Content))], snapshot.LeftOut).ToJson();
        return new(SnapshotSeal.Seal(secret, document), Convert.ToHexStringLower(SHA256.HashData(document)), snapshot.Files.Count, snapshot.View.AsOf);
    }
}
