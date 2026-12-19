// SMD (Studiomdl data): the triangles section as a model, the skeleton ignored.

using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class SmdTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    private const string Triangle = """
        version 1
        nodes
        0 "root" -1
        end
        skeleton
        time 0
        0 0 0 0 0 0 0
        end
        triangles
        body
        0 0 0 0  0 0 1  0 0  1 0 0 0
        0 1 0 0  0 0 1  1 0  1 0 0 0
        0 0 1 0  0 0 1  0 1  1 0 0 0
        0 1 0 0  0 0 1  1 0  1 0 0 0
        0 0 1 0  0 0 1  0 1  1 0 0 0
        0 1 1 0  0 0 1  1 1  1 0 0 0
        end
        """;

    [Fact]
    public async Task A_SMD_mesh_becomes_a_model()
    {
        var dir = fx.NewFolder();
        var smd = Path.Combine(dir, "mesh.smd");
        File.WriteAllText(smd, Triangle);

        var job = await fx.ConvertAsync([smd], new Preset { TargetFormat = "obj" });

        Assert.Equal(JobState.Completed, job.State);
        var obj = File.ReadAllText(job.Outputs.First(o => o.EndsWith(".obj", StringComparison.OrdinalIgnoreCase)));
        Assert.Contains("v ", obj);
        Assert.Contains("f ", obj);
    }

    [Fact]
    public async Task An_SMD_without_triangles_is_refused()
    {
        var dir = fx.NewFolder();
        var smd = Path.Combine(dir, "empty.smd");
        File.WriteAllText(smd, "version 1\nnodes\n0 \"root\" -1\nend\n");

        var job = await fx.ConvertAsync([smd], new Preset { TargetFormat = "obj" });

        Assert.Equal(JobState.Failed, job.State);
    }
}
