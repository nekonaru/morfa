// PGS picture subtitles: the segment stream decoded into captions, the RLE decoder, and the OCR refusal without
// Tesseract. The OCR itself runs only where Tesseract is installed (skipped otherwise).

using System.Buffers.Binary;
using System.Text;
using Morfa.Converters.Ocr;
using Morfa.Converters.Subtitles;
using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class SupTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    /// <summary>
    /// A .sup with one display set: palette, a 2x2 object of colour 1, a window and a composition at 1 s, then a
    /// clearing composition at 2 s.
    /// </summary>
    private static byte[] Captions()
    {
        using var stream = new MemoryStream();
        void Segment(byte type, uint pts, params byte[] payload)
        {
            stream.Write("PG"u8);
            Span<byte> number = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(number, pts);
            stream.Write(number);
            stream.Write(number); // DTS
            stream.WriteByte(type);
            Span<byte> size = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(size, (ushort)payload.Length);
            stream.Write(size);
            stream.Write(payload);
        }

        // Composition 1: epoch start, object 0 in window 0 at (10, 20); then its window, palette and object.
        // (video width, height, frame rate, composition number, state, palette update, palette id, object count)
        Segment(0x16, 90000, [0x07, 0x80, 0x04, 0x38, 0x19, 0, 1, 0x80, 0, 0, 1, 0, 0, 0, 0, 10, 0, 20]);
        // Window 0 at (0, 0).
        Segment(0x17, 0, [1, 0, 0, 0, 0, 0, 100, 0, 100]);
        // Palette 0: index 1 is white, fully opaque.
        Segment(0x14, 0, [0, 0, 1, 235, 128, 128, 255]);
        // Object 0: 2x2, one fragment (first and last).
        Segment(0x15, 0, [0, 0, 0, 0xC0, 0, 0, 8, 0, 2, 0, 2, 1, 1, 0, 0, 1, 1, 0, 0]);
        Segment(0x80, 90000);
        // Composition 2: nothing shown.
        Segment(0x16, 180000, [0x07, 0x80, 0x04, 0x38, 0x19, 0, 1, 0x80, 0, 0, 0]);
        Segment(0x80, 180000);
        return stream.ToArray();
    }

    [Fact]
    public async Task A_sup_becomes_timed_captions()
    {
        var dir = fx.NewFolder();
        var sup = Path.Combine(dir, "film.sup");
        File.WriteAllBytes(sup, Captions());

        var captions = PgsReader.Read(sup, TestContext.Current.CancellationToken);

        var caption = Assert.Single(captions);
        Assert.Equal(TimeSpan.FromSeconds(1), caption.Start);
        Assert.Equal(TimeSpan.FromSeconds(2), caption.End);
        var bitmap = Assert.Single(caption.Objects);
        Assert.Equal((10, 20, 2, 2), (bitmap.X, bitmap.Y, bitmap.Width, bitmap.Height));
        Assert.Equal(255, bitmap.Rgba[3]);        // opaque
        Assert.True(bitmap.Rgba[0] > 200);        // white
    }

    [Fact]
    public void The_RLE_decoder_reads_runs_and_lines()
    {
        // One literal pixel, a transparent run of 2, a colour-2 run of 3, end of line, then 4 pixels of colour 1.
        byte[] rle = [5, 0, 0x02, 0, 0x83, 2, 0, 0, 1, 1, 1, 1];
        var pixels = PgsReader.DecodeRle(rle, 6, 2);

        Assert.Equal([5, 0, 0, 2, 2, 2], pixels.Take(6));
        Assert.Equal([1, 1, 1, 1, 0, 0], pixels.Skip(6));
    }

    [Fact]
    public async Task Without_Tesseract_the_route_is_not_offered()
    {
        Assert.SkipUnless(TesseractConverter.Locate() is null, "Tesseract is installed here.");
        var dir = fx.NewFolder();
        var sup = Path.Combine(dir, "film.sup");
        File.WriteAllBytes(sup, Captions());

        var job = await fx.ConvertAsync([sup], new Preset { TargetFormat = "srt" });

        Assert.Equal(JobState.Failed, job.State);
        Assert.Equal("error.no_route", job.Files[0].ErrorKey);
    }
}
