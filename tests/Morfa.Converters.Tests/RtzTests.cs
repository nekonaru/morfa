// RTZ ship routes: waypoints read as a route line plus points, and written back.

using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class RtzTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    private const string Route = """
        <?xml version="1.0" encoding="UTF-8"?>
        <route xmlns="http://www.cirm.org/RTZ/1/2" version="1.2">
          <routeInfo routeName="Harbour to buoy" />
          <waypoints>
            <waypoint id="1" name="Start" radius="0.5">
              <position lat="52.52" lon="13.405" />
            </waypoint>
            <waypoint id="2" name="Buoy 3" radius="0.2">
              <position lat="52.53" lon="13.41" />
              <leg geometryType="Loxodrome" />
            </waypoint>
          </waypoints>
        </route>
        """;

    [Fact]
    public async Task An_RTZ_route_becomes_geojson_with_a_route_and_points()
    {
        var dir = fx.NewFolder();
        var rtz = Path.Combine(dir, "route.rtz");
        File.WriteAllText(rtz, Route);

        var job = await fx.ConvertAsync([rtz], new Preset { TargetFormat = "geojson" });

        Assert.Equal(JobState.Completed, job.State);
        var json = File.ReadAllText(job.Outputs.Single());
        Assert.Contains("\"LineString\"", json);
        Assert.Contains("Harbour to buoy", json);
        Assert.Contains("\"Buoy 3\"", json);
        Assert.Contains("\"Loxodrome\"", json);
    }

    [Fact]
    public async Task A_gpx_track_round_trips_through_RTZ()
    {
        var dir = fx.NewFolder();
        var gpx = Path.Combine(dir, "track.gpx");
        File.WriteAllText(gpx, """
            <?xml version="1.0"?>
            <gpx version="1.1" xmlns="http://www.topografix.com/GPX/1/1">
              <trk><trkseg>
                <trkpt lat="1.5" lon="2.5"/><trkpt lat="1.6" lon="2.6"/>
              </trkseg></trk>
            </gpx>
            """);

        var toRtz = await fx.ConvertAsync([gpx], new Preset { TargetFormat = "rtz" });
        Assert.Equal(JobState.Completed, toRtz.State);
        var rtz = File.ReadAllText(toRtz.Outputs.Single());
        Assert.Contains("cirm.org/RTZ/1/0", rtz);

        var back = await fx.ConvertAsync([toRtz.Outputs.Single()], new Preset { TargetFormat = "geojson" });
        Assert.Equal(JobState.Completed, back.State);
        Assert.Contains("1.5", File.ReadAllText(back.Outputs.Single()));
    }

    [Fact]
    public async Task A_file_that_is_not_an_RTZ_route_is_refused()
    {
        var dir = fx.NewFolder();
        var rtz = Path.Combine(dir, "fake.rtz");
        File.WriteAllText(rtz, "<route xmlns=\"http://example.com/\"/>");

        var job = await fx.ConvertAsync([rtz], new Preset { TargetFormat = "geojson" });

        Assert.Equal(JobState.Failed, job.State);
    }
}
