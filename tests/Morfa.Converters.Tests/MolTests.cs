// MOL V2000: the connection table read and drawn as a structure picture.

using ImageMagick;
using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class MolTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    private const string Ethanol = """
        ethanol
          Morfa  1

          3  2  0  0  0  0            999 V2000
            0.0000    0.0000    0.0000 C   0  0  0  0  0  0  0  0  0  0  0  0
            1.2990    0.7500    0.0000 O   0  0  0  0  0  0  0  0  0  0  0  0
           -1.2990    0.7500    0.0000 C   0  0  0  0  0  0  0  0  0  0  0  0
          1  2  1  0  0  0  0
          1  3  1  0  0  0  0
        M  END
        """;

    [Fact]
    public async Task A_molecule_becomes_a_picture()
    {
        var dir = fx.NewFolder();
        var mol = Path.Combine(dir, "ethanol.mol");
        File.WriteAllText(mol, Ethanol);

        var job = await fx.ConvertAsync([mol], new Preset { TargetFormat = "png" });

        Assert.Equal(JobState.Completed, job.State);
        using var image = new MagickImage(job.Outputs.Single());
        Assert.True(image.Width > 50);
        // The oxygen label and the bonds are not white.
        Assert.Contains(image.Histogram(), entry => entry.Key.R < 200);
    }

    [Fact]
    public async Task A_V3000_file_is_refused_with_its_own_message()
    {
        var dir = fx.NewFolder();
        var mol = Path.Combine(dir, "v3000.mol");
        File.WriteAllText(mol, "big\n  x\n\n  0  0  0  0  0  0  0  0  0  0999 V3000\nM  V30 BEGIN CTAB\nM  END\n");

        var job = await fx.ConvertAsync([mol], new Preset { TargetFormat = "png" });

        Assert.Equal(JobState.Failed, job.State);
        Assert.Contains("V3000", job.Files[0].ErrorDetail ?? "");
    }
}
