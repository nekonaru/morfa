// Valve VPK and Garry's Mod GMA archives: their own directory format read by Morfa, unpacked to a folder or repacked.

using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class ValveArchiveTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    /// <summary>A VPK 1 directory with one file ("readme.txt", preload "AB", data "CDEF") stored in it.</summary>
    private static byte[] Vpk()
    {
        using var tree = new MemoryStream();
        void Text(string value) => tree.Write([.. Encoding.ASCII.GetBytes(value), 0]);
        Text("txt");
        Text(" ");          // the root folder
        Text("readme");
        tree.Write(BitConverter.GetBytes(0u));    // CRC
        tree.Write(BitConverter.GetBytes((ushort)2)); // preload
        tree.Write(BitConverter.GetBytes((ushort)0x7FFF)); // data in this file
        tree.Write(BitConverter.GetBytes(0u));    // offset
        tree.Write(BitConverter.GetBytes(4u));    // length
        tree.Write(BitConverter.GetBytes((ushort)0xFFFF));
        tree.Write("AB"u8);
        Text("");           // end of names
        Text("");           // end of folders
        Text("");           // end of extensions
        var body = tree.ToArray();
        var file = new byte[12 + body.Length + 4];
        BitConverter.GetBytes(0x55AA1234u).CopyTo(file, 0);
        BitConverter.GetBytes(1u).CopyTo(file, 4);
        BitConverter.GetBytes((uint)body.Length).CopyTo(file, 8);
        body.CopyTo(file, 12);
        "CDEF"u8.CopyTo(file.AsSpan(12 + body.Length));
        return file;
    }

    [Fact]
    public async Task A_VPK_directory_unpacks_its_entries()
    {
        var dir = fx.NewFolder();
        var vpk = Path.Combine(dir, "pak01_dir.vpk");
        File.WriteAllBytes(vpk, Vpk());

        var job = await fx.ConvertAsync([vpk], new Preset { TargetFormat = "zip" });

        Assert.Equal(JobState.Completed, job.State);
        using var zip = ZipFile.OpenRead(job.Outputs.Single());
        var entry = zip.Entries.Single(e => e.FullName == "readme.txt");
        using var reader = new StreamReader(entry.Open());
        Assert.Equal("ABCDEF", reader.ReadToEnd()); // preload then data
    }

    /// <summary>A Source map: a VBSP header whose pakfile lump (40) holds a one-file ZIP.</summary>
    private static byte[] Map()
    {
        const int header = 8 + 64 * 16 + 4;
        using var zipBytes = new MemoryStream();
        using (var zip = new ZipArchive(zipBytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = zip.CreateEntry("materials/test.vmt");
            using var stream = entry.Open();
            stream.Write("// test"u8);
        }
        var pakfile = zipBytes.ToArray();
        var bytes = new byte[header + pakfile.Length];
        "VBSP"u8.CopyTo(bytes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), 20);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8 + 40 * 16), header);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8 + 40 * 16 + 4), pakfile.Length);
        pakfile.CopyTo(bytes, header);
        return bytes;
    }

    [Fact]
    public async Task A_BIN_CUE_image_becomes_a_plain_ISO()
    {
        var dir = fx.NewFolder();
        // Two raw MODE1/2352 sectors: 16 bytes of header, 2048 user bytes, 288 of error correction.
        var bin = Path.Combine(dir, "disc.bin");
        var bytes = new byte[2 * 2352];
        for (var sector = 0; sector < 2; sector++)
        {
            for (var i = 0; i < 2048; i++)
                bytes[sector * 2352 + 16 + i] = (byte)(sector * 10 + i % 10);
        }
        File.WriteAllBytes(bin, bytes);
        var cue = Path.Combine(dir, "disc.cue");
        File.WriteAllText(cue, "FILE \"disc.bin\" BINARY\n  TRACK 01 MODE1/2352\n    INDEX 01 00:00:00\n");

        var job = await fx.ConvertAsync([cue], new Preset { TargetFormat = "iso" });

        Assert.Equal(JobState.Completed, job.State);
        var iso = File.ReadAllBytes(job.Outputs.Single());
        Assert.Equal(2 * 2048, iso.Length);
        Assert.Equal(0, iso[0]);
        Assert.Equal(10, iso[2048]); // the second sector's user data
    }

    [Fact]
    public async Task A_cue_without_a_data_track_is_refused()
    {
        var dir = fx.NewFolder();
        var cue = Path.Combine(dir, "audio.cue");
        File.WriteAllText(cue, "FILE \"audio.bin\" BINARY\n  TRACK 01 AUDIO\n    INDEX 01 00:00:00\n");

        var job = await fx.ConvertAsync([cue], new Preset { TargetFormat = "iso" });

        Assert.Equal(JobState.Failed, job.State);
    }

    [Fact]
    public async Task A_Source_map_unpacks_its_packed_files()
    {
        var dir = fx.NewFolder();
        var bsp = Path.Combine(dir, "map.bsp");
        File.WriteAllBytes(bsp, Map());

        var job = await fx.ConvertAsync([bsp], new Preset { TargetFormat = "zip" });

        Assert.Equal(JobState.Completed, job.State);
        using var output = ZipFile.OpenRead(job.Outputs.Single());
        Assert.Contains(output.Entries, e => e.FullName == "materials/test.vmt");
    }

    [Fact]
    public async Task A_map_without_packed_files_is_refused()
    {
        var dir = fx.NewFolder();
        var bsp = Path.Combine(dir, "empty.bsp");
        var bytes = new byte[8 + 64 * 16 + 4];
        "VBSP"u8.CopyTo(bytes);
        File.WriteAllBytes(bsp, bytes);

        var job = await fx.ConvertAsync([bsp], new Preset { TargetFormat = "zip" });

        Assert.Equal(JobState.Failed, job.State);
    }

    [Fact]
    public async Task A_folder_written_as_an_ISO_reads_back_with_its_files_and_folders()
    {
        var dir = fx.NewFolder();
        var source = Path.Combine(dir, "disc");
        Directory.CreateDirectory(Path.Combine(source, "sub"));
        File.WriteAllText(Path.Combine(source, "hello.txt"), "hello from the ISO");
        File.WriteAllText(Path.Combine(source, "sub", "deep.txt"), "a file in a folder");

        var written = await fx.ConvertAsync([source], new Preset { TargetFormat = "iso", Archive = { CombineIntoOne = true } });
        Assert.True(written.State == JobState.Completed, $"{written.Files[0].ErrorKey} {written.Files[0].ErrorDetail}");
        var iso = written.Outputs.Single();
        Assert.Equal(".iso", Path.GetExtension(iso));

        // Read back through Morfa's own ISO reader (7-Zip).
        var read = await fx.ConvertAsync([iso], new Preset { TargetFormat = "zip" });
        Assert.Equal(JobState.Completed, read.State);
        using var zip = ZipFile.OpenRead(read.Outputs.Single());
        var names = zip.Entries.Select(e => e.FullName.Replace('\\', '/')).ToList();
        Assert.Contains(names, name => name.EndsWith("hello.txt", StringComparison.OrdinalIgnoreCase));
        var deep = zip.Entries.First(e => e.FullName.Replace('\\', '/').EndsWith("deep.txt", StringComparison.OrdinalIgnoreCase));
        using var reader = new StreamReader(deep.Open());
        Assert.Equal("a file in a folder", reader.ReadToEnd());
    }

    [Fact]
    public async Task An_archive_written_as_an_ISO_holds_the_same_files()
    {
        var dir = fx.NewFolder();
        var source = Path.Combine(dir, "in.txt");
        File.WriteAllText(source, "one file");
        var zipPath = Path.Combine(dir, "in.zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            zip.CreateEntryFromFile(source, "in.txt");
        var job = await fx.ConvertAsync([zipPath], new Preset { TargetFormat = "iso" });
        Assert.Equal(JobState.Completed, job.State);
        var back = await fx.ConvertAsync([job.Outputs.Single()], new Preset { TargetFormat = "zip" });
        using var read = ZipFile.OpenRead(back.Outputs.Single());
        Assert.Contains(read.Entries, e => e.FullName.EndsWith("in.txt", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_GMA_addon_unpacks_its_files()
    {
        var dir = fx.NewFolder();
        var gma = Path.Combine(dir, "addon.gma");
        File.WriteAllBytes(gma, Addon());
        var job = await fx.ConvertAsync([gma], new Preset { TargetFormat = "zip" });

        Assert.Equal(JobState.Completed, job.State);
        using var zip = ZipFile.OpenRead(job.Outputs.Single());
        var entry = zip.Entries.Single(e => e.FullName == "lua/autorun/test.lua");
        using var reader = new StreamReader(entry.Open());
        Assert.Equal("print('hi')", reader.ReadToEnd());
    }

    /// <summary>A GMA 3 with one Lua file.</summary>
    private static byte[] Addon()
    {
        var content = Encoding.UTF8.GetBytes("print('hi')");
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("GMAD"u8);
        writer.Write((byte)3);
        writer.Write(0ul); // steam id
        writer.Write(0ul); // timestamp
        writer.Write("gmod"u8);
        writer.Write((byte)0); // required content, one entry, then the end
        writer.Write((byte)0);
        foreach (var text in new[] { "Test addon", "{}", "Morfa" })
        {
            writer.Write(Encoding.UTF8.GetBytes(text));
            writer.Write((byte)0);
        }
        writer.Write(1); // addon version
        writer.Write(1u); // file number
        writer.Write("lua/autorun/test.lua"u8);
        writer.Write((byte)0);
        writer.Write((long)content.Length);
        writer.Write(0u); // CRC: unchecked when 0
        writer.Write(0u); // end of the list
        writer.Write(0u); // addon CRC
        writer.Write(content);
        return stream.ToArray();
    }
}
