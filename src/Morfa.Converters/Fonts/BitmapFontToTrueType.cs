// Turns a Windows bitmap font into a TrueType font: every set pixel run becomes a rectangle contour, the cell
// widths become advances, and the standard tables (head, hhea, maxp, hmtx, cmap, name, post, OS/2, glyf, loca) are
// written so any font engine (Skia, Windows) accepts the result. The outlines are blocky by nature: the source is a
// bitmap.

using System.Buffers.Binary;
using System.Text;

namespace Morfa.Converters.Fonts;

internal static class BitmapFontToTrueType
{
    /// <summary>Em size of the outlines; 2048 keeps pixel edges at whole units for usual sizes.</summary>
    private const int UnitsPerEm = 2048;

    public static SfntFont Build(FonFile.BitmapFont bitmap, string family, string style)
    {
        var scale = UnitsPerEm / (double)Math.Max(1, bitmap.PixelHeight);
        var ascent = (int)Math.Round(bitmap.Ascent * scale);
        var descent = (int)Math.Round((bitmap.PixelHeight - bitmap.Ascent) * scale);

        var glyphs = new List<TrueTypeGlyph>();
        var advances = new List<int>();
        // .notdef: an empty glyph with the average advance.
        var average = (int)Math.Round(bitmap.Widths.Average() * scale);
        glyphs.Add(new TrueTypeGlyph());
        advances.Add(Math.Max(1, average));
        var mapping = new List<(int Code, int Glyph)>();
        for (var code = bitmap.FirstChar; code <= bitmap.LastChar; code++)
        {
            var glyph = FromBitmap(bitmap, code, scale, ascent);
            mapping.Add((code, glyphs.Count));
            glyphs.Add(glyph);
            advances.Add(Math.Max(1, (int)Math.Round(bitmap.WidthOf(code) * scale)));
        }

        var font = new SfntFont(SfntFont.TrueTypeFlavor);
        var glyf = new List<byte[]>();
        foreach (var glyph in glyphs)
            glyf.Add(glyph.Serialize());
        var loca = new List<uint>();
        var position = 0u;
        foreach (var data in glyf)
        {
            loca.Add(position);
            position += (uint)((data.Length + 3) & ~3);
        }
        loca.Add(position);
        var glyfData = new byte[position];
        var at = 0;
        foreach (var data in glyf)
        {
            data.CopyTo(glyfData, at);
            at += (data.Length + 3) & ~3;
        }
        font.Tables["glyf"] = glyfData;
        var locaWriter = new BigEndianWriter(loca.Count * 4);
        foreach (var offset in loca)
            locaWriter.U32(offset);
        font.Tables["loca"] = locaWriter.ToArray();

        var xMin = glyphs.Where(g => !g.IsComposite).Select(g => (int)g.XMin).DefaultIfEmpty(0).Min();
        var yMin = glyphs.Where(g => !g.IsComposite).Select(g => (int)g.YMin).DefaultIfEmpty(0).Min();
        var xMax = glyphs.Where(g => !g.IsComposite).Select(g => (int)g.XMax).DefaultIfEmpty(0).Max();
        var yMax = glyphs.Where(g => !g.IsComposite).Select(g => (int)g.YMax).DefaultIfEmpty(0).Max();

        font.Tables["head"] = Head(xMin, yMin, xMax, yMax);
        font.Tables["hhea"] = Hhea(ascent, descent, advances.Max(), xMin, xMax, glyphs.Count);
        font.Tables["maxp"] = Maxp(glyphs);
        font.Tables["hmtx"] = Hmtx(glyphs, advances);
        font.Tables["cmap"] = Cmap(mapping);
        font.Tables["name"] = Name(family, style);
        font.Tables["post"] = Post();
        font.Tables["OS/2"] = Os2(ascent, descent, mapping, xMax - xMin);
        return font;
    }

