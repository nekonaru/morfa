// Garry's Mod addons (.gma), the format of the Steam Workshop, as gmad writes them (little endian):
//
//   "GMAD" + version (1 byte, 1 to 3) + SteamID u64 + timestamp u64
//   version > 1: required content, NUL-terminated strings ending with an empty one
//   title, description, author (NUL-terminated); addon version i32
//   file list: per file a number u32 (1, 2, ...), its name (NUL-terminated), size i64 and CRC-32 u32; number 0 ends it
//   the files' content one after another, then a CRC-32 of everything before it
//
// Every name is checked before anything is written, and each file's CRC is checked as it is copied.

using System.Text;

namespace Morfa.Converters.Archives;

internal static class GmaArchive
{
    /// <summary>Longest name read from a file list.</summary>
    private const int MaxNameBytes = 4096;

    /// <summary>Most files an addon may hold.</summary>
    public const int MaxFiles = 200_000;

    private sealed record Entry(string Name, long Size, uint Crc, long Offset);

    public static void Extract(string path, string folder, CancellationToken cancellationToken)
    {
        var archiveName = Path.GetFileName(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "GMAD")
            throw ArchiveSafety.Damaged(archiveName, "not a Garry's Mod addon (no GMAD header)");
        var version = reader.ReadByte();
        if (version is < 1 or > 3)
            throw ArchiveSafety.Damaged(archiveName, $"unsupported GMA version {version}");
        reader.ReadUInt64(); // SteamID
        reader.ReadUInt64(); // timestamp
        if (version > 1)
        {
            while (ReadText(reader, archiveName).Length > 0)
            {
                // required content
            }
        }
        ReadText(reader, archiveName); // title
        ReadText(reader, archiveName); // description
        ReadText(reader, archiveName); // author
        reader.ReadInt32();             // addon version

        var entries = new List<Entry>();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var number = reader.ReadUInt32();
            if (number == 0)
                break;
            if (entries.Count >= MaxFiles)
                throw ArchiveSafety.Damaged(archiveName, "too many files");
            var name = ReadText(reader, archiveName);
            var size = reader.ReadInt64();
            var crc = reader.ReadUInt32();
            if (size < 0)
                throw ArchiveSafety.Damaged(archiveName, $"{name} has a negative size");
            entries.Add(new Entry(name, size, crc, 0));
        }
        // The files follow, in list order, after the addon CRC.
        var offset = stream.Position + 4;
        for (var i = 0; i < entries.Count; i++)
        {
            entries[i] = entries[i] with { Offset = offset };
            offset += entries[i].Size;
        }
        if (offset > stream.Length)
            throw ArchiveSafety.Damaged(archiveName, "the file list claims more data than the addon holds");

        foreach (var entry in entries)
            ArchiveSafety.ResolveEntryPath(folder, entry.Name, archiveName);
        ArchiveSafety.EnsureRoom(entries.Sum(e => e.Size), folder, archiveName);

        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var target = ArchiveSafety.ResolveEntryPath(folder, entry.Name, archiveName);
            target = ArchiveFiles.UniquePath(target);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            stream.Position = entry.Offset;
            var hash = new Crc32();
            using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16))
            using (var hashing = new HashingStream(output, hash))
                ArchiveFiles.CopyLimited(new BoundedStream(stream, entry.Size), hashing, entry.Size, cancellationToken);
            if (entry.Crc != 0 && hash.Value != entry.Crc)
                throw ArchiveSafety.Damaged(archiveName, $"checksum error in {entry.Name}");
        }
    }

    private static string ReadText(BinaryReader reader, string archiveName)
    {
        var text = new StringBuilder();
        while (true)
        {
            if (text.Length >= MaxNameBytes)
                throw ArchiveSafety.Damaged(archiveName, "a text is too long");
            var b = reader.ReadByte();
            if (b == 0)
                return text.ToString();
            text.Append((char)b);
        }
    }

    /// <summary>Forwards writes to the file and feeds them to the CRC.</summary>
    private sealed class HashingStream(Stream inner, Crc32 hash) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => inner.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count)
        {
            hash.Append(buffer.AsSpan(offset, count));
            inner.Write(buffer, offset, count);
        }
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            hash.Append(buffer);
            inner.Write(buffer);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
                inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
