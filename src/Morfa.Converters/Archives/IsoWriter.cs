// Writes ISO 9660 disc images with a Joliet tree (Windows, macOS and Linux read the long Unicode names from it; the
// plain tree keeps an uppercase 8.3-style name for old readers). Every folder gets its own extent, path tables are
// written in both byte orders, and file data follows the directories. The image is built under a temporary name and
// moved into place when complete.

using System.Buffers.Binary;
using System.Text;

namespace Morfa.Converters.Archives;

internal static class IsoWriter
{
    private const int Sector = 2048;

    /// <summary>Most entries (files and folders) an image may hold.</summary>
    public const int MaxEntries = 200_000;

    private sealed class Entry(string name, bool directory)
    {
        public string Name { get; } = name;
        public bool IsDirectory { get; } = directory;
        public List<Entry> Children { get; } = [];
        public Entry? Parent { get; set; }
        public string? SourcePath { get; init; }
        public long Size { get; init; }
        public long Lba { get; set; }
        public long Length { get; set; }
        public long JolietLba { get; set; }
        public long JolietLength { get; set; }
        public string IsoName { get; set; } = "";
        public int Number { get; set; }
    }

    public static void Write(IReadOnlyList<PackItem> items, string outputPath, string volumeName, CancellationToken cancellationToken)
    {
        var root = Build(items);
        var folders = Breadth(root);
        var files = folders.SelectMany(f => f.Children).Where(c => !c.IsDirectory).Distinct().ToList();
        AssignIsoNames(folders);

        // Layout: 16 system sectors, 3 descriptors, 4 path tables, the ISO folders, the Joliet folders, then the data.
        var isoPathSize = PathTableSize(folders, joliet: false);
        var jolietPathSize = PathTableSize(folders, joliet: true);
        long next = 19;
        var isoPathL = next;
        next += Sectors(isoPathSize);
        var isoPathM = next;
        next += Sectors(isoPathSize);
        var jolietPathL = next;
        next += Sectors(jolietPathSize);
        var jolietPathM = next;
        next += Sectors(jolietPathSize);
        foreach (var folder in folders)
        {
            folder.Length = DirectoryLength(folder, joliet: false);
            folder.Lba = next;
            next += Sectors(folder.Length);
        }
        foreach (var folder in folders)
        {
            folder.JolietLength = DirectoryLength(folder, joliet: true);
            folder.JolietLba = next;
            next += Sectors(folder.JolietLength);
        }
        foreach (var file in files)
        {
            file.Lba = next;
            next += Sectors(file.Size);
        }
        var total = next;

        var folderPath = Path.GetDirectoryName(Path.GetFullPath(outputPath))!;
        Directory.CreateDirectory(folderPath);
        var temporary = outputPath + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 16))
            {
                stream.SetLength(total * Sector);
                WriteDescriptor(stream, type: 1, root, total, isoPathSize, isoPathL, isoPathM, volumeName, joliet: false);
                WriteDescriptor(stream, type: 2, root, total, jolietPathSize, jolietPathL, jolietPathM, volumeName, joliet: true);
                WriteTerminator(stream);
                WritePathTable(stream, folders, isoPathL, joliet: false, bigEndian: false);
                WritePathTable(stream, folders, isoPathM, joliet: false, bigEndian: true);
                WritePathTable(stream, folders, jolietPathL, joliet: true, bigEndian: false);
                WritePathTable(stream, folders, jolietPathM, joliet: true, bigEndian: true);
                foreach (var folder in folders)
                {
                    stream.Position = folder.Lba * Sector;
                    stream.Write(DirectoryBytes(folder, joliet: false));
                }
                foreach (var folder in folders)
                {
                    stream.Position = folder.JolietLba * Sector;
                    stream.Write(DirectoryBytes(folder, joliet: true));
                }
                foreach (var file in files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    stream.Position = file.Lba * Sector;
                    using var input = File.OpenRead(file.SourcePath!);
                    input.CopyTo(stream);
                }
            }
            File.Move(temporary, outputPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    private static Entry Build(IReadOnlyList<PackItem> items)
    {
        var root = new Entry("", directory: true);
        var count = 0;
        foreach (var item in items)
        {
            var parts = item.EntryName.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
            var parent = root;
            foreach (var part in parts[..Math.Max(0, parts.Length - 1)])
                parent = Folder(parent, part);
            var last = parts.Length > 0 ? parts[^1] : Path.GetFileName(item.SourcePath);
            if (File.Exists(item.SourcePath))
            {
                parent.Children.Add(new Entry(last, directory: false) { SourcePath = item.SourcePath, Size = new FileInfo(item.SourcePath).Length });
                if (++count > MaxEntries)
                    throw new InvalidDataException("Too many files for one ISO image.");
            }
            else if (Directory.Exists(item.SourcePath))
            {
                AddFolder(Folder(parent, last), item.SourcePath);
            }
        }
        return root;

        static Entry Folder(Entry parent, string name)
        {
            var existing = parent.Children.FirstOrDefault(c => c.IsDirectory && c.Name == name);
            if (existing is not null)
                return existing;
            var made = new Entry(name, directory: true) { Parent = parent };
            parent.Children.Add(made);
            return made;
        }

        void AddFolder(Entry folder, string path)
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(path).Order(StringComparer.OrdinalIgnoreCase))
            {
                if (++count > MaxEntries)
                    throw new InvalidDataException("Too many files for one ISO image.");
                if (Directory.Exists(entry))
                    AddFolder(Folder(folder, Path.GetFileName(entry)), entry);
                else
                    folder.Children.Add(new Entry(Path.GetFileName(entry), directory: false) { SourcePath = entry, Size = new FileInfo(entry).Length });
            }
        }
    }

    /// <summary>Folders level by level, children sorted, numbered as the path table needs.</summary>
    private static List<Entry> Breadth(Entry root)
    {
        var list = new List<Entry> { root };
        for (var at = 0; at < list.Count; at++)
        {
            foreach (var child in list[at].Children.Where(c => c.IsDirectory).OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
                list.Add(child);
        }
        for (var i = 0; i < list.Count; i++)
            list[i].Number = i + 1;
        return list;
    }

    /// <summary>Uppercase, safe names for the plain tree, unique among siblings.</summary>
    private static void AssignIsoNames(List<Entry> folders)
    {
        foreach (var folder in folders)
        {
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var child in folder.Children)
            {
                var stem = new string(child.Name.ToUpperInvariant()
                    .Select(c => c is (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_' or '-' or '.' ? c : '_').ToArray()).Trim('_', '.');
                if (stem.Length == 0)
                    stem = child.IsDirectory ? "FOLDER" : "FILE";
                if (stem.Length > 26)
                    stem = stem[..26];
                var name = stem;
                for (var n = 2; !taken.Add(name); n++)
                    name = stem[..Math.Min(stem.Length, 24)] + "_" + n;
                child.IsoName = name;
            }
        }
    }

    /// <summary>The identifier of a record: the name, with ";1" for files, as UCS-2 in the Joliet tree.</summary>
    private static byte[] Identifier(Entry entry, bool joliet)
    {
        if (joliet)
            return Encoding.BigEndianUnicode.GetBytes(entry.IsDirectory ? entry.Name : entry.Name + ";1");
        return Encoding.ASCII.GetBytes(entry.IsDirectory ? entry.IsoName : entry.IsoName + ";1");
    }

    private static int RecordLength(int identifierLength) => 33 + identifierLength + (identifierLength % 2 == 0 ? 1 : 0);

    /// <summary>Bytes of a folder's records: itself, its parent and every child, at least one sector.</summary>
    private static long DirectoryLength(Entry folder, bool joliet)
    {
        long length = RecordLength(1) + RecordLength(1);
        foreach (var child in folder.Children)
        {
            var record = RecordLength(Identifier(child, joliet).Length);
            var room = Sector - length % Sector;
            length += record > room ? record + room : record;
        }
        return Math.Max(Sector, (length + Sector - 1) / Sector * Sector);
    }

    private static byte[] DirectoryBytes(Entry folder, bool joliet)
    {
        using var memory = new MemoryStream();
        var selfLba = joliet ? folder.JolietLba : folder.Lba;
        var selfLength = joliet ? folder.JolietLength : folder.Length;
        WriteRecord(memory, [0], selfLba, selfLength, directory: true);
        var parent = folder.Parent ?? folder;
        // The parent entry is the single byte 1.
        WriteRecord(memory, [1], joliet ? parent.JolietLba : parent.Lba, joliet ? parent.JolietLength : parent.Length, directory: true);
        foreach (var child in folder.Children)
        {
            var identifier = Identifier(child, joliet);
            var room = Sector - memory.Length % Sector;
            if (RecordLength(identifier.Length) > room)
                memory.Write(new byte[room]);
            WriteRecord(memory, identifier, child.IsDirectory ? (joliet ? child.JolietLba : child.Lba) : child.Lba,
                child.IsDirectory ? (joliet ? child.JolietLength : child.Length) : child.Size, child.IsDirectory);
        }
        var length = joliet ? folder.JolietLength : folder.Length;
        while (memory.Length < length)
            memory.Write(new byte[Sector]);
        return memory.ToArray()[..(int)length];
    }

    private static void WriteRecord(Stream stream, byte[] identifier, long lba, long length, bool directory)
    {
        stream.WriteByte((byte)RecordLength(identifier.Length));
        stream.WriteByte(0);
        Both32(stream, (uint)lba);
        Both32(stream, (uint)length);
        stream.Write(Date());
        stream.WriteByte(directory ? (byte)2 : (byte)0);
        stream.WriteByte(0);
        stream.WriteByte(0);
        Both16(stream, 1);
        stream.WriteByte((byte)identifier.Length);
        stream.Write(identifier);
        if (identifier.Length % 2 == 0)
            stream.WriteByte(0);
    }

    private static int PathTableSize(List<Entry> folders, bool joliet)
    {
        var size = 0;
        foreach (var folder in folders)
        {
            var name = folder == folders[0] ? 1 : joliet ? folder.Name.Length * 2 : Encoding.ASCII.GetByteCount(folder.IsoName);
            size += 8 + name + (name % 2 == 1 ? 1 : 0);
        }
        return Math.Max(size, 10);
    }

    private static void WritePathTable(Stream stream, List<Entry> folders, long lba, bool joliet, bool bigEndian)
    {
        stream.Position = lba * Sector;
        Span<byte> four = stackalloc byte[4];
        Span<byte> two = stackalloc byte[2];
        foreach (var folder in folders)
        {
            var name = folder == folders[0]
                ? new byte[] { 0 }
                : joliet ? Encoding.BigEndianUnicode.GetBytes(folder.Name) : Encoding.ASCII.GetBytes(folder.IsoName);
            stream.WriteByte((byte)name.Length);
            stream.WriteByte(0);
            var extent = (uint)(joliet ? folder.JolietLba : folder.Lba);
            var parent = (ushort)(folder == folders[0] ? 1 : folder.Parent!.Number);
            if (bigEndian)
            {
                BinaryPrimitives.WriteUInt32BigEndian(four, extent);
                stream.Write(four);
                BinaryPrimitives.WriteUInt16BigEndian(two, parent);
                stream.Write(two);
            }
            else
            {
                BinaryPrimitives.WriteUInt32LittleEndian(four, extent);
                stream.Write(four);
                BinaryPrimitives.WriteUInt16LittleEndian(two, parent);
                stream.Write(two);
            }
            stream.Write(name);
            if (name.Length % 2 == 1)
                stream.WriteByte(0);
        }
    }

    private static void WriteDescriptor(Stream stream, byte type, Entry root, long total, long pathSize,
        long pathL, long pathM, string volumeName, bool joliet)
    {
        using var memory = new MemoryStream();
        memory.WriteByte(type);
        memory.Write("CD001"u8);
        memory.WriteByte(1);
        memory.WriteByte(0); // flags
        var identifier = joliet ? Encoding.BigEndianUnicode.GetBytes(volumeName.ToUpperInvariant()) : Encoding.ASCII.GetBytes(volumeName.ToUpperInvariant());
        // System identifier: 32 spaces. Volume identifier: the name, padded.
        var system = Enumerable.Repeat((byte)' ', 32).ToArray();
        memory.Write(system);
        var volume = joliet ? new byte[32] : Enumerable.Repeat((byte)' ', 32).ToArray();
        identifier.AsSpan(0, Math.Min(identifier.Length, 32)).CopyTo(volume);
        memory.Write(volume);
        memory.Write(new byte[8]);
        Both32(memory, (uint)total);
        var escape = new byte[32];
        if (joliet)
            "%/E"u8.CopyTo(escape); // the Joliet escape sequences at offset 88
        memory.Write(escape);
        Both16(memory, 1);
        Both16(memory, 1);
        Both16(memory, Sector);
        Both32(memory, (uint)pathSize);
        WriteU32(memory, (uint)pathL, bigEndian: false);
        WriteU32(memory, 0, bigEndian: false);
        WriteU32(memory, (uint)pathM, bigEndian: true);
        WriteU32(memory, 0, bigEndian: true);
        WriteRecord(memory, [0], joliet ? root.JolietLba : root.Lba, joliet ? root.JolietLength : root.Length, directory: true);
        var spaces = Enumerable.Repeat((byte)' ', 128).ToArray();
        for (var i = 0; i < 4; i++)
            memory.Write(spaces);
        var shortSpaces = Enumerable.Repeat((byte)' ', 37).ToArray();
        for (var i = 0; i < 3; i++)
            memory.Write(shortSpaces);
        var now = DateTime.Now;
        memory.Write(LongDate(now));
        memory.Write(LongDate(now));
        memory.Write(Enumerable.Repeat((byte)'0', 16).Append((byte)0).ToArray());
        memory.Write(Enumerable.Repeat((byte)'0', 16).Append((byte)0).ToArray());
        memory.WriteByte(1);
        memory.WriteByte(0);
        if (memory.Length > Sector)
            throw new InvalidDataException("The ISO volume descriptor is too long.");
        while (memory.Length < Sector)
            memory.WriteByte(0);
        stream.Position = (type == 1 ? 16L : 17L) * Sector;
        memory.Position = 0;
        memory.CopyTo(stream);
    }

    /// <summary>A 17-byte date with the timezone (minutes from GMT, a byte with 15-minute units).</summary>
    private static byte[] LongDate(DateTime time)
    {
        var text = time.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture) + "00";
        return [.. Encoding.ASCII.GetBytes(text), 0];
    }

    private static void WriteTerminator(Stream stream)
    {
        stream.Position = 18L * Sector;
        stream.Write([255, (byte)'C', (byte)'D', (byte)'0', (byte)'0', (byte)'1', 1]);
    }

    /// <summary>A date in ISO 9660's 7-byte form (years since 1900).</summary>
    private static byte[] Date()
    {
        var now = DateTime.Now;
        return [(byte)(now.Year - 1900), (byte)now.Month, (byte)now.Day, (byte)now.Hour, (byte)now.Minute, (byte)now.Second, 0];
    }

    private static long Sectors(long bytes) => Math.Max(1, (bytes + Sector - 1) / Sector);

    private static void Both32(Stream stream, uint value)
    {
        WriteU32(stream, value, bigEndian: false);
        WriteU32(stream, value, bigEndian: true);
    }

    private static void Both16(Stream stream, ushort value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
        BinaryPrimitives.WriteUInt16BigEndian(bytes[2..], value);
        stream.Write(bytes);
    }

    private static void WriteU32(Stream stream, uint value, bool bigEndian)
    {
        Span<byte> bytes = stackalloc byte[4];
        if (bigEndian)
            BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        else
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        stream.Write(bytes);
    }
}
