// Blizzard BLP textures (Warcraft III, World of Warcraft): BLP1 (JPEG or paletted) and BLP2 (paletted, DXT or BGRA).
// The largest mipmap is read. Headers are never trusted: sizes and offsets are checked against the file, and the pixel
// count against a budget, before anything is allocated or decoded.

using System.Buffers.Binary;
using ImageMagick;

namespace Morfa.Converters.Magick;

internal static class BlpImage
{
    /// <summary>The longest side read.</summary>
    public const int MaxSide = 16_384;

    /// <summary>Most pixels read from one texture: 1 GB of RGBA.</summary>
    public const long MaxPixels = 268_435_456;

    public static MagickImageCollection Read(string path)
    {
        var data = File.ReadAllBytes(path);
        if (data.Length < 16)
            throw new InvalidDataException("This is not a Blizzard texture (BLP) file.");
        var magic = System.Text.Encoding.ASCII.GetString(data, 0, 4);
        var (width, height, rgba) = magic switch
        {
            "BLP2" => Read2(data),
            "BLP1" => Read1(data),
            _ => throw new InvalidDataException("This is not a Blizzard texture (BLP) file."),
        };
        var image = new MagickImage();
        image.ReadPixels(rgba, new PixelReadSettings((uint)width, (uint)height, StorageType.Char, PixelMapping.RGBA));
        return [image];
    }

    private static (int Width, int Height, byte[] Rgba) Read2(byte[] data)
    {
        if (data.Length < 148)
            throw Damaged();
        var type = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4));      // 0 JPEG, 1 direct
        var compression = data[8];                                                // 1 paletted, 2 DXT, 3 BGRA
        var alphaDepth = data[9];
        var alphaType = data[10];
        int width = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12));
        int height = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(16));
        CheckSize(width, height);
        var offset = (long)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(20));
        var size = (long)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(20 + 64));
        if (type == 0)
            return DecodePicture(data, offset, size, width, height);
        var rgba = new byte[(long)width * height * 4];
        switch (compression)
        {
            case 1:
                // The palette is 256 BGRA entries right after the header.
                if (data.Length < 148 + 1024)
                    throw Damaged();
                var palette = data.AsSpan(148, 1024);
                var indexes = Slice(data, offset, (long)width * height);
                var alpha = alphaDepth > 0 ? Slice(data, offset + (long)width * height, AlphaBytes(width, height, alphaDepth)) : default;
                for (var i = 0; i < width * height; i++)
                {
                    var colour = palette[(indexes[i] * 4)..];
                    var o = i * 4;
                    rgba[o] = colour[2];
                    rgba[o + 1] = colour[1];
                    rgba[o + 2] = colour[0];
                    rgba[o + 3] = Alpha(alpha, i, alphaDepth);
                }
                break;
            case 2:
                var kind = alphaType switch { 1 => DxtKind.Dxt3, 7 => DxtKind.Dxt5, _ => DxtKind.Dxt1 };
                Dxt.Decode(Slice(data, offset, size), width, height, kind, rgba);
                break;
            case 3:
                var bgra = Slice(data, offset, (long)width * height * 4);
                for (var i = 0; i < width * height; i++)
                {
                    var o = i * 4;
                    rgba[o] = bgra[o + 2];
                    rgba[o + 1] = bgra[o + 1];
                    rgba[o + 2] = bgra[o];
                    rgba[o + 3] = bgra[o + 3];
                }
                break;
            default:
                throw Damaged();
        }
        return (width, height, rgba);
    }

    private static (int Width, int Height, byte[] Rgba) Read1(byte[] data)
    {
        if (data.Length < 156)
            throw Damaged();
        var type = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4)); // 0 JPEG, 1 paletted
        int width = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12));
        int height = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(16));
        var alphaBits = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(20));
        CheckSize(width, height);
        var offset = (long)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(28));
        var size = (long)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(28 + 64));
        if (type == 0)
            return DecodePicture(data, offset, size, width, height);
        // Paletted: 256 BGRA entries then the indexes, then the alpha bits.
        if (data.Length < 156 + 1024)
            throw Damaged();
        var palette = data.AsSpan(156, 1024);
        var indexes = Slice(data, offset, (long)width * height);
        var rgba = new byte[(long)width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            var colour = palette[(indexes[i] * 4)..];
            var o = i * 4;
            rgba[o] = colour[2];
            rgba[o + 1] = colour[1];
            rgba[o + 2] = colour[0];
            rgba[o + 3] = 255;
        }
        _ = alphaBits;
        return (width, height, rgba);
    }

    /// <summary>A JPEG (BLP1 and BLP2 "JPEG" type) decoded by ImageMagick.</summary>
    private static (int Width, int Height, byte[] Rgba) DecodePicture(byte[] data, long offset, long size, int width, int height)
    {
        var jpeg = Slice(data, offset, size);
        using var image = new MagickImage(jpeg, MagickFormat.Jpeg);
        return (width, height, image.GetPixelsUnsafe().ToByteArray(PixelMapping.RGBA)!);
    }

    private static long AlphaBytes(int width, int height, int depth) => depth switch
    {
        1 => ((long)width * height + 7) / 8,
        4 => ((long)width * height + 1) / 2,
        _ => (long)width * height,
    };

    private static byte Alpha(ReadOnlySpan<byte> alpha, int index, int depth)
    {
        if (depth == 0)
            return 255;
        if (alpha.Length == 0)
            return 255;
        return depth switch
        {
            1 => (alpha[index / 8] >> (7 - index % 8) & 1) != 0 ? (byte)255 : (byte)0,
            4 => (byte)((alpha[index / 2] >> (index % 2 == 0 ? 4 : 0) & 0xF) * 17),
            _ => index < alpha.Length ? alpha[index] : (byte)255,
        };
    }

    private static void CheckSize(int width, int height)
    {
        if (width <= 0 || height <= 0)
            throw new InvalidDataException("The BLP file has no pixels.");
        if (width > MaxSide || height > MaxSide)
            throw new InvalidDataException($"The texture is too large to read ({width} x {height}).");
        if ((long)width * height > MaxPixels)
            throw new InvalidDataException($"The texture is too large to read ({width} x {height}).");
    }

    /// <summary>A slice of the file, checked to lie inside it.</summary>
    private static ReadOnlySpan<byte> Slice(byte[] data, long offset, long size)
    {
        if (offset < 0 || size < 0 || offset + size > data.Length)
            throw Damaged();
        return data.AsSpan((int)offset, (int)size);
    }

    private static InvalidDataException Damaged() => new("The BLP file is damaged: its header does not match its data.");
}
