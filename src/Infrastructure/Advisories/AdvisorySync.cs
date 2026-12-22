// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text.Json;
using Aftory.Domain.Advisories;
using Aftory.Domain.Notifications;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aftory.Infrastructure.Advisories;

/// <summary>
/// Installation settings for advisory monitoring (section <c>Advisories</c>, docs/68 §4). Set by the operator: an organisation
/// cannot point the server at another address. Nothing is fetched until the operator names ecosystems and allows the host.
/// </summary>
public sealed class AdvisoryOptions
{
    /// <summary>Hosts the worker may fetch advisories from, as for webhooks (<c>host</c>, <c>host:port</c>, <c>*.domain</c>). Empty: no fetching.</summary>
    public string AllowedHosts { get; init; } = "";

    /// <summary>Where the OSV export lives; a local mirror of the same layout over https works too.</summary>
    public string OsvBaseUrl { get; init; } = "https://osv-vulnerabilities.storage.googleapis.com";

    /// <summary>OSV ecosystems to follow, separated by commas: <c>NuGet, npm</c>. Empty: the online feed is off.</summary>
    public string OsvEcosystems { get; init; } = "";

    /// <summary>A directory with OSV all.zip archives or single OSV JSON records (air-gapped installations). Empty: off.</summary>
    public string MirrorPath { get; init; } = "";

    /// <summary>
    /// Products to follow in NVD and MSRC by CPE vendor and product, separated by commas: <c>microsoft:windows_server_2022,
    /// openssl:openssl</c>. Records about CVEs that another source already named are kept too (scores to compare).
    /// </summary>
    public string Products { get; init; } = "";

    /// <summary>Read the NVD CVE feeds: the yearly files once, then the "modified" file.</summary>
    public bool Nvd { get; init; }

    public string NvdBaseUrl { get; init; } = "https://nvd.nist.gov/feeds/json/cve/2.0";

    /// <summary>The first yearly NVD file to read; 2002 also holds the older ones.</summary>
    public int NvdFromYear { get; init; } = 2002;

    /// <summary>Read the Microsoft Security Updates API (one document per month).</summary>
    public bool Msrc { get; init; }

    public string MsrcBaseUrl { get; init; } = "https://api.msrc.microsoft.com/cvrf/v3.0";

    /// <summary>How many months back MSRC documents are read.</summary>
    public int MsrcMonths { get; init; } = 24;

    /// <summary>Refresh the KEV catalogue of every organisation from CISA.</summary>
    public bool Kev { get; init; }

    public string KevUrl { get; init; } = "https://www.cisa.gov/sites/default/files/feeds/known_exploited_vulnerabilities.json";

    /// <summary>Minutes between two runs of NVD, MSRC and KEV (at least 30): they publish a few times a day, not every minute.</summary>
    public double VendorIntervalMinutes { get; init; } = 60;

    /// <summary>NVD and MSRC are read again from the start this often, so a record skipped earlier is picked up.</summary>
    public double FullRefreshDays { get; init; } = 30;

    /// <summary>Minutes between two runs of a source after a success (at least 5).</summary>
    public double IntervalMinutes { get; init; } = 15;

    /// <summary>Records fetched one by one in one run; the rest follows half a minute later.</summary>
    public int MaxRecordsPerRun { get; init; } = 1000;

    /// <summary>The window read again before the checkpoint, so a record listed late is not missed.</summary>
    public double OverlapMinutes { get; init; } = 60;

    public long MaxListBytes { get; init; } = 64L * 1024 * 1024;

    public long MaxArchiveBytes { get; init; } = 512L * 1024 * 1024;

    public int TimeoutSeconds { get; init; } = 120;

    /// <summary>A source without a success for this long is shown as stale.</summary>
    public double StaleAfterMinutes { get; init; } = 180;

    /// <summary>Every organisation is compared in full at least this often, besides the changes in between.</summary>
    public double FullCorrelationHours { get; init; } = 24;

    /// <summary>How often the worker looks for organisations with new advisories or SBOM revisions.</summary>
    public double CorrelationSchedulerMinutes { get; init; } = 1;

    public IReadOnlyList<string> AllowList => WebhookUrls.ParseAllowList(AllowedHosts);

    public TimeSpan Interval => TimeSpan.FromMinutes(Math.Max(5, IntervalMinutes));

