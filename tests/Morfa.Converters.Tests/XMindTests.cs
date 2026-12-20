// XMind: a crafted archive with content.json drawn as an SVG mind map, nested topics included.

using System.IO.Compression;
using System.Text;
using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class XMindTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    private static string Map(string folder)
    {
        var path = Path.Combine(folder, "map.xmind");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        var entry = zip.CreateEntry("content.json");
        using var stream = entry.Open();
        stream.Write(Encoding.UTF8.GetBytes("""
            [ { "title": "Plan",
                "rootTopic": { "title": "Launch", "children": {
                  "attached": [
                    { "title": "Build", "children": { "attached": [ { "title": "Tests" } ] } },
                    { "title": "Ship" } ] } } } ]
            """));
        return path;
    }

    [Fact]
    public async Task A_mind_map_becomes_an_SVG()
    {
        var dir = fx.NewFolder();
        var xmind = Map(dir);

        var job = await fx.ConvertAsync([xmind], new Preset { TargetFormat = "svg" });

        Assert.True(job.State == JobState.Completed, $"{job.Files[0].ErrorKey} {job.Files[0].ErrorDetail}");
        var svg = File.ReadAllText(job.Outputs.Single());
        Assert.Contains("<svg", svg);
        Assert.Contains("Launch", svg);
        Assert.Contains("Tests", svg);
        Assert.Contains("<path", svg); // the links
    }

    [Fact]
    public async Task An_archive_without_content_is_refused()
    {
        var dir = fx.NewFolder();
        var path = Path.Combine(dir, "empty.xmind");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            zip.CreateEntry("metadata.json");

        var job = await fx.ConvertAsync([path], new Preset { TargetFormat = "svg" });

        Assert.Equal(JobState.Failed, job.State);
    }
}
