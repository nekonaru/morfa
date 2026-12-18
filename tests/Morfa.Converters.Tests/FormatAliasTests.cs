// New formats that ride on existing engines: ZIP-shaped packages through 7-Zip and Krita documents through
// ImageMagick's merged picture.

using System.IO.Compression;
using ImageMagick;
using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class FormatAliasTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    [Theory]
    [InlineData("mcpack")]
    [InlineData("nupkg")]
    [InlineData("mrpack")]
    public async Task Zip_shaped_packages_extract(string extension)
    {
        var dir = fx.NewFolder();
        var source = Path.Combine(dir, "inner.txt");
        File.WriteAllText(source, "hello");
        var package = Path.Combine(dir, "pack." + extension);
        using (var zip = ZipFile.Open(package, ZipArchiveMode.Create))
        {
            zip.CreateEntryFromFile(source, "inner.txt");
        }

        var job = await fx.ConvertAsync([package], new Preset { TargetFormat = "zip" });

        Assert.Equal(JobState.Completed, job.State);
        using var output = ZipFile.OpenRead(job.Outputs.Single());
        Assert.Contains(output.Entries, e => e.FullName == "inner.txt");
    }

    [Fact]
    public async Task A_Krita_document_converts_its_merged_picture()
    {
        var dir = fx.NewFolder();
        var png = EngineFixture.MakeImage(dir, "merged.png", MagickFormat.Png);
        var kra = Path.Combine(dir, "painting.kra");
        using (var zip = ZipFile.Open(kra, ZipArchiveMode.Create))
        {
            zip.CreateEntryFromFile(png, "mergedimage.png");
            var preview = zip.CreateEntry("preview.png");
            using var stream = preview.Open();
            stream.Write([0x89, 0x50, 0x4E, 0x47]);
        }

        var job = await fx.ConvertAsync([kra], new Preset { TargetFormat = "jpg" });

        Assert.Equal(JobState.Completed, job.State);
        using var image = new MagickImage(job.Outputs.Single());
        Assert.Equal(320u, image.Width);
        Assert.Equal(200u, image.Height);
    }

    [Fact]
    public async Task An_SRTM_tile_becomes_a_gray_relief()
    {
        var dir = fx.NewFolder();
        var hgt = Path.Combine(dir, "N00E000.hgt");
        // 4x4 samples, big-endian metres: a ramp from 100 to 400.
        var heights = Enumerable.Range(0, 16).Select(i => (short)(100 + i * 20)).ToArray();
        var bytes = new byte[heights.Length * 2];
        for (var i = 0; i < heights.Length; i++)
        {
            bytes[i * 2] = (byte)(heights[i] >> 8);
            bytes[i * 2 + 1] = (byte)(heights[i] & 0xFF);
        }
        File.WriteAllBytes(hgt, bytes);

        var job = await fx.ConvertAsync([hgt], new Preset { TargetFormat = "png" });

        Assert.Equal(JobState.Completed, job.State);
        using var image = new MagickImage(job.Outputs.Single());
        Assert.Equal(4u, image.Width);
        Assert.Equal(4u, image.Height);
        using var pixels = image.GetPixels();
        var rgba = pixels.ToByteArray(PixelMapping.RGBA)!;
        Assert.Equal(0, rgba[0]);                       // lowest height
        Assert.Equal(255, rgba[(3 * 4 + 3) * 4]);       // highest height
    }

    [Fact]
    public async Task A_CALS_drawing_converts_to_png()
    {
        var dir = fx.NewFolder();
        var cal = Path.Combine(dir, "drawing.cal");
        using (var source = new MagickImage(MagickColors.White, 64, 32))
        {
            source.Draw(new ImageMagick.Drawing.Drawables().FillColor(MagickColors.Black).Rectangle(8, 8, 40, 24));
            source.Write(cal, MagickFormat.Cal);
        }

        var job = await fx.ConvertAsync([cal], new Preset { TargetFormat = "png" });

        Assert.Equal(JobState.Completed, job.State);
        using var image = new MagickImage(job.Outputs.Single());
        Assert.Equal(64u, image.Width);
        Assert.Equal(32u, image.Height);
    }

    [Fact]
    public async Task A_damaged_SRTM_tile_is_refused()
    {
        var dir = fx.NewFolder();
        var hgt = Path.Combine(dir, "broken.hgt");
        File.WriteAllBytes(hgt, [0, 1, 0, 2, 0]);

        var job = await fx.ConvertAsync([hgt], new Preset { TargetFormat = "png" });

        Assert.Equal(JobState.Failed, job.State);
    }

    [Fact]
    public async Task A_Krita_document_without_a_picture_is_refused()
    {
        var dir = fx.NewFolder();
        var kra = Path.Combine(dir, "empty.kra");
        using (var zip = ZipFile.Open(kra, ZipArchiveMode.Create))
        {
            zip.CreateEntry("maindoc.xml");
        }

        var job = await fx.ConvertAsync([kra], new Preset { TargetFormat = "png" });

        Assert.Equal(JobState.Failed, job.State);
    }
}
