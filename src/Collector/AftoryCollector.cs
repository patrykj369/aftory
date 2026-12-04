// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Aftory.Observation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Aftory.Collector;

/// <summary>What the collector did last, for the application's own health page or logs. Never contains the token.</summary>
public sealed record CollectorStatus(
    bool Enabled,
    string? DisabledReason,
    DateTimeOffset? LastObservedAt,
    DateTimeOffset? LastDeliveredAt,
    string? LastFailure,
    DateTimeOffset? LastFailureAt,
    int ConsecutiveFailures,
    int Queued,
    long Dropped);

/// <summary>Why a delivery or observation failed, in stable codes (docs/41).</summary>
public static class CollectorFailures
{
    /// <summary>401: the credential is unknown, expired or revoked. Not retried; the next heartbeat tries once more.</summary>
    public const string Unauthorized = "unauthorized";
    /// <summary>403: the source is not active, may not send runtime, or has no scope over this node. Not retried.</summary>
    public const string Forbidden = "forbidden";
    /// <summary>400, 409, 413, 415: Aftory will never accept this event. Dropped.</summary>
    public const string Rejected = "rejected";
    public const string RateLimited = "rate_limited";
    public const string ServerError = "server_error";
    public const string Timeout = "timeout";
    public const string Unreachable = "unreachable";
    /// <summary>The process could not be observed; nothing is sent, so Aftory keeps what it knew.</summary>
    public const string NotObserved = "not_observed";
    /// <summary>The observation is larger than the event limit; not sent.</summary>
    public const string TooLarge = "too_large";
}

/// <summary>
/// The Collector SDK (FR-076–079, docs/41): observes its own process at start-up and on a heartbeat, and pushes each
/// observation to the operator's Aftory over HTTPS with a source credential. Outbound only: it opens no port, and a
/// response is only ever a delivery receipt, never something to execute. Nothing it does can block or fail the
/// application: observations queue in a bounded buffer, deliveries retry with a capped backoff, and every error is
/// caught, counted and logged without the token.
/// </summary>
public sealed partial class AftoryCollector
{
    public const string Method = "collector-sdk-in-process-v1";
    public const string UserAgent = "aftory-collector/0.1";

    private readonly EffectiveSettings _settings;
    private readonly HttpClient _http;
    private readonly IProcessReader _reader;
    private readonly Func<DateTimeOffset> _clock;
    private readonly CollectorOptions _options;
    private readonly ILogger _logger;
    private readonly Queue<string> _queue = new();
    private readonly Lock _gate = new();
    private DateTimeOffset? _lastObserved;
    private DateTimeOffset? _lastDelivered;
    private string? _lastFailure;
    private DateTimeOffset? _lastFailureAt;
    private int _failures;
    private long _dropped;

    public AftoryCollector(CollectorOptions options, HttpClient http, IProcessReader? reader = null, Func<DateTimeOffset>? clock = null, ILogger? logger = null,
        Func<string, string?>? environment = null)
    {
        _options = options;
        _settings = EffectiveSettings.From(options, environment ?? Environment.GetEnvironmentVariable);
        _http = http;
        _reader = reader ?? new InProcessReader();
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _logger = logger ?? NullLogger.Instance;
    }

    public EffectiveSettings Settings => _settings;

    public CollectorStatus Status
    {
        get
        {
            lock (_gate)
            {
                return new(_settings.Enabled, _settings.DisabledReason, _lastObserved, _lastDelivered, _lastFailure, _lastFailureAt, _failures, _queue.Count, _dropped);
            }
        }
    }

