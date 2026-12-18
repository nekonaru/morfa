// OpenStreetMap extracts: tagged nodes as points, ways as lines or (closed, tagged as areas) polygons.

using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class OsmTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    private const string Map = """
        <?xml version="1.0" encoding="UTF-8"?>
        <osm version="0.6" generator="test">
          <node id="1" lat="52.5200" lon="13.4050"><tag k="amenity" v="cafe"/></node>
          <node id="2" lat="52.5200" lon="13.4060"/>
          <node id="3" lat="52.5210" lon="13.4060"/>
          <node id="4" lat="52.5210" lon="13.4050"/>
          <node id="5" lat="52.5190" lon="13.4040"/>
          <way id="10">
            <nd ref="2"/><nd ref="3"/><nd ref="5"/>
            <tag k="highway" v="residential"/>
          </way>
          <way id="11">
            <nd ref="2"/><nd ref="3"/><nd ref="4"/><nd ref="2"/>
            <tag k="building" v="yes"/>
          </way>
        </osm>
        """;

    [Fact]
    public async Task Nodes_and_ways_become_geojson_features()
    {
        var dir = fx.NewFolder();
        var osm = Path.Combine(dir, "map.osm");
        File.WriteAllText(osm, Map);

        var job = await fx.ConvertAsync([osm], new Preset { TargetFormat = "geojson" });

        Assert.Equal(JobState.Completed, job.State);
        var text = File.ReadAllText(job.Outputs.Single());
        Assert.Contains("\"amenity\":\"cafe\"", text);
        Assert.Contains("\"LineString\"", text);
        Assert.Contains("\"Polygon\"", text);
        Assert.Contains("\"highway\":\"residential\"", text);
    }

    [Fact]
    public async Task An_osm_extract_becomes_gpx_too()
    {
        var dir = fx.NewFolder();
        var osm = Path.Combine(dir, "map.osm");
        File.WriteAllText(osm, Map);

        var job = await fx.ConvertAsync([osm], new Preset { TargetFormat = "gpx" });

        Assert.Equal(JobState.Completed, job.State);
        Assert.Contains("<gpx", File.ReadAllText(job.Outputs.Single()));
    }
}
