// Paint.NET's own file (.pdn): "PDN3", a 24-bit header length, an XML header (size, layer count, a small thumbnail),
// the marker 00 01, the document as .NET binary serialization (NRBF: the layers' names, visibility, opacity and blend
// mode) and then each layer's BGRA pixels, in gzip-compressed chunks.
// The serialized part is read as plain data with System.Formats.Nrbf, which never creates the types it names: the
// members are found by name ("width", "height", "layers", "properties", "surface", "scan0", "length64", "stride",
// "name", "visible", "opacity", "blendMode"). Layers are merged with Paint.NET's blend formulas.
// Chunks are bounded (a chunk can't unpack to more than its share), and the pixels a file claims can't exceed what its
// size allows.

using System.Formats.Nrbf;
using System.IO.Compression;
using ImageMagick;

namespace Morfa.Converters.Magick;

internal static class PaintNetImage
{
    /// <summary>Paint.NET canvases are at most 65,535 pixels on a side.</summary>
    public const int MaxSide = 65_535;

    /// <summary>Most pixels read: every layer counted, 1 GB of BGRA.</summary>
    public const long MaxPixels = 256L * 1024 * 1024;

    /// <summary>gzip packs at most about 1,032 bytes into one: pixels can't be much more than this times the file.</summary>
    private const long MaxPackingRatio = 1_100;

    /// <summary>Fewest bytes a layer's chunks hold (Paint.NET writes 256 KB chunks).</summary>
    private const int MinChunkSize = 4096;

    /// <summary>Paint.NET's layer blend modes, in the order of its LayerBlendMode enumeration.</summary>
    internal enum BlendMode
    {
        Normal, Multiply, Additive, ColorBurn, ColorDodge, Reflect, Glow, Overlay, Difference, Negation, Lighten, Darken,
        Screen, Xor,
    }

    /// <summary>One layer: its properties and its BGRA pixels (not premultiplied, top row first).</summary>
    internal sealed record Layer(string Name, bool Visible, byte Opacity, BlendMode Blend, byte[] Bgra);

    private static InvalidDataException Damaged => new("This Paint.NET file is damaged or of an unknown kind. Open it in Paint.NET and save it again.");

    /// <summary>The picture as Paint.NET shows it: every visible layer merged, bottom first.</summary>
    public static MagickImageCollection Read(string path)
    {
        using var stream = File.OpenRead(path);
        var (width, height, layers) = Open(stream);
        var canvas = new byte[(long)width * height * 4];
        foreach (var layer in layers)
        {
            if (layer.Visible)
                Blend(canvas, layer.Bgra, layer.Opacity, layer.Blend);
        }
        var image = new MagickImage();
        image.ReadPixels(canvas, new PixelReadSettings((uint)width, (uint)height, StorageType.Char, PixelMapping.BGRA));
        return [image];
    }

    /// <summary>Canvas size and layers (bottom first), each read as the pixels come.</summary>
    private static (int Width, int Height, IEnumerable<Layer> Layers) Open(Stream stream)
    {
        var magic = new byte[4];
        stream.ReadExactly(magic);
        if (magic[0] != 'P' || magic[1] != 'D' || magic[2] != 'N' || magic[3] != '3')
            throw new InvalidDataException("This is not a Paint.NET (PDN3) file.");
        var lengthBytes = new byte[3];
        stream.ReadExactly(lengthBytes);
        var headerLength = lengthBytes[0] | lengthBytes[1] << 8 | lengthBytes[2] << 16;
        if (headerLength is <= 0 or > 16 * 1024 * 1024 || headerLength > stream.Length - stream.Position)
            throw Damaged;
        stream.Seek(headerLength, SeekOrigin.Current);
        var marker = new byte[2];
        stream.ReadExactly(marker);
        if (marker[0] != 0 || marker[1] != 1)
            throw Damaged;

        SerializationRecord document;
        try
        {
            document = NrbfDecoder.Decode(stream) ?? throw Damaged;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            throw new InvalidDataException(Damaged.Message, ex);
        }
        if (document is not ClassRecord record)
            throw Damaged;
        var width = MemberInt(record, "width", 32);
        var height = MemberInt(record, "height", 32);
        if (width is < 1 or > MaxSide || height is < 1 or > MaxSide)
            throw Damaged;
        var layers = LayersOf(record);
        if ((long)width * height * Math.Max(1, layers.Count) > MaxPixels)
            throw new InvalidDataException("This Paint.NET picture is too large to convert.");
        if ((long)width * height * Math.Max(1, layers.Count) * 4 > stream.Length * MaxPackingRatio)
            throw Damaged;
        return (width, height, ReadPixels(stream, layers, width, height));
    }

