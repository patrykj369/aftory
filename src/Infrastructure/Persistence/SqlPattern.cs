// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

namespace Aftory.Infrastructure.Persistence;

/// <summary>
/// Patterns for ILIKE made of what a person typed: the wildcards of SQL stand for themselves. They mean that only together
/// with <see cref="Escape"/>, because EF Core turns escaping off when a query does not name the character.
/// </summary>
internal static class SqlPattern
{
    // Latin letters with accents and the plain letter of each, by position: the letters of Polish and its neighbours.
    internal const string Accented = "ÀÁÂÃÄÅÇÈÉÊËÌÍÎÏÑÒÓÔÕÖÙÚÛÜÝàáâãäåçèéêëìíîïñòóôõöùúûüýÿĀāĂăĄąĆćĈĉĊċČčĎďĒēĔĕĖėĘęĚěĜĝĞğĠġĢģĤĥĨĩĪīĬĭĮįİĴĵĶķĹĺĻļĽľŃńŅņŇňŌōŎŏŐőŔŕŖŗŘřŚśŜŝŞşŠšŢţŤťŨũŪūŬŭŮůŰűŲųŴŵŶŷŸŹźŻżŽžŁłØøĐđ";
    internal const string Unaccented = "AAAAAACEEEEIIIINOOOOOUUUUYaaaaaaceeeeiiiinooooouuuuyyAaAaAaCcCcCcCcDdEeEeEeEeEeGgGgGgGgHhIiIiIiIiIJjKkLlLlLlNnNnNnOoOoOoRrRrRrSsSsSsSsTtTtUuUuUuUuUuUuWwYyYZzZzZzLlOoDd";

    public const string Escape = "\\";

    /// <summary>The whole text, whatever its case.</summary>
    public static string Exactly(string text) => Holding(text)[1..^1];

    public static string Holding(string text) => $"%{Starting(text)}";

    public static string Starting(string text) => $"{text.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";

    /// <summary>
    /// The text without accents, so that "swierk" finds "Świerk". In a query it is translate() of PostgreSQL (AftoryDbContext),
    /// which needs no extension; here it is the same for what the person typed.
    /// </summary>
    public static string Plain(string text) => string.Concat(text.Normalize().Select(c => Accented.IndexOf(c, StringComparison.Ordinal) is >= 0 and var i ? Unaccented[i] : c));
}
