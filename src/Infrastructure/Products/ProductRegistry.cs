// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Identity;
using Aftory.Domain.Products;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Aftory.Infrastructure.Products;

public enum RegistryOutcome
{
    Created,
    /// <summary>Nothing changed: the same request was already applied (FR-011 idempotency).</summary>
    Unchanged,
    NotFound,
    DuplicateExternalId,
    ProductArchived,
    /// <summary>The release id is taken by a different manifest.</summary>
    ManifestConflict,
    /// <summary>The same artifact set is already registered as another release of the product.</summary>
    DuplicateArtifactSet,
    Updated,
}

public sealed record RegistryResult<T>(RegistryOutcome Outcome, T? Value, Release? Existing = null)
{
    public bool Ok => Outcome is RegistryOutcome.Created or RegistryOutcome.Updated or RegistryOutcome.Unchanged;
}

public sealed record ProductView(Product Product, int ReleaseCount, DateTimeOffset? LatestReleaseAt);

public sealed record Page<T>(IReadOnlyList<T> Items, int Total, bool HasMore);

/// <summary>
/// Product Registry (FR-010/011). Every method runs inside the request's tenant scope: reads go
/// through the tenant query filter, writes stamp the scope's tenant, never one from the payload.
/// </summary>
public sealed class ProductRegistry(AftoryDbContext db, ITenantScope scope, AuditLog audit, IClock clock)
{
    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("Product registry used outside a tenant scope.");

    public async Task<Page<ProductView>> ListAsync(bool includeArchived, string? search, (string Name, Guid Id)? after, int take, CancellationToken ct)
    {
        var all = db.Products.AsNoTracking().Where(p => includeArchived || p.Status == ProductStatus.Active);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = SqlPattern.Holding(search);
            var plain = SqlPattern.Plain(pattern);
            all = all.Where(p => EF.Functions.ILike(SqlPattern.Plain(p.Name), plain, SqlPattern.Escape) || EF.Functions.ILike(p.ExternalId, pattern, SqlPattern.Escape));
        }

        var query = all;
        if (after is { } a)
        {
            // string.Compare translates to the database collation, the same one ORDER BY uses.
            query = query.Where(p => string.Compare(p.Name, a.Name) > 0 || (p.Name == a.Name && p.Id.CompareTo(a.Id) > 0));
        }

