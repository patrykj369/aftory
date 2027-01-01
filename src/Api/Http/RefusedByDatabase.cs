// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Aftory.Api.Http;

/// <summary>
/// The last net for what only the database sees (PSCP-194): two people changing one thing at the same moment get a conflict
/// to repeat, and text with a zero character, which PostgreSQL cannot keep, is the caller's mistake. Neither is a failure of
/// the server. Everything else stays a 500.
/// </summary>
internal sealed partial class RefusedByDatabase(ILogger<RefusedByDatabase> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        var cause = exception;
        while (cause is not null and not PostgresException and not DbUpdateConcurrencyException)
        {
            cause = cause.InnerException;
        }

        var refused = cause as PostgresException;
        IResult? answer = refused?.SqlState switch
        {
            PostgresErrorCodes.CharacterNotInRepertoire or PostgresErrorCodes.UntranslatableCharacter =>
                Problems.BadRequest("The text holds a character that cannot be stored. Remove it and try again."),
            PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected or PostgresErrorCodes.UniqueViolation =>
                Conflict(),
            _ => cause is DbUpdateConcurrencyException ? Conflict() : null,
        };
        if (answer is null)
        {
            return false;
        }

        // No values: the text of the refusal can hold what the person wrote.
        Refused(logger, context.Request.Method, (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText, refused?.SqlState, refused?.ConstraintName);
        await answer.ExecuteAsync(context);
        return true;
    }

    private static IResult Conflict() => Problems.Conflict("The same thing was changed at the same moment. Load it again and repeat your change.");

    [LoggerMessage(Level = LogLevel.Warning, Message = "The database refused {Method} {Route}: {SqlState} {Constraint}")]
    private static partial void Refused(ILogger logger, string method, string? route, string? sqlState, string? constraint);
}
