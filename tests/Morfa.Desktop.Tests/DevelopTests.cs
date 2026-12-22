// Develop: the save writes the developed picture where the preset says.

using Avalonia.Headless.XUnit;
using ImageMagick;
using Morfa.Desktop.Services;
using Morfa.Desktop.ViewModels;
using Morfa.Domain.Localization;
using Morfa.Domain.Presets;

namespace Morfa.Desktop.Tests;

public class DevelopTests
{
    [AvaloniaFact]
    public async Task Saving_writes_a_developed_copy_next_to_the_original()
    {
        TestServices.EnsureInitialized("en");
        var dir = Directory.CreateTempSubdirectory("morfa-develop-");
        try
        {
            var png = Path.Combine(dir.FullName, "photo.png");
            using (var image = new MagickImage(new MagickColor(100, 100, 100), 16, 16))
                image.Write(png, MagickFormat.Png);
            var preset = new Preset { TargetFormat = "jpg", Output = { FileNamePattern = "{name}_developed" } };
            var vm = new DevelopViewModel([png], preset, AppHost.Get<ILocalizer>()) { Exposure = 1 };

            await vm.SaveAsync();

            var output = Path.Combine(dir.FullName, "photo_developed.jpg");
            Assert.True(File.Exists(output), vm.Status);
            using var developed = new MagickImage(output);
            Assert.True(developed.GetPixels().ToByteArray(PixelMapping.RGB)![0] > 100, "exposure should brighten it");
            vm.Dispose();
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public void Neutral_settings_are_neutral()
    {
        var dir = Directory.CreateTempSubdirectory("morfa-develop-vm-");
        try
        {
            var png = Path.Combine(dir.FullName, "photo.png");
            using (var image = new MagickImage(MagickColors.Gray, 8, 8))
                image.Write(png, MagickFormat.Png);
            var vm = new DevelopViewModel([png], new Preset { TargetFormat = "png" }, AppHost.Get<ILocalizer>());
            Assert.True(vm.Settings.IsNeutral);
            vm.Contrast = 25;
            Assert.False(vm.Settings.IsNeutral);
            vm.ResetCommand.Execute(null);
            Assert.True(vm.Settings.IsNeutral);
            vm.Dispose();
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
