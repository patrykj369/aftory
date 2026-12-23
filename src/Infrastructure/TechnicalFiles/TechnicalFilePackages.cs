// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;
using Aftory.Domain.Findings;
using Aftory.Domain.Intake;
using Aftory.Domain.Products;
using Aftory.Domain.TechnicalFiles;
using Aftory.Infrastructure.Communications;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Aftory.Infrastructure.Products;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Aftory.Infrastructure.TechnicalFiles;

public sealed record ManifestSubject(string Organisation, string ProductExternalId, string ProductName, string ReleaseExternalId, string VersionLabel);

/// <summary>One file of a package. <see cref="Source"/> is aftory (written from what Aftory holds), sbom (as imported) or document (as a person added it).</summary>
public sealed record ManifestFile(string Path, string Sha256, long Size, string Source, string? Kind = null, string? Title = null, string? OriginalName = null, int? Version = null,
    string? DocumentDate = null);

/// <summary>What a reader might look for and will not find: gaps of the list, links and points marked as not applicable.</summary>
public sealed record ManifestGap(string Code, string Reference, string Reason, string Text, string? Title = null, string? Url = null, string? Note = null);

public sealed record ManifestCounts(int Ready, int Attention, int Missing, int NotApplicable);

public sealed record PackageManifest(int SchemaVersion, string Type, Guid Id, int Number, DateTimeOffset CreatedAt, string Language, ManifestSubject Subject, string Statement,
    ManifestCounts Readiness, IReadOnlyList<ManifestFile> Files, IReadOnlyList<ManifestGap> NotContained, IReadOnlyList<string> Limits);

public sealed partial class TechnicalFileService
{
    public const string ManifestName = "manifest.json";
    public const string SumsName = "SHA256SUMS";
    public const long MaxPackageBytes = 200L * 1024 * 1024;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        NewLine = "\n",
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

    private sealed record Part(ManifestFile File, byte[]? Content);

    /// <summary>
    /// Freezes what is known now into a package. Gaps do not stop it: the technical documentation is written over time, and
    /// the package says what is missing. Everything it holds is stored first, so a later download gives the same files.
    /// </summary>
    public async Task<NoticeResult<TechnicalFile>> CreatePackageAsync(Guid releaseId, string? language, Guid actor, CancellationToken ct)
    {
        if (await db.Releases.AsNoTracking().Include(r => r.Artifacts).SingleOrDefaultAsync(r => r.Id == releaseId, ct) is not { } release)
        {
            return NoticeResult.NotFound<TechnicalFile>();
        }

        if (language is not ("en" or "pl"))
        {
            return NoticeResult.Invalid<TechnicalFile>("language", "One of en, pl.");
        }

        var product = await db.Products.AsNoTracking().SingleAsync(p => p.Id == release.ProductId, ct);
        var organisation = await db.Tenants.AsNoTracking().Where(t => t.Id == Tenant).Select(t => t.Name).SingleAsync(ct);
        var documents = Readiness.Current(await DocumentsAsync(release, ct));
        var facts = await FactsAsync(release, documents, ct);
        var items = Readiness.Evaluate(facts);
        var subject = new ManifestSubject(organisation, product.ExternalId, product.Name, release.ExternalId, release.VersionLabel);
        var parts = await PartsAsync(release, subject, items, facts, language, ct);
        parts.AddRange(Documents(documents));

        var number = (await db.TechnicalFiles.Where(f => f.ReleaseId == releaseId).MaxAsync(f => (int?)f.Number, ct) ?? 0) + 1;
        var counts = new ManifestCounts(Count(items, ReadinessState.Ready), Count(items, ReadinessState.Attention), Count(items, ReadinessState.Missing),
            Count(items, ReadinessState.NotApplicable));
        var manifest = new PackageManifest(1, "aftory-technical-file", Guid.CreateVersion7(), number, facts.At, language, subject, TechnicalFileTexts.Statement(language), counts,
            [], Gaps(items, documents, language), TechnicalFileTexts.Limits(language));
        var page = TechnicalFileTexts.Html(manifest with { Files = [.. parts.Select(p => p.File)] }, items);
        parts.Insert(0, Written("index.html", page));
        manifest = manifest with { Files = [.. parts.Select(p => p.File)] };

        var size = parts.Sum(p => p.File.Size);
        if (size > MaxPackageBytes)
        {
            return NoticeResult.Conflict<TechnicalFile>($"The documents are larger than the {MaxPackageBytes / (1024 * 1024)} MB a package can have.");
        }

        if (parts.Find(p => p.Content?.LongLength > storage.MaxDocumentBytes) is { } large)
        {
            return NoticeResult.Conflict<TechnicalFile>($"{large.File.Path} is larger than one stored file can be.");
        }

        foreach (var part in parts.Where(p => p.Content is not null).DistinctBy(p => p.File.Sha256))
        {
            await store.PutAsync(Tenant, new MemoryStream(part.Content!, writable: false), "application/octet-stream", ct);
        }

        var text = JsonSerializer.Serialize(manifest, Json) + "\n";
        var file = new TechnicalFile
        {
            Id = manifest.Id,
            TenantId = Tenant,
            ReleaseId = releaseId,
            Number = number,
            Language = language,
            Manifest = text,
            ManifestSha256 = Sha256(Encoding.UTF8.GetBytes(text)),
            Files = parts.Count,
            Size = size,
            Missing = counts.Missing,
            Attention = counts.Attention,
            CreatedAt = facts.At,
            CreatedBy = actor,
        };
        db.TechnicalFiles.Add(file);
        audit.Add("technical_file.created", Tenant, objectType: "technical_file", objectId: file.Id.ToString(),
            details: new { releaseId, file.Number, file.Files, file.Size, file.Missing, file.Attention, file.ManifestSha256 });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            return NoticeResult.Conflict<TechnicalFile>("Somebody created a package at the same moment. Load the page again.");
        }

