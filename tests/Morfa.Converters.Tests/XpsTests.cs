// XPS: a small OPC package whose fixed page holds two glyph lines, read into the document model.

using System.IO.Compression;
using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class XpsTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    private const string Namespace = "http://schemas.microsoft.com/xps/2005/06";

    private static void WriteXps(string path)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Part(string name, string xml)
        {
            var entry = zip.CreateEntry(name);
            using var stream = entry.Open();
            using var writer = new StreamWriter(stream);
            writer.Write(xml);
        }
        Part("FixedDocumentSequence.fdseq",
            $"<FixedDocumentSequence xmlns=\"{Namespace}\"><DocumentReference Source=\"/Documents/1/FixedDocument.fdoc\"/></FixedDocumentSequence>");
        Part("Documents/1/FixedDocument.fdoc",
            $"<FixedDocument xmlns=\"{Namespace}\"><PageContent Source=\"Pages/1.fpage\"/></FixedDocument>");
        Part("Documents/1/Pages/1.fpage",
            $"<FixedPage xmlns=\"{Namespace}\" Width=\"816\" Height=\"1056\">"
            + "<Glyphs OriginX=\"96\" OriginY=\"96\" UnicodeString=\"Hello XPS\" FontRenderingEmSize=\"24\" Fill=\"#ff000000\"/>"
            + "<Glyphs OriginX=\"96\" OriginY=\"140\" UnicodeString=\"Second line\" FontRenderingEmSize=\"24\"/>"
            + "</FixedPage>");
    }

    [Fact]
    public async Task An_XPS_package_becomes_a_text_document()
    {
        var dir = fx.NewFolder();
        var xps = Path.Combine(dir, "page.xps");
        WriteXps(xps);

        var job = await fx.ConvertAsync([xps], new Preset { TargetFormat = "txt" });

        Assert.True(job.State == JobState.Completed, $"{job.Files[0].ErrorKey} {job.Files[0].ErrorDetail}");
        var text = File.ReadAllText(job.Outputs.Single());
        Assert.Contains("Hello XPS", text);
        Assert.Contains("Second line", text);
        // Two lines stay two lines.
        Assert.True(text.IndexOf("Hello XPS", StringComparison.Ordinal) < text.IndexOf("Second line", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_XPS_without_a_sequence_is_refused()
    {
        var dir = fx.NewFolder();
        var xps = Path.Combine(dir, "empty.xps");
        using (var zip = ZipFile.Open(xps, ZipArchiveMode.Create))
            zip.CreateEntry("readme.txt");

        var job = await fx.ConvertAsync([xps], new Preset { TargetFormat = "txt" });

        Assert.Equal(JobState.Failed, job.State);
    }
}
