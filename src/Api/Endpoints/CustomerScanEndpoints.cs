// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json.Serialization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.CustomerScans;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.CustomerScans;
using Aftory.Infrastructure.Persistence.Configurations;
using Aftory.Infrastructure.Platform;
using Aftory.Infrastructure.Reports;
using Microsoft.AspNetCore.Mvc;

namespace Aftory.Api.Endpoints;

/// <summary>
/// Lists of vulnerabilities that customers found with their own scanners, and the replies to them (PSCP-169, docs/112).
/// A list speaks of every product at the customer, so the routes stay closed to people limited to some products.
/// </summary>
internal static class CustomerScanEndpoints
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record NoteBody(int? Row, string? Text);

    public sealed record NamedDto(Guid Id, string Name);

    public sealed record ScanListItemDto(Guid Id, string Title, NamedDto Customer, string? ProductName, int Rows, DateTimeOffset CreatedAt, int Replies, DateTimeOffset? RepliedAt);

    public sealed record ScanListDto(IReadOnlyList<ScanListItemDto> Items);

    public sealed record ScanChangesDto(IReadOnlyList<CustomerScanChanges> Items);

    public sealed record ScanCreatedDto(Guid Id);

    /// <summary>The sentence the customer reads, in both languages.</summary>
    public sealed record AnswerTextDto(string En, string Pl);

    /// <summary><c>Before</c>: what the last reply said, when that is no longer the answer. <c>AssessmentReason</c> is internal.</summary>
    public sealed record ScanRowDto(int Number, IReadOnlyList<string> Ids, string? Component, string? Version, string Severity, int Count, string Kind, string? Reason,
        bool Confirmed, AnswerTextDto Text, string? VulnerabilityId, string? KnownAs, IReadOnlyList<NamedDto> Releases, IReadOnlyList<NamedDto> Targets,
        IReadOnlyList<NamedDto> Installations, string? AssessmentReason, string? Note, string? Before);

    public sealed record ScanUpdateDto(NamedDto Release, int Closes, int Affected);

    public sealed record ScanReplyDto(Guid Id, int Number, DateTimeOffset CreatedAt, string? CreatedByName);

    public sealed record ScanDto(Guid Id, string Title, NamedDto Customer, NamedDto? Product, string Format, string? Scanner, DateTimeOffset? ScannedAt, int SkippedRows,
        DateTimeOffset CreatedAt, int Installations, DateTimeOffset AsOf, IReadOnlyList<ScanRowDto> Rows, IReadOnlyList<ScanUpdateDto> Updates, IReadOnlyList<ScanReplyDto> Replies);

    private static readonly Role[] Writers = [Role.Administrator, Role.SecurityManager, Role.Operator];

    public static IEndpointRouteBuilder MapCustomerScanEndpoints(this IEndpointRouteBuilder app)
    {
        var limit = app.ServiceProvider.GetRequiredService<StorageOptions>().MaxDocumentBytes;

        app.MapGet("/api/v1/customer-scans", async (Guid? customerId, CustomerScanService scans, CancellationToken ct) =>
                TypedResults.Ok(new ScanListDto([.. (await scans.ListAsync(customerId, ct)).Select(s =>
                    new ScanListItemDto(s.Id, s.Title, new(s.CustomerId, s.CustomerName), s.ProductName, s.Rows, s.CreatedAt, s.Replies, s.RepliedAt))])))
            .WithName("ListCustomerScans").WithTags("Customer scans").RequireTenant(Roles.All);

        app.MapPost("/api/v1/customer-scans", async (Guid? customerId, Guid? productId, string? title, HttpRequest request, MemberContext member,
                CustomerScanService scans, CancellationToken ct) =>
            {
                if (customerId is null)
                {
                    return Problems.Validation("customerId", "Say which customer the list comes from.");
                }

                if (request.ContentType?.Split(';')[0].Trim().ToLowerInvariant() != "application/octet-stream")
                {
                    return TypedResults.Problem(statusCode: 415, title: "Unsupported media type", detail: "Send the file, or the text, as application/octet-stream.");
                }

                if (await SbomEndpoints.ReadAsync(request.Body, limit, ct) is not { } document)
                {
                    return TypedResults.Problem(statusCode: 413, title: "Payload too large", detail: $"A customer's list can be at most {limit} bytes.");
                }

                var result = await scans.ReceiveAsync(customerId.Value, productId, title, document.ToArray(), member.UserId, ct);
                return result.Error switch
                {
                    CustomerScanError.None => TypedResults.Created($"/api/v1/customer-scans/{result.Id}", new ScanCreatedDto(result.Id!.Value)),
                    CustomerScanError.UnknownCustomer => Problems.Validation("customerId", "No such customer."),
                    CustomerScanError.UnknownProduct => Problems.Validation("productId", "No such product."),
                    _ => Problems.Validation("file", result.Code!),
                };
            })
            .WithName("AddCustomerScan").WithTags("Customer scans").RequireTenant(Writers)
            .WithMetadata(new RequestSizeLimitAttribute(limit + 1));

        app.MapGet("/api/v1/customer-scans/changes", async (CustomerScanService scans, CancellationToken ct) =>
                TypedResults.Ok(new ScanChangesDto(await scans.ChangesAsync(ct))))
            .WithName("ListCustomerScanChanges").WithTags("Customer scans").RequireTenant(Roles.All);

        app.MapGet("/api/v1/customer-scans/{scanId:guid}", async (Guid scanId, CustomerScanService scans, CancellationToken ct) =>
                await scans.FindAsync(scanId, ct) is { } scan ? TypedResults.Ok(ToDto(scan)) : Problems.NotFound())
            .WithName("GetCustomerScan").WithTags("Customer scans").RequireTenant(Roles.All);

        app.MapDelete("/api/v1/customer-scans/{scanId:guid}", async (Guid scanId, CustomerScanService scans, CancellationToken ct) =>
                await scans.DeleteAsync(scanId, ct) switch
                {
                    CustomerScanError.None => TypedResults.NoContent(),
                    CustomerScanError.Answered => Problems.Conflict("answered", "A reply was made from this list, so it stays on record."),
                    _ => Problems.NotFound(),
                })
            .WithName("DeleteCustomerScan").WithTags("Customer scans").RequireTenant(Writers);

        app.MapPut("/api/v1/customer-scans/{scanId:guid}/notes", async (Guid scanId, NoteBody body, CustomerScanService scans, CancellationToken ct) =>
                await scans.NoteAsync(scanId, body.Row ?? 0, body.Text, ct) switch
                {
                    CustomerScanError.None => TypedResults.NoContent(),
                    CustomerScanError.UnknownRow => Problems.Validation("row", "No such row in this list."),
                    CustomerScanError.NoteTooLong => Problems.Validation("text", $"Plain text of at most {CustomerScan.MaxNoteLength} characters."),
                    _ => Problems.NotFound(),
                })
            .WithName("SetCustomerScanNote").WithTags("Customer scans").RequireTenant(Writers);

        app.MapPost("/api/v1/customer-scans/{scanId:guid}/replies", async (Guid scanId, MemberContext member, CustomerScanService scans, CancellationToken ct) =>
                await scans.ReplyAsync(scanId, member.UserId, ct) is { } reply ? TypedResults.Ok(ToDto(reply)) : Problems.NotFound())
            .WithName("ReplyToCustomerScan").WithTags("Customer scans").RequireTenant(Writers);

        app.MapGet("/api/v1/customer-scan-replies/{replyId:guid}/document", async (Guid replyId, string? format, string? lang, HttpContext http, CustomerScanService scans,
                CancellationToken ct) =>
            {
                if (format is not ("xlsx" or "html"))
                {
                    return Problems.Validation("format", "One of xlsx, html.");
                }

                if (ReportWords.Parse(lang) is not { } language)
                {
                    return Problems.Validation("lang", "One of en, pl.");
                }

                if (await scans.DocumentAsync(replyId, format == "xlsx", language, ct) is not { } file)
                {
                    return Problems.NotFound();
                }

                if (format == "html")
                {
                    http.Response.Headers.ContentSecurityPolicy = ReportEndpoints.HtmlPolicy;
                }

                return TypedResults.File(file.Content, file.MediaType, file.FileName);
            })
            .WithName("DownloadCustomerScanReply").WithTags("Customer scans").RequireTenant(Roles.All);

        return app;
    }

    private static ScanDto ToDto(CustomerScanView v)
    {
        var changed = v.Changed.ToDictionary(c => c.Number, c => c.Before);
        return new(v.Scan.Id, v.Scan.Title, new(v.Scan.CustomerId, v.CustomerName), v.Scan.ProductId is { } product ? new(product, v.ProductName!) : null,
            SnakeEnumPublic.ToWire(v.Scan.Format), v.Scan.Scanner, v.Scan.ScannedAt, v.Scan.SkippedRows, v.Scan.CreatedAt, v.Answers.Installations, v.Answers.AsOf,
            [.. v.Answers.Rows.Select(r => new ScanRowDto(r.Row.Number, r.Row.Ids, r.Row.Component, r.Row.Version, r.Row.Severity, r.Row.Count, SnakeEnumPublic.ToWire(r.Kind),
                r.Reason, r.Confirmed, new(r.En, r.Pl), r.Vulnerability, r.KnownAs, [.. r.Releases.Select(x => new NamedDto(x.Id, x.Name))],
                [.. r.Targets.Select(x => new NamedDto(x.Id, x.Name))], [.. r.Installations.Select(x => new NamedDto(x.Id, x.ExternalId))], r.AssessmentReason, r.Note,
                changed.GetValueOrDefault(r.Row.Number)))],
            [.. v.Answers.Updates.Select(u => new ScanUpdateDto(new(u.Release.Id, u.Release.Name), u.Closes, u.Affected))], [.. v.Replies.Select(ToDto)]);
    }

    private static ScanReplyDto ToDto(CustomerScanReplyView r) => new(r.Id, r.Number, r.CreatedAt, r.CreatedByName);
}
