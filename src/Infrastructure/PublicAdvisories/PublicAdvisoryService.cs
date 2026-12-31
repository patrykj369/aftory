// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Aftory.Domain.Advisories;
using Aftory.Domain.Communications;
using Aftory.Domain.Findings;
using Aftory.Domain.Intake;
using Aftory.Domain.PublicAdvisories;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Communications;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Infrastructure.PublicAdvisories;

public sealed record PublicAdvisorySummary(PublicAdvisory Advisory, string ProductName, string VulnerabilityIdentifier);

/// <summary>
/// A release as the advisory would show it. The basis says where the outcome comes from: assessment (approved by a
/// person), review (an approved assessment that needs a new look) or match (only monitoring says so); the last two are
/// published as under investigation, never as affected.
/// </summary>
public sealed record AdvisoryRelease(Guid ReleaseId, string Version, AssessmentOutcome Outcome, string Basis, bool LeftOut, string ExternalId);

/// <summary>Why nothing can be prepared yet, as a code and the word it is about.</summary>
public sealed record AdvisoryIssue(string Code, string? Subject = null, string? Kind = null);

public sealed record PublishedVersion(int Number, string Summary, DateTimeOffset ReleasedAt, string Sha256, string SigningKeyFingerprint, int SourceRevision,
    string SourceSha256, DateTimeOffset PublishedAt, string? PublishedByName);

public sealed record PublicAdvisoryDetail(PublicAdvisory Advisory, string ProductName, string VulnerabilityIdentifier, int? ApprovedRevision,
    DateTimeOffset? ApprovedAt, string? ApprovedByName, IReadOnlyList<AdvisoryRelease> Releases, IReadOnlyList<AdvisoryIssue> Issues, string FileName,
    string? Address, bool DiffersFromPublished, string? EditedByName, string? PreparedByName, IReadOnlyList<PublishedVersion> Versions);

public sealed record AdvisoryTextInput(int? Revision, string? Title, string? Description, RemediationKind? Remediation, string? RemediationText,
    string? RemediationUrl, IReadOnlyList<Guid>? LeftOutReleases, IReadOnlyList<string>? AllowedWords);

public sealed record AdvisorySettingsInput(int? Revision, string? PublisherName, string? PublisherNamespace, string? BaseUrl, string? IdPrefix,
    string? ContactDetails, string? SigningKey);

public sealed record AdvisoryFile(byte[] Content, string ContentType, string Name);

/// <summary>
/// Public security advisories (PSCP-100, docs/82): made from an approved customer notice, without any customer, checked
/// against the official schema, signed outside Aftory and published by a person. A published version never changes; a
/// correction is the next version. Aftory does not put anything on the internet: the organisation does.
/// </summary>
public sealed partial class PublicAdvisoryService(AftoryDbContext db, CommunicationService notices, JoinedVulnerabilities joined, CsafSchema schema, AuditLog audit, IClock clock)
{
    /// <summary>The document carries the date it was prepared; a signature that comes much later needs a new one.</summary>
    public static readonly TimeSpan PreparedFor = TimeSpan.FromDays(7);

    public const int MaxWords = 20;

    private Guid Tenant => db.CurrentTenantId;

    // ---- settings ----------------------------------------------------------------------------------------------------

    public async Task<PublicAdvisorySettings?> SettingsAsync(CancellationToken ct) => await db.PublicAdvisorySettings.AsNoTracking().SingleOrDefaultAsync(ct);