        return NoticeResult.Ok(file);
    }

    /// <summary>
    /// The package as a ZIP, put together in a temporary file: every file is checked against the manifest before the first
    /// byte leaves, so a damaged store gives an error (<see cref="DocumentIntegrityException"/>) and not a damaged package.
    /// </summary>
    public async Task<TechnicalFileDownload?> DownloadAsync(Guid id, CancellationToken ct)
    {
        if (await db.TechnicalFiles.AsNoTracking().SingleOrDefaultAsync(f => f.Id == id, ct) is not { } file)
        {
            return null;
        }

        var text = Encoding.UTF8.GetBytes(file.Manifest);
        if (Sha256(text) != file.ManifestSha256)
        {
            throw new DocumentIntegrityException(file.ManifestSha256);
        }

        var manifest = JsonSerializer.Deserialize<PackageManifest>(file.Manifest, Json)!;
        var sums = new StringBuilder();
        foreach (var entry in manifest.Files.Select(f => (f.Path, f.Sha256)).Append((Path: ManifestName, Sha256: file.ManifestSha256)).OrderBy(f => f.Path, StringComparer.Ordinal))
        {
            sums.Append(entry.Sha256).Append("  ").Append(entry.Path).Append('\n');
        }

        var output = store.CreateTemporary(Tenant);
        try
        {
            await using (var zip = await ZipArchive.CreateAsync(output, ZipArchiveMode.Create, leaveOpen: true, Encoding.UTF8, ct))
            {
                await WriteAsync(zip, ManifestName, new MemoryStream(text, writable: false), file.CreatedAt, ct);
                await WriteAsync(zip, SumsName, new MemoryStream(Encoding.UTF8.GetBytes(sums.ToString()), writable: false), file.CreatedAt, ct);
                foreach (var entry in manifest.Files)
                {
                    await WriteAsync(zip, entry.Path, await store.OpenAsync(entry.Sha256, ct) ?? throw new DocumentIntegrityException(entry.Sha256), file.CreatedAt, ct);
                }
            }

            audit.Add("technical_file.exported", Tenant, objectType: "technical_file", objectId: file.Id.ToString(), details: new { file.ReleaseId, file.Number, file.ManifestSha256 });
            await db.SaveChangesAsync(ct);
            output.Position = 0;
            return new(output, $"{Plain(manifest.Subject.ProductExternalId)}-{Plain(manifest.Subject.ReleaseExternalId)}-technical-file-{file.Number.ToString(CultureInfo.InvariantCulture)}.zip");
        }
        catch
        {
            await output.DisposeAsync();
            throw;
        }
    }

    private static async Task WriteAsync(ZipArchive zip, string path, Stream content, DateTimeOffset at, CancellationToken ct)
    {
        await using var from = content;
        var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
        entry.LastWriteTime = at.ToUniversalTime();
        await using var to = await entry.OpenAsync(ct);
        await from.CopyToAsync(to, ct);
    }

    private async Task<List<Part>> PartsAsync(Release release, ManifestSubject subject, IReadOnlyList<ReadinessItem> items, ReadinessFacts facts, string language, CancellationToken ct)
    {
        var parts = new List<Part>
        {
            Written("aftory/release.json", new
            {
                product = new { externalId = subject.ProductExternalId, name = subject.ProductName },
                release = new
                {
                    externalId = release.ExternalId,
                    release.VersionLabel,
                    release.PublishedAt,
                    release.RegisteredAt,
                    release.IdentityNote,
                    release.ManifestDigest,
                    artifacts = release.Artifacts.OrderBy(a => a.Name, StringComparer.Ordinal).Select(a => new { a.Name, a.Mvid, a.Algorithm, a.Digest }),
                },
            }),
            Written("aftory/readiness.json", new
            {
                evaluatedAt = facts.At,
                statement = TechnicalFileTexts.Statement(language),
                items = items.Select(i => new
                {
                    i.Code,
                    i.Reference,
                    state = SnakeEnumPublic.ToWire(i.State),
                    i.Reason,
                    i.Count,
                    i.Exploited,
                    i.Date,
                    title = TechnicalFileTexts.Title(i.Code, language),
                    text = TechnicalFileTexts.Reason(i, language),
                }),
            }),
            Written("aftory/support.json", new
            {
                evaluatedAt = facts.At,
                channels = (await SupportAsync(release, facts.At, ct)).Select(s => new { channel = s.Channel, supportUntil = s.Until }),
            }),
            Written("aftory/vulnerabilities.json", new
            {
                evaluatedAt = facts.At,
                check = SnakeEnumPublic.ToWire(facts.Check),
                facts.CheckedAt,
                facts.UnclearMatches,
                vulnerabilities = (await assessments.OverviewAsync(release.Id, ct) ?? []).OrderBy(o => o.VulnerabilityId, StringComparer.Ordinal).Select(o => new
                {
                    id = o.VulnerabilityId,
                    reportedFindings = o.ReportedFindings,
                    severity = o.HighestSeverity is { } s ? SnakeEnumPublic.ToWire(s) : null,
                    knownExploited = o.Exploitation?.Kev is not null,
                    decided = !IsUndecided(o) && o.Current is not null,
                    assessment = o.Current is { } a
                        ? new { outcome = SnakeEnumPublic.ToWire(a.Outcome), status = SnakeEnumPublic.ToWire(a.Status), a.Reason, a.EvidenceRefs, a.ApprovedAt, a.Revision }
                        : null,
                }),
            }),
        };

        var settings = await intake.SettingsAsync(ct);
        if (settings.Contacts.Count > 0 && settings.SecurityTxtExpiresAt is not null)
        {
            parts.Add(Written("aftory/security.txt", SecurityTxt.Render(settings, intake.FormAddress(settings))));
        }

        foreach (var format in new[] { VexFormat.Openvex, VexFormat.Cyclonedx })
        {
            if (await vex.BuildAsync(release.Id, format, ct) is { Statements: > 0 } export)
            {
                parts.Add(Written(format == VexFormat.Openvex ? "vex/release.openvex.json" : "vex/release.vex.cdx.json", export.Document));
            }
        }

        if (await db.SbomRevisions.AsNoTracking().Where(r => r.ReleaseId == release.Id).OrderByDescending(r => r.Revision).FirstOrDefaultAsync(ct) is { } sbom)
        {
            var size = await db.RawDocuments.Where(d => d.Sha256 == sbom.DocumentSha256).Select(d => d.Size).SingleAsync(ct);
            parts.Add(new(new($"sbom/release-r{sbom.Revision.ToString(CultureInfo.InvariantCulture)}{SbomFormats.FileExtension(sbom.Format)}", sbom.DocumentSha256, size, "sbom"), null));
        }

        return parts;
    }

    private static IEnumerable<Part> Documents(IReadOnlyList<TechnicalDocument> documents)
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in documents.Where(d => d.Form == TechnicalDocumentForm.File))
        {
            var kind = SnakeEnumPublic.ToWire(d.Kind);
            var name = TechnicalDocuments.PackageName(d.Version, d.FileName!);
            var path = $"documents/{kind}/{name}";
            for (var i = 2; !taken.Add(path); i++)
            {
                path = $"documents/{kind}/{Path.GetFileNameWithoutExtension(name)}-{i.ToString(CultureInfo.InvariantCulture)}{Path.GetExtension(name)}";
            }

            yield return new(new(path, d.FileSha256!, d.FileSize!.Value, "document", kind, d.Title, d.FileName, d.Version,
                d.DocumentDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), null);
        }
    }

    private static List<ManifestGap> Gaps(IReadOnlyList<ReadinessItem> items, IReadOnlyList<TechnicalDocument> documents, string language)
    {
        var gaps = items.Where(i => i.State == ReadinessState.Missing)
            .Select(i => new ManifestGap(i.Code, i.Reference, i.Reason, $"{TechnicalFileTexts.Title(i.Code, language)}: {TechnicalFileTexts.Reason(i, language)}")).ToList();
        var references = items.ToDictionary(i => i.Code, i => i.Reference);
        foreach (var d in documents.Where(d => d.Form is TechnicalDocumentForm.Link or TechnicalDocumentForm.NotApplicable))
        {
            var code = SnakeEnumPublic.ToWire(d.Kind);
            gaps.Add(new(code, references.GetValueOrDefault(code, "annex VII"), d.Form == TechnicalDocumentForm.Link ? "link_only" : "not_applicable",
                $"{TechnicalFileTexts.Title(code, language)}: {TechnicalFileTexts.Outside(d.Form, language)}", d.Title, d.Url, d.Note));
        }

        return gaps;
    }

    private static int Count(IReadOnlyList<ReadinessItem> items, ReadinessState state) => items.Count(i => i.State == state);

    private static Part Written(string path, object content) => Written(path, JsonSerializer.Serialize(content, Json) + "\n");

    private static Part Written(string path, string content) => Written(path, Encoding.UTF8.GetBytes(content));

    private static Part Written(string path, byte[] content) => new(new(path, Sha256(content), content.LongLength, "aftory"), content);

    private static string Sha256(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    private static string Plain(string value) => new([.. value.Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_')]);
}
