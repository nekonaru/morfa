// G-code of 3D printers and CNC machines to a top-view toolpath (SVG).

using Morfa.Converters.Infrastructure;
using Morfa.Domain.Conversion;

namespace Morfa.Converters.Cad;

public sealed class GcodeConverter : IConverter
{
    public string Id => "gcode";
    public string DisplayName => "G-code (built-in)";
    public int MaxParallelism => 0;

    public IReadOnlyList<ConversionEdge> Edges { get; } = [new("gcode", "svg")];

    public EngineStatus GetStatus() => EngineStatus.Available("G-code → toolpath picture", EngineVersions.BuiltIn);

    public Task<IReadOnlyList<string>> ConvertAsync(ConversionStep step, IProgress<double>? progress, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<string>>(() =>
        {
            var svg = GcodeDrawing.ToSvg(step.InputPath, cancellationToken);
            progress?.Report(0.7);
            if (step.Output.Allocate("svg") is not { } output)
                return [];
            File.WriteAllText(output, svg, new System.Text.UTF8Encoding(false));
            progress?.Report(1);
            return [output];
        }, cancellationToken);
}