        var rows = await query.OrderBy(p => p.Name).ThenBy(p => p.Id).Take(take + 1)
            .Select(p => new
            {
                Product = p,
                Count = db.Releases.Count(r => r.ProductId == p.Id),
                Latest = db.Releases.Where(r => r.ProductId == p.Id).Max(r => (DateTimeOffset?)r.RegisteredAt),
            })
            .ToListAsync(ct);
        var total = await all.CountAsync(ct);
        return new Page<ProductView>(rows.Take(take).Select(r => new ProductView(r.Product, r.Count, r.Latest)).ToList(), total, rows.Count > take);
    }

    public async Task<ProductView?> FindAsync(Guid productId, CancellationToken ct) =>
        await db.Products.AsNoTracking().Where(p => p.Id == productId)
            .Select(p => new ProductView(p, db.Releases.Count(r => r.ProductId == p.Id),
                db.Releases.Where(r => r.ProductId == p.Id).Max(r => (DateTimeOffset?)r.RegisteredAt)))
            .SingleOrDefaultAsync(ct);

    public async Task<RegistryResult<Product>> CreateAsync(string externalId, string name, Guid? actor, CancellationToken ct)
    {
        if (await db.Products.AnyAsync(p => p.ExternalId == externalId, ct))
        {
            return new(RegistryOutcome.DuplicateExternalId, null);
        }

        var product = new Product
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            ExternalId = externalId,
            Name = name,
            CreatedAt = clock.UtcNow,
            CreatedBy = actor,
        };
        db.Products.Add(product);
        audit.Add("product.created", Tenant, objectType: "product", objectId: product.Id.ToString(), details: new { externalId });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            db.ChangeTracker.Clear();
            return new(RegistryOutcome.DuplicateExternalId, null);
        }

        return new(RegistryOutcome.Created, product);
    }

    public async Task<RegistryResult<Product>> RenameAsync(Guid productId, string name, CancellationToken ct)
    {
        var product = await db.Products.SingleOrDefaultAsync(p => p.Id == productId, ct);
        if (product is null)
        {
            return new(RegistryOutcome.NotFound, null);
        }

        if (product.Name == name)
        {
            return new(RegistryOutcome.Unchanged, product);
        }

        var previous = product.Name;
        product.Name = name;
        audit.Add("product.renamed", Tenant, objectType: "product", objectId: product.Id.ToString(), details: new { previous, name });
        await db.SaveChangesAsync(ct);
        return new(RegistryOutcome.Updated, product);
    }

    /// <summary>Archiving keeps every release and its history; it only stops new releases (FR-010).</summary>
    public async Task<RegistryResult<Product>> SetArchivedAsync(Guid productId, bool archived, Guid? actor, CancellationToken ct)
    {
        var product = await db.Products.SingleOrDefaultAsync(p => p.Id == productId, ct);
        if (product is null)
        {
            return new(RegistryOutcome.NotFound, null);
        }

        var target = archived ? ProductStatus.Archived : ProductStatus.Active;
        if (product.Status == target)
        {
            return new(RegistryOutcome.Unchanged, product);
        }

        product.Status = target;
        product.ArchivedAt = archived ? clock.UtcNow : null;
        product.ArchivedBy = archived ? actor : null;
        audit.Add(archived ? "product.archived" : "product.reactivated", Tenant, objectType: "product", objectId: product.Id.ToString());
        await db.SaveChangesAsync(ct);
        return new(RegistryOutcome.Updated, product);
    }

    public async Task<Page<Release>?> ListReleasesAsync(Guid productId, (DateTimeOffset At, Guid Id)? before, int take, CancellationToken ct)
    {
        if (!await db.Products.AnyAsync(p => p.Id == productId, ct))
        {
            return null;
        }

        var all = db.Releases.AsNoTracking().Where(r => r.ProductId == productId);
        var query = all;
        if (before is { } b)
        {
            query = query.Where(r => r.RegisteredAt < b.At || (r.RegisteredAt == b.At && r.Id.CompareTo(b.Id) < 0));
        }

        var rows = await query.OrderByDescending(r => r.RegisteredAt).ThenByDescending(r => r.Id).Take(take + 1)
            .Include(r => r.Artifacts).AsSplitQuery().ToListAsync(ct);
        return new Page<Release>(rows.Take(take).ToList(), await all.CountAsync(ct), rows.Count > take);
    }

    public Task<Release?> FindReleaseAsync(Guid releaseId, CancellationToken ct) =>
        db.Releases.AsNoTracking().Include(r => r.Artifacts).SingleOrDefaultAsync(r => r.Id == releaseId, ct);

    /// <summary>
    /// Registers one build. The same manifest again returns the existing release; the same release
    /// id with other content, or the same artifacts under another id, is refused. The version label
    /// plays no part in any of these decisions (T-REG-01).
    /// </summary>
    public async Task<RegistryResult<Release>> RegisterReleaseAsync(Guid productId, ReleaseManifest manifest, Guid? actor, CancellationToken ct)
    {
        var tenant = Tenant;
        var manifestDigest = manifest.Digest();
        var setDigest = manifest.ArtifactSetDigest();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Shared row lock: archiving waits for an in-flight registration and vice versa.
        var status = await db.Database
            .SqlQuery<string>($"SELECT status AS \"Value\" FROM aftory.products WHERE tenant_id = {tenant} AND id = {productId} FOR SHARE")
            .SingleOrDefaultAsync(ct);
        if (status is null)
        {
            return new(RegistryOutcome.NotFound, null);
        }

        var decided = await DecideAsync(productId, manifest.ReleaseExternalId, manifestDigest, setDigest, ct);
        if (decided is not null)
        {
            await AuditRefusalAsync(decided, productId, manifest, ct);
            await tx.CommitAsync(ct);
            return decided;
        }

        if (status != "active")
        {
            var archived = new RegistryResult<Release>(RegistryOutcome.ProductArchived, null);
            await AuditRefusalAsync(archived, productId, manifest, ct);
            await tx.CommitAsync(ct);
            return archived;
        }

        var release = new Release
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenant,
            ProductId = productId,
            ExternalId = manifest.ReleaseExternalId,
            VersionLabel = manifest.VersionLabel,
            IdentityNote = manifest.Identity,
            PublishedAt = manifest.PublishedAt,
            ManifestDigest = manifestDigest,
            ArtifactSetDigest = setDigest,
            RegisteredAt = clock.UtcNow,
            RegisteredBy = actor,
        };
        release.Artifacts.AddRange(manifest.Artifacts.Select(a => new ReleaseArtifact
        {
            TenantId = tenant,
            ReleaseId = release.Id,
            Name = a.Name,
            Mvid = a.Mvid,
            Algorithm = a.Algorithm,
            Digest = a.Digest,
            Components = [.. a.Components ?? []],
        }));
        db.Releases.Add(release);
        audit.Add("release.registered", tenant, objectType: "release", objectId: release.Id.ToString(),
            details: new { productId, releaseExternalId = release.ExternalId, versionLabel = release.VersionLabel, manifestDigest, artifacts = release.Artifacts.Count });
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new(RegistryOutcome.Created, release);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            // A concurrent registration won; answer as if it had come first.
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await DecideAsync(productId, manifest.ReleaseExternalId, manifestDigest, setDigest, ct)
                ?? throw new InvalidOperationException("Unique violation without a conflicting release.", ex);
            await AuditRefusalAsync(winner, productId, manifest, ct);
            return winner;
        }
    }

    private async Task<RegistryResult<Release>?> DecideAsync(Guid productId, string externalId, string manifestDigest, string setDigest, CancellationToken ct)
    {
        var byId = await db.Releases.AsNoTracking().Include(r => r.Artifacts)
            .SingleOrDefaultAsync(r => r.ProductId == productId && r.ExternalId == externalId, ct);
        if (byId is not null)
        {
            return byId.ManifestDigest == manifestDigest
                ? new(RegistryOutcome.Unchanged, byId)
                : new(RegistryOutcome.ManifestConflict, null, byId);
        }

        var bySet = await db.Releases.AsNoTracking().Include(r => r.Artifacts)
            .SingleOrDefaultAsync(r => r.ProductId == productId && r.ArtifactSetDigest == setDigest, ct);
        // A concurrent registration of this very release can commit between the two reads: judge it by its own id.
        return bySet is null ? null
            : bySet.ExternalId != externalId ? new(RegistryOutcome.DuplicateArtifactSet, null, bySet)
            : bySet.ManifestDigest == manifestDigest ? new(RegistryOutcome.Unchanged, bySet)
            : new(RegistryOutcome.ManifestConflict, null, bySet);
    }

    private async Task AuditRefusalAsync(RegistryResult<Release> result, Guid productId, ReleaseManifest manifest, CancellationToken ct)
    {
        if (result.Outcome is RegistryOutcome.Unchanged)
        {
            return;
        }

        // A changed manifest under a known release id can mean a rebuilt or tampered artifact: keep a trace.
        audit.Add("release.rejected", Tenant, Domain.Platform.AuditOutcome.Denied, "product", productId.ToString(),
            new { reason = result.Outcome.ToString(), releaseExternalId = manifest.ReleaseExternalId, existingReleaseId = result.Existing?.Id });
        await db.SaveChangesAsync(ct);
    }

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
