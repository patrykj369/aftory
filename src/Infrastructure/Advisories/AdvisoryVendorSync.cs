// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aftory.Domain.Findings;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.Identity;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.Infrastructure.Advisories;

// NVD, MSRC and KEV (docs/68 §1). As with OSV, only whole public files are requested: no request names a CVE, a product or
// a component, so the sources cannot tell what an installation uses.
public sealed partial class AdvisorySync
{
    /// <summary>An unpacked yearly NVD file is about 300 MB; it is read as a stream and never kept.</summary>
    private const long MaxNvdBytes = 4L * 1024 * 1024 * 1024;
    private const int MaxNvdItem = 16 * 1024 * 1024;

    /// <summary>The "modified" file covers eight days; after a longer pause the yearly files are read again.</summary>
    private static readonly TimeSpan NvdWindow = TimeSpan.FromDays(7);

    /// <summary>MSRC documents are up to about 25 MB each; the rest follows half a minute later.</summary>
    private const int MsrcDocumentsPerRun = 4;

    private HttpClient Client() => new(transport.Handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(Math.Max(10, options.TimeoutSeconds)) };

    private bool FullRefreshDue(DateTimeOffset since) => clock.UtcNow - since > TimeSpan.FromDays(Math.Max(1, options.FullRefreshDays));

