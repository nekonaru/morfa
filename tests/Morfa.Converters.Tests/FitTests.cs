// Garmin FIT: a crafted activity file with a record definition and two positioned records.

using System.Buffers.Binary;
using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class FitTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    /// <summary>A FIT file with file_id, a record definition (lat, lon, altitude) and two records.</summary>
    private static byte[] Activity()
    {
        using var data = new MemoryStream();
        // file_id (global 0), local 0: type (enum, 1 byte) = 4 (activity)
        data.Write([0x40, 0, 0, 0, 0, 1, 0, 1, 0x00]);
        data.Write([0x00, 0x04]);
        // record (global 20), local 1: lat (sint32), lon (sint32), altitude (uint16)
        data.Write([0x41, 0, 0, 20, 0, 3, 0, 4, 0x85, 1, 4, 0x85, 2, 2, 0x84]);
        // Two records: 52.52, 13.405 and 52.521, 13.406, 100 m and 200 m at 1/5 m.
        foreach (var (lat, lon, alt) in new[] { (52.52, 13.405, 100), (52.521, 13.406, 200) })
        {
            data.Write([0x01]);
            var semicircles = (int)Math.Round(lat * 2147483648.0 / 180);
            data.Write(BitConverter.GetBytes(semicircles));
            semicircles = (int)Math.Round(lon * 2147483648.0 / 180);
            data.Write(BitConverter.GetBytes(semicircles));
            data.Write(BitConverter.GetBytes((ushort)((alt + 500) * 5)));
        }
        var body = data.ToArray();
        var file = new byte[14 + body.Length + 2];
        file[0] = 14;
        file[1] = 0x10;
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(4), body.Length);
        ".FIT"u8.CopyTo(file.AsSpan(8));
        body.CopyTo(file, 14);
        return file;
    }

    [Fact]
    public async Task A_FIT_activity_becomes_a_GPX_track()
    {
        var dir = fx.NewFolder();
        var fit = Path.Combine(dir, "ride.fit");
        File.WriteAllBytes(fit, Activity());

        var job = await fx.ConvertAsync([fit], new Preset { TargetFormat = "gpx" });

        Assert.True(job.State == JobState.Completed, $"{job.Files[0].ErrorKey} {job.Files[0].ErrorDetail}");
        var gpx = File.ReadAllText(job.Outputs.Single());
        Assert.Contains("<trk>", gpx);
        Assert.Contains("<type>activity</type>", gpx);
        var trkpt = System.Xml.Linq.XDocument.Parse(gpx).Descendants()
            .Where(element => element.Name.LocalName == "trkpt").ToList();
        Assert.Equal(2, trkpt.Count);
        Assert.Equal(52.52, double.Parse(trkpt[0].Attribute("lat")!.Value, System.Globalization.CultureInfo.InvariantCulture), 3);
        Assert.Equal(13.405, double.Parse(trkpt[0].Attribute("lon")!.Value, System.Globalization.CultureInfo.InvariantCulture), 3);
    }

    [Fact]
    public async Task A_file_that_is_not_a_FIT_file_is_refused()
    {
        var dir = fx.NewFolder();
        var fit = Path.Combine(dir, "fake.fit");
        File.WriteAllText(fit, "hello");

        var job = await fx.ConvertAsync([fit], new Preset { TargetFormat = "gpx" });

        Assert.Equal(JobState.Failed, job.State);
    }
}