    /// <summary>A glyph from the character's bitmap: one rectangle contour per horizontal run of pixels.</summary>
    private static TrueTypeGlyph FromBitmap(FonFile.BitmapFont bitmap, int code, double scale, int ascent)
    {
        var width = bitmap.WidthOf(code);
        var contours = new List<List<GlyphPoint>>();
        for (var row = 0; row < bitmap.PixelHeight; row++)
        {
            var column = 0;
            while (column < width)
            {
                if (!bitmap.Pixel(code, column, row))
                {
                    column++;
                    continue;
                }
                var start = column;
                while (column < width && bitmap.Pixel(code, column, row))
                    column++;
                var left = (int)Math.Round(start * scale);
                var right = (int)Math.Round(column * scale);
                var top = (int)Math.Round(ascent - row * scale);
                var bottom = (int)Math.Round(ascent - (row + 1) * scale);
                if (right <= left || top <= bottom)
                    continue;
                // Clockwise in TrueType's y-up space keeps every rectangle filled with the non-zero rule.
                contours.Add(
                [
                    new GlyphPoint(left, bottom, true),
                    new GlyphPoint(left, top, true),
                    new GlyphPoint(right, top, true),
                    new GlyphPoint(right, bottom, true),
                ]);
            }
        }
        var glyph = new TrueTypeGlyph();
        if (contours.Count == 0)
            return glyph;
        var points = contours.SelectMany(c => c).ToList();
        var ends = new ushort[contours.Count];
        var count = 0;
        for (var i = 0; i < contours.Count; i++)
        {
            count += contours[i].Count;
            ends[i] = (ushort)(count - 1);
        }
        glyph.NumberOfContours = (short)contours.Count;
        glyph.EndPoints = ends;
        glyph.Points = points.ToArray();
        glyph.XMin = (short)points.Min(p => p.X);
        glyph.XMax = (short)points.Max(p => p.X);
        glyph.YMin = (short)points.Min(p => p.Y);
        glyph.YMax = (short)points.Max(p => p.Y);
        return glyph;
    }

    private static byte[] Head(int xMin, int yMin, int xMax, int yMax)
    {
        var w = new BigEndianWriter(54);
        w.U32(0x00010000); // version
        w.U32(0x00010000); // fontRevision
        w.U32(0);          // checkSumAdjustment, set by SfntFont.Write
        w.U32(0x5F0F3CF5); // magic
        w.U16(0x0003);     // flags: baseline at 0, left side bearing at 0
        w.U16(UnitsPerEm);
        w.Zeros(16);       // created and modified
        w.I16(xMin);
        w.I16(yMin);
        w.I16(xMax);
        w.I16(yMax);
        w.U16(0);          // macStyle
        w.U16(8);          // lowestRecPPEM
        w.I16(2);          // fontDirectionHint
        w.I16(1);          // indexToLocFormat: long offsets
        w.I16(0);          // glyphDataFormat
        return w.ToArray();
    }

    private static byte[] Hhea(int ascent, int descent, int advanceMax, int xMin, int xMax, int glyphCount)
    {
        var w = new BigEndianWriter(36);
        w.U32(0x00010000);
        w.I16(ascent);
        w.I16(-descent);
        w.I16(0);          // lineGap
        w.U16(advanceMax);
        w.I16(xMin);       // minLeftSideBearing
        w.I16(0);          // minRightSideBearing
        w.I16(xMax);       // xMaxExtent
        w.I16(1);          // caretSlopeRise
        w.I16(0);          // caretSlopeRun
        w.I16(0);          // caretOffset
        w.Zeros(8);        // reserved
        w.I16(0);          // metricDataFormat
        w.U16(glyphCount); // numberOfHMetrics
        return w.ToArray();
    }

    private static byte[] Maxp(List<TrueTypeGlyph> glyphs)
    {
        var w = new BigEndianWriter(32);
        w.U32(0x00010000);
        w.U16(glyphs.Count);
        w.U16(glyphs.Max(g => g.Points.Length));
        w.U16(glyphs.Max(g => g.EndPoints.Length));
        w.Zeros(24);
        return w.ToArray();
    }

    private static byte[] Hmtx(List<TrueTypeGlyph> glyphs, List<int> advances)
    {
        var w = new BigEndianWriter(glyphs.Count * 4);
        for (var i = 0; i < glyphs.Count; i++)
        {
            w.U16(advances[i]);
            w.I16(glyphs[i].IsComposite ? 0 : glyphs[i].XMin);
        }
        return w.ToArray();
    }

