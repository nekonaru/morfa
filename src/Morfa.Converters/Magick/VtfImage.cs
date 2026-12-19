// Valve texture files (.vtf), the texture format of the Source engine: version 7.0 to 7.5. The largest mipmap of
// every frame is read (an animated texture's frames, or one picture); of a cube map its first face, of a volume
// texture its first slice. DXT blocks are decoded here, so no DLL such as VTFLib is needed.
// The header is never trusted: sizes, mipmap counts, frames and faces are checked against the file before anything is
// decoded, with sizes counted in 64 bits.

using System.Buffers.Binary;
using System.Numerics;
using ImageMagick;

namespace Morfa.Converters.Magick;

internal static class VtfImage
{
    /// <summary>VTF image formats (VTFLib's VTFImageFormat), as stored in the header.</summary>
    internal enum Format
    {
        Rgba8888 = 0, Abgr8888 = 1, Rgb888 = 2, Bgr888 = 3, Rgb565 = 4, I8 = 5, Ia88 = 6, P8 = 7, A8 = 8,
        Rgb888Bluescreen = 9, Bgr888Bluescreen = 10, Argb8888 = 11, Bgra8888 = 12, Dxt1 = 13, Dxt3 = 14, Dxt5 = 15,
        Bgrx8888 = 16, Bgr565 = 17, Bgrx5551 = 18, Bgra4444 = 19, Dxt1OneBitAlpha = 20, Bgra5551 = 21, Uv88 = 22,
        Uvwq8888 = 23, Rgba16161616F = 24, Rgba16161616 = 25, Uvlx8888 = 26,
    }

    /// <summary>"No image": a file without a thumbnail stores this as the low-resolution format.</summary>
    private const uint NoFormat = 0xFFFF_FFFF;

    /// <summary>TEXTUREFLAGS_ENVMAP: the texture is a cube map.</summary>
    private const uint EnvironmentMap = 0x4000;

    /// <summary>The resource (7.3 and later) holding the full-size image data.</summary>
    private const uint HighResResource = 0x30;

    /// <summary>Resource flag: the entry holds its value itself and points to no data.</summary>
    private const byte NoDataFlag = 0x02;

    /// <summary>The longest side read; a larger side is a damaged or made-up header.</summary>
    public const int MaxSide = 16_384;

    /// <summary>Most pixels read from one texture, every frame counted: 1 GB of RGBA.</summary>
    public const long MaxPixels = 268_435_456;

    /// <summary>What the header says about a texture.</summary>
    private sealed record Info(int Width, int Height, int Frames, Format Format, int Mipmaps, int Faces, int Depth, long DataOffset);

    public static MagickImageCollection Read(string path)
    {
        var data = File.ReadAllBytes(path);
        var info = ReadInfo(data);
        var images = new MagickImageCollection();
        try
        {
            foreach (var rgba in DecodeFrames(data, info))
            {
                var image = new MagickImage();
                image.ReadPixels(rgba, new PixelReadSettings((uint)info.Width, (uint)info.Height, StorageType.Char, PixelMapping.RGBA));
                if (info.Frames > 1)
                    image.AnimationDelay = 10; // the material sets the rate; 10 fps is common
                images.Add(image);
            }
        }
        catch
        {
            images.Dispose();
            throw;
        }
        return images;
    }

    private static Info ReadInfo(byte[] data)
    {
        if (data.Length < 64 || !data.AsSpan(0, 4).SequenceEqual("VTF\0"u8))
            throw new InvalidDataException("This is not a Valve texture (VTF) file.");
        var major = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
        var minor = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(8));
        if (major != 7 || minor is < 0 or > 5)
            throw new InvalidDataException($"VTF version {major}.{minor} is not supported (7.0 to 7.5 are).");

