// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using Aftory.Domain.Communications;
using Aftory.Domain.CustomerAccess;
using Aftory.Domain.Evidence;
using Aftory.Domain.Findings;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Products;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.KnownIssues;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Aftory.Infrastructure.Products;
using Aftory.Infrastructure.PublicAdvisories;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.CustomerAccess;

/// <summary>
/// One of the customer's installations. <see cref="Versions"/> are what verified, current evidence names;
/// <see cref="NodesNotConfirmed"/> counts the machines for which there is none.
/// </summary>
public sealed record CustomerInstallation(string ExternalId, string Product, InstallationEnvironment Environment, IReadOnlyList<string> Versions, int Nodes,
    int NodesNotConfirmed, SupportState Support, DateTimeOffset? SupportUntil);

/// <summary>A version at least one of the customer's machines runs, with the documents the customer can download for it.</summary>
public sealed record CustomerRelease(Guid Id, string Product, string Version, string? SbomFormat, int? VexStatements);

public sealed record CustomerImpactRow(string InstallationExternalId, CustomerImpact Impact, DateTimeOffset? ValidUntil);

/// <summary>A notice the customer was sent, in the words it was sent with, and where its installations stand now.</summary>
public sealed record CustomerNotice(string Vulnerability, string Product, DateTimeOffset SentAt, bool FollowUp, NoticeText En, NoticeText Pl,
    IReadOnlyList<CustomerImpactRow> Installations);

public sealed record CustomerPublicAdvisory(string TrackingId, string Vulnerability, string Product, string Title, string Language, int Version,
    DateTimeOffset ReleasedAt, string Url, IReadOnlyList<CustomerImpactRow> Installations);

/// <summary>
/// A known issue the customer was told about (docs/114 §8), in the words it was sent with. <see cref="CustomerIssueRow.Standing"/>
/// is release_with_fault, may_occur, release_with_fix, release_without_fault, conditions_not_met or not_confirmed.
/// </summary>
public sealed record CustomerKnownIssue(string Number, string Product, DateTimeOffset SentAt, bool FollowUp, NoticeText En, NoticeText Pl,
    IReadOnlyList<CustomerIssueRow> Installations);

public sealed record CustomerIssueRow(string InstallationExternalId, string Standing, DateTimeOffset? ValidUntil);

public sealed record CustomerView(string Organisation, string Customer, DateTimeOffset AsOf, int InstallationsTotal, IReadOnlyList<CustomerInstallation> Installations,
    IReadOnlyList<CustomerRelease> Releases, IReadOnlyList<CustomerNotice> Notices, IReadOnlyList<CustomerPublicAdvisory> Advisories,
    IReadOnlyList<CustomerKnownIssue> KnownIssues);

/// <summary>A file of a snapshot; <see cref="Type"/> is sbom, openvex or cyclonedx.</summary>
public sealed record CustomerFile(Guid ReleaseId, string Type, string FileName, string MediaType, byte[] Content);

public sealed record CustomerFileLeftOut(Guid ReleaseId, string Type);

/// <summary>What members see before they hand out a link: the same view, and how many decisions it keeps back.</summary>
public sealed record CustomerViewPreview(CustomerView View, int AssessmentsHeldBack);

