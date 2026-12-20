// Gerber: a line, a flash and a region drawn from a small RS-274X file.

using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class GerberTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    private const string Layer = """
        %FSLAX46Y46*%
        %MOMM*%
        %ADD10C,1.0*%
        %ADD11R,2.0X1.0*%
        G01*
        D10*
        X0Y0D02*
        X10000000Y0D01*
        D11*
        X20000000Y5000000D03*
        G36*
        X0Y0D02*
        X0Y2000000D01*
        X5000000Y2000000D01*
        X5000000Y0D01*
        X0Y0D01*
        G37*
        M02*
        """;

    [Fact]
    public async Task A_Gerber_layer_becomes_an_SVG_with_lines_flashes_and_regions()
    {
        var dir = fx.NewFolder();
        var gerber = Path.Combine(dir, "layer.gtl");
        File.WriteAllText(gerber, Layer);

        var job = await fx.ConvertAsync([gerber], new Preset { TargetFormat = "svg" });

        Assert.True(job.State == JobState.Completed, $"{job.Files[0].ErrorKey} {job.Files[0].ErrorDetail}");
        var svg = File.ReadAllText(job.Outputs.Single());
        Assert.Contains("<line", svg);    // the 10 mm draw
        Assert.Contains("<rect", svg);    // the rectangular flash
        Assert.Contains("<path", svg);    // the region
        Assert.Contains("width=", svg);
        Assert.Contains("mm\"", svg.Replace(" ", "")); // sizes in millimetres
    }

    [Fact]
    public async Task A_file_that_draws_nothing_is_refused()
    {
        var dir = fx.NewFolder();
        var gerber = Path.Combine(dir, "empty.gbr");
        File.WriteAllText(gerber, "%MOMM*%\nM02*\n");

        var job = await fx.ConvertAsync([gerber], new Preset { TargetFormat = "svg" });

        Assert.Equal(JobState.Failed, job.State);
    }
}
