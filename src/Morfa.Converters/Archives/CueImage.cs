// BIN/CUE disc images: the CUE sheet names the data file and its tracks; the first data track is copied out as a
// plain ISO (2048-byte user sectors), which the ISO reader then unpacks.
// A sector of a raw CD track is 2352 bytes (12 sync + 4 header + 2048 user data for MODE1, 24 bytes of header and
// subheader for MODE2 Form 1); a cooked image holds the 2048 user bytes alone. INDEX 01 is where a track's data starts
// (mm:ss:ff, 75 frames a second). Audio tracks are skipped.

using System.Globalization;
using System.Text;

namespace Morfa.Converters.Archives;

internal static class CueImage
{
    /// <summary>Largest BIN file read, in bytes: a full CD is 700 MB, a DVD image more.</summary>
    public const long MaxBytes = 32L * 1024 * 1024 * 1024;

    private sealed record Track(string Mode, long StartSector);

    /// <summary>What the CUE sheet says: the data file, the first data track and where the next track starts.</summary>
    private sealed record Sheet(string BinPath, int SectorSize, int DataOffset, int DataSize, long StartSector, long EndSector);

    public static void Extract(string cuePath, string outputIso, CancellationToken cancellationToken)
    {
        var sheet = Read(cuePath);
        var info = new FileInfo(sheet.BinPath);
        if (!info.Exists)
            throw new FileNotFoundException("The data file the CUE sheet names is missing.", sheet.BinPath);
        if (info.Length > MaxBytes)
            throw new InvalidDataException("The disc image is too large.");
        var end = sheet.EndSector > 0 ? Math.Min(sheet.EndSector, info.Length / sheet.SectorSize) : info.Length / sheet.SectorSize;
        if (end <= sheet.StartSector)
            throw new InvalidDataException("The CUE sheet's data track is empty.");
        using var input = new FileStream(sheet.BinPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        using var output = new FileStream(outputIso, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
        var sector = new byte[sheet.SectorSize];
        for (var number = sheet.StartSector; number < end; number++)
        {
            if ((number & 0xFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            input.Position = number * sheet.SectorSize;
            if (input.ReadAtLeast(sector, sector.Length, throwOnEndOfStream: false) < sector.Length)
                break;
            output.Write(sector, sheet.DataOffset, sheet.DataSize);
        }
    }

    private static Sheet Read(string cuePath)
    {
        var lines = File.ReadAllLines(cuePath);
        string? binName = null;
        var tracks = new List<Track>();
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.StartsWith("FILE", StringComparison.OrdinalIgnoreCase))
            {
                var rest = line[4..].Trim();
                binName = rest.StartsWith('"') && rest.IndexOf('"', 1) is var close and > 0
                    ? rest[1..close]
                    : rest.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            }
            else if (line.StartsWith("TRACK", StringComparison.OrdinalIgnoreCase))
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 3)
                    tracks.Add(new Track(parts[2].ToUpperInvariant(), -1));
            }
            else if (line.StartsWith("INDEX", StringComparison.OrdinalIgnoreCase) && tracks.Count > 0)
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 3 && parts[1] == "01")
                    tracks[^1] = tracks[^1] with { StartSector = Sector(parts[2]) };
            }
        }
        if (binName is null)
            throw new InvalidDataException("The CUE sheet names no data file (FILE).");
        var binPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(cuePath))!, binName.Replace('\\', Path.DirectorySeparatorChar));
        var data = tracks.FirstOrDefault(t => t.StartSector >= 0 && !t.Mode.StartsWith("AUDIO", StringComparison.Ordinal))
            ?? throw new InvalidDataException("The CUE sheet has no data track, only audio.");
        var index = tracks.IndexOf(data);
        var end = index + 1 < tracks.Count && tracks[index + 1].StartSector >= 0 ? tracks[index + 1].StartSector : -1;
        var (size, offset, dataSize) = data.Mode switch
        {
            "MODE1/2352" => (2352, 16, 2048),
            "MODE1/2048" => (2048, 0, 2048),
            "MODE2/2352" => (2352, 24, 2048),
            "MODE2/2336" => (2336, 8, 2048),
            "MODE2/2048" => (2048, 0, 2048),
            _ => throw new InvalidDataException($"The CUE sheet's data track has an unsupported mode ({data.Mode})."),
        };
        return new Sheet(binPath, size, offset, dataSize, data.StartSector, end);
    }

    /// <summary>A position "mm:ss:ff" (75 frames a second) as a sector number.</summary>
    private static long Sector(string text)
    {
        var parts = text.Split(':');
        if (parts.Length != 3
            || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes)
            || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds)
            || !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var frames))
            throw new InvalidDataException($"The CUE sheet has a bad time ({text}); it should be mm:ss:ff.");
        return ((long)minutes * 60 + seconds) * 75 + frames;
    }
}
