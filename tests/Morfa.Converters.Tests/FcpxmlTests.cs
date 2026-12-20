// FCPXML to Final Cut Pro 7 XML: the timeline's clips placed at their frames.

using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class FcpxmlTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    private const string Timeline = """
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE fcpxml>
        <fcpxml version="1.9">
          <resources>
            <format id="r1" name="FFVideoFormat1080p30" frameDuration="1/30s" width="1920" height="1080"/>
            <asset id="r2" name="shot-one" duration="10s" src="file:///media/shot-one.mov"/>
            <asset id="r3" name="shot-two" duration="5s">
              <media-rep src="file:///media/shot-two.mov"/>
            </asset>
          </resources>
          <library>
            <event name="Edit">
              <project name="Cut">
                <sequence name="Scene 1" format="r1" duration="8s">
                  <spine>
                    <asset-clip ref="r2" offset="0s" duration="5s"/>
                    <gap offset="5s" duration="1s"/>
                    <asset-clip ref="r3" offset="6s" duration="2s"/>
                  </spine>
                </sequence>
              </project>
            </event>
          </library>
        </fcpxml>
        """;

    [Fact]
    public async Task An_FCPXML_timeline_becomes_xmeml()
    {
        var dir = fx.NewFolder();
        var fcpxml = Path.Combine(dir, "edit.fcpxml");
        File.WriteAllText(fcpxml, Timeline);

        var job = await fx.ConvertAsync([fcpxml], new Preset { TargetFormat = "fcp7xml" });

        Assert.True(job.State == JobState.Completed, $"{job.Files[0].ErrorKey} {job.Files[0].ErrorDetail}");
        var output = job.Outputs.Single();
        Assert.EndsWith(".xml", output);
        var xml = System.Xml.Linq.XDocument.Parse(File.ReadAllText(output).Replace("<!DOCTYPE xmeml>", ""));
        Assert.Equal("xmeml", xml.Root!.Name.LocalName);
        var clips = xml.Descendants("clipitem").ToList();
        Assert.Equal(2, clips.Count);
        Assert.Equal("shot-one", clips[0].Element("name")!.Value);
        Assert.Equal("0", clips[0].Element("start")!.Value);
        Assert.Equal("150", clips[0].Element("end")!.Value);     // five seconds at 30
        Assert.Equal("180", clips[1].Element("start")!.Value);   // six seconds at 30 (the gap moved it)
        Assert.Equal("240", clips[1].Element("end")!.Value);
        Assert.Contains(xml.Descendants("pathurl"), element => element.Value.EndsWith("shot-two.mov", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_file_that_is_not_FCPXML_is_refused()
    {
        var dir = fx.NewFolder();
        var path = Path.Combine(dir, "fake.fcpxml");
        File.WriteAllText(path, "<not-a-timeline/>");

        var job = await fx.ConvertAsync([path], new Preset { TargetFormat = "fcp7xml" });

        Assert.Equal(JobState.Failed, job.State);
    }
}
