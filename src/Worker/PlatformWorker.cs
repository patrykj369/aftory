// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Infrastructure.Platform;

namespace Aftory.Worker;

/// <summary>
/// Delivers outbox events and runs due jobs. Several worker processes can run side by side:
/// claims use row locks and leases, so each message and job is taken by one worker at a time.
/// Polls quickly while there is work and backs off to the idle interval when there is none.
/// </summary>
internal sealed partial class PlatformWorker(
    OutboxDispatcher outbox,
    JobRunner jobs,
    IConfiguration configuration,
    ILogger<PlatformWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var idle = TimeSpan.FromSeconds(configuration.GetValue("Worker:IdlePollSeconds", 2.0));
        LogStarted(logger, jobs.WorkerId);

        while (!stoppingToken.IsCancellationRequested)
        {
            var worked = 0;
            try
            {
                worked += await outbox.DispatchAsync(50, stoppingToken);
                worked += await jobs.RunDueAsync(20, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Database outage and the like: keep the process alive and try again after the idle delay.
                LogLoopFailed(logger, ex);
            }

            if (worked == 0)
            {
                await Task.Delay(idle, stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Platform worker {WorkerId} started")]
    private static partial void LogStarted(ILogger logger, string workerId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Worker loop failed; retrying after the idle delay")]
    private static partial void LogLoopFailed(ILogger logger, Exception ex);
}
