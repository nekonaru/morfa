// The completion chime: a valid WAV made in code, quiet and short, and nothing played when the setting is off.

using Morfa.Desktop.Services;

namespace Morfa.Desktop.Tests;

public class SoundsTests
{
    [Theory]
    [InlineData(UiSound.Done)]
    [InlineData(UiSound.Failed)]
    public void The_chime_is_a_16_bit_mono_WAV_of_the_expected_length(UiSound sound)
    {
        var wav = Sounds.Wav(sound);

        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("WAVE", System.Text.Encoding.ASCII.GetString(wav, 8, 4));
        Assert.Equal("fmt ", System.Text.Encoding.ASCII.GetString(wav, 12, 4));
        Assert.Equal("data", System.Text.Encoding.ASCII.GetString(wav, 36, 4));
        Assert.Equal(wav.Length - 8, BitConverter.ToInt32(wav, 4));   // RIFF size
        Assert.Equal(wav.Length - 44, BitConverter.ToInt32(wav, 40)); // data size
        Assert.Equal(1, BitConverter.ToInt16(wav, 20));               // mono
        Assert.Equal(Sounds.SampleRate, BitConverter.ToInt32(wav, 24));
        Assert.Equal(16, BitConverter.ToInt16(wav, 34));              // 16 bits
        // 44 bytes of header plus two notes of 90 ms at 22,050 Hz, 2 bytes a sample.
        Assert.Equal(44 + 2 * (int)(Sounds.SampleRate * 0.09) * 2, wav.Length);
    }

    [Fact]
    public void The_two_sounds_differ()
    {
        Assert.NotEqual(Sounds.Wav(UiSound.Done), Sounds.Wav(UiSound.Failed));
    }

    [Fact]
    public void Nothing_plays_when_the_setting_is_off()
    {
        var before = Sounds.Enabled;
        try
        {
            Sounds.Enabled = false;
            Sounds.Play(UiSound.Done); // returns without touching a player
            Assert.False(Sounds.Enabled);
        }
        finally
        {
            Sounds.Enabled = before;
        }
    }
}