/// <summary>
/// What one customer may read about itself (PSCP-103, docs/84 §3). Row-level security keeps organisations apart but not the
/// customers of one organisation, so every query here starts from the customer's id and nothing takes an id of another
/// kind from the caller without finding it among the customer's own. A vulnerability appears only after a person told the
/// customer about it: a notice that was sent to it, or a published public advisory about a product it has.
/// </summary>
public sealed class CustomerViews(AftoryDbContext db, Exposure exposure, NodeEvaluator evaluator, VexService vex, JoinedVulnerabilities joined, RawDocumentStore store,
    KnownIssueImpact issues, IClock clock)
{
    public const int MaxInstallations = 500;
    public const int MaxNotices = 50;

    /// <summary>The files of one snapshot together, before compression.</summary>
    public const long MaxFileBytes = 32 * 1024 * 1024;

    private sealed record Built(CustomerView View, int HeldBack, Own Own, Dictionary<Guid, HashSet<Guid>> Disclosed);

    private sealed record OwnNode(Guid InstallationId, Guid? ReleaseId);

    private sealed record OwnRelease(Guid Id, Guid ProductId, string Product, string ProductExternalId, string ExternalId, string Version);

    private sealed record Own(List<Installation> Installations, int Total, List<OwnNode> Nodes, Dictionary<Guid, OwnRelease> Releases,
        Dictionary<Guid, string> Products);

    private sealed record SentNotice(CustomerCommunication Notice, CommunicationRevision Revision, DateTimeOffset SentAt);

    public async Task<CustomerViewPreview?> PreviewAsync(Guid customerId, bool sbom, bool includeVex, CancellationToken ct) =>
        await BuildAsync(customerId, sbom, includeVex, ct) is { } built ? new(built.View, built.HeldBack) : null;

    /// <summary>
    /// The view with the files themselves, as it leaves Aftory (docs/84 §4). The SBOM is the imported one, byte for byte; the
    /// VEX document says only what the customer may know. A file that does not fit into <see cref="MaxFileBytes"/> together
    /// with the ones before it stays out and is named instead.
    /// </summary>
    public async Task<(CustomerView View, IReadOnlyList<CustomerFile> Files, IReadOnlyList<CustomerFileLeftOut> LeftOut)?> SnapshotAsync(Guid customerId, bool sbom,
        bool includeVex, CancellationToken ct)
    {
        if (await BuildAsync(customerId, sbom, includeVex, ct) is not { } built)
        {
            return null;
        }

        var files = new List<CustomerFile>();
        var leftOut = new List<CustomerFileLeftOut>();
        var room = MaxFileBytes;
        void Add(CustomerFile file)
        {
            if (file.Content.Length > room)
            {
                leftOut.Add(new(file.ReleaseId, file.Type));
                return;
            }

            room -= file.Content.Length;
            files.Add(file);
        }

        foreach (var release in built.View.Releases)
        {
            if (release.VexStatements is not null)
            {
                var disclosed = built.Disclosed.GetValueOrDefault(built.Own.Releases[release.Id].ProductId) ?? [];
                foreach (var format in new[] { VexFormat.Openvex, VexFormat.Cyclonedx })
                {
                    if (await vex.BuildForCustomerAsync(release.Id, format, disclosed, ct) is { } document)
                    {
                        Add(new(release.Id, SnakeEnumPublic.ToWire(format), document.FileName,
                            format == VexFormat.Cyclonedx ? VexDocuments.CycloneDxMediaType : VexDocuments.OpenVexMediaType, document.Document));
                    }
                }
            }
        }

        // After the VEX documents, which are small: a large SBOM then costs only itself.
        foreach (var release in built.View.Releases.Where(r => r.SbomFormat is not null))
        {
            if (await SbomAsync(built.Own.Releases[release.Id], room, ct) is { } file)
            {
                Add(file);
            }
            else
            {
                leftOut.Add(new(release.Id, "sbom"));
            }
        }

        return (built.View, files, leftOut);
    }

    private async Task<CustomerFile?> SbomAsync(OwnRelease release, long room, CancellationToken ct)
    {
        if (await db.SbomRevisions.AsNoTracking().Where(r => r.ReleaseId == release.Id).OrderByDescending(r => r.Revision).FirstOrDefaultAsync(ct) is not { } revision
            || await store.OpenAsync(revision.DocumentSha256, ct) is not { } stream)
        {
            return null;
        }

        await using (stream)
        {
            if (stream.Length > room)
            {
                return null;
            }

            using var content = new MemoryStream((int)stream.Length);
            await stream.CopyToAsync(content, ct);
            var name = string.Create(CultureInfo.InvariantCulture, $"{release.ProductExternalId}-{release.ExternalId}-sbom{SbomFormats.FileExtension(revision.Format)}").Replace('/', '_');
            return new(release.Id, "sbom", name, SbomFormats.MediaType(revision.Format), content.ToArray());
        }
    }

    private async Task<Built?> BuildAsync(Guid customerId, bool sbom, bool includeVex, CancellationToken ct)
    {
        if (await db.Customers.AsNoTracking().Where(c => c.Id == customerId).Select(c => c.Name).SingleOrDefaultAsync(ct) is not { } customerName)
        {
            return null;
        }

        var tenant = db.CurrentTenantId;
        var organisation = await db.Tenants.AsNoTracking().Where(t => t.Id == tenant).Select(t => t.Name).SingleAsync(ct);
        var now = clock.UtcNow;
        var own = await OwnAsync(customerId, ct);
        var told = await SentAsync(customerId, ct);
        var sent = told.Where(s => s.Notice.VulnerabilityId is not null).ToList();
        var published = await PublishedAsync(own, ct);

        // Vulnerability names are looked up only for what the customer was told.
        var vulnerabilityIds = sent.Select(s => s.Notice.VulnerabilityId!.Value).Concat(published.Select(p => p.Advisory.VulnerabilityId)).Distinct().ToList();
        var vulnerabilities = await db.Vulnerabilities.AsNoTracking().Where(v => vulnerabilityIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.Identifier, ct);
        var noticeProducts = sent.Select(s => s.Notice.ProductId).Distinct().ToList();
        var products = await db.Products.AsNoTracking().Where(p => noticeProducts.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        foreach (var (id, name) in own.Products)
        {
            products[id] = name;
        }

        var results = vulnerabilityIds.Count == 0 || own.Installations.Count == 0
            ? new Dictionary<Guid, IReadOnlyList<InstallationExposure>>()
            : await exposure.EvaluateAsync(vulnerabilityIds, [.. own.Installations.Select(i => i.Id)], ct);
        List<CustomerImpactRow> Impact(Guid vulnerabilityId, Guid productId) => [.. (results.GetValueOrDefault(vulnerabilityId) ?? [])
            .Where(r => r.Installation.Installation.ProductId == productId)
            .Select(r => new CustomerImpactRow(r.Installation.Installation.ExternalId, ImpactOf(r.Result.State), r.Result.ValidUntil))];

        var notices = sent.Select(s =>
        {
            var content = Notices.Deserialize<NoticeContent>(s.Revision.Content);
            var recipient = Notices.Deserialize<RecipientList>(s.Revision.Recipients).Customers.First(c => c.CustomerId == customerId);
            return new CustomerNotice(vulnerabilities[s.Notice.VulnerabilityId!.Value], products[s.Notice.ProductId], s.SentAt, s.Revision.Kind == "follow_up",
                Notices.Personalise(content.En, recipient, "en"), Notices.Personalise(content.Pl, recipient, "pl"), Impact(s.Notice.VulnerabilityId!.Value, s.Notice.ProductId));
        }).ToList();

        var advisories = published.Select(p => new CustomerPublicAdvisory(p.Advisory.TrackingId, vulnerabilities[p.Advisory.VulnerabilityId],
            own.Products[p.Advisory.ProductId], p.Title, p.Advisory.Language, p.Number, p.ReleasedAt, p.Url, Impact(p.Advisory.VulnerabilityId, p.Advisory.ProductId))).ToList();

        var disclosed = await DisclosedAsync(sent, published, ct);
        var (releases, heldBack) = await ReleasesAsync(own, disclosed, sbom, includeVex, ct);
        var view = new CustomerView(organisation, customerName, now, own.Total, await InstallationsAsync(own, now, ct), releases, notices, advisories,
            await IssuesAsync(customerId, [.. told.Where(s => s.Notice.KnownIssueId is not null)], ct));
        return new(view, heldBack, own, disclosed);
    }

    private async Task<Own> OwnAsync(Guid customerId, CancellationToken ct)
    {
        var all = db.Installations.AsNoTracking().Where(i => i.CustomerId == customerId && i.Status != UnitStatus.Decommissioned);
        var total = await all.CountAsync(ct);
        var installations = await all.OrderBy(i => i.ExternalId).ThenBy(i => i.Id).Take(MaxInstallations).ToListAsync(ct);
        var ids = installations.Select(i => i.Id).ToList();
        var nodes = await db.Nodes.AsNoTracking().Where(n => ids.Contains(n.InstallationId) && n.Status != UnitStatus.Decommissioned)
            .Select(n => new { n.Id, n.InstallationId }).ToListAsync(ct);
        var evidence = await evaluator.CurrentAsync([.. nodes.Select(n => n.Id)], ct);
        var own = nodes.Select(n =>
        {
            var result = evidence.GetValueOrDefault(n.Id)?.Result;
            // Only current, verified evidence names a version (docs/28); anything else is "not confirmed".
            return new OwnNode(n.InstallationId, result?.State == NodeEvidenceState.VerifiedObservation ? result.ReleaseId : null);
        }).ToList();
        var releaseIds = own.Select(n => n.ReleaseId).OfType<Guid>().Distinct().ToList();
        var releases = await db.Releases.AsNoTracking().Where(r => releaseIds.Contains(r.Id))
            .Join(db.Products, r => r.ProductId, p => p.Id, (r, p) => new OwnRelease(r.Id, p.Id, p.Name, p.ExternalId, r.ExternalId, r.VersionLabel))
            .ToListAsync(ct);
        var labels = await ReleaseLabels.ReadAsync(db, releaseIds, ct);
        var productIds = installations.Select(i => i.ProductId).Distinct().ToList();
        var products = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        return new(installations, total, own, releases.ToDictionary(r => r.Id, r => r with { Version = labels[r.Id] }), products);
    }

    /// <summary>The newest revision of each notice that a mail server accepted for a contact of this customer.</summary>
    private async Task<List<SentNotice>> SentAsync(Guid customerId, CancellationToken ct)
    {
        var deliveries = await db.CommunicationDeliveries.AsNoTracking()
            .Where(d => d.CustomerId == customerId && d.Status == CommunicationDeliveryStatus.Sent && d.SentAt != null)
            .Select(d => new { d.CommunicationId, d.Revision, SentAt = d.SentAt!.Value }).ToListAsync(ct);
        var newest = deliveries.GroupBy(d => d.CommunicationId).Select(g =>
            {
                var revision = g.Max(d => d.Revision);
                return (Id: g.Key, Revision: revision, SentAt: g.Where(d => d.Revision == revision).Min(d => d.SentAt));
            })
            .OrderByDescending(n => n.SentAt).ToList();
        var ids = newest.Select(n => n.Id).ToList();
        var notices = await db.CustomerCommunications.AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        // The limit holds for each kind, so many messages about faults never push out a vulnerability, nor the other way round.
        newest = [.. newest.GroupBy(n => notices[n.Id].KnownIssueId is null).SelectMany(g => g.Take(MaxNotices)).OrderByDescending(n => n.SentAt)];
        ids = [.. newest.Select(n => n.Id)];
        var revisions = (await db.CommunicationRevisions.AsNoTracking().Where(r => ids.Contains(r.CommunicationId)).ToListAsync(ct))
            .ToDictionary(r => (r.CommunicationId, r.Number));
        return [.. newest.Select(n => new SentNotice(notices[n.Id], revisions[(n.Id, n.Revision)], n.SentAt))];
    }

    /// <summary>
    /// Known issues this customer was told about and that still count, with where its own installations stand. Impact on the
    /// producer's business, references and other customers never get here: the only words are those of the sent message.
    /// </summary>
    private async Task<List<CustomerKnownIssue>> IssuesAsync(Guid customerId, List<SentNotice> sent, CancellationToken ct)
    {
        var result = new List<CustomerKnownIssue>();
        foreach (var s in sent)
        {
            if (await issues.ForAsync(s.Notice.KnownIssueId!.Value, customerId, ct) is not { } impact)
            {
                continue;
            }

            var content = Notices.Deserialize<NoticeContent>(s.Revision.Content);
            var recipient = Notices.Deserialize<RecipientList>(s.Revision.Recipients).Customers.First(c => c.CustomerId == customerId);
            var product = await db.Products.AsNoTracking().Where(p => p.Id == s.Notice.ProductId).Select(p => p.Name).SingleAsync(ct);
            result.Add(new(impact.Issue.Issue.ExternalId, product, s.SentAt, s.Revision.Kind == "follow_up",
                Notices.Personalise(content.En, recipient, "en", SubjectKind.KnownIssue), Notices.Personalise(content.Pl, recipient, "pl", SubjectKind.KnownIssue),
                [.. impact.Rows.Where(r => r.Exposure.Installation.Installation.Status != UnitStatus.Decommissioned)
                    .OrderBy(r => r.Exposure.Installation.Installation.ExternalId, StringComparer.Ordinal)
                    .Select(r => new CustomerIssueRow(r.Exposure.Installation.Installation.ExternalId, Standing(r), r.Exposure.Result.ValidUntil))]));
        }

        return result;
    }

    private static string Standing(IssueInstallation row) => row.Group switch
    {
        IssueGroup.InScope => "release_with_fault",
        IssueGroup.PossiblyInScope => "may_occur",
        IssueGroup.InsufficientData => "not_confirmed",
        _ => row.Reason switch { "release_fixed" => "release_with_fix", "release_without_issue" => "release_without_fault", _ => "conditions_not_met" },
    };

    private sealed record Published(Domain.PublicAdvisories.PublicAdvisory Advisory, int Number, DateTimeOffset ReleasedAt, string Title, string Url);

    /// <summary>The latest published version of every public advisory about a product the customer has installed.</summary>
    private async Task<List<Published>> PublishedAsync(Own own, CancellationToken ct)
    {
        var productIds = own.Products.Keys.ToList();
        var rows = await db.PublicAdvisories.AsNoTracking().Where(a => a.PublishedVersion > 0 && productIds.Contains(a.ProductId))
            .Join(db.PublicAdvisoryVersions, a => new { Id = a.Id, Number = a.PublishedVersion }, v => new { Id = v.AdvisoryId, v.Number }, (a, v) => new { a, v.Number, v.ReleasedAt, v.Document })
            .OrderByDescending(x => x.ReleasedAt).Take(MaxNotices).ToListAsync(ct);
        return [.. rows.Select(x =>
        {
            // The advisory row may hold a newer draft; the published document is the only source of what is public.
            var (title, url) = CsafDocuments.TitleAndPage(x.Document);
            return new Published(x.a, x.Number, x.ReleasedAt, title, url);
        })];
    }

    /// <summary>Per product, the vulnerabilities this customer was told about.</summary>
    private async Task<Dictionary<Guid, HashSet<Guid>>> DisclosedAsync(List<SentNotice> sent, List<Published> published, CancellationToken ct)
    {
        var told = sent.Select(s => (s.Notice.ProductId, VulnerabilityId: s.Notice.VulnerabilityId!.Value))
            .Concat(published.Select(p => (p.Advisory.ProductId, p.Advisory.VulnerabilityId))).ToList();
        // Told about one identifier of a joined vulnerability is told about the vulnerability (ADR-038).
        var groups = await joined.GroupsAsync([.. told.Select(x => x.VulnerabilityId)], ct);
        return told.GroupBy(x => x.ProductId).ToDictionary(g => g.Key, g => g.SelectMany(x => groups[x.VulnerabilityId].Ids).ToHashSet());
    }

    private async Task<List<CustomerInstallation>> InstallationsAsync(Own own, DateTimeOffset now, CancellationToken ct)
    {
        var productIds = own.Products.Keys.ToList();
        var policies = (await db.ReleaseLifecyclePolicies.AsNoTracking().Where(p => productIds.Contains(p.ProductId)).ToListAsync(ct))
            .GroupBy(p => p.ProductId).ToDictionary(g => g.Key, g => LifecycleRules.InEffect(g, now));
        var nodes = own.Nodes.ToLookup(n => n.InstallationId);
        return [.. own.Installations.Select(i =>
        {
            var mine = nodes[i.Id].ToList();
            var verdicts = mine.Select(n => LifecycleRules.Evaluate(policies.GetValueOrDefault(i.ProductId), i.Channel, n.ReleaseId, i.Id, now)).ToList();
            return new CustomerInstallation(i.ExternalId, own.Products[i.ProductId], i.Environment,
                [.. mine.Select(n => n.ReleaseId).OfType<Guid>().Distinct().Select(r => own.Releases[r].Version).Distinct().Order(StringComparer.Ordinal)],
                mine.Count, mine.Count(n => n.ReleaseId is null),
                verdicts.Count == 0 ? SupportState.Unknown : verdicts.Select(v => v.Support).Aggregate(LifecycleRules.Worse),
                verdicts.Min(v => v.SupportUntil));
        })];
    }

    private async Task<(List<CustomerRelease> Releases, int HeldBack)> ReleasesAsync(Own own, Dictionary<Guid, HashSet<Guid>> disclosed, bool sbom, bool includeVex,
        CancellationToken ct)
    {
        var ids = own.Releases.Keys.ToList();
        var formats = !sbom ? [] : (await db.SbomRevisions.AsNoTracking().Where(r => ids.Contains(r.ReleaseId)).Select(r => new { r.ReleaseId, r.Revision, r.Format }).ToListAsync(ct))
            .GroupBy(r => r.ReleaseId).ToDictionary(g => g.Key, g => g.MaxBy(r => r.Revision)!.Format);
        var approved = !includeVex ? null : await vex.CountingAsync(ids, ct);
        var heldBack = 0;
        var rows = new List<CustomerRelease>();
        foreach (var r in own.Releases.Values.OrderBy(r => r.Product, StringComparer.Ordinal).ThenBy(r => r.Version, StringComparer.Ordinal).ThenBy(r => r.Id))
        {
            int? statements = null;
            if (approved is not null)
            {
                var told = disclosed.GetValueOrDefault(r.ProductId) ?? [];
                statements = approved[r.Id].Count(a => VexService.ForCustomer(a.Outcome, a.VulnerabilityId, told));
                heldBack += approved[r.Id].Count() - statements.Value;
            }

            rows.Add(new(r.Id, r.Product, r.Version, formats.GetValueOrDefault(r.Id), statements));
        }

        return (rows, heldBack);
    }

    /// <summary>Only evidence for the whole installation gives a definite answer; everything else is "not confirmed", never "fine".</summary>
    private static CustomerImpact ImpactOf(InstallationState state) => state switch
    {
        InstallationState.Affected => CustomerImpact.Affected,
        InstallationState.Fixed => CustomerImpact.Fixed,
        InstallationState.NotAffected => CustomerImpact.NotAffected,
        _ => CustomerImpact.NotConfirmed,
    };
}
