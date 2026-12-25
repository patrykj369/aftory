// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Globalization;

namespace Aftory.Domain.Advisories;

/// <summary>
/// The version order of Maven (PSCP-152, docs/68 §3): numbers, known words (alpha, beta, milestone, rc, snapshot, the release
/// itself, sp), then any other word. "-" and a change between digits and letters open a lower level than ".". The rules are
/// those of the "Version Order Specification" in the POM reference, checked against Maven 3.9 (lab/fixtures/versions). Text
/// that does not start with a digit, has other characters or a number longer than 18 digits is not a version here: the
/// caller then says "cannot decide".
/// </summary>
internal sealed class MavenVersion : IComparable<MavenVersion>
{
    private readonly Level _root;

    private MavenVersion(Level root) => _root = root;

    public static MavenVersion? Parse(string text)
    {
        var t = text.Trim().ToLowerInvariant();
        if (t.Length is 0 or > 100 || !char.IsAsciiDigit(t[0]) || !t.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '+'))
        {
            return null;
        }

        var levels = new List<Level> { new() };
        var from = 0;
        for (var i = 0; i <= t.Length; i++)
        {
            var separator = i == t.Length || t[i] is '.' or '-';
            if (!separator && (i == from || char.IsAsciiDigit(t[i]) == char.IsAsciiDigit(t[i - 1])))
            {
                continue;
            }

            if (i == from)
            {
                if (i == t.Length)
                {
                    break;
                }

                levels[^1].Items.Add(new Number(0)); // nothing between two separators
            }
            else if (char.IsAsciiDigit(t[from]))
            {
                if (!long.TryParse(t.AsSpan(from, i - from), NumberStyles.None, CultureInfo.InvariantCulture, out var n) || i - from > 18)
                {
                    return null;
                }

                levels[^1].Items.Add(new Number(n));
            }
            else
            {
                // A word at the end or before a number counts as if "-" stood before it: 1.0.rc1 is 1.0-rc1.
                if ((!separator || i == t.Length) && levels[^1].Items.Count > 0)
                {
                    Open();
                }

                levels[^1].Items.Add(new Word(t[from..i], beforeNumber: !separator));
            }

            if (i < t.Length && t[i] != '.')
            {
                Open();
            }

            from = separator ? i + 1 : i;
        }

        for (var i = levels.Count - 1; i >= 0; i--)
        {
            levels[i].Trim();
        }

        return new(levels[0]);

        void Open()
        {
            var level = new Level();
            levels[^1].Items.Add(level);
            levels.Add(level);
        }
    }

    public int CompareTo(MavenVersion? other) => other is null ? 1 : Math.Sign(_root.Against(other._root));

    /// <summary>Ranked by kind where the kinds differ: a word, then a lower level, then a number.</summary>
    private abstract class Item
    {
        public abstract bool Empty { get; }

        /// <summary>Null stands for the place where the shorter version has ended.</summary>
        public abstract int Against(Item? other);
    }

    private sealed class Number(long value) : Item
    {
        public override bool Empty => value == 0;

        private long Value => value;

        public override int Against(Item? other) => other switch
        {
            null => value == 0 ? 0 : 1,
            Number n => value.CompareTo(n.Value),
            _ => 1,
        };
    }

    private sealed class Word : Item
    {
        private const int Release = 5;
        private static readonly string[] Known = ["alpha", "beta", "milestone", "rc", "snapshot", "", "sp"];

        private readonly string _text;
        private readonly int _rank;

        public Word(string text, bool beforeNumber)
        {
            _text = text switch
            {
                "a" when beforeNumber => "alpha",
                "b" when beforeNumber => "beta",
                "m" when beforeNumber => "milestone",
                "cr" => "rc",
                "ga" or "final" or "release" => "",
                _ => text,
            };
            var known = Array.IndexOf(Known, _text);
            _rank = known < 0 ? Known.Length : known;
        }

        public override bool Empty => _text.Length == 0;

        public override int Against(Item? other) => other switch
        {
            null => _rank.CompareTo(Release),
            Word w => _rank != w._rank ? _rank.CompareTo(w._rank) : string.CompareOrdinal(_text, w._text),
            _ => -1,
        };
    }

    private sealed class Level : Item
    {
        public List<Item> Items { get; } = [];

        public override bool Empty => Items.Count == 0;

        /// <summary>Drops the endings that mean nothing, also before a lower level: 1.0.0 is 1, and 1.0-rc is 1-rc.</summary>
        public void Trim()
        {
            for (var i = Items.Count - 1; i >= 0; i--)
            {
                if (Items[i].Empty)
                {
                    Items.RemoveAt(i);
                }
                else if (Items[i] is not Level)
                {
                    break;
                }
            }
        }

        public override int Against(Item? other)
        {
            switch (other)
            {
                case null:
                    return Items.Select(i => i.Against(null)).FirstOrDefault(c => c != 0);
                case Number:
                    return -1;
                case Level level:
                    for (var i = 0; i < Math.Max(Items.Count, level.Items.Count); i++)
                    {
                        var c = i < Items.Count ? Items[i].Against(i < level.Items.Count ? level.Items[i] : null) : -level.Items[i].Against(null);
                        if (c != 0)
                        {
                            return c;
                        }
                    }

                    return 0;
                default:
                    return 1;
            }
        }
    }
}
