// XMind mind maps to SVG (then PNG, PDF and the rest through the vector and image engines).

using Morfa.Converters.Infrastructure;
using Morfa.Converters.Vector.XMind;
using Morfa.Domain.Conversion;

namespace Morfa.Converters.Vector;

public sealed class XMindConverter : IConverter
{
    public string Id => "xmind";
    public string DisplayName => "XMind (built-in)";
    public int MaxParallelism => 0;

    public IReadOnlyList<ConversionEdge> Edges { get; } = [new("xmind", "svg")];

    public EngineStatus GetStatus() => EngineStatus.Available("XMind mind maps → SVG (first sheet)", EngineVersions.BuiltIn);

    public Task<IReadOnlyList<string>> ConvertAsync(ConversionStep step, IProgress<double>? progress, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<string>>(() =>
        {
            var sheets = XMindFile.Read(step.InputPath, cancellationToken);
            progress?.Report(0.5);
            var svg = XMindSvg.Render(sheets[0]);
            if (step.Output.Allocate("svg") is not { } output)
                return [];
            File.WriteAllText(output, svg, new System.Text.UTF8Encoding(false));
            progress?.Report(1);
            return [output];
        }, cancellationToken);
}
