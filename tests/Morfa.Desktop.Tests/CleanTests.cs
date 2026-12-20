// Clean: without Tesseract the page is shown and the tool says what is missing; with it, the covering writes a copy.

using Avalonia.Headless.XUnit;
using ImageMagick;
using Morfa.Converters.Ocr;
using Morfa.Desktop.Services;
using Morfa.Desktop.ViewModels;
using Morfa.Domain.Localization;
using Morfa.Domain.Presets;

namespace Morfa.Desktop.Tests;

public class CleanTests
{
    [AvaloniaFact]
    public async Task Without_Tesseract_the_page_is_shown_and_said()
    {
        Assert.SkipUnless(TesseractConverter.Locate() is null, "Tesseract is installed here.");
        TestServices.EnsureInitialized("en");
        var dir = Directory.CreateTempSubdirectory("morfa-clean-");
        try
        {
            var png = Path.Combine(dir.FullName, "page.png");
            using (var image = new MagickImage(MagickColors.White, 32, 32))
                image.Write(png, MagickFormat.Png);
            var vm = new CleanViewModel([png], new Preset { TargetFormat = "png" }, AppHost.Get<ILocalizer>());

            await vm.LoadAsync();

            Assert.Equal("Reading the text on a page needs Tesseract. Install it under Settings > Engines.", vm.Status);
            Assert.NotNull(vm.Preview);
            vm.Dispose();
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task Covering_writes_a_copy_with_the_boxes_black()
    {
        TestServices.EnsureInitialized("en");
        var dir = Directory.CreateTempSubdirectory("morfa-clean-");
        try
        {
            var png = Path.Combine(dir.FullName, "page.png");
            using (var image = new MagickImage(MagickColors.White, 40, 40))
                image.Write(png, MagickFormat.Png);
            var preset = new Preset { TargetFormat = "png", Output = { FileNamePattern = "{name}_cleaned" } };
            var vm = new CleanViewModel([png], preset, AppHost.Get<ILocalizer>());

            await vm.CoverAsync([new Morfa.Converters.Sensitive.SensitiveBox("email", 10, 10, 20, 10)]);

            var output = Path.Combine(dir.FullName, "page_cleaned.png");
            Assert.True(File.Exists(output), vm.Status);
            using var covered = new MagickImage(output);
            using var pixels = covered.GetPixels();
            var rgba = pixels.ToByteArray(PixelMapping.RGBA)!;
            Assert.Equal(0, rgba[(15 * 40 + 15) * 4]);       // inside the box: black
            Assert.Equal(255, rgba[(35 * 40 + 35) * 4]);     // outside: still white
            vm.Dispose();
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
