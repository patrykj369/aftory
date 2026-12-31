// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Infrastructure.Platform;

public enum ChangeOutcome
{
    Done = 1,
    NotFound,
    /// <summary>The input breaks a rule; every broken field is named.</summary>
    Invalid,
    /// <summary>The person saw an older revision than the latest one.</summary>
    Stale,
    /// <summary>The input is right, the present state does not allow it.</summary>
    Conflict,
}

/// <summary>What became of a person's change to a record with revisions.</summary>
/// <param name="Outcome">What happened.</param>
/// <param name="Value">The record as it stands after the change.</param>
/// <param name="Revision">Stale: the latest revision.</param>
/// <param name="Problem">Conflict: why, in a sentence a person reads.</param>
/// <param name="Errors">Invalid: a message per field.</param>
/// <param name="Code">Conflict: a stable name of the reason, when a client explains it in its own words.</param>
public sealed record Change<T>(ChangeOutcome Outcome, T? Value = default, int Revision = 0, string? Problem = null,
    IReadOnlyDictionary<string, string>? Errors = null, string? Code = null);

/// <summary>Short ways to build a <see cref="Change{T}"/>.</summary>
public static class Change
{
    public static Change<T> Done<T>(T value) => new(ChangeOutcome.Done, value);

    public static Change<T> NotFound<T>() => new(ChangeOutcome.NotFound);

    public static Change<T> Invalid<T>(IReadOnlyDictionary<string, string> errors) => new(ChangeOutcome.Invalid, Errors: errors);

    public static Change<T> Invalid<T>(string field, string message) => Invalid<T>(new Dictionary<string, string> { [field] = message });

    public static Change<T> Stale<T>(int latest) => new(ChangeOutcome.Stale, Revision: latest);

    public static Change<T> Conflict<T>(string problem, string? code = null) => new(ChangeOutcome.Conflict, Problem: problem, Code: code);

    /// <summary>The same refusal for a caller that answers with another record.</summary>
    public static Change<TTo> As<TFrom, TTo>(this Change<TFrom> change) =>
        new(change.Outcome, default, change.Revision, change.Problem, change.Errors, change.Code);
}
