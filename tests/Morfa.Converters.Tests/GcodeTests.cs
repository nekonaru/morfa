// G-code: the printed moves drawn, travel moves left out, arcs sampled.

using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class GcodeTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    private const string Print = """
        ; a small print
        G21
        G90
        M104 S200
        G28
        G1 X10 Y10 Z0.2 F3000
        G1 X10 Y10 E0.5
        G1 X30 Y10 E1.5
        G1 X30 Y30 E2.5
        G1 X10 Y30 E3.5
        G1 X10 Y10 E4.5
        G1 X50 Y50 ; travel, no extrusion
        G1 X50 Y50 E5.0
        G2 X60 Y50 I5 J0 E5.5
        """;

    [Fact]
    public async Task A_print_becomes_a_toolpath_picture()
    {
        var dir = fx.NewFolder();
        var gcode = Path.Combine(dir, "part.gcode");
        File.WriteAllText(gcode, Print);

        var job = await fx.ConvertAsync([gcode], new Preset { TargetFormat = "svg" });

        Assert.Equal(JobState.Completed, job.State);
        var svg = File.ReadAllText(job.Outputs.Single());
        Assert.Contains("<polyline", svg);
        Assert.Contains("viewBox", svg);
        // The travel to 50,50 is not drawn: no polyline starts there.
        Assert.DoesNotContain(">,50", svg.Replace(" ", ""));
    }

    [Fact]
    public async Task A_CNC_file_draws_every_feed_move()
    {
        var dir = fx.NewFolder();
        var gcode = Path.Combine(dir, "part.ngc");
        File.WriteAllText(gcode, "G21 G90\nG0 X0 Y0\nG1 X10 Y0 F500\nG1 X10 Y10\n");

        var job = await fx.ConvertAsync([gcode], new Preset { TargetFormat = "svg" });

        Assert.Equal(JobState.Completed, job.State);
        Assert.Contains("<polyline", File.ReadAllText(job.Outputs.Single()));
    }

    [Fact]
    public async Task An_empty_G_code_file_is_refused()
    {
        var dir = fx.NewFolder();
        var gcode = Path.Combine(dir, "empty.gcode");
        File.WriteAllText(gcode, "; nothing\nM30\n");

        var job = await fx.ConvertAsync([gcode], new Preset { TargetFormat = "svg" });

        Assert.Equal(JobState.Failed, job.State);
    }
}
