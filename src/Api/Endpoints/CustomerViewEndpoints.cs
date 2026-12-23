// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json.Serialization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.CustomerAccess;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.CustomerAccess;

namespace Aftory.Api.Endpoints;

/// <summary>
/// The customer view for members (PSCP-103, docs/84): make and withdraw links, look at the view first, take it as an
/// encrypted file. There is no route for the customer: a customer reads on the portal or in the file, never here.
/// </summary>
internal static class CustomerViewEndpoints
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record CreateLinkBody(string? Label, int? LifetimeDays, bool? IncludeSbom, bool? IncludeVex);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record ExportBody(bool? IncludeSbom, bool? IncludeVex);

    /// <summary><see cref="Portal"/> says where the snapshot stands: waiting, sent, failed, removing, removed.</summary>
    public sealed record LinkDto(Guid Id, string Label, string PortalId, bool IncludeSbom, bool IncludeVex, DateTimeOffset CreatedAt, string? CreatedByName,
        DateTimeOffset ExpiresAt, DateTimeOffset? RevokedAt, string? RevokedReason, bool Active, string Portal, DateTimeOffset? PublishedAt, string? LastError,
        int Opens, DateTimeOffset? LastOpenedAt);

    public sealed record LinkListDto(string? PortalUrl, double RefreshMinutes, IReadOnlyList<LinkDto> Items, IReadOnlyList<int> LifetimeDays, int DefaultLifetimeDays,
        int MaxActive);

    /// <summary>The address with the key is in this answer only.</summary>
    public sealed record IssuedLinkDto(LinkDto Link, string Address);

    /// <summary>The code is in this answer only; the snapshot is not kept.</summary>
    public sealed record ExportDto(string Code, string Snapshot, DateTimeOffset AsOf, int Files, string Sha256);

    public sealed record PreviewDto(CustomerViewDto View, int AssessmentsHeldBack);

    public static IEndpointRouteBuilder MapCustomerViewEndpoints(this IEndpointRouteBuilder app)
    {
        var options = app.ServiceProvider.GetRequiredService<CustomerPortalOptions>();

        app.MapGet("/api/v1/customers/{customerId:guid}/access-links", async (Guid customerId, CustomerAccessService access, CancellationToken ct) =>
                await access.ListAsync(customerId, ct) is { } links
                    ? TypedResults.Ok(new LinkListDto(options.Enabled ? options.Root : null, options.RefreshMinutes, [.. links.Select(ToDto)],
                        CustomerAccessRules.LifetimeDays, CustomerAccessRules.DefaultLifetimeDays, CustomerAccessRules.MaxActivePerCustomer))
                    : Problems.NotFound())
            .WithName("ListCustomerAccessLinks").WithTags("Customer view").RequireTenant(Roles.All);

        app.MapPost("/api/v1/customers/{customerId:guid}/access-links", async (Guid customerId, CreateLinkBody body, MemberContext member, CustomerAccessService access,
                CancellationToken ct) =>
            {
                var result = await access.CreateAsync(customerId, body.Label, body.LifetimeDays, body.IncludeSbom ?? false, body.IncludeVex ?? false, member.UserId, ct);
                return result.Error switch
                {
                    CustomerAccessError.None => TypedResults.Created($"/api/v1/customers/{customerId}/access-links", new IssuedLinkDto(ToDto(result.Value!.View), result.Value.Address)),
                    CustomerAccessError.InvalidLabel => Problems.Validation("label", $"Say who the link is for, in 1 to {CustomerAccessRules.MaxLabelLength} characters."),
                    CustomerAccessError.InvalidLifetime => Problems.Validation("lifetimeDays",
                        $"A link expires after one of: {string.Join(", ", CustomerAccessRules.LifetimeDays)} days."),
                    CustomerAccessError.Off => Problems.Conflict("No customer portal is set up on this installation of Aftory. Pass the view on as an encrypted file."),
                    CustomerAccessError.Archived => Problems.Conflict("The customer is archived."),
                    CustomerAccessError.TooMany => Problems.Conflict($"This customer already has {CustomerAccessRules.MaxActivePerCustomer} working links; withdraw one first."),
                    _ => Problems.NotFound(),
                };
            })
            .WithName("CreateCustomerAccessLink").WithTags("Customer view").RequireTenant(Role.Administrator, Role.SecurityManager);

        app.MapPost("/api/v1/customer-access-links/{linkId:guid}/revoke", async (Guid linkId, MemberContext member, CustomerAccessService access, CancellationToken ct) =>
                await access.RevokeAsync(linkId, member.UserId, ct) is { } link ? TypedResults.Ok(ToDto(link)) : Problems.NotFound())
            .WithName("RevokeCustomerAccessLink").WithTags("Customer view").RequireTenant(Role.Administrator, Role.SecurityManager);

        app.MapGet("/api/v1/customers/{customerId:guid}/customer-view", async (Guid customerId, CustomerViews views, CancellationToken ct) =>
                await views.PreviewAsync(customerId, sbom: true, includeVex: true, ct) is { } preview
                    ? TypedResults.Ok(new PreviewDto(CustomerViewDto.From(preview.View, null), preview.AssessmentsHeldBack))
                    : Problems.NotFound())
            .WithName("PreviewCustomerView").WithTags("Customer view").RequireTenant(Roles.All);

        app.MapPost("/api/v1/customers/{customerId:guid}/customer-view/export", async (Guid customerId, ExportBody body, HttpContext http, CustomerAccessService access,
                CancellationToken ct) =>
            {
                if (await access.ExportAsync(customerId, body.IncludeSbom ?? false, body.IncludeVex ?? false, ct) is not { } file)
                {
                    return Problems.NotFound();
                }

                http.Response.Headers.CacheControl = "no-store";
                return TypedResults.Ok(new ExportDto(file.Code, file.Snapshot.Content, file.Snapshot.AsOf, file.Snapshot.Files, file.Snapshot.Sha256));
            })
            .WithName("ExportCustomerView").WithTags("Customer view").RequireTenant(Role.Administrator, Role.SecurityManager);

        return app;
    }

    private static LinkDto ToDto(CustomerAccessLinkView v)
    {
        var link = v.Link;
        var portal = v.Active
            ? link.LastError is not null ? "failed" : link.PublishedAt is null ? "waiting" : "sent"
            : link.RemovedAt is null ? "removing" : "removed";
        return new(link.Id, link.Label, link.PortalId, link.IncludeSbom, link.IncludeVex, link.CreatedAt, v.CreatedByName, link.ExpiresAt, link.RevokedAt,
            link.RevokedReason, v.Active, portal, link.PublishedAt, link.LastError, link.Opens, link.LastOpenedAt);
    }
}