    /// <summary>CVEs that OSV records name: their NVD and MSRC records are kept to compare scores and fixes.</summary>
    private async Task<HashSet<string>> KnownCvesAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        return [.. await db.Database.SqlQuery<string>($"""
            SELECT DISTINCT x.name AS "Value"
              FROM aftory.advisories a
              JOIN aftory.advisory_sources s ON s.id = a.source_id AND s.kind IN ('osv_feed', 'osv_mirror')
              CROSS JOIN LATERAL unnest(a.aliases || a.identifier::text) AS x(name)
             WHERE x.name LIKE 'CVE-%'
            """).ToListAsync(ct)];
    }

    // --- NVD JSON 2.0 feeds (https://nvd.nist.gov/vuln/data-feeds) ---

    // Products: what the stored records were chosen by; another list starts over. NextYear: the next yearly file to read, null
    // once all of them are. Modified: the SHA-256 of the "modified" file read last.
    private sealed record NvdCheckpoint(string Products, DateTimeOffset FullAt, int? NextYear, string? Modified);

    private async Task<(string? Checkpoint, bool Truncated)> RunNvdAsync(RunContext context, CancellationToken ct)
    {
        var baseUrl = options.NvdBaseUrl.TrimEnd('/');
        var products = options.ProductKeys;
        var key = string.Join(',', products);
        var now = clock.UtcNow;
        var state = context.Source.Checkpoint is { } text ? JsonSerializer.Deserialize<NvdCheckpoint>(text, JsonSerializerOptions.Web) : null;
        if (state is null || state.Products != key || (state.NextYear is null && (FullRefreshDue(state.FullAt) || context.Source.LastSuccessAt < now - NvdWindow)))
        {
            state = new(key, now, Math.Clamp(options.NvdFromYear, 2002, now.Year), null);
        }

        var known = await KnownCvesAsync(ct);
        using var http = Client();
        if (state.NextYear is { } year && year <= now.Year)
        {
            try
            {
                await ReadNvdAsync(context, http, $"{baseUrl}/nvdcve-2.0-{year.ToString(CultureInfo.InvariantCulture)}", null, products, known, ct);
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound && year == now.Year && now.Month == 1)
            {
                // The file of a new year appears with its first records.
            }

            return (Serialize(state with { NextYear = year + 1 }), true);
        }

        var modified = await ReadNvdAsync(context, http, $"{baseUrl}/nvdcve-2.0-modified", state.Modified, products, known, ct);
        return (Serialize(state with { NextYear = null, Modified = modified }), false);
    }

    /// <summary>Reads one feed file unless its published checksum is the one read last. Returns the checksum.</summary>
    private async Task<string> ReadNvdAsync(RunContext context, HttpClient http, string url, string? last, IReadOnlyList<string> products, HashSet<string> known, CancellationToken ct)
    {
        var meta = Encoding.UTF8.GetString(await ReadAsync(http, $"{url}.meta", 10_000, ct));
        var expected = meta.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)).Select(l => l[7..].Trim().ToLowerInvariant()).FirstOrDefault();
        if (expected is not { Length: 64 })
        {
            throw new InvalidDataException("The NVD .meta file has no sha256.");
        }

        if (expected == last)
        {
            return expected;
        }

        var file = Path.Combine(Path.GetTempPath(), $"aftory-nvd-{Guid.NewGuid():N}.gz");
        try
        {
            await DownloadAsync(http, $"{url}.json.gz", file, options.MaxArchiveBytes, ct);
            // The checksum covers the unpacked file, so it is checked in a pass of its own before anything is stored.
            await using (var check = new GZipStream(File.OpenRead(file), CompressionMode.Decompress))
            {
                if (await HashAsync(check, MaxNvdBytes, ct) != expected)
                {
                    throw new InvalidDataException("The NVD file does not match its published checksum; it may have been replaced meanwhile.");
                }
            }

            var followed = products.ToHashSet(StringComparer.Ordinal);
            await using var stream = new GZipStream(File.OpenRead(file), CompressionMode.Decompress);
            using var items = new JsonItems(stream, "vulnerabilities", MaxNvdItem, MaxNvdBytes);
            while (await items.NextAsync(ct) is { } item)
            {
                context.Run.Listed++;
                var (record, document, error) = NvdRecords.Parse(item);
                if (record is null)
                {
                    context.Reject("record", error!);
                }
                else if (known.Contains(record.Aliases[0]) || record.Packages.Any(p => followed.Contains(p.Name)))
                {
                    await context.AddAsync(record, document, ct);
                }
            }
        }
        finally
        {
            File.Delete(file);
        }

        return expected;
    }

    private static async Task<string> HashAsync(Stream stream, long limit, CancellationToken ct)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[128 * 1024];
        long total = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer, ct)) > 0)
        {
            total += read;
            if (total > limit)
            {
                throw new InvalidDataException($"The unpacked document is larger than {limit} bytes.");
            }

            hash.AppendData(buffer, 0, read);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    // --- Microsoft Security Updates API (https://github.com/microsoft/MSRC-Microsoft-Security-Updates-API) ---

    // Documents: the release date of each monthly document when it was read last.
    private sealed record MsrcCheckpoint(string Products, DateTimeOffset FullAt, Dictionary<string, DateTimeOffset> Documents);

    private async Task<(string? Checkpoint, bool Truncated)> RunMsrcAsync(RunContext context, CancellationToken ct)
    {
        const string json = "application/json"; // The API answers XML without it.
        var baseUrl = options.MsrcBaseUrl.TrimEnd('/');
        var products = options.ProductKeys;
        var key = string.Join(',', products);
        var now = clock.UtcNow;
        var state = context.Source.Checkpoint is { } text ? JsonSerializer.Deserialize<MsrcCheckpoint>(text, JsonSerializerOptions.Web) : null;
        if (state is null || state.Products != key || FullRefreshDue(state.FullAt))
        {
            state = new(key, now, []);
        }

        using var http = Client();
        var since = now.AddMonths(-Math.Clamp(options.MsrcMonths, 1, 400));
        var due = MsrcRecords.ReadUpdates(await ReadAsync(http, $"{baseUrl}/updates", options.MaxListBytes, ct, json))
            .Where(u => u.InitialRelease >= since && (!state.Documents.TryGetValue(u.Id, out var read) || read != u.CurrentRelease))
            .OrderByDescending(u => u.InitialRelease).ThenBy(u => u.Id, StringComparer.Ordinal).ToList();
        var known = due.Count > 0 ? await KnownCvesAsync(ct) : [];
        var followed = products.ToHashSet(StringComparer.Ordinal);
        foreach (var update in due.Take(MsrcDocumentsPerRun))
        {
            var document = await ReadAsync(http, $"{baseUrl}/cvrf/{update.Id}", options.MaxListBytes, ct, json);
            foreach (var (record, extract) in MsrcRecords.Read(document, (cve, names) => known.Contains(cve) || names.Any(followed.Contains)))
            {
                context.Run.Listed++;
                await context.AddAsync(record, extract, ct);
            }

            await context.FlushAsync(ct);
            state.Documents[update.Id] = update.CurrentRelease;
        }

        return (Serialize(state), due.Count > MsrcDocumentsPerRun);
    }

    // --- CISA Known Exploited Vulnerabilities ---

    private sealed record KevCheckpoint(string? ETag, DateTimeOffset? Released, int Entries);

    /// <summary>
    /// Fetches the catalogue when it changed and loads it for every organisation whose own is older, exactly as an
    /// administrator's upload would be: checked as a whole, stored with its original and audited. A newer file an
    /// administrator loaded stays. What the run reports is about the catalogue only, never about organisations.
    /// </summary>
    private async Task<(string? Checkpoint, bool Truncated)> RunKevAsync(RunContext context, CancellationToken ct)
    {
        const int limit = 20 * 1024 * 1024;
        var state = context.Source.Checkpoint is { } text ? JsonSerializer.Deserialize<KevCheckpoint>(text, JsonSerializerOptions.Web) : null;
        context.Records = state?.Entries ?? 0;
        // A new organisation has no catalogue yet: then the file is needed even when it did not change.
        var behind = state?.Released is { } known ? await BehindAsync(known, ct) : [];
        using var http = Client();
        var (body, etag) = await SendAsync(http, options.KevUrl, limit, "application/json", behind.Count == 0 ? state?.ETag : null, ct);
        if (body is null)
        {
            return (context.Source.Checkpoint, false);
        }

        byte[] document;
        await using (body)
        {
            using var buffer = new MemoryStream();
            await body.CopyToAsync(buffer, ct);
            document = buffer.ToArray();
        }

        var (file, issues) = ExploitDataFiles.ReadKev(document);
        if (file is null)
        {
            throw new InvalidDataException($"The KEV catalogue was refused: {issues[0].Path}: {issues[0].Message}");
        }

        if (file.Rows.Count == 0 || file.DateReleased is not { } released)
        {
            throw new InvalidDataException("The KEV catalogue was refused: it is empty or has no release date.");
        }

        if (state?.Released is { } earlier && released < earlier)
        {
            throw new InvalidDataException("The KEV catalogue was refused: it is older than the one loaded before.");
        }

        var name = Path.GetFileName(new Uri(options.KevUrl).AbsolutePath);
        foreach (var tenant in await BehindAsync(released, ct))
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantScope>().Enter(tenant);
            scope.ServiceProvider.GetRequiredService<AuditContext>().Set(AuditContext.System, "scheduler:kev", null);
            await scope.ServiceProvider.GetRequiredService<ExploitDataService>().ImportKevAsync(document, name, null, ct);
        }

        context.Run.Listed = file.Rows.Count;
        context.Run.New = Math.Max(0, file.Rows.Count - (state?.Entries ?? 0));
        context.Run.Unchanged = file.Rows.Count - context.Run.New;
        context.Records = file.Rows.Count;
        context.NewestModified = released;
        return (Serialize(new KevCheckpoint(etag, released, file.Rows.Count)), false);
    }

    /// <summary>Organisations without a KEV catalogue, or with an older one than this.</summary>
    private async Task<List<Guid>> BehindAsync(DateTimeOffset released, CancellationToken ct)
    {
        await using var scope = scopes.CreateCrossTenantScope();
        var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
        var tenants = await db.Tenants.AsNoTracking().Select(t => t.Id).ToListAsync(ct);
        var latest = (await db.ExploitDataImports.IgnoreQueryFilters().AsNoTracking().Where(i => i.Kind == ExploitDataKind.Kev)
                .GroupBy(i => i.TenantId).Select(g => new { Tenant = g.Key, Newest = g.OrderByDescending(i => i.ImportedAt).ThenByDescending(i => i.Id).First().PublishedAt }).ToListAsync(ct))
            .ToDictionary(x => x.Tenant, x => x.Newest);
        return [.. tenants.Where(t => !latest.TryGetValue(t, out var newest) || newest is null || newest < released).Order()];
    }

    private static string Serialize<T>(T checkpoint) => JsonSerializer.Serialize(checkpoint, JsonSerializerOptions.Web);
}
