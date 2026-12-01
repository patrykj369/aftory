// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Api.Http;

/// <summary>
/// Container healthcheck without curl/wget in the runtime image: the API binary probes its own
/// readiness endpoint and exits 0 (healthy) or 1.
/// </summary>
internal static class ContainerHealthCheck
{
    public static async Task<int> RunAsync(string ports)
    {
        var port = ports.Split(';', ',')[0].Trim();
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        try
        {
            using var response = await client.GetAsync(new Uri($"http://127.0.0.1:{port}/health/ready"));
            return response.IsSuccessStatusCode ? 0 : 1;
        }
        catch (HttpRequestException)
        {
            return 1;
        }
        catch (TaskCanceledException)
        {
            return 1;
        }
    }
}
