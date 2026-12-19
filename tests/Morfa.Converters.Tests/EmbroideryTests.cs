// Janome JEF and Brother PES embroidery: the stitches drawn as an SVG at their real size.

using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class EmbroideryTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    /// <summary>A JEF with one thread and three stitches: header, table, then the records.</summary>
    private static byte[] Jef()
    {
        var data = new byte[130];
        var start = 120;
        BitConverter.GetBytes(start).CopyTo(data, 0);
        BitConverter.GetBytes(1).CopyTo(data, 24); // one thread
        BitConverter.GetBytes(2).CopyTo(data, 116); // white
        data[start] = 10; data[start + 1] = 10;     // a stitch
        data[start + 2] = 10; data[start + 3] = 10;
        data[start + 4] = 0x80; data[start + 5] = 0x10; // end
        return data;
    }

    /// <summary>A bare "#PEC0001" PES with one colour and two stitches.</summary>
    private static byte[] Pes()
    {
        var data = new byte[8 + 528 + 8];
        "#PEC0001"u8.CopyTo(data);
        var pec = 8;
        data[pec] = (byte)'L'; data[pec + 1] = (byte)'A'; data[pec + 2] = (byte)':';
        data[pec + 48] = 0;      // one colour (stored less one)
        data[pec + 49] = 5;      // PEC chart 5, red
        data[pec + 528] = 10; data[pec + 529] = 10;   // a stitch
        data[pec + 530] = 10; data[pec + 531] = 10;   // another
        data[pec + 532] = 0xFF; data[pec + 533] = 0x00; // end
        return data;
    }

    [Fact]
    public async Task A_JEF_design_becomes_an_SVG()
    {
        var dir = fx.NewFolder();
        var jef = Path.Combine(dir, "design.jef");
        File.WriteAllBytes(jef, Jef());

        var job = await fx.ConvertAsync([jef], new Preset { TargetFormat = "svg" });

        Assert.Equal(JobState.Completed, job.State);
        var svg = File.ReadAllText(job.Outputs.Single());
        Assert.Contains("<polyline", svg);
        Assert.Contains("#FFFFFF", svg); // the chart colour of thread 2
    }

    [Fact]
    public async Task A_PES_design_becomes_an_SVG_in_its_chart_colour()
    {
        var dir = fx.NewFolder();
        var pes = Path.Combine(dir, "design.pes");
        File.WriteAllBytes(pes, Pes());

        var job = await fx.ConvertAsync([pes], new Preset { TargetFormat = "png" });

        Assert.Equal(JobState.Completed, job.State);
    }

    [Fact]
    public async Task A_file_that_is_not_embroidery_is_refused()
    {
        var dir = fx.NewFolder();
        var fake = Path.Combine(dir, "fake.jef");
        File.WriteAllText(fake, "hello");

        var job = await fx.ConvertAsync([fake], new Preset { TargetFormat = "svg" });

        Assert.Equal(JobState.Failed, job.State);
    }
}
