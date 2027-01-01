// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using Aftory.Domain.Identity;
using Aftory.Domain.Platform;
using Aftory.Domain.Products;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Aftory.Infrastructure.Products;

public enum SbomSubmitOutcome
{
    Queued,
    /// <summary>The document is the release's current revision already; nothing was queued.</summary>
    Unchanged,
    NotFound,
    Invalid,
}

public sealed record SbomSubmitResult(SbomSubmitOutcome Outcome, Job? Job = null, SbomRevision? Revision = null, IReadOnlyList<SbomIssue>? Issues = null);

public sealed record SbomImportView(SbomImport Import, JobState JobState, string? JobError, int? Revision);

/// <summary>
/// SBOM import for a release (FR-012/013, T-REG-02). The request stores the raw document and
/// queues validation; the worker validates against the official schema and creates a new revision
/// or records why the document was rejected. Same document as the current revision: no change.
/// </summary>
public sealed class SbomImports(AftoryDbContext db, ITenantScope scope, RawDocumentStore store, JobScheduler jobs, AuditLog audit, IClock clock)
{
    public const string JobType = "sbom.import";

    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("SBOM import used outside a tenant scope.");

    public Task<SbomSubmitResult> SubmitAsync(Guid releaseId, ReadOnlyMemory<byte> document, Guid? actor, CancellationToken ct) =>
        SubmitAsync(releaseId, SbomFormats.CycloneDxJson, document, actor, ct);

