// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Domain.Time;
using Aftory.Infrastructure.Platform;

namespace Aftory.Worker;

/// <summary>
/// Tells the operations monitor that this worker is alive (PSCP-051) and, every few minutes, writes the active
/// operations alerts to the log as warnings or errors, so an alert reaches whoever watches the logs even when nobody
/// polls /health/operations (NFR-08, docs/48).
/// </summary>
internal sealed partial class HeartbeatService(
    IServiceScopeFactory scopeFactory,
    JobRunner jobs,
    OperationsOptions options,
    IClock clock,
    ILogger<HeartbeatService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var started = clock.UtcNow;
        var nextAlertLog = started + options.AlertLogInterval;
        using var timer = new PeriodicTimer(options.HeartbeatInterval);

        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var monitor = scope.ServiceProvider.GetRequiredService<OperationsMonitor>();
                await monitor.BeatAsync(jobs.WorkerId, started, stoppingToken);
                if (clock.UtcNow >= nextAlertLog)
                {
                    nextAlertLog = clock.UtcNow + options.AlertLogInterval;
                    var snapshot = await monitor.SnapshotAsync(stoppingToken);
                    foreach (var alert in snapshot.Alerts)
                    {
                        if (alert.Severity == AlertSeverity.Critical)
                        {
                            LogCritical(logger, alert.Code, alert.Detail);
                        }
                        else
                        {
                            LogWarning(logger, alert.Code, alert.Detail);
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailure(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Operations alert {Code}: {Detail}")]
    private static partial void LogCritical(ILogger logger, string code, string detail);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Operations alert {Code}: {Detail}")]
    private static partial void LogWarning(ILogger logger, string code, string detail);

    [LoggerMessage(Level = LogLevel.Error, Message = "Worker heartbeat failed; the database may be unreachable")]
    private static partial void LogFailure(ILogger logger, Exception ex);
}
