// MDL MOL (V2000) to a structure picture (PNG): the molecule's 2D coordinates drawn by MolDepiction.

using Morfa.Converters.Infrastructure;
using Morfa.Converters.Vector.Chemistry;
using Morfa.Domain.Conversion;
using SkiaSharp;

namespace Morfa.Converters.Vector;

public sealed class ChemistryConverter : IConverter
{
    public string Id => "chemistry";
    public string DisplayName => "Chemical structures (built-in)";
    public int MaxParallelism => 0;

    public IReadOnlyList<ConversionEdge> Edges { get; } = [new("mol", "png")];

    public EngineStatus GetStatus() => EngineStatus.Available("MDL MOL (V2000) → structure picture", EngineVersions.BuiltIn);

    public Task<IReadOnlyList<string>> ConvertAsync(ConversionStep step, IProgress<double>? progress, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<string>>(() =>
        {
            var molecule = MolFile.Read(step.InputPath);
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(0.5);
            using var bitmap = MolDepiction.Draw(molecule);
            var output = step.Output.Allocate("png");
            if (output is null)
                return [];
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            using var stream = File.Create(output);
            data.SaveTo(stream);
            progress?.Report(1);
            return [output];
        }, cancellationToken);
}
