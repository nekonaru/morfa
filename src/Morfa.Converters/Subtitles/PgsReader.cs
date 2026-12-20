// Blu-ray PGS picture subtitles (.sup), as DVD and Blu-ray players show them: segments carry a palette (YCrCb +
// alpha), bitmap objects (RLE), windows and a presentation composition, and each display set (ended by the END
// segment) becomes one timed caption with its bitmaps placed on the frame.
// Objects may come in fragments (first, middle, last). Sizes, object dimensions and pixel counts are checked before
// anything is allocated; the segment count and the captions are capped.

using System.Buffers.Binary;

namespace Morfa.Converters.Subtitles;

/// <summary>One decoded picture object positioned on the video frame, RGBA.</summary>
internal sealed record PgsBitmap(int X, int Y, int Width, int Height, byte[] Rgba);

/// <summary>One timed subtitle display containing one or more bitmap objects.</summary>
internal sealed record PgsCaption(TimeSpan Start, TimeSpan End, IReadOnlyList<PgsBitmap> Objects);

internal static class PgsReader
{
    private const byte SegmentPds = 0x14;
    private const byte SegmentOds = 0x15;
    private const byte SegmentPcs = 0x16;
    private const byte SegmentWds = 0x17;
    private const byte SegmentEnd = 0x80;

    private const byte StateEpochStart = 0x80;
    private const byte PaletteUpdateOnly = 0x80;
    private const byte CroppedFlag = 0x40;
    private const byte SequenceFirst = 0x80;
    private const byte SequenceLast = 0x40;

    /// <summary>Duration given to a final caption that is never cleared before the end of the file.</summary>
    public static readonly TimeSpan DefaultLastDuration = TimeSpan.FromSeconds(5);

    /// <summary>Largest width or height accepted for one bitmap.</summary>
    public const int MaxObjectSide = 4096;

    /// <summary>Most RLE bytes kept for one object.</summary>
    public const int MaxObjectBytes = 16 * 1024 * 1024;

    /// <summary>Most captions read from one file.</summary>
    public const int MaxCaptions = 100_000;

    /// <summary>Most segments read from one file.</summary>
    public const int MaxSegments = 10_000_000;

    private sealed record Window(int X, int Y, int Width, int Height);

    private sealed record Composition(ushort ObjectId, byte Window, int X, int Y);

    private sealed record Presentation(uint Pts, byte State, bool PaletteUpdate, byte PaletteId, IReadOnlyList<Composition> Objects);

    private sealed class StoredObject
    {
        public int Width { get; set; }
        public int Height { get; set; }
        public MemoryStream Data { get; } = new();
        public bool Complete { get; set; }
    }

    public static List<PgsCaption> Read(string path, CancellationToken cancellationToken)
    {
        using var stream = File.OpenRead(path);
        var captions = new List<PgsCaption>();
        var palettes = new Dictionary<byte, byte[]>();
        var objects = new Dictionary<ushort, StoredObject>();
        var windows = new Dictionary<byte, Window>();
        Presentation? presentation = null;
        (TimeSpan Start, IReadOnlyList<PgsBitmap> Bitmaps)? active = null;
        var header = new byte[13];
        var segments = 0;
        while (ReadExact(stream, header))
        {
            if (++segments > MaxSegments || captions.Count >= MaxCaptions)
                throw new InvalidDataException("The .sup file has more data than Morfa can hold.");
            if ((segments & 0x3FF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            if (header[0] != 'P' || header[1] != 'G')
                throw new InvalidDataException("This is not a PGS subtitle stream (it doesn't start with \"PG\").");
            var pts = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(2));
            var type = header[10];
            var size = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(11));
            var payload = new byte[size];
            if (!ReadExact(stream, payload))
                throw new InvalidDataException("The .sup file ends in the middle of a segment.");
            switch (type)
            {
                case SegmentPds:
                    if (size >= 2)
                        palettes[payload[0]] = Palette(payload);
                    break;
                case SegmentOds:
                    ReadObject(payload, objects);
                    break;
                case SegmentWds:
                    ReadWindows(payload, windows);
                    break;
                case SegmentPcs:
                    if (size >= 11)
                    {
                        var state = payload[7];
                        if ((state & StateEpochStart) != 0)
                            objects.Clear();
                        presentation = ReadPresentation(payload, pts);
                    }
                    break;
                case SegmentEnd:
                    if (presentation is null)
                        break;
                    var time = TimeSpan.FromMilliseconds(presentation.Pts / 90.0);
                    if (active is { } shown)
                        Add(captions, shown.Start, time, shown.Bitmaps);
                    active = presentation.Objects.Count == 0
                        ? null
                        : (time, Compose(presentation, objects, palettes, windows));
                    presentation = null;
                    break;
            }
        }
        if (active is { } last)
            Add(captions, last.Start, last.Start + DefaultLastDuration, last.Bitmaps);
        if (captions.Count == 0)
            throw new InvalidDataException("The .sup file has no subtitle pictures.");
        return captions;
    }

