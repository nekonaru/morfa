// Obsidian Canvas (JSON Canvas) to Markdown text.

using Morfa.Converters.Infrastructure;
using Morfa.Converters.Vector.Canvas;
using Morfa.Domain.Conversion;
using Morfa.Domain.Formats;

namespace Morfa.Converters.Vector;

public sealed class CanvasConverter : IConverter
{
    public string Id => "canvas";
    public string DisplayName => "JSON Canvas (built-in)";
    public int MaxParallelism => 0;

    public IReadOnlyList<ConversionEdge> Edges { get; } = [new("canvas", "md")];

    public EngineStatus GetStatus() => EngineStatus.Available("Obsidian boards → Markdown", EngineVersions.BuiltIn);

    public Task<IReadOnlyList<string>> ConvertAsync(ConversionStep step, IProgress<double>? progress, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<string>>(() =>
        {
            var markdown = CanvasMarkdown.Write(step.InputPath, FormatRegistry.NameWithoutExtension(step.InputPath));
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(0.5);
            if (step.Output.Allocate("md") is not { } output)
                return [];
            File.WriteAllText(output, markdown, new System.Text.UTF8Encoding(false));
            progress?.Report(1);
            return [output];
        }, cancellationToken);
}
