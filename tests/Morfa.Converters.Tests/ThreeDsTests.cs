// 3DS: a minimal binary chunk file with one triangle.

using System.Buffers.Binary;
using System.Text;
using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class ThreeDsTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    private static byte[] Chunk(ushort id, params byte[] body)
    {
        var bytes = new byte[6 + body.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, id);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(2), bytes.Length);
        body.CopyTo(bytes, 6);
        return bytes;
    }

    private static byte[] Triangle()
    {
        using var vertices = new MemoryStream();
        vertices.Write([3, 0]); // count
        Span<byte> one = stackalloc byte[4];
        foreach (var (x, y, z) in new[] { (0f, 0f, 0f), (1f, 0f, 0f), (0f, 1f, 0f) })
        {
            foreach (var value in new[] { x, y, z })
            {
                BinaryPrimitives.WriteSingleLittleEndian(one, value);
                vertices.Write(one);
            }
        }
        var faces = new byte[] { 1, 0, 0, 0, 1, 0, 2, 0, 0, 0 };
        var mesh = Chunk(0x4100, [.. Chunk(0x4110, vertices.ToArray()), .. Chunk(0x4120, faces)]);
        var name = Encoding.ASCII.GetBytes("Tri\0");
        return Chunk(0x4D4D, Chunk(0x3D3D, [.. Chunk(0x4000, [.. name, .. mesh])]));
    }

    [Fact]
    public async Task A_3DS_triangle_becomes_a_model()
    {
        var dir = fx.NewFolder();
        var path = Path.Combine(dir, "tri.3ds");
        File.WriteAllBytes(path, Triangle());

        var job = await fx.ConvertAsync([path], new Preset { TargetFormat = "stl" });

        Assert.Equal(JobState.Completed, job.State);
        var stl = File.ReadAllBytes(job.Outputs.Single());
        Assert.True(stl.Length > 84); // header plus at least one triangle
    }

    [Fact]
    public async Task A_file_that_is_not_3DS_is_refused()
    {
        var dir = fx.NewFolder();
        var path = Path.Combine(dir, "fake.3ds");
        File.WriteAllText(path, "not a model");

        var job = await fx.ConvertAsync([path], new Preset { TargetFormat = "obj" });

        Assert.Equal(JobState.Failed, job.State);
    }
}
