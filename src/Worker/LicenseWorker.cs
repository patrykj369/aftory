// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Infrastructure.Licensing;
using Aftory.Infrastructure.Platform;

namespace Aftory.Worker;

/// <summary>Every hour: the 90 days of an instance over its limit, and once a day the question for a newer licence key (docs/91 §4).</summary>
internal sealed partial class LicenseWorker(LicenseRenewal renewal, IServiceScopeFactory scopes, ILogger<LicenseWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try
            {
                await WorkerLocks.RunAloneAsync(scopes, WorkerLocks.Periodic.License, async () =>
                {
                    if (await renewal.RunDueAsync(stoppingToken) is { } outcome)
                    {
                        LogRenewal(logger, outcome);
                    }
                }, stoppingToken);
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Asked for a newer licence key: {Outcome}")]
    private static partial void LogRenewal(ILogger logger, Aftory.Domain.Licensing.LicenseRenewalOutcome outcome);

    [LoggerMessage(Level = LogLevel.Error, Message = "Licence round failed; retrying in an hour")]
    private static partial void LogFailed(ILogger logger, Exception ex);
}
