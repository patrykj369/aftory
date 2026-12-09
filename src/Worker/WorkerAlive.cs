// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Worker;

/// <summary>
/// Liveness of the worker's main loop for the container probe: every round of the loop touches a file in /tmp, and
/// <c>Aftory.Worker healthcheck</c> reports healthy while that file is younger than <c>Worker:AliveSeconds</c> (300).
/// A loop stuck on one call stops touching it, which a process check would not notice. The database heartbeat
/// (worker_heartbeats, docs/48) answers the other question: whether any worker is alive, seen from the API.
/// </summary>
internal static class WorkerAlive
{
    public static string PathOf(IConfiguration configuration) =>
        configuration["Worker:AliveFile"] ?? Path.Combine(Path.GetTempPath(), "aftory-worker-alive");

    public static void Touch(string path)
    {
        try
        {
            File.WriteAllText(path, string.Empty);
        }
        catch (IOException)
        {
            // A read-only /tmp only costs the probe; the worker keeps working.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public static bool Check(IConfiguration configuration, DateTimeOffset now)
    {
        var path = PathOf(configuration);
        var limit = TimeSpan.FromSeconds(configuration.GetValue("Worker:AliveSeconds", 300.0));
        return File.Exists(path) && now - File.GetLastWriteTimeUtc(path) < limit;
    }
}
