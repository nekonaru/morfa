// DXT block decoding (DXT1 with its one-bit alpha, DXT3 and DXT5) into RGBA, shared by the VTF and BLP texture readers.

using System.Buffers.Binary;

namespace Morfa.Converters.Magick;

internal enum DxtKind
{
    Dxt1,
    Dxt3,
    Dxt5,
}

internal static class Dxt
{
    /// <summary>Bytes a 4x4 block of <paramref name="kind"/> takes.</summary>
    public static int BlockBytes(DxtKind kind) => kind == DxtKind.Dxt1 ? 8 : 16;

    /// <summary>Decodes <paramref name="width"/> x <paramref name="height"/> pixels into <paramref name="rgba"/> (top row first).</summary>
    public static void Decode(ReadOnlySpan<byte> source, int width, int height, DxtKind kind, byte[] rgba)
    {
        var blocksWide = Math.Max(1, (width + 3) / 4);
        var blocksHigh = Math.Max(1, (height + 3) / 4);
        var blockBytes = BlockBytes(kind);
        if (source.Length < (long)blocksWide * blocksHigh * blockBytes)
            throw new InvalidDataException("The texture is cut off: its compressed data is missing.");
        var at = 0;
        // One set of scratch buffers for every block, not one per block.
        Span<byte> alphas = stackalloc byte[16];
        Span<byte> alphaPalette = stackalloc byte[8];
        Span<byte> palette = stackalloc byte[16];
        for (var by = 0; by < blocksHigh; by++)
        {
            for (var bx = 0; bx < blocksWide; bx++, at += blockBytes)
            {
                var block = source.Slice(at, blockBytes);
                alphas.Fill(255);
                var colour = block;
                if (kind == DxtKind.Dxt3)
                {
                    for (var i = 0; i < 16; i++)
                        alphas[i] = (byte)(((block[i / 2] >> (4 * (i % 2))) & 0xF) * 17);
                    colour = block[8..];
                }
                else if (kind == DxtKind.Dxt5)
                {
                    var a0 = block[0];
                    var a1 = block[1];
                    alphaPalette[0] = a0;
                    alphaPalette[1] = a1;
                    if (a0 > a1)
                    {
                        for (var i = 1; i < 7; i++)
                            alphaPalette[i + 1] = (byte)(((7 - i) * a0 + i * a1) / 7);
                    }
                    else
                    {
                        for (var i = 1; i < 5; i++)
                            alphaPalette[i + 1] = (byte)(((5 - i) * a0 + i * a1) / 5);
                        alphaPalette[6] = 0;
                        alphaPalette[7] = 255;
                    }
                    long bits = 0;
                    for (var i = 2; i < 8; i++)
                        bits |= (long)block[i] << (8 * (i - 2));
                    for (var i = 0; i < 16; i++)
                        alphas[i] = alphaPalette[(int)(bits >> (3 * i)) & 7];
                    colour = block[8..];
                }

                var c0 = BinaryPrimitives.ReadUInt16LittleEndian(colour);
                var c1 = BinaryPrimitives.ReadUInt16LittleEndian(colour[2..]);
                Colour(c0, palette, 0);
                Colour(c1, palette, 4);
                if (c0 > c1 || kind != DxtKind.Dxt1)
                {
                    for (var k = 0; k < 4; k++)
                    {
                        palette[8 + k] = (byte)((2 * palette[k] + palette[4 + k]) / 3);
                        palette[12 + k] = (byte)((palette[k] + 2 * palette[4 + k]) / 3);
                    }
                }
                else
                {
                    for (var k = 0; k < 4; k++)
                    {
                        palette[8 + k] = (byte)((palette[k] + palette[4 + k]) / 2);
                        palette[12 + k] = 0;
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
                        var cell = py * 4 + px;
                        var entry = (int)(indices >> (2 * cell)) & 3;
                        var o = (y * width + x) * 4;
                        rgba[o] = palette[entry * 4];
                        rgba[o + 1] = palette[entry * 4 + 1];
                        rgba[o + 2] = palette[entry * 4 + 2];
                        rgba[o + 3] = kind == DxtKind.Dxt1 && entry == 3 && c0 <= c1 ? (byte)0 : alphas[cell];
                    }
                }
            }
        }
    }

    private static void Colour(ushort c, Span<byte> into, int at)
    {
        into[at] = (byte)((c >> 11) * 255 / 31);
        into[at + 1] = (byte)(((c >> 5) & 0x3F) * 255 / 63);
        into[at + 2] = (byte)((c & 0x1F) * 255 / 31);
        into[at + 3] = 255;
    }
}
