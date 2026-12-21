// Standard MIDI File reader (format 0 and 1): the header's timing, note-on/off pairs with running status, and the
// time signature, key and title meta events a score needs. SMPTE timing is refused (it is frame-based, not musical).

using Morfa.Domain.Conversion;

namespace Morfa.Converters.Music;

internal sealed record MidiNote(long Start, long Duration, int Pitch, int Channel);

internal sealed record MidiTimeSignature(long Tick, int Numerator, int Denominator);

internal sealed class MidiSong
{
    /// <summary>Ticks per quarter note.</summary>
    public int Division { get; private init; } = 480;

    public string Title { get; private set; } = "";

    /// <summary>Sharps (positive) or flats (negative) of the key signature; 0 is C major / A minor.</summary>
    public int KeyFifths { get; private set; }

    public bool MinorKey { get; private set; }

    public List<MidiNote> Notes { get; } = [];

    public List<MidiTimeSignature> TimeSignatures { get; } = [];

    /// <summary>Largest file read, in bytes.</summary>
    public const int MaxBytes = 64 * 1024 * 1024;

    public static MidiSong Read(byte[] bytes)
    {
        if (bytes.Length < 14 || !bytes.AsSpan(0, 4).SequenceEqual("MThd"u8))
            throw new InvalidDataException("This is not a MIDI file (it doesn't start with MThd).");
        if (bytes.Length > MaxBytes)
            throw new InvalidDataException("The MIDI file is too large.");
        var headerLength = (int)U32(bytes, 4);
        if (headerLength < 6 || 8 + headerLength > bytes.Length)
            throw new InvalidDataException("The MIDI header is damaged.");
        var trackCount = U16(bytes, 10);
        var division = U16(bytes, 12);
        if ((division & 0x8000) != 0)
            throw new ConversionRefusedException("error.unsupported_source",
                "This MIDI file uses SMPTE timing (frames), which has no musical note lengths.");
        var song = new MidiSong { Division = Math.Max(1, division) };
        var at = 8 + headerLength;
        for (var track = 0; track < trackCount; track++)
        {
            if (at + 8 > bytes.Length || !bytes.AsSpan(at, 4).SequenceEqual("MTrk"u8))
                break; // a missing track chunk ends the file; what was read so far is kept
            var length = (int)U32(bytes, at + 4);
            at += 8;
            if (length < 0 || at + length > bytes.Length)
                throw new InvalidDataException("A MIDI track is damaged: its length runs past the file.");
            song.ReadTrack(bytes, at, at + length);
            at += length;
        }
        if (song.Notes.Count == 0)
            throw new InvalidDataException("The MIDI file has no notes.");
        if (song.TimeSignatures.Count == 0)
            song.TimeSignatures.Add(new MidiTimeSignature(0, 4, 4));
        return song;
    }

    private void ReadTrack(byte[] bytes, int start, int end)
    {
        var at = start;
        long tick = 0;
        var status = 0;
        var open = new Dictionary<(int Channel, int Pitch), long>();
        while (at < end)
        {
            tick += Variable(bytes, ref at, end);
            if (at >= end)
                break;
            var first = bytes[at];
            if (first >= 0x80)
            {
                status = first;
                at++;
            }
            else if (status == 0)
            {
                throw new InvalidDataException("The MIDI track is damaged: it starts with data and no status.");
            }

            if (status == 0xFF)
            {
                if (at >= end)
                    break;
                var type = bytes[at++];
                var length = (int)Variable(bytes, ref at, end);
                if (at + length > end)
                    throw new InvalidDataException("A MIDI meta event runs past its track.");
                ReadMeta(type, bytes.AsSpan(at, length), tick);
                at += length;
            }
            else if (status is 0xF0 or 0xF7)
            {
                var length = (int)Variable(bytes, ref at, end);
                at = Math.Min(end, at + length);
            }
            else
            {
                var kind = status & 0xF0;
                var channel = status & 0x0F;
                var dataCount = kind is 0xC0 or 0xD0 ? 1 : 2;
                if (at + dataCount > end)
                    break;
                var a = bytes[at];
                var b = dataCount == 2 ? bytes[at + 1] : (byte)0;
                at += dataCount;
                if (kind == 0x90 && b > 0)
                    open[(channel, a)] = tick;
                else if (kind is 0x80 or 0x90 && open.Remove((channel, a), out var began))
                    Notes.Add(new MidiNote(began, tick - began, a, channel));
            }
        }
    }

    private void ReadMeta(int type, ReadOnlySpan<byte> data, long tick)
    {
        switch (type)
        {
            case 0x03 when Title.Length == 0:
                Title = System.Text.Encoding.UTF8.GetString(data).Trim();
                break;
            case 0x58 when data.Length >= 2:
                TimeSignatures.Add(new MidiTimeSignature(tick, data[0], 1 << data[1]));
                break;
            case 0x59 when data.Length >= 2:
                KeyFifths = (sbyte)data[0];
                MinorKey = data[1] != 0;
                break;
        }
    }

    private static long Variable(byte[] bytes, ref int at, int end)
    {
        long value = 0;
        for (var i = 0; i < 4 && at < end; i++)
        {
            var b = bytes[at++];
            value = (value << 7) | (long)(b & 0x7F);
            if ((b & 0x80) == 0)
                return value;
        }
        throw new InvalidDataException("The MIDI file has a broken variable-length number.");
    }

    private static int U16(byte[] bytes, int at) => (bytes[at] << 8) | bytes[at + 1];

    private static uint U32(byte[] bytes, int at) => ((uint)bytes[at] << 24) | ((uint)bytes[at + 1] << 16)
        | ((uint)bytes[at + 2] << 8) | bytes[at + 3];
}
