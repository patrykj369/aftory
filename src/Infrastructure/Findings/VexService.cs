// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using Aftory.Domain.Findings;
using Aftory.Domain.Platform;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.Findings;

public enum VexImportOutcome
{
    NotFound,
    Invalid,
    Previewed,
    Imported,
}

/// <summary>What one statement of a document leads to, or led to.</summary>
public sealed record VexItem(int Index, string? VulnerabilityId, string? Status, AssessmentOutcome? Outcome, VexStatementResult Result,
    int? Revision = null, string? Problem = null);

public sealed record VexImportResult(VexImportOutcome Outcome, VexDocument? Document = null, VexImport? Import = null,
    IReadOnlyList<VexItem>? Items = null, IReadOnlyList<VexIssue>? Issues = null);

/// <summary>
/// VEX import and export for one release (PSCP-061, FR-035). A statement never decides anything by itself: an import
/// writes at most a draft assessment revision per vulnerability, which counts only after a Security Manager approves
/// it (FR-031/032), and it never overwrites an open draft. Export contains approved assessments only.
/// </summary>
public sealed class VexService(AftoryDbContext db, ReleaseAssessments assessments, JoinedVulnerabilities joined, RawDocumentStore store, AuditLog audit,
    IClock clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Reads the document and says what importing it would do (dry run) or does it.</summary>
    public async Task<VexImportResult> ImportAsync(Guid releaseId, ReadOnlyMemory<byte> document, string fileName, bool dryRun, Guid? actor,
        CancellationToken ct)
    {
        if (!await db.Releases.AnyAsync(r => r.Id == releaseId, ct))
        {
            return new(VexImportOutcome.NotFound);
        }

        var (parsed, issues) = VexDocuments.Read(document.Span);
        if (parsed is null)
        {
            if (!dryRun)
            {
                audit.Add("vex.refused", db.CurrentTenantId, AuditOutcome.Denied, "release", releaseId.ToString(),
                    new { fileName = Name(fileName), issues = issues.Count });
                await db.SaveChangesAsync(ct);
            }

            return new(VexImportOutcome.Invalid, Issues: issues);
        }

        var (items, latest) = await PlanAsync(releaseId, parsed, ct);
        if (dryRun)
        {
            return new(VexImportOutcome.Previewed, parsed, Items: items);
        }

        var raw = await store.PutAsync(db.CurrentTenantId, new MemoryStream(document.ToArray(), writable: false),
            parsed.Format == VexFormat.Cyclonedx ? VexDocuments.CycloneDxMediaType : VexDocuments.OpenVexMediaType, ct);
        await db.SaveChangesAsync(ct);

        var importId = Guid.CreateVersion7();
        var refs = new List<string> { $"vex-import:{importId}" };
        if (parsed.DocumentId is { Length: > 0 } documentId)
        {
            refs.Add(Clip($"vex:{documentId}", 500));
        }

        var done = new List<VexItem>(items.Count);
        foreach (var item in items)
        {
            if (item.Result != VexStatementResult.DraftCreated || item.VulnerabilityId is null || item.Outcome is not { } outcome)
            {
                done.Add(item);
                continue;
            }

            var statement = parsed.Statements[item.Index];
            var result = await assessments.ReviseAsync(releaseId, item.VulnerabilityId, latest.GetValueOrDefault(item.VulnerabilityId),
                new AssessmentInput(outcome, Reason(parsed, statement), refs), actor, ct);
            done.Add(result.Outcome switch
            {
                ReviseOutcome.Created => item with { Revision = result.Assessment!.Revision },
                ReviseOutcome.PreconditionFailed => item with { Result = VexStatementResult.ChangedMeanwhile, Revision = result.CurrentRevision },
                _ => item with
                {
                    Result = VexStatementResult.Invalid,
                    Problem = result.Errors is null ? "Not accepted." : string.Join(" ", result.Errors.Values),
                },
            });
        }

        var import = new VexImport
        {
            Id = importId,
            TenantId = db.CurrentTenantId,
            ReleaseId = releaseId,
            Format = parsed.Format,
            FileName = Name(fileName),
            DocumentSha256 = raw.Sha256,
            Size = raw.Size,
            DocumentId = parsed.DocumentId,
            Author = parsed.Author,
            IssuedAt = parsed.IssuedAt,
            Statements = parsed.Statements.Count,
            DraftsCreated = done.Count(i => i.Result == VexStatementResult.DraftCreated),
            Results = JsonSerializer.Serialize(done.Select(i => new
            {
                i.Index,
                i.VulnerabilityId,
                i.Status,
                outcome = i.Outcome is { } o ? SnakeEnumPublic.ToWire(o) : null,
                result = SnakeEnumPublic.ToWire(i.Result),
                i.Revision,
                i.Problem,
            }), Json),
            ImportedAt = clock.UtcNow,
            ImportedBy = actor,
        };
        db.VexImports.Add(import);
        audit.Add("vex.imported", db.CurrentTenantId, objectType: "release", objectId: releaseId.ToString(),
            details: new
            {
                importId,
                format = SnakeEnumPublic.ToWire(parsed.Format),
                fileName = import.FileName,
                sha256 = raw.Sha256,
                statements = import.Statements,
                drafts = import.DraftsCreated,
            });
        await db.SaveChangesAsync(ct);
        return new(VexImportOutcome.Imported, parsed, import, done);
    }

    /// <summary>
    /// Decides per statement, without writing: a draft where the release has no decision or a different one, nothing
    /// where it already says the same, and nothing where a draft is open or the document contradicts itself.
    /// Returns the latest revision per vulnerability, which the writes then name as their precondition.
    /// </summary>
    private async Task<(List<VexItem> Items, Dictionary<string, int> Latest)> PlanAsync(Guid releaseId, VexDocument document, CancellationToken ct)
    {
        var usable = document.Statements.Where(s => s.Problem is null).ToList();
        var ids = usable.Select(s => s.VulnerabilityId!).Distinct(StringComparer.Ordinal).ToList();
        var rows = await db.Assessments.AsNoTracking()
            .Where(a => a.ReleaseId == releaseId)
            .Join(db.Vulnerabilities.Where(v => ids.Contains(v.Identifier)), a => a.VulnerabilityId, v => v.Id,
                (a, v) => new { v.Identifier, a.Revision, a.Status, a.Outcome })
            .ToListAsync(ct);
        var latest = rows.GroupBy(r => r.Identifier).ToDictionary(g => g.Key, g => g.MaxBy(r => r.Revision)!, StringComparer.Ordinal);
        var ambiguous = usable.GroupBy(s => s.VulnerabilityId!, StringComparer.Ordinal)
            .Where(g => g.Select(s => s.Outcome).Distinct().Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        var items = new List<VexItem>(document.Statements.Count);
        foreach (var s in document.Statements)
        {
            if (s.Problem is not null)
            {
                items.Add(new(s.Index, s.VulnerabilityId, s.Status, null, VexStatementResult.Invalid, Problem: s.Problem));
                continue;
            }

            var id = s.VulnerabilityId!;
            if (ambiguous.Contains(id))
            {
                items.Add(new(s.Index, id, s.Status, s.Outcome, VexStatementResult.Ambiguous,
                    Problem: "The document gives this vulnerability more than one status; decide it in Aftory."));
                continue;
            }

            latest.TryGetValue(id, out var current);
            // Repeats with the same status (one per product, typically) make one decision: the first one.
            if (!seen.Add(id))
            {
                continue;
            }

            var result = current switch
            {
                null => VexStatementResult.DraftCreated,
                { Status: AssessmentStatus.Draft } => VexStatementResult.OpenDraft,
                { Status: AssessmentStatus.Approved } when current.Outcome == s.Outcome => VexStatementResult.Unchanged,
                _ => VexStatementResult.DraftCreated,
            };
            items.Add(new(s.Index, id, s.Status, s.Outcome, result, current?.Revision));
        }

        return (items, latest.ToDictionary(p => p.Key, p => p.Value.Revision, StringComparer.Ordinal));
    }

    /// <summary>The draft's reason: where the statement came from and what it says, so the approver sees both.</summary>
    private static string Reason(VexDocument document, VexStatement statement)
    {
        var format = document.Format == VexFormat.Openvex ? "OpenVEX" : "CycloneDX VEX";
        var head = $"{format} statement: {statement.Status}";
        if (statement.Justification is { Length: > 0 } justification)
        {
            head += $" ({justification})";
        }

        if (document.Author is { Length: > 0 } author)
        {
            head += $", from {author}";
        }

        if (document.IssuedAt is { } issued)
        {
            head += $", issued {issued:yyyy-MM-dd}";
        }

        head += ".";
        return Clip(statement.Detail is { Length: > 0 } detail ? $"{head}\n{detail}" : head, 4000);
    }

    public async Task<IReadOnlyList<VexImport>?> HistoryAsync(Guid releaseId, CancellationToken ct) =>
        await db.Releases.AnyAsync(r => r.Id == releaseId, ct)
            ? await db.VexImports.AsNoTracking().Where(i => i.ReleaseId == releaseId)
                .OrderByDescending(i => i.ImportedAt).ThenByDescending(i => i.Id).Take(50).ToListAsync(ct)
            : null;

    public async Task<(Stream Document, VexImport Import)?> OpenAsync(Guid importId, CancellationToken ct) =>
        await db.VexImports.AsNoTracking().SingleOrDefaultAsync(i => i.Id == importId, ct) is { } import
            && await store.OpenAsync(import.DocumentSha256, ct) is { } stream
            ? (stream, import)
            : null;

    /// <summary>A VEX document with the release's approved assessments only; drafts and decisions under review are left out.</summary>
    public async Task<(byte[] Document, string FileName, int Statements)?> ExportAsync(Guid releaseId, VexFormat format, CancellationToken ct)
    {
        if (await BuildAsync(releaseId, format, ct) is not { } export)
        {
            return null;
        }

        // A VEX document is what a customer is told: record that it left, and what it contained.
        audit.Add("vex.exported", db.CurrentTenantId, objectType: "release", objectId: releaseId.ToString(),
            details: new { format = SnakeEnumPublic.ToWire(format), statements = export.Statements, sha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(export.Document)) });
        await db.SaveChangesAsync(ct);
        return export;
    }

    /// <summary>The same document without an audit entry, for a technical documentation package (PSCP-102), which is audited itself.</summary>
    internal Task<(byte[] Document, string FileName, int Statements)?> BuildAsync(Guid releaseId, VexFormat format, CancellationToken ct) =>
        BuildAsync(releaseId, format, null, ct);

    /// <summary>
    /// The document a customer reads through its own view (PSCP-103, docs/84 §3). Nobody looks at it before it leaves, so it
    /// says only what the customer may already know: "not affected", and anything about a vulnerability in
    /// <paramref name="disclosed"/>. The reasons and evidence references of an assessment are internal and stay out.
    /// </summary>
    internal Task<(byte[] Document, string FileName, int Statements)?> BuildForCustomerAsync(Guid releaseId, VexFormat format, IReadOnlySet<Guid> disclosed,
        CancellationToken ct) => BuildAsync(releaseId, format, disclosed, ct);

    /// <summary>Whether a customer may read an approved assessment: see <see cref="BuildForCustomerAsync"/>.</summary>
    internal static bool ForCustomer(AssessmentOutcome outcome, Guid vulnerabilityId, IReadOnlySet<Guid> disclosed) =>
        outcome == AssessmentOutcome.NotAffected || disclosed.Contains(vulnerabilityId);

    private async Task<(byte[] Document, string FileName, int Statements)?> BuildAsync(Guid releaseId, VexFormat format, IReadOnlySet<Guid>? disclosed,
        CancellationToken ct)
    {
        var subject = await db.Releases.AsNoTracking().Where(r => r.Id == releaseId)
            .Join(db.Products, r => r.ProductId, p => p.Id, (r, p) => new { p.ExternalId, p.Name, Release = r.ExternalId, r.RegisteredAt })
            .SingleOrDefaultAsync(ct);
        if (subject is null)
        {
            return null;
        }

        var tenant = db.CurrentTenantId;
        var author = await db.Tenants.AsNoTracking().Where(t => t.Id == tenant).Select(t => t.Name).SingleAsync(ct);
        var statements = (await CountingAsync([releaseId], ct))[releaseId]
            .Where(a => disclosed is null || ForCustomer(a.Outcome, a.VulnerabilityId, disclosed))
            .OrderBy(a => a.Identifier, StringComparer.Ordinal)
            .Select(a => disclosed is null
                ? new VexExportStatement(a.Identifier, a.Outcome, a.Reason, a.EvidenceRefs, a.ApprovedAt)
                : new VexExportStatement(a.Identifier, a.Outcome, CustomerReason(a.Outcome), [], a.ApprovedAt))
            .ToList();
        var exportSubject = new VexExportSubject(author, subject.ExternalId, subject.Name, subject.Release, subject.RegisteredAt);
        var bytes = format == VexFormat.Cyclonedx
            ? VexDocuments.WriteCycloneDx(exportSubject, statements)
            : VexDocuments.WriteOpenVex(exportSubject, statements);
        var stem = $"{subject.ExternalId}-{subject.Release}".Replace('/', '_');
        var name = format == VexFormat.Cyclonedx ? $"{stem}.vex.cdx.json" : $"{stem}.openvex.json";
        return (bytes, Name(name), statements.Count);
    }

    internal sealed record Counting(Guid ReleaseId, Guid VulnerabilityId, string Identifier, AssessmentOutcome Outcome, string Reason, IReadOnlyList<string> EvidenceRefs,
        DateTimeOffset ApprovedAt);

    /// <summary>
    /// The approved decisions that count, per release: one per vulnerability. Identifiers a person joined (ADR-038) give one
    /// statement under the primary one, and "under investigation" while their decisions differ, so a document never says two
    /// things about the same vulnerability.
    /// </summary>
    internal async Task<ILookup<Guid, Counting>> CountingAsync(IReadOnlyCollection<Guid> releaseIds, CancellationToken ct)
    {
        var approved = await db.Assessments.AsNoTracking().Where(a => releaseIds.Contains(a.ReleaseId) && a.Status == AssessmentStatus.Approved).ToListAsync(ct);
        var primaries = (await joined.GroupsAsync([.. approved.Select(a => a.VulnerabilityId)], ct)).Values.DistinctBy(g => g.PrimaryId).ToDictionary(g => g.PrimaryId);
        var ids = primaries.Keys.ToList();
        var names = await db.Vulnerabilities.AsNoTracking().Where(v => ids.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.Identifier, ct);
        return (await joined.AssessmentsAsync(ids, releaseIds, ct)).Where(e => e.Value.Outcome is not null)
            .Select(e => new Counting(e.Key.ReleaseId, e.Key.VulnerabilityId, names[e.Key.VulnerabilityId], e.Value.Outcome!.Value,
                e.Value.Basis?.Reason ?? "The assessments of the identifiers of this vulnerability differ; a new decision is needed.", e.Value.Basis?.EvidenceRefs ?? [],
                e.Value.Basis?.ApprovedAt ?? approved.Where(a => a.ReleaseId == e.Key.ReleaseId && primaries[e.Key.VulnerabilityId].Ids.Contains(a.VulnerabilityId)).Max(a => a.ApprovedAt)!.Value))
            .ToLookup(c => c.ReleaseId);
    }

    /// <summary>The formats ask for a reason with some states; this one repeats the state and nothing from the assessment.</summary>
    private static string CustomerReason(AssessmentOutcome outcome) => outcome switch
    {
        AssessmentOutcome.NotAffected => "The supplier assessed this release as not affected.",
        AssessmentOutcome.Affected => "The supplier assessed this release as affected. Follow the security notice about this vulnerability.",
        AssessmentOutcome.Fixed => "The supplier assessed this release as containing the fix.",
        _ => "The supplier has not reached a conclusion yet.",
    };

    private static string Name(string fileName)
    {
        var name = Path.GetFileName(fileName.Replace('\\', '/')).Trim();
        name = new string([.. name.Where(c => !char.IsControl(c))]);
        return name.Length == 0 ? "vex.json" : Clip(name, 200);
    }

    private static string Clip(string value, int max) => value.Length <= max ? value : value[..max];
}
