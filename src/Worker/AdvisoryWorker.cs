// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Infrastructure.Advisories;
using Aftory.Infrastructure.Platform;

namespace Aftory.Worker;

/// <summary>
/// Fetches advisories from the sources the operator configured (PSCP-090, docs/68 §2), apart from the main loop: a first
/// download of a large ecosystem takes minutes and must not hold up events and jobs. Every minute it runs the sources
/// that are due, in one worker at a time. Nothing to do when no source is configured.
/// </summary>
internal sealed partial class AdvisoryWorker(AdvisorySync sync, AdvisoryOptions options, IServiceScopeFactory scopes, ILogger<AdvisoryWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            if (options.Sources.Count == 0)
            {
                continue;
            }

            try
            {
                await WorkerLocks.RunAloneAsync(scopes, WorkerLocks.Periodic.AdvisorySync, () => sync.RunDueAsync(stoppingToken), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Advisory sync failed; retrying in a minute")]
    private static partial void LogFailed(ILogger logger, Exception ex);
}