    /// <summary>Observes the process once and queues the event. False when disabled or when there is nothing trustworthy to send.</summary>
    public bool Observe()
    {
        if (!_settings.Enabled)
        {
            return false;
        }

        string body;
        try
        {
            var snapshot = _reader.Read(Environment.ProcessId);
            var observedAt = _clock();
            var target = new MeasurementTarget(_settings.InstallationExternalId, _settings.NodeExternalId, _settings.ApplicationDirectory, _settings.ClaimedReleaseExternalId);
            var artifacts = RuntimeObservation.Artifacts(snapshot, target.ApplicationDirectory);
            if (!artifacts.Any(a => a.Loaded))
            {
                throw new MeasurementException("No assembly of the application directory is loaded; check ApplicationDirectory.");
            }

            body = RuntimeObservation.Event(snapshot, target, artifacts, observedAt, Method, "sdk").ToJsonString();
            lock (_gate)
            {
                _lastObserved = observedAt;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Including MeasurementException and IO errors: no event, Aftory keeps what it knew and freshness shows the gap.
            Fail(CollectorFailures.NotObserved, $"The process could not be observed: {ex.Message}");
            return false;
        }

        if (Encoding.UTF8.GetByteCount(body) > _options.MaxEventBytes)
        {
            Fail(CollectorFailures.TooLarge, "The observation is larger than the event limit and was not sent.");
            return false;
        }

        lock (_gate)
        {
            while (_queue.Count >= Math.Max(1, _options.MaxQueuedEvents))
            {
                _queue.Dequeue();
                _dropped++;
            }

            _queue.Enqueue(body);
        }

        return true;
    }

    /// <summary>
    /// Sends the queued observations, oldest first, until the queue is empty or a delivery fails for a reason that may
    /// pass. Returns how long to wait before trying again, or null when there is nothing to retry.
    /// </summary>
    public async Task<TimeSpan?> DeliverAsync(CancellationToken ct)
    {
        while (_settings.Enabled && !ct.IsCancellationRequested)
        {
            string body;
            lock (_gate)
            {
                if (_queue.Count == 0)
                {
                    return null;
                }

                body = _queue.Peek();
            }

            var (delivered, retryAfter) = await SendAsync(body, ct);
            if (retryAfter is not null)
            {
                return retryAfter;
            }

            lock (_gate)
            {
                // Delivered, or refused for good: either way this event is done.
                if (_queue.Count > 0 && ReferenceEquals(_queue.Peek(), body))
                {
                    _queue.Dequeue();
                }

                if (!delivered)
                {
                    _dropped++;
                }
            }
        }

        return null;
    }

    /// <summary>Start-up observation, then one every heartbeat; deliveries in between. Returns only when cancelled.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        if (!_settings.Enabled)
        {
            LogOff(_logger, _settings.DisabledReason);
            return;
        }

        // Never on the application's start-up path: everything below runs on the thread pool.
        await Task.Yield();
        var endpoint = _settings.IngestUri!.GetLeftPart(UriPartial.Authority);
        LogStarted(_logger, _settings.NodeExternalId, _settings.InstallationExternalId, endpoint, _settings.HeartbeatInterval);
        var nextObservation = DateTimeOffset.UtcNow;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (DateTimeOffset.UtcNow >= nextObservation)
                {
                    nextObservation = DateTimeOffset.UtcNow + _settings.HeartbeatInterval;
                    Observe();
                }

                var retry = await DeliverAsync(ct);
                var untilObservation = nextObservation - DateTimeOffset.UtcNow;
                var wait = retry is { } r && r < untilObservation ? r : untilObservation;
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // A bug here must not stop the host (BackgroundService would): note it and carry on at the next heartbeat.
                Fail("internal", $"Unexpected collector error: {ex.GetType().Name}");
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(30), ct);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    /// <summary>2 s, 4 s, 8 s ... up to the configured maximum; jitter is added by the caller.</summary>
    public static TimeSpan RetryDelay(int consecutiveFailures, TimeSpan max)
    {
        var seconds = 2 * Math.Pow(2, Math.Clamp(consecutiveFailures - 1, 0, 30));
        return TimeSpan.FromSeconds(Math.Min(seconds, max.TotalSeconds));
    }