    private static void Add(List<PgsCaption> captions, TimeSpan start, TimeSpan end, IReadOnlyList<PgsBitmap> bitmaps)
    {
        if (end <= start || bitmaps.Count == 0)
            return;
        captions.Add(new PgsCaption(start, end, bitmaps));
    }

    /// <summary>RGBA of a palette by index: YCrCb (BT.709) and alpha.</summary>
    private static byte[] Palette(byte[] payload)
    {
        var palette = new byte[256 * 4];
        for (var at = 2; at + 5 <= payload.Length; at += 5)
        {
            var index = payload[at];
            var y = Math.Max(0, payload[at + 1] - 16);
            var cr = payload[at + 2] - 128;
            var cb = payload[at + 3] - 128;
            var a = payload[at + 4];
            palette[index * 4] = Clamp(1.164 * y + 1.793 * cr);
            palette[index * 4 + 1] = Clamp(1.164 * y - 0.213 * cb - 0.533 * cr);
            palette[index * 4 + 2] = Clamp(1.164 * y + 2.112 * cb);
            palette[index * 4 + 3] = a;
        }
        return palette;
    }

    private static byte Clamp(double value) => (byte)Math.Clamp((int)Math.Round(value), 0, 255);

    private static void ReadObject(byte[] payload, Dictionary<ushort, StoredObject> objects)
    {
        if (payload.Length < 4)
            return;
        var id = BinaryPrimitives.ReadUInt16BigEndian(payload);
        var sequence = payload[3];
        var at = 4;
        if ((sequence & SequenceFirst) != 0)
        {
            if (payload.Length < at + 7)
                return;
            var length = (payload[at] << 16) | (payload[at + 1] << 8) | payload[at + 2];
            at += 3;
            var width = BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(at));
            var height = BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(at + 2));
            at += 4;
            if (width is 0 or > MaxObjectSide || height is 0 or > MaxObjectSide)
                throw new InvalidDataException("The .sup file has a subtitle bitmap of an impossible size.");
            objects[id] = new StoredObject { Width = width, Height = height };
            Append(objects[id], payload.AsSpan(at, Math.Min(length, payload.Length - at)));
        }
        else if (objects.TryGetValue(id, out var stored))
        {
            Append(stored, payload.AsSpan(at));
        }
        if ((sequence & SequenceLast) != 0 && objects.TryGetValue(id, out var done))
            done.Complete = true;

        static void Append(StoredObject stored, ReadOnlySpan<byte> data)
        {
            if (stored.Data.Length + data.Length > MaxObjectBytes)
                throw new InvalidDataException("The .sup file has a subtitle bitmap with too much data.");
            stored.Data.Write(data);
        }
    }

    private static void ReadWindows(byte[] payload, Dictionary<byte, Window> windows)
    {
        if (payload.Length < 1)
            return;
        var count = payload[0];
        var at = 1;
        for (var i = 0; i < count && at + 9 <= payload.Length; i++, at += 9)
        {
            var id = payload[at];
            var x = BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(at + 1));
            var y = BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(at + 3));
            var width = BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(at + 5));
            var height = BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(at + 7));
            windows[id] = new Window(x, y, width, height);
        }
    }

    private static Presentation? ReadPresentation(byte[] payload, uint pts)
    {
        if (payload.Length < 11)
            return null;
        var state = payload[7];
        var paletteUpdate = (payload[8] & PaletteUpdateOnly) != 0;
        var paletteId = payload[9];
        var count = payload[10];
        var at = 11;
        var objects = new List<Composition>(count);
        for (var i = 0; i < count && at + 7 <= payload.Length; i++)
        {
            var id = BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(at));
            var window = payload[at + 2];
            var x = BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(at + 3));
            var y = BinaryPrimitives.ReadUInt16BigEndian(payload.AsSpan(at + 5));
            at += 7;
            if ((payload[at - 7 + 2] & CroppedFlag) != 0 && at + 4 <= payload.Length)
                at += 4; // crop rectangle, not used: the whole object is shown
            objects.Add(new Composition(id, window, x, y));
        }
        return new Presentation(pts, state, paletteUpdate, paletteId, objects);
    }

    /// <summary>The bitmaps of a display set, placed at their window's origin plus their own position.</summary>
    private static List<PgsBitmap> Compose(Presentation presentation, Dictionary<ushort, StoredObject> objects,
        Dictionary<byte, byte[]> palettes, Dictionary<byte, Window> windows)
    {
        var bitmaps = new List<PgsBitmap>();
        var palette = palettes.GetValueOrDefault(presentation.PaletteId) ?? palettes.Values.FirstOrDefault() ?? new byte[1024];
        foreach (var spec in presentation.Objects)
        {
            if (!objects.TryGetValue(spec.ObjectId, out var obj) || !obj.Complete)
                continue;
            var indices = DecodeRle(obj.Data.ToArray(), obj.Width, obj.Height);
            var rgba = new byte[obj.Width * obj.Height * 4];
            for (var i = 0; i < indices.Length; i++)
            {
                var colour = indices[i] * 4;
                rgba[i * 4] = palette[colour];
                rgba[i * 4 + 1] = palette[colour + 1];
                rgba[i * 4 + 2] = palette[colour + 2];
                rgba[i * 4 + 3] = palette[colour + 3];
            }
            var (windowX, windowY) = spec.Window != 0xFF && windows.TryGetValue(spec.Window, out var window)
                ? (window.X, window.Y)
                : (0, 0);
            bitmaps.Add(new PgsBitmap(windowX + spec.X, windowY + spec.Y, obj.Width, obj.Height, rgba));
        }
        return bitmaps;
    }

    /// <summary>
    /// One object's palette indices from its RLE: a non-zero byte is one pixel of that colour; after a zero, the next
    /// byte says what follows: 0 ends the line, 0x0n is a run of n transparent pixels, 0x4n a longer transparent run
    /// (another byte), 0x8n a run of n pixels of the colour after it, 0xCn a longer run with a colour.
    /// </summary>
    internal static byte[] DecodeRle(ReadOnlySpan<byte> rle, int width, int height)
    {
        var pixels = new byte[(long)width * height <= Array.MaxLength ? width * height : throw new InvalidDataException("The bitmap is too large.")];
        var x = 0;
        var y = 0;
        var i = 0;
        while (i < rle.Length && y < height)
        {
            var b = rle[i++];
            if (b != 0)
            {
                if (x < width)
                    pixels[y * width + x] = b;
                x++;
                continue;
            }
            if (i >= rle.Length)
                break;
            var flag = rle[i++];
            if (flag == 0)
            {
                x = 0;
                y++;
                continue;
            }

            int count;
            byte colour;
            switch (flag & 0xC0)
            {
                case 0x00:
                    count = flag & 0x3F;
                    colour = 0;
                    break;
                case 0x40:
                    if (i >= rle.Length)
                        return pixels;
                    count = ((flag & 0x3F) << 8) | rle[i++];
                    colour = 0;
                    break;
                case 0x80:
                    if (i >= rle.Length)
                        return pixels;
                    count = flag & 0x3F;
                    colour = rle[i++];
                    break;
                default:
                    if (i + 1 >= rle.Length)
                        return pixels;
                    count = ((flag & 0x3F) << 8) | rle[i++];
                    colour = rle[i++];
                    break;
            }
            if (x < width && count > 0)
            {
                var writable = Math.Min(count, width - x);
                if (colour != 0)
                    pixels.AsSpan(y * width + x, writable).Fill(colour);
                x += writable;
            }
        }
        return pixels;
    }

    private static bool ReadExact(Stream stream, Span<byte> buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = stream.Read(buffer[total..]);
            if (read == 0)
                return false;
            total += read;
        }
        return true;
    }
}
