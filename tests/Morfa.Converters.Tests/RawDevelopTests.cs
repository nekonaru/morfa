// Develop RAW: the adjustments applied to a picture, in a fixed order.

using ImageMagick;
using Morfa.Converters.Magick;

namespace Morfa.Converters.Tests;

public class RawDevelopTests
{
    private static MagickImage Grey(byte level = 100) =>
        new(new MagickColor(level, level, level), 8, 8);

    [Fact]
    public void Exposure_one_stop_doubles_the_light()
    {
        using var image = Grey();
        RawDevelop.Apply(image, new DevelopSettings { Exposure = 1 });
        Assert.Equal(200, (int)image.GetPixels().ToByteArray(PixelMapping.RGB)![0]);
    }

    [Fact]
    public void Saturation_minus_100_is_black_and_white()
    {
        using var image = new MagickImage(new MagickColor(200, 60, 30), 4, 4);
        RawDevelop.Apply(image, new DevelopSettings { Saturation = -100 });
        var pixel = image.GetPixels().ToByteArray(PixelMapping.RGB)!;
        Assert.Equal(pixel[0], pixel[1]);
        Assert.Equal(pixel[1], pixel[2]);
    }

    [Fact]
    public void Warmer_raises_red_and_lowers_blue()
    {
        using var image = Grey();
        RawDevelop.Apply(image, new DevelopSettings { Temperature = 50 });
        var pixel = image.GetPixels().ToByteArray(PixelMapping.RGB)!;
        Assert.True(pixel[0] > pixel[2], $"red {pixel[0]} blue {pixel[2]}");
    }

    [Fact]
    public void Neutral_settings_keep_the_picture()
    {
        using var image = Grey();
        var before = image.GetPixels().ToByteArray(PixelMapping.RGB)!;
        Assert.True(new DevelopSettings().IsNeutral);
        RawDevelop.Apply(image, new DevelopSettings());
        Assert.Equal(before, image.GetPixels().ToByteArray(PixelMapping.RGB));
    }

    [Fact]
    public void Shadows_brighten_the_dark_tones()
    {
        using var dark = new MagickImage(new MagickColor(30, 30, 30), 4, 4);
        using var lifted = new MagickImage(new MagickColor(30, 30, 30), 4, 4);
        RawDevelop.Apply(lifted, new DevelopSettings { Shadows = 100 });
        Assert.True(lifted.GetPixels().ToByteArray(PixelMapping.RGB)![0] > dark.GetPixels().ToByteArray(PixelMapping.RGB)![0]);
    }
}
