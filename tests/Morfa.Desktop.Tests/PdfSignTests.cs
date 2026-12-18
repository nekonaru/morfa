// Sign PDF: the signature window writes a signed copy and leaves the source untouched.

using Avalonia.Headless.XUnit;
using Morfa.Desktop.Services;
using Morfa.Desktop.ViewModels;
using Morfa.Domain.Localization;
using Morfa.Domain.Presets;

namespace Morfa.Desktop.Tests;

public class PdfSignTests
{
    [AvaloniaFact]
    public async Task Signing_writes_a_copy_and_leaves_the_source_alone()
    {
        TestServices.EnsureInitialized("en");
        var dir = Directory.CreateTempSubdirectory("morfa-sign-");
        try
        {
            var pdf = Path.Combine(dir.FullName, "doc.pdf");
            using (var document = new PdfSharp.Pdf.PdfDocument())
            {
                document.AddPage();
                document.AddPage();
                document.Save(pdf);
            }
            var before = File.ReadAllBytes(pdf);
            var vm = new PdfSignViewModel([pdf], new Preset { Output = { FileNamePattern = "{name}_signed" } },
                AppHost.Get<ILocalizer>())
            {
                Typed = "Morfa",
                PositionX = 0.2,
                PositionY = 0.5,
            };

            await vm.ApplyAsync();

            var signed = Path.Combine(dir.FullName, "doc_signed.pdf");
            Assert.True(File.Exists(signed), vm.Status);
            Assert.NotEqual(before.Length, File.ReadAllBytes(signed).Length);
            Assert.Equal(before, File.ReadAllBytes(pdf));
            Assert.Equal("doc_signed.pdf", Path.GetFileName(vm.Status.Replace("Signed copy saved: ", "")));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