        var headerSize = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12));
        int width = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(16));
        int height = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(18));
        var flags = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(20));
        int frames = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(24));
        int firstFrame = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(26));
        var format = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(52));
        int mipmaps = data[56];
        var lowFormat = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(57));
        int lowWidth = data[61];
        int lowHeight = data[62];
        var depth = minor >= 2 && data.Length >= 65 ? BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(63)) : 1;

        if (width == 0 || height == 0)
            throw new InvalidDataException("The VTF file has no pixels.");
        if (width > MaxSide || height > MaxSide)
            throw new InvalidDataException($"The texture is too large to read ({width} x {height}).");
        if (format > (uint)Format.Uvlx8888)
            throw new InvalidDataException($"The VTF file uses an unknown image format ({format}).");
        if ((Format)format == Format.P8)
            throw new InvalidDataException("The VTF file uses the palette format P8, which Morfa can't read.");
        frames = Math.Max(1, frames);
        mipmaps = Math.Max(1, mipmaps);
        if (mipmaps > MaxMipmaps(width, height))
            throw new InvalidDataException($"The VTF file claims {mipmaps} mipmaps; a {width} x {height} texture has at most {MaxMipmaps(width, height)}.");
        depth = Math.Max(1, depth);
        // A cube map has six faces; before 7.5 a seventh, the sphere map, unless the first frame is -1.
        var faces = (flags & EnvironmentMap) == 0 ? 1 : minor < 5 && firstFrame != 0xFFFF ? 7 : 6;
        if ((long)width * height * frames > MaxPixels)
            throw new InvalidDataException($"The texture is too large to read ({width} x {height}, {frames} frames).");

        long offset;
        if (minor >= 3)
        {
            var resources = data.Length >= 72 ? BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(68)) : 0;
            offset = -1;
            for (var i = 0; i < resources && 80 + (i + 1) * 8 <= data.Length; i++)
            {
                var entry = data.AsSpan(80 + i * 8, 8);
                var tag = entry[0] | entry[1] << 8 | entry[2] << 16;
                if (tag == HighResResource && (entry[3] & NoDataFlag) == 0)
                    offset = BinaryPrimitives.ReadUInt32LittleEndian(entry[4..]);
            }
            if (offset < 0)
                throw new InvalidDataException("The VTF file has no image data.");
        }
        else
        {
            var thumbnail = lowFormat == NoFormat || lowFormat > (uint)Format.Uvlx8888 || lowWidth == 0 || lowHeight == 0
                ? 0 : DataSize((Format)lowFormat, lowWidth, lowHeight);
            offset = headerSize + thumbnail;
        }
        // The image data: every mipmap, frame, face and slice. A file claiming more than it holds is refused here,
        // before anything is decoded.
        var end = offset + TotalDataSize((Format)format, width, height, mipmaps, frames, faces, depth);
        if (end > data.Length)
            throw new InvalidDataException("The VTF file is cut off: it holds less image data than its header claims.");
        return new Info(width, height, frames, (Format)format, mipmaps, faces, depth, offset);
    }

    /// <summary>Bytes of one image of <paramref name="format"/> at <paramref name="width"/> x <paramref name="height"/>.</summary>
    internal static long DataSize(Format format, int width, int height) => format switch
    {
        Format.Dxt1 or Format.Dxt1OneBitAlpha => Blocks(width) * Blocks(height) * 8,
        Format.Dxt3 or Format.Dxt5 => Blocks(width) * Blocks(height) * 16,
        _ => (long)width * height * BytesPerPixel(format),
    };

    private static long Blocks(int side) => Math.Max(1, (side + 3) / 4);

    /// <summary>Mipmaps down to 1 x 1: one more than the times the longer side halves.</summary>
    internal static int MaxMipmaps(int width, int height) => 1 + BitOperations.Log2((uint)Math.Max(1, Math.Max(width, height)));

    private static long TotalDataSize(Format format, int width, int height, int mipmaps, int frames, int faces, int depth)
    {
        long total = 0;
        for (var mipmap = 0; mipmap < mipmaps; mipmap++)
            total += DataSize(format, Math.Max(1, width >> mipmap), Math.Max(1, height >> mipmap))
                * frames * faces * Math.Max(1, depth >> mipmap);
        return total;
    }

    private static int BytesPerPixel(Format format) => format switch
    {
        Format.I8 or Format.A8 or Format.P8 => 1,
        Format.Rgb565 or Format.Ia88 or Format.Bgr565 or Format.Bgrx5551 or Format.Bgra4444 or Format.Bgra5551 or Format.Uv88 => 2,
        Format.Rgb888 or Format.Bgr888 or Format.Rgb888Bluescreen or Format.Bgr888Bluescreen => 3,
        Format.Rgba16161616F or Format.Rgba16161616 => 8,
        _ => 4,
    };

    /// <summary>
    /// The RGBA pixels of each frame's largest mipmap (first face, first slice). The data holds the smallest mipmap
    /// first; within a mipmap, frame after frame, each with its faces, each face with its slices.
    /// </summary>
    private static List<byte[]> DecodeFrames(byte[] data, Info info)
    {
        var offset = info.DataOffset;
        for (var mipmap = info.Mipmaps - 1; mipmap >= 1; mipmap--)
        {
            var size = DataSize(info.Format, Math.Max(1, info.Width >> mipmap), Math.Max(1, info.Height >> mipmap));
            offset += size * info.Frames * info.Faces * Math.Max(1, info.Depth >> mipmap);
        }
        var imageSize = DataSize(info.Format, info.Width, info.Height);
        var frames = new List<byte[]>(info.Frames);
        for (var frame = 0; frame < info.Frames; frame++)
        {
            var start = offset + imageSize * info.Faces * info.Depth * frame;
            if (start < 0 || start + imageSize > data.Length)
                throw new InvalidDataException("The VTF file is cut off: its image data is missing.");
            frames.Add(Decode(data.AsSpan((int)start, (int)imageSize), info.Format, info.Width, info.Height));
        }
        return frames;
    }

    /// <summary>Decodes one image to RGBA, 8 bits per channel, top row first.</summary>
    internal static byte[] Decode(ReadOnlySpan<byte> source, Format format, int width, int height)
    {
        if (width is < 1 or > MaxSide || height is < 1 or > MaxSide)
            throw new InvalidDataException($"The texture is too large to read ({width} x {height}).");
        if (source.Length < DataSize(format, width, height))
            throw new InvalidDataException("The VTF file is cut off: its image data is missing.");
        var rgba = new byte[(long)width * height * 4];
        if (format is Format.Dxt1 or Format.Dxt1OneBitAlpha or Format.Dxt3 or Format.Dxt5)
        {
            DecodeBlocks(source, format, width, height, rgba);
            return rgba;
        }
        var bytes = BytesPerPixel(format);
        for (var i = 0; i < width * height; i++)
        {
            var p = source.Slice(i * bytes, bytes);
            var o = i * 4;
            var v = bytes == 2 ? BinaryPrimitives.ReadUInt16LittleEndian(p) : (ushort)0;
            byte r, g, b, a = 255;
            switch (format)
            {
                case Format.Rgba8888 or Format.Uvwq8888 or Format.Uvlx8888:
                    (r, g, b, a) = (p[0], p[1], p[2], p[3]);
                    break;
                case Format.Abgr8888:
                    (r, g, b, a) = (p[3], p[2], p[1], p[0]);
                    break;
                case Format.Argb8888:
                    (r, g, b, a) = (p[1], p[2], p[3], p[0]);
                    break;
                case Format.Bgra8888 or Format.Bgrx8888:
                    (r, g, b) = (p[2], p[1], p[0]);
                    a = format == Format.Bgra8888 ? p[3] : (byte)255;
                    break;
                case Format.Rgb888:
                    (r, g, b) = (p[0], p[1], p[2]);
                    break;
                case Format.Bgr888 or Format.Bgr888Bluescreen:
                    (r, g, b) = (p[2], p[1], p[0]);
                    break;
                case Format.Rgb888Bluescreen:
                    (r, g, b) = (p[0], p[1], p[2]);
                    break;
                case Format.Rgb565:
                    r = (byte)((v >> 11) * 255 / 31);
                    g = (byte)(((v >> 5) & 0x3F) * 255 / 63);
                    b = (byte)((v & 0x1F) * 255 / 31);
                    break;
                case Format.Bgr565:
                    b = (byte)((v >> 11) * 255 / 31);
                    g = (byte)(((v >> 5) & 0x3F) * 255 / 63);
                    r = (byte)((v & 0x1F) * 255 / 31);
                    break;
                case Format.I8:
                    (r, g, b) = (p[0], p[0], p[0]);
                    break;
                case Format.A8:
                    (r, g, b, a) = (0, 0, 0, p[0]);
                    break;
                case Format.Ia88:
                    (r, g, b, a) = (p[0], p[0], p[0], p[1]);
                    break;
                case Format.Uv88:
                    (r, g, b) = (p[0], p[1], 0);
                    break;
                default:
                    (r, g, b) = (p[0], p[Math.Min(1, bytes - 1)], p[Math.Min(2, bytes - 1)]);
                    break;
            }
            rgba[o] = r;
            rgba[o + 1] = g;
            rgba[o + 2] = b;
            rgba[o + 3] = a;
        }
        return rgba;
    }

    /// <summary>Decodes DXT1 (with its one-bit alpha), DXT3 and DXT5 into RGBA rows.</summary>
    private static void DecodeBlocks(ReadOnlySpan<byte> source, Format format, int width, int height, byte[] rgba)
    {
        var blocksWide = (int)Blocks(width);
        var blocksHigh = (int)Blocks(height);
        var blockBytes = format is Format.Dxt1 or Format.Dxt1OneBitAlpha ? 8 : 16;
        var at = 0;
        // One set of scratch buffers for every block, not one per block.
        Span<byte> alphas = stackalloc byte[16];
        Span<byte> palette = stackalloc byte[8];
        Span<byte> palette4 = stackalloc byte[16];
        for (var by = 0; by < blocksHigh; by++)
        {
            for (var bx = 0; bx < blocksWide; bx++, at += blockBytes)
            {
                var block = source.Slice(at, blockBytes);
                alphas.Fill(255);
                var colour = block;
                if (format == Format.Dxt3)
                {
                    for (var i = 0; i < 16; i++)
                        alphas[i] = (byte)(((block[i / 2] >> (4 * (i % 2))) & 0xF) * 17);
                    colour = block[8..];
                }
                else if (format == Format.Dxt5)
                {
                    var a0 = block[0];
                    var a1 = block[1];
                    palette[0] = a0;
                    palette[1] = a1;
                    if (a0 > a1)
                        for (var i = 1; i < 7; i++) palette[i + 1] = (byte)(((7 - i) * a0 + i * a1) / 7);
                    else
                    {
                        for (var i = 1; i < 5; i++) palette[i + 1] = (byte)(((5 - i) * a0 + i * a1) / 5);
                        palette[6] = 0;
                        palette[7] = 255;
                    }
                    long bits = 0;
                    for (var i = 2; i < 8; i++) bits |= (long)block[i] << (8 * (i - 2));
                    for (var i = 0; i < 16; i++) alphas[i] = palette[(int)(bits >> (3 * i)) & 7];
                    colour = block[8..];
                }

                var c0 = BinaryPrimitives.ReadUInt16LittleEndian(colour);
                var c1 = BinaryPrimitives.ReadUInt16LittleEndian(colour[2..]);
                Colour(c0, palette4, 0);
                Colour(c1, palette4, 4);
                if (c0 > c1 || format != Format.Dxt1)
                {
                    for (var k = 0; k < 4; k++)
                    {
                        palette4[8 + k] = (byte)((2 * palette4[k] + palette4[4 + k]) / 3);
                        palette4[12 + k] = (byte)((palette4[k] + 2 * palette4[4 + k]) / 3);
                    }
                }
                else
                {
                    for (var k = 0; k < 4; k++)
                    {
                        palette4[8 + k] = (byte)((palette4[k] + palette4[4 + k]) / 2);
                        palette4[12 + k] = 0;
                    }
                }
                var indices = BinaryPrimitives.ReadUInt32LittleEndian(colour[4..]);
                for (var py = 0; py < 4; py++)
                {
                    for (var px = 0; px < 4; px++)
                    {
                        var x = bx * 4 + px;
                        var y = by * 4 + py;
                        if (x >= width || y >= height)
                            continue;
                        var cell = (py * 4 + px);
                        var entry = (int)(indices >> (2 * cell)) & 3;
                        var o = (y * width + x) * 4;
                        rgba[o] = palette4[entry * 4];
                        rgba[o + 1] = palette4[entry * 4 + 1];
                        rgba[o + 2] = palette4[entry * 4 + 2];
                        rgba[o + 3] = format == Format.Dxt1 && entry == 3 && c0 <= c1 ? (byte)0 : alphas[cell];
                    }
                }
            }
        }

        static void Colour(ushort c, Span<byte> into, int at)
        {
            into[at] = (byte)((c >> 11) * 255 / 31);
            into[at + 1] = (byte)(((c >> 5) & 0x3F) * 255 / 63);
            into[at + 2] = (byte)((c & 0x1F) * 255 / 31);
            into[at + 3] = 255;
        }
    }
}