    /// <summary>The layer records' properties, from the document's "layers" member.</summary>
    private static List<(string Name, bool Visible, byte Opacity, BlendMode Blend, long Length, int Stride)> LayersOf(ClassRecord document)
    {
        var array = document.GetRawValue("layers") as SZArrayRecord<SerializationRecord>
            ?? throw Damaged;
        var items = array.GetArray();
        var layers = new List<(string, bool, byte, BlendMode, long, int)>(items.Length);
        foreach (var item in items)
        {
            if (item is not ClassRecord layer)
                throw Damaged;
            var properties = layer.GetClassRecord("properties") ?? throw Damaged;
            var surface = layer.GetClassRecord("surface") ?? throw Damaged;
            var memory = surface.GetClassRecord("scan0") ?? throw Damaged;
            layers.Add((
                properties.HasMember("name") ? properties.GetString("name") ?? "" : "",
                !properties.HasMember("visible") || properties.GetBoolean("visible"),
                properties.HasMember("opacity") ? properties.GetByte("opacity") : (byte)255,
                BlendOf(properties),
                memory.GetInt64("length64"),
                surface.GetInt32("stride")));
        }
        return layers;
    }

    /// <summary>The layer's blend mode: the enum record's value, or Normal for modes this reader doesn't know.</summary>
    private static BlendMode BlendOf(ClassRecord properties)
    {
        if (!properties.HasMember("blendMode"))
            return BlendMode.Normal;
        var value = properties.GetRawValue("blendMode") switch
        {
            ClassRecord mode when mode.HasMember("value__") => mode.GetInt32("value__"),
            int raw => raw,
            _ => 0,
        };
        return Enum.IsDefined((BlendMode)value) ? (BlendMode)value : BlendMode.Normal;
    }

    private static int MemberInt(ClassRecord record, string name, int bits) => bits switch
    {
        32 => record.GetInt32(name),
        _ => throw Damaged,
    };

    /// <summary>
    /// The layers' pixels, which follow the document in its order: per layer a format byte (0 gzip, 1 stored), the
    /// chunk size, then every chunk as its number and length (big-endian) and its bytes. Chunks may come in any order.
    /// </summary>
    private static IEnumerable<Layer> ReadPixels(Stream stream,
        List<(string Name, bool Visible, byte Opacity, BlendMode Blend, long Length, int Stride)> layers, int width, int height)
    {
        foreach (var layer in layers)
        {
            if (layer.Length != (long)width * height * 4 || layer.Stride != width * 4)
                throw Damaged;
            byte[] pixels;
            try
            {
                pixels = ReadLayer(stream, (int)layer.Length);
            }
            catch (EndOfStreamException ex)
            {
                throw new InvalidDataException(Damaged.Message, ex);
            }
            yield return new Layer(layer.Name, layer.Visible, layer.Opacity, layer.Blend, pixels);
        }
    }

    /// <summary>The <paramref name="length"/> bytes of one layer's pixels, from its chunks.</summary>
    internal static byte[] ReadLayer(Stream data, int length)
    {
        var pixels = new byte[length];
        var compressed = data.ReadByte() switch
        {
            0 => true,
            1 => false,
            _ => throw Damaged,
        };
        var chunkSize = ReadUInt32(data);
        if (chunkSize == 0)
            throw Damaged;
        var chunks = (int)((length + (long)chunkSize - 1) / chunkSize);
        // Tiny chunks over a large layer are damage, and would make the bookkeeping below large.
        if (chunkSize < MinChunkSize && chunks > Math.Max(64, length / MinChunkSize))
            throw Damaged;
        var seen = new bool[chunks];
        for (var i = 0; i < chunks; i++)
        {
            var chunk = ReadUInt32(data);
            var size = ReadUInt32(data);
            if (chunk >= chunks || seen[chunk])
                throw Damaged;
            seen[chunk] = true;
            var offset = (int)(chunk * chunkSize);
            var target = pixels.AsSpan(offset, (int)Math.Min(chunkSize, length - offset));
            // gzip never makes a chunk much larger than its pixels; a larger size is damage, not a reason to allocate it.
            if (size > target.Length + target.Length / 8 + 1024L)
                throw Damaged;
            ReadChunk(data, (int)size, compressed, target);
        }
        return pixels;
    }

