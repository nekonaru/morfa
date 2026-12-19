// Brother PES embroidery designs as SVG, drawn like Tajima DST and Janome JEF (EmbroiderySvg).
// A PES file starts with "#PES" and a version, then the offset of its PEC block as a little-endian int32 (a bare
// "#PEC0001" file has the block right after those 8 bytes). In the PEC block: "LA:" and the name, at 48 the number of
// colours less one, then one number per colour in Brother's PEC chart, and the stitches from 528.
// Each stitch is a dx and a dy in 0.1 mm (Y down): one byte, 7-bit signed, or, with the top bit set, two bytes holding
// 12 bits signed, where 0x10 in the first byte marks a move without thread and 0x20 a trim. 0xFE 0xB0 and one byte
// change the thread; 0xFF 0x00 ends.

namespace Morfa.Converters.Vector;

internal static class PesEmbroidery
{
    /// <summary>Where the colour count sits in the PEC block, and where the stitches start.</summary>
    private const int ColorCount = 48, Stitches = 528;

    /// <summary>Brother's PEC thread chart by number (1 to 64), as pyembroidery lists it (MIT); 0 has no colour.</summary>
    private static readonly string[] Chart =
    [
        "#000000", "#0E1F7C", "#0A55A3", "#008777", "#4B6BAF", "#ED171F", "#D15C00", "#913697", "#E49ACB", "#915FAC",
        "#9ED67D", "#E8A900", "#FEBA35", "#FFFF00", "#70BC1F", "#BA9800", "#A8A8A8", "#7D6F00", "#FFFFB3", "#4F5556",
        "#000000", "#0B3D91", "#770176", "#293133", "#2A1301", "#F64A8A", "#B27624", "#FCBBC5", "#FE370F", "#F0F0F0",
        "#6A1C8A", "#A8DDC4", "#2584BB", "#FEB343", "#FFF36B", "#D0A660", "#D15400", "#66BA49", "#134A46", "#878787",
        "#D8CCC6", "#435607", "#FDD9DE", "#F993BC", "#003822", "#B2AFD4", "#686AB0", "#EFE3B9", "#F73866", "#B54B64",
        "#132B1A", "#C70156", "#FE9E32", "#A8DEEB", "#00673E", "#4E2990", "#2F7E20", "#FFCCCC", "#FFD911", "#095BA6",
        "#F0F970", "#E3F35B", "#FF9900", "#FFF08D", "#FFC8C8",
    ];

    /// <summary>A thread's colour: its chart colour, or a palette colour for a number the chart doesn't have.</summary>
    internal static string ColorOf(int number, int thread) =>
        number is > 0 and < 65 ? Chart[number] : EmbroiderySvg.Fallback(thread);

    /// <summary>The stitched runs of each thread as (x, y) in 0.1 mm with Y up, and each thread's chart number.</summary>
    /// <exception cref="InvalidDataException">The file isn't a PES embroidery design.</exception>
    public static (List<List<List<(int X, int Y)>>> Threads, List<int> Numbers) Read(byte[] data)
    {
        var pec = PecStart(data);
        if (pec + Stitches > data.Length || data[pec] != 'L' || data[pec + 1] != 'A' || data[pec + 2] != ':')
            throw new InvalidDataException("The file isn't a Brother PES embroidery design (its PEC block is missing).");
        // The count is stored less one, so 0xFF is no colour at all.
        var colors = (data[pec + ColorCount] + 1) & 0xFF;
        var numbers = new List<int>();
        for (var c = 0; c < colors; c++)
            numbers.Add(data[pec + ColorCount + 1 + c] % 65);

        var blocks = new List<List<List<(int X, int Y)>>> { new() };
        List<(int X, int Y)>? run = null;
        int x = 0, y = 0;
        var i = pec + Stitches;
        while (i + 2 <= data.Length)
        {
            if (data[i] == 0xFF && data[i + 1] == 0x00)
                break;
            if (data[i] == 0xFE && data[i + 1] == 0xB0)
            {
                blocks.Add([]);
                run = null;
                i += 3;
                continue;
            }
            var moved = false;
            if (!Coordinate(data, ref i, ref moved, out var dx) || !Coordinate(data, ref i, ref moved, out var dy))
                break;
            if (moved)
            {
                run = null;
            }
            else if (run is null)
            {
                // A stitch starts at the needle's last position.
                run = [(x, -y)];
                blocks[^1].Add(run);
            }
            x += dx;
            y += dy;
            run?.Add((x, -y));
        }
        // Threads without stitches are left out, each colour staying with the thread sewn in it.
        var threads = new List<List<List<(int X, int Y)>>>();
        var kept = new List<int>();
        for (var b = 0; b < blocks.Count; b++)
        {
            if (blocks[b].Count == 0)
                continue;
            threads.Add(blocks[b]);
            kept.Add(b < numbers.Count ? numbers[b] : 0);
        }
        return (threads, kept);
    }

    /// <summary>Where the PEC block starts.</summary>
    private static int PecStart(byte[] data)
    {
        if (data.Length >= 8 && data.AsSpan(0, 8).SequenceEqual("#PEC0001"u8))
            return 8;
        if (data.Length < 12 || !data.AsSpan(0, 4).SequenceEqual("#PES"u8))
            throw new InvalidDataException("The file isn't a Brother PES embroidery design (it has no \"#PES\" header).");
        var pec = BitConverter.ToInt32(data, 8);
        if (pec < 12 || pec > data.Length)
            throw new InvalidDataException("The file isn't a Brother PES embroidery design (its PEC offset is out of range).");
        return pec;
    }

    /// <summary>One coordinate at <paramref name="i"/>: 7 bits in one byte, or 12 bits and the move flags in two.</summary>
    private static bool Coordinate(byte[] data, ref int i, ref bool moved, out int value)
    {
        value = 0;
        if (i >= data.Length)
            return false;
        int first = data[i];
        if ((first & 0x80) == 0)
        {
            value = first > 63 ? first - 128 : first;
            i++;
            return true;
        }
        if (i + 1 >= data.Length)
            return false;
        moved |= (first & 0x30) != 0;
        var code = (first << 8 | data[i + 1]) & 0xFFF;
        value = code > 0x7FF ? code - 0x1000 : code;
        i += 2;
        return true;
    }

    /// <summary>The design as SVG at its real size, each thread in its PEC chart colour.</summary>
    public static string ToSvg(byte[] data)
    {
        var (threads, numbers) = Read(data);
        return EmbroiderySvg.Write(threads, t => ColorOf(t < numbers.Count ? numbers[t] : 0, t));
    }
}
