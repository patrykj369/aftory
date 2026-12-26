// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json.Serialization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Domain.PublicAdvisories;
using Aftory.Domain.Time;
using Aftory.Infrastructure.Communications;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.PublicAdvisories;

namespace Aftory.Api.Endpoints;

/// <summary>
/// Public security advisories in CSAF 2.0 (PSCP-100, docs/82). Every member reads; Administrator, Security Manager and
/// Operator write and prepare; Administrator and Security Manager publish; only the Administrator keeps the publisher
/// and the signing key. "Public" is what the organisation does with the files: no route here works without signing in.
/// </summary>
internal static class PublicAdvisoryEndpoints
{
    private static readonly Role[] Writers = [Role.Administrator, Role.SecurityManager, Role.Operator];
    private static readonly Role[] Managers = [Role.Administrator, Role.SecurityManager];
    private static readonly Role[] Administrators = [Role.Administrator];

    public sealed record AdvisoryDto(Guid Id, Guid NoticeId, Guid ProductId, string ProductName, string VulnerabilityId, string TrackingId, string Language,
        string Title, string State, int PublishedVersion, int Revision, DateTimeOffset CreatedAt, DateTimeOffset EditedAt);

    public sealed record AdvisoryListDto(IReadOnlyList<AdvisoryDto> Items);

    public sealed record TextDto(string Title, string Description, string Remediation, string RemediationText, string? RemediationUrl,
        IReadOnlyList<Guid> LeftOutReleases, IReadOnlyList<string> AllowedWords, string? EditedByName);

    public sealed record ReleaseDto(Guid ReleaseId, string Version, string Outcome, string Basis, bool LeftOut, string ReleaseExternalId);

    public sealed record IssueDto(string Code, string? Subject, string? Kind);

    public sealed record SourceDto(int? ApprovedRevision, DateTimeOffset? ApprovedAt, string? ApprovedByName);

    public sealed record PreparedDto(int Version, string Sha256, string Summary, DateTimeOffset PreparedAt, DateTimeOffset ValidUntil, string? PreparedByName,
        int NoticeRevision);

    public sealed record VersionDto(int Number, string Summary, DateTimeOffset ReleasedAt, string Sha256, string SigningKeyFingerprint, int NoticeRevision,
        string NoticeSha256, DateTimeOffset PublishedAt, string? PublishedByName);

    public sealed record AdvisoryDetailDto(AdvisoryDto Advisory, TextDto Text, SourceDto Source, IReadOnlyList<ReleaseDto> Releases, IReadOnlyList<IssueDto> Issues,
        string FileName, string? Address, bool DiffersFromPublished, PreparedDto? Prepared, IReadOnlyList<VersionDto> Versions);

    public sealed record SettingsDto(bool Configured, string? PublisherName, string? PublisherNamespace, string? BaseUrl, string? IdPrefix, string? ContactDetails,
        string? SigningKey, string? SigningKeyFingerprint, IReadOnlyList<string> SigningKeyUserIds, DateTimeOffset? SigningKeyExpiresAt, string? SigningKeyProblem,
        int Revision);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record CreateBody(Guid? NoticeId, string? Language);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record TextBody(int? Revision, string? Title, string? Description, string? Remediation, string? RemediationText, string? RemediationUrl,
        Guid[]? LeftOutReleases, string[]? AllowedWords);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record PrepareBody(int? Revision, string? Summary);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record PublishBody(int? Revision, string? Sha256, string? Signature);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record SettingsBody(int? Revision, string? PublisherName, string? PublisherNamespace, string? BaseUrl, string? IdPrefix, string? ContactDetails,
        string? SigningKey);

