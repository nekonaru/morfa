// Valve VPK and Garry's Mod GMA archives: their own directory format read by Morfa, unpacked to a folder or repacked.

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