    private static uint ReadUInt32(Stream data)
    {
        Span<byte> number = stackalloc byte[4];
        data.ReadExactly(number);
        return System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(number);
    }

    /// <summary>One chunk: <paramref name="size"/> bytes that fill <paramref name="target"/> exactly.</summary>
    private static void ReadChunk(Stream data, int size, bool compressed, Span<byte> target)
    {
        if (!compressed)
        {
            if (size != target.Length)
                throw Damaged;
            data.ReadExactly(target);
            return;
        }
        var packed = new byte[size];
        data.ReadExactly(packed);
        using var gzip = new GZipStream(new MemoryStream(packed), CompressionMode.Decompress);
        try
        {
            gzip.ReadExactly(target);
            // Nothing may be left over: a chunk that unpacks to more than its share is damaged (or a zip bomb).
            if (gzip.ReadByte() != -1)
                throw Damaged;
        }
        catch (EndOfStreamException ex)
        {
            throw new InvalidDataException(Damaged.Message, ex);
        }
    }

    /// <summary>
    /// Paint.NET's blend of one layer onto the canvas below it: the layer's alpha times its opacity covers the canvas,
    /// and where both have colour the mode's function of the two takes its place.
    /// </summary>
    internal static void Blend(byte[] canvas, byte[] layer, byte opacity, BlendMode mode)
    {
        for (var i = 0; i < canvas.Length; i += 4)
        {
            var top = Scale(layer[i + 3], opacity);
            if (top == 0)
                continue;
            int bottom = canvas[i + 3];
            var both = Scale(bottom, top);
            var onlyBottom = bottom - both;
            var onlyTop = top - both;
            var total = onlyBottom + top;
            for (var c = 0; c < 3; c++)
            {
                int a = canvas[i + c], b = layer[i + c];
                var mixed = both == 0 ? 0 : Function(mode, a, b);
                canvas[i + c] = (byte)((a * onlyBottom + b * onlyTop + mixed * both + total / 2) / total);
            }
            canvas[i + 3] = (byte)total;
        }
    }

    /// <summary>a * b / 255, rounded.</summary>
    private static int Scale(int a, int b)
    {
        var product = a * b + 128;
        return (product + (product >> 8)) >> 8;
    }

    /// <summary>The colour a blend mode gives for bottom colour <paramref name="a"/> and top colour <paramref name="b"/>.</summary>
    private static int Function(BlendMode mode, int a, int b) => mode switch
    {
        BlendMode.Multiply => Scale(a, b),
        BlendMode.Additive => Math.Min(255, a + b),
        BlendMode.ColorBurn => b == 0 ? 0 : Math.Max(0, 255 - (255 - a) * 255 / b),
        BlendMode.ColorDodge => b == 255 ? 255 : Math.Min(255, a * 255 / (255 - b)),
        BlendMode.Reflect => b == 255 ? 255 : Math.Min(255, a * a / (255 - b)),
        BlendMode.Glow => a == 255 ? 255 : Math.Min(255, b * b / (255 - a)),
        BlendMode.Overlay => a < 128 ? Scale(2 * a, b) : 255 - Scale(2 * (255 - a), 255 - b),
        BlendMode.Difference => Math.Abs(a - b),
        BlendMode.Negation => 255 - Math.Abs(255 - a - b),
        BlendMode.Lighten => Math.Max(a, b),
        BlendMode.Darken => Math.Min(a, b),
        BlendMode.Screen => a + b - Scale(a, b),
        BlendMode.Xor => a ^ b,
        _ => b,
    };
}
