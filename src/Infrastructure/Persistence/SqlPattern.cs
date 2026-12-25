// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Infrastructure.Persistence;

/// <summary>
/// Patterns for ILIKE made of what a person typed: the wildcards of SQL stand for themselves. They mean that only together
/// with <see cref="Escape"/>, because EF Core turns escaping off when a query does not name the character.
/// </summary>
internal static class SqlPattern
{
    public const string Escape = "\\";

    /// <summary>The whole text, whatever its case.</summary>
    public static string Exactly(string text) => Holding(text)[1..^1];

    public static string Holding(string text) => $"%{Starting(text)}";

    public static string Starting(string text) => $"{text.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";
}
