// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Domain.Findings;

/// <summary>What installations are asked about: the evidence is the same, only the decisions about releases differ (ADR-047).</summary>
public enum SubjectKind
{
    Vulnerability = 1,
    KnownIssue = 2,
}

/// <summary>One vulnerability or one known issue.</summary>
public readonly record struct Subject(SubjectKind Kind, Guid Id)
{
    public static Subject Vulnerability(Guid id) => new(SubjectKind.Vulnerability, id);

    public static Subject KnownIssue(Guid id) => new(SubjectKind.KnownIssue, id);
}