    public IReadOnlyList<string> Ecosystems =>
        [.. OsvEcosystems.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries).Select(e => e.Trim()).Where(e => e.Length is > 0 and <= 50
            && e.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')).Distinct(StringComparer.Ordinal)];

    /// <summary>The sources configured now: one per ecosystem of the online feed, and the mirror.</summary>
    public IReadOnlyList<(string Id, AdvisorySourceKind Kind, string? Ecosystem)> Sources =>
        [.. Ecosystems.Select(e => ($"osv:{e}", AdvisorySourceKind.OsvFeed, (string?)e)),
            .. string.IsNullOrWhiteSpace(MirrorPath) ? [] : new[] { ("mirror", AdvisorySourceKind.OsvMirror, (string?)null) },
            .. Msrc ? new[] { ("msrc", AdvisorySourceKind.MsrcApi, (string?)null) } : [],
            .. Nvd ? new[] { ("nvd", AdvisorySourceKind.NvdFeed, (string?)null) } : [],
            .. Kev ? new[] { ("kev", AdvisorySourceKind.KevCatalog, (string?)null) } : []];

    /// <summary>The products of <see cref="Products"/> as CPE names them, sorted; an entry that is not vendor:product is left out.</summary>
    public IReadOnlyList<string> ProductKeys =>
        [.. Products.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries).Select(Cpe.ProductKey).OfType<string>().Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];

    /// <summary>Whether SBOM components identified by CPE are compared with anything.</summary>
    public bool ComparesProducts => (Nvd || Msrc) && ProductKeys.Count > 0;

    public TimeSpan IntervalOf(AdvisorySourceKind kind) =>
        (kind is AdvisorySourceKind.OsvFeed or AdvisorySourceKind.OsvMirror) ? Interval : TimeSpan.FromMinutes(Math.Max(30, VendorIntervalMinutes));
}

/// <summary>The HTTP stack for advisory feeds; a singleton so tests can put a fake feed behind it.</summary>
public sealed class AdvisoryTransport : IDisposable
{
    public AdvisoryTransport() : this(new SocketsHttpHandler
    {
        // A redirect could lead anywhere; the allow-list is about the URL actually requested.
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    })
    {
    }

    public AdvisoryTransport(HttpMessageHandler handler) => Handler = handler;

    public HttpMessageHandler Handler { get; }

    public void Dispose() => Handler.Dispose();
}

/// <summary>A source said "too many requests": the run stops and the next one waits at least this long.</summary>
public sealed class AdvisoryRateLimitedException(TimeSpan wait) : Exception($"The source answered 429; waiting {wait.TotalSeconds:0} s.")
{
    public TimeSpan Wait { get; } = wait;
}