    public async Task<NoticeResult<PublicAdvisorySettings>> SaveSettingsAsync(AdvisorySettingsInput input, Guid actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        static NoticeResult<PublicAdvisorySettings> Invalid(string field, string detail) => NoticeResult.Invalid<PublicAdvisorySettings>(field, detail);
        var name = input.PublisherName?.Trim() ?? "";
        if (name.Length is 0 or > 200 || name.Any(char.IsControl))
        {
            return Invalid("publisherName", "Required, one line of at most 200 characters.");
        }

        if (DisclosureContacts.Https(input.PublisherNamespace) is not { } ns)
        {
            return Invalid("publisherNamespace", "An https:// address your organisation controls, at most 300 characters.");
        }

        if (DisclosureContacts.Https(input.BaseUrl) is not { } address || address.Contains('?', StringComparison.Ordinal) || address.Contains('#', StringComparison.Ordinal))
        {
            return Invalid("baseUrl", "An https:// folder address without a query, at most 300 characters.");
        }

        var prefix = input.IdPrefix?.Trim() ?? "";
        if (!Prefix().IsMatch(prefix))
        {
            return Invalid("idPrefix", "2 to 40 letters, digits and hyphens, starting with a letter and not ending with a hyphen.");
        }

        var contact = string.IsNullOrWhiteSpace(input.ContactDetails) ? null : input.ContactDetails.Trim();
        if (contact is { Length: > 500 } || contact?.Any(c => char.IsControl(c) && c != '\n') == true)
        {
            return Invalid("contactDetails", "At most 500 characters.");
        }

        var now = clock.UtcNow;
        var (key, problem) = OpenPgp.ReadKey(input.SigningKey, now);
        if (key is null)
        {
            return Invalid("signingKey", problem!);
        }

        var settings = await db.PublicAdvisorySettings.SingleOrDefaultAsync(ct);
        if ((settings?.Revision ?? 0) != input.Revision)
        {
            return NoticeResult.Conflict<PublicAdvisorySettings>("Somebody changed these settings in the meantime. Load them again.");
        }

        address = address.EndsWith('/') ? address : address + "/";
        var armoured = input.SigningKey!.Trim().ReplaceLineEndings("\n") + "\n";
        if (settings is null)
        {
            settings = new PublicAdvisorySettings
            {
                TenantId = Tenant,
                PublisherName = name,
                PublisherNamespace = ns,
                BaseUrl = address,
                IdPrefix = prefix,
                SigningKey = armoured,
                SigningKeyFingerprint = key.Fingerprint,
            };
            db.PublicAdvisorySettings.Add(settings);
        }

        settings.PublisherName = name;
        settings.PublisherNamespace = ns;
        settings.BaseUrl = address;
        settings.IdPrefix = prefix;
        settings.ContactDetails = contact;
        settings.SigningKey = armoured;
        settings.SigningKeyFingerprint = key.Fingerprint;
        settings.Revision++;
        settings.UpdatedAt = now;
        settings.UpdatedBy = actor;
        audit.Add("public_advisory.settings_changed", Tenant, objectType: "public_advisory_settings", objectId: Tenant.ToString(),
            details: new { settings.PublisherNamespace, settings.BaseUrl, settings.IdPrefix, signingKey = key.Fingerprint });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return NoticeResult.Conflict<PublicAdvisorySettings>("Somebody changed these settings in the meantime. Load them again.");
        }

