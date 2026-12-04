// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Aftory.Collector;

/// <summary>
/// One line in Program.cs of an ASP.NET Core application (also under IIS) or a worker service:
/// <c>builder.Services.AddAftoryCollector(builder.Configuration.GetSection("Aftory:Collector"));</c>. Without
/// <c>Enabled: true</c> in that section it registers a collector that stays off (docs/41).
/// </summary>
public static class CollectorServiceCollectionExtensions
{
    public static IServiceCollection AddAftoryCollector(this IServiceCollection services, IConfiguration section) =>
        services.AddAftoryCollector(options => Bind(section, options));

    public static IServiceCollection AddAftoryCollector(this IServiceCollection services, Action<CollectorOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        services.TryAddSingleton(sp =>
        {
            var options = new CollectorOptions();
            configure(options);
            // Own client: no redirects (the bearer token must never follow one), no cookies, no proxy credentials of the app.
            var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
            {
                Timeout = Timeout.InfiniteTimeSpan,
            };
            return new AftoryCollector(options, http, logger: sp.GetService<ILoggerFactory>()?.CreateLogger("Aftory.Collector"));
        });
        services.AddHostedService<CollectorHostedService>();
        return services;
    }

    /// <summary>Reads the known keys only; no reflection binder, so the package stays small.</summary>
    private static void Bind(IConfiguration section, CollectorOptions options)
    {
        static TimeSpan? Time(string? value) => TimeSpan.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var t) ? t : null;
        options.Enabled = bool.TryParse(section["Enabled"], out var enabled) && enabled;
        options.Endpoint = Uri.TryCreate(section["Endpoint"], UriKind.Absolute, out var endpoint) ? endpoint : null;
        options.Token = section["Token"];
        options.InstallationExternalId = section["InstallationExternalId"];
        options.NodeExternalId = section["NodeExternalId"];
        options.ClaimedReleaseExternalId = section["ClaimedReleaseExternalId"];
        options.ApplicationDirectory = section["ApplicationDirectory"];
        options.HeartbeatInterval = Time(section["HeartbeatInterval"]) ?? options.HeartbeatInterval;
        options.RequestTimeout = Time(section["RequestTimeout"]) ?? options.RequestTimeout;
        options.MaxRetryDelay = Time(section["MaxRetryDelay"]) ?? options.MaxRetryDelay;
        if (int.TryParse(section["MaxQueuedEvents"], System.Globalization.CultureInfo.InvariantCulture, out var queued))
        {
            options.MaxQueuedEvents = queued;
        }
    }
}

/// <summary>Runs the collector next to the application; starting and stopping it never waits on Aftory.</summary>
public sealed class CollectorHostedService(AftoryCollector collector) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => collector.RunAsync(stoppingToken);
}
