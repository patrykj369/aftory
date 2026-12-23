// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Text.Json.Serialization;
using Aftory.Api.Auth;
using Aftory.Api.Http;
using Aftory.Domain.Identity;
using Aftory.Infrastructure.Licensing;
using Aftory.Infrastructure.Persistence.Configurations;

namespace Aftory.Api.Endpoints;

/// <summary>
/// The licence of this instance (PSCP-113, docs/91): administrators read it, paste a key, switch the renewal and declare
/// non-commercial use. It covers every organisation in the instance; the answer holds one total and nothing about others.
/// </summary>
internal static class LicenseEndpoints
{
    private static readonly Role[] Admins = [Role.Administrator];

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record LicenseKeyInput(string? Key, bool? ReplaceOther);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record LicenseUpdate(bool? RenewalOn, bool? NonCommercial);

    public sealed record LicenseKeyDto(string Number, string Company, int Installations, DateOnly ValidUntil, bool Expired, DateTimeOffset AddedAt, string Source);

    public sealed record LicenseRenewalDto(bool Available, bool On, DateTimeOffset? TriedAt, string? Outcome);

    public sealed record LicenseDto(string Status, int? Limit, int ActiveInstallations, DateTimeOffset? OverSince, DateTimeOffset? BlocksAt,
        DateTimeOffset? NonCommercialAt, LicenseKeyDto? Key, LicenseRenewalDto Renewal);

    public static IEndpointRouteBuilder MapLicenseEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/license", async (Licenses licenses, CancellationToken ct) => TypedResults.Ok(ToDto(await licenses.ViewAsync(ct))))
            .WithName("GetLicense").WithTags("System").RequireTenant(Admins);

        app.MapPut("/api/v1/license/key", async (LicenseKeyInput input, MemberContext member, Licenses licenses, CancellationToken ct) =>
            {
                if (string.IsNullOrWhiteSpace(input.Key))
                {
                    return Problems.Validation("key", "Required.");
                }

                var (outcome, terms) = await licenses.AddKeyAsync(input.Key, input.ReplaceOther ?? false, member.TenantId, member.UserId, ct);
                return outcome switch
                {
                    LicenseKeyOutcome.Accepted or LicenseKeyOutcome.Unchanged => TypedResults.Ok(ToDto(await licenses.ViewAsync(ct))),
                    LicenseKeyOutcome.Expired => Problems.Conflict("license_expired", $"This key was valid until {terms!.ValidUntil:yyyy-MM-dd}."),
                    LicenseKeyOutcome.Older => Problems.Conflict("license_older", "A newer key of this licence is already in force."),
                    LicenseKeyOutcome.OtherLicense => Problems.Conflict("license_other",
                        $"This key belongs to another licence, issued to {terms!.Company}. Confirm that it replaces the current one."),
                    LicenseKeyOutcome.CannotCheck => Problems.Conflict("license_unchecked", "This version of Aftory cannot check licence keys, so it limits nothing."),
                    _ => TypedResults.Problem(statusCode: 400, title: "Invalid licence key",
                        detail: "This is not a licence key for Aftory, or it was changed on the way. Copy the whole key again.",
                        extensions: new Dictionary<string, object?> { ["code"] = "license_invalid" }),
                };
            })
            .WithName("SetLicenseKey").WithTags("System").RequireTenant(Admins);

        app.MapPatch("/api/v1/license", async (LicenseUpdate input, MemberContext member, Licenses licenses, CancellationToken ct) =>
            {
                if (input.NonCommercial is { } declared && !await licenses.SetNonCommercialAsync(declared, member.TenantId, member.UserId, ct))
                {
                    return Problems.Conflict("license_active", "A licence is in force. Non-commercial use can be declared after it ends.");
                }

                if (input.RenewalOn is { } on)
                {
                    await licenses.SetRenewalAsync(on, member.TenantId, ct);
                }

                return TypedResults.Ok(ToDto(await licenses.ViewAsync(ct)));
            })
            .WithName("UpdateLicense").WithTags("System").RequireTenant(Admins);

        return app;
    }

    private static LicenseDto ToDto(LicenseView v) => new(SnakeEnumPublic.ToWire(v.Standing.Status), v.Standing.Limit, v.Standing.Active, v.Standing.OverSince,
        v.Standing.BlocksAt, v.NonCommercialAt,
        v.Terms is { } t ? new(t.Number, t.Company, t.Installations, t.ValidUntil, v.Standing.Expired, v.AddedAt!.Value, SnakeEnumPublic.ToWire(v.Source!.Value)) : null,
        new(v.RenewalAvailable, v.RenewalOn, v.RenewalTriedAt, v.RenewalOutcome is { } o ? SnakeEnumPublic.ToWire(o) : null));
}
