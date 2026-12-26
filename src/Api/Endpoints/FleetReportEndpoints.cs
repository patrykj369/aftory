// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Domain.InstalledBase;
using Aftory.Infrastructure.Campaigns;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Reports;
using Microsoft.EntityFrameworkCore;

namespace Aftory.Api.Endpoints;

/// <summary>Periodic fleet reports: schedules, snapshots, history and export (FR-029, PSCP-049, docs/45).</summary>
internal static class FleetReportEndpoints
{
    /// <summary>
    /// Making and scheduling reports: operator, Security Manager or administrator. Taking a report out is open to every
    /// member, a viewer included (owner decision 2026-12-09, docs/47 §6); every export is audited (T-SEC-04).
    /// </summary>
    private static readonly Role[] Reporters = [Role.Administrator, Role.SecurityManager, Role.Operator];

    public sealed record ScheduleBody(string? Name, Guid? ProductId, Guid? CustomerId, string? Cadence, string? TimeOfDay, int? DayOfWeek, int? DayOfMonth,
        string? TimeZone, bool? Active);

    public sealed record NamedRef(Guid Id, string Name);

    public sealed record ScheduleDto(Guid Id, string Name, NamedRef? Product, NamedRef? Customer, string Cadence, string TimeOfDay, int? DayOfWeek,
        int? DayOfMonth, string TimeZone, bool Active, DateTimeOffset? NextRunAt, int Revision, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
        DateTimeOffset? LastReportAt);

    public sealed record ScheduleListDto(IReadOnlyList<ScheduleDto> Items);

    public sealed record CreateReportBody(Guid? ProductId, Guid? CustomerId);

    public sealed record ReportDto(Guid Id, string Trigger, Guid? ScheduleId, string? ScheduleName, DateTimeOffset? ScheduledFor, NamedRef? Product,
        NamedRef? Customer, int Installations, bool Truncated, int NodesInScope, int NodesFresh, int NotFresh, int UpdateOverdue, int UpdateDue,
        int UpdateUnknown, int SupportEol, int Divergent, int EvidencePolicyRevision, DateTimeOffset EvaluatedAt, string Sha256, DateTimeOffset CreatedAt);

    public sealed record ReportListDto(IReadOnlyList<ReportDto> Items);

