// Font conversion between TTF, OTF, WOFF, WOFF2 and EOT, entirely in managed code (zlib and Brotli come with .NET).
// CFF (PostScript) outlines are converted to TrueType when the target needs them (TTF, EOT). See docs/ENGINES.md.

using Morfa.Converters.Infrastructure;
using Morfa.Domain.Conversion;

namespace Morfa.Converters.Fonts;

/// <summary>Converts web and desktop font formats into each other.</summary>
public sealed class FontConverter : IConverter
{
    public string Id => "font";
    public string DisplayName => "Fonts (built-in)";
    public int MaxParallelism => 0;

    /// <summary>Every format to every other one, directly, and a Windows bitmap font (.fon) to each of them.</summary>
    public IReadOnlyList<ConversionEdge> Edges { get; } =
    [
        .. from source in FontFile.Formats from target in FontFile.Formats where source != target select new ConversionEdge(source, target),
        .. FontFile.Formats.Select(target => new ConversionEdge("fon", target)),
    ];

    public EngineStatus GetStatus() => EngineStatus.Available("TTF, OTF, WOFF, WOFF2, EOT and Windows bitmap fonts (FON)", EngineVersions.BuiltIn);

    public Task<IReadOnlyList<string>> ConvertAsync(ConversionStep step, IProgress<double>? progress, CancellationToken cancellationToken) =>
        step.From == "fon"
            ? Task.Run<IReadOnlyList<string>>(() => ConvertBitmapFonts(step, progress, cancellationToken), cancellationToken)
            : Task.Run<IReadOnlyList<string>>(() =>
            {
                var font = FontFile.Load(File.ReadAllBytes(step.InputPath), cancellationToken);
                progress?.Report(0.2);
                var outlines = progress is null ? null : new SubProgress(progress, 0.2, 0.6);
                var data = FontFile.Save(font, step.To, cancellationToken, outlines);
                progress?.Report(0.9);

                var output = step.Output.Allocate(step.To);
                if (output is null)
                    return [];
                File.WriteAllBytes(output, data);
                progress?.Report(1);
                return [output];
            }, cancellationToken);

    /// <summary>
    /// A .fon holds several bitmap fonts (one per size and weight): each becomes an outline font of its own, named
    /// after its size, so one FON gives several outputs.
    /// </summary>
    private static IReadOnlyList<string> ConvertBitmapFonts(ConversionStep step, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var fonts = FonFile.Read(step.InputPath);
        var outputs = new List<string>();
        for (var i = 0; i < fonts.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bitmap = fonts[i];
            var family = bitmap.Face.Length > 0 ? bitmap.Face : Path.GetFileNameWithoutExtension(step.InputPath);
            var style = bitmap.Weight >= 700 ? "Bold" : "Regular";
            var font = BitmapFontToTrueType.Build(bitmap, family, style);
            var data = FontFile.Save(font, step.To, cancellationToken);
            var suffix = fonts.Count > 1 ? $"_{bitmap.Points}pt{(style == "Bold" ? "_bold" : "")}" : null;
            if (step.Output.Allocate(step.To, suffix) is { } output)
            {
                File.WriteAllBytes(output, data);
                outputs.Add(output);
            }
            progress?.Report((i + 1.0) / fonts.Count);
        }
        return outputs;
    }

    /// <summary>Maps 0-1 progress of one phase onto a slice of the step's progress, synchronously.</summary>
    private sealed class SubProgress(IProgress<double> parent, double start, double length) : IProgress<double>
    {
        public void Report(double value) => parent.Report(start + length * value);
    }
}