/// <summary>
/// Keeps the local advisory cache up to date (PSCP-090, docs/68 §2): one run per due source, one source at a time,
/// in one worker at a time (<see cref="WorkerLocks.Periodic.AdvisorySync"/>). The cache holds public records only and
/// no trace of which organisation needs them; no request carries anything about an organisation, an SBOM or a product.
/// A failed run keeps the checkpoint, so nothing between the last success and the next one is lost; records already
/// stored are not fetched again.
/// </summary>
public sealed partial class AdvisorySync(IServiceScopeFactory scopes, AdvisoryOptions options, AdvisoryTransport transport, IClock clock,
    ILogger<AdvisorySync> logger)
{
    private const int Batch = 200;

    private IServiceScopeFactory Scopes => scopes;

    private IClock Clock => clock;

    /// <summary>Records the configured sources, then runs each source that is due. Returns how many sources ran.</summary>
    public async Task<int> RunDueAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var rows = await RegisterAsync(ct);
        var due = rows.Where(r => r.Enabled && (r.NextAttemptAt is null || r.NextAttemptAt <= now))
            // OSV first: NVD and MSRC also keep the records of CVEs that OSV names.
            .OrderBy(r => (r.Kind is AdvisorySourceKind.OsvFeed or AdvisorySourceKind.OsvMirror) ? 0 : 1).ThenBy(r => r.Id, StringComparer.Ordinal).ToList();
        foreach (var source in due)
        {
            await RunSourceAsync(source.Id, ct);
        }

        return due.Count;
    }

    /// <summary>Marks the configured sources enabled (adding new ones) and every other source switched off.</summary>
    private async Task<List<AdvisorySource>> RegisterAsync(CancellationToken ct)
    {
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
            var configured = options.Sources;
            var rows = await db.AdvisorySources.ToListAsync(ct);
            foreach (var (id, kind, ecosystem) in configured)
            {
                if (rows.SingleOrDefault(r => r.Id == id) is { } row)
                {
                    row.Enabled = true;
                }
                else
                {
                    var added = new AdvisorySource { Id = id, Kind = kind, Ecosystem = ecosystem, Enabled = true };
                    db.AdvisorySources.Add(added);
                    rows.Add(added);
                }
            }

            foreach (var row in rows.Where(r => configured.All(c => c.Id != r.Id)))
            {
                row.Enabled = false;
            }

            await db.SaveChangesAsync(ct);
            return rows;
        }
    }

    /// <summary>One run of one source, recorded as an <see cref="AdvisorySyncRun"/> whatever its outcome.</summary>
    public async Task<AdvisorySyncRun> RunSourceAsync(string sourceId, CancellationToken ct)
    {
        if (options.Sources.All(s => s.Id != sourceId))
        {
            throw new InvalidOperationException($"The advisory source {sourceId} is not configured.");
        }

        await RegisterAsync(ct);
        AdvisorySource source;
        AdvisorySyncRun run;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
            source = await db.AdvisorySources.AsNoTracking().SingleAsync(s => s.Id == sourceId, ct);
            run = new AdvisorySyncRun { Id = Guid.CreateVersion7(), SourceId = sourceId, StartedAt = clock.UtcNow, CheckpointBefore = source.Checkpoint };
            db.AdvisorySyncRuns.Add(run);
            await db.SaveChangesAsync(ct);
        }

        var context = new RunContext(this, run, source);
        string? checkpoint = source.Checkpoint;
        var truncated = false;
        TimeSpan? wait = null;
        try
        {
            (checkpoint, truncated) = source.Kind switch
            {
                AdvisorySourceKind.OsvFeed => await RunFeedAsync(context, source.Ecosystem!, ct),
                AdvisorySourceKind.NvdFeed => await RunNvdAsync(context, ct),
                AdvisorySourceKind.MsrcApi => await RunMsrcAsync(context, ct),
                AdvisorySourceKind.KevCatalog => await RunKevAsync(context, ct),
                _ => await RunMirrorAsync(context, ct),
            };
            await context.FlushAsync(ct);
            run.Outcome = truncated ? AdvisorySyncOutcome.Partial : AdvisorySyncOutcome.Succeeded;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (AdvisoryRateLimitedException ex)
        {
            await context.FlushAsync(CancellationToken.None);
            run.Outcome = AdvisorySyncOutcome.RateLimited;
            run.Error = ex.Message;
            wait = ex.Wait;
        }
        catch (Exception ex)
        {
            // An outage, a bad answer or a full disk: keep what was stored, keep the checkpoint, try again later.
            await context.FlushAsync(CancellationToken.None);
            run.Outcome = AdvisorySyncOutcome.Failed;
            run.Error = Backoff.Describe(ex);
            LogRunFailed(logger, ex, sourceId);
        }

        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
            var row = await db.AdvisorySources.SingleAsync(s => s.Id == sourceId, CancellationToken.None);
            var now = clock.UtcNow;
            row.LastAttemptAt = now;
            if (run.Outcome is AdvisorySyncOutcome.Succeeded or AdvisorySyncOutcome.Partial)
            {
                row.Checkpoint = checkpoint;
                row.LastSuccessAt = now;
                row.ConsecutiveFailures = 0;
                row.LastError = context.Rejections > 0 ? run.Error : null;
                row.NextAttemptAt = now + (truncated ? TimeSpan.FromSeconds(30) : options.IntervalOf(row.Kind));
            }
            else
            {
                row.ConsecutiveFailures++;
                row.LastError = run.Error;
                var backoff = Backoff.Delay(row.ConsecutiveFailures, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(60));
                row.NextAttemptAt = now + (wait is { } w && w > backoff ? w : backoff);
            }

            if (context.NewestModified is { } newest && (row.NewestModifiedAt is null || newest > row.NewestModifiedAt))
            {
                row.NewestModifiedAt = newest;
            }

            row.Records = context.Records ?? await db.Advisories.CountAsync(a => a.SourceId == sourceId, CancellationToken.None);
            run.FinishedAt = now;
            run.CheckpointAfter = row.Checkpoint;
            db.AdvisorySyncRuns.Update(run);
            await db.SaveChangesAsync(CancellationToken.None);
        }

        LogRunFinished(logger, sourceId, run.Outcome!.Value, run.New, run.Revised, run.Unchanged, run.Rejected);
        return run;
    }

    // --- OSV export over https (https://google.github.io/osv.dev/data/#data-dumps) ---

    private sealed record FeedCheckpoint(DateTimeOffset? Modified);

    private async Task<(string? Checkpoint, bool Truncated)> RunFeedAsync(RunContext context, string ecosystem, CancellationToken ct)
    {
        var baseUrl = options.OsvBaseUrl.TrimEnd('/');
        var previous = context.Source.Checkpoint is { } text ? JsonSerializer.Deserialize<FeedCheckpoint>(text, JsonSerializerOptions.Web) : null;
        using var http = new HttpClient(transport.Handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(Math.Max(10, options.TimeoutSeconds)) };
        var ecosystemPath = Uri.EscapeDataString(ecosystem);

        if (previous?.Modified is null)
        {
            // First run: the whole ecosystem in one archive instead of thousands of single requests.
            var file = Path.Combine(Path.GetTempPath(), $"aftory-osv-{Guid.NewGuid():N}.zip");
            try
            {
                await DownloadAsync(http, $"{baseUrl}/{ecosystemPath}/all.zip", file, options.MaxArchiveBytes, ct);
                await ReadArchiveAsync(context, file, ct);
                await context.FlushAsync(ct);
            }
            finally
            {
                File.Delete(file);
            }

            // The newest record in the archive, not the clock: whatever changed after the export was built is newer than it and
            // comes with the list next time. An empty archive leaves the whole list to read.
            return (JsonSerializer.Serialize(new FeedCheckpoint(context.NewestModified ?? DateTimeOffset.UnixEpoch), JsonSerializerOptions.Web), false);
        }

        // Then the list of changes, newest first, down to the checkpoint less the overlap window.
        var since = previous.Modified.Value - TimeSpan.FromMinutes(Math.Max(0, options.OverlapMinutes));
        var listed = new List<(DateTimeOffset Modified, string Id)>();
        await using (var list = await OpenAsync(http, $"{baseUrl}/{ecosystemPath}/modified_id.csv", options.MaxListBytes, ct))
        using (var reader = new StreamReader(list))
        {
            while (await reader.ReadLineAsync(ct) is { } line)
            {
                var comma = line.IndexOf(',');
                if (comma <= 0 || OsvRecords.ParseListedTime(line[..comma]) is not { } modified)
                {
                    continue;
                }

                if (modified < since)
                {
                    break; // The list is sorted newest first.
                }

                var id = line[(comma + 1)..].Trim();
                if (id.Length is > 0 and <= 100 && !id.Contains('/', StringComparison.Ordinal))
                {
                    listed.Add((modified, id));
                }
            }
        }

        context.Run.Listed = listed.Count;
        // Already stored in this or a newer revision: not fetched again. This also carries a cut-off run forward.
        var ids = listed.Select(l => l.Id).Distinct(StringComparer.Ordinal).ToList();
        Dictionary<string, DateTimeOffset> known;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
            known = await db.Advisories.AsNoTracking().Where(a => ids.Contains(a.Identifier)).ToDictionaryAsync(a => a.Identifier, a => a.ModifiedAt, ct);
        }

        var todo = listed.Where(l => !(known.TryGetValue(l.Id, out var stored) && stored >= l.Modified))
            .GroupBy(l => l.Id).Select(g => g.MaxBy(l => l.Modified)).OrderBy(l => l.Modified).ThenBy(l => l.Id, StringComparer.Ordinal).ToList();
        context.Run.Unchanged += listed.Count - todo.Count;
        var take = todo.Take(Math.Max(1, options.MaxRecordsPerRun)).ToList();
        foreach (var (_, id) in take)
        {
            var url = $"{baseUrl}/{ecosystemPath}/{Uri.EscapeDataString(id)}.json";
            byte[]? bytes;
            try
            {
                bytes = await ReadAsync(http, url, OsvRecords.MaxDocumentBytes, ct);
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                // Listed, then removed before it could be read: nothing to store; the list says so on the next run.
                context.Reject(id, "Listed but not found.");
                continue;
            }

            await context.AddAsync(bytes, ct);
        }

        var truncated = todo.Count > take.Count;
        // The checkpoint moves only when everything listed since it is stored; a cut-off run keeps it.
        var newest = listed.Count == 0 ? previous.Modified.Value : listed.Max(l => l.Modified);
        var next = truncated ? previous.Modified.Value : (newest > previous.Modified.Value ? newest : previous.Modified.Value);
        return (JsonSerializer.Serialize(new FeedCheckpoint(next), JsonSerializerOptions.Web), truncated);
    }

    // --- Mirror directory (air-gapped) ---

    private sealed record MirrorCheckpoint(Dictionary<string, string> Files);

    private async Task<(string? Checkpoint, bool Truncated)> RunMirrorAsync(RunContext context, CancellationToken ct)
    {
        var root = Path.GetFullPath(options.MirrorPath);
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException("The mirror directory (Advisories:MirrorPath) does not exist or cannot be read.");
        }

        var previous = context.Source.Checkpoint is { } text ? JsonSerializer.Deserialize<MirrorCheckpoint>(text, JsonSerializerOptions.Web) : null;
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        var files = Directory.EnumerateFiles(root, "*.*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true })
            .Where(f => f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal).ToList();
        foreach (var file in files)
        {
            var info = new FileInfo(file);
            if (info.LinkTarget is not null)
            {
                continue; // Only files the operator put there, not links out of the directory.
            }

            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            var stamp = $"{info.Length.ToString(CultureInfo.InvariantCulture)}:{info.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture)}";
            seen[relative] = stamp;
            if (previous?.Files.GetValueOrDefault(relative) == stamp)
            {
                continue;
            }

            context.Run.Listed++;
            if (file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                if (info.Length > options.MaxArchiveBytes)
                {
                    context.Reject(relative, $"Archive larger than {options.MaxArchiveBytes} bytes.");
                    continue;
                }

                await ReadArchiveAsync(context, file, ct);
            }
            else if (info.Length > OsvRecords.MaxDocumentBytes)
            {
                context.Reject(relative, $"Larger than {OsvRecords.MaxDocumentBytes} bytes.");
            }
            else
            {
                await context.AddAsync(await File.ReadAllBytesAsync(file, ct), ct);
            }
        }

        return (JsonSerializer.Serialize(new MirrorCheckpoint(seen), JsonSerializerOptions.Web), false);
    }

    private static async Task ReadArchiveAsync(RunContext context, string file, CancellationToken ct)
    {
        await using var zip = await ZipFile.OpenReadAsync(file, ct);
        foreach (var entry in zip.Entries)
        {
            if (!entry.FullName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // The declared size is checked first and the read is bounded too, so a crafted entry cannot inflate past it.
            if (entry.Length > OsvRecords.MaxDocumentBytes)
            {
                context.Reject(entry.FullName, $"Larger than {OsvRecords.MaxDocumentBytes} bytes.");
                continue;
            }

            await using var stream = await entry.OpenAsync(ct);
            var bytes = await ReadBoundedAsync(stream, OsvRecords.MaxDocumentBytes, ct);
            if (bytes is null)
            {
                context.Reject(entry.FullName, $"Larger than {OsvRecords.MaxDocumentBytes} bytes.");
                continue;
            }

            await context.AddAsync(bytes, ct);
        }
    }

    // --- HTTP with the allow-list, no redirects and size limits ---

    private async Task<Stream> OpenAsync(HttpClient http, string url, long limit, CancellationToken ct, string? accept = null) =>
        (await SendAsync(http, url, limit, accept, null, ct)).Body!;

    /// <summary>One GET; with an entity tag, the body is null when the source says nothing changed since.</summary>
    private async Task<(Stream? Body, string? ETag)> SendAsync(HttpClient http, string url, long limit, string? accept, string? etag, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, CheckUrl(url));
        if (accept is not null)
        {
            request.Headers.TryAddWithoutValidation("Accept", accept);
        }

        if (etag is not null)
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", etag);
        }

        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        try
        {
            if (etag is not null && response.StatusCode == HttpStatusCode.NotModified)
            {
                response.Dispose();
                return (null, etag);
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var wait = response.Headers.RetryAfter is { } retry
                    ? retry.Delta ?? (retry.Date is { } date ? date - clock.UtcNow : null)
                    : null;
                throw new AdvisoryRateLimitedException(wait is { } w && w > TimeSpan.Zero ? (w > TimeSpan.FromHours(24) ? TimeSpan.FromHours(24) : w) : TimeSpan.FromMinutes(5));
            }

            if ((int)response.StatusCode is >= 300 and < 400)
            {
                throw new HttpRequestException($"The source answered with a redirect ({(int)response.StatusCode}); redirects are not followed.");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"The source answered {(int)response.StatusCode}.", null, response.StatusCode);
            }

            if (response.Content.Headers.ContentLength > limit)
            {
                throw new InvalidDataException($"The answer is larger than {limit} bytes.");
            }

            return (new BoundedStream(await response.Content.ReadAsStreamAsync(ct), limit, response), response.Headers.ETag?.ToString());
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    private async Task<byte[]> ReadAsync(HttpClient http, string url, long limit, CancellationToken ct, string? accept = null)
    {
        await using var stream = await OpenAsync(http, url, limit, ct, accept);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct);
        return buffer.ToArray();
    }

    private async Task DownloadAsync(HttpClient http, string url, string file, long limit, CancellationToken ct)
    {
        await using var stream = await OpenAsync(http, url, limit, ct);
        await using var target = File.Create(file);
        await stream.CopyToAsync(target, ct);
    }

    private Uri CheckUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length > 0)
        {
            throw new InvalidOperationException("An advisory source address must be an https URL without user name or password.");
        }

        if (!WebhookUrls.IsAllowed(uri.IdnHost.ToLowerInvariant(), uri.Port, uri.Scheme, options.AllowList))
        {
            throw new InvalidOperationException($"The host {uri.IdnHost} is not on this installation's list (Advisories:AllowedHosts, set by the operator).");
        }

        return uri;
    }

    private static async Task<byte[]?> ReadBoundedAsync(Stream stream, int limit, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > limit)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    /// <summary>Collects records of one run and stores them in batches, each batch in a unit of work of its own.</summary>
    private sealed class RunContext(AdvisorySync owner, AdvisorySyncRun run, AdvisorySource source)
    {
        private readonly List<(byte[] Document, OsvRecord? Record)> pending = [];

        public AdvisorySyncRun Run => run;

        public AdvisorySource Source => source;

        public int Rejections { get; private set; }

        public DateTimeOffset? NewestModified { get; set; }

        /// <summary>Entries of a source that is not a set of advisories (KEV); null: count the advisories.</summary>
        public int? Records { get; set; }

        public void Reject(string what, string why)
        {
            Rejections++;
            run.Rejected++;
            if (Rejections == 1)
            {
                var name = what.Length <= 120 ? what : what[..120];
                run.Error = $"{name}: {why}";
            }
            else
            {
                run.Error = $"{Rejections} records rejected; first: {run.Error?.Split(" records rejected; first: ")[^1]}";
            }
        }

        public Task AddAsync(byte[] bytes, CancellationToken ct) => AddAsync(null, bytes, ct);

        /// <summary>A record already read from another format (NVD, MSRC), with the document it is kept as.</summary>
        public async Task AddAsync(OsvRecord? read, byte[] document, CancellationToken ct)
        {
            pending.Add((document, read));
            if (pending.Count >= Batch)
            {
                await FlushAsync(ct);
            }
        }

        public async Task FlushAsync(CancellationToken ct)
        {
            if (pending.Count == 0)
            {
                return;
            }

            await using var scope = owner.Scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AftoryDbContext>();
            var parsed = new List<OsvRecord>();
            var originals = new Dictionary<OsvRecord, byte[]>();
            foreach (var (bytes, read) in pending)
            {
                var (record, error) = read is not null ? (read, null) : OsvRecords.Parse(bytes);
                if (record is null)
                {
                    Reject("record", error!);
                    continue;
                }

                // The same record twice in one batch (two archives of one mirror): the newer one counts.
                parsed.RemoveAll(p => p.Id == record.Id && p.Modified <= record.Modified);
                if (parsed.Any(p => p.Id == record.Id))
                {
                    continue;
                }

                parsed.Add(record);
                originals[record] = bytes;
            }

            pending.Clear();
            var ids = parsed.Select(p => p.Id).ToList();
            var existing = await db.Advisories.Where(a => ids.Contains(a.Identifier)).ToDictionaryAsync(a => a.Identifier, ct);
            var now = owner.Clock.UtcNow;
            foreach (var record in parsed)
            {
                if (NewestModified is null || record.Modified > NewestModified)
                {
                    NewestModified = record.Modified;
                }

                existing.TryGetValue(record.Id, out var advisory);
                if (advisory is not null && (advisory.DocumentSha256 == record.Sha256 || record.Modified < advisory.ModifiedAt))
                {
                    run.Unchanged++; // The same bytes, or an older copy (a mirror behind the feed): the newest stays.
                    continue;
                }

                var revision = (advisory?.Revision ?? 0) + 1;
                if (advisory is null)
                {
                    advisory = new Advisory { Id = Guid.CreateVersion7(), Identifier = record.Id, DocumentSha256 = record.Sha256, SourceId = source.Id };
                    db.Advisories.Add(advisory);
                    run.New++;
                }
                else
                {
                    await db.AdvisoryPackages.Where(p => p.AdvisoryId == advisory.Id).ExecuteDeleteAsync(ct);
                    run.Revised++;
                }

                if (record.Withdrawn is not null && advisory.WithdrawnAt is null)
                {
                    run.Withdrawn++;
                }

                advisory.Aliases = [.. record.Aliases];
                advisory.Summary = record.Summary;
                advisory.Severity = record.Severity;
                advisory.CvssVector = record.CvssVector;
                advisory.CvssScore = record.CvssScore;
                advisory.Url = record.Url;
                advisory.PublishedAt = record.Published;
                advisory.ModifiedAt = record.Modified;
                advisory.WithdrawnAt = record.Withdrawn;
                advisory.Revision = revision;
                advisory.DocumentSha256 = record.Sha256;
                advisory.SourceId = source.Id;
                advisory.UpdatedAt = now;
                db.AdvisoryRevisions.Add(new AdvisoryRevision
                {
                    AdvisoryId = advisory.Id,
                    Revision = revision,
                    ModifiedAt = record.Modified,
                    WithdrawnAt = record.Withdrawn,
                    DocumentSha256 = record.Sha256,
                    Document = System.Text.Encoding.UTF8.GetString(originals[record]),
                    SourceId = source.Id,
                    RunId = run.Id,
                    FetchedAt = now,
                });
                var ordinal = 0;
                foreach (var p in record.Packages)
                {
                    db.AdvisoryPackages.Add(new AdvisoryPackage
                    {
                        AdvisoryId = advisory.Id,
                        Ordinal = ordinal++,
                        Ecosystem = p.Ecosystem.Length <= 50 ? p.Ecosystem : p.Ecosystem[..50],
                        Name = p.Name,
                        DisplayName = p.DisplayName,
                        Ranges = OsvRecords.RangesJson(p.Ranges),
                        Versions = [.. p.Versions],
                    });
                }
            }

            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>A response body that fails once it passes its limit, whatever Content-Length said.</summary>
    private sealed class BoundedStream(Stream inner, long limit, HttpResponseMessage response) : Stream
    {
        private long total;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => total; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            Count(await inner.ReadAsync(buffer, cancellationToken));

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        private int Count(int read)
        {
            total += read;
            return total > limit ? throw new InvalidDataException($"The answer is larger than {limit} bytes.") : read;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
                response.Dispose();
            }

            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await inner.DisposeAsync();
            response.Dispose();
            await base.DisposeAsync();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Advisory source {Source} failed; the checkpoint is kept and the run is retried later")]
    private static partial void LogRunFailed(ILogger logger, Exception ex, string source);

    [LoggerMessage(Level = LogLevel.Information, Message = "Advisory source {Source}: {Outcome}, {New} new, {Revised} revised, {Unchanged} unchanged, {Rejected} rejected")]
    private static partial void LogRunFinished(ILogger logger, string source, AdvisorySyncOutcome outcome, int @new, int revised, int unchanged, int rejected);
}
