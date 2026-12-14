// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Collections.Concurrent;
using System.Net;

namespace Aftory.IntegrationTests;

/// <summary>
/// Stands in for Slack, Teams or a customer's own receiver behind <c>WebhookTransport</c>: records every request and
/// answers each URL path with the status a test chose (200 by default). Paths are random per test, so tests running
/// side by side do not see each other's messages.
/// </summary>
internal sealed class FakeWebhookReceiver : HttpMessageHandler
{
    /// <summary>On the allow-list of the test host (PostgresApiFactory); <see cref="OtherHost"/> is not.</summary>
    public const string Host = "hooks.receiver.test";

    public const string OtherHost = "metadata.internal.test";

    public static readonly FakeWebhookReceiver Instance = new();

    public sealed record Received(Uri Url, IReadOnlyDictionary<string, string> Headers, string Body);

    public ConcurrentQueue<Received> Requests { get; } = new();

    public ConcurrentDictionary<string, HttpStatusCode> Status { get; } = new();

    public static string NewPath() => $"/services/{Guid.NewGuid():N}/{Guid.NewGuid():N}";

    public IReadOnlyList<Received> For(string path) => [.. Requests.Where(r => r.Url.AbsolutePath == path)];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        var headers = request.Headers.Concat(request.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
            .ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
        Requests.Enqueue(new Received(request.RequestUri!, headers, body));
        return new HttpResponseMessage(Status.GetValueOrDefault(request.RequestUri!.AbsolutePath, HttpStatusCode.OK)) { Content = new StringContent("ok") };
    }
}
