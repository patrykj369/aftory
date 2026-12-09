// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json;
using Aftory.Infrastructure.Platform;

namespace Aftory.Api.Commands;

/// <summary>
/// Operations status for a platform operator (NFR-08, PSCP-051): "Aftory.Api operations" prints the snapshot as JSON and
/// exits 0 when nothing needs attention, 1 on a warning and 2 on a critical alert, so a cron job or a monitoring agent
/// can alarm on the exit code. The same snapshot is served at /health/operations inside the container network.
/// </summary>
internal static class OperationsCommand
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web) { WriteIndented = true };

    public static async Task<int> RunAsync(IServiceProvider services, TextWriter output)
    {
        await using var scope = services.CreateAsyncScope();
        var snapshot = await scope.ServiceProvider.GetRequiredService<OperationsMonitor>().SnapshotAsync(CancellationToken.None);
        await output.WriteLineAsync(JsonSerializer.Serialize(snapshot, Json));
        return ExitCode(snapshot);
    }

    internal static int ExitCode(OperationsSnapshot snapshot) => snapshot.Status switch
    {
        "ok" => 0,
        "warning" => 1,
        _ => 2,
    };
}
