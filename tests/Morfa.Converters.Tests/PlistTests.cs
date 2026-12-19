// Property lists: XML by element, binary by its trailer and references, damaged ones refused.

using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class PlistTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    /// <summary>A binary plist made by Python's plistlib: name, version, big, ratio, ok, items, nothing.</summary>
    private static readonly byte[] Binary =
    [
        98, 112, 108, 105, 115, 116, 48, 48, 215, 1, 2, 3, 4, 5, 6, 7, 8, 9, 12, 13, 14, 15, 16, 83, 98, 105,
        103, 85, 105, 116, 101, 109, 115, 84, 110, 97, 109, 101, 87, 110, 111, 116, 104, 105, 110, 103, 82, 111,
        107, 85, 114, 97, 116, 105, 111, 87, 118, 101, 114, 115, 105, 111, 110, 20, 0, 0, 0, 0, 0, 0, 0, 0, 171,
        84, 169, 140, 235, 31, 10, 210, 162, 10, 11, 81, 97, 81, 98, 85, 77, 111, 114, 102, 97, 0, 9, 35, 63,
        224, 0, 0, 0, 0, 0, 0, 16, 2, 8, 23, 27, 33, 38, 46, 49, 55, 63, 80, 83, 85, 87, 93, 94, 95, 104, 0, 0,
        0, 0, 0, 0, 1, 1, 0, 0, 0, 0, 0, 0, 0, 17, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 106,
    ];

    [Fact]
    public async Task A_binary_plist_becomes_json()
    {
        var dir = fx.NewFolder();
        var path = Path.Combine(dir, "settings.plist");
        File.WriteAllBytes(path, Binary);

        var job = await fx.ConvertAsync([path], new Preset { TargetFormat = "json" });

        Assert.Equal(JobState.Completed, job.State);
        var json = File.ReadAllText(job.Outputs.Single());
        Assert.Contains("\"name\": \"Morfa\"", json);
        Assert.Contains("\"ok\": true", json);
        Assert.Contains("12345678901234567890", json);
        Assert.Contains("0.5", json);
        Assert.Contains("\"items\": [", json);
    }

    [Fact]
    public async Task An_xml_plist_becomes_yaml()
    {
        var dir = fx.NewFolder();
        var path = Path.Combine(dir, "info.plist");
        File.WriteAllText(path, """
            <?xml version="1.0" encoding="UTF-8"?>
            <plist version="1.0">
              <dict>
                <key>name</key>
                <string>Morfa</string>
                <key>pages</key>
                <integer>12</integer>
                <key>tags</key>
                <array><string>a</string><string>b</string></array>
              </dict>
            </plist>
            """);

        var job = await fx.ConvertAsync([path], new Preset { TargetFormat = "yaml" });

        Assert.Equal(JobState.Completed, job.State);
        var yaml = File.ReadAllText(job.Outputs.Single());
        Assert.Contains("name: Morfa", yaml);
        Assert.Contains("pages: 12", yaml);
    }

    [Fact]
    public async Task A_damaged_binary_plist_is_refused()
    {
        var dir = fx.NewFolder();
        var path = Path.Combine(dir, "broken.plist");
        File.WriteAllBytes(path, [.. Binary[..40], .. new byte[30]]);

        var job = await fx.ConvertAsync([path], new Preset { TargetFormat = "json" });

        Assert.Equal(JobState.Failed, job.State);
    }
}
