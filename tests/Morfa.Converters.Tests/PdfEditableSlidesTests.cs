// PDF to PPTX: the editable variant puts the page's text in text boxes over the picture.

using System.IO.Compression;
using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class PdfEditableSlidesTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    private async Task<string> TextPdf()
    {
        var dir = fx.NewFolder();
        var md = Path.Combine(dir, "note.md");
        File.WriteAllText(md, "# Title\n\nHello editable text\n");
        var job = await fx.ConvertAsync([md], new Preset { TargetFormat = "pdf" });
        return job.Outputs.Single();
    }

    private static string Slide(string pptx)
    {
        using var zip = ZipFile.OpenRead(pptx);
        using var reader = new StreamReader(zip.Entries.First(e => e.FullName == "ppt/slides/slide1.xml").Open());
        return reader.ReadToEnd();
    }

    [Fact]
    public async Task Editable_slides_carry_the_page_text_as_text_boxes()
    {
        var pdf = await TextPdf();

        var job = await fx.ConvertAsync([pdf], new Preset { TargetFormat = "pptx", Pdf = { EditableSlides = true } });

        Assert.True(job.State == JobState.Completed, $"{job.Files[0].ErrorKey} {job.Files[0].ErrorDetail}");
        var pptx = job.Outputs.Single();
        var slide = Slide(pptx);
        Assert.Contains("txBox", slide);
        Assert.Contains("Hello editable text", slide);
        // The picture stays under the text.
        Assert.Contains("<p:pic>", slide);
        // And the whole package is valid according to the Open XML SDK.
        using var presentation = DocumentFormat.OpenXml.Packaging.PresentationDocument.Open(pptx, false);
        var errors = new DocumentFormat.OpenXml.Validation.OpenXmlValidator(
                DocumentFormat.OpenXml.FileFormatVersions.Microsoft365)
            .Validate(presentation, TestContext.Current.CancellationToken)
            .ToList();
        Assert.True(errors.Count == 0, string.Join("\n", errors.Select(e => e.Description)));
    }

    [Fact]
    public async Task Without_the_option_a_slide_is_one_picture()
    {
        var pdf = await TextPdf();

        var job = await fx.ConvertAsync([pdf], new Preset { TargetFormat = "pptx" });

        Assert.Equal(JobState.Completed, job.State);
        var slide = Slide(job.Outputs.Single());
        Assert.DoesNotContain("txBox", slide);
        Assert.Contains("<p:pic>", slide);
    }
}
