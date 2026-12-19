// GPL, ACT and PAL colour palettes between each other, to a hex list (TXT or JSON) and to a swatch picture (PNG).

using Morfa.Converters.Infrastructure;
using Morfa.Domain.Conversion;

namespace Morfa.Converters.Data;

public sealed class PaletteConverter : IConverter
{
    public string Id => "palettes";
    public string DisplayName => "Colour palettes (built-in)";
    public int MaxParallelism => 0;

    private static readonly string[] Readable = ["gpl", "act", "pal"];
    private static readonly string[] Written = ["gpl", "act", "txt", "json", "png"];

    public IReadOnlyList<ConversionEdge> Edges { get; } =
        [.. Readable.SelectMany(from => Written.Select(to => new ConversionEdge(from, to)))];

    public EngineStatus GetStatus() =>
        EngineStatus.Available("GPL, ACT and PAL palettes ↔ each other, to a hex list and to a swatch picture", EngineVersions.BuiltIn);

    public Task<IReadOnlyList<string>> ConvertAsync(ConversionStep step, IProgress<double>? progress, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<string>>(() =>
        {
            var entries = Palettes.Read(step.InputPath, step.From);
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(0.5);
            var output = step.Output.Allocate(step.To);
            if (output is null)
                return [];
            switch (step.To)
            {
                case "gpl":
                    File.WriteAllText(output, Palettes.ToGpl(entries), new System.Text.UTF8Encoding(false));
                    break;
                case "act":
                    File.WriteAllBytes(output, Palettes.ToAct(entries));
                    break;
                case "txt":
                    File.WriteAllText(output, Palettes.ToHexList(entries), new System.Text.UTF8Encoding(false));
                    break;
                case "json":
                    File.WriteAllText(output, Palettes.ToJson(entries), new System.Text.UTF8Encoding(false));
                    break;
                case "png":
                    File.WriteAllBytes(output, Palettes.ToSwatchPng(entries));
                    break;
            }
            progress?.Report(1);
            return [output];
        }, cancellationToken);
}
