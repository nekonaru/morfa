// Colour palettes: PAL variants read, GPL and ACT written, hex lists and a swatch picture.

using Morfa.Converters.Data;
using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class PaletteTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    private static string JascPal(string folder)
    {
        var path = Path.Combine(folder, "colours.pal");
        File.WriteAllText(path, "JASC-PAL\r\n0100\r\n3\r\n255 0 0\r\n0 255 0\r\n0 0 255\r\n");
        return path;
    }

    [Fact]
    public async Task A_JASC_palette_becomes_GPL_ACT_and_hex_lists()
    {
        var dir = fx.NewFolder();
        var pal = JascPal(dir);

        var gpl = await fx.ConvertAsync([pal], new Preset { TargetFormat = "gpl" });
        Assert.Equal(JobState.Completed, gpl.State);
        var text = File.ReadAllText(gpl.Outputs.Single());
        Assert.StartsWith("GIMP Palette", text);
        Assert.Contains("255   0   0", text);
        Assert.Contains("0   0 255", text);

        var act = await fx.ConvertAsync([pal], new Preset { TargetFormat = "act" });
        var bytes = File.ReadAllBytes(act.Outputs.Single());
        Assert.Equal(768, bytes.Length);
        Assert.Equal((255, 0, 0), (bytes[0], bytes[1], bytes[2]));
        Assert.Equal((0, 0, 255), (bytes[6], bytes[7], bytes[8]));

        var json = await fx.ConvertAsync([pal], new Preset { TargetFormat = "json" });
        Assert.Contains("#00FF00", File.ReadAllText(json.Outputs.Single()));
    }

    [Fact]
    public async Task A_raw_palette_becomes_a_swatch_picture()
    {
        var dir = fx.NewFolder();
        var raw = Path.Combine(dir, "raw.pal");
        File.WriteAllBytes(raw, [255, 0, 0, 0, 255, 0]);

        var png = await fx.ConvertAsync([raw], new Preset { TargetFormat = "png" });

        Assert.Equal(JobState.Completed, png.State);
        using var image = new ImageMagick.MagickImage(png.Outputs.Single());
        Assert.Equal(16 * 16u, image.Width); // one row of 16 cells for two colours
    }

    [Fact]
    public async Task An_empty_palette_is_refused()
    {
        var dir = fx.NewFolder();
        var empty = Path.Combine(dir, "empty.pal");
        File.WriteAllBytes(empty, []);

        var job = await fx.ConvertAsync([empty], new Preset { TargetFormat = "gpl" });

        Assert.Equal(JobState.Failed, job.State);
    }
}
