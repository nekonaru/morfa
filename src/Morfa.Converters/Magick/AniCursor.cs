// A Windows animated cursor (.ani): a RIFF file of type ACON. Its "anih" header gives the frame and step counts
// and the default time of a step (jiffies, 1/60 s). The frames are in a "LIST fram", one "icon" chunk each, and each
// is a whole .cur or .ico file, which may hold several sizes. An optional "seq " chunk says which frame each step
// shows (a frame can come back), an optional "rate" chunk how long each step lasts. ImageMagick reads CUR and ICO
// but not ANI, so the frames are taken out here, decoded by it and assembled into the animation step by step.
// Files come from the Internet: chunks and counts are checked before use, and a damaged file is refused.

using System.Buffers.Binary;
using System.Text;
using ImageMagick;

namespace Morfa.Converters.Magick;

internal static class AniCursor
{
    /// <summary>Real animated cursors are a few kilobytes to a few megabytes.</summary>
    public const long MaxFileBytes = 64L * 1024 * 1024;

    /// <summary>Frames in the "LIST fram". Real cursors have up to a few hundred.</summary>
    private const int MaxFrames = 1024;

    /// <summary>Steps of the animation (a frame can be shown by several steps).</summary>
    private const int MaxSteps = 4096;

    /// <summary>The widest or tallest picture a frame may hold.</summary>
    private const int MaxSide = 1024;

    /// <summary>
    /// The frames of the animation, one image per step (a still cursor gives one), each with its delay in hundredths
    /// of a second, ready to be written as GIF or APNG.
    /// </summary>
    /// <exception cref="InvalidDataException">The file isn't an animated cursor, or is damaged.</exception>
    public static MagickImageCollection Read(byte[] data)
    {
        if (data.Length > MaxFileBytes)
            throw new InvalidDataException("The animated cursor is too large.");
        if (data.Length < 12 || Encoding.ASCII.GetString(data, 0, 4) != "RIFF"
            || Encoding.ASCII.GetString(data, 8, 4) != "ACON")
            throw new InvalidDataException("This is not a Windows animated cursor (it is not a RIFF ACON file).");
        var declared = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
        var end = Math.Min(data.Length, 8 + declared);

        var frames = new List<byte[]>();
        var sequence = new List<uint>();
        var rates = new List<uint>();
        var headerSteps = 0;
        var headerSpeed = 0;
        var width = 0;
        var height = 0;
        var bitCount = 0;
        Walk(data, 12, end, section =>
        {
            switch (section.Id)
            {
                case "anih" when section.Size >= 36:
                    var framesInHeader = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(section.Start));
                    var steps = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(section.Start + 4));
                    width = Math.Min(MaxSide, Math.Abs(BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(section.Start + 8))));
                    height = Math.Min(MaxSide, Math.Abs(BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(section.Start + 12))));
                    bitCount = Math.Abs(BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(section.Start + 16)));
                    headerSpeed = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(section.Start + 28));
                    if (framesInHeader is < 0 or > MaxFrames || steps is < 0 or > MaxSteps)
                        throw new InvalidDataException("The animated cursor is damaged: its header counts are wrong.");
                    headerSteps = steps;
                    break;
                case "rate":
                    for (var at = section.Start; at + 4 <= section.Start + section.Size; at += 4)
                        rates.Add(BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at)));
                    break;
                case "seq ":
                    for (var at = section.Start; at + 4 <= section.Start + section.Size; at += 4)
                        sequence.Add(BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at)));
                    break;
                case "icon":
                    if (frames.Count >= MaxFrames)
                        throw new InvalidDataException("The animated cursor has more frames than Morfa can hold.");
                    frames.Add(IconFile(data, section.Start, section.Size, width, height, bitCount));
                    break;
            }
        });
        if (frames.Count == 0)
            throw new InvalidDataException("The animated cursor has no frames.");

        // Decode each frame once, at its largest size.
        var decoded = new List<MagickImage>();
        try
        {
            foreach (var frame in frames)
            {
                var images = new MagickImageCollection();
                images.Read(frame, MagickFormat.Ico);
                var largest = images.OrderByDescending(image => (long)image.Width * image.Height).First();
                var copy = (MagickImage)largest.Clone();
                copy.AnimationDelay = 0;
                decoded.Add(copy);
                images.Dispose();
            }

            var steps = headerSteps > 0 ? headerSteps : Math.Max(sequence.Count, Math.Max(rates.Count, decoded.Count));
            steps = Math.Clamp(steps, 1, MaxSteps);
            var animation = new MagickImageCollection();
            for (var step = 0; step < steps; step++)
            {
                var frame = sequence.Count > 0 ? (int)(sequence[step % sequence.Count] % decoded.Count) : step % decoded.Count;
                var jiffies = rates.Count > 0 ? rates[step % rates.Count] : headerSpeed > 0 ? (uint)headerSpeed : 6;
                var image = (MagickImage)decoded[frame].Clone();
                // Hundredths of a second, as GIF stores the delay.
                image.AnimationDelay = (uint)Math.Clamp(jiffies * 100 / 60, 2, ushort.MaxValue);
                animation.Add(image);
            }
            return animation;
        }
        finally
        {
            foreach (var image in decoded)
                image.Dispose();
        }
    }

    /// <summary>One frame as a whole ICO file: as stored, or wrapped in a one-entry directory when it is a bare icon.</summary>
    private static byte[] IconFile(byte[] data, int start, int size, int width, int height, int bitCount)
    {
        if (size < 6)
            throw new InvalidDataException("The animated cursor is damaged: a frame is too short.");
        if (data[start] == 0 && data[start + 1] == 0 && data[start + 2] is 1 or 2)
            return data[start..(start + size)]; // a whole ICO (1) or CUR (2) file
        // A bare icon picture: give it a directory entry of the header's size.
        var entry = new byte[22];
        entry[2] = 1; // one picture
        entry[4] = (byte)(width >= 256 ? 0 : width);
        entry[5] = (byte)(height >= 256 ? 0 : height);
        BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(10), 1);  // planes
        BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(12), (ushort)Math.Max(1, bitCount));
        BinaryPrimitives.WriteInt32LittleEndian(entry.AsSpan(14), size);
        BinaryPrimitives.WriteInt32LittleEndian(entry.AsSpan(18), 22);
        return [.. entry, .. data.AsSpan(start, size)];
    }

    /// <summary>Visits the chunks between two positions: their id, where their body starts and how long it is.</summary>
    private static void Walk(byte[] data, int start, int end, Action<(string Id, int Start, int Size)> visit)
    {
        var at = start;
        while (at + 8 <= end)
        {
            var id = Encoding.ASCII.GetString(data, at, 4);
            var size = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at + 4));
            var body = at + 8;
            if (size < 0 || body + size > end)
                throw new InvalidDataException("The animated cursor is damaged: a chunk runs past the file.");
            if (id == "LIST")
            {
                if (size < 4)
                    throw new InvalidDataException("The animated cursor is damaged: an empty LIST chunk.");
                Walk(data, body + 4, body + size, visit);
            }
            else
            {
                visit((id, body, size));
            }
            at = body + size + (size & 1);
        }
    }
}