        return NoticeResult.Ok(settings);
    }

    // ---- reading -----------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<PublicAdvisorySummary>> ListAsync(CancellationToken ct)
    {
        var rows = await (from a in db.PublicAdvisories.AsNoTracking()
                          join p in db.Products.AsNoTracking() on a.ProductId equals p.Id
                          join v in db.Vulnerabilities.AsNoTracking() on a.VulnerabilityId equals v.Id
                          orderby a.Year descending, a.Sequence descending
                          select new { a, p.Name, v.Identifier }).Take(500).ToListAsync(ct);
        return [.. rows.Select(r => new PublicAdvisorySummary(r.a, r.Name, r.Identifier))];
    }

    public async Task<PublicAdvisoryDetail?> DetailAsync(Guid id, CancellationToken ct)
    {
        if (await db.PublicAdvisories.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, ct) is not { } advisory)
        {
            return null;
        }

        var facts = await FactsAsync(advisory, ct);
        var versions = await VersionsAsync(id, ct);
        var names = await NamesAsync([.. versions.Select(v => v.PublishedBy), facts.Notice.ApprovedBy, advisory.EditedBy, advisory.PreparedBy], ct);
        string? Name(Guid? user) => user is { } u ? names.GetValueOrDefault(u) : null;
        var differs = versions.Count > 0 && facts.Settings is not null
            && Sha256(CsafDocuments.Write(Compose(advisory, facts, History(versions)))) != versions[^1].Sha256;
        return new PublicAdvisoryDetail(advisory, facts.ProductName, facts.Vulnerability, facts.Notice.ApprovedRevision, facts.Notice.ApprovedAt,
            Name(facts.Notice.ApprovedBy), facts.Releases, await IssuesAsync(advisory, facts, null, ct), CsafDocuments.FileName(advisory.TrackingId),
            facts.Settings is { } s ? CsafDocuments.Address(s.BaseUrl, advisory.Year, advisory.TrackingId) : null, differs, Name(advisory.EditedBy),
            Name(advisory.PreparedBy), [.. versions.AsEnumerable().Reverse().Select(v => new PublishedVersion(v.Number, v.Summary, v.ReleasedAt, v.Sha256,
                v.SigningKeyFingerprint, v.SourceRevision, v.SourceSha256, v.PublishedAt, Name(v.PublishedBy)))]);
    }

    /// <summary>The prepared document, to be signed (json) or read before publishing (html).</summary>
    public async Task<AdvisoryFile?> PreparedFileAsync(Guid id, string kind, CancellationToken ct)
    {
        if (await db.PublicAdvisories.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, ct) is not { PreparedDocument: { } document } advisory)
        {
            return null;
        }

        var name = CsafDocuments.FileName(advisory.TrackingId);
        if (kind == "json")
        {
            return new(Encoding.UTF8.GetBytes(document), "application/json", name);
        }

        var facts = await FactsAsync(advisory, ct);
        if (kind != "html" || facts.Settings is null)
        {
            return null;
        }

        var history = History(await VersionsAsync(id, ct)).Append(Next(advisory)).ToList();
        return Page(advisory, facts, history, advisory.PreparedSha256!);
    }

    public async Task<AdvisoryFile?> PublishedFileAsync(Guid id, int number, string kind, CancellationToken ct)
    {
        var found = await (from v in db.PublicAdvisoryVersions.AsNoTracking()
                           join a in db.PublicAdvisories.AsNoTracking() on v.AdvisoryId equals a.Id
                           where v.AdvisoryId == id && v.Number == number
                           select new { v, a.TrackingId }).SingleOrDefaultAsync(ct);
        if (found is null)
        {
            return null;
        }

        var name = CsafDocuments.FileName(found.TrackingId);
        static AdvisoryFile Text(string content, string name) => new(Encoding.UTF8.GetBytes(content), "text/plain; charset=utf-8", name);
        return kind switch
        {
            "json" => new(Encoding.UTF8.GetBytes(found.v.Document), "application/json", name),
            "html" => new(Encoding.UTF8.GetBytes(found.v.Html), "text/html; charset=utf-8", Path.ChangeExtension(name, ".html")),
            "asc" => Text(found.v.Signature, name + ".asc"),
            "sha256" => Text($"{found.v.Sha256}  {name}\n", name + ".sha256"),
            "sha512" => Text($"{found.v.Sha512}  {name}\n", name + ".sha512"),
            _ => null,
        };
    }

    // ---- a person's steps --------------------------------------------------------------------------------------------

    /// <summary>Starts the advisory of a notice that has an approved revision; a second call returns the existing one.</summary>
    public async Task<NoticeResult<(PublicAdvisory Advisory, bool Created)>> CreateAsync(Guid? noticeId, string? language, Guid actor, CancellationToken ct)
    {
        if (language is not ("en" or "pl"))
        {
            return NoticeResult.Invalid<(PublicAdvisory, bool)>("language", "en or pl.");
        }

        if (noticeId is not { } id || await db.CustomerCommunications.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct) is not { } notice)
        {
            return NoticeResult.Invalid<(PublicAdvisory, bool)>("noticeId", "Not a customer notice of this organisation.");
        }

        if (notice.VulnerabilityId is null)
        {
            return NoticeResult.Invalid<(PublicAdvisory, bool)>("noticeId", "A public security advisory is about a vulnerability; this notice is about a known issue.");
        }

        if (await SettingsAsync(ct) is not { } settings)
        {
            return NoticeResult.Conflict<(PublicAdvisory, bool)>("An administrator sets up the publisher and the signing key first.");
        }

        if (notice.ApprovedRevision is not { } approved)
        {
            return NoticeResult.Conflict<(PublicAdvisory, bool)>("The notice has no approved revision. A public advisory is made from an approved one.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({$"public-advisory:{Tenant:N}"}, 0))", ct);
        if (await db.PublicAdvisories.AsNoTracking().SingleOrDefaultAsync(a => a.CommunicationId == id, ct) is { } existing)
        {
            return NoticeResult.Ok((existing, false));
        }

        var now = clock.UtcNow;
        var year = now.UtcDateTime.Year;
        var sequence = (await db.PublicAdvisories.Where(a => a.Year == year).MaxAsync(a => (int?)a.Sequence, ct) ?? 0) + 1;
        var content = await db.CommunicationRevisions.AsNoTracking().Where(r => r.CommunicationId == id && r.Number == approved).Select(r => r.Content).SingleAsync(ct);
        var product = await db.Products.AsNoTracking().Where(p => p.Id == notice.ProductId).Select(p => p.Name).SingleAsync(ct);
        var vulnerability = await db.Vulnerabilities.AsNoTracking().Where(v => v.Id == notice.VulnerabilityId).Select(v => v.Identifier).SingleAsync(ct);
        var releases = await ReleasesAsync(notice, [], ct);
        var draft = PublicTexts.Draft(Notices.Deserialize<NoticeContent>(content).For(language), product, vulnerability,
            releases.LastOrDefault(r => r.Outcome == AssessmentOutcome.Fixed)?.Version, language);
        var advisory = new PublicAdvisory
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            CommunicationId = id,
            ProductId = notice.ProductId,
            VulnerabilityId = notice.VulnerabilityId.Value,
            TrackingId = string.Create(CultureInfo.InvariantCulture, $"{settings.IdPrefix}-{year}-{sequence:0000}"),
            Year = year,
            Sequence = sequence,
            Language = language,
            Title = draft.Title,
            Description = draft.Description,
            Remediation = draft.Remediation,
            RemediationText = draft.RemediationText,
            EditedAt = now,
            EditedBy = actor,
            CreatedAt = now,
            CreatedBy = actor,
        };
        db.PublicAdvisories.Add(advisory);
        audit.Add("public_advisory.created", Tenant, objectType: "public_advisory", objectId: advisory.Id.ToString(),
            details: new { advisory.TrackingId, noticeId = id, noticeRevision = approved, vulnerability });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NoticeResult.Ok((advisory, true));
    }

    /// <summary>Saves the text and what is left out. A prepared document goes away: it was made from the old text.</summary>
    public async Task<NoticeResult<PublicAdvisory>> EditAsync(Guid id, AdvisoryTextInput input, Guid actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (PublicTexts.Problem(input.Title, input.Description, input.RemediationText) is { } problem)
        {
            return NoticeResult.Invalid<PublicAdvisory>(problem.Field, problem.Detail);
        }

        if (input.Remediation is not { } remediation)
        {
            return NoticeResult.Invalid<PublicAdvisory>("remediation", "vendor_fix, mitigation, workaround, none_available or no_fix_planned.");
        }

        var url = string.IsNullOrWhiteSpace(input.RemediationUrl) ? null : DisclosureContacts.Https(input.RemediationUrl);
        if (url is null && !string.IsNullOrWhiteSpace(input.RemediationUrl))
        {
            return NoticeResult.Invalid<PublicAdvisory>("remediationUrl", "An https:// address, at most 300 characters.");
        }

        var words = (input.AllowedWords ?? []).Select(w => w?.Trim() ?? "").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (words.Count > MaxWords || words.Any(w => w.Length is 0 or > 200))
        {
            return NoticeResult.Invalid<PublicAdvisory>("allowedWords", $"At most {MaxWords} words of at most 200 characters.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(id, ct) is not { } advisory)
        {
            return NoticeResult.NotFound<PublicAdvisory>();
        }

        if (advisory.Revision != input.Revision)
        {
            return Changed();
        }

        var leftOut = (input.LeftOutReleases ?? []).Distinct().ToList();
        if (leftOut.Count > 0 && await db.Releases.CountAsync(r => r.ProductId == advisory.ProductId && leftOut.Contains(r.Id), ct) != leftOut.Count)
        {
            return NoticeResult.Invalid<PublicAdvisory>("leftOutReleases", "Not all of these are releases of this product.");
        }

        advisory.Title = input.Title!.Trim();
        advisory.Description = input.Description!.ReplaceLineEndings("\n").Trim();
        advisory.Remediation = remediation;
        advisory.RemediationText = input.RemediationText!.ReplaceLineEndings("\n").Trim();
        advisory.RemediationUrl = url;
        advisory.LeftOutReleases = leftOut;
        advisory.AllowedWords = words;
        advisory.EditedAt = clock.UtcNow;
        advisory.EditedBy = actor;
        advisory.Revision++;
        ClearPrepared(advisory);
        audit.Add("public_advisory.edited", Tenant, objectType: "public_advisory", objectId: id.ToString(),
            details: new { advisory.Revision, leftOutReleases = leftOut, allowedWords = words.Count });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NoticeResult.Ok(advisory);
    }

    /// <summary>Fixes the exact document of the next version, so it can be read and signed.</summary>
    public async Task<NoticeResult<PublicAdvisory>> PrepareAsync(Guid id, int? revision, string? summary, Guid actor, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(id, ct) is not { } advisory)
        {
            return NoticeResult.NotFound<PublicAdvisory>();
        }

        if (advisory.Revision != revision)
        {
            return Changed();
        }

        var text = summary?.Trim() ?? "";
        if (text.Length == 0 && advisory.PublishedVersion == 0)
        {
            text = advisory.Language == "pl" ? "Pierwsze wydanie." : "First release.";
        }

        if (text.Length is 0 or > PublicTexts.MaxSummary || text.Any(char.IsControl))
        {
            return NoticeResult.Invalid<PublicAdvisory>("summary", $"What changed since the last version, one line of at most {PublicTexts.MaxSummary} characters.");
        }

        var facts = await FactsAsync(advisory, ct);
        if (await IssuesAsync(advisory, facts, text, ct) is { Count: > 0 } issues)
        {
            return NoticeResult.Conflict<PublicAdvisory>(Explain(issues[0]));
        }

        var versions = await VersionsAsync(id, ct);
        var now = clock.UtcNow;
        var at = new DateTimeOffset(now.Ticks - (now.Ticks % TimeSpan.TicksPerSecond), TimeSpan.Zero);
        if (versions.Count > 0 && at <= versions[^1].ReleasedAt)
        {
            at = versions[^1].ReleasedAt.AddSeconds(1);
        }

        advisory.PreparedAt = at;
        advisory.PreparedSummary = text;
        var document = CsafDocuments.Write(Compose(advisory, facts, [.. History(versions), Next(advisory)]));
        if (await schema.ProblemsAsync(document, ct) is { Count: > 0 } problems)
        {
            return NoticeResult.Conflict<PublicAdvisory>($"The document does not pass the CSAF 2.0 schema: {string.Join("; ", problems)}");
        }

        advisory.PreparedDocument = Encoding.UTF8.GetString(document);
        advisory.PreparedSha256 = Sha256(document);
        advisory.PreparedBy = actor;
        advisory.PreparedFromRevision = facts.Notice.ApprovedRevision;
        advisory.PreparedFromSha256 = facts.Notice.ApprovedSha256;
        advisory.Revision++;
        audit.Add("public_advisory.prepared", Tenant, objectType: "public_advisory", objectId: id.ToString(),
            details: new { version = advisory.PublishedVersion + 1, sha256 = advisory.PreparedSha256, noticeRevision = advisory.PreparedFromRevision });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NoticeResult.Ok(advisory);
    }

    /// <summary>
    /// Publishes the prepared document: a person names its hash and brings its signature. Everything it was made from is
    /// worked out again; if anything changed since, it is prepared anew instead.
    /// </summary>
    public async Task<NoticeResult<PublicAdvisory>> PublishAsync(Guid id, int? revision, string? sha256, string? signature, Guid actor, CancellationToken ct)
    {
        var noticeSettings = await notices.SettingsAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(id, ct) is not { } advisory)
        {
            return NoticeResult.NotFound<PublicAdvisory>();
        }

        if (advisory.PreparedDocument is not { } text)
        {
            return NoticeResult.Conflict<PublicAdvisory>("Nothing is prepared for publication.");
        }

        if (advisory.Revision != revision || !string.Equals(sha256, advisory.PreparedSha256, StringComparison.Ordinal))
        {
            return Changed();
        }

        if (noticeSettings.TwoPersonApproval && advisory.EditedBy == actor)
        {
            return new(NoticeOutcome.Forbidden, null, null, "This organisation needs a second person: someone other than the author of the text publishes it.");
        }

        var now = clock.UtcNow;
        var facts = await FactsAsync(advisory, ct);
        var versions = await VersionsAsync(id, ct);
        List<CsafRevision> history = [.. History(versions), Next(advisory)];
        if (advisory.PreparedAt < now - PreparedFor || facts.Settings is not { } settings || facts.Notice.ApprovedRevision != advisory.PreparedFromRevision
            || facts.Notice.ApprovedSha256 != advisory.PreparedFromSha256 || (await IssuesAsync(advisory, facts, advisory.PreparedSummary, ct)).Count > 0
            || Sha256(CsafDocuments.Write(Compose(advisory, facts, history))) != advisory.PreparedSha256)
        {
            return NoticeResult.Conflict<PublicAdvisory>("The notice, the versions, the settings or the customers changed since this document was prepared, or it is older than 7 days. Prepare it again.");
        }

        var document = Encoding.UTF8.GetBytes(text);
        if (OpenPgp.SignatureProblem(settings.SigningKey, document, signature, now) is { } problem)
        {
            return NoticeResult.Invalid<PublicAdvisory>("signature", problem);
        }

        var version = new PublicAdvisoryVersion
        {
            Id = Guid.CreateVersion7(),
            TenantId = Tenant,
            AdvisoryId = id,
            Number = advisory.PublishedVersion + 1,
            Summary = advisory.PreparedSummary!,
            ReleasedAt = advisory.PreparedAt!.Value,
            Document = text,
            Sha256 = advisory.PreparedSha256!,
            Sha512 = Convert.ToHexStringLower(SHA512.HashData(document)),
            Html = Encoding.UTF8.GetString(Page(advisory, facts, history, advisory.PreparedSha256!).Content),
            Signature = signature!.Trim().ReplaceLineEndings("\n") + "\n",
            SigningKey = settings.SigningKey,
            SigningKeyFingerprint = settings.SigningKeyFingerprint,
            SourceRevision = advisory.PreparedFromRevision!.Value,
            SourceSha256 = advisory.PreparedFromSha256!,
            PreparedBy = advisory.PreparedBy,
            PublishedAt = now,
            PublishedBy = actor,
        };
        db.PublicAdvisoryVersions.Add(version);
        advisory.PublishedVersion = version.Number;
        advisory.Revision++;
        ClearPrepared(advisory);
        audit.Add("public_advisory.published", Tenant, objectType: "public_advisory", objectId: id.ToString(),
            details: new { advisory.TrackingId, version = version.Number, sha256 = version.Sha256, signingKey = version.SigningKeyFingerprint, noticeRevision = version.SourceRevision });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NoticeResult.Ok(advisory);
    }

    /// <summary>Removes an advisory nothing was ever published from; its number is not a published one, so it may be used again.</summary>
    public async Task<NoticeResult<PublicAdvisory>> DiscardAsync(Guid id, Guid actor, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await LockAsync(id, ct) is not { } advisory)
        {
            return NoticeResult.NotFound<PublicAdvisory>();
        }

        if (advisory.PublishedVersion > 0)
        {
            return NoticeResult.Conflict<PublicAdvisory>("A published advisory stays. Correct it with a new version.");
        }

        db.PublicAdvisories.Remove(advisory);
        audit.Add("public_advisory.discarded", Tenant, objectType: "public_advisory", objectId: id.ToString(), details: new { advisory.TrackingId, actor });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NoticeResult.Ok(advisory);
    }

    // ---- facts -------------------------------------------------------------------------------------------------------

    private sealed record Facts(CustomerCommunication Notice, PublicAdvisorySettings? Settings, string ProductName, string ProductExternalId, string Vulnerability,
        Advisory? Source, IReadOnlyList<AdvisoryRelease> Releases);

    private async Task<Facts> FactsAsync(PublicAdvisory advisory, CancellationToken ct)
    {
        var notice = await db.CustomerCommunications.AsNoTracking().SingleAsync(c => c.Id == advisory.CommunicationId, ct);
        var product = await db.Products.AsNoTracking().Where(p => p.Id == advisory.ProductId).Select(p => new { p.Name, p.ExternalId }).SingleAsync(ct);
        var vulnerability = await db.Vulnerabilities.AsNoTracking().Where(v => v.Id == advisory.VulnerabilityId).Select(v => v.Identifier).SingleAsync(ct);
        var source = notice.AdvisoryId is { } a ? await db.Advisories.AsNoTracking().SingleOrDefaultAsync(x => x.Id == a, ct) : null;
        return new Facts(notice, await SettingsAsync(ct), product.Name, product.ExternalId, vulnerability, source,
            await ReleasesAsync(notice, advisory.LeftOutReleases, ct));
    }

    /// <summary>Releases with something to say about this vulnerability, oldest first.</summary>
    private async Task<IReadOnlyList<AdvisoryRelease>> ReleasesAsync(CustomerCommunication notice, IReadOnlyCollection<Guid> leftOut, CancellationToken ct)
    {
        var releases = await db.Releases.AsNoTracking().Where(r => r.ProductId == notice.ProductId)
            .Select(r => new { r.Id, r.VersionLabel, r.ExternalId, r.RegisteredAt }).ToListAsync(ct);
        var counting = await joined.AssessmentsAsync(notice.VulnerabilityId!.Value, [.. releases.Select(r => r.Id)], ct);
        var rows = releases.Where(r => counting.ContainsKey(r.Id)).Select(r => (r.RegisteredAt, Release: counting[r.Id] is { Outcome: { } outcome, Disagree: false }
            ? new AdvisoryRelease(r.Id, r.VersionLabel, outcome, "assessment", leftOut.Contains(r.Id), r.ExternalId)
            : new AdvisoryRelease(r.Id, r.VersionLabel, AssessmentOutcome.Unknown, "review", leftOut.Contains(r.Id), r.ExternalId))).ToList();
        if (notice.AdvisoryId is { } advisoryId)
        {
            var known = rows.Select(r => r.Release.ReleaseId).ToHashSet();
            var matched = await (from m in db.AdvisoryMatches.AsNoTracking()
                                 join r in db.Releases.AsNoTracking() on m.ReleaseId equals r.Id
                                 where m.AdvisoryId == advisoryId && r.ProductId == notice.ProductId
                                     && (m.State == AdvisoryMatchState.Matched || m.State == AdvisoryMatchState.Confirmed)
                                 select new { r.Id, r.VersionLabel, r.ExternalId, r.RegisteredAt }).Distinct().ToListAsync(ct);
            rows.AddRange(matched.Where(m => !known.Contains(m.Id))
                .Select(m => (m.RegisteredAt, new AdvisoryRelease(m.Id, m.VersionLabel, AssessmentOutcome.Unknown, "match", leftOut.Contains(m.Id), m.ExternalId))));
        }

        return [.. rows.OrderBy(r => r.RegisteredAt).ThenBy(r => r.Release.ReleaseId).Select(r => r.Release)];
    }

    /// <summary>Two builds of one version are one line for a reader.</summary>
    private static List<CsafProduct> Products(Facts facts) =>
        [.. facts.Releases.Where(r => !r.LeftOut).GroupBy(r => r.Version, StringComparer.Ordinal).Select(g => new CsafProduct(g.Key, g.First().Outcome))];

    private async Task<IReadOnlyList<AdvisoryIssue>> IssuesAsync(PublicAdvisory advisory, Facts facts, string? summary, CancellationToken ct)
    {
        var issues = new List<AdvisoryIssue>();
        if (facts.Settings is null)
        {
            issues.Add(new("no_settings"));
        }

        if (facts.Notice.ApprovedRevision is null)
        {
            issues.Add(new("notice_not_approved"));
        }

        var shown = facts.Releases.Where(r => !r.LeftOut).ToList();
        if (shown.Count == 0)
        {
            issues.Add(new("no_versions"));
        }

        foreach (var version in shown.GroupBy(r => r.Version, StringComparer.Ordinal))
        {
            if (version.Select(r => r.Outcome).Distinct().Count() > 1)
            {
                issues.Add(new("version_conflict", version.Key));
            }

            if (!CsafDocuments.NamesOneVersion(version.Key))
            {
                issues.Add(new("version_name", version.Key));
            }
        }

        if (advisory.Remediation == RemediationKind.VendorFix && shown.Any(r => r.Outcome == AssessmentOutcome.Affected)
            && shown.All(r => r.Outcome != AssessmentOutcome.Fixed))
        {
            issues.Add(new("fix_without_version"));
        }

        var names = new List<(string, string)>();
        names.AddRange((await db.Customers.AsNoTracking().Select(c => new { c.Name, c.ExternalId }).ToListAsync(ct))
            .SelectMany(c => new[] { (c.Name, "customer"), (c.ExternalId, "customer_id") }));
        names.AddRange((await db.CustomerSecurityContacts.AsNoTracking().Select(c => c.Name).ToListAsync(ct)).Select(n => (n, "contact")));
        List<string> texts = [advisory.Title, advisory.Description, advisory.RemediationText, advisory.RemediationUrl ?? "", summary ?? "", facts.ProductName,
            .. shown.Select(r => r.Version)];
        // An organisation can have very many installations: the database picks the few that occur in the text at all.
        var all = string.Join("\n", texts);
        var lower = all.ToLowerInvariant();
#pragma warning disable CA1304, CA1311, CA1862 // Translated to SQL lower(); the exact match beside it covers databases whose lower() only knows ASCII.
        names.AddRange((await db.Installations.AsNoTracking().Where(i => all.Contains(i.ExternalId) || lower.Contains(i.ExternalId.ToLower()))
            .Select(i => i.ExternalId).ToListAsync(ct)).Select(i => (i, "installation")));
#pragma warning restore CA1304, CA1311, CA1862
        issues.AddRange(PublicTexts.Mentions(texts, names, facts.Settings?.ContactDetails, advisory.AllowedWords)
            .Select(m => new AdvisoryIssue("customer_data", m.Word, m.Kind)));
        return issues;
    }

    private static string Explain(AdvisoryIssue issue) => issue.Code switch
    {
        "no_settings" => "An administrator sets up the publisher and the signing key first.",
        "notice_not_approved" => "The customer notice has no approved revision.",
        "no_versions" => "No version of the product has an assessment to publish.",
        "version_conflict" => $"Builds of version {issue.Subject} have different assessments. Leave out the ones that were not released.",
        "version_name" => $"CSAF does not take \"{issue.Subject}\" as the name of one version.",
        "fix_without_version" => "No published version is assessed as fixed, so the text cannot name a fix.",
        _ => $"The text contains \"{issue.Subject}\", which belongs to a customer or a person.",
    };

    private static CsafAdvisory Compose(PublicAdvisory a, Facts facts, IReadOnlyList<CsafRevision> revisions) => new(a.TrackingId, a.Year, a.Language,
        new CsafPublisher(facts.Settings!.PublisherName, facts.Settings.PublisherNamespace, facts.Settings.BaseUrl, facts.Settings.ContactDetails), a.Title,
        a.Description, facts.ProductExternalId, facts.ProductName, Products(facts), facts.Vulnerability,
        facts.Source is { } s ? [.. s.Aliases.Append(s.Identifier).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal)] : [],
        facts.Source?.CvssVector, DisclosureContacts.Https(facts.Source?.Url), a.Remediation, a.RemediationText, a.RemediationUrl, revisions);

    private static AdvisoryFile Page(PublicAdvisory a, Facts facts, IReadOnlyList<CsafRevision> revisions, string sha256) =>
        new(Encoding.UTF8.GetBytes(AdvisoryPages.Html(Compose(a, facts, revisions), sha256)), "text/html; charset=utf-8",
            Path.ChangeExtension(CsafDocuments.FileName(a.TrackingId), ".html"));

    private static CsafRevision Next(PublicAdvisory a) => new(a.PublishedVersion + 1, a.PreparedAt!.Value, a.PreparedSummary!);

    private static IReadOnlyList<CsafRevision> History(IReadOnlyList<PublicAdvisoryVersion> versions) =>
        [.. versions.Select(v => new CsafRevision(v.Number, v.ReleasedAt, v.Summary))];

    private Task<List<PublicAdvisoryVersion>> VersionsAsync(Guid id, CancellationToken ct) =>
        db.PublicAdvisoryVersions.AsNoTracking().Where(v => v.AdvisoryId == id).OrderBy(v => v.Number).ToListAsync(ct);

    private async Task<PublicAdvisory?> LockAsync(Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM aftory.public_advisories WHERE id = {id} FOR UPDATE", ct);
        return await db.PublicAdvisories.SingleOrDefaultAsync(a => a.Id == id, ct);
    }

    private async Task<Dictionary<Guid, string>> NamesAsync(IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var list = ids.OfType<Guid>().Distinct().ToList();
        return await db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName ?? u.Email ?? u.Id.ToString(), ct);
    }

    private static void ClearPrepared(PublicAdvisory a)
    {
        a.PreparedDocument = null;
        a.PreparedSha256 = null;
        a.PreparedSummary = null;
        a.PreparedAt = null;
        a.PreparedBy = null;
        a.PreparedFromRevision = null;
        a.PreparedFromSha256 = null;
    }

    private static NoticeResult<PublicAdvisory> Changed() =>
        NoticeResult.Conflict<PublicAdvisory>("Somebody changed this advisory in the meantime. Load it again.");

    private static string Sha256(byte[] document) => Convert.ToHexStringLower(SHA256.HashData(document));

    [GeneratedRegex("^[A-Za-z](?:[A-Za-z0-9-]{0,38}[A-Za-z0-9])$")]
    private static partial Regex Prefix();
}