    /// <summary>A cmap with one Windows Unicode BMP subtable (format 4) per run of consecutive characters.</summary>
    private static byte[] Cmap(List<(int Code, int Glyph)> mapping)
    {
        var segments = new List<(int Start, int End, int Delta)>();
        foreach (var group in mapping.GroupBy(m => m.Glyph - m.Code)
                     .Select(g => (Delta: g.Key, Codes: g.Select(m => m.Code).Order().ToList())))
        {
            var start = group.Codes[0];
            var previous = start;
            foreach (var code in group.Codes.Skip(1))
            {
                if (code != previous + 1)
                {
                    segments.Add((start, previous, group.Delta));
                    start = code;
                }
                previous = code;
            }
            segments.Add((start, previous, group.Delta));
        }
        segments.Add((0xFFFF, 0xFFFF, 1));
        var count = segments.Count;
        var entrySelector = (int)Math.Floor(Math.Log2(count));
        var searchRange = 2 * (1 << entrySelector);
        var length = 16 + count * 8;
        var w = new BigEndianWriter(length);
        w.U16(4);              // format
        w.U16(length);
        w.U16(0);              // language
        w.U16(count * 2);      // segCountX2
        w.U16(searchRange);
        w.U16(entrySelector);
        w.U16(count * 2 - searchRange);
        foreach (var (_, end, _) in segments)
            w.U16(end);
        w.U16(0);              // reservedPad
        foreach (var (start, _, _) in segments)
            w.U16(start);
        foreach (var (_, _, delta) in segments)
            w.U16(delta & 0xFFFF);
        for (var i = 0; i < count; i++)
            w.U16(0);          // idRangeOffset
        var w2 = new BigEndianWriter(12 + w.Length);
        w2.U16(0);             // version
        w2.U16(1);             // one encoding record
        w2.U16(3);             // Windows
        w2.U16(1);             // Unicode BMP
        w2.U32(12);
        w2.Bytes(w.Written);
        return w2.ToArray();
    }

    private static byte[] Name(string family, string style)
    {
        var entries = new List<(int Id, string Text)>
        {
            (1, family),
            (2, style),
            (3, $"{family} {style}"),
            (4, $"{family} {style}"),
            (6, family.Replace(' ', '-') + "-" + style.Replace(' ', '-')),
        };
        var strings = new List<byte[]>();
        foreach (var (_, text) in entries)
            strings.Add(Encoding.BigEndianUnicode.GetBytes(text));
        var w = new BigEndianWriter(6 + entries.Count * 12 + strings.Sum(s => s.Length));
        w.U16(0); // format
        w.U16(entries.Count);
        w.U16(6 + entries.Count * 12);
        var offset = 0;
        for (var i = 0; i < entries.Count; i++)
        {
            w.U16(3);         // Windows
            w.U16(1);         // Unicode BMP
            w.U16(0x409);     // English (United States)
            w.U16(entries[i].Id);
            w.U16(strings[i].Length);
            w.U16(offset);
            offset += strings[i].Length;
        }
        foreach (var data in strings)
            w.Bytes(data);
        return w.ToArray();
    }

    private static byte[] Post()
    {
        var w = new BigEndianWriter(32);
        w.U32(0x00030000); // version 3: no glyph names
        w.U32(0);          // italicAngle
        w.I16(-100);       // underlinePosition
        w.I16(50);         // underlineThickness
        w.U32(0);          // isFixedPitch
        w.Zeros(16);       // memory fields
        return w.ToArray();
    }

    private static byte[] Os2(int ascent, int descent, List<(int Code, int Glyph)> mapping, int width)
    {
        var w = new BigEndianWriter(96);
        w.U16(4);          // version
        w.I16(width);
        w.U16(400);        // usWeightClass
        w.U16(5);          // usWidthClass
        w.U16(0);          // fsType: installable
        w.Zeros(20);       // sub/superscript and strikeout metrics
        w.I16(0);          // sFamilyClass
        w.Zeros(10);       // panose
        w.U32(0); w.U32(0); w.U32(0); w.U32(0); // ulUnicodeRange
        w.Bytes("MORF"u8); // achVendID
        w.U16(0x40);       // fsSelection: regular
        w.U16(mapping.Count > 0 ? mapping.Min(m => m.Code) : 0);
        w.U16(mapping.Count > 0 ? mapping.Max(m => m.Code) : 0);
        w.I16(ascent);     // sTypoAscender
        w.I16(-descent);   // sTypoDescender
        w.I16(0);          // sTypoLineGap
        w.U16(ascent);     // usWinAscent
        w.U16(descent);    // usWinDescent
        w.U32(1);          // ulCodePageRange1: Latin 1
        w.U32(0);
        w.I16((int)((ascent - descent) * 0.5)); // sxHeight
        w.I16(ascent);     // sCapHeight
        w.U16(0);          // usDefaultChar
        w.U16(32);         // usBreakChar
        w.U16(1);          // usMaxContext
        return w.ToArray();
    }
}
