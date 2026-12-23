// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Advisories;
using Aftory.Domain.Identity;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Aftory.Infrastructure.Products;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Advisories;

/// <summary>
/// The products of current SBOMs that only a CPE identifies (docs/68 §3a). They are read from the stored SBOM documents by
/// the correlation job, once per revision, so SBOMs imported before PSCP-090 followed NVD and MSRC are covered as well and
/// nobody has to upload them again.
/// </summary>
public sealed class SbomPlatforms(AftoryDbContext db, ITenantScope scope, RawDocumentStore store, SbomValidator validator, IClock clock)
{
    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("SBOM products read outside a tenant scope.");

    /// <summary>Reads every current revision not read yet, each in a unit of work of its own. Returns how many it read.</summary>
    public async Task<int> ReadNewAsync(CancellationToken ct)
    {
        var waiting = await db.SbomRevisions.AsNoTracking()
            .Where(r => r.Revision == db.SbomRevisions.Where(x => x.ReleaseId == r.ReleaseId).Max(x => x.Revision)
                && !db.SbomPlatformReads.Any(p => p.RevisionId == r.Id))
            .OrderBy(r => r.ImportedAt).Select(r => new { r.Id, r.Format, r.DocumentSha256 }).ToListAsync(ct);
        foreach (var revision in waiting)
        {
            byte[] document;
            await using (var stream = await store.OpenAsync(revision.DocumentSha256, ct)
                ?? throw new InvalidOperationException($"Raw document {revision.DocumentSha256} is missing."))
            using (var buffer = new MemoryStream())
            {
                await stream.CopyToAsync(buffer, ct);
                document = buffer.ToArray();
            }

            var analysis = await validator.AnalyzeAsync(revision.Format, document, ct);
            var rows = analysis.Components.Select((c, ordinal) => (Component: c, Ordinal: ordinal, Cpe: Follows(c.Purl) ? Cpe.Parse(c.Cpe) : null))
                .Where(x => x.Cpe is not null && x.Component.Name.Length > 0)
                .Select(x => new SbomPlatformComponent
                {
                    TenantId = Tenant,
                    RevisionId = revision.Id,
                    Ordinal = x.Ordinal,
                    Name = x.Component.Name.Length <= 300 ? x.Component.Name : x.Component.Name[..300],
                    Version = x.Component.Version is { Length: > 0 and <= 100 } v ? v : null,
                    Cpe = x.Component.Cpe!,
                    Product = x.Cpe!.Product,
                }).ToList();
            db.SbomPlatformComponents.AddRange(rows);
            db.SbomPlatformReads.Add(new SbomPlatformRead { TenantId = Tenant, RevisionId = revision.Id, Components = rows.Count, ReadAt = clock.UtcNow });
            await db.SaveChangesAsync(ct);
        }

        db.ChangeTracker.Clear();
        return waiting.Count;
    }

    /// <summary>
    /// Only a component without a package URL, or with a generic one, is a CPE product. Packages of a registry are compared
    /// as packages, and packages of a Linux distribution carry backported fixes that CPE ranges do not know.
    /// </summary>
    private static bool Follows(string? purl) => string.IsNullOrWhiteSpace(purl) || PackageUrl.TypeOf(purl) == "generic";

    /// <summary>
    /// The version to compare: the CPE's own, else the SBOM's when it has at least two numbers. "Windows Server 2022" with
    /// version "2022" names a product, not a build, and must not be ordered against builds.
    /// </summary>
    public static string? ComparedVersion(SbomPlatformComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);
        return Cpe.Parse(component.Cpe)?.Version ?? (component.Version is { } v && PackageVersions.Numbers(v) is not { Length: 1 } ? v : null);
    }
}