    public async Task<SbomSubmitResult> SubmitAsync(Guid releaseId, string format, ReadOnlyMemory<byte> document, Guid? actor, CancellationToken ct)
    {
        if (!await db.Releases.AnyAsync(r => r.Id == releaseId, ct))
        {
            return new(SbomSubmitOutcome.NotFound);
        }

        var issues = SbomValidator.Precheck(format, document);
        if (issues.Count > 0)
        {
            audit.Add("sbom.rejected", Tenant, AuditOutcome.Denied, "release", releaseId.ToString(), new { stage = "precheck", format, issues = issues.Count });
            await db.SaveChangesAsync(ct);
            return new(SbomSubmitOutcome.Invalid, Issues: issues);
        }

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await SubmitOnceAsync(releaseId, format, document, actor, ct);
            }
            catch (DbUpdateException ex) when (attempt == 0 && ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // A concurrent upload of the same document won the race; the second pass finds its job.
                db.ChangeTracker.Clear();
            }
        }
    }

    private async Task<SbomSubmitResult> SubmitOnceAsync(Guid releaseId, string format, ReadOnlyMemory<byte> document, Guid? actor, CancellationToken ct)
    {
        await using var content = new MemoryStream(document.ToArray(), writable: false);
        var raw = await store.PutAsync(Tenant, content, SbomFormats.MediaType(format), ct);
        var current = await CurrentRevisionAsync(releaseId, ct);
        if (current?.DocumentSha256 == raw.Sha256)
        {
            db.ChangeTracker.Clear();
            return new(SbomSubmitOutcome.Unchanged, Revision: current);
        }

        // Keyed on the current revision too: A, then B, then A again is a correction back to A, not a replay.
        var key = $"{releaseId:N}:{raw.Sha256}:{current?.Revision ?? 0}";
        var importId = Guid.CreateVersion7();
        var job = await jobs.EnqueueAsync(Tenant, JobType, new { importId }, key, ct: ct);
        if (db.Entry(job).State == EntityState.Added)
        {
            var import = new SbomImport
            {
                Id = importId,
                TenantId = Tenant,
                ReleaseId = releaseId,
                DocumentSha256 = raw.Sha256,
                Format = format,
                Size = raw.Size,
                JobId = job.Id,
                CreatedAt = clock.UtcNow,
                CreatedBy = actor,
            };
            db.SbomImports.Add(import);
            audit.Add("sbom.submitted", Tenant, objectType: "release", objectId: releaseId.ToString(),
                details: new { importId = import.Id, format, sha256 = raw.Sha256, size = raw.Size });
        }

        await db.SaveChangesAsync(ct);
        return new(SbomSubmitOutcome.Queued, job);
    }

    public Task<SbomRevision?> CurrentRevisionAsync(Guid releaseId, CancellationToken ct) =>
        db.SbomRevisions.AsNoTracking().Where(r => r.ReleaseId == releaseId).OrderByDescending(r => r.Revision).FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<SbomImportView>?> ImportsAsync(Guid releaseId, CancellationToken ct)
    {
        if (!await db.Releases.AnyAsync(r => r.Id == releaseId, ct))
        {
            return null;
        }

        return await db.SbomImports.AsNoTracking().Where(i => i.ReleaseId == releaseId)
            .OrderByDescending(i => i.CreatedAt).ThenByDescending(i => i.Id).Take(50)
            .Select(i => new SbomImportView(i,
                db.Jobs.Where(j => j.Id == i.JobId).Select(j => j.State).First(),
                db.Jobs.Where(j => j.Id == i.JobId).Select(j => j.LastError).First(),
                db.SbomRevisions.Where(r => r.Id == i.RevisionId).Select(r => (int?)r.Revision).FirstOrDefault()))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<SbomRevision>?> RevisionsAsync(Guid releaseId, CancellationToken ct)
    {
        if (!await db.Releases.AnyAsync(r => r.Id == releaseId, ct))
        {
            return null;
        }

        return await db.SbomRevisions.AsNoTracking().Where(r => r.ReleaseId == releaseId).OrderByDescending(r => r.Revision).ToListAsync(ct);
    }

    public Task<SbomRevision?> FindRevisionAsync(Guid revisionId, CancellationToken ct) =>
        db.SbomRevisions.AsNoTracking().SingleOrDefaultAsync(r => r.Id == revisionId, ct);

    public async Task<(IReadOnlyList<SbomComponent> Items, int Total, bool HasMore)> ComponentsAsync(Guid revisionId, string? search, int after, int take, CancellationToken ct)
    {
        var all = db.SbomComponents.AsNoTracking().Where(c => c.RevisionId == revisionId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = SqlPattern.Holding(search);
            var plain = SqlPattern.Plain(pattern);
            all = all.Where(c => EF.Functions.ILike(SqlPattern.Plain(c.Name), plain, SqlPattern.Escape) || (c.Purl != null && EF.Functions.ILike(c.Purl, pattern, SqlPattern.Escape)));
        }

        var rows = await all.Where(c => c.Ordinal > after).OrderBy(c => c.Ordinal).Take(take + 1).ToListAsync(ct);
        return (rows.Take(take).ToList(), await all.CountAsync(ct), rows.Count > take);
    }

    /// <summary>The stored original, re-hashed on read; null when the revision is not this tenant's.</summary>
    public async Task<Stream?> OpenDocumentAsync(Guid revisionId, CancellationToken ct) =>
        await FindRevisionAsync(revisionId, ct) is { } revision ? await store.OpenAsync(revision.DocumentSha256, ct) : null;
}

