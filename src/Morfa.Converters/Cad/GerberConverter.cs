// Gerber PCB layers to SVG toolpaths (GerberDrawing).

using Morfa.Converters.Infrastructure;
using Morfa.Converters.Cad;
using Morfa.Domain.Conversion;

namespace Morfa.Converters.Cad;

public sealed class GerberConverter : IConverter
{
    public string Id => "gerber";
    public string DisplayName => "Gerber (built-in)";
    public int MaxParallelism => 0;

    public IReadOnlyList<ConversionEdge> Edges { get; } = [new("gerber", "svg")];

    public EngineStatus GetStatus() => EngineStatus.Available("Gerber PCB layers → SVG", EngineVersions.BuiltIn);

    public Task<IReadOnlyList<string>> ConvertAsync(ConversionStep step, IProgress<double>? progress, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<string>>(() =>
        {
            var svg = GerberDrawing.ToSvg(step.InputPath, cancellationToken);
            progress?.Report(0.7);
            if (step.Output.Allocate("svg") is not { } output)
                return [];
            File.WriteAllText(output, svg, new System.Text.UTF8Encoding(false));
            progress?.Report(1);
            return [output];
        }, cancellationToken);
}
