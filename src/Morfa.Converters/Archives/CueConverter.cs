// BIN/CUE disc images to a plain ISO (the first data track), which the ISO reader then unpacks.

using Morfa.Converters.Infrastructure;
using Morfa.Domain.Conversion;

namespace Morfa.Converters.Archives;

public sealed class CueConverter : IConverter
{
    public string Id => "cue";
    public string DisplayName => "BIN/CUE disc images (built-in)";
    public int MaxParallelism => 0;

    public IReadOnlyList<ConversionEdge> Edges { get; } = [new("cue", "iso")];

    public EngineStatus GetStatus() => EngineStatus.Available("BIN/CUE → ISO (first data track)", EngineVersions.BuiltIn);

    public Task<IReadOnlyList<string>> ConvertAsync(ConversionStep step, IProgress<double>? progress, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<string>>(() =>
        {
            if (step.Output.Allocate("iso") is not { } output)
                return [];
            CueImage.Extract(step.InputPath, output, cancellationToken);
            progress?.Report(1);
            return [output];
        }, cancellationToken);
}
