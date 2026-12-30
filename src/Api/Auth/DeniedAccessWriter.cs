// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Infrastructure.Platform;

namespace Aftory.Api.Auth;

/// <summary>Writes the counted refusals once a minute, and the last ones when the API stops.</summary>
internal sealed partial class DeniedAccessWriter(DeniedAccess denied, ILogger<DeniedAccessWriter> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await WriteAsync(false, stoppingToken);
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await WriteAsync(true, cancellationToken);
    }

    private async Task WriteAsync(bool all, CancellationToken ct)
    {
        try
        {
            await denied.FlushAsync(all, ct);
        }
#pragma warning disable CA1031 // The next minute tries again; a database that is away must not stop the API.
        catch (Exception e) when (e is not OperationCanceledException)
#pragma warning restore CA1031
        {
            LogFailed(logger, e);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Counted refusals could not be written to the audit yet")]
    private static partial void LogFailed(ILogger logger, Exception e);
}
