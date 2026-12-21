// Windows bitmap fonts (.fon): a 16-bit NE executable whose font resources (FNT) each hold one bitmap font, with
// metrics, a width table and 1-bit glyph rows. Every FNT is read; the caller turns each into an outline font.
// A FON is never trusted: the NE and FNT offsets are checked against the file, and the bitmap is read row by row.

using System.Buffers.Binary;
using System.Text;

namespace Morfa.Converters.Fonts;

internal static class FonFile
{
    /// <summary>Most fonts read from one file; a FON holds a handful (each size and weight).</summary>
    public const int MaxFonts = 64;

    /// <summary>One FNT resource: its metrics and its 1-bit rows.</summary>
    internal sealed record BitmapFont(
        int PixelHeight, int Ascent, int Points, int Weight, string Face,
        int FirstChar, int LastChar, IReadOnlyList<int> Widths, int WidthBytes, byte[] Bits)
    {
        /// <summary>Width of a character's cell, in pixels.</summary>
        public int WidthOf(int code) => code >= FirstChar && code - FirstChar < Widths.Count ? Widths[code - FirstChar] : Widths[0];

        /// <summary>True when pixel (x, y) of the character's cell is set (top row first).</summary>
        public bool Pixel(int code, int x, int y) =>
            x >= 0 && y >= 0 && y < PixelHeight && x < WidthOf(code)
            && (Bits[y * WidthBytes + x / 8] & (0x80 >> (x % 8))) != 0;
    }

    public static List<BitmapFont> Read(string path)
    {
        var data = File.ReadAllBytes(path);
        if (data.Length < 0x40 || data[0] != 'M' || data[1] != 'Z')
            throw new InvalidDataException("This is not a Windows font file (it doesn't start with MZ).");
        var ne = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(0x3C));
        if (ne < 0 || ne + 0x28 > data.Length || data[ne] != 'N' || data[ne + 1] != 'E')
            throw new InvalidDataException("This is not a Windows font file (no NE header).");
        var resourceOffset = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(ne + 0x24));
        var table = ne + resourceOffset;
        if (resourceOffset == 0 || table + 2 > data.Length)
            throw new InvalidDataException("The font file has no resource table.");
        var shift = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(table));
        var fonts = new List<BitmapFont>();
        var at = table + 2;
        while (at + 8 <= data.Length)
        {
            var type = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at));
            var count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at + 2));
            at += 8;
            if ((type & 0x8000) == 0)
                break; // a name string would follow; real FONs list numeric types
            for (var i = 0; i < count; i++, at += 12)
            {
                if (at + 12 > data.Length)
                    return fonts;
                var offset = (long)BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at)) << shift;
                var length = (long)BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at + 2)) << shift;
                if (type == 0x8008 && offset + length <= data.Length && length > 0)
                {
                    if (fonts.Count >= MaxFonts)
                        return fonts;
                    fonts.Add(ReadFnt(data, (int)offset, (int)length));
                }
            }
        }
        if (fonts.Count == 0)
            throw new InvalidDataException("The font file holds no bitmap fonts.");
        return fonts;
    }

    private static BitmapFont ReadFnt(byte[] data, int start, int length)
    {
        if (length < 148)
            throw new InvalidDataException("The bitmap font is damaged: it is shorter than its header.");
        var font = data.AsSpan(start, length);
        static ushort U16(ReadOnlySpan<byte> bytes, int at) => at + 2 <= bytes.Length ? BinaryPrimitives.ReadUInt16LittleEndian(bytes[at..]) : (ushort)0;
        static uint U32(ReadOnlySpan<byte> bytes, int at) => at + 4 <= bytes.Length ? BinaryPrimitives.ReadUInt32LittleEndian(bytes[at..]) : 0;

        var version = U16(font, 0);
        var height = U16(font, 88);
        var ascent = U16(font, 74);
        var points = U16(font, 68);
        var weight = U16(font, 83);
        var first = font[95];
        var last = font[96];
        var widthBytes = U16(font, 99);
        var faceOffset = (int)U32(font, 105);
        var bitsOffset = (int)U32(font, 113);
        var fixedWidth = U16(font, 86);
        if (height is 0 or > 1024 || widthBytes is 0 or > 4096 || last < first || bitsOffset < 0 || bitsOffset >= length)
            throw new InvalidDataException("The bitmap font is damaged: its header does not add up.");
        if ((long)bitsOffset + (long)widthBytes * height > length)
            throw new InvalidDataException("The bitmap font is damaged: its bitmap is cut off.");

        var widths = new List<int>();
        if (fixedWidth > 0)
        {
            widths.Add(fixedWidth);
        }
        else
        {
            var count = last - first + 2;
            var table = 148;
            if (table + count > length)
                throw new InvalidDataException("The bitmap font is damaged: its width table is cut off.");
            for (var i = 0; i < count; i++)
                widths.Add(font[table + i]);
            if (widths.All(w => w == 0))
                widths = [.. widths.Select(_ => (int)(widthBytes * 8))];
        }

        var face = "Bitmap font";
        if (faceOffset > 0 && faceOffset < length)
        {
            var end = Array.IndexOf(data, (byte)0, start + faceOffset, length - faceOffset);
            if (end > start + faceOffset)
                face = Encoding.Latin1.GetString(data, start + faceOffset, end - start - faceOffset).Trim();
        }
        _ = version;
        return new BitmapFont(height, Math.Min(ascent, height), points, weight, face, first, last, widths, widthBytes,
            data[(start + bitsOffset)..(start + length)]);
    }
}
