// Paint.NET: the layer chunk reader (gzip and stored, out of order, bounded) and the blend formulas, tested without
// the NRBF document (which needs a real .pdn fixture).

using System.IO.Compression;
using Morfa.Converters.Magick;
using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class PaintNetTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    /// <summary>One layer as Paint.NET writes it: format byte, chunk size, then chunks (number, size, bytes, big-endian).</summary>
    private static byte[] Layer(byte[] pixels, int chunkSize, bool compressed, IEnumerable<(int Number, byte[] Data)> chunks)
    {
        using var stream = new MemoryStream();
        stream.WriteByte(compressed ? (byte)0 : (byte)1);
        Write(stream, (uint)chunkSize);
        foreach (var (number, data) in chunks)
        {
            Write(stream, (uint)number);
            Write(stream, (uint)data.Length);
            stream.Write(data);
        }
        return stream.ToArray();

        static void Write(Stream stream, uint value)
        {
            Span<byte> bytes = stackalloc byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
            stream.Write(bytes);
        }
    }

    private static byte[] Gzip(byte[] data)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true))
            gzip.Write(data);
        return output.ToArray();
    }

    [Fact]
    public void Chunks_out_of_order_are_assembled()
    {
        var first = Enumerable.Repeat((byte)1, 4096).ToArray();
        var second = Enumerable.Repeat((byte)2, 4096).ToArray();
        // The second chunk comes first in the file.
        using var data = new MemoryStream(Layer([.. first, .. second], 4096, compressed: true,
            [(1, Gzip(second)), (0, Gzip(first))]));

        var pixels = PaintNetImage.ReadLayer(data, 8192);

        Assert.Equal(4096, pixels.Count(p => p == 1));
        Assert.Equal(4096, pixels.Count(p => p == 2));
        Assert.Equal(1, pixels[0]);
        Assert.Equal(2, pixels[^1]);
    }

    [Fact]
    public void A_stored_layer_is_read()
    {
        using var data = new MemoryStream(Layer([9, 8, 7, 6], 4096, compressed: false, [(0, [9, 8, 7, 6])]));

        Assert.Equal([9, 8, 7, 6], PaintNetImage.ReadLayer(data, 4));
    }

    [Fact]
    public void A_chunk_that_unpacks_to_more_than_its_share_is_refused()
    {
        // The chunk holds 8 bytes of pixels but the layer only wants 4: extra data would be a bomb.
        using var data = new MemoryStream(Layer([1, 2, 3, 4], 4096, compressed: true, [(0, Gzip([1, 2, 3, 4, 5, 6, 7, 8]))]));

        Assert.Throws<InvalidDataException>(() => PaintNetImage.ReadLayer(data, 4));
    }

    [Fact]
    public void A_repeated_chunk_number_is_refused()
    {
        using var data = new MemoryStream(Layer([1, 2], 4096, compressed: false, [(0, [1]), (0, [2])]));

        Assert.Throws<InvalidDataException>(() => PaintNetImage.ReadLayer(data, 2));
    }

    [Fact]
    public void Normal_blending_puts_an_opaque_layer_over_the_canvas()
    {
        byte[] canvas = [10, 20, 30, 255];
        byte[] top = [200, 100, 50, 255];

        PaintNetImage.Blend(canvas, top, 255, PaintNetImage.BlendMode.Normal);

        Assert.Equal([200, 100, 50, 255], canvas);
    }

    [Fact]
    public void Half_opacity_mixes_the_two_colours()
    {
        byte[] canvas = [0, 0, 0, 255];
        byte[] top = [255, 255, 255, 255];

        PaintNetImage.Blend(canvas, top, 128, PaintNetImage.BlendMode.Normal);

        Assert.InRange(canvas[0], 127, 129);
        Assert.Equal(255, canvas[3]);
    }

    [Fact]
    public void Multiply_darkens_and_screen_lightens()
    {
        byte[] multiply = [200, 200, 200, 255];
        PaintNetImage.Blend(multiply, [100, 100, 100, 255], 255, PaintNetImage.BlendMode.Multiply);
        byte[] screen = [100, 100, 100, 255];
        PaintNetImage.Blend(screen, [100, 100, 100, 255], 255, PaintNetImage.BlendMode.Screen);

        Assert.True(multiply[0] < 100);
        Assert.True(screen[0] > 100);
    }

    [Fact]
    public async Task A_file_that_is_not_a_PDN_is_refused()
    {
        var dir = fx.NewFolder();
        var path = Path.Combine(dir, "fake.pdn");
        File.WriteAllText(path, "not a paint.net file");

        var job = await fx.ConvertAsync([path], new Preset { TargetFormat = "png" });

        Assert.Equal(JobState.Failed, job.State);
    }
}
