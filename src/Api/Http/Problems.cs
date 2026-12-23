// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Api.Http;

/// <summary>RFC 9457 responses; correlationId is added by the global ProblemDetails customisation.</summary>
internal static class Problems
{
    // Same body for "missing" and "belongs to another tenant" (FR-001): nothing to enumerate.
    public static IResult NotFound() => TypedResults.Problem(statusCode: 404, title: "Not found");

    public static IResult Forbidden(string detail) => TypedResults.Problem(statusCode: 403, title: "Forbidden", detail: detail);

    public static IResult BadRequest(string detail) => TypedResults.Problem(statusCode: 400, title: "Bad request", detail: detail);

    public static IResult Conflict(string detail) => TypedResults.Problem(statusCode: 409, title: "Conflict", detail: detail);

    /// <summary>A conflict with a stable code, for a client that explains it in its own words.</summary>
    public static IResult Conflict(string code, string detail) =>
        TypedResults.Problem(statusCode: 409, title: "Conflict", detail: detail, extensions: new Dictionary<string, object?> { ["code"] = code });

    public static IResult Validation(string field, string message) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });
}
