// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Environments;
using Aftory.Domain.Evidence;
using Aftory.Domain.Identity;
using Aftory.Domain.Platform;
using Aftory.Infrastructure.Environments;
using Aftory.Infrastructure.Evidence;
using Aftory.Infrastructure.Persistence;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Microsoft.AspNetCore.Mvc;

namespace Aftory.Api.Endpoints;

/// <summary>What installations run on: the dictionary of components and the facts (FR-113, PSCP-182, docs/115 §4).</summary>
internal static class EnvironmentEndpoints
{
    public sealed record ComponentBody(string? Key, string? Name, string? Kind, string? Comparison);

    public sealed record DictionaryBody(List<ComponentBody?>? Components, int? SourceDays, int? DeclaredDays);

    public sealed record ComponentDto(Guid Id, string Key, string Name, string Kind, string Comparison);

    public sealed record DictionaryDto(int Revision, int SourceDays, int DeclaredDays, DateTimeOffset? UpdatedAt, IReadOnlyList<ComponentDto> Components);

    public sealed record FactsBody(List<FactInput?>? Items);

    public sealed record SourceFactsBody(int? SchemaVersion, List<SourceFactInput?>? Items);

    // "absent" and an empty value: the component is not there, which is not the same as nobody knowing.
    public sealed record FactDto(Guid Id, Guid ComponentId, string ComponentKey, string ComponentName, Guid? NodeId, string? NodeExternalId, string? Value, bool Absent, string Origin,
        string? SourceName, DateTimeOffset? ObservedAt, DateTimeOffset RecordedAt, string? RecordedByName);

    public sealed record ReadingDto(ComponentDto Component, Guid? NodeId, string? NodeExternalId, string Class, string Reason, FactDto Fact, DateTimeOffset ValidUntil,
        IReadOnlyList<FactDto> Others);

    public sealed record IncompleteDto(ComponentDto Component, IReadOnlyList<string> Servers);

    public sealed record InstallationEnvironmentDto(int SourceDays, int DeclaredDays, IReadOnlyList<ReadingDto> Items, IReadOnlyList<ComponentDto> Unknown, IReadOnlyList<IncompleteDto> Incomplete,
        IReadOnlyList<FactDto> History);

    private static readonly Role[] Writers = [Role.Administrator, Role.SecurityManager, Role.Operator];

    private static readonly Role[] Deciders = [Role.Administrator, Role.SecurityManager];

