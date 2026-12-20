// FON (Windows bitmap fonts): a real system .fon read and turned into a TrueType font that Skia accepts and draws.

using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;
using SkiaSharp;

namespace Morfa.Converters.Tests;

public class FonTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    /// <summary>A bitmap font Windows ships, when the test machine has one.</summary>
    private static string? Sample()
    {
        if (!OperatingSystem.IsWindows() || !Directory.Exists(@"C:\Windows\Fonts"))
            return null;
        return Directory.EnumerateFiles(@"C:\Windows\Fonts", "*.fon").Order(StringComparer.Ordinal).FirstOrDefault();
    }

    [Fact]
    public async Task A_bitmap_font_becomes_a_drawable_TrueType_font()
    {
        Assert.SkipUnless(Sample() is not null, "No Windows .fon file on this machine.");
        var dir = fx.NewFolder();
        var source = Path.Combine(dir, "sample.fon");
        File.Copy(Sample()!, source);

        var job = await fx.ConvertAsync([source], new Preset { TargetFormat = "ttf" });

        Assert.True(job.State == JobState.Completed, $"{job.Files[0].ErrorKey} {job.Files[0].ErrorDetail}");
        Assert.NotEmpty(job.Outputs);
        foreach (var output in job.Outputs)
        {
            var bytes = File.ReadAllBytes(output);
            using var typeface = SKTypeface.FromData(SKData.CreateCopy(bytes));
            Assert.NotNull(typeface);
            using var bitmap = new SKBitmap(new SKImageInfo(96, 96));
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(SKColors.White);
                using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
                using var font = new SKFont(typeface, 48);
                canvas.DrawText("A", 8, 64, SKTextAlign.Left, font, paint);
            }
            var ink = 0;
            for (var y = 0; y < bitmap.Height; y++)
                for (var x = 0; x < bitmap.Width; x++)
                    if (bitmap.GetPixel(x, y).Red < 128)
                        ink++;
            Assert.True(ink > 0, $"{Path.GetFileName(output)} draws no glyph");
        }
    }

    [Fact]
    public async Task A_file_that_is_not_a_font_is_refused()
    {
        var dir = fx.NewFolder();
        var fake = Path.Combine(dir, "fake.fon");
        File.WriteAllText(fake, "not a font");

        var job = await fx.ConvertAsync([fake], new Preset { TargetFormat = "ttf" });

        Assert.Equal(JobState.Failed, job.State);
    }
}
