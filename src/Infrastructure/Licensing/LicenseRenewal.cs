// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Aftory.Domain.Licensing;
using Microsoft.Extensions.DependencyInjection;

namespace Aftory.Infrastructure.Licensing;

/// <summary>The HTTP stack towards the owner's service; a singleton so tests can put a service in memory behind it.</summary>
public sealed class LicenseTransport : IDisposable
{
    public LicenseTransport() : this(new SocketsHttpHandler
    {
        // The number goes to the address in the build or nowhere.
        AllowAutoRedirect = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    })
    {
    }

    public LicenseTransport(HttpMessageHandler handler) => Handler = handler;

    public HttpMessageHandler Handler { get; }

    public void Dispose() => Handler.Dispose();
}

/// <summary>
/// Asks once a day for a newer key of the licence in force (ADR-035, docs/91 §4). The request carries the licence number and
/// nothing else: no counts, names, versions or addresses. No answer changes nothing.
/// </summary>
public sealed class LicenseRenewal(IServiceScopeFactory scopes, LicenseTrust trust, LicenseTransport transport)
{
    private const int MaxAnswerBytes = 16 * 1024;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private sealed record Question(string Number);

    private sealed record Answer(string? Key);

    /// <summary>One round of the worker: keeps the 90 days up to date and asks for a newer key when a day has passed.</summary>
    public async Task<LicenseRenewalOutcome?> RunDueAsync(CancellationToken ct)
    {
        string? number;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var licenses = scope.ServiceProvider.GetRequiredService<Licenses>();
            await licenses.TrackAsync(ct);
            number = await licenses.BeginRenewalAsync(ct);
        }

        if (number is null)
        {
            return null;
        }

        var (answered, key) = await AskAsync(number, ct);
        await using var after = scopes.CreateAsyncScope();
        return await after.ServiceProvider.GetRequiredService<Licenses>().EndRenewalAsync(number, answered, key, ct);
    }

    private async Task<(bool Answered, string? Key)> AskAsync(string number, CancellationToken ct)
    {
        try
        {
            using var client = new HttpClient(transport.Handler, disposeHandler: false) { Timeout = Timeout, MaxResponseContentBufferSize = MaxAnswerBytes };
            using var request = new HttpRequestMessage(HttpMethod.Post, trust.RenewalUrl) { Content = JsonContent.Create(new Question(number)) };
            using var response = await client.SendAsync(request, ct);
            return response.StatusCode switch
            {
                HttpStatusCode.NoContent => (true, null),
                // An answer without a key is not an answer: "nothing newer" is 204.
                HttpStatusCode.OK when (await response.Content.ReadFromJsonAsync<Answer>(ct))?.Key is { } key => (true, key),
                _ => (false, null),
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or NotSupportedException or InvalidOperationException
            || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return (false, null);
        }
    }
}
