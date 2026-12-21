// Wisenet WAVE / Nx Witness exports (.nov). The client writes a layout as a series of named streams, each a
// NUL-terminated UTF-8 name followed by its data, then an index of where each stream starts:
//   version 2: | name | data | ... | Header | CryptoInfo (if protected) | StreamIndexEntry ... | Footer (20 bytes) |
//   version 1: | StreamIndexV1 (magic, version, count, 256 entries) | CryptoInfo (if protected) | name | data | ... |
// Every camera's recording is a Matroska stream named "<camera id>_<start ms>.mkv"; the others hold the layout, its
// time range and the watermark. A password-protected export is encrypted and is refused. Here the largest recording
// is copied to a plain file, so FFmpeg reads an ordinary Matroska file (no subfile protocol needed).

using System.Buffers.Binary;
using System.Text;
using Morfa.Domain.Conversion;

namespace Morfa.Converters.Media;

/// <summary>A stream of the export: its name and where its data lies in the file.</summary>
internal sealed record NovStream(string Name, long Start, long End)
{
    public long Length => End - Start;
}

internal static class NovExport
{
    private const ulong FooterMagic = 0xdea5489c3f44ca16;
    private const ulong IndexMagicV1 = 0xfed8260da9eebc04;
    private const ulong CryptedIndexMagicV1 = 0xfed8260da9eebc03;
    private const int FooterSize = 20;
    private const int HeaderSize = 8;
    private const int EntrySize = 16;
    private const int CryptoInfoSize = 256;
    private const int MaxStreamsV1 = 256;
    private const int IndexSizeV1 = 16 + MaxStreamsV1 * EntrySize;

    /// <summary>More streams than any export holds; a larger count is a damaged index.</summary>
    public const int MaxStreams = 65_536;

    /// <summary>Longest stream name read.</summary>
    private const int MaxNameBytes = 1024;

    /// <summary>The streams of an export, and whether it is password-protected (encrypted).</summary>
    public sealed record Index(bool Encrypted, IReadOnlyList<NovStream> Streams);

    /// <summary>Reads the index of an export (version 2, or the older version 1).</summary>
    /// <exception cref="InvalidDataException">The file is not a NOV export, or its index is damaged.</exception>
    public static Index Read(string path)
    {
        using var file = File.OpenRead(path);
        var length = file.Length;
        if (length >= FooterSize)
        {
            Span<byte> footer = stackalloc byte[FooterSize];
            ReadAt(file, length - FooterSize, footer);
            if (BinaryPrimitives.ReadUInt64LittleEndian(footer) == FooterMagic)
                return ReadVersion2(file, footer, length);
        }
        if (length >= 8)
        {
            Span<byte> magic = stackalloc byte[8];
            ReadAt(file, 0, magic);
            if (BinaryPrimitives.ReadUInt64LittleEndian(magic) is IndexMagicV1 or CryptedIndexMagicV1)
                return ReadVersion1(file, length);
        }
        throw new InvalidDataException("This is not a Wisenet WAVE / Nx Witness export: its index is missing.");
    }

    private static Index ReadVersion2(FileStream file, ReadOnlySpan<byte> footer, long length)
    {
        var version = BinaryPrimitives.ReadUInt32LittleEndian(footer[8..]);
        if (version != 2)
            throw new InvalidDataException($"This export's index is version {version}, which Morfa can't read.");
        var headerAt = BinaryPrimitives.ReadInt64LittleEndian(footer[12..]);
        if (headerAt < 0 || headerAt > length - FooterSize - HeaderSize)
            throw Damaged();
        Span<byte> header = stackalloc byte[HeaderSize];
        ReadAt(file, headerAt, header);
        var encrypted = BinaryPrimitives.ReadUInt32LittleEndian(header) != 0;
        var count = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
        var entriesAt = headerAt + HeaderSize + (encrypted ? CryptoInfoSize : 0);
        // The entries must fill the room between the header and the footer, before anything is allocated for them.
        if (count > MaxStreams || entriesAt + (long)count * EntrySize != length - FooterSize)
            throw Damaged();
        // A protected export's streams are encrypted: there is nothing to read without the password.
        if (encrypted)
            return new Index(true, []);
        return new Index(false, Streams(file, ReadOffsets(file, entriesAt, (int)count), headerAt));
    }

