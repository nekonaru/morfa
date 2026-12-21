// Nx Witness exports: the index of a version-1 export read, its largest recording copied out, and the refusals.

using System.Buffers.Binary;
using System.Text;
using Morfa.Converters.Media;
using Morfa.Domain.Conversion;

namespace Morfa.Converters.Tests;

public class NovExportTests
{
    /// <summary>A version-1 export: index, then two named streams (a recording and a layout).</summary>
    private static byte[] Export(ulong magic = 0xfed8260da9eebc04)
    {
        const int index = 16 + 256 * 16;
        var recording = "fake matroska"u8.ToArray();
        var layout = "layout"u8.ToArray();
        var first = index;
        var firstName = "camera1_1700000000000.mkv\0"u8.ToArray();
        var second = first + firstName.Length + recording.Length;
        var secondName = "layout.dat\0"u8.ToArray();
        var data = new byte[second + secondName.Length + layout.Length];
        BinaryPrimitives.WriteUInt64LittleEndian(data, magic);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(12), 2);
        BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(16), first);
        BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(32), second);
        firstName.CopyTo(data, first);
        recording.CopyTo(data, first + firstName.Length);
        secondName.CopyTo(data, second);
        layout.CopyTo(data, second + secondName.Length);
        return data;
    }

    [Fact]
    public void The_index_lists_every_stream_with_its_data()
    {
        var dir = Directory.CreateTempSubdirectory("morfa-nov-");
        try
        {
            var path = Path.Combine(dir.FullName, "export.nov");
            File.WriteAllBytes(path, Export());

            var index = NovExport.Read(path);

            Assert.False(index.Encrypted);
            Assert.Equal(2, index.Streams.Count);
            var recording = index.Streams[0];
            Assert.Equal("camera1_1700000000000.mkv", recording.Name);
            Assert.Equal("fake matroska".Length, recording.Length);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void The_largest_recording_is_copied_out()
    {
        var dir = Directory.CreateTempSubdirectory("morfa-nov-");
        try
        {
            var path = Path.Combine(dir.FullName, "export.nov");
            File.WriteAllBytes(path, Export());
            var work = Path.Combine(dir.FullName, "work");
            var notices = new List<string>();

            var extracted = NovExport.ExtractRecording(path, work, notices.Add, TestContext.Current.CancellationToken);

            Assert.NotNull(extracted);
            Assert.EndsWith(".mkv", extracted);
            Assert.Equal("fake matroska", File.ReadAllText(extracted));
            Assert.Empty(notices); // only one recording
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void A_protected_export_is_refused()
    {
        var dir = Directory.CreateTempSubdirectory("morfa-nov-");
        try
        {
            var path = Path.Combine(dir.FullName, "export.nov");
            File.WriteAllBytes(path, Export(magic: 0xfed8260da9eebc03));

            var error = Assert.Throws<ConversionRefusedException>(() =>
                NovExport.ExtractRecording(path, dir.FullName, null, TestContext.Current.CancellationToken));

            Assert.Equal("error.nov_password", error.ErrorKey);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void An_export_without_a_recording_is_refused()
    {
        var dir = Directory.CreateTempSubdirectory("morfa-nov-");
        try
        {
            var path = Path.Combine(dir.FullName, "export.nov");
            // A version-1 index with one stream that is not a recording.
            const int index = 16 + 256 * 16;
            var name = "layout.dat\0"u8.ToArray();
            var data = new byte[index + name.Length + 4];
            BinaryPrimitives.WriteUInt64LittleEndian(data, 0xfed8260da9eebc04);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(8), 1);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(12), 1);
            BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(16), index);
            name.CopyTo(data, index);
            File.WriteAllBytes(path, data);

            var error = Assert.Throws<ConversionRefusedException>(() =>
                NovExport.ExtractRecording(path, dir.FullName, null, TestContext.Current.CancellationToken));

            Assert.Equal("error.nov_no_video", error.ErrorKey);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void A_file_that_is_not_an_export_is_refused()
    {
        var dir = Directory.CreateTempSubdirectory("morfa-nov-");
        try
        {
            var path = Path.Combine(dir.FullName, "fake.nov");
            File.WriteAllText(path, "hello");

            Assert.Throws<InvalidDataException>(() => NovExport.Read(path));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
