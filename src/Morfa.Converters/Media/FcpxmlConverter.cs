// Final Cut Pro X timelines (.fcpxml) to Final Cut Pro 7 XML (xmeml), which Premiere Pro and DaVinci Resolve import.

using Morfa.Converters.Infrastructure;
using Morfa.Domain.Conversion;

namespace Morfa.Converters.Media;

public sealed class FcpxmlConverter : IConverter
{
    public string Id => "fcpxml";
    public string DisplayName => "Final Cut Pro XML (built-in)";
    public int MaxParallelism => 0;

    public IReadOnlyList<ConversionEdge> Edges { get; } = [new("fcpxml", "fcp7xml")];

    public EngineStatus GetStatus() =>
        EngineStatus.Available("Final Cut Pro X timelines → Final Cut Pro 7 XML", EngineVersions.BuiltIn);

    public Task<IReadOnlyList<string>> ConvertAsync(ConversionStep step, IProgress<double>? progress, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<string>>(() =>
        {
            var timeline = Fcpxml.Read(step.InputPath, cancellationToken);
            if (timeline.Clips.Count == 0)
                throw new InvalidDataException("The timeline has no clips to write.");
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(0.5);
            if (step.Output.Allocate("xml") is not { } output)
                return [];
            File.WriteAllText(output, Fcpxml.WriteXmeml(timeline), new System.Text.UTF8Encoding(false));
            progress?.Report(1);
            return [output];
        }, cancellationToken);
}
