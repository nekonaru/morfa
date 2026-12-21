// Picture subtitles (.sup, Blu-ray PGS) to text subtitles (SRT, ASS, WebVTT) through OCR with Tesseract: each caption's
// bitmaps are drawn on a page, made dark-on-white for the recognizer, and the recognized text becomes a cue with the
// caption's own times.

using Morfa.Converters.Infrastructure;
using Morfa.Converters.Ocr;
using Morfa.Domain.Conversion;
using SkiaSharp;

namespace Morfa.Converters.Subtitles;

public sealed class SupConverter : IConverter
{
    public string Id => "sup";
    public string DisplayName => "Picture subtitles (SUP)";
    public int MaxParallelism => 1;

    public IReadOnlyList<ConversionEdge> Edges { get; } =
        [.. new[] { "srt", "ass", "vtt" }.Select(to => new ConversionEdge("sup", to))];

    public EngineStatus GetStatus() => TesseractConverter.Locate() is null
        ? EngineStatus.Unavailable("engine.reason.not_installed")
        : EngineStatus.Available("SUP → text subtitles with OCR", EngineVersions.Component("tesseract"));

    public async Task<IReadOnlyList<string>> ConvertAsync(ConversionStep step, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var tesseract = TesseractConverter.Locate()
            ?? throw new ConversionRefusedException("error.ocr_needs_tesseract");
        var captions = PgsReader.Read(step.InputPath, cancellationToken);
        var language = OcrLanguages.Find(step.Preset.Pdf.OcrLanguage) ?? OcrLanguages.Find(OcrLanguages.Default)!;
        string data;
        try
        {
            data = await OcrLanguages.EnsureAsync(language.Code, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new ConversionRefusedException("error.ocr_language_download", $"{language.NativeName}: {ex.Message}");
        }
        var scratch = Path.Combine(step.WorkDirectory, "sup-" + Guid.NewGuid().ToString("N")[..8]);
        var tessdata = Path.Combine(scratch, "tessdata");
        Directory.CreateDirectory(tessdata);
        File.Copy(data, Path.Combine(tessdata, Path.GetFileName(data)));

        var document = new SubtitleDocument();
        for (var i = 0; i < captions.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var caption = captions[i];
            var picture = Path.Combine(scratch, $"caption-{i}.png");
            WritePicture(caption, picture);
            var text = (await TesseractConverter.RecognizeTextAsync(tesseract, scratch, language.Code, picture, cancellationToken))
                .Replace("\r\n", " ").Replace('\n', ' ').Trim();
            if (text.Length > 0)
                document.Add(caption.Start, caption.End, text);
            progress?.Report((i + 1.0) / captions.Count * 0.9);
        }
        if (document.Cues.Count == 0)
            throw new InvalidDataException("No text was recognized in the picture subtitles.");
        document.Finish();
        var bytes = SubtitleWriter.Write(document, step.To);
        var output = step.Output.Allocate(step.To);
        if (output is null)
            return [];
        File.WriteAllBytes(output, bytes);
        progress?.Report(1);
        return [output];
    }

    /// <summary>
    /// The caption drawn on black, then inverted to dark text on white: the recognizer reads that far better than
    /// white-on-transparent.
    /// </summary>
    private static void WritePicture(PgsCaption caption, string path)
    {
        var width = Math.Max(1, caption.Objects.Max(o => o.X + o.Width));
        var height = Math.Max(1, caption.Objects.Max(o => o.Y + o.Height));
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        bitmap.Erase(SKColors.Black);
        foreach (var obj in caption.Objects)
        {
            for (var y = 0; y < obj.Height; y++)
            {
                for (var x = 0; x < obj.Width; x++)
                {
                    var px = obj.X + x;
                    var py = obj.Y + y;
                    if (px < 0 || py < 0 || px >= width || py >= height)
                        continue;
                    var at = (y * obj.Width + x) * 4;
                    var alpha = obj.Rgba[at + 3];
                    if (alpha == 0)
                        continue;
                    bitmap.SetPixel(px, py, new SKColor(obj.Rgba[at], obj.Rgba[at + 1], obj.Rgba[at + 2], alpha));
                }
            }
        }
        // Invert to black text on white, fully opaque.
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var colour = bitmap.GetPixel(x, y);
                bitmap.SetPixel(x, y, new SKColor((byte)(255 - colour.Red), (byte)(255 - colour.Green), (byte)(255 - colour.Blue)));
            }
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(path);
        encoded.SaveTo(stream);
    }
}
