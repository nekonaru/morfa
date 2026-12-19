// KuGou KRC lyrics: the packed text unpacked, the word times dropped, one cue per line.

using System.IO.Compression;
using System.Text;
using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class KrcTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    /// <summary>Packs lyrics the way KuGou does: "krc1", then zlib, XORed with the shared key.</summary>
    private static byte[] Pack(string text)
    {
        ReadOnlySpan<byte> key = [0x40, 0x47, 0x61, 0x77, 0x5E, 0x32, 0x74, 0x47, 0x51, 0x36, 0x31, 0x2D, 0xCE, 0xD2, 0x6E, 0x69];
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
            zlib.Write(Encoding.UTF8.GetBytes(text));
        var packed = compressed.ToArray();
        for (var i = 0; i < packed.Length; i++)
            packed[i] ^= key[i % key.Length];
        return [(byte)'k', (byte)'r', (byte)'c', (byte)'1', .. packed];
    }

    [Fact]
    public async Task Packed_KRC_lyrics_become_SRT()
    {
        var dir = fx.NewFolder();
        var krc = Path.Combine(dir, "song.krc");
        File.WriteAllBytes(krc, Pack("""
            [ti:Test song]
            [offset:0]
            [1000,2000]<0,500,0>Hello <500,500,0>world
            [4000,1500]<0,1500,0>Second line
            """));

        var job = await fx.ConvertAsync([krc], new Preset { TargetFormat = "srt" });

        Assert.Equal(JobState.Completed, job.State);
        var srt = File.ReadAllText(job.Outputs.Single());
        Assert.Contains("00:00:01,000 --> 00:00:03,000", srt);
        Assert.Contains("Hello world", srt);
        Assert.Contains("Second line", srt);
    }

    [Fact]
    public async Task A_file_that_is_not_krc_is_refused()
    {
        var dir = fx.NewFolder();
        var path = Path.Combine(dir, "fake.krc");
        File.WriteAllText(path, "[1000,2000]plain text");

        var job = await fx.ConvertAsync([path], new Preset { TargetFormat = "srt" });

        Assert.Equal(JobState.Failed, job.State);
        Assert.Contains("krc1", job.Files[0].ErrorDetail ?? "");
    }

    [Fact]
    public async Task A_damaged_krc_is_refused_cleanly()
    {
        var dir = fx.NewFolder();
        var path = Path.Combine(dir, "broken.krc");
        File.WriteAllBytes(path, [(byte)'k', (byte)'r', (byte)'c', (byte)'1', 1, 2, 3, 4]);

        var job = await fx.ConvertAsync([path], new Preset { TargetFormat = "srt" });

        Assert.Equal(JobState.Failed, job.State);
    }
}
