// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Domain.InstalledBase;
using Aftory.Domain.Products;
using Aftory.Domain.Time;
using Aftory.Infrastructure.InstalledBase;
using Aftory.Infrastructure.Persistence.Configurations;
using static Aftory.Api.Endpoints.ProductEndpoints;

namespace Aftory.Api.Endpoints;

/// <summary>Installed base: customers, installations, nodes and topology (FR-020–022/024, PSCP-012).</summary>
internal static class InstalledBaseEndpoints
{
    // For optional text fields in PATCH bodies: absent or null leaves the value, "" clears it.
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record CustomerInput(string? ExternalId, string? Name, string? CrmRef);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record CustomerUpdate(string? Name, string? CrmRef);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ReasonInput(string? Reason);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record DecommissionInput(string? Reason, string? Evidence);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record InstallationInput(string? ExternalId, Guid? CustomerId, Guid? ProductId, string? Environment, string? ProcessOwnerRef, string? Channel = null);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record InstallationUpdate(string? Environment, string? ProcessOwnerRef, string? Channel = null);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record NodeInput(string? ExternalId, string? NodeType, string? Role);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record NodeUpdate(string? NodeType, string? Role);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record DeclaredVersionInput(Guid? ReleaseId, string? Version, DateOnly? InstalledOn);

    public sealed record DeclaredVersionDto(Guid NodeId, DeclaredRelease? Release, string? Version, DateOnly? InstalledOn, DateTimeOffset DeclaredAt,
        Guid? DeclaredBy, string Comparison, IReadOnlyList<string> AffectedBy);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record TopologyRequest(string[]? NodeExternalIds, string? ConfirmedAt, string? ValidUntil, string? Source, string? Note);

    public sealed record CustomerDto(Guid Id, string ExternalId, string Name, string? CrmRef, string Status, DateTimeOffset CreatedAt,
        DateTimeOffset? ArchivedAt, int InstallationsInScope, int InstallationsTotal);

    public sealed record CustomerPage(IReadOnlyList<CustomerDto> Items, PageInfo Page);

    public sealed record TopologyDto(string State, bool BlocksFixConfirmation, int? Revision, DateTimeOffset? ConfirmedAt, DateTimeOffset? ValidUntil,
        string? Source, IReadOnlyList<string> MissingNodeExternalIds);

    public sealed record InstallationDto(Guid Id, string ExternalId, Guid CustomerId, string CustomerExternalId, string CustomerName, Guid ProductId,
        string ProductExternalId, string ProductName, string Environment, string? ProcessOwnerRef, string? Channel, string Status, bool InScope,
        DateTimeOffset CreatedAt, DateTimeOffset StatusChangedAt, int NodesInScope, TopologyDto Topology);

    public sealed record InstallationPage(IReadOnlyList<InstallationDto> Items, PageInfo Page);

    public sealed record NodeDto(Guid Id, string ExternalId, Guid InstallationId, string NodeType, string? Role, string Status, bool InScope,
        DateTimeOffset CreatedAt, DateTimeOffset StatusChangedAt);

    public sealed record NodePage(IReadOnlyList<NodeDto> Items, PageInfo Page);

    public sealed record TopologyObservationDto(Guid Id, int Revision, string Source, DateTimeOffset ConfirmedAt, DateTimeOffset? ValidUntil,
        string? Note, DateTimeOffset RecordedAt, IReadOnlyList<string> NodeExternalIds);

    public sealed record HistoryEventDto(Guid Id, string SubjectType, Guid SubjectId, string? SubjectExternalId, string Kind, string? Reason,
        string? Evidence, JsonElement? Changes, DateTimeOffset OccurredAt, Guid? ActorId);

    public sealed record HistoryPage(IReadOnlyList<HistoryEventDto> Items, PageInfo Page);

    private static readonly Role[] Writers = [Role.Administrator, Role.SecurityManager, Role.Operator];

    private const string ExternalIdRule = "1–128 characters: letters, digits and . _ : / -, starting with a letter or digit.";

    public static IEndpointRouteBuilder MapInstalledBaseEndpoints(this IEndpointRouteBuilder app)
    {
        MapCustomers(app);
        MapInstallations(app);
        MapNodes(app);
        return app;
    }

