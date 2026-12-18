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
