// MIDI to MusicXML: the notes, rests and measure lengths of a small two-note tune.

using System.Text;
using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class MidiTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    /// <summary>Builds a one-track MIDI file with a 4/4 signature and the given note events.</summary>
    private static byte[] Build()
    {
        using var track = new MemoryStream();
        void Write(params byte[] bytes) => track.Write(bytes);
        void Delta(int ticks)
        {
            // Variable length: 7 bits a byte, the top bit set while more follow.
            var stack = new Stack<byte>();
            stack.Push((byte)(ticks & 0x7F));
            while ((ticks >>= 7) > 0)
                stack.Push((byte)((ticks & 0x7F) | 0x80));
            while (stack.Count > 0)
                Write(stack.Pop());
        }

        Delta(0); Write(0xFF, 0x51, 0x03, 0x07, 0xA1, 0x20); // 120 bpm
        Delta(0); Write(0xFF, 0x58, 0x04, 0x04, 0x02, 0x18, 0x08); // 4/4
        Delta(0); Write(0xFF, 0x03, 0x04, (byte)'T', (byte)'e', (byte)'s', (byte)'t');
        Delta(0); Write(0x90, 0x3C, 0x64);   // C4 on
        Delta(480); Write(0x80, 0x3C, 0x40); // after a quarter: off
        Delta(0); Write(0x90, 0x3E, 0x64);   // D4 on (same tick)
        Delta(480); Write(0x80, 0x3E, 0x40);
        Delta(0); Write(0xFF, 0x2F, 0x00);   // end of track

        var body = track.ToArray();
        using var file = new MemoryStream();
        file.Write("MThd"u8);
        file.Write([0, 0, 0, 6, 0, 0, 0, 1, 0x01, 0xE0]); // format 0, one track, 480 ticks per quarter
        file.Write("MTrk"u8);
        file.Write([(byte)(body.Length >> 24), (byte)(body.Length >> 16), (byte)(body.Length >> 8), (byte)body.Length]);
        file.Write(body);
        return file.ToArray();
    }

    [Fact]
    public async Task A_MIDI_tune_becomes_MusicXML()
    {
        var dir = fx.NewFolder();
        var mid = Path.Combine(dir, "tune.mid");
        File.WriteAllBytes(mid, Build());

        var job = await fx.ConvertAsync([mid], new Preset { TargetFormat = "musicxml" });

        Assert.Equal(JobState.Completed, job.State);
        var xml = File.ReadAllText(job.Outputs.Single());
        Assert.Contains("<score-partwise", xml);
        Assert.Contains("<work-title>Test</work-title>", xml);
        Assert.Contains("<time>", xml);
        Assert.Contains("<beats>4</beats>", xml);
        Assert.Contains("<step>C</step>", xml);
        Assert.Contains("<octave>4</octave>", xml);
        Assert.Contains("<step>D</step>", xml);
        Assert.Contains("<type>quarter</type>", xml);
        // Loads as XML once the DOCTYPE is gone.
        var document = System.Xml.Linq.XDocument.Parse(xml[(xml.IndexOf("<score-partwise", StringComparison.Ordinal))..]);
        Assert.Equal("score-partwise", document.Root!.Name.LocalName);
    }

    [Fact]
    public async Task Not_a_MIDI_file_is_refused()
    {
        var dir = fx.NewFolder();
        var path = Path.Combine(dir, "fake.mid");
        File.WriteAllText(path, "hello");

        var job = await fx.ConvertAsync([path], new Preset { TargetFormat = "musicxml" });

        Assert.Equal(JobState.Failed, job.State);
    }
}
