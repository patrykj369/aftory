// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Infrastructure.CustomerAccess;
using Aftory.Infrastructure.Platform;

namespace Aftory.Worker;

/// <summary>
/// Sends encrypted customer snapshots to the customer portal and has ended ones removed (PSCP-103, docs/84 §5), apart from
/// the main loop: a slow portal must not hold up events and jobs. Nothing to do when no portal is configured.
/// </summary>
internal sealed partial class CustomerPortalWorker(CustomerPortalSync sync, CustomerPortalOptions options, IServiceScopeFactory scopes,
    ILogger<CustomerPortalWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Enabled)
        {
            return;
        }

        // Someone waits for a new link to open and, more so, for a withdrawn one to stop.
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        do
        {
            try
            {
                await WorkerLocks.RunAloneAsync(scopes, WorkerLocks.Periodic.CustomerPortal, () => sync.RunDueAsync(stoppingToken), stoppingToken);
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

    [LoggerMessage(Level = LogLevel.Error, Message = "Customer portal round failed; retrying")]
    private static partial void LogFailed(ILogger logger, Exception ex);
}
