// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.RateLimiting;
using Aftory.Api.Http;
using Aftory.Infrastructure.Intake;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Aftory.Api.Endpoints;

/// <summary>
/// Limits of the public form per client address (docs/81 §4). In memory, per API instance: an address is a key of the
/// limiter for as long as it is limited and is never stored or logged. IPv6 counts by /64, the part one subscriber gets.
/// </summary>
internal sealed class PublicFormLimiter(IntakeOptions options) : IDisposable
{
    private readonly PartitionedRateLimiter<string> _reports = Limiter(options.FormReportsPerAddressPerHour, TimeSpan.FromHours(1));
    private readonly PartitionedRateLimiter<string> _views = Limiter(options.FormViewsPerAddressPerMinute, TimeSpan.FromMinutes(1));

    /// <summary>Null when the request may go ahead; otherwise how long to wait.</summary>
    public TimeSpan? TryView(IPAddress? address) => TryAcquire(_views, address);

    public TimeSpan? TryReport(IPAddress? address) => TryAcquire(_reports, address);

    public void Dispose()
    {
        _reports.Dispose();
        _views.Dispose();
    }

    internal static PartitionedRateLimiter<string> Limiter(int permits, TimeSpan window) => PartitionedRateLimiter.Create<string, string>(key =>
        RateLimitPartition.GetSlidingWindowLimiter(key, _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = Math.Max(1, permits),
            Window = window,
            SegmentsPerWindow = 6,
            QueueLimit = 0,
            AutoReplenishment = true,
        }));

    internal static TimeSpan? TryAcquire(PartitionedRateLimiter<string> limiter, IPAddress? address)
    {
        using var lease = limiter.AttemptAcquire(Key(address));
        return lease.IsAcquired ? null : lease.TryGetMetadata(MetadataName.RetryAfter, out var after) ? after : TimeSpan.FromMinutes(10);
    }

    internal static string Key(IPAddress? address)
    {
        if (address is null)
        {
            return "unknown";
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return address.AddressFamily == AddressFamily.InterNetworkV6
            ? Convert.ToHexString(address.GetAddressBytes().AsSpan(0, 8))
            : address.ToString();
    }
}

/// <summary>
/// The public report form (PSCP-099, docs/81 §4): the only routes besides sign-in that answer without an account. Off
/// unless the operator and the organisation both open it. The random form address names the organisation; nothing in the
/// request does. A wrong, closed or retired address answers 404 like any other unknown path.
/// </summary>
internal static class PublicReportFormEndpoints
{
    public sealed record FormDto(string Organisation, IReadOnlyList<string> Contacts, string? PolicyUrl, int AcknowledgeDays, int DecisionDays);

    public sealed record FormRequest(Guid? SubmissionId, string? Title, string? Description, string? AffectedProduct, string? AffectedVersion,
        bool? ExploitationClaimed, string? PublicationPlannedOn, string? ReporterName, string? ReporterContact);

    public sealed record FormReceiptDto(string Reference, DateTimeOffset ReceivedAt);

    public static IEndpointRouteBuilder MapPublicReportFormEndpoints(this IEndpointRouteBuilder app)
    {
        var options = app.ServiceProvider.GetRequiredService<IntakeOptions>();

        app.MapGet("/api/v1/public/vulnerability-form/{formKey}", async Task<IResult> (string formKey, HttpContext http, PublicFormLimiter limiter,
                IntakeDesk desk, CancellationToken ct) =>
            {
                if (!options.PublicForm)
                {
                    return Problems.NotFound();
                }

                if (limiter.TryView(http.Connection.RemoteIpAddress) is { } wait)
                {
                    return TooMany(http, wait);
                }

                return await desk.EnterFormAsync(formKey, ct) is { } form
                    ? TypedResults.Ok(new FormDto(form.Organisation, form.Settings.Contacts, form.Settings.PolicyUrl, form.Settings.AcknowledgeDays, form.Settings.DecisionDays))
                    : Problems.NotFound();
            })
            .WithName("GetPublicVulnerabilityForm").WithTags("Vulnerability reports");

        app.MapPost("/api/v1/public/vulnerability-form/{formKey}", async Task<IResult> (string formKey, HttpContext http, PublicFormLimiter limiter,
                IntakeDesk desk, VulnerabilityReports reports, CancellationToken ct) =>
            {
                // Everything cheap comes first: the switch, the limit and the size, before the database is asked for anything.
                if (!options.PublicForm)
                {
                    return Problems.NotFound();
                }

                if (http.Request.ContentType?.Split(';')[0].Trim().ToLowerInvariant() != "application/json")
                {
                    return TypedResults.Problem(statusCode: 415, title: "Unsupported media type", detail: "Send the report as application/json.");
                }

                // Mistakes in a filled-in form count towards opening it, not towards sent reports.
                if (limiter.TryView(http.Connection.RemoteIpAddress) is { } pause)
                {
                    return TooMany(http, pause);
                }

                var body = await SbomEndpoints.ReadAsync(http.Request.Body, options.MaxFormBytes, ct);
                if (body is null)
                {
                    return TypedResults.Problem(statusCode: 413, title: "Payload too large", detail: $"A report can be at most {options.MaxFormBytes} bytes.");
                }

                FormRequest? input;
                try
                {
                    input = JsonSerializer.Deserialize<FormRequest>(body.Value.Span, JsonSerializerOptions.Web);
                }
                catch (JsonException)
                {
                    input = null;
                }

                if (input is null)
                {
                    return Problems.BadRequest("The report is not valid JSON of the expected shape.");
                }

                var errors = new Dictionary<string, string[]>();
                if (input.SubmissionId is not { } submission || submission == Guid.Empty)
                {
                    errors["submissionId"] = ["Required: a random UUID per report, the same one when sending it again."];
                }

                var report = VulnerabilityReportEndpoints.Read(input.Title, input.Description, input.AffectedProduct, input.AffectedVersion, input.ExploitationClaimed,
                    input.PublicationPlannedOn, input.ReporterName, input.ReporterContact, errors);
                if (await desk.EnterFormAsync(formKey, ct) is not { } form)
                {
                    return Problems.NotFound();
                }

                if (errors.Count > 0)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                if (limiter.TryReport(http.Connection.RemoteIpAddress) is { } wait)
                {
                    return TooMany(http, wait);
                }

                var result = await reports.SubmitAsync(report, input.SubmissionId!.Value, form.Settings, ct);
                return result.Outcome == IntakeOutcome.Full
                    ? TooMany(http, TimeSpan.FromHours(1))
                    : TypedResults.Accepted((string?)null, new FormReceiptDto(result.Value!.Reference, result.Value.ReceivedAt));
            })
            .WithName("SubmitPublicVulnerabilityReport").WithTags("Vulnerability reports").WithMetadata(new RequestSizeLimitAttribute(options.MaxFormBytes + 1L));

        return app;
    }

    private static ProblemHttpResult TooMany(HttpContext http, TimeSpan wait)
    {
        http.Response.Headers.RetryAfter = Math.Ceiling(Math.Max(1, wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        return TypedResults.Problem(statusCode: 429, title: "Too many requests", detail: "The form does not take more reports now. Use another contact of the organisation.");
    }
}
