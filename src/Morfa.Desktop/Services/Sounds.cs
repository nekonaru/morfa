// A short, soft chime for the end of a conversion, made by the app itself (no sound file): two sine notes with a
// smooth fade, quiet on purpose. Played with the platform's own player: winmm in memory on Windows, afplay on macOS
// (always installed), and canberra-gtk-play, paplay or aplay on Linux when one is installed.
// A missing player or a failing one is never an error: the sound is a nicety.

using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Morfa.Desktop.Services;

/// <summary>The two moments that have a sound.</summary>
public enum UiSound
{
    Done,
    Failed,
}

public static class Sounds
{
    /// <summary>Whether sounds play (Settings → General).</summary>
    public static bool Enabled { get; set; } = true;

    /// <summary>Sample rate of the generated chime.</summary>
    public const int SampleRate = 22_050;

    /// <summary>
    /// A 16-bit mono WAV: "Done" is two rising notes (660 then 880 Hz), "Failed" two falling ones (440 then 330),
    /// each 90 ms with a fade in and out so there is no click.
    /// </summary>
    public static byte[] Wav(UiSound sound)
    {
        double[] notes = sound == UiSound.Done ? [660, 880] : [440, 330];
        const double noteSeconds = 0.09;
        const double amplitude = 0.18;
        var samplesPerNote = (int)(SampleRate * noteSeconds);
        var samples = notes.Length * samplesPerNote;
        var data = new byte[samples * 2];
        var at = 0;
        foreach (var frequency in notes)
        {
            for (var i = 0; i < samplesPerNote; i++)
            {
                var t = i / (double)SampleRate;
                var fade = Math.Min(1, Math.Min(i / (SampleRate * 0.01), (samplesPerNote - i) / (SampleRate * 0.02)));
                var value = Math.Sin(2 * Math.PI * frequency * t) * amplitude * Math.Max(0, fade);
                BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(at), (short)(value * short.MaxValue));
                at += 2;
            }
        }
        using var stream = new MemoryStream(44 + data.Length);
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(36 + data.Length);
        writer.Write("WAVE"u8);
        writer.Write("fmt "u8);
        writer.Write(16);              // fmt chunk size
        writer.Write((short)1);         // PCM
        writer.Write((short)1);         // mono
        writer.Write(SampleRate);
        writer.Write(SampleRate * 2);   // bytes per second
        writer.Write((short)2);         // block align
        writer.Write((short)16);        // bits per sample
        writer.Write("data"u8);
        writer.Write(data.Length);
        writer.Write(data);
        return stream.ToArray();
    }

    /// <summary>Holds the last buffer while winmm plays it asynchronously.</summary>
    private static byte[]? _playing;

    /// <summary>Plays one chime, unless sounds are off or nothing can play.</summary>
    public static void Play(UiSound sound)
    {
        if (!Enabled)
            return;
        try
        {
            var wav = Wav(sound);
            if (OperatingSystem.IsWindows())
            {
                _playing = wav;
                const uint memory = 0x0004, async = 0x0001, nodefault = 0x0002;
                PlaySound(wav, IntPtr.Zero, memory | async | nodefault);
            }
            else
            {
                // A short file in the temp folder, played by the platform's player.
                var file = Path.Combine(Path.GetTempPath(), $"morfa-{sound.ToString().ToLowerInvariant()}.wav");
                File.WriteAllBytes(file, wav);
                var (program, arguments) = OperatingSystem.IsMacOS() ? ("/usr/bin/afplay", new[] { file })
                    : FindLinuxPlayer(file);
                if (program is null)
                    return;
                using var process = Process.Start(new ProcessStartInfo(program)
                {
                    Arguments = string.Join(' ', arguments.Select(a => "\"" + a + "\"")),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
        {
            // No sound is never an error.
        }
    }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern bool PlaySound(byte[] data, IntPtr module, uint flags);

    /// <summary>The first installed Linux player and its arguments, or (null, []) when none is.</summary>
    private static (string? Program, string[] Arguments) FindLinuxPlayer(string file)
    {
        foreach (var candidate in new (string Program, string[] Arguments)[]
                 {
                     ("canberra-gtk-play", ["-f", file]),
                     ("paplay", [file]),
                     ("aplay", ["-q", file]),
                 })
        {
            foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                if (File.Exists(Path.Combine(folder, candidate.Program)))
                    return candidate;
            }
        }
        return (null, []);
    }
}