    private async Task<(bool Delivered, TimeSpan? RetryAfter)> SendAsync(string body, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_options.RequestTimeout);
        using var request = new HttpRequestMessage(HttpMethod.Post, _settings.IngestUri) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.Token);
        request.Headers.UserAgent.ParseAdd(UserAgent);
        try
        {
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            var status = (int)response.StatusCode;
            if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Created or HttpStatusCode.Accepted)
            {
                await NoteReceiptAsync(response, timeout.Token);
                lock (_gate)
                {
                    _lastDelivered = _clock();
                    _failures = 0;
                    _lastFailure = null;
                }

                return (true, null);
            }

            if (status == 429)
            {
                var wait = response.Headers.RetryAfter?.Delta ?? RetryDelay(_failures + 1, _options.MaxRetryDelay);
                Fail(CollectorFailures.RateLimited, "Aftory asked to slow down.");
                return (false, wait < _options.MaxRetryDelay ? wait : _options.MaxRetryDelay);
            }

            if (status >= 500)
            {
                Fail(CollectorFailures.ServerError, string.Create(CultureInfo.InvariantCulture, $"Aftory answered {status}."));
                return (false, Jittered(RetryDelay(_failures, _options.MaxRetryDelay)));
            }

            var code = status switch
            {
                401 => CollectorFailures.Unauthorized,
                403 => CollectorFailures.Forbidden,
                _ => CollectorFailures.Rejected,
            };
            Fail(code, string.Create(CultureInfo.InvariantCulture, $"Aftory refused the observation ({status}); it is not sent again."), warn: true);
            return (false, null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Fail(CollectorFailures.Timeout, "Aftory did not answer in time.");
            return (false, Jittered(RetryDelay(_failures, _options.MaxRetryDelay)));
        }
        catch (HttpRequestException ex)
        {
            Fail(CollectorFailures.Unreachable, $"Aftory could not be reached: {ex.HttpRequestError}.");
            return (false, Jittered(RetryDelay(_failures, _options.MaxRetryDelay)));
        }
    }

    /// <summary>A quarantined observation is accepted but does not count: say so in the log, with the reasons, so the vendor can fix the identity.</summary>
    private async Task NoteReceiptAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var text = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(text.Length <= 64 * 1024 ? text : "{}");
            if (doc.RootElement.TryGetProperty("validation", out var v) && v.GetString() == "quarantined")
            {
                var reasons = doc.RootElement.TryGetProperty("validationReasons", out var r) && r.ValueKind == JsonValueKind.Array
                    ? string.Join(", ", r.EnumerateArray().Select(x => x.GetString()))
                    : "";
                LogQuarantined(_logger, _settings.NodeExternalId, reasons);
            }
        }
        catch (Exception ex) when (ex is JsonException or HttpRequestException or OperationCanceledException or InvalidOperationException)
        {
            // The receipt is only diagnostics; the status code already said it was delivered.
        }
    }

    private void Fail(string code, string message, bool warn = false)
    {
        lock (_gate)
        {
            _failures++;
            _lastFailure = code;
            _lastFailureAt = _clock();
        }

        LogFailure(_logger, warn ? LogLevel.Warning : LogLevel.Information, message, code);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Aftory collector is off ({Reason}).")]
    private static partial void LogOff(ILogger logger, string? reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Aftory collector reports node {Node} of installation {Installation} to {Endpoint} every {Interval}.")]
    private static partial void LogStarted(ILogger logger, string node, string installation, string endpoint, TimeSpan interval);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Aftory quarantined the observation of node {Node}: {Reasons}.")]
    private static partial void LogQuarantined(ILogger logger, string node, string reasons);

    [LoggerMessage(Message = "Aftory collector: {Message} [{Code}]")]
    private static partial void LogFailure(ILogger logger, LogLevel level, string message, string code);

    private static TimeSpan Jittered(TimeSpan delay) => delay * (0.8 + (Random.Shared.NextDouble() * 0.4));
}
