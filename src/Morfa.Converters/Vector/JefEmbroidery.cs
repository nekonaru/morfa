// Janome JEF embroidery designs as SVG, drawn like Tajima DST (DstEmbroidery).
// A JEF file starts with a little-endian header: its first int32 is the offset of the stitch data, the int32 at
// offset 24 the number of entries in the thread table, and from offset 116 one int32 per entry, a number in Janome's
// thread chart. Stitch data is two bytes per record: a signed dx and dy in 0.1 mm (Y up), or 0x80 and a command
// (0x01 colour change, 0x02 move without thread, 0x10 end) whose own two bytes follow. A table entry of 0 is not a
// colour but a pause: the machine stops and the same thread goes on.

namespace Morfa.Converters.Vector;

internal static class JefEmbroidery
{
    /// <summary>Where the thread numbers start; the stitches can't start before them.</summary>
    private const int ThreadTable = 116;

    /// <summary>More threads than a design has; a header claiming more is not a JEF header.</summary>
    private const int MaxThreads = 256;

    /// <summary>Far above any number in Janome's chart; a table entry beyond it is not a thread number.</summary>
    private const int MaxThreadNumber = 0xFFFF;

    /// <summary>
    /// Janome's thread chart by number (1 to 78), the colours pyembroidery lists in its chart (MIT); number 0 is no
    /// colour. Numbers past the chart get a palette colour.
    /// </summary>
    private static readonly string[] Chart =
    [
        "#000000", "#000000", "#FFFFFF", "#FFFF17", "#FF6600", "#2F5933", "#237336", "#65C2C8", "#AB5A96", "#F669A0",
        "#FF0000", "#B1704E", "#0B2F84", "#E4C35D", "#481A05", "#AC9CC7", "#FCF294", "#F999B7", "#FAB381", "#C9A480",
        "#970533", "#A0B8CC", "#7FC21C", "#E5E5E5", "#889B9B", "#98D6BD", "#B2E1E3", "#368BA0", "#4F83AB", "#386A91",
        "#071650", "#F999A2", "#F9676B", "#E3311F", "#E2A188", "#B59474", "#E4CF99", "#FFCB00", "#E1ADD4", "#C3007E",
        "#80004B", "#540571", "#B10525", "#CAE0C0", "#899856", "#5C941A", "#003114", "#5DAE94", "#4CBF8F", "#007772",
        "#595B61", "#FFFFF2", "#B15818", "#CB8A07", "#986C80", "#98692D", "#4D3419", "#4C330B", "#33200A", "#523A97",
        "#0D217E", "#1E77AC", "#B2DD53", "#F33689", "#DE649E", "#984161", "#4C5612", "#4C881F", "#E4DE79", "#CB8A1A",
        "#CBA21C", "#FF9805", "#FCB257", "#FFE505", "#F0331F", "#1A842D", "#386CAE", "#E3C4B4", "#E3AC81",
    ];

    /// <summary>A thread's colour: its chart colour, or a palette colour for a number the chart doesn't have.</summary>
    internal static string ColorOf(int number, int thread) =>
        number is > 0 and < 79 ? Chart[number] : EmbroiderySvg.Fallback(thread);

    /// <summary>The stitched runs of each thread as (x, y) in 0.1 mm with Y up, and each thread's chart number.</summary>
    /// <exception cref="InvalidDataException">The file isn't a JEF embroidery design.</exception>
    public static (List<List<List<(int X, int Y)>>> Threads, List<int> Numbers) Read(byte[] data)
    {
        if (data.Length < ThreadTable)
            throw new InvalidDataException("The file isn't a Janome JEF embroidery design (it is shorter than its header).");
        var start = BitConverter.ToInt32(data, 0);
        var count = BitConverter.ToInt32(data, 24);
        if (count is < 0 or > MaxThreads || start < ThreadTable + count * 4 || start > data.Length)
            throw new InvalidDataException("The file isn't a Janome JEF embroidery design (its header doesn't add up).");
        var table = new int[count];
        for (var i = 0; i < count; i++)
        {
            // Some writers store the number negated; anything far outside the chart isn't a thread number.
            var entry = BitConverter.ToInt32(data, ThreadTable + i * 4);
            if (entry is < -MaxThreadNumber or > MaxThreadNumber)
                throw new InvalidDataException("The file isn't a Janome JEF embroidery design (a thread number is out of range).");
            table[i] = Math.Abs(entry);
        }

        // One block of runs per thread actually stitched, with the table entry it is sewn in.
        var blocks = new List<(int Entry, List<List<(int X, int Y)>> Runs)> { (0, []) };
        var cursor = 1; // the table entry the next colour change reads
        List<(int X, int Y)>? run = null;
        int x = 0, y = 0;
        for (var i = start; i + 2 <= data.Length; i += 2)
        {
            if (data[i] != 0x80)
            {
                int dx = (sbyte)data[i], dy = (sbyte)data[i + 1];
                if (run is null)
                {
                    // A stitch starts at the needle's last position.
                    run = [(x, y)];
                    blocks[^1].Runs.Add(run);
                }
                x += dx;
                y += dy;
                run.Add((x, y));
                continue;
            }
            var command = data[i + 1];
            i += 2;
            if (command == 0x10 || i + 2 > data.Length)
                break;
            run = null;
            if (command == 0x02)
            {
                // A move without thread.
                x += (sbyte)data[i];
                y += (sbyte)data[i + 1];
            }
            else if (command == 0x01)
            {
                // Each change reads the next table entry: 0 is a pause, after which the current thread carries on;
                // any other entry starts a new thread. The bytes after the command don't move the needle.
                var paused = cursor < table.Length && table[cursor] == 0;
                if (!paused)
                    blocks.Add((cursor, []));
                cursor++;
            }
            else
            {
                break; // a command no reader knows
            }
        }
        // Threads without stitches are left out, so each colour stays with the thread sewn in it.
        var stitched = blocks.Where(b => b.Runs.Count > 0).ToList();
        return ([.. stitched.Select(b => b.Runs)], [.. stitched.Select(b => b.Entry < table.Length ? table[b.Entry] : 0)]);
    }

    /// <summary>The design as SVG at its real size, each thread in its Janome chart colour.</summary>
    public static string ToSvg(byte[] data)
    {
        var (threads, numbers) = Read(data);
        return EmbroiderySvg.Write(threads, t => ColorOf(t < numbers.Count ? numbers[t] : 0, t));
    }
}
