// draw.io diagrams (.drawio, .dio) to SVG (then PNG, PDF and the rest through the vector and image engines).

using Morfa.Converters.Infrastructure;
using Morfa.Converters.Vector.DrawIo;
using Morfa.Domain.Conversion;

namespace Morfa.Converters.Vector;

public sealed class DrawIoConverter : IConverter
{
    public string Id => "drawio";
    public string DisplayName => "draw.io (built-in)";
    public int MaxParallelism => 0;

    public IReadOnlyList<ConversionEdge> Edges { get; } = [new("drawio", "svg")];

    public EngineStatus GetStatus() => EngineStatus.Available("draw.io diagrams → SVG (first page)", EngineVersions.BuiltIn);

    public Task<IReadOnlyList<string>> ConvertAsync(ConversionStep step, IProgress<double>? progress, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<string>>(() =>
        {
            var pages = DrawIoFile.Read(step.InputPath, cancellationToken);
            progress?.Report(0.5);
            var svg = DrawIoSvg.Render(pages[0]);
            if (pages.Count > 1)
                step.Notice?.Invoke("notice.drawio_first_page_only");
            if (step.Output.Allocate("svg") is not { } output)
                return [];
            File.WriteAllText(output, svg, new System.Text.UTF8Encoding(false));
            progress?.Report(1);
            return [output];
        }, cancellationToken);
}
