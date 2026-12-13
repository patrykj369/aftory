// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0

using System.Buffers.Binary;
using System.Text;

namespace Aftory.Infrastructure.Reports;

/// <summary>
/// The parts of a TrueType (glyf) font a PDF needs (PSCP-084): character to glyph mapping, advance widths, vertical
/// metrics, and a subset that keeps only the glyphs a document uses. Reads the vendored Inter files; not a general
/// font engine (no shaping, no kerning, no ligatures).
/// </summary>
public sealed class TrueTypeFont
{
    private readonly byte[] data;
    private readonly Dictionary<string, (int Offset, int Length)> tables = new(StringComparer.Ordinal);
    private readonly Dictionary<int, ushort> cmap = [];
    private readonly ushort[] advances;
    private readonly int[] loca;

    public string Name { get; }
    public int UnitsPerEm { get; }
    public int Ascender { get; }
    public int Descender { get; }
    public int NumGlyphs { get; }
    public (int XMin, int YMin, int XMax, int YMax) Box { get; }
    public int CapHeight { get; }

    public TrueTypeFont(byte[] font, string name)
    {
        data = font;
        Name = name;
        var count = U16(4);
        for (var i = 0; i < count; i++)
        {
            var at = 12 + (16 * i);
            tables[Encoding.ASCII.GetString(data, at, 4)] = ((int)U32(at + 8), (int)U32(at + 12));
        }

        var head = Table("head");
        UnitsPerEm = U16(head + 18);
        Box = (S16(head + 36), S16(head + 38), S16(head + 40), S16(head + 42));
        var longLoca = S16(head + 50) == 1;
        var hhea = Table("hhea");
        Ascender = S16(hhea + 4);
        Descender = S16(hhea + 6);
        var metrics = U16(hhea + 34);
        NumGlyphs = U16(Table("maxp") + 4);
        var os2 = Table("OS/2");
        CapHeight = U16(os2) >= 2 ? S16(os2 + 88) : Ascender;

        var hmtx = Table("hmtx");
        advances = new ushort[NumGlyphs];
        for (var g = 0; g < NumGlyphs; g++)
        {
            advances[g] = U16(hmtx + (4 * Math.Min(g, metrics - 1)));
        }

        var locaAt = Table("loca");
        loca = new int[NumGlyphs + 1];
        for (var g = 0; g <= NumGlyphs; g++)
        {
            loca[g] = longLoca ? (int)U32(locaAt + (4 * g)) : U16(locaAt + (2 * g)) * 2;
        }

        ReadCmap();
    }

    public static TrueTypeFont FromResource(string logicalName, string name)
    {
        using var stream = typeof(TrueTypeFont).Assembly.GetManifestResourceStream(logicalName)
            ?? throw new InvalidOperationException($"Font resource {logicalName} is missing.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return new TrueTypeFont(copy.ToArray(), name);
    }

    /// <summary>The glyph for a Unicode scalar, or 0 (.notdef) when the font has none.</summary>
    public ushort Glyph(int codePoint) => cmap.GetValueOrDefault(codePoint);

    /// <summary>Advance width in font units.</summary>
    public int Advance(ushort glyph) => advances[glyph];

    /// <summary>Width of a text at a size in points, without kerning.</summary>
    public double Width(string text, double size)
    {
        var units = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            units += advances[Glyph(rune.Value)];
        }

        return units * size / UnitsPerEm;
    }