    private static Index ReadVersion1(FileStream file, long length)
    {
        if (length < IndexSizeV1)
            throw Damaged();
        Span<byte> head = stackalloc byte[16];
        ReadAt(file, 0, head);
        var encrypted = BinaryPrimitives.ReadUInt64LittleEndian(head) == CryptedIndexMagicV1;
        var version = BinaryPrimitives.ReadUInt32LittleEndian(head[8..]);
        if (version != 1)
            throw new InvalidDataException($"This export's index is version {version}, which Morfa can't read.");
        var count = BinaryPrimitives.ReadUInt32LittleEndian(head[12..]);
        if (count > MaxStreamsV1)
            throw Damaged();
        if (encrypted)
            return new Index(true, []);
        return new Index(false, Streams(file, ReadOffsets(file, 16, (int)count), length));
    }

    private static long[] ReadOffsets(FileStream file, long at, int count)
    {
        var entries = new byte[count * EntrySize];
        ReadAt(file, at, entries);
        var offsets = new long[count];
        for (var i = 0; i < count; i++)
            offsets[i] = BinaryPrimitives.ReadInt64LittleEndian(entries.AsSpan(i * EntrySize));
        return offsets;
    }

    /// <summary>The streams at <paramref name="offsets"/>, each running to the next one (the last to <paramref name="dataEnd"/>).</summary>
    private static List<NovStream> Streams(FileStream file, long[] offsets, long dataEnd)
    {
        var streams = new List<NovStream>(offsets.Length);
        var name = new byte[MaxNameBytes];
        for (var i = 0; i < offsets.Length; i++)
        {
            var start = offsets[i];
            var end = i + 1 < offsets.Length ? offsets[i + 1] : dataEnd;
            if (start < 0 || end < start || end > dataEnd)
                throw Damaged();
            var read = ReadAt(file, start, name.AsSpan(0, (int)Math.Min(MaxNameBytes, end - start)), exactly: false);
            var nul = Array.IndexOf(name, (byte)0, 0, read);
            if (nul < 0)
                throw Damaged();
            streams.Add(new NovStream(Encoding.UTF8.GetString(name, 0, nul), start + nul + 1, end));
        }
        return streams;
    }

    /// <summary>
    /// The largest camera recording copied to <paramref name="folder"/> as a plain Matroska file, and its path.
    /// Refuses a password-protected export and one without a recording; returns null when the export is fine but has
    /// no recording.
    /// </summary>
    /// <param name="notice">Hears (a localization key) that other recordings were left out.</param>
    public static string? ExtractRecording(string path, string folder, Action<string>? notice, CancellationToken cancellationToken)
    {
        var index = Read(path);
        if (index.Encrypted)
            throw new ConversionRefusedException("error.nov_password");
        var recordings = index.Streams
            .Where(s => s.Name.EndsWith(".mkv", StringComparison.OrdinalIgnoreCase) && s.Length > 0)
            .ToList();
        if (recordings.Count == 0)
            throw new ConversionRefusedException("error.nov_no_video");
        var recording = recordings.MaxBy(s => s.Length)!;
        if (recordings.Count > 1)
            notice?.Invoke("notice.nov_recordings_left_out");
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, "recording-" + Guid.NewGuid().ToString("N")[..8] + ".mkv");
        using var input = File.OpenRead(path);
        input.Position = recording.Start;
        using var output = File.Create(target);
        var remaining = recording.Length;
        var buffer = new byte[81920];
        while (remaining > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = input.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
            if (read <= 0)
                throw Damaged();
            output.Write(buffer, 0, read);
            remaining -= read;
        }
        return target;
    }

    private static int ReadAt(Stream file, long at, Span<byte> buffer, bool exactly = true)
    {
        file.Position = at;
        var read = file.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        if (exactly && read != buffer.Length)
            throw Damaged();
        return read;
    }

    private static InvalidDataException Damaged() =>
        new("The Nx Witness export is damaged: its index does not match its data.");
}
