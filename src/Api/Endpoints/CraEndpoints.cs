// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Cra;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Cra;
using Aftory.Infrastructure.Persistence.Configurations;

namespace Aftory.Api.Endpoints;

/// <summary>
/// CRA reporting clock for actively exploited vulnerabilities (PSCP-085) and severe incidents (PSCP-101, docs/54). A trail
/// of when the manufacturer became aware and what it did when; Aftory sends nothing to ENISA or a CSIRT and declares no compliance.
/// </summary>
internal static class CraEndpoints
{
    /// <summary>Stating awareness and recording reports is the manufacturer's regulatory decision: Security Manager or administrator.</summary>
    private static readonly Role[] Writers = [Role.Administrator, Role.SecurityManager];

    public sealed record OpenCaseRequest(string? Kind, string? VulnerabilityId, string? Title, string? Criterion, bool? MaliciousSuspected, Guid? ProductId,
        string? AwareAt, string? AwarenessSource, string? AwarenessNote);

    public sealed record StepRequest(string? Type, string? OccurredAt, string? Reference, string[]? MemberStates, Guid? ReleaseId, string? Closure,
        string? Note);

    public sealed record StageDto(DateTimeOffset? DueAt, DateTimeOffset? DoneAt, string State);

    public sealed record ClockDto(DateTimeOffset AwareAt, StageDto EarlyWarning, StageDto Notification, StageDto FinalReport, DateTimeOffset? CorrectiveAt,
        DateTimeOffset? UsersInformedAt, string Status, string? Closure, DateTimeOffset? ClosedAt, DateTimeOffset? NextDueAt);

    public sealed record StepDto(Guid Id, string Type, DateTimeOffset OccurredAt, string? Reference, string[] MemberStates, Guid? ReleaseId, string? Closure,
        string? Note, DateTimeOffset RecordedAt, Guid? RecordedBy);

    public sealed record CaseDto(Guid Id, string Kind, string? VulnerabilityId, string? Title, string? Criterion, bool? MaliciousSuspected, Guid? ProductId, string? ProductName, string AwarenessSource, string? AwarenessNote,
        DateTimeOffset OpenedAt, Guid? OpenedBy, ExploitDataEndpoints.ExploitationDto? Exploitation, ClockDto Clock, IReadOnlyList<StepDto>? Steps);

    public sealed record CaseListDto(IReadOnlyList<CaseDto> Items);

    public sealed record CandidateDto(string VulnerabilityId, ExploitDataEndpoints.ExploitationDto Exploitation);

    public sealed record CandidateListDto(IReadOnlyList<CandidateDto> Items, ExploitDataEndpoints.ExploitImportDto? Kev, bool Truncated);