    public static IEndpointRouteBuilder MapPublicAdvisoryEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/public-advisories", async (PublicAdvisoryService advisories, CancellationToken ct) =>
                TypedResults.Ok(new AdvisoryListDto([.. (await advisories.ListAsync(ct)).Select(s => ToDto(s.Advisory, s.ProductName, s.VulnerabilityIdentifier))])))
            .WithName("ListPublicAdvisories").WithTags("Public advisories").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/public-advisories", async (CreateBody body, MemberContext member, PublicAdvisoryService advisories, CancellationToken ct) =>
            {
                var result = await advisories.CreateAsync(body.NoticeId, body.Language, member.UserId, ct);
                if (result.Outcome != NoticeOutcome.Ok)
                {
                    return Refuse(result);
                }

                var detail = ToDto((await advisories.DetailAsync(result.Value.Advisory.Id, ct))!);
                return result.Value.Created ? TypedResults.Created($"/api/v1/public-advisories/{result.Value.Advisory.Id}", detail) : TypedResults.Ok(detail);
            })
            .WithName("CreatePublicAdvisory").WithTags("Public advisories").RequireTenant(Writers).WithinProducts();

        app.MapGet("/api/v1/public-advisories/{publicAdvisoryId:guid}", async (Guid publicAdvisoryId, PublicAdvisoryService advisories, CancellationToken ct) =>
                await advisories.DetailAsync(publicAdvisoryId, ct) is { } d ? TypedResults.Ok(ToDto(d)) : Problems.NotFound())
            .WithName("GetPublicAdvisory").WithTags("Public advisories").RequireTenant(Roles.All).WithinProducts();

        app.MapPut("/api/v1/public-advisories/{publicAdvisoryId:guid}", async (Guid publicAdvisoryId, TextBody body, MemberContext member,
                PublicAdvisoryService advisories, CancellationToken ct) =>
            {
                RemediationKind? remediation = Enum.GetValues<RemediationKind>().Where(k => CsafDocuments.Category(k) == body.Remediation).Select(k => (RemediationKind?)k)
                    .FirstOrDefault();
                return await Answer(await advisories.EditAsync(publicAdvisoryId, new AdvisoryTextInput(body.Revision, body.Title, body.Description, remediation,
                    body.RemediationText, body.RemediationUrl, body.LeftOutReleases, body.AllowedWords), member.UserId, ct), advisories, ct);
            })
            .WithName("EditPublicAdvisory").WithTags("Public advisories").RequireTenant(Writers).WithinProducts();

        app.MapDelete("/api/v1/public-advisories/{publicAdvisoryId:guid}", async (Guid publicAdvisoryId, MemberContext member, PublicAdvisoryService advisories,
                CancellationToken ct) => await advisories.DiscardAsync(publicAdvisoryId, member.UserId, ct) is var result && result.Outcome == NoticeOutcome.Ok
                    ? TypedResults.NoContent()
                    : Refuse(result))
            .WithName("DiscardPublicAdvisory").WithTags("Public advisories").RequireTenant(Writers).WithinProducts();

        app.MapPost("/api/v1/public-advisories/{publicAdvisoryId:guid}/prepare", async (Guid publicAdvisoryId, PrepareBody body, MemberContext member,
                PublicAdvisoryService advisories, CancellationToken ct) =>
                await Answer(await advisories.PrepareAsync(publicAdvisoryId, body.Revision, body.Summary, member.UserId, ct), advisories, ct))
            .WithName("PreparePublicAdvisory").WithTags("Public advisories").RequireTenant(Writers).WithinProducts();

        app.MapGet("/api/v1/public-advisories/{publicAdvisoryId:guid}/prepared/{kind}", async (Guid publicAdvisoryId, string kind, PublicAdvisoryService advisories,
                CancellationToken ct) => File(await advisories.PreparedFileAsync(publicAdvisoryId, kind, ct)))
            .WithName("GetPreparedPublicAdvisory").WithTags("Public advisories").RequireTenant(Roles.All).WithinProducts();

        app.MapPost("/api/v1/public-advisories/{publicAdvisoryId:guid}/publish", async (Guid publicAdvisoryId, PublishBody body, MemberContext member,
                PublicAdvisoryService advisories, CancellationToken ct) =>
                await Answer(await advisories.PublishAsync(publicAdvisoryId, body.Revision, body.Sha256, body.Signature, member.UserId, ct), advisories, ct))
            .WithName("PublishPublicAdvisory").WithTags("Public advisories").RequireTenant(Managers).WithinProducts();

        app.MapGet("/api/v1/public-advisories/{publicAdvisoryId:guid}/versions/{number:int}/{kind}", async (Guid publicAdvisoryId, int number, string kind,
                PublicAdvisoryService advisories, CancellationToken ct) => File(await advisories.PublishedFileAsync(publicAdvisoryId, number, kind, ct)))
            .WithName("GetPublishedPublicAdvisory").WithTags("Public advisories").RequireTenant(Roles.All).WithinProducts();

        app.MapGet("/api/v1/public-advisory-settings", async (PublicAdvisoryService advisories, IClock clock, CancellationToken ct) =>
                TypedResults.Ok(ToDto(await advisories.SettingsAsync(ct), clock.UtcNow)))
            .WithName("GetPublicAdvisorySettings").WithTags("Public advisories").RequireTenant(Roles.All).WithinProducts();

        app.MapPut("/api/v1/public-advisory-settings", async (SettingsBody body, MemberContext member, PublicAdvisoryService advisories, IClock clock,
                CancellationToken ct) =>
            {
                var result = await advisories.SaveSettingsAsync(new AdvisorySettingsInput(body.Revision, body.PublisherName, body.PublisherNamespace, body.BaseUrl,
                    body.IdPrefix, body.ContactDetails, body.SigningKey), member.UserId, ct);
                return result.Outcome == NoticeOutcome.Ok ? TypedResults.Ok(ToDto(result.Value, clock.UtcNow)) : Refuse(result);
            })
            .WithName("SetPublicAdvisorySettings").WithTags("Public advisories").RequireTenant(Administrators);

        return app;
    }

    private static IResult File(AdvisoryFile? file) => file is null ? Problems.NotFound() : TypedResults.File(file.Content, file.ContentType, file.Name);

    private static async Task<IResult> Answer(NoticeResult<PublicAdvisory> result, PublicAdvisoryService advisories, CancellationToken ct) =>
        result.Outcome == NoticeOutcome.Ok ? TypedResults.Ok(ToDto((await advisories.DetailAsync(result.Value!.Id, ct))!)) : Refuse(result);

    private static IResult Refuse<T>(NoticeResult<T> result) => result.Outcome switch
    {
        NoticeOutcome.NotFound => Problems.NotFound(),
        NoticeOutcome.Invalid => Problems.Validation(result.Field ?? "body", result.Detail ?? "Invalid."),
        NoticeOutcome.Forbidden => Problems.Forbidden(result.Detail ?? "Not allowed."),
        _ => Problems.Conflict(result.Detail ?? "Conflict."),
    };

    private static AdvisoryDto ToDto(PublicAdvisory a, string product, string vulnerability) => new(a.Id, a.CommunicationId, a.ProductId, product, vulnerability,
        a.TrackingId, a.Language, a.Title, a.PreparedDocument is not null ? "prepared" : a.PublishedVersion > 0 ? "published" : "draft", a.PublishedVersion,
        a.Revision, a.CreatedAt, a.EditedAt);

    private static AdvisoryDetailDto ToDto(PublicAdvisoryDetail d)
    {
        var a = d.Advisory;
        return new AdvisoryDetailDto(ToDto(a, d.ProductName, d.VulnerabilityIdentifier),
            new TextDto(a.Title, a.Description, CsafDocuments.Category(a.Remediation), a.RemediationText, a.RemediationUrl, a.LeftOutReleases, a.AllowedWords, d.EditedByName),
            new SourceDto(d.ApprovedRevision, d.ApprovedAt, d.ApprovedByName),
            [.. d.Releases.Select(r => new ReleaseDto(r.ReleaseId, r.Version, SnakeEnumPublic.ToWire(r.Outcome), r.Basis, r.LeftOut, r.ExternalId))],
            [.. d.Issues.Select(i => new IssueDto(i.Code, i.Subject, i.Kind))], d.FileName, d.Address, d.DiffersFromPublished,
            a.PreparedDocument is null
                ? null
                : new PreparedDto(a.PublishedVersion + 1, a.PreparedSha256!, a.PreparedSummary!, a.PreparedAt!.Value,
                    a.PreparedAt.Value + PublicAdvisoryService.PreparedFor, d.PreparedByName, a.PreparedFromRevision!.Value),
            [.. d.Versions.Select(v => new VersionDto(v.Number, v.Summary, v.ReleasedAt, v.Sha256, v.SigningKeyFingerprint, v.SourceRevision, v.SourceSha256,
                v.PublishedAt, v.PublishedByName))]);
    }

    private static SettingsDto ToDto(PublicAdvisorySettings? s, DateTimeOffset now)
    {
        if (s is null)
        {
            return new SettingsDto(false, null, null, null, null, null, null, null, [], null, null, 0);
        }

        var (key, problem) = OpenPgp.ReadKey(s.SigningKey, now);
        return new SettingsDto(true, s.PublisherName, s.PublisherNamespace, s.BaseUrl, s.IdPrefix, s.ContactDetails, s.SigningKey, s.SigningKeyFingerprint,
            key?.UserIds ?? [], key?.ExpiresAt, problem, s.Revision);
    }
}
