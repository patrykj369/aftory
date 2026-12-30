// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Security.Cryptography;
using System.Text.Json;
using Aftory.Domain.Findings;
using Aftory.Domain.Identity;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Aftory.Infrastructure.Products;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Aftory.Infrastructure.Findings;

public enum FindingSubmitOutcome
{
    Queued,
    /// <summary>The same import id with the same bytes was sent before: that import is returned.</summary>
    Duplicate,
    /// <summary>The import id was used before with other content.</summary>
    Conflict,
    NotFound,
    Invalid,
}

public sealed record FindingSubmitResult(FindingSubmitOutcome Outcome, FindingImportView? Import = null, IReadOnlyList<SbomIssue>? Issues = null);

/// <summary>Import counters. Ignored: results of a native report that are not dependency vulnerabilities (SARIF code or configuration rules, PSCP-088).</summary>
public sealed record FindingImportCounts(int Reported, int New, int SeenAgain, int NoLongerReported, int Ignored = 0);

public sealed record FindingImportView(FindingImport Import, JobState JobState, string? JobError);

public sealed record FindingView(Finding Finding, string VulnerabilityIdentifier, int Observations, bool? InCurrentSbom);

public sealed record FindingSummary(int Total, int Critical, int High, int Medium, int Low, int Unknown, int None, int NotReported);

public enum FindingState
{
    Reported,
    NotReported,
}

/// <summary>
/// SCA findings of a release, imported from scanner reports (FR-030, PSCP-014). The request stores the
/// raw report and queues it; the worker validates it against the contract schema and records findings.
/// A finding is never an assessment and never closes anything on its own.
/// </summary>
public sealed class FindingImports(AftoryDbContext db, ITenantScope scope, RawDocumentStore store, JobScheduler jobs, AuditLog audit, IClock clock)
{
    public const string JobType = "findings.import";
    public const string MediaType = "application/json";

    private Guid Tenant => scope.TenantId ?? throw new InvalidOperationException("Findings import used outside a tenant scope.");

    public Task<FindingSubmitResult> SubmitAsync(Guid releaseId, ReadOnlyMemory<byte> document, Guid? actor, CancellationToken ct) =>
        SubmitAsync(releaseId, document, FindingReportFormat.Aftory, null, actor, ct);

