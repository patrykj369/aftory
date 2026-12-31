// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;
using Aftory.Infrastructure.Platform;

namespace Aftory.Api.Http;

/// <summary>Revisions on the wire: <c>ETag "3"</c> with a record, <c>If-Match</c> with a change of it, 412 when somebody was faster.</summary>
internal static class Revisions
{
    public static void Tag(HttpResponse response, int revision) => response.Headers.ETag = $"\"{revision.ToString(CultureInfo.InvariantCulture)}\"";

    /// <summary>The revision number from If-Match: "3", W/"3" or 3. Null when the header is missing or not a revision.</summary>
    public static int? IfMatch(HttpRequest request)
    {
        var value = request.Headers.IfMatch.ToString().Trim();
        if (value.StartsWith("W/", StringComparison.Ordinal))
        {
            value = value[2..];
        }

        return int.TryParse(value.Trim('"'), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    public static IResult Required() => TypedResults.Problem(statusCode: 428, title: "Precondition required",
        detail: "Send If-Match with the latest revision you have seen (\"0\" when there is none yet), so two people cannot overwrite each other.");

    /// <summary>The answer to a change: what <paramref name="done"/> makes of the record, or why nothing changed.</summary>
    public static IResult Answer<T>(HttpResponse response, Change<T> change, Func<T, IResult> done)
    {
        switch (change.Outcome)
        {
            case ChangeOutcome.Done:
                return done(change.Value!);
            case ChangeOutcome.NotFound:
                return Problems.NotFound();
            case ChangeOutcome.Invalid:
                return TypedResults.ValidationProblem(change.Errors!.ToDictionary(e => e.Key, e => new[] { e.Value }));
            case ChangeOutcome.Stale:
                Tag(response, change.Revision);
                return TypedResults.Problem(statusCode: 412, title: "Precondition failed",
                    detail: $"Somebody changed it meanwhile; the latest revision is {change.Revision.ToString(CultureInfo.InvariantCulture)}. Reload it and write your change on top.");
            default:
                return change.Code is { } code ? Problems.Conflict(code, change.Problem!) : Problems.Conflict(change.Problem!);
        }
    }
}