    public static IEndpointRouteBuilder MapFleetReportEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/fleet-report-schedules", async (FleetReports reports, AftoryDbContext db, CancellationToken ct) =>
                TypedResults.Ok(new ScheduleListDto(await SchedulesAsync(await reports.SchedulesAsync(ct), db, ct))))
            .WithName("ListFleetReportSchedules").WithTags("Fleet").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/fleet-report-schedules", async (ScheduleBody body, MemberContext member, FleetReports reports, AftoryDbContext db,
                HttpResponse response, CancellationToken ct) =>
            {
                if (Parse(body) is not { } input)
                {
                    return Invalid(body);
                }

                return await Result(await reports.CreateScheduleAsync(input, member.UserId, ct), db, response, created: true, ct);
            })
            .WithName("CreateFleetReportSchedule").WithTags("Fleet").RequireTenant(Reporters).WithinProducts();

        app.MapPut("/api/v1/fleet-report-schedules/{scheduleId:guid}", async (Guid scheduleId, ScheduleBody body, HttpRequest request, HttpResponse response,
                FleetReports reports, AftoryDbContext db, CancellationToken ct) =>
            {
                if (IfMatch(request) is not { } expected)
                {
                    return TypedResults.Problem(statusCode: 428, title: "Precondition required",
                        detail: "Send If-Match with the revision of the schedule you are changing.");
                }

                if (Parse(body) is not { } input)
                {
                    return Invalid(body);
                }

                return await Result(await reports.UpdateScheduleAsync(scheduleId, expected, input, ct), db, response, created: false, ct);
            })
            .WithName("UpdateFleetReportSchedule").WithTags("Fleet").RequireTenant(Reporters).WithinProducts();

        app.MapGet("/api/v1/fleet-reports", async (Guid? scheduleId, int? limit, FleetReports reports, AftoryDbContext db, CancellationToken ct) =>
            {
                var take = limit ?? 100;
                if (take is < 1 or > 200)
                {
                    return Problems.BadRequest("limit must be between 1 and 200.");
                }

                return TypedResults.Ok(new ReportListDto(await ReportsAsync(await reports.ListAsync(scheduleId, take, ct), db, ct)));
            })
            .WithName("ListFleetReports").WithTags("Fleet").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/fleet-reports", async (CreateReportBody? body, MemberContext member, FleetReports reports, AftoryDbContext db,
                CancellationToken ct) =>
            {
                if (body?.ProductId is { } p && !await db.Products.AnyAsync(x => x.Id == p, ct))
                {
                    return Problems.Validation("productId", "No such product.");
                }

                if (body?.CustomerId is { } c && !await db.Customers.AnyAsync(x => x.Id == c, ct))
                {
                    return Problems.Validation("customerId", "No such customer.");
                }

                var report = await reports.CreateAsync(body?.ProductId, body?.CustomerId, null, null, member.UserId, ct);
                return TypedResults.Created($"/api/v1/fleet-reports/{report.Id}", (await ReportsAsync([report], db, ct))[0]);
            })
            .WithName("CreateFleetReport").WithTags("Fleet").RequireTenant(Reporters).WithinProducts();

        app.MapGet("/api/v1/fleet-reports/{reportId:guid}", async (Guid reportId, FleetReports reports, AftoryDbContext db, CancellationToken ct) =>
                await reports.FindAsync(reportId, ct) is { } report ? TypedResults.Ok((await ReportsAsync([report], db, ct))[0]) : Problems.NotFound())
            .WithName("GetFleetReport").WithTags("Fleet").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/fleet-reports/{reportId:guid}/export", async (Guid reportId, string? format, string? lang, HttpContext http, FleetReports reports,
                CancellationToken ct) =>
            {
                ReportFormat? parsed = format switch { "json" => ReportFormat.Json, "csv" => ReportFormat.Csv, "html" => ReportFormat.Html, _ => null };
                if (parsed is null)
                {
                    return Problems.Validation("format", "One of json, csv, html.");
                }

                if (ReportWords.Parse(lang) is not { } language)
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["lang"] = ["One of en, pl."] });
                }

                if (await reports.FindAsync(reportId, ct) is not { } report)
                {
                    return Problems.NotFound();
                }

                if (await reports.ExportAsync(report, parsed.Value, language, ct) is not { } file)
                {
                    return TypedResults.Problem(statusCode: 500, title: "Report integrity check failed",
                        detail: "The stored report no longer matches its SHA-256 and is not handed out. The attempt is audited.");
                }

                if (parsed == ReportFormat.Html)
                {
                    http.Response.Headers.ContentSecurityPolicy = ReportEndpoints.HtmlPolicy;
                }

                http.Response.Headers["X-Aftory-Report-Sha256"] = report.ContentSha256;
                return TypedResults.File(file.Content, file.ContentType, file.FileName);
            })
            .WithName("ExportFleetReport").WithTags("Fleet").RequireTenant(Roles.All).WithinProducts();

        return app;
    }

    private static FleetReportScheduleInput? Parse(ScheduleBody b)
    {
        ReportCadence? cadence = b.Cadence switch { "daily" => ReportCadence.Daily, "weekly" => ReportCadence.Weekly, "monthly" => ReportCadence.Monthly, _ => null };
        return cadence is null || !TimeOnly.TryParseExact(b.TimeOfDay, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? null
            : new FleetReportScheduleInput(b.Name ?? "", b.ProductId, b.CustomerId, cadence.Value, time, b.DayOfWeek, b.DayOfMonth, b.TimeZone ?? "",
                b.Active ?? true);
    }

    private static IResult Invalid(ScheduleBody b) =>
        b.Cadence is not ("daily" or "weekly" or "monthly")
            ? Problems.Validation("cadence", "One of daily, weekly, monthly.")
            : Problems.Validation("timeOfDay", "Local time as HH:mm.");

    private static async Task<IResult> Result(ScheduleOutcome outcome, AftoryDbContext db, HttpResponse response, bool created, CancellationToken ct)
    {
        switch (outcome)
        {
            case ScheduleOutcome.Saved saved:
                response.Headers.ETag = $"\"{saved.Schedule.Revision.ToString(CultureInfo.InvariantCulture)}\"";
                var dto = (await SchedulesAsync([saved.Schedule], db, ct))[0];
                return created ? TypedResults.Created($"/api/v1/fleet-report-schedules/{dto.Id}", dto) : TypedResults.Ok(dto);
            case ScheduleOutcome.Invalid invalid:
                return Problems.Validation(invalid.Field, invalid.Message);
            case ScheduleOutcome.Stale stale:
                return TypedResults.Problem(statusCode: 412, title: "Precondition failed",
                    detail: $"The schedule changed meanwhile; its revision is {stale.Revision.ToString(CultureInfo.InvariantCulture)}.");
            default:
                return Problems.NotFound();
        }
    }

    private static async Task<List<ScheduleDto>> SchedulesAsync(IReadOnlyList<FleetReportSchedule> schedules, AftoryDbContext db, CancellationToken ct)
    {
        var (products, customers) = await NamesAsync(schedules.Select(s => s.ProductId), schedules.Select(s => s.CustomerId), db, ct);
        var ids = schedules.Select(s => s.Id).ToList();
        var last = await db.FleetReports.AsNoTracking().Where(r => r.ScheduleId != null && ids.Contains(r.ScheduleId.Value))
            .GroupBy(r => r.ScheduleId!.Value).Select(g => new { g.Key, At = g.Max(r => r.CreatedAt) }).ToDictionaryAsync(x => x.Key, x => x.At, ct);
        return [.. schedules.Select(s => new ScheduleDto(s.Id, s.Name, Named(s.ProductId, products), Named(s.CustomerId, customers),
            SnakeEnumPublic.ToWire(s.Cadence), s.TimeOfDay.ToString("HH:mm", CultureInfo.InvariantCulture), s.DayOfWeek, s.DayOfMonth, s.TimeZone, s.Active,
            s.NextRunAt, s.Revision, s.CreatedAt, s.UpdatedAt, last.TryGetValue(s.Id, out var at) ? at : null))];
    }

    private static async Task<List<ReportDto>> ReportsAsync(IReadOnlyList<FleetReport> reports, AftoryDbContext db, CancellationToken ct)
    {
        var (products, customers) = await NamesAsync(reports.Select(r => r.ProductId), reports.Select(r => r.CustomerId), db, ct);
        var scheduleIds = reports.Select(r => r.ScheduleId).OfType<Guid>().Distinct().ToList();
        var schedules = await db.FleetReportSchedules.AsNoTracking().Where(s => scheduleIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        return [.. reports.Select(r => new ReportDto(r.Id, r.Trigger, r.ScheduleId, r.ScheduleId is { } sid ? schedules.GetValueOrDefault(sid) : null,
            r.ScheduledFor, Named(r.ProductId, products), Named(r.CustomerId, customers), r.Installations, r.Truncated, r.NodesInScope, r.NodesFresh,
            r.NotFresh, r.UpdateOverdue, r.UpdateDue, r.UpdateUnknown, r.SupportEol, r.Divergent, r.EvidencePolicyRevision, r.EvaluatedAt, r.ContentSha256,
            r.CreatedAt))];
    }

    private static async Task<(Dictionary<Guid, string> Products, Dictionary<Guid, string> Customers)> NamesAsync(IEnumerable<Guid?> productIds,
        IEnumerable<Guid?> customerIds, AftoryDbContext db, CancellationToken ct)
    {
        var p = productIds.OfType<Guid>().Distinct().ToList();
        var c = customerIds.OfType<Guid>().Distinct().ToList();
        return (await db.Products.AsNoTracking().Where(x => p.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct),
            await db.Customers.AsNoTracking().Where(x => c.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct));
    }

    private static NamedRef? Named(Guid? id, Dictionary<Guid, string> names) =>
        id is { } v && names.TryGetValue(v, out var name) ? new NamedRef(v, name) : null;

    private static int? IfMatch(HttpRequest request)
    {
        var value = request.Headers.IfMatch.ToString().Trim();
        if (value.StartsWith("W/", StringComparison.Ordinal))
        {
            value = value[2..];
        }

        return int.TryParse(value.Trim('"'), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;
    }
}