    /// <summary>
    /// Stores a report as sent. A native scanner report (PSCP-088) carries no import id or release: the import id comes
    /// from <paramref name="importId"/>, or else from the format and the SHA-256 of the bytes, so a re-upload of the same
    /// file is the same import.
    /// </summary>
    public async Task<FindingSubmitResult> SubmitAsync(Guid releaseId, ReadOnlyMemory<byte> document, FindingReportFormat format, string? importId,
        Guid? actor, CancellationToken ct)
    {
        var release = await db.Releases.AsNoTracking().Where(r => r.Id == releaseId).Select(r => new { r.ExternalId }).SingleOrDefaultAsync(ct);
        if (release is null)
        {
            return new(FindingSubmitOutcome.NotFound);
        }

        var sha = Convert.ToHexStringLower(SHA256.HashData(document.Span));
        FindingReportHeader? header;
        IReadOnlyList<SbomIssue> issues;
        if (format == FindingReportFormat.Aftory)
        {
            (header, issues) = FindingReportValidator.Precheck(document);
            if (header is not null && header.ReleaseExternalId != release.ExternalId)
            {
                issues = [new("releaseExternalId", $"The report is for \"{header.ReleaseExternalId}\", not for this release (\"{release.ExternalId}\").")];
            }
        }
        else
        {
            var id = importId ?? $"{SnakeEnumPublic.ToWire(format).Replace('_', '-')}-{sha[..16]}";
            issues = [.. new[] { FindingReportValidator.IsExternalId(id) ? null : new SbomIssue("importId", "1–128 characters, letters, digits and . _ : / -, starting with a letter or digit."),
                ScannerReports.Precheck(format, document) }.OfType<SbomIssue>()];
            header = new FindingReportHeader(id, release.ExternalId);
        }

        if (issues.Count > 0)
        {
            audit.Add("findings.rejected", Tenant, AuditOutcome.Denied, "release", releaseId.ToString(), new { stage = "precheck", issues = issues.Count });
            await db.SaveChangesAsync(ct);
            return new(FindingSubmitOutcome.Invalid, Issues: issues);
        }

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await SubmitOnceAsync(releaseId, header!.ImportId, format, sha, document, actor, ct);
            }
            catch (DbUpdateException ex) when (attempt == 0 && ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // A concurrent upload with the same import id won the race; the second pass sees it.
                db.ChangeTracker.Clear();
            }
        }
    }

    private async Task<FindingSubmitResult> SubmitOnceAsync(Guid releaseId, string sourceImportId, FindingReportFormat format, string sha,
        ReadOnlyMemory<byte> document, Guid? actor, CancellationToken ct)
    {
        var earlier = await db.FindingImports.AsNoTracking().SingleOrDefaultAsync(i => i.ReleaseId == releaseId && i.SourceImportId == sourceImportId, ct);
        if (earlier is not null)
        {
            return earlier.DocumentSha256 == sha
                ? new(FindingSubmitOutcome.Duplicate, await ViewAsync(earlier, ct))
                : new(FindingSubmitOutcome.Conflict, await ViewAsync(earlier, ct));
        }

        await using var content = new MemoryStream(document.ToArray(), writable: false);
        var raw = await store.PutAsync(Tenant, content, MediaType, ct);
        var importId = Guid.CreateVersion7();
        var job = await jobs.EnqueueAsync(Tenant, JobType, new { importId }, $"{releaseId:N}:{sourceImportId}", ct: ct);
        var import = new FindingImport
        {
            Id = importId,
            TenantId = Tenant,
            ReleaseId = releaseId,
            SourceImportId = sourceImportId,
            Format = format,
            DocumentSha256 = raw.Sha256,
            Size = raw.Size,
            JobId = job.Id,
            CreatedAt = clock.UtcNow,
            CreatedBy = actor,
        };
        db.FindingImports.Add(import);
        audit.Add("findings.submitted", Tenant, objectType: "release", objectId: releaseId.ToString(),
            details: new { importId, sourceImportId, format = SnakeEnumPublic.ToWire(format), sha256 = raw.Sha256, size = raw.Size });
        await db.SaveChangesAsync(ct);
        return new(FindingSubmitOutcome.Queued, new FindingImportView(import, job.State, null));
    }

    private async Task<FindingImportView> ViewAsync(FindingImport import, CancellationToken ct)
    {
        var job = await db.Jobs.AsNoTracking().Where(j => j.Id == import.JobId).Select(j => new { j.State, j.LastError }).SingleAsync(ct);
        return new(import, job.State, job.LastError);
    }

    public async Task<FindingImportView?> FindImportAsync(Guid importId, CancellationToken ct) =>
        await db.FindingImports.AsNoTracking().SingleOrDefaultAsync(i => i.Id == importId, ct) is { } import ? await ViewAsync(import, ct) : null;

    public async Task<IReadOnlyList<FindingImportView>?> ImportsAsync(Guid releaseId, CancellationToken ct)
    {
        if (!await db.Releases.AnyAsync(r => r.Id == releaseId, ct))
        {
            return null;
        }

        return await db.FindingImports.AsNoTracking().Where(i => i.ReleaseId == releaseId)
            .OrderByDescending(i => i.CreatedAt).ThenByDescending(i => i.Id).Take(50)
            .Select(i => new FindingImportView(i,
                db.Jobs.Where(j => j.Id == i.JobId).Select(j => j.State).First(),
                db.Jobs.Where(j => j.Id == i.JobId).Select(j => j.LastError).First()))
            .ToListAsync(ct);
    }

    /// <summary>The stored original report, re-hashed on read; null when the import is not this tenant's.</summary>
    public async Task<(FindingImport Import, Stream Document)?> OpenDocumentAsync(Guid importId, CancellationToken ct) =>
        await db.FindingImports.AsNoTracking().SingleOrDefaultAsync(i => i.Id == importId, ct) is { } import
            && await store.OpenAsync(import.DocumentSha256, ct) is { } stream
            ? (import, stream)
            : null;

    /// <summary>
    /// Findings of a release, most urgent first. <paramref name="query"/> matches the vulnerability id,
    /// component name or package URL. Whether the component is in the current SBOM is computed on read.
    /// </summary>
    public async Task<(IReadOnlyList<FindingView> Items, FindingSummary Summary, int Filtered)?> FindingsAsync(Guid releaseId, Severity? severity,
        FindingState? state, string? query, int skip, int take, CancellationToken ct)
    {
        if (!await db.Releases.AnyAsync(r => r.Id == releaseId, ct))
        {
            return null;
        }

        var all = db.Findings.AsNoTracking().Where(f => f.ReleaseId == releaseId);
        var counts = await all.GroupBy(f => new { f.Severity, Missing = f.NotReportedSince != null })
            .Select(g => new { g.Key.Severity, g.Key.Missing, Count = g.Count() }).ToListAsync(ct);
        int Reported(Severity s) => counts.Where(c => c.Severity == s && !c.Missing).Sum(c => c.Count);
        var summary = new FindingSummary(counts.Sum(c => c.Count), Reported(Severity.Critical), Reported(Severity.High), Reported(Severity.Medium),
            Reported(Severity.Low), Reported(Severity.Unknown), Reported(Severity.None), counts.Where(c => c.Missing).Sum(c => c.Count));

        var filtered = all;
        if (severity is { } s)
        {
            filtered = filtered.Where(f => f.Severity == s);
        }

        filtered = state switch
        {
            FindingState.Reported => filtered.Where(f => f.NotReportedSince == null),
            FindingState.NotReported => filtered.Where(f => f.NotReportedSince != null),
            _ => filtered,
        };

        if (!string.IsNullOrWhiteSpace(query))
        {
            var pattern = SqlPattern.Holding(query);
            var plain = SqlPattern.Plain(pattern);
            filtered = filtered.Where(f => EF.Functions.ILike(SqlPattern.Plain(f.ComponentName), plain, SqlPattern.Escape) || (f.ComponentPurl != null && EF.Functions.ILike(f.ComponentPurl, pattern, SqlPattern.Escape))
                || db.Vulnerabilities.Any(v => v.Id == f.VulnerabilityId && EF.Functions.ILike(v.Identifier, pattern, SqlPattern.Escape)));
        }

        var page = await filtered
            .Join(db.Vulnerabilities, f => f.VulnerabilityId, v => v.Id, (f, v) => new { f, v.Identifier })
            .OrderBy(x => x.f.NotReportedSince != null).ThenBy(x => x.f.Severity).ThenBy(x => x.Identifier).ThenBy(x => x.f.ComponentKey).ThenBy(x => x.f.Id)
            .Skip(skip).Take(take)
            .Select(x => new { x.f, x.Identifier, Observations = db.FindingObservations.Count(o => o.FindingId == x.f.Id) })
            .ToListAsync(ct);

        var current = await db.SbomRevisions.AsNoTracking().Where(r => r.ReleaseId == releaseId).OrderByDescending(r => r.Revision)
            .Select(r => (Guid?)r.Id).FirstOrDefaultAsync(ct);
        HashSet<string>? inSbom = null;
        if (current is { } revisionId && page.Count > 0)
        {
            var purls = page.Where(p => p.f.ComponentPurl != null).Select(p => p.f.ComponentPurl!).Distinct().ToList();
            var names = page.Select(p => p.f.ComponentName).Distinct().ToList();
            var components = await db.SbomComponents.AsNoTracking()
                .Where(c => c.RevisionId == revisionId && ((c.Purl != null && purls.Contains(c.Purl)) || names.Contains(c.Name)))
                .Select(c => new { c.Purl, c.Name, c.Version }).ToListAsync(ct);
            inSbom = [.. components.Where(c => c.Purl != null).Select(c => c.Purl!), .. components.Select(c => $"{c.Name}@{c.Version}")];
        }

        var items = page.Select(p => new FindingView(p.f, p.Identifier, p.Observations,
            inSbom is null ? null : inSbom.Contains(p.f.ComponentKey) || inSbom.Contains($"{p.f.ComponentName}@{p.f.ComponentVersion}"))).ToList();
        return (items, summary, await filtered.CountAsync(ct));
    }
}

