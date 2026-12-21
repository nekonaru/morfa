// The "Clean" window: a scanned or photographed page with the e-mail addresses, phone numbers and card numbers found
// on it (OCR with Tesseract, then PrivacyFinder), shown boxed, and a Cover and save that blacks them out.

using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ImageMagick;
using Morfa.Converters.Ocr;
using Morfa.Converters.Sensitive;
using Morfa.Desktop.Services;
using Morfa.Domain.Localization;
using Morfa.Domain.Presets;
using SkiaSharp;

namespace Morfa.Desktop.ViewModels;

public sealed partial class CleanViewModel : ObservableObject, IDisposable
{
    private readonly string _source;
    private readonly Preset _preset;
    private readonly ILocalizer _loc;
    private IReadOnlyList<SensitiveBox> _boxes = [];

    public CleanViewModel(IReadOnlyList<string> files, Preset preset, ILocalizer loc)
    {
        _source = files.FirstOrDefault() ?? "";
        _preset = preset;
        _loc = loc;
        Title = Path.GetFileName(_source);
    }

    public string Title { get; }

    [ObservableProperty] private Bitmap? _preview;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private int _found;

    /// <summary>Reads the picture, recognizes its words and boxes what must be covered.</summary>
    public async Task LoadAsync()
    {
        if (_source.Length == 0 || !File.Exists(_source))
        {
            Status = _loc["clean.no_source"];
            return;
        }
        var tesseract = TesseractConverter.Locate();
        if (tesseract is null)
        {
            Status = _loc["clean.needs_tesseract"];
            await DrawAsync([]);
            return;
        }
        Status = _loc["clean.reading"];
        try
        {
            var language = OcrLanguages.Find(OcrLanguages.Default)!;
            var data = await OcrLanguages.EnsureAsync(language.Code, CancellationToken.None);
            var scratch = Path.Combine(Path.GetTempPath(), "Morfa", "clean-" + Guid.NewGuid().ToString("N")[..8]);
            var tessdata = Path.Combine(scratch, "tessdata");
            Directory.CreateDirectory(tessdata);
            File.Copy(data, Path.Combine(tessdata, Path.GetFileName(data)), overwrite: true);
            // Tesseract opens plain names best: a copy with a simple name next to the language data.
            var picture = Path.Combine(scratch, "page.png");
            using (var image = new MagickImage(_source))
                image.Write(picture, MagickFormat.Png);
            var tsv = await TesseractConverter.RecognizeTsvAsync(tesseract, scratch, language.Code, picture, CancellationToken.None);
            _boxes = PrivacyFinder.Find(OcrTsv.Words(tsv));
            Found = _boxes.Count;
            Status = _boxes.Count == 0 ? _loc["clean.nothing"] : _loc.Format("clean.found", _boxes.Count);
            await DrawAsync(_boxes);
            try { Directory.Delete(scratch, recursive: true); } catch (IOException) { }
        }
        catch (Exception ex) when (ex is MagickException or IOException or InvalidDataException or HttpRequestException or UnauthorizedAccessException)
        {
            Status = ex.Message;
        }
    }

    /// <summary>The picture with the boxes outlined (and nothing when there is nothing to cover).</summary>
    private async Task DrawAsync(IReadOnlyList<SensitiveBox> boxes)
    {
        var preview = await Task.Run(() => Draw(boxes, cover: false));
        using var stream = new MemoryStream(preview);
        Preview = new Bitmap(stream);
    }

    /// <summary>The picture as PNG, boxes outlined or filled black.</summary>
    private byte[] Draw(IReadOnlyList<SensitiveBox> boxes, bool cover)
    {
        using var magick = new MagickImage(_source);
        using var png = new MemoryStream();
        magick.Write(png, MagickFormat.Png);
        png.Position = 0;
        using var bitmap = SKBitmap.Decode(png) ?? throw new InvalidDataException("The picture can't be read.");
        using (var canvas = new SKCanvas(bitmap))
        {
            using var black = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Fill };
            using var outline = new SKPaint { Color = new SKColor(0xE5, 0x39, 0x35), Style = SKPaintStyle.Stroke, StrokeWidth = 2 };
            foreach (var box in boxes)
            {
                var rect = new SKRect((float)box.X, (float)box.Y, (float)(box.X + box.Width), (float)(box.Y + box.Height));
                if (cover)
                    canvas.DrawRect(rect, black);
                else
                    canvas.DrawRect(rect, outline);
            }
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    /// <summary>Writes the picture with everything found covered black, where the preset says.</summary>
    [RelayCommand]
    public Task CoverAsync() => CoverAsync(_boxes);

    internal async Task CoverAsync(IReadOnlyList<SensitiveBox> boxes)
    {
        if (boxes.Count == 0)
            return;
        var target = _preset.TargetFormat.Length > 0 ? _preset.TargetFormat : "png";
        var tokens = new OutputPathResolver.Tokens(_source, _loc.DisplayName(_preset), 0, DateTime.Now);
        var output = OutputPathResolver.Resolve(_preset.Output, tokens, target, File.Exists);
        if (output is null)
            return;
        Status = _loc["clean.covering"];
        try
        {
            await Task.Run(() =>
            {
                using var magick = new MagickImage(_source);
                var draw = new ImageMagick.Drawing.Drawables();
                foreach (var box in boxes)
                    draw.FillColor(MagickColors.Black).Rectangle(box.X, box.Y, box.X + box.Width, box.Y + box.Height);
                magick.Draw(draw);
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                magick.Write(output);
            });
            Status = _loc.Format("clean.saved", Path.GetFileName(output));
        }
        catch (Exception ex) when (ex is MagickException or IOException or UnauthorizedAccessException)
        {
            Status = ex.Message;
        }
    }

    public void Dispose() => Preview?.Dispose();
}
