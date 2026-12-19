// Valve pak files (.vpk) of the Source engine: a directory file (pak01_dir.vpk) lists every entry, nested by
// extension, folder and name, and the data sits in the same file or in pak01_000.vpk, pak01_001.vpk and so on.
// Only extraction is done; each entry is checked against the file it lives in before it is copied.

using System.Text;
using Morfa.Domain.Formats;

namespace Morfa.Converters.Archives;

internal static class VpkArchive
{
    /// <summary>The VPK signature ("VPK " little endian).</summary>
    private const uint Magic = 0x55AA1234;

    /// <summary>Archive index that means "the data is in the directory file itself".</summary>
    private const ushort DirectoryData = 0x7FFF;

    /// <summary>Most entries read; a game's pak files have tens of thousands.</summary>
    public const int MaxEntries = 1_000_000;

    /// <summary>Longest extension, folder or file name read.</summary>
    private const int MaxName = 1024;

    /// <summary>One entry of the directory: where its preload and its data are.</summary>
    private sealed record Entry(string Name, byte[] Preload, ushort ArchiveIndex, long Offset, long Length);

    public static void Extract(string path, string folder, CancellationToken cancellationToken)
    {
        var archiveName = Path.GetFileName(path);
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        if (reader.ReadUInt32() != Magic)
            throw ArchiveSafety.Damaged(archiveName, "not a VPK directory (wrong signature)");
        var version = reader.ReadUInt32();
        if (version is < 1 or > 2)
            throw ArchiveSafety.Damaged(archiveName, $"unsupported VPK version {version}");
        var treeSize = reader.ReadUInt32();
        if (version == 2)
        {
            reader.ReadUInt32(); // file data section size
            reader.ReadUInt32(); // archive MD5 section size
            reader.ReadUInt32(); // other MD5 section size
            reader.ReadUInt32(); // signature section size
        }
        var treeStart = stream.Position;
        var dataStart = treeStart + treeSize;
        if (treeSize == 0 || dataStart > stream.Length)
            throw ArchiveSafety.Damaged(archiveName, "the directory tree runs past the file");

        string ReadName()
        {
            var text = new StringBuilder();
            while (true)
            {
                if (stream.Position >= dataStart)
                    throw ArchiveSafety.Damaged(archiveName, "a name runs into the data");
                var b = reader.ReadByte();
                if (b == 0)
                    return text.ToString();
                if (text.Length >= MaxName)
                    throw ArchiveSafety.Damaged(archiveName, "a name is too long");
                text.Append((char)b);
            }
        }

        var entries = new List<Entry>();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var extension = ReadName();
            if (extension.Length == 0)
                break;
            while (true)
            {
                var folderName = ReadName();
                if (folderName.Length == 0)
                    break;
                // A single space names the root folder (an empty string ends the list).
                if (folderName == " ")
                    folderName = "";
                while (true)
                {
                    var name = ReadName();
                    if (name.Length == 0)
                        break;
                    if (entries.Count >= MaxEntries)
                        throw ArchiveSafety.Damaged(archiveName, "too many entries");
                    reader.ReadUInt32(); // CRC
                    var preloadBytes = reader.ReadUInt16();
                    var archiveIndex = reader.ReadUInt16();
                    var offset = reader.ReadUInt32();
                    var length = reader.ReadUInt32();
                    if (reader.ReadUInt16() != 0xFFFF)
                        throw ArchiveSafety.Damaged(archiveName, "an entry does not end where it should");
                    var entryName = (folderName.Length > 0 ? folderName + "/" : "") + name + "." + extension;
                    var preload = reader.ReadBytes(preloadBytes);
                    if (preload.Length != preloadBytes)
                        throw ArchiveSafety.Damaged(archiveName, "preload data runs past the file");
                    entries.Add(new Entry(entryName, preload, archiveIndex, offset, length));
                }
            }
        }

        // Check every name and the room before writing anything.
        foreach (var entry in entries)
            ArchiveSafety.ResolveEntryPath(folder, entry.Name, archiveName);
        ArchiveSafety.EnsureRoom(entries.Sum(e => (long)e.Preload.Length + e.Length), folder, archiveName);

        var stem = Path.GetFileNameWithoutExtension(path);
        if (stem.EndsWith("_dir", StringComparison.OrdinalIgnoreCase))
            stem = stem[..^4];
        var archives = new Dictionary<ushort, FileStream>();
        try
        {
            foreach (var entry in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var target = ArchiveSafety.ResolveEntryPath(folder, entry.Name, archiveName);
                target = ArchiveFiles.UniquePath(target);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16);
                output.Write(entry.Preload);
                if (entry.Length == 0)
                    continue;
                FileStream data;
                long start;
                if (entry.ArchiveIndex == DirectoryData)
                {
                    data = (FileStream)stream;
                    start = dataStart + entry.Offset;
                }
                else
                {
                    if (!archives.TryGetValue(entry.ArchiveIndex, out data!))
                    {
                        var archivePath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!,
                            $"{stem}_{entry.ArchiveIndex:000}.vpk");
                        archives[entry.ArchiveIndex] = data = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    }
                    start = entry.Offset;
                }
                if (start + entry.Length > data.Length)
                    throw ArchiveSafety.Damaged(archiveName, $"{entry.Name} runs past its archive");
                data.Position = start;
                ArchiveFiles.CopyLimited(new BoundedStream(data, entry.Length), output, entry.Length, cancellationToken);
            }
        }
        finally
        {
            foreach (var archive in archives.Values)
                archive.Dispose();
        }
    }
}
