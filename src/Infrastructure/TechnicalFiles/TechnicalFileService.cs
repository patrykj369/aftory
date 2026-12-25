// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Advisories;
using Aftory.Domain.Findings;
using Aftory.Domain.Products;
using Aftory.Domain.TechnicalFiles;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Communications;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.Intake;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Aftory.Infrastructure.TechnicalFiles;

/// <summary>A new version of a document as a person gave it; <see cref="DocumentId"/> names the document it continues.</summary>
public sealed record TechnicalDocumentInput(Guid? DocumentId, string? Form, string? Kind, string? Scope, string? Title, string? Note, string? DocumentDate,
    string? Url, string? FileName, Stream? File);

public sealed record TechnicalDocumentView(TechnicalDocument Current, IReadOnlyList<TechnicalDocument> Versions);

public sealed record TechnicalFileOverview(Guid ReleaseId, DateTimeOffset EvaluatedAt, IReadOnlyList<ReadinessItem> Items, IReadOnlyList<TechnicalDocumentView> Documents,
    IReadOnlyList<TechnicalFile> Packages, IReadOnlyDictionary<Guid, string> Names);

public sealed record TechnicalFileDownload(Stream Content, string FileName);

/// <summary>
/// The technical documentation of a release (PSCP-102, docs/83): the documents people add, the readiness list, and the
/// package of both. Aftory keeps and counts; it does not read the documents, judge them or say that a release complies.
/// </summary>
public sealed partial class TechnicalFileService(AftoryDbContext db, ReleaseAssessments assessments, VexService vex, IntakeDesk intake, RawDocumentStore store,
    StorageOptions storage, AuditLog audit, IClock clock)
{
    /// <summary>Documents that apply to one release, withdrawn ones included.</summary>
    public const int MaxDocuments = 100;
    public const int MaxVersions = 200;

    private Guid Tenant => db.CurrentTenantId;

    public long MaxFileBytes => Math.Min(TechnicalDocuments.MaxFileBytes, storage.MaxDocumentBytes);

    public async Task<TechnicalFileOverview?> OverviewAsync(Guid releaseId, CancellationToken ct)
    {
        if (await db.Releases.AsNoTracking().Include(r => r.Artifacts).SingleOrDefaultAsync(r => r.Id == releaseId, ct) is not { } release)
        {
            return null;
        }

        var versions = await DocumentsAsync(release, ct);
        var current = Readiness.Current(versions);
        var facts = await FactsAsync(release, current, ct);
        var packages = await db.TechnicalFiles.AsNoTracking().Where(f => f.ReleaseId == releaseId).OrderByDescending(f => f.Number).Take(100).ToListAsync(ct);
        var people = versions.Select(d => d.CreatedBy).Concat(packages.Select(p => p.CreatedBy)).OfType<Guid>().Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName ?? u.Email ?? "—", ct);
        return new(releaseId, facts.At, Readiness.Evaluate(facts),
            [.. current.Select(c => new TechnicalDocumentView(c, [.. versions.Where(v => v.DocumentId == c.DocumentId).OrderByDescending(v => v.Version)]))], packages, names);
    }

    private Task<List<TechnicalDocument>> DocumentsAsync(Release release, CancellationToken ct) =>
        db.TechnicalDocuments.AsNoTracking().Where(d => d.ProductId == release.ProductId && (d.ReleaseId == null || d.ReleaseId == release.Id)).ToListAsync(ct);

    private async Task<ReadinessFacts> FactsAsync(Release release, IReadOnlyList<TechnicalDocument> documents, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var sbom = await db.SbomRevisions.AsNoTracking().Where(r => r.ReleaseId == release.Id).OrderByDescending(r => r.Revision).FirstOrDefaultAsync(ct);
        var (check, checkedAt) = await CheckAsync(release.Id, sbom, ct);
        var overview = await assessments.OverviewAsync(release.Id, ct) ?? [];
        var undecided = overview.Where(IsUndecided).ToList();
        var affected = overview.Where(o => o.Current is { Status: AssessmentStatus.Approved, Outcome: AssessmentOutcome.Affected }).ToList();
        var unclear = await db.AdvisoryMatches.CountAsync(m => m.ReleaseId == release.Id && m.State == AdvisoryMatchState.Candidate, ct);
        var ends = await SupportAsync(release, now, ct);
        var settings = await intake.SettingsAsync(ct);
        return new(now, release.PublishedAt ?? release.RegisteredAt, release.Artifacts.Count, sbom?.ComponentCount, check, checkedAt,
            undecided.Count, undecided.Count(o => o.Exploitation?.Kev is not null), affected.Count, affected.Count(o => o.Exploitation?.Kev is not null), unclear,
            ends.Count > 0, [.. ends.Select(e => e.Until)], settings.Contacts.Count > 0 || intake.FormAddress(settings) is not null, settings.PolicyUrl is not null,
            settings.SecurityTxtExpiresAt, documents);
    }

    /// <summary>Reported now or sent back to review, without an approved decision; an approved "unknown" is still no decision.</summary>
    private static bool IsUndecided(AssessmentOverview o) => o.Disagree || o.Current switch
    {
        { Status: AssessmentStatus.Approved, Outcome: not AssessmentOutcome.Unknown } => false,
        null when o.Latest is null => o.ReportedFindings > 0,
        _ => true,
    };

    private async Task<(VulnerabilityCheck Check, DateTimeOffset? At)> CheckAsync(Guid releaseId, SbomRevision? sbom, CancellationToken ct)
    {
        var imports = await db.FindingImports.AsNoTracking().Where(i => i.ReleaseId == releaseId && i.Status == FindingImportStatus.Accepted)
            .Select(i => new { i.SbomRevisionId, At = i.CompletedAt ?? i.CreatedAt }).ToListAsync(ct);
        var current = imports.Where(i => i.SbomRevisionId == sbom?.Id).Select(i => (DateTimeOffset?)i.At).Max();

        // Monitoring counts once it got past this SBOM and at least one advisory source was read: a release without a match
        // leaves no import behind, so the watermark is the only trace of "compared, nothing found".
        if (sbom is not null && await db.AdvisoryCorrelationStates.AsNoTracking().SingleOrDefaultAsync(ct) is { LastRunAt: { } run } state
            && state.SbomWatermark >= sbom.ImportedAt && await db.AdvisorySources.AnyAsync(s => s.LastSuccessAt != null, ct))
        {
            current = current is null || run > current ? run : current;
        }

        return current is not null ? (VulnerabilityCheck.Current, current)
            : imports.Count > 0 ? (VulnerabilityCheck.OlderSbom, imports.Max(i => i.At))
            : (VulnerabilityCheck.None, null);
    }

    /// <summary>The release's end of support in every channel of the policy in force. Kept only there (docs/42), never copied.</summary>
    private async Task<IReadOnlyList<(string Channel, DateTimeOffset? Until)>> SupportAsync(Release release, DateTimeOffset at, CancellationToken ct)
    {
        var revisions = await db.ReleaseLifecyclePolicies.AsNoTracking().Where(p => p.ProductId == release.ProductId).ToListAsync(ct);
        return LifecycleRules.InEffect(revisions, at) is { } policy
            ? [.. policy.Channels.SelectMany(c => c.Releases.Where(r => r.ReleaseId == release.Id).Select(r => (c.Name, r.SupportUntil)))]
            : [];
    }

    // ---- documents ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// Adds a document or its next version. <paramref name="mayDecide"/>: only a Security Manager or an Administrator
    /// states that a point does not apply or takes a document back.
    /// </summary>
    public async Task<NoticeResult<TechnicalDocument>> AddAsync(Guid releaseId, TechnicalDocumentInput input, bool mayDecide, Guid actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        static NoticeResult<TechnicalDocument> Invalid(string field, string detail) => NoticeResult.Invalid<TechnicalDocument>(field, detail);
        if (await db.Releases.AsNoTracking().SingleOrDefaultAsync(r => r.Id == releaseId, ct) is not { } release)
        {
            return NoticeResult.NotFound<TechnicalDocument>();
        }

        if (Parse<TechnicalDocumentForm>(input.Form) is not { } form)
        {
            return Invalid("form", "One of file, link, not_applicable, withdrawn.");
        }

        if (form is TechnicalDocumentForm.NotApplicable or TechnicalDocumentForm.Withdrawn && !mayDecide)
        {
            return new(NoticeOutcome.Forbidden, null, null, "Only an Administrator or a Security Manager may do this.");
        }

        var versions = await DocumentsAsync(release, ct);
        TechnicalDocument? earlier = null;
        if (input.DocumentId is { } id)
        {
            earlier = versions.Where(d => d.DocumentId == id).MaxBy(d => d.Version);
            if (earlier is null)
            {
                return Invalid("documentId", "No such document of this release.");
            }

            if (input.Kind is not null || input.Scope is not null)
            {
                return Invalid(input.Kind is not null ? "kind" : "scope", "A next version keeps the kind and the scope: leave the field out.");
            }

            if (earlier.Version >= MaxVersions)
            {
                return NoticeResult.Conflict<TechnicalDocument>($"A document can have at most {MaxVersions} versions.");
            }
        }
        else if (versions.Select(d => d.DocumentId).Distinct().Count() >= MaxDocuments)
        {
            return NoticeResult.Conflict<TechnicalDocument>($"A release can have at most {MaxDocuments} documents.");
        }

        if (form == TechnicalDocumentForm.Withdrawn && (earlier is null || earlier.Form == TechnicalDocumentForm.Withdrawn))
        {
            return Invalid("form", "Only a document that is in use can be withdrawn.");
        }

        var kind = earlier?.Kind ?? Parse<TechnicalDocumentKind>(input.Kind);
        if (kind is not { } about)
        {
            return Invalid("kind", $"One of {string.Join(", ", Enum.GetValues<TechnicalDocumentKind>().Select(SnakeEnumPublic.ToWire))}.");
        }

        if (form == TechnicalDocumentForm.NotApplicable && !TechnicalDocuments.MayNotApply(about))
        {
            return Invalid("form", "The regulation always asks for this point, so it cannot be marked as not applicable.");
        }

        if (earlier is null && input.Scope is not ("product" or "release"))
        {
            return Invalid("scope", "One of product, release.");
        }

        var title = string.IsNullOrWhiteSpace(input.Title) && earlier is not null ? earlier.Title : TechnicalDocuments.Title(input.Title);
        if (title is null)
        {
            return Invalid("title", $"Required, one line of at most {TechnicalDocuments.MaxTitle} characters.");
        }

        var note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim();
        if (note is not null && !TechnicalDocuments.IsNote(note))
        {
            return Invalid("note", $"At most {TechnicalDocuments.MaxNote} characters.");
        }

        if (note is null && form is TechnicalDocumentForm.NotApplicable or TechnicalDocumentForm.Withdrawn)
        {
            return Invalid("note", "Give the reason.");
        }

        DateOnly? date = null;
        if (!string.IsNullOrWhiteSpace(input.DocumentDate))
        {
            if (!DateOnly.TryParseExact(input.DocumentDate.Trim(), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None,
                    out var parsed) || parsed.Year < 1990 || parsed > DateOnly.FromDateTime(clock.UtcNow.UtcDateTime).AddDays(1))
            {
                return Invalid("date", "A date like 2026-12-23, not in the future.");
            }

            date = parsed;
        }

        var url = form == TechnicalDocumentForm.Link ? TechnicalDocuments.Url(input.Url) : null;
        if (form == TechnicalDocumentForm.Link ? url is null : !string.IsNullOrWhiteSpace(input.Url))
        {
            return Invalid("url", form == TechnicalDocumentForm.Link ? $"An https:// address of at most {TechnicalDocuments.MaxUrl} characters, without a user name."
                : "Only a link has an address.");
        }

        if (form != TechnicalDocumentForm.File && input.File is not null)
        {
            return Invalid("file", "Only the form \"file\" takes a file.");
        }

        var (file, problem) = form == TechnicalDocumentForm.File ? await StoreAsync(input, ct) : (null, null);
        if (problem is not null)
        {
            return problem;
        }

        var document = new TechnicalDocument
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            DocumentId = earlier?.DocumentId ?? Guid.CreateVersion7(),
            Version = (earlier?.Version ?? 0) + 1,
            ProductId = release.ProductId,
            ReleaseId = earlier is not null ? earlier.ReleaseId : input.Scope == "release" ? release.Id : null,
            Kind = about,
            Form = form,
            Title = title,
            FileName = file?.Name,
            FileSha256 = file?.Sha256,
            FileSize = file?.Size,
            Url = url,
            Note = note,
            DocumentDate = date,
            CreatedAt = clock.UtcNow,
            CreatedBy = actor,
        };
        db.TechnicalDocuments.Add(document);

        // The title, the note and the address stay out of the audit: they can say something about an open weakness.
        audit.Add("technical_document.added", Tenant, objectType: "technical_document", objectId: document.DocumentId.ToString(),
            details: new
            {
                releaseId,
                document.ProductId,
                document.Version,
                kind = SnakeEnumPublic.ToWire(about),
                form = SnakeEnumPublic.ToWire(form),
                scope = document.ReleaseId is null ? "product" : "release",
                sha256 = document.FileSha256,
                size = document.FileSize
            });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            return NoticeResult.Conflict<TechnicalDocument>("Somebody added a version at the same moment. Load the page again.");
        }

        return NoticeResult.Ok(document);
    }

    private async Task<((string Name, string Sha256, long Size)? File, NoticeResult<TechnicalDocument>? Problem)> StoreAsync(TechnicalDocumentInput input, CancellationToken ct)
    {
        static NoticeResult<TechnicalDocument> Invalid(string detail) => NoticeResult.Invalid<TechnicalDocument>("file", detail);
        if (input.File is not { Length: > 0 } content)
        {
            return (null, Invalid("Choose a file that is not empty."));
        }

        if (content.Length > MaxFileBytes)
        {
            return (null, Invalid($"A file can be at most {MaxFileBytes / (1024 * 1024)} MB."));
        }

        if (TechnicalDocuments.FileName(input.FileName) is not { } name)
        {
            return (null, Invalid($"The file needs a name of at most {TechnicalDocuments.MaxFileName} characters."));
        }

        var extension = TechnicalDocuments.Extension(name);
        if (!TechnicalDocuments.Extensions.Contains(extension))
        {
            return (null, Invalid($"Accepted file types: {string.Join(", ", TechnicalDocuments.Extensions)}."));
        }

        var start = new byte[1024];
        var read = await content.ReadAtLeastAsync(start, start.Length, throwOnEndOfStream: false, ct);
        content.Position = 0;
        if (!TechnicalDocuments.LooksLike(extension, start.AsSpan(0, read)))
        {
            return (null, Invalid($"The content does not look like a .{extension} file."));
        }

        var raw = await store.PutAsync(Tenant, content, "application/octet-stream", ct);
        return ((name, raw.Sha256, raw.Size), null);
    }

    /// <summary>One version's file exactly as it was added; the store checks its SHA-256 first.</summary>
    public async Task<(Stream Content, string FileName, string Sha256)?> OpenAsync(Guid versionId, CancellationToken ct)
    {
        var document = await db.TechnicalDocuments.AsNoTracking().SingleOrDefaultAsync(d => d.Id == versionId, ct);
        if (document is not { FileSha256: { } sha256, FileName: { } name } || await store.OpenAsync(sha256, ct) is not { } content)
        {
            return null;
        }

        audit.Add("technical_document.downloaded", Tenant, objectType: "technical_document", objectId: document.DocumentId.ToString(), details: new { document.Version, sha256 });
        await db.SaveChangesAsync(ct);
        return (content, name, sha256);
    }

    private static T? Parse<T>(string? wire) where T : struct, Enum =>
        Enum.GetValues<T>().Where(v => SnakeEnumPublic.ToWire(v) == wire).Select(v => (T?)v).FirstOrDefault();
}