/// <summary>Worker side: schema validation, then findings recorded in one transaction, or the reasons the report was refused.</summary>
public sealed class FindingImportHandler(AftoryDbContext db, RawDocumentStore store, FindingReportValidator validator, AuditLog audit, Outbox outbox, IClock clock)
    : IJobHandler
{
    /// <summary>A report from a scanner whose clock runs a little ahead is still accepted.</summary>
    public static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(5);

    public string Type => FindingImports.JobType;

    public async Task HandleAsync(Job job, CancellationToken ct)
    {
        var importId = JsonDocument.Parse(job.Payload).RootElement.GetProperty("importId").GetGuid();
        var import = await db.FindingImports.SingleAsync(i => i.Id == importId, ct);
        if (import.Status != FindingImportStatus.Queued)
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

        var now = clock.UtcNow;
        var ignored = 0;
        IReadOnlyList<SbomIssue> issues;
        FindingReport? report = null;
        if (import.Format == FindingReportFormat.Aftory)
        {
            (report, issues) = await validator.AnalyzeAsync(document, ct);
        }
        else
        {
            // A native report (PSCP-088) is translated into findings import v1 and then checked like one.
            var release = await db.Releases.AsNoTracking().Where(r => r.Id == import.ReleaseId).Select(r => r.ExternalId).SingleAsync(ct);
            var converted = ScannerReports.Convert(import.Format, document, import.SourceImportId, release, import.CreatedAt);
            ignored = converted.Ignored;
            issues = converted.Issues;
            if (converted.Document is { } translated)
            {
                (report, issues) = await validator.AnalyzeAsync(translated, ct);
            }
        }

        Guid? sbomRevisionId = null;
        if (report is not null)
        {
            var checks = new List<SbomIssue>();
            if (report.ScannedAt > now + ClockSkew)
            {
                checks.Add(new("scannedAt", "Cannot be in the future."));
            }

            if (report.SbomDocumentDigest is { } digest)
            {
                sbomRevisionId = await db.SbomRevisions.Where(r => r.ReleaseId == import.ReleaseId && r.DocumentSha256 == digest)
                    .OrderByDescending(r => r.Revision).Select(r => (Guid?)r.Id).FirstOrDefaultAsync(ct);
                if (sbomRevisionId is null)
                {
                    checks.Add(new("sbomDocumentDigest", "No SBOM revision of this release has this digest."));
                }
            }

            issues = checks;
        }

        if (issues.Count > 0)
        {
            import.Status = FindingImportStatus.Rejected;
            import.Errors = JsonSerializer.Serialize(issues, JsonSerializerOptions.Web);
            import.CompletedAt = now;
            audit.Add("findings.rejected", import.TenantId, AuditOutcome.Denied, "release", import.ReleaseId.ToString(),
                new { stage = "schema", importId, issues = issues.Count });
            await db.SaveChangesAsync(ct);
            return;
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // One import at a time per tenant: vulnerabilities are shared by releases, and "not reported any more"
        // must be decided against the findings as the previous import left them.
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"findings:" + import.TenantId.ToString("N")}, 0))", ct);
        var (recorded, dropped) = await RecordAsync(import, report!, now, ct);
        var counts = recorded with { Ignored = ignored };
        import.Status = FindingImportStatus.Accepted;
        import.ScannerName = report!.ScannerName;
        import.ScannerVersion = report.ScannerVersion;
        import.ScannerDatabase = report.ScannerDatabase;
        import.ScannedAt = report.ScannedAt;
        import.SbomRevisionId = sbomRevisionId;
        import.Counts = JsonSerializer.Serialize(counts, JsonSerializerOptions.Web);
        import.CompletedAt = now;
        audit.Add("findings.imported", import.TenantId, objectType: "release", objectId: import.ReleaseId.ToString(),
            details: new { importId, counts.Reported, counts.New, counts.SeenAgain, counts.NoLongerReported });
        // Assessments (PSCP-015) review new findings and findings that are no longer reported; nothing is decided here.
        outbox.Add("findings.imported", import.TenantId,
            new { releaseId = import.ReleaseId, importId, counts.New, counts.NoLongerReported, notReportedVulnerabilityIds = dropped });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task<(FindingImportCounts Counts, IReadOnlyList<Guid> NotReportedVulnerabilityIds)> RecordAsync(FindingImport import, FindingReport report, DateTimeOffset now, CancellationToken ct)
    {
        // The same vulnerability in the same component twice in one report is one finding; the first entry counts.
        var entries = report.Findings.DistinctBy(e => (e.VulnerabilityId, e.ComponentKey)).ToList();

        var identifiers = entries.Select(e => e.VulnerabilityId).Distinct().ToList();
        var vulnerabilities = await db.Vulnerabilities.Where(v => identifiers.Contains(v.Identifier)).ToDictionaryAsync(v => v.Identifier, v => v.Id, ct);
        foreach (var id in identifiers.Where(i => !vulnerabilities.ContainsKey(i)))
        {
            var v = new Vulnerability
            {
                Id = Guid.CreateVersion7(),
                TenantId = import.TenantId,
                Identifier = id,
                Namespace = FindingReportValidator.NamespaceOf(id),
                FirstSeenAt = now,
            };
            db.Vulnerabilities.Add(v);
            vulnerabilities[id] = v.Id;
        }

        var existing = await db.Findings.Where(f => f.ReleaseId == import.ReleaseId && f.Scanner == report.ScannerName)
            .ToDictionaryAsync(f => (f.VulnerabilityId, f.ComponentKey), ct);
        int created = 0, seenAgain = 0, missing = 0;
        var dropped = new HashSet<Guid>();
        var reported = new HashSet<Guid>();
        foreach (var e in entries)
        {
            var key = (vulnerabilities[e.VulnerabilityId], e.ComponentKey);
            if (existing.TryGetValue(key, out var finding))
            {
                seenAgain++;
                if (report.ScannedAt >= finding.LastSeenAt)
                {
                    finding.Severity = e.Severity;
                    finding.Aliases = [.. e.Aliases];
                    finding.AdvisoryUrl = e.AdvisoryUrl;
                    finding.SourceFindingId = e.SourceFindingId;
                    finding.LastSeenAt = report.ScannedAt;
                    finding.LastImportId = import.Id;
                    finding.NotReportedSince = null;
                    finding.NotReportedImportId = null;
                }
                else if (report.ScannedAt < finding.FirstSeenAt)
                {
                    // A late upload of an older scan: it only moves the first sighting back.
                    finding.FirstSeenAt = report.ScannedAt;
                    finding.FirstImportId = import.Id;
                }
            }
            else
            {
                created++;
                finding = new Finding
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = import.TenantId,
                    ReleaseId = import.ReleaseId,
                    VulnerabilityId = key.Item1,
                    Scanner = report.ScannerName,
                    ComponentKey = e.ComponentKey,
                    ComponentName = e.ComponentName,
                    ComponentVersion = e.ComponentVersion,
                    ComponentPurl = e.Purl,
                    Severity = e.Severity,
                    Aliases = [.. e.Aliases],
                    AdvisoryUrl = e.AdvisoryUrl,
                    SourceFindingId = e.SourceFindingId,
                    FirstSeenAt = report.ScannedAt,
                    LastSeenAt = report.ScannedAt,
                    FirstImportId = import.Id,
                    LastImportId = import.Id,
                };
                db.Findings.Add(finding);
            }

            reported.Add(finding.Id);
            db.FindingObservations.Add(new FindingObservation
            {
                TenantId = import.TenantId,
                FindingId = finding.Id,
                ImportId = import.Id,
                Position = e.Position,
                Severity = e.Severity,
                ScannedAt = report.ScannedAt,
            });
        }

        // A newer scan by the same scanner that no longer lists a finding: flag it for review, never "fixed" (T-SCA-02).
        foreach (var finding in existing.Values.Where(f => !reported.Contains(f.Id) && f.LastSeenAt < report.ScannedAt))
        {
            if (finding.NotReportedSince is null || report.ScannedAt < finding.NotReportedSince)
            {
                if (finding.NotReportedSince is null)
                {
                    missing++;
                    dropped.Add(finding.VulnerabilityId);
                }

                finding.NotReportedSince = report.ScannedAt;
                finding.NotReportedImportId = import.Id;
            }
        }

        return (new FindingImportCounts(entries.Count, created, seenAgain, missing), [.. dropped]);
    }
}
