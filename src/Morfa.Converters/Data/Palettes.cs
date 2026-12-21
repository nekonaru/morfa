// Colour palettes: GIMP (.gpl), Adobe Colour Table (.act) and PAL (raw RGB, JASC text or RIFF). One entry list in,
// one writer per format out, plus a swatch picture and plain hex lists.

using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using SkiaSharp;

namespace Morfa.Converters.Data;

internal sealed record PaletteEntry(byte Red, byte Green, byte Blue, string? Name = null)
{
    public string Hex => $"#{Red:X2}{Green:X2}{Blue:X2}";
}

internal static class Palettes
{
    /// <summary>Most entries a palette file may have; more is refused as damaged.</summary>
    public const int MaxEntries = 4096;

    public static List<PaletteEntry> Read(string path, string format)
    {
        var bytes = File.ReadAllBytes(path);
        var entries = format switch
        {
            "gpl" => ReadGpl(bytes),
            "act" => ReadAct(bytes),
            _ => ReadPal(bytes),
        };
        if (entries.Count == 0)
            throw new InvalidDataException("The palette has no colours.");
        if (entries.Count > MaxEntries)
            throw new InvalidDataException($"The palette has more than {MaxEntries} colours.");
        return entries;
    }

    private static List<PaletteEntry> ReadGpl(byte[] bytes)
    {
        var result = new List<PaletteEntry>();
        foreach (var line in Lines(bytes))
        {
            var text = line.Trim();
            if (text.Length == 0 || text.StartsWith("GIMP Palette", StringComparison.Ordinal) || text.StartsWith('#'))
                continue;
            if (text.StartsWith("Name:", StringComparison.OrdinalIgnoreCase) || text.StartsWith("Columns:", StringComparison.OrdinalIgnoreCase))
                continue;
            var parts = text.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3 || !byte.TryParse(parts[0], out var r) || !byte.TryParse(parts[1], out var g)
                || !byte.TryParse(parts[2], out var b))
                continue;
            result.Add(new(r, g, b, parts.Length > 3 ? string.Join(' ', parts[3..]) : null));
        }
        return result;
    }

    private static List<PaletteEntry> ReadAct(byte[] bytes)
    {
        var result = new List<PaletteEntry>();
        for (var i = 0; i + 2 < bytes.Length && result.Count < 256; i += 3)
            result.Add(new(bytes[i], bytes[i + 1], bytes[i + 2]));
        return result;
    }

    private static List<PaletteEntry> ReadPal(byte[] bytes)
    {
        if (bytes.Length >= 12 && Encoding.ASCII.GetString(bytes, 0, 4) == "RIFF")
        {
            // RIFF PAL: a "PAL data" chunk with a version, a count and RGBA entries.
            var result = new List<PaletteEntry>();
            var at = 12;
            while (at + 8 <= bytes.Length)
            {
                var id = Encoding.ASCII.GetString(bytes, at, 4);
                var size = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at + 4));
                var start = at + 8;
                if (id == "data" && size >= 8 && start + size <= bytes.Length)
                {
                    var count = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(start + 4));
                    for (var i = 0; i < count && start + 8 + (i + 1) * 4 <= bytes.Length; i++)
                    {
                        var p = start + 8 + i * 4;
                        result.Add(new(bytes[p], bytes[p + 1], bytes[p + 2]));
                    }
                    return result;
                }
                at = start + size + (size % 2);
            }
            return [];
        }
        var text = Lines(bytes).ToList();
        if (text.Count > 0 && text[0].Trim().StartsWith("JASC-PAL", StringComparison.Ordinal))
        {
            // JASC-PAL: header, version, count, then "R G B" lines.
            var result = new List<PaletteEntry>();
            for (var i = 3; i < text.Count; i++)
            {
                var parts = text[i].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 3 || !byte.TryParse(parts[0], out var r) || !byte.TryParse(parts[1], out var g)
                    || !byte.TryParse(parts[2], out var b))
                    continue;
                result.Add(new(r, g, b));
            }
            return result;
        }
        // Raw palette: RGB triples, no header.
        var raw = new List<PaletteEntry>();
        for (var i = 0; i + 2 < bytes.Length && raw.Count < MaxEntries; i += 3)
            raw.Add(new(bytes[i], bytes[i + 1], bytes[i + 2]));
        return raw;
    }

    private static IEnumerable<string> Lines(byte[] bytes) =>
        Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n").Split('\n');

    public static string ToGpl(IReadOnlyList<PaletteEntry> entries)
    {
        var text = new StringBuilder("GIMP Palette\nName: Morfa\nColumns: 16\n#\n");
        foreach (var entry in entries)
            text.Append(CultureInfo.InvariantCulture, $"{entry.Red,3} {entry.Green,3} {entry.Blue,3}\t{entry.Name ?? entry.Hex}\n");
        return text.ToString();
    }

    public static byte[] ToAct(IReadOnlyList<PaletteEntry> entries)
    {
        var bytes = new byte[768];
        for (var i = 0; i < Math.Min(entries.Count, 256); i++)
        {
            bytes[i * 3] = entries[i].Red;
            bytes[i * 3 + 1] = entries[i].Green;
            bytes[i * 3 + 2] = entries[i].Blue;
        }
        return bytes;
    }

    public static string ToHexList(IReadOnlyList<PaletteEntry> entries) =>
        string.Join('\n', entries.Select(e => e.Hex)) + "\n";

    public static string ToJson(IReadOnlyList<PaletteEntry> entries) =>
        "[\n" + string.Join(",\n", entries.Select(e => $"  \"{e.Hex}\"")) + "\n]\n";

    /// <summary>A swatch grid picture: 16 colours a row, one square each.</summary>
    public static byte[] ToSwatchPng(IReadOnlyList<PaletteEntry> entries)
    {
        const int columns = 16, cell = 16;
        var rows = (entries.Count + columns - 1) / columns;
        using var bitmap = new SKBitmap(new SKImageInfo(columns * cell, Math.Max(1, rows) * cell));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            using var paint = new SKPaint();
            for (var i = 0; i < entries.Count; i++)
            {
                paint.Color = new SKColor(entries[i].Red, entries[i].Green, entries[i].Blue);
                canvas.DrawRect((i % columns) * cell, (i / columns) * cell, cell, cell, paint);
            }
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
