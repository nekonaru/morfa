// Sequence alignments: FASTA, PHYLIP and NEXUS read into the same records and written back.

using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class SequenceTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    private const string Fasta = ">alpha\nACGTACGT\nAC\n>beta\nACGTTTGG\nAC\n";

    [Fact]
    public async Task Fasta_becomes_phylip_and_nexus_and_back()
    {
        var dir = fx.NewFolder();
        var fasta = Path.Combine(dir, "alignment.fasta");
        File.WriteAllText(fasta, Fasta);

        var phy = await fx.ConvertAsync([fasta], new Preset { TargetFormat = "phy" });
        Assert.Equal(JobState.Completed, phy.State);
        var phylip = File.ReadAllText(phy.Outputs.Single());
        Assert.StartsWith("2 10", phylip);
        Assert.Contains("alpha     ACGTACGTAC", phylip);

        var nex = await fx.ConvertAsync([fasta], new Preset { TargetFormat = "nex" });
        var nexus = File.ReadAllText(nex.Outputs.Single());
        Assert.Contains("#NEXUS", nexus);
        Assert.Contains("NTAX=2 NCHAR=10", nexus);
        Assert.Contains("alpha ACGTACGTAC", nexus);

        var back = await fx.ConvertAsync([nex.Outputs.Single()], new Preset { TargetFormat = "fasta" });
        Assert.Equal(JobState.Completed, back.State);
        Assert.Contains(">alpha", File.ReadAllText(back.Outputs.Single()));
    }

    [Fact]
    public async Task A_nexus_with_comments_and_interleaved_rows_is_read()
    {
        var dir = fx.NewFolder();
        var path = Path.Combine(dir, "data.nex");
        File.WriteAllText(path, """
            #NEXUS
            [a comment [nested] here]
            BEGIN DATA;
              DIMENSIONS NTAX=2 NCHAR=6;
              FORMAT DATATYPE=DNA GAP=-;
              MATRIX
                'one taxon' ACG
                two TTT
                ACG
                TTT
              ;
            END;
            """);

        var job = await fx.ConvertAsync([path], new Preset { TargetFormat = "fasta" });

        Assert.Equal(JobState.Completed, job.State);
        var fasta = File.ReadAllText(job.Outputs.Single());
        Assert.Contains(">one taxon", fasta);
        Assert.Contains("ACGACG", fasta);
        Assert.Contains("TTTTTT", fasta);
    }

    [Fact]
    public async Task Unaligned_sequences_are_refused_for_phylip()
    {
        var dir = fx.NewFolder();
        var fasta = Path.Combine(dir, "ragged.fasta");
        File.WriteAllText(fasta, ">a\nACGT\n>b\nACG\n");

        var job = await fx.ConvertAsync([fasta], new Preset { TargetFormat = "phy" });

        Assert.Equal(JobState.Failed, job.State);
    }
}