    private static void MapCustomers(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/customers", async (bool? includeArchived, string? q, string? cursor, int? limit, InstalledBaseRegistry registry, CancellationToken ct) =>
            {
                if (q is { Length: > 100 })
                {
                    return Problems.Validation("q", "At most 100 characters.");
                }

                if (Limit(limit) is not { } take)
                {
                    return Problems.Validation("limit", "Between 1 and 200.");
                }

                if (!TryAfter(cursor, out var after))
                {
                    return Problems.Validation("cursor", "Invalid cursor.");
                }

                var page = await registry.ListCustomersAsync(includeArchived ?? false, q, after, take, ct);
                var last = page.Items.Count > 0 ? page.Items[^1].Customer : null;
                var next = page.HasMore && last is not null ? Cursor.Encode(last.Name, last.Id.ToString()) : null;
                return TypedResults.Ok(new CustomerPage(page.Items.Select(ToDto).ToList(), new PageInfo(page.Total, next)));
            })
            .WithName("ListCustomers").WithTags("Installed base").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/customers", async (CustomerInput input, MemberContext member, InstalledBaseRegistry registry, CancellationToken ct) =>
            {
                var externalId = input.ExternalId ?? "";
                var name = input.Name?.Trim() ?? "";
                var errors = new Dictionary<string, string[]>();
                if (!ReleaseManifest.IsExternalId(externalId))
                {
                    errors["externalId"] = [ExternalIdRule];
                }

                if (name.Length is < 1 or > 200)
                {
                    errors["name"] = ["1–200 characters."];
                }

                var crmRef = Optional(input.CrmRef, 128, "crmRef", errors);
                if (errors.Count > 0)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                var result = await registry.CreateCustomerAsync(externalId, name, crmRef, member.UserId, ct);
                return result.Outcome == BaseOutcome.Created
                    ? TypedResults.Created($"/api/v1/customers/{result.Value!.Id}", ToDto(new CustomerView(result.Value, 0, 0)))
                    : Problems.Conflict($"A customer with the identifier '{externalId}' already exists.");
            })
            .WithName("CreateCustomer").WithTags("Installed base").RequireTenant(Writers);

        app.MapGet("/api/v1/customers/{customerId:guid}", async (Guid customerId, InstalledBaseRegistry registry, CancellationToken ct) =>
                await registry.FindCustomerAsync(customerId, ct) is { } view ? TypedResults.Ok(ToDto(view)) : Problems.NotFound())
            .WithName("GetCustomer").WithTags("Installed base").RequireTenant(Roles.All).WithinProducts();

        app.MapPatch("/api/v1/customers/{customerId:guid}", async (Guid customerId, CustomerUpdate input, MemberContext member, InstalledBaseRegistry registry, CancellationToken ct) =>
            {
                var errors = new Dictionary<string, string[]>();
                var name = input.Name?.Trim();
                if (name is { Length: < 1 or > 200 })
                {
                    errors["name"] = ["1–200 characters."];
                }

                var crmRef = Optional(input.CrmRef, 128, "crmRef", errors);
                if (errors.Count > 0)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                var result = await registry.UpdateCustomerAsync(customerId, name, crmRef, input.CrmRef is not null, member.UserId, ct);
                return await CustomerAnswer(result, customerId, registry, ct);
            })
            .WithName("UpdateCustomer").WithTags("Installed base").RequireTenant(Writers);

        app.MapPost("/api/v1/customers/{customerId:guid}/archive", async (Guid customerId, ReasonInput input, MemberContext member, InstalledBaseRegistry registry, CancellationToken ct) =>
                Reason(input.Reason) is not { } reason
                    ? ReasonRequired()
                    : await CustomerAnswer(await registry.SetCustomerArchivedAsync(customerId, true, reason, member.UserId, ct), customerId, registry, ct))
            .WithName("ArchiveCustomer").WithTags("Installed base").RequireTenant(Writers);

        app.MapPost("/api/v1/customers/{customerId:guid}/reactivate", async (Guid customerId, ReasonInput input, MemberContext member, InstalledBaseRegistry registry, CancellationToken ct) =>
                Reason(input.Reason) is not { } reason
                    ? ReasonRequired()
                    : await CustomerAnswer(await registry.SetCustomerArchivedAsync(customerId, false, reason, member.UserId, ct), customerId, registry, ct))
            .WithName("ReactivateCustomer").WithTags("Installed base").RequireTenant(Writers);

        app.MapGet("/api/v1/customers/{customerId:guid}/history", async (Guid customerId, string? cursor, int? limit, InstalledBaseRegistry registry, CancellationToken ct) =>
                await History("customer", customerId, cursor, limit, registry, ct))
            .WithName("CustomerHistory").WithTags("Installed base").RequireTenant(Roles.All).WithinProducts();
    }

    private static void MapInstallations(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/installations", async (Guid? customerId, Guid? productId, bool? includeDecommissioned, string? status, string? cursor,
                int? limit, InstalledBaseRegistry registry, CancellationToken ct) =>
            {
                UnitStatus? only = null;
                if (status is not null)
                {
                    if (!System.Enum.GetValues<UnitStatus>().Any(s => SnakeEnumPublic.ToWire(s) == status))
                    {
                        return Problems.Validation("status", "One of active, withdrawal_pending, decommissioned.");
                    }

                    only = System.Enum.GetValues<UnitStatus>().Single(s => SnakeEnumPublic.ToWire(s) == status);
                }

                if (Limit(limit) is not { } take)
                {
                    return Problems.Validation("limit", "Between 1 and 200.");
                }

                if (!TryAfter(cursor, out var after))
                {
                    return Problems.Validation("cursor", "Invalid cursor.");
                }

                var page = await registry.ListInstallationsAsync(new InstallationFilter(customerId, productId, includeDecommissioned ?? false, only), after, take, ct);
                var last = page.Items.Count > 0 ? page.Items[^1].Installation : null;
                var next = page.HasMore && last is not null ? Cursor.Encode(last.ExternalId, last.Id.ToString()) : null;
                return TypedResults.Ok(new InstallationPage(page.Items.Select(ToDto).ToList(), new PageInfo(page.Total, next)));
            })
            .WithName("ListInstallations").WithTags("Installed base").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/installations", async (InstallationInput input, MemberContext member, InstalledBaseRegistry registry, CancellationToken ct) =>
            {
                var externalId = input.ExternalId ?? "";
                var errors = new Dictionary<string, string[]>();
                if (!ReleaseManifest.IsExternalId(externalId))
                {
                    errors["externalId"] = [ExternalIdRule];
                }

                if (input.CustomerId is null)
                {
                    errors["customerId"] = ["Required."];
                }

                if (input.ProductId is null)
                {
                    errors["productId"] = ["Required."];
                }

                var environment = Enum<InstallationEnvironment>(input.Environment, "environment", required: true, errors);
                var owner = Optional(input.ProcessOwnerRef, 128, "processOwnerRef", errors);
                var channel = Channel(input.Channel, errors);
                if (errors.Count > 0)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                var result = await registry.CreateInstallationAsync(externalId, input.CustomerId!.Value, input.ProductId!.Value, environment!.Value, owner, member.UserId, ct,
                    channel);
                return result.Outcome switch
                {
                    BaseOutcome.Created => TypedResults.Created($"/api/v1/installations/{result.Value!.Id}",
                        ToDto((await registry.FindInstallationAsync(result.Value.Id, ct))!)),
                    BaseOutcome.Invalid => TypedResults.ValidationProblem(result.Errors!),
                    BaseOutcome.DuplicateExternalId => Problems.Conflict($"An installation with the identifier '{externalId}' already exists."),
                    _ => Refusal(result.Outcome),
                };
            })
            .WithName("CreateInstallation").WithTags("Installed base").RequireTenant(Writers).WithinProducts();

        app.MapGet("/api/v1/installations/{installationId:guid}", async (Guid installationId, InstalledBaseRegistry registry, CancellationToken ct) =>
                await registry.FindInstallationAsync(installationId, ct) is { } view ? TypedResults.Ok(ToDto(view)) : Problems.NotFound())
            .WithName("GetInstallation").WithTags("Installed base").RequireTenant(Roles.All).WithinProducts();

        app.MapPatch("/api/v1/installations/{installationId:guid}", async (Guid installationId, InstallationUpdate input, MemberContext member,
                InstalledBaseRegistry registry, CancellationToken ct) =>
            {
                var errors = new Dictionary<string, string[]>();
                var environment = Enum<InstallationEnvironment>(input.Environment, "environment", required: false, errors);
                var owner = Optional(input.ProcessOwnerRef, 128, "processOwnerRef", errors);
                var channel = Channel(input.Channel, errors);
                if (errors.Count > 0)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                var result = await registry.UpdateInstallationAsync(installationId, environment, owner, input.ProcessOwnerRef is not null, member.UserId, ct,
                    channel, input.Channel is not null);
                return await InstallationAnswer(result.Outcome, installationId, registry, ct);
            })
            .WithName("UpdateInstallation").WithTags("Installed base").RequireTenant(Writers).WithinProducts();

        app.MapPost("/api/v1/installations/{installationId:guid}/decommission", async (Guid installationId, DecommissionInput input, MemberContext member,
                InstalledBaseRegistry registry, CancellationToken ct) =>
            {
                if (Decommission(input) is not { } valid)
                {
                    return DecommissionErrors(input);
                }

                var result = await registry.DecommissionInstallationAsync(installationId, valid.Reason, valid.Evidence, member.UserId, ct);
                return await InstallationAnswer(result.Outcome, installationId, registry, ct);
            })
            .WithName("DecommissionInstallation").WithTags("Installed base").RequireTenant(Writers).WithinProducts();

        app.MapPost("/api/v1/installations/{installationId:guid}/reinstate", async (Guid installationId, ReasonInput input, MemberContext member,
                InstalledBaseRegistry registry, CancellationToken ct) =>
                Reason(input.Reason) is not { } reason
                    ? ReasonRequired()
                    : await InstallationAnswer((await registry.ReinstateInstallationAsync(installationId, reason, member.UserId, ct)).Outcome, installationId, registry, ct))
            .WithName("ReinstateInstallation").WithTags("Installed base").RequireTenant(Writers).WithinProducts();

        app.MapGet("/api/v1/installations/{installationId:guid}/history", async (Guid installationId, string? cursor, int? limit, InstalledBaseRegistry registry, CancellationToken ct) =>
                await History("installation", installationId, cursor, limit, registry, ct))
            .WithName("InstallationHistory").WithTags("Installed base").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/installations/{installationId:guid}/topology-observations", async (Guid installationId, InstalledBaseRegistry registry, CancellationToken ct) =>
                await registry.ListTopologyAsync(installationId, ct) is { } list ? TypedResults.Ok(list.Select(ToDto).ToList()) : Problems.NotFound())
            .WithName("ListTopologyObservations").WithTags("Installed base").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/installations/{installationId:guid}/topology-observations", async (Guid installationId, TopologyRequest input, MemberContext member,
                InstalledBaseRegistry registry, CancellationToken ct) =>
            {
                var errors = new Dictionary<string, string[]>();
                var ids = input.NodeExternalIds ?? [];
                if (ids.Length is < 1 or > InstalledBaseRegistry.MaxTopologyNodes)
                {
                    errors["nodeExternalIds"] = [$"Between 1 and {InstalledBaseRegistry.MaxTopologyNodes} node identifiers."];
                }
                else if (ids.Any(id => id is null || !ReleaseManifest.IsExternalId(id)))
                {
                    errors["nodeExternalIds"] = [ExternalIdRule];
                }
                else if (ids.Distinct(StringComparer.Ordinal).Count() != ids.Length)
                {
                    errors["nodeExternalIds"] = ["Each node may be listed once."];
                }

                var confirmedAt = input.ConfirmedAt is null ? null : ReleaseManifest.ParseTimestamp(input.ConfirmedAt);
                if (confirmedAt is null)
                {
                    errors["confirmedAt"] = ["Required: an ISO 8601 timestamp with an offset."];
                }

                DateTimeOffset? validUntil = null;
                if (input.ValidUntil is not null)
                {
                    validUntil = ReleaseManifest.ParseTimestamp(input.ValidUntil);
                    if (validUntil is null)
                    {
                        errors["validUntil"] = ["An ISO 8601 timestamp with an offset."];
                    }
                    else if (confirmedAt is not null && validUntil <= confirmedAt)
                    {
                        errors["validUntil"] = ["Must be after confirmedAt."];
                    }
                }

                var source = SourceFromWire(input.Source);
                if (source is null)
                {
                    errors["source"] = ["One of: customer-confirmation, operator-inventory, integration."];
                }

                var note = Optional(input.Note, 500, "note", errors);
                if (errors.Count > 0)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                var result = await registry.RecordTopologyAsync(installationId,
                    new TopologyInput(ids, source!.Value, confirmedAt!.Value.ToUniversalTime(), validUntil?.ToUniversalTime(), note), member.UserId, ct);
                return result.Outcome switch
                {
                    BaseOutcome.Created => TypedResults.Created($"/api/v1/installations/{installationId}/topology-observations", ToDto(result.Value!)),
                    BaseOutcome.Unchanged => TypedResults.Ok(ToDto(result.Value!)),
                    BaseOutcome.Invalid => TypedResults.ValidationProblem(result.Errors!),
                    _ => Refusal(result.Outcome),
                };
            })
            .WithName("RecordTopologyObservation").WithTags("Installed base").RequireTenant(Writers).WithinProducts();
    }

    private static void MapNodes(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/installations/{installationId:guid}/nodes", async (Guid installationId, string? cursor, int? limit, InstalledBaseRegistry registry, CancellationToken ct) =>
            {
                if (Limit(limit) is not { } take)
                {
                    return Problems.Validation("limit", "Between 1 and 200.");
                }

                if (!TryAfter(cursor, out var after))
                {
                    return Problems.Validation("cursor", "Invalid cursor.");
                }

                var page = await registry.ListNodesAsync(installationId, after, take, ct);
                if (page is null)
                {
                    return Problems.NotFound();
                }

                var last = page.Items.Count > 0 ? page.Items[^1] : null;
                var next = page.HasMore && last is not null ? Cursor.Encode(last.ExternalId, last.Id.ToString()) : null;
                return TypedResults.Ok(new NodePage(page.Items.Select(ToDto).ToList(), new PageInfo(page.Total, next)));
            })
            .WithName("ListInstallationNodes").WithTags("Installed base").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/installations/{installationId:guid}/nodes", async (Guid installationId, NodeInput input, MemberContext member,
                InstalledBaseRegistry registry, CancellationToken ct) =>
            {
                var externalId = input.ExternalId ?? "";
                var errors = new Dictionary<string, string[]>();
                if (!ReleaseManifest.IsExternalId(externalId))
                {
                    errors["externalId"] = [ExternalIdRule];
                }

                var type = Enum<NodeType>(input.NodeType, "nodeType", required: true, errors);
                var role = Optional(input.Role, 64, "role", errors);
                if (errors.Count > 0)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                var result = await registry.CreateNodeAsync(installationId, externalId, type!.Value, role, member.UserId, ct);
                return result.Outcome switch
                {
                    BaseOutcome.Created => TypedResults.Created($"/api/v1/nodes/{result.Value!.Id}", ToDto(result.Value)),
                    BaseOutcome.DuplicateExternalId => Problems.Conflict($"The installation already has a node '{externalId}'."),
                    _ => Refusal(result.Outcome),
                };
            })
            .WithName("CreateNode").WithTags("Installed base").RequireTenant(Writers).WithinProducts();

        app.MapGet("/api/v1/nodes/{nodeId:guid}", async (Guid nodeId, InstalledBaseRegistry registry, CancellationToken ct) =>
                await registry.FindNodeAsync(nodeId, ct) is { } node ? TypedResults.Ok(ToDto(node)) : Problems.NotFound())
            .WithName("GetNode").WithTags("Installed base").RequireTenant(Roles.All).WithinProducts();

        app.MapPatch("/api/v1/nodes/{nodeId:guid}", async (Guid nodeId, NodeUpdate input, MemberContext member, InstalledBaseRegistry registry, CancellationToken ct) =>
            {
                var errors = new Dictionary<string, string[]>();
                var type = Enum<NodeType>(input.NodeType, "nodeType", required: false, errors);
                var role = Optional(input.Role, 64, "role", errors);
                if (errors.Count > 0)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                return NodeAnswer(await registry.UpdateNodeAsync(nodeId, type, role, input.Role is not null, member.UserId, ct));
            })
            .WithName("UpdateNode").WithTags("Installed base").RequireTenant(Writers).WithinProducts();

        app.MapPut("/api/v1/nodes/{nodeId:guid}/declared-version", async (Guid nodeId, DeclaredVersionInput input, MemberContext member,
                InstalledBaseRegistry registry, DeclaredVersions declared, IClock clock, CancellationToken ct) =>
            {
                var errors = new Dictionary<string, string[]>();
                var version = Optional(input.Version, 100, "version", errors);
                if (input.ReleaseId is not null && version is not null)
                {
                    errors["version"] = ["Give a release or a version in words, not both."];
                }

                if (input.InstalledOn is { } day)
                {
                    if (input.ReleaseId is null && version is null)
                    {
                        errors["installedOn"] = ["Needs a version."];
                    }
                    // One day of slack: the person's day may already have begun while it is still yesterday in UTC.
                    else if (day > DateOnly.FromDateTime(clock.UtcNow.UtcDateTime).AddDays(1))
                    {
                        errors["installedOn"] = ["Not in the future."];
                    }
                }

                if (errors.Count > 0)
                {
                    return TypedResults.ValidationProblem(errors);
                }

                var declaration = input.ReleaseId is null && version is null ? null : new VersionDeclaration(input.ReleaseId, version, input.InstalledOn);
                var result = await registry.DeclareVersionAsync(nodeId, declaration, member.UserId, ct);
                return result.Outcome switch
                {
                    BaseOutcome.Invalid => TypedResults.ValidationProblem(result.Errors!),
                    BaseOutcome.Updated or BaseOutcome.Unchanged =>
                        TypedResults.Ok(new { declaration = await declared.FindAsync(nodeId, ct) is { } view ? ToDto(view) : null }),
                    _ => Refusal(result.Outcome),
                };
            })
            .WithName("DeclareNodeVersion").WithTags("Installed base").RequireTenant(Writers).WithinProducts();

        app.MapGet("/api/v1/installations/{installationId:guid}/declared-versions", async (Guid installationId, DeclaredVersions declared, CancellationToken ct) =>
                await declared.ListAsync(installationId, ct) is { } items ? TypedResults.Ok(new { items = items.Select(ToDto).ToList() }) : Problems.NotFound())
            .WithName("ListDeclaredVersions").WithTags("Installed base").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/nodes/{nodeId:guid}/decommission", async (Guid nodeId, DecommissionInput input, MemberContext member, InstalledBaseRegistry registry, CancellationToken ct) =>
                Decommission(input) is not { } valid
                    ? DecommissionErrors(input)
                    : NodeAnswer(await registry.DecommissionNodeAsync(nodeId, valid.Reason, valid.Evidence, member.UserId, ct)))
            .WithName("DecommissionNode").WithTags("Installed base").RequireTenant(Writers).WithinProducts();

        app.MapPost("/api/v1/nodes/{nodeId:guid}/reinstate", async (Guid nodeId, ReasonInput input, MemberContext member, InstalledBaseRegistry registry, CancellationToken ct) =>
                Reason(input.Reason) is not { } reason
                    ? ReasonRequired()
                    : NodeAnswer(await registry.ReinstateNodeAsync(nodeId, reason, member.UserId, ct)))
            .WithName("ReinstateNode").WithTags("Installed base").RequireTenant(Writers).WithinProducts();
    }

    // ---------------------------------------------------------------- answers

    private static async Task<IResult> CustomerAnswer(BaseResult<Customer> result, Guid customerId, InstalledBaseRegistry registry, CancellationToken ct) =>
        result.Outcome switch
        {
            BaseOutcome.NotFound => Problems.NotFound(),
            BaseOutcome.CustomerHasInstallations => Problems.Conflict(
                "The customer still has installations in scope. Decommission them, with evidence, before archiving the customer."),
            _ => await registry.FindCustomerAsync(customerId, ct) is { } view ? TypedResults.Ok(ToDto(view)) : Problems.NotFound(),
        };

    private static async Task<IResult> InstallationAnswer(BaseOutcome outcome, Guid installationId, InstalledBaseRegistry registry, CancellationToken ct) =>
        outcome is BaseOutcome.Updated or BaseOutcome.Unchanged
            ? await registry.FindInstallationAsync(installationId, ct) is { } view ? TypedResults.Ok(ToDto(view)) : Problems.NotFound()
            : Refusal(outcome);

    private static DeclaredVersionDto ToDto(DeclaredVersionView v) => new(v.NodeId, v.Release, v.Version, v.InstalledOn, v.DeclaredAt, v.DeclaredBy,
        SnakeEnumPublic.ToWire(v.Comparison), v.AffectedBy);

    private static IResult NodeAnswer(BaseResult<Node> result) =>
        result.Outcome is BaseOutcome.Updated or BaseOutcome.Unchanged ? TypedResults.Ok(ToDto(result.Value!)) : Refusal(result.Outcome);

    private static IResult Refusal(BaseOutcome outcome) => outcome switch
    {
        BaseOutcome.NotFound => Problems.NotFound(),
        BaseOutcome.CustomerArchived => Problems.Conflict("The customer is archived. Reactivate it first."),
        BaseOutcome.ProductArchived => Problems.Conflict("The product is archived. Reactivate it first."),
        BaseOutcome.InstallationDecommissioned => Problems.Conflict("The installation is decommissioned. Reinstate it before changing its nodes or topology."),
        BaseOutcome.LicenseLimit => Problems.Conflict("license_limit",
            "The licence limit has been exceeded for more than 90 days, so no further production installations can be added. An administrator can add a licence key. Everything else keeps working."),
        _ => throw new InvalidOperationException($"Unexpected outcome {outcome}."),
    };

    private static async Task<IResult> History(string subjectType, Guid id, string? cursor, int? limit, InstalledBaseRegistry registry, CancellationToken ct)
    {
        if (Limit(limit) is not { } take)
        {
            return Problems.Validation("limit", "Between 1 and 200.");
        }

        (DateTimeOffset, Guid)? before = null;
        if (cursor is not null)
        {
            if (Cursor.Decode(cursor, 2) is not [var at, var raw] || !Guid.TryParse(raw, out var guid)
                || !DateTimeOffset.TryParseExact(at, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var when))
            {
                return Problems.Validation("cursor", "Invalid cursor.");
            }

            before = (when, guid);
        }

        var page = await registry.HistoryAsync(subjectType, id, before, take, ct);
        if (page is null)
        {
            return Problems.NotFound();
        }

        var names = await registry.SubjectNamesAsync(page.Items, ct);
        var last = page.Items.Count > 0 ? page.Items[^1] : null;
        var next = page.HasMore && last is not null ? Cursor.Encode(last.OccurredAt.ToString("O", CultureInfo.InvariantCulture), last.Id.ToString()) : null;
        return TypedResults.Ok(new HistoryPage(page.Items.Select(e => new HistoryEventDto(e.Id, e.SubjectType, e.SubjectId, names.GetValueOrDefault(e.SubjectId),
            e.Kind, e.Reason, e.Evidence, e.Changes is null ? null : JsonDocument.Parse(e.Changes).RootElement.Clone(), e.OccurredAt, e.ActorId)).ToList(),
            new PageInfo(page.Total, next)));
    }

    // ---------------------------------------------------------------- input helpers

    private static int? Limit(int? limit) => (limit ?? 50) is var take and >= 1 and <= 200 ? take : null;

    private static bool TryAfter(string? cursor, out (string, Guid)? after)
    {
        after = null;
        if (cursor is null)
        {
            return true;
        }

        if (Cursor.Decode(cursor, 2) is not [var key, var id] || !Guid.TryParse(id, out var guid))
        {
            return false;
        }

        after = (key, guid);
        return true;
    }

    /// <summary>Optional free text: null leaves it, blank clears it (returns null), too long is an error.</summary>
    private static string? Optional(string? value, int max, string field, Dictionary<string, string[]> errors)
    {
        var trimmed = value?.Trim();
        if (trimmed is { Length: > 0 } && trimmed.Length > max)
        {
            errors[field] = [$"At most {max} characters."];
        }

        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    /// <summary>An update channel of the product (docs/42). Empty clears it, so the policy's default channel applies.</summary>
    private static string? Channel(string? value, Dictionary<string, string[]> errors)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        if (!LifecycleRules.IsChannelName(trimmed))
        {
            errors["channel"] = ["1–32 characters: lower case letters, digits and -, starting with a letter."];
        }

        return trimmed;
    }

    private static T? Enum<T>(string? wire, string field, bool required, Dictionary<string, string[]> errors) where T : struct, System.Enum
    {
        if (wire is null)
        {
            if (required)
            {
                errors[field] = [$"Required: one of {string.Join(", ", System.Enum.GetValues<T>().Select(SnakeEnumPublic.ToWire))}."];
            }

            return null;
        }

        foreach (var value in System.Enum.GetValues<T>())
        {
            if (SnakeEnumPublic.ToWire(value) == wire)
            {
                return value;
            }
        }

        errors[field] = [$"One of {string.Join(", ", System.Enum.GetValues<T>().Select(SnakeEnumPublic.ToWire))}."];
        return null;
    }

    private static string? Reason(string? reason) => reason?.Trim() is { Length: >= 1 and <= 500 } r ? r : null;

    private static IResult ReasonRequired() => Problems.Validation("reason", "Required: 1–500 characters explaining the change.");

    private static (string Reason, string? Evidence)? Decommission(DecommissionInput input)
    {
        var evidence = input.Evidence?.Trim();
        return Reason(input.Reason) is { } reason && evidence is null or { Length: <= 500 }
            ? (reason, string.IsNullOrEmpty(evidence) ? null : evidence)
            : null;
    }

    private static Microsoft.AspNetCore.Http.HttpResults.ValidationProblem DecommissionErrors(DecommissionInput input)
    {
        var errors = new Dictionary<string, string[]>();
        if (Reason(input.Reason) is null)
        {
            errors["reason"] = ["Required: 1–500 characters explaining the change."];
        }

        if (input.Evidence?.Trim() is { Length: > 500 })
        {
            errors["evidence"] = ["At most 500 characters."];
        }

        return TypedResults.ValidationProblem(errors);
    }

    // The contract spells topology sources with hyphens (as in the CSV template); the database uses snake case.
    private static string SourceToWire(TopologySource source) => SnakeEnumPublic.ToWire(source).Replace('_', '-');

    private static TopologySource? SourceFromWire(string? wire) =>
        System.Enum.GetValues<TopologySource>().Select(s => (TopologySource?)s).FirstOrDefault(s => SourceToWire(s!.Value) == wire);

    // ---------------------------------------------------------------- DTOs

    private static CustomerDto ToDto(CustomerView v) =>
        new(v.Customer.Id, v.Customer.ExternalId, v.Customer.Name, v.Customer.CrmRef, SnakeEnumPublic.ToWire(v.Customer.Status), v.Customer.CreatedAt,
            v.Customer.ArchivedAt, v.InstallationsInScope, v.InstallationsTotal);

    private static InstallationDto ToDto(InstallationView v)
    {
        var i = v.Installation;
        var latest = v.LatestTopology;
        var topology = new TopologyDto(SnakeEnumPublic.ToWire(v.Topology.State), v.Topology.BlocksFixConfirmation, latest?.Revision, latest?.ConfirmedAt,
            latest?.ValidUntil, latest is null ? null : SourceToWire(latest.Source), v.MissingNodeExternalIds);
        return new(i.Id, i.ExternalId, i.CustomerId, v.CustomerExternalId, v.CustomerName, i.ProductId, v.ProductExternalId, v.ProductName,
            SnakeEnumPublic.ToWire(i.Environment), i.ProcessOwnerRef, i.Channel, SnakeEnumPublic.ToWire(i.Status), i.InScope, i.CreatedAt, i.StatusChangedAt,
            v.NodesInScope, topology);
    }

    private static NodeDto ToDto(Node n) =>
        new(n.Id, n.ExternalId, n.InstallationId, SnakeEnumPublic.ToWire(n.Type), n.Role, SnakeEnumPublic.ToWire(n.Status), n.InScope, n.CreatedAt, n.StatusChangedAt);

    private static TopologyObservationDto ToDto(TopologyObservationView v) =>
        new(v.Observation.Id, v.Observation.Revision, SourceToWire(v.Observation.Source), v.Observation.ConfirmedAt, v.Observation.ValidUntil,
            v.Observation.Note, v.Observation.RecordedAt, v.NodeExternalIds);
}