    /// <summary>
    /// A valid TrueType file with the same glyph numbering but outlines only for <paramref name="used"/> (and the glyphs
    /// composite glyphs build on). Layout tables the PDF does not read are dropped.
    /// </summary>
    public byte[] Subset(IEnumerable<ushort> used)
    {
        var keep = new HashSet<int> { 0 };
        var pending = new Stack<int>(used.Select(g => (int)g));
        var glyf = Table("glyf");
        while (pending.TryPop(out var g))
        {
            if (g >= NumGlyphs || !keep.Add(g) && g != 0)
            {
                continue;
            }

            var start = glyf + loca[g];
            if (loca[g + 1] > loca[g] && S16(start) < 0)
            {
                // Composite glyph: flags, component glyph index, then arguments and an optional transform.
                var at = start + 10;
                while (true)
                {
                    var flags = U16(at);
                    pending.Push(U16(at + 2));
                    at += 4 + ((flags & 0x0001) != 0 ? 4 : 2);
                    at += (flags & 0x0008) != 0 ? 2 : (flags & 0x0040) != 0 ? 4 : (flags & 0x0080) != 0 ? 8 : 0;
                    if ((flags & 0x0020) == 0)
                    {
                        break;
                    }
                }
            }
        }

        using var newGlyf = new MemoryStream();
        var newLoca = new byte[(NumGlyphs + 1) * 4];
        for (var g = 0; g < NumGlyphs; g++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(newLoca.AsSpan(g * 4), (uint)newGlyf.Length);
            if (keep.Contains(g) && loca[g + 1] > loca[g])
            {
                newGlyf.Write(data, glyf + loca[g], loca[g + 1] - loca[g]);
                while (newGlyf.Length % 4 != 0)
                {
                    newGlyf.WriteByte(0);
                }
            }
        }

        BinaryPrimitives.WriteUInt32BigEndian(newLoca.AsSpan(NumGlyphs * 4), (uint)newGlyf.Length);
        var head = Slice("head");
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(8), 0); // checkSumAdjustment: not used by PDF readers
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(50), 1); // long loca

        var output = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["cmap"] = Slice("cmap"),
            ["glyf"] = newGlyf.ToArray(),
            ["head"] = head,
            ["hhea"] = Slice("hhea"),
            ["hmtx"] = Slice("hmtx"),
            ["loca"] = newLoca,
            ["maxp"] = Slice("maxp"),
            ["OS/2"] = Slice("OS/2"),
        };
        foreach (var hinting in new[] { "cvt ", "fpgm", "prep" })
        {
            if (tables.ContainsKey(hinting))
            {
                output[hinting] = Slice(hinting);
            }
        }

        return Assemble(output);
    }

    private static byte[] Assemble(SortedDictionary<string, byte[]> output)
    {
        var count = output.Count;
        var pow = 1;
        var log = 0;
        while (pow * 2 <= count)
        {
            pow *= 2;
            log++;
        }

        using var file = new MemoryStream();
        var header = new byte[12 + (16 * count)];
        BinaryPrimitives.WriteUInt32BigEndian(header, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(4), (ushort)count);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(6), (ushort)(pow * 16));
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(8), (ushort)log);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(10), (ushort)((count * 16) - (pow * 16)));
        var offset = header.Length;
        var i = 0;
        foreach (var (tag, bytes) in output)
        {
            var at = 12 + (16 * i++);
            Encoding.ASCII.GetBytes(tag, header.AsSpan(at, 4));
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(at + 4), Checksum(bytes));
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(at + 8), (uint)offset);
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(at + 12), (uint)bytes.Length);
            offset += (bytes.Length + 3) & ~3;
        }

        file.Write(header);
        foreach (var bytes in output.Values)
        {
            file.Write(bytes);
            for (var pad = bytes.Length; pad % 4 != 0; pad++)
            {
                file.WriteByte(0);
            }
        }

        return file.ToArray();
    }

    private static uint Checksum(byte[] bytes)
    {
        uint sum = 0;
        for (var at = 0; at < bytes.Length; at += 4)
        {
            uint word = 0;
            for (var k = 0; k < 4; k++)
            {
                word = (word << 8) | (at + k < bytes.Length ? bytes[at + k] : 0u);
            }

            sum = unchecked(sum + word);
        }

        return sum;
    }

    private void ReadCmap()
    {
        var cmapAt = Table("cmap");
        var count = U16(cmapAt + 2);
        int? best = null;
        var bestFormat = 0;
        for (var i = 0; i < count; i++)
        {
            var record = cmapAt + 4 + (8 * i);
            var platform = U16(record);
            var encoding = U16(record + 2);
            var sub = cmapAt + (int)U32(record + 4);
            var format = U16(sub);
            if (platform == 3 && encoding == 10 && format == 12 || platform == 0 && format == 12)
            {
                best = sub;
                bestFormat = 12;
                break;
            }

            if ((platform == 3 && encoding == 1 || platform == 0) && format == 4 && bestFormat != 12)
            {
                best = sub;
                bestFormat = 4;
            }
        }

        if (best is not { } table)
        {
            throw new InvalidOperationException($"{Name} has no Unicode cmap.");
        }

        if (bestFormat == 12)
        {
            var groups = (int)U32(table + 12);
            for (var g = 0; g < groups; g++)
            {
                var at = table + 16 + (12 * g);
                var first = (int)U32(at);
                var last = (int)U32(at + 4);
                var glyph = (int)U32(at + 8);
                for (var c = first; c <= last && c - first < 0x10000; c++)
                {
                    cmap[c] = (ushort)(glyph + c - first);
                }
            }

            return;
        }

        var segments = U16(table + 6) / 2;
        var ends = table + 14;
        var starts = ends + (2 * segments) + 2;
        var deltas = starts + (2 * segments);
        var ranges = deltas + (2 * segments);
        for (var s = 0; s < segments; s++)
        {
            int end = U16(ends + (2 * s)), start = U16(starts + (2 * s)), delta = S16(deltas + (2 * s)), range = U16(ranges + (2 * s));
            for (var c = start; c <= end && c != 0xFFFF; c++)
            {
                int glyph;
                if (range == 0)
                {
                    glyph = (c + delta) & 0xFFFF;
                }
                else
                {
                    var at = ranges + (2 * s) + range + (2 * (c - start));
                    glyph = U16(at);
                    glyph = glyph == 0 ? 0 : (glyph + delta) & 0xFFFF;
                }

                if (glyph != 0)
                {
                    cmap[c] = (ushort)glyph;
                }
            }
        }
    }

    private int Table(string tag) => tables.TryGetValue(tag, out var t) ? t.Offset : throw new InvalidOperationException($"{Name} has no {tag} table.");

    private byte[] Slice(string tag) => data.AsSpan(tables[tag].Offset, tables[tag].Length).ToArray();

    private ushort U16(int at) => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at));

    private short S16(int at) => BinaryPrimitives.ReadInt16BigEndian(data.AsSpan(at));

    private uint U32(int at) => BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(at));
}
