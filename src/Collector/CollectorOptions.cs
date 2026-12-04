// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Collector;

/// <summary>
/// Settings of the Collector SDK (docs/41). Nothing is sent unless <see cref="Enabled"/> is set: the vendor opts in, and
/// the operator can always opt out with AFTORY_COLLECTOR_DISABLED, whatever the application's configuration says.
/// </summary>
public sealed class CollectorOptions
{
    /// <summary>Environment variable that turns the collector off on this machine, whatever the configuration says (FR-078).</summary>
    public const string OptOutVariable = "AFTORY_COLLECTOR_DISABLED";

    /// <summary>Environment variable with the source credential, so it never has to be in a configuration file.</summary>
    public const string TokenVariable = "AFTORY_COLLECTOR_TOKEN";

    /// <summary>Explicit opt-in. False by default: adding the package alone sends nothing.</summary>
    public bool Enabled { get; set; }

    /// <summary>Base address of the operator's own Aftory instance, https (http only for localhost). Never a vendor service.</summary>
    public Uri? Endpoint { get; set; }

    /// <summary>Source credential (an Aftory source with kind runtime). Prefer AFTORY_COLLECTOR_TOKEN; never logged.</summary>
    public string? Token { get; set; }

    /// <summary>The installation as registered in Aftory (installationExternalId).</summary>
    public string? InstallationExternalId { get; set; }

    /// <summary>
    /// The node as Aftory knows it, or a name the source maps to it (node identities, docs/25). Default: the machine
    /// name in lower case, which stays the same across restarts and updates of the application.
    /// </summary>
    public string? NodeExternalId { get; set; }

    /// <summary>The release the application believes it is. Only a claim: Aftory decides from the artifacts (FR-042).</summary>
    public string? ClaimedReleaseExternalId { get; set; }

    /// <summary>The application's own directory; default AppContext.BaseDirectory. Only assemblies under it are reported.</summary>
    public string? ApplicationDirectory { get; set; }

    /// <summary>How often the process is observed again after start-up. Between 10 seconds and 24 hours; 15 minutes by default.</summary>
    public TimeSpan HeartbeatInterval { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>Observations kept while Aftory cannot be reached; the oldest is dropped first, and freshness shows the gap.</summary>
    public int MaxQueuedEvents { get; set; } = 10;

    /// <summary>Time limit of one request.</summary>
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Longest wait between retries of a failed delivery.</summary>
    public TimeSpan MaxRetryDelay { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>An observation larger than this is not sent (Aftory refuses events over 1 MiB).</summary>
    public int MaxEventBytes { get; set; } = 1024 * 1024;
}

/// <summary>The settings after the opt-in, opt-out and validation: either usable, or the reason the collector stays off.</summary>
public sealed record EffectiveSettings(
    bool Enabled,
    string? DisabledReason,
    Uri? IngestUri,
    string? Token,
    string InstallationExternalId,
    string NodeExternalId,
    string? ClaimedReleaseExternalId,
    string ApplicationDirectory,
    TimeSpan HeartbeatInterval)
{
    public static readonly TimeSpan MinHeartbeat = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan MaxHeartbeat = TimeSpan.FromHours(24);

    /// <summary>Opt-out first, then opt-in, then everything a request needs. A misconfiguration disables, it never throws into the application.</summary>
    public static EffectiveSettings From(CollectorOptions options, Func<string, string?> environment)
    {
        var node = string.IsNullOrWhiteSpace(options.NodeExternalId) ? Environment.MachineName.ToLowerInvariant() : options.NodeExternalId.Trim();
        var appDir = string.IsNullOrWhiteSpace(options.ApplicationDirectory) ? AppContext.BaseDirectory : options.ApplicationDirectory;
        var token = string.IsNullOrWhiteSpace(options.Token) ? environment(CollectorOptions.TokenVariable)?.Trim() : options.Token.Trim();
        EffectiveSettings Off(string reason) => new(false, reason, null, null, options.InstallationExternalId ?? "", node, null, appDir, options.HeartbeatInterval);

        if (environment(CollectorOptions.OptOutVariable)?.Trim().ToLowerInvariant() is "1" or "true" or "yes")
        {
            return Off("opted_out");
        }

        if (!options.Enabled)
        {
            return Off("not_enabled");
        }

        if (options.Endpoint is not { IsAbsoluteUri: true } endpoint || (endpoint.Scheme != Uri.UriSchemeHttps && !(endpoint.Scheme == Uri.UriSchemeHttp && endpoint.IsLoopback))
            || !string.IsNullOrEmpty(endpoint.UserInfo))
        {
            return Off("endpoint_invalid");
        }

        if (string.IsNullOrEmpty(token))
        {
            return Off("token_missing");
        }

        if (string.IsNullOrWhiteSpace(options.InstallationExternalId) || options.InstallationExternalId.Length > 200 || node.Length > 200)
        {
            return Off("identity_missing");
        }

        if (options.HeartbeatInterval < MinHeartbeat || options.HeartbeatInterval > MaxHeartbeat)
        {
            return Off("heartbeat_invalid");
        }

        var ingest = new Uri(new Uri(endpoint.AbsoluteUri.TrimEnd('/') + "/"), "api/v1/ingest/events");
        return new(true, null, ingest, token, options.InstallationExternalId.Trim(), node, options.ClaimedReleaseExternalId, appDir, options.HeartbeatInterval);
    }
}
