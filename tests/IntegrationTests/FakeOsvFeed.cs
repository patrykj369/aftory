// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Text;

namespace Aftory.IntegrationTests;

/// <summary>
/// Stands in for the OSV export behind <c>AdvisoryTransport</c> (PSCP-090): serves all.zip, modified_id.csv and single
/// records of one ecosystem from memory, answers what a test scripted (429, 503, a redirect), and records every request
/// so a test can check that nothing about an organisation was sent.
/// </summary>
internal sealed class FakeOsvFeed : HttpMessageHandler
{
    public const string Host = "osv.feed.test";
    public const string BaseUrl = $"https://{Host}";

    public sealed record Request(string Method, Uri Url, string Headers, string? Body);

    public ConcurrentQueue<Request> Requests { get; } = new();

    /// <summary>Records by id: (modified, JSON). The archive and the list are built from them on each request.</summary>
    public ConcurrentDictionary<string, (DateTimeOffset Modified, string Json)> Records { get; } = new();

    /// <summary>Scripted answers by path; each is used once, then the path answers normally again.</summary>
    public ConcurrentDictionary<string, ConcurrentQueue<Func<HttpResponseMessage>>> Script { get; } = new();

    public void Add(string id, DateTimeOffset modified, string json) => Records[id] = (modified, json);

    public void Next(string path, Func<HttpResponseMessage> answer) => Script.GetOrAdd(path, _ => new()).Enqueue(answer);

    public int Count(string path) => Requests.Count(r => r.Url.AbsolutePath == path);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Enqueue(new Request(request.Method.Method, request.RequestUri!, request.Headers.ToString(), body));
        var path = request.RequestUri!.AbsolutePath;
        if (Script.TryGetValue(path, out var queue) && queue.TryDequeue(out var scripted))
        {
            return scripted();
        }

        var parts = path.Trim('/').Split('/');
        if (parts.Length != 2)
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        if (parts[1] == "modified_id.csv")
        {
            var csv = string.Join('\n', Records.OrderByDescending(r => r.Value.Modified)
                .Select(r => $"{r.Value.Modified.UtcDateTime:yyyy-MM-ddTHH:mm:ss.fff}000000Z,{r.Key}")); // nanoseconds, as OSV writes them
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(csv + "\n", Encoding.UTF8, "text/csv") };
        }

        if (parts[1] == "all.zip")
        {
            using var buffer = new MemoryStream();
            using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var (id, (_, json)) in Records)
                {
                    await using var entry = zip.CreateEntry($"{id}.json").Open();
                    await entry.WriteAsync(Encoding.UTF8.GetBytes(json), cancellationToken);
                }
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(buffer.ToArray()) };
        }

        var recordId = parts[1].EndsWith(".json", StringComparison.Ordinal) ? Uri.UnescapeDataString(parts[1][..^5]) : null;
        return recordId is not null && Records.TryGetValue(recordId, out var record)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(record.Json, Encoding.UTF8, "application/json") }
            : new HttpResponseMessage(HttpStatusCode.NotFound);
    }
}
