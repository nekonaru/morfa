// FASTA, PHYLIP and NEXUS sequence alignments between each other.

using Morfa.Converters.Hwp.Hwpx;
using Morfa.Converters.Infrastructure;
using Morfa.Domain.Conversion;

namespace Morfa.Converters.Data;

public sealed class SequenceConverter : IConverter
{
    private static readonly string[] Formats = ["fasta", "phy", "nex"];

    public string Id => "sequences";
    public string DisplayName => "Sequence alignments (built-in)";
    public int MaxParallelism => 0;

    public IReadOnlyList<ConversionEdge> Edges { get; } =
        [.. Formats.SelectMany(from => Formats.Where(to => to != from).Select(to => new ConversionEdge(from, to)))];

    public EngineStatus GetStatus() =>
        EngineStatus.Available("FASTA, PHYLIP and NEXUS sequence alignments ↔ each other", EngineVersions.BuiltIn);

    public Task<IReadOnlyList<string>> ConvertAsync(ConversionStep step, IProgress<double>? progress, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<string>>(() =>
        {
            var text = HwpxConverter.DecodeText(File.ReadAllBytes(step.InputPath));
            cancellationToken.ThrowIfCancellationRequested();
            var alignment = SequenceAlignment.Read(text, step.From);
            var written = SequenceAlignment.Write(alignment, step.To);
            progress?.Report(0.5);
            if (step.Output.Allocate(step.To) is not { } output)
                return [];
            File.WriteAllText(output, written, new System.Text.UTF8Encoding(false));
            progress?.Report(1);
            return [output];
        }, cancellationToken);
}
