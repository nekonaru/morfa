// Sogou cell dictionaries: words with pinyin out of a crafted file, to a word list, Rime YAML and JSON.

using System.Buffers.Binary;
using System.Text;
using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class SogouScelTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    /// <summary>A minimal dictionary: two syllables and two words sharing one reading.</summary>
    private static byte[] Dictionary()
    {
        var data = new byte[0x2628 + 64];
        data[0] = 0x40; data[1] = 0x15; data[4] = 0x44;
        void Field(int at, string text)
        {
            var bytes = Encoding.Unicode.GetBytes(text);
            bytes.CopyTo(data, at);
        }
        Field(0x130, "Test name");
        Field(0x540, "A description");
        // Pinyin table: two entries, index 10 "ni" and index 11 "hao".
        var at = 0x1540;
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(at), 2);
        at += 4;
        foreach (var (index, syllable) in new[] { (10, "ni"), (11, "hao") })
        {
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(at), (ushort)index);
            at += 2;
            var bytes = Encoding.Unicode.GetBytes(syllable);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(at), (ushort)bytes.Length);
            at += 2;
            bytes.CopyTo(data, at);
            at += bytes.Length;
        }
        // Word table: one group, two words, reading [10, 11], weight 42.
        at = 0x2628;
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(at), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(at + 2), 4);
        at += 4;
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(at), 10);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(at + 2), 11);
        at += 4;
        foreach (var word in new[] { "你好", "你号" })
        {
            var bytes = Encoding.Unicode.GetBytes(word);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(at), (ushort)bytes.Length);
            at += 2;
            bytes.CopyTo(data, at);
            at += bytes.Length;
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(at), 2);
            at += 2;
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(at), 42);
            at += 2;
        }
        return data;
    }

    [Theory]
    [InlineData("txt", "你好")]
    [InlineData("yaml", "ni hao")]
    [InlineData("json", "\"weight\": 42")]
    public async Task A_dictionary_becomes_a_word_list_Rime_and_JSON(string to, string expected)
    {
        var dir = fx.NewFolder();
        var scel = Path.Combine(dir, "words.scel");
        File.WriteAllBytes(scel, Dictionary());

        var job = await fx.ConvertAsync([scel], new Preset { TargetFormat = to });

        Assert.Equal(JobState.Completed, job.State);
        Assert.Contains(expected, File.ReadAllText(job.Outputs.Single()));
    }

    [Fact]
    public async Task A_file_that_is_not_a_dictionary_is_refused()
    {
        var dir = fx.NewFolder();
        var scel = Path.Combine(dir, "fake.scel");
        File.WriteAllText(scel, "hello");

        var job = await fx.ConvertAsync([scel], new Preset { TargetFormat = "txt" });

        Assert.Equal(JobState.Failed, job.State);
    }
}