    public static IEndpointRouteBuilder MapCraEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/cra-cases", async Task<IResult> (string? status, CraCases cases, CancellationToken ct) =>
            {
                if (status is not (null or "" or "all" or "open" or "closed"))
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["status"] = ["One of open, closed, all."] });
                }

                bool? open = status switch { "open" => true, "closed" => false, _ => null };

                return TypedResults.Ok(new CaseListDto([.. (await cases.ListAsync(open, ct)).Select(v => ToDto(v, withSteps: false))]));
            })
            .WithName("ListCraCases").WithTags("CRA").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/cra-cases", async Task<IResult> (OpenCaseRequest input, MemberContext member, CraCases cases, CancellationToken ct) =>
            {
                var errors = new Dictionary<string, string[]>();
                // Clients written before incidents came send no kind.
                var kind = string.IsNullOrEmpty(input.Kind) ? CraCaseKind.Vulnerability : CampaignEndpoints.Enum<CraCaseKind>(input.Kind, "kind", errors);
                IncidentCriterion? criterion = null;
                if (kind == CraCaseKind.SevereIncident)
                {
                    if (string.IsNullOrWhiteSpace(input.Title) || input.Title.Trim().Length > 200)
                    {
                        errors["title"] = ["A short name for the incident, 1–200 characters."];
                    }

                    criterion = CampaignEndpoints.Enum<IncidentCriterion>(input.Criterion, "criterion", errors);
                    if (!string.IsNullOrEmpty(input.VulnerabilityId))
                    {
                        errors["vulnerabilityId"] = ["Not for an incident; open a separate case for an exploited vulnerability."];
                    }
                }
                else if (kind == CraCaseKind.Vulnerability)
                {
                    if (string.IsNullOrWhiteSpace(input.VulnerabilityId))
                    {
                        errors["vulnerabilityId"] = ["Required."];
                    }

                    if (!string.IsNullOrEmpty(input.Title) || !string.IsNullOrEmpty(input.Criterion) || input.MaliciousSuspected is not null)
                    {
                        errors["kind"] = ["title, criterion and maliciousSuspected are only for a severe_incident."];
                    }
                }

                var aware = CampaignEndpoints.Time(input.AwareAt, "awareAt", errors);
                if (aware is null)
                {
                    errors.TryAdd("awareAt", ["Required: when the manufacturer became aware."]);
                }

                var source = CampaignEndpoints.Enum<AwarenessSource>(input.AwarenessSource, "awarenessSource", errors);
                if (input.AwarenessNote is { Length: > 2000 })
                {
                    errors["awarenessNote"] = ["At most 2000 characters."];
                }

                if (errors.Count > 0)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                var result = kind == CraCaseKind.SevereIncident
                    ? await cases.OpenIncidentAsync(new OpenIncidentInput(input.Title!, criterion!.Value, input.MaliciousSuspected, input.ProductId, aware!.Value,
                        source!.Value, input.AwarenessNote), member.UserId, ct)
                    : await cases.OpenAsync(new OpenCaseInput(input.VulnerabilityId!.Trim(), input.ProductId, aware!.Value, source!.Value,
                        input.AwarenessNote), member.UserId, ct);
                return Result(result, v => TypedResults.Created($"/api/v1/cra-cases/{v.Case.Id}", ToDto(v, withSteps: true)));
            })
            .WithName("OpenCraCase").WithTags("CRA").RequireTenant(Writers).WithinProducts();

        app.MapGet("/api/v1/cra-cases/{caseId:guid}", async (Guid caseId, CraCases cases, CancellationToken ct) =>
                await cases.FindAsync(caseId, ct) is { } view ? TypedResults.Ok(ToDto(view, withSteps: true)) : Problems.NotFound())
            .WithName("GetCraCase").WithTags("CRA").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/cra-cases/{caseId:guid}/steps", async Task<IResult> (Guid caseId, StepRequest input, MemberContext member, CraCases cases,
                CancellationToken ct) =>
            {
                var errors = new Dictionary<string, string[]>();
                var type = CampaignEndpoints.Enum<CraStepType>(input.Type, "type", errors);
                var occurred = CampaignEndpoints.Time(input.OccurredAt, "occurredAt", errors);
                if (occurred is null)
                {
                    errors.TryAdd("occurredAt", ["Required: when it happened."]);
                }

                CraClosure? closure = null;
                if (!string.IsNullOrEmpty(input.Closure))
                {
                    closure = CampaignEndpoints.Enum<CraClosure>(input.Closure, "closure", errors);
                }

                if (input.Reference is { Length: > 200 })
                {
                    errors["reference"] = ["At most 200 characters."];
                }

                if (input.Note is { Length: > 2000 })
                {
                    errors["note"] = ["At most 2000 characters."];
                }

                if (input.MemberStates is { Length: > 27 })
                {
                    errors["memberStates"] = ["At most the 27 Member States."];
                }

                if (errors.Count > 0)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                var result = await cases.RecordAsync(caseId, new StepInput(type!.Value, occurred!.Value, input.Reference, input.MemberStates ?? [],
                    input.ReleaseId, closure, input.Note), member.UserId, ct);
                return Result(result, v => TypedResults.Created($"/api/v1/cra-cases/{caseId}", ToDto(v, withSteps: true)));
            })
            .WithName("RecordCraStep").WithTags("CRA").RequireTenant(Writers).WithinProducts();

        app.MapGet("/api/v1/cra-candidates", async (CraCases cases, CancellationToken ct) =>
            {
                var c = await cases.CandidatesAsync(ct);
                return TypedResults.Ok(new CandidateListDto([.. c.Items.Select(i => new CandidateDto(i.VulnerabilityId, ExploitDataEndpoints.ToDto(i.Signal)!))],
                    ExploitDataEndpoints.ToDto(c.Kev), c.Truncated));
            })
            .WithName("ListCraCandidates").WithTags("CRA").RequireTenant(Roles.All).WithinProducts();

        return app;
    }

    private static IResult Result(CraResult<CraCaseView> result, Func<CraCaseView, IResult> ok) => result.Outcome switch
    {
        CraOutcome.Ok => ok(result.Value!),
        CraOutcome.NotFound => Problems.NotFound(),
        CraOutcome.Conflict => Problems.Conflict(result.Detail!),
        _ => Problems.Validation(result.Field!, result.Detail!),
    };

    private static StageDto Stage(StageClock s) => new(s.DueAt, s.DoneAt, SnakeEnumPublic.ToWire(s.State));

    private static CaseDto ToDto(CraCaseView v, bool withSteps)
    {
        var c = v.Clock;
        return new(v.Case.Id, SnakeEnumPublic.ToWire(v.Case.Kind), v.VulnerabilityId, v.Case.Title,
            v.Case.Criterion is { } criterion ? SnakeEnumPublic.ToWire(criterion) : null, v.Case.MaliciousSuspected, v.Case.ProductId, v.ProductName, SnakeEnumPublic.ToWire(v.Case.AwarenessSource), v.Case.AwarenessNote,
            v.Case.OpenedAt, v.Case.OpenedBy, ExploitDataEndpoints.ToDto(v.Exploit),
            new ClockDto(c.AwareAt, Stage(c.EarlyWarning), Stage(c.Notification), Stage(c.FinalReport), c.CorrectiveAt, c.UsersInformedAt,
                c.IsOpen ? "open" : "closed", c.Closure is { } x ? SnakeEnumPublic.ToWire(x) : null, c.ClosedAt, c.NextDueAt),
            withSteps
                ? [.. v.Steps.Select(s => new StepDto(s.Id, SnakeEnumPublic.ToWire(s.Type), s.OccurredAt, s.Reference, s.MemberStates, s.ReleaseId,
                    s.Closure is { } k ? SnakeEnumPublic.ToWire(k) : null, s.Note, s.RecordedAt, s.RecordedBy))]
                : null);
    }
}