    public static IEndpointRouteBuilder MapEnvironmentEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/environment-components", async (EnvironmentComponents dictionary, HttpResponse response, CancellationToken ct) =>
            {
                var view = await dictionary.GetAsync(ct);
                Revisions.Tag(response, view.Settings.Revision);
                return TypedResults.Ok(ToDto(view));
            })
            .WithName("GetEnvironmentComponents").WithTags("Environment").RequireTenant(Roles.All).WithinProducts();

        app.MapPut("/api/v1/environment-components", async (DictionaryBody body, HttpRequest request, HttpResponse response, MemberContext member, EnvironmentComponents dictionary, CancellationToken ct) =>
                Revisions.IfMatch(request) is not { } revision ? Revisions.Required()
                    : Revisions.Answer(response, await dictionary.ReplaceAsync(revision, new(body.Components?.Select(c => new ComponentInput(c?.Key, c?.Name,
                        SnakeEnumPublic.Parse<ComponentKind>(c?.Kind), SnakeEnumPublic.Parse<VersionComparison>(c?.Comparison))).ToList(), body.SourceDays, body.DeclaredDays), member.UserId, ct), view =>
                        {
                            Revisions.Tag(response, view.Settings.Revision);
                            return TypedResults.Ok(ToDto(view));
                        }))
            .WithName("ReplaceEnvironmentComponents").WithTags("Environment").RequireTenant(Deciders);

        app.MapGet("/api/v1/installations/{installationId:guid}/environment", async (Guid installationId, InstallationEnvironments environments, CancellationToken ct) =>
                await environments.GetAsync(installationId, ct) is { } view ? TypedResults.Ok(ToDto(view)) : Problems.NotFound())
            .WithName("GetInstallationEnvironment").WithTags("Environment").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/installations/{installationId:guid}/environment", async (Guid installationId, FactsBody body, HttpResponse response, MemberContext member,
                InstallationEnvironments environments, CancellationToken ct) =>
                Revisions.Answer(response, await environments.AddAsync(installationId, body.Items?.Select(i => i ?? new(null, null, null, null, null)).ToList(), member.UserId, ct), view => TypedResults.Created($"/api/v1/installations/{installationId}/environment", ToDto(view))))
            .WithName("AddInstallationEnvironment").WithTags("Environment").RequireTenant(Writers).WithinProducts();

        app.MapPost("/api/v1/ingest/environment", async (SourceFactsBody body, HttpResponse response, SourceContext context, IngestRateLimiter limiter, IngestOptions options,
                InstallationEnvironments environments, AftoryDbContext db, AuditLog audit, CancellationToken ct) =>
            {
                var source = context.Source!;
                if (limiter.TryAcquire(source.Id) is { } wait)
                {
                    response.Headers.RetryAfter = Math.Ceiling(Math.Max(1, wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                    return TypedResults.Problem(statusCode: 429, title: "Too many requests", detail: $"This source may send {options.EventsPerMinute} events a minute.");
                }

                if (!SourceDirectory.Permits(source, EvidenceKinds.Environment))
                {
                    audit.Add("installation_environment.denied", source.TenantId, AuditOutcome.Denied, "source", source.Id.ToString(), new { status = source.Status.ToString() });
                    await db.SaveChangesAsync(ct);
                    return Problems.Forbidden(source.Status != SourceStatus.Active
                        ? "This source is not active; an administrator has to activate it."
                        : "This source may not send environment facts (allowed kind 'environment').");
                }

                if (body.SchemaVersion != 1)
                {
                    return Problems.Validation("schemaVersion", "Must be 1.");
                }

                return Revisions.Answer(response, await environments.IngestAsync(source, body.Items?.Select(i => i ?? new(null, null, null, null, null, null)).ToList(), ct), r => TypedResults.Ok(r));
            })
            .WithName("IngestEnvironment").WithTags("Environment").RequireSource().WithMetadata(new RequestSizeLimitAttribute(512 * 1024));

        return app;
    }

    internal static ComponentDto ToDto(EnvironmentComponent c) => new(c.Id, c.Key, c.Name, SnakeEnumPublic.ToWire(c.Kind), SnakeEnumPublic.ToWire(c.Comparison));

    private static DictionaryDto ToDto(EnvironmentDictionaryView v) => new(v.Settings.Revision, v.Settings.SourceDays, v.Settings.DeclaredDays,
        v.Settings.Revision == 0 ? null : v.Settings.UpdatedAt, [.. v.Components.Select(ToDto)]);

    private static InstallationEnvironmentDto ToDto(InstallationEnvironmentView v)
    {
        string? Node(Guid? id) => id is { } n ? v.Nodes.GetValueOrDefault(n) : null;
        FactDto Fact(EnvironmentFact f) => new(f.Id, f.ComponentId, v.Components[f.ComponentId].Key, v.Components[f.ComponentId].Name, f.NodeId, Node(f.NodeId), f.Value, f.Value is null,
            SnakeEnumPublic.ToWire(f.Origin), f.SourceId is { } s ? v.Sources.GetValueOrDefault(s) : null, f.ObservedAt, f.RecordedAt,
            f.RecordedBy is { } p ? v.People.GetValueOrDefault(p) : null);
        return new(v.Settings.SourceDays, v.Settings.DeclaredDays,
            [.. v.Rows.Select(r => new ReadingDto(ToDto(r.Component), r.NodeId, Node(r.NodeId), SnakeEnumPublic.ToWire(r.Reading.Class), SnakeEnumPublic.ToWire(r.Reading.Reason),
                Fact(r.Reading.Fact!), r.Reading.ValidUntil!.Value, [.. r.Reading.Others.Select(Fact)]))],
            [.. v.Unknown.Select(ToDto)], [.. v.Incomplete.Select(x => new IncompleteDto(ToDto(x.Component), x.Servers))], [.. v.History.Select(Fact)]);
    }
}