/// <summary>Worker side of the import: full schema validation, then a new revision or a recorded rejection.</summary>
public sealed class SbomImportHandler(AftoryDbContext db, RawDocumentStore store, SbomValidator validator, AuditLog audit, Outbox outbox, IClock clock)
    : IJobHandler
{
    public string Type => SbomImports.JobType;

    public async Task HandleAsync(Job job, CancellationToken ct)
    {
        var importId = JsonDocument.Parse(job.Payload).RootElement.GetProperty("importId").GetGuid();
        var import = await db.SbomImports.SingleAsync(i => i.Id == importId, ct);
        if (import.Status != SbomImportStatus.Queued)
        {
            return; // Already decided by an earlier attempt whose completion was not recorded.
        }

        byte[] document;
        await using (var stream = await store.OpenAsync(import.DocumentSha256, ct)
            ?? throw new InvalidOperationException($"Raw document {import.DocumentSha256} is missing."))
        using (var buffer = new MemoryStream())
        {
            await stream.CopyToAsync(buffer, ct);
            document = buffer.ToArray();
        }

        var analysis = await validator.AnalyzeAsync(import.Format, document, ct);
        if (analysis.Valid && Unstorable(analysis) is { } at)
        {
            analysis = CycloneDxValidator.Rejected(new SbomIssue(at, "The text holds a zero character, which cannot be stored."));
        }

        var now = clock.UtcNow;
        if (!analysis.Valid)
        {
            import.Status = SbomImportStatus.Rejected;
            import.Errors = JsonSerializer.Serialize(analysis.Issues, JsonSerializerOptions.Web);
            import.CompletedAt = now;
            audit.Add("sbom.rejected", import.TenantId, AuditOutcome.Denied, "release", import.ReleaseId.ToString(),
                new { stage = "schema", importId, format = import.Format, issues = analysis.Issues.Count });
            await db.SaveChangesAsync(ct);
            return;
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // One revision number at a time per release.
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM aftory.releases WHERE tenant_id = {import.TenantId} AND id = {import.ReleaseId} FOR UPDATE", ct);
        var current = await db.SbomRevisions.Where(r => r.ReleaseId == import.ReleaseId).OrderByDescending(r => r.Revision).FirstOrDefaultAsync(ct);
        if (current?.DocumentSha256 == import.DocumentSha256)
        {
            import.Status = SbomImportStatus.Unchanged;
            import.RevisionId = current.Id;
            import.CompletedAt = now;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return;
        }

        var revision = new SbomRevision
        {
            Id = Guid.CreateVersion7(),
            TenantId = import.TenantId,
            ReleaseId = import.ReleaseId,
            Revision = (current?.Revision ?? 0) + 1,
            DocumentSha256 = import.DocumentSha256,
            Format = import.Format,
            SpecVersion = analysis.SpecVersion!,
            SerialNumber = analysis.SerialNumber,
            BomVersion = analysis.BomVersion,
            SubjectName = analysis.SubjectName,
            SubjectVersion = analysis.SubjectVersion,
            GeneratedAt = analysis.GeneratedAt,
            ComponentCount = analysis.Components.Count,
            ImportId = import.Id,
            ImportedAt = now,
            ImportedBy = import.CreatedBy,
        };
        db.SbomRevisions.Add(revision);
        db.SbomComponents.AddRange(analysis.Components.Select((c, i) => new SbomComponent
        {
            TenantId = import.TenantId,
            RevisionId = revision.Id,
            Ordinal = i + 1,
            BomRef = c.BomRef,
            Type = c.Type,
            Group = c.Group,
            Name = c.Name,
            Version = c.Version,
            Purl = c.Purl,
        }));
        import.Status = SbomImportStatus.Accepted;
        import.RevisionId = revision.Id;
        import.CompletedAt = now;
        audit.Add("sbom.revision_created", import.TenantId, objectType: "release", objectId: import.ReleaseId.ToString(),
            details: new { revisionId = revision.Id, revision = revision.Revision, previousRevisionId = current?.Id, components = revision.ComponentCount });
        // Assessments of this release must be reviewed against the new revision (FR-013); PSCP-015 consumes this.
        outbox.Add("sbom.revision_created", import.TenantId,
            new { releaseId = import.ReleaseId, revisionId = revision.Id, revision = revision.Revision, previousRevisionId = current?.Id });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Where a text that would be stored holds a zero character: PostgreSQL has no place for it, and without this check the import would fail without a reason a person can read.</summary>
    private static string? Unstorable(SbomAnalysis a)
    {
        if (StrictJson.HasZero(a.SerialNumber, a.SubjectName, a.SubjectVersion))
        {
            return "$";
        }

        var index = a.Components.ToList().FindIndex(c => StrictJson.HasZero(c.BomRef, c.Type, c.Group, c.Name, c.Version, c.Purl));
        return index < 0 ? null : $"components[{index}]";
    }
}
