// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace Aftory.Emitter;

public enum EmitOutcome
{
    /// <summary>Aftory stored it now.</summary>
    Accepted,
    /// <summary>Aftory already had exactly this; a retried pipeline step lands here.</summary>
    AlreadyKnown,
    /// <summary>Aftory refused it; sending it again will not help.</summary>
    Rejected,
    /// <summary>Aftory could not be reached or asked to come back later, and the retries ran out.</summary>
    Unavailable,
}

public sealed record EmitResult(EmitOutcome Outcome, int? Status, string Body)
{
    /// <summary>Process exit code: 0 stored or already known, 1 refused, 3 unavailable.</summary>
    public int ExitCode => Outcome switch
    {
        EmitOutcome.Accepted or EmitOutcome.AlreadyKnown => 0,
        EmitOutcome.Rejected => 1,
        _ => 3,
    };
}

/// <summary>What a pipeline knows about one deployment to one node.</summary>
public sealed record Deployment(string InstallationExternalId, string NodeExternalId, string ReleaseExternalId, string RunId, string Result,
    DateTimeOffset ObservedAt, string System = "azure-devops", int Attempt = 1);

/// <summary>
/// Sends the three pipeline inputs of FR-072 to Aftory, each on its own request, authenticated with a source credential.
/// The credential comes from the environment, never from the command line, so it does not end up in pipeline logs.
/// </summary>
public sealed class AftoryClient(HttpClient http, string token, int attempts = 4, TimeSpan? baseDelay = null)
{
    private readonly TimeSpan _delay = baseDelay ?? TimeSpan.FromSeconds(2);

    public Task<EmitResult> RegisterReleaseAsync(string productExternalId, string manifestJson, CancellationToken ct) =>
        SendAsync($"/api/v1/integration/products/{Uri.EscapeDataString(productExternalId)}/releases", manifestJson, "application/json", ct);

    /// <summary>SBOM formats Aftory accepts (PSCP-060) and the media type that names each of them.</summary>
    public static readonly IReadOnlyDictionary<string, string> SbomMediaTypes = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["cyclonedx-json"] = "application/vnd.cyclonedx+json",
        ["cyclonedx-xml"] = "application/vnd.cyclonedx+xml",
        ["spdx-json"] = "application/spdx+json",
        ["spdx-tag-value"] = "text/spdx",
    };

    /// <summary>The format a file name suggests when --format is not given: *.spdx.json, *.spdx, *.xml, otherwise CycloneDX JSON.</summary>
    public static string SbomFormatOf(string fileName) =>
        fileName.EndsWith(".spdx.json", StringComparison.OrdinalIgnoreCase) ? "spdx-json"
        : fileName.EndsWith(".spdx", StringComparison.OrdinalIgnoreCase) ? "spdx-tag-value"
        : fileName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ? "cyclonedx-xml"
        : "cyclonedx-json";

    public Task<EmitResult> ImportSbomAsync(string productExternalId, string releaseExternalId, string sbom, CancellationToken ct) =>
        ImportSbomAsync(productExternalId, releaseExternalId, sbom, "cyclonedx-json", ct);

    public Task<EmitResult> ImportSbomAsync(string productExternalId, string releaseExternalId, string sbom, string format, CancellationToken ct) =>
        SendAsync($"/api/v1/integration/products/{Uri.EscapeDataString(productExternalId)}/releases/{Uri.EscapeDataString(releaseExternalId)}/sbom-imports",
            sbom, SbomMediaTypes[format], ct);

    public Task<EmitResult> DeploymentAsync(Deployment deployment, CancellationToken ct) =>
        SendAsync("/api/v1/ingest/events", DeploymentEvent(deployment).ToJsonString(), "application/json", ct);

    /// <summary>
    /// Sends an ingest event written elsewhere, as it is: an operator measurement (aftory-measure, FR-073) carried from a
    /// server without network access. Aftory validates it like any other event; the client adds nothing to it.
    /// </summary>
    public Task<EmitResult> EventAsync(string eventJson, CancellationToken ct) => SendAsync("/api/v1/ingest/events", eventJson, "application/json", ct);

    /// <summary>What Aftory would do with the event, without storing it (docs/40): for trying a new integration before it counts.</summary>
    public Task<EmitResult> EventDryRunAsync(string eventJson, CancellationToken ct) =>
        SendAsync("/api/v1/ingest/events/dry-run", eventJson, "application/json", ct);

    /// <summary>
    /// Ingest event of kind pipeline, stage deployment (docs/06 §4). The id names the run, its attempt and the node, so a
    /// retried step is recognised as the same event, and a re-run of the stage is a new one. The release is a claim only:
    /// Aftory never treats a deployment as proof of what runs (FR-072).
    /// </summary>
    public static JsonObject DeploymentEvent(Deployment d) => new()
    {
        ["schemaVersion"] = 1,
        ["eventId"] = $"{d.System}-{d.RunId}-{d.Attempt.ToString(CultureInfo.InvariantCulture)}-deployment-{d.NodeExternalId}",
        ["kind"] = "pipeline",
        ["installationExternalId"] = d.InstallationExternalId,
        ["nodeExternalId"] = d.NodeExternalId,
        ["observedAt"] = d.ObservedAt.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
        ["claimedReleaseExternalId"] = d.ReleaseExternalId,
        ["pipeline"] = new JsonObject
        {
            ["system"] = d.System,
            ["runId"] = d.RunId,
            ["stage"] = "deployment",
            ["result"] = d.Result,
        },
    };

    private async Task<EmitResult> SendAsync(string path, string body, string mediaType, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(body, Encoding.UTF8, mediaType) };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            TimeSpan? wait;
            try
            {
                using var response = await http.SendAsync(request, ct);
                var text = await response.Content.ReadAsStringAsync(ct);
                var status = (int)response.StatusCode;
                if (response.StatusCode is HttpStatusCode.Created or HttpStatusCode.Accepted)
                {
                    return new EmitResult(EmitOutcome.Accepted, status, text);
                }

                if (response.StatusCode == HttpStatusCode.OK)
                {
                    return new EmitResult(EmitOutcome.AlreadyKnown, status, text);
                }

                if (status != 429 && status < 500)
                {
                    return new EmitResult(EmitOutcome.Rejected, status, text);
                }

                if (attempt >= attempts)
                {
                    return new EmitResult(EmitOutcome.Unavailable, status, text);
                }

                wait = response.Headers.RetryAfter?.Delta;
            }
            catch (HttpRequestException ex)
            {
                if (attempt >= attempts)
                {
                    return new EmitResult(EmitOutcome.Unavailable, null, ex.Message);
                }

                wait = null;
            }
            catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
            {
                if (attempt >= attempts)
                {
                    return new EmitResult(EmitOutcome.Unavailable, null, ex.Message);
                }

                wait = null;
            }

            await Task.Delay(wait ?? _delay * Math.Pow(2, attempt - 1), ct);
        }
    }
}
