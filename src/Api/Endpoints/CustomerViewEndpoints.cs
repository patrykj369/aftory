// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.CustomerAccess;
using Aftory.Domain.Findings;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.CustomerAccess;
using Aftory.Infrastructure.Findings;
using Aftory.Infrastructure.Persistence.Configurations;

namespace Aftory.Api.Endpoints;

/// <summary>Limits requests with a link's code per client address, in memory and per API instance (docs/84 §5).</summary>
internal sealed class CustomerViewLimiter(CustomerViewOptions options) : IDisposable
{
    private readonly PartitionedRateLimiter<string> _requests = PublicFormLimiter.Limiter(options.RequestsPerAddressPerMinute, TimeSpan.FromMinutes(1));

    public TimeSpan? Try(IPAddress? address) => PublicFormLimiter.TryAcquire(_requests, address);

    public void Dispose() => _requests.Dispose();
}

/// <summary>
/// The customer view (PSCP-103, docs/84). Members make and withdraw links and see the same view first; the customer reads
/// it with the link's code as a bearer value, without an account. The routes under /public/customer-view answer 404
/// unless the operator opens the feature, and to any code that is not known.
/// </summary>
internal static class CustomerViewEndpoints
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record CreateLinkBody(string? Label, int? LifetimeDays, bool? IncludeSbom, bool? IncludeVex);

    public sealed record LinkDto(Guid Id, string Label, string Prefix, bool IncludeSbom, bool IncludeVex, DateTimeOffset CreatedAt, string? CreatedByName,
        DateTimeOffset ExpiresAt, DateTimeOffset? LastUsedAt, DateTimeOffset? RevokedAt, string? RevokedReason, bool Active);

    public sealed record LinkListDto(bool Enabled, IReadOnlyList<LinkDto> Items, IReadOnlyList<int> LifetimeDays, int DefaultLifetimeDays, int MaxActive);

    /// <summary>The code itself is in this answer only.</summary>
    public sealed record IssuedLinkDto(LinkDto Link, string Code);

    public sealed record InstallationDto(string ExternalId, string Product, string Environment, IReadOnlyList<string> Versions, int Nodes, int NodesNotConfirmed,
        string Support, DateTimeOffset? SupportUntil);

    public sealed record ReleaseDto(Guid Id, string Product, string Version, string? SbomFormat, int? VexStatements);

    public sealed record ImpactDto(string InstallationExternalId, string Impact, DateTimeOffset? ValidUntil);

    public sealed record TextDto(string Subject, string Body);

    public sealed record NoticeDto(string Vulnerability, string Product, DateTimeOffset SentAt, bool FollowUp, TextDto En, TextDto Pl, IReadOnlyList<ImpactDto> Installations);

    public sealed record AdvisoryDto(string TrackingId, string Vulnerability, string Product, string Title, string Language, int Version, DateTimeOffset ReleasedAt,
        string Url, IReadOnlyList<ImpactDto> Installations);

    public sealed record ViewDto(string Organisation, string Customer, DateTimeOffset AsOf, DateTimeOffset? LinkExpiresAt, int InstallationsTotal,
        IReadOnlyList<InstallationDto> Installations, IReadOnlyList<ReleaseDto> Releases, IReadOnlyList<NoticeDto> Notices, IReadOnlyList<AdvisoryDto> Advisories);

    public sealed record PreviewDto(ViewDto View, int AssessmentsHeldBack);

    public static IEndpointRouteBuilder MapCustomerViewEndpoints(this IEndpointRouteBuilder app)
    {
        var options = app.ServiceProvider.GetRequiredService<CustomerViewOptions>();

        app.MapGet("/api/v1/customers/{customerId:guid}/access-links", async (Guid customerId, CustomerAccessService access, CancellationToken ct) =>
                await access.ListAsync(customerId, ct) is { } links
                    ? TypedResults.Ok(new LinkListDto(options.Enabled, [.. links.Select(ToDto)], CustomerAccessRules.LifetimeDays, CustomerAccessRules.DefaultLifetimeDays,
                        CustomerAccessRules.MaxActivePerCustomer))
                    : Problems.NotFound())
            .WithName("ListCustomerAccessLinks").WithTags("Customer view").RequireTenant(Roles.All);

        app.MapPost("/api/v1/customers/{customerId:guid}/access-links", async (Guid customerId, CreateLinkBody body, MemberContext member, CustomerAccessService access,
                CancellationToken ct) =>
            {
                var result = await access.CreateAsync(customerId, body.Label, body.LifetimeDays, body.IncludeSbom ?? false, body.IncludeVex ?? false, member.UserId, ct);
                return result.Error switch
                {
                    CustomerAccessError.None => TypedResults.Created($"/api/v1/customers/{customerId}/access-links", new IssuedLinkDto(ToDto(result.Value!.View), result.Value.Code)),
                    CustomerAccessError.InvalidLabel => Problems.Validation("label", $"Say who the link is for, in 1 to {CustomerAccessRules.MaxLabelLength} characters."),
                    CustomerAccessError.InvalidLifetime => Problems.Validation("lifetimeDays",
                        $"A link expires after one of: {string.Join(", ", CustomerAccessRules.LifetimeDays)} days."),
                    CustomerAccessError.Off => Problems.Conflict("Customer views are turned off on this installation of Aftory."),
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
                    ? TypedResults.Ok(new PreviewDto(ToDto(preview.View, null), preview.AssessmentsHeldBack))
                    : Problems.NotFound())
            .WithName("PreviewCustomerView").WithTags("Customer view").RequireTenant(Roles.All);

        app.MapGet("/api/v1/public/customer-view", async Task<IResult> (HttpContext http, CustomerViewLimiter limiter, CustomerAccessService access, CustomerViews views,
                CancellationToken ct) =>
            {
                var (link, refusal) = await EnterAsync(http, limiter, access, options, ct);
                if (link is null)
                {
                    return refusal!;
                }

                var view = await views.ViewAsync(link.CustomerId, link.IncludeSbom, link.IncludeVex, ct);
                await access.RecordUseAsync(link, "customer_view.opened", null, ct);
                return view is null ? Problems.NotFound() : TypedResults.Ok(ToDto(view, link.ExpiresAt));
            })
            .WithName("GetCustomerView").WithTags("Customer view");

        app.MapGet("/api/v1/public/customer-view/releases/{releaseId:guid}/sbom", async Task<IResult> (Guid releaseId, HttpContext http, CustomerViewLimiter limiter,
                CustomerAccessService access, CustomerViews views, CancellationToken ct) =>
            {
                var (link, refusal) = await EnterAsync(http, limiter, access, options, ct);
                if (link is null)
                {
                    return refusal!;
                }

                if (!link.IncludeSbom || await views.SbomAsync(link.CustomerId, releaseId, ct) is not { } file)
                {
                    return Problems.NotFound();
                }

                await access.RecordUseAsync(link, "customer_view.downloaded", new { file = "sbom", releaseId, sha256 = file.Sha256 }, ct);
                return TypedResults.Stream(file.Content, file.MediaType, file.FileName);
            })
            .WithName("DownloadCustomerViewSbom").WithTags("Customer view");

        app.MapGet("/api/v1/public/customer-view/releases/{releaseId:guid}/vex", async Task<IResult> (Guid releaseId, string? format, HttpContext http,
                CustomerViewLimiter limiter, CustomerAccessService access, CustomerViews views, CancellationToken ct) =>
            {
                var (link, refusal) = await EnterAsync(http, limiter, access, options, ct);
                if (link is null)
                {
                    return refusal!;
                }

                VexFormat? wanted = format switch { null or "openvex" => VexFormat.Openvex, "cyclonedx" => VexFormat.Cyclonedx, _ => null };
                if (wanted is not { } f)
                {
                    return Problems.Validation("format", "openvex or cyclonedx.");
                }

                if (!link.IncludeVex || await views.VexAsync(link.CustomerId, releaseId, f, ct) is not { } file)
                {
                    return Problems.NotFound();
                }

                await access.RecordUseAsync(link, "customer_view.downloaded",
                    new { file = "vex", format = SnakeEnumPublic.ToWire(f), releaseId, statements = file.Statements, sha256 = Convert.ToHexStringLower(SHA256.HashData(file.Document)) }, ct);
                return TypedResults.File(file.Document, f == VexFormat.Cyclonedx ? VexDocuments.CycloneDxMediaType : VexDocuments.OpenVexMediaType, file.FileName);
            })
            .WithName("DownloadCustomerViewVex").WithTags("Customer view");

        return app;
    }

    /// <summary>
    /// The code comes only as a bearer value: the page keeps it in the part of the address browsers do not send, so it is in
    /// no access log. An unknown code answers 404 like a path that does not exist; a known one that ended says so (410).
    /// </summary>
    private static async Task<(CustomerAccessLink? Link, IResult? Refusal)> EnterAsync(HttpContext http, CustomerViewLimiter limiter, CustomerAccessService access,
        CustomerViewOptions options, CancellationToken ct)
    {
        if (!options.Enabled)
        {
            return (null, Problems.NotFound());
        }

        if (limiter.Try(http.Connection.RemoteIpAddress) is { } wait)
        {
            http.Response.Headers.RetryAfter = Math.Ceiling(Math.Max(1, wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
            return (null, TypedResults.Problem(statusCode: 429, title: "Too many requests", detail: "Too many requests from this address. Try again in a minute."));
        }

        var header = http.Request.Headers.Authorization.ToString();
        var (entry, link) = await access.EnterAsync(header.StartsWith("Bearer ", StringComparison.Ordinal) ? header["Bearer ".Length..].Trim() : null, ct);
        return entry switch
        {
            CustomerEntry.Entered => (link, null),
            CustomerEntry.Ended => (null, TypedResults.Problem(statusCode: 410, title: "Link ended", detail: "This link has expired or was withdrawn. Ask your supplier for a new one.")),
            _ => (null, Problems.NotFound()),
        };
    }

    private static LinkDto ToDto(CustomerAccessLinkView v) => new(v.Link.Id, v.Link.Label, v.Link.Prefix, v.Link.IncludeSbom, v.Link.IncludeVex, v.Link.CreatedAt,
        v.CreatedByName, v.Link.ExpiresAt, v.Link.LastUsedAt, v.Link.RevokedAt, v.Link.RevokedReason, v.Active);

    private static ViewDto ToDto(CustomerView v, DateTimeOffset? expiresAt) => new(v.Organisation, v.Customer, v.AsOf, expiresAt, v.InstallationsTotal,
        [.. v.Installations.Select(i => new InstallationDto(i.ExternalId, i.Product, SnakeEnumPublic.ToWire(i.Environment), i.Versions, i.Nodes, i.NodesNotConfirmed,
            SnakeEnumPublic.ToWire(i.Support), i.SupportUntil))],
        [.. v.Releases.Select(r => new ReleaseDto(r.Id, r.Product, r.Version, r.SbomFormat, r.VexStatements))],
        [.. v.Notices.Select(n => new NoticeDto(n.Vulnerability, n.Product, n.SentAt, n.FollowUp, new(n.En.Subject, n.En.Body), new(n.Pl.Subject, n.Pl.Body),
            ToDto(n.Installations)))],
        [.. v.Advisories.Select(a => new AdvisoryDto(a.TrackingId, a.Vulnerability, a.Product, a.Title, a.Language, a.Version, a.ReleasedAt, a.Url, ToDto(a.Installations)))]);

    private static List<ImpactDto> ToDto(IReadOnlyList<CustomerImpactRow> rows) =>
        [.. rows.Select(r => new ImpactDto(r.InstallationExternalId, SnakeEnumPublic.ToWire(r.Impact), r.ValidUntil))];
}
