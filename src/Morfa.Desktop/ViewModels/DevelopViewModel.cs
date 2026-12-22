// The "Develop" window: a picture (a camera RAW, or any image) with sliders for exposure, white balance, tone and
// sharpening, a live preview rendered by the same code that saves, and a Save that writes the developed copy next to
// the original.

using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ImageMagick;
using Morfa.Converters.Magick;
using Morfa.Desktop.Services;
using Morfa.Domain.Localization;
using Morfa.Domain.Presets;

namespace Morfa.Desktop.ViewModels;

public sealed partial class DevelopViewModel : ObservableObject, IDisposable
{
    /// <summary>Longest side of the preview picture: quick to render, sharp enough to judge.</summary>
    internal const int PreviewSide = 900;

    private readonly string _source;
    private readonly Preset _preset;
    private readonly ILocalizer _loc;
    private CancellationTokenSource? _render;

    public DevelopViewModel(IReadOnlyList<string> files, Preset preset, ILocalizer loc)
    {
        _source = files.FirstOrDefault() ?? "";
        _preset = preset;
        _loc = loc;
        Title = Path.GetFileName(_source);
    }

    public string Title { get; }

    public bool HasSource => _source.Length > 0 && File.Exists(_source);

    [ObservableProperty] private Bitmap? _preview;

    [ObservableProperty] private string _status = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Settings))]
    private double _exposure;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Settings))]
    private double _temperature;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Settings))]
    private double _tint;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Settings))]
    private double _contrast;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Settings))]
    private double _saturation;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Settings))]
    private double _shadows;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Settings))]
    private double _highlights;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Settings))]
    private double _sharpness;

    internal DevelopSettings Settings => new()
    {
        Exposure = Math.Round(Exposure, 2),
        Temperature = Math.Round(Temperature),
        Tint = Math.Round(Tint),
        Contrast = Math.Round(Contrast),
        Saturation = Math.Round(Saturation),
        Shadows = Math.Round(Shadows),
        Highlights = Math.Round(Highlights),
        Sharpness = Math.Round(Sharpness),
    };

    partial void OnExposureChanged(double value) => Render();
    partial void OnTemperatureChanged(double value) => Render();
    partial void OnTintChanged(double value) => Render();
    partial void OnContrastChanged(double value) => Render();
    partial void OnSaturationChanged(double value) => Render();
    partial void OnShadowsChanged(double value) => Render();
    partial void OnHighlightsChanged(double value) => Render();
    partial void OnSharpnessChanged(double value) => Render();

    [RelayCommand]
    private void Reset()
    {
        Exposure = Temperature = Tint = Contrast = Saturation = Shadows = Highlights = Sharpness = 0;
    }

    /// <summary>Loads the picture and draws the first preview.</summary>
    public async Task LoadAsync()
    {
        if (!HasSource)
        {
            Status = _loc["develop.no_source"];
            return;
        }
        await RenderPreviewAsync(CancellationToken.None);
    }

    /// <summary>Re-renders the preview shortly after a slider stops moving; a newer change cancels the older render.</summary>
    private void Render()
    {
        _render?.Cancel();
        _render?.Dispose();
        _render = new CancellationTokenSource();
        var token = _render.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(120, token);
                await RenderPreviewAsync(token);
            }
            catch (OperationCanceledException)
            {
            }
        }, token);
    }

    private async Task RenderPreviewAsync(CancellationToken token)
    {
        var settings = Settings;
        try
        {
            var png = await Task.Run(() =>
            {
                using var image = new MagickImage(_source);
                image.Resize(new MagickGeometry(PreviewSide, PreviewSide) { IgnoreAspectRatio = false, Greater = true });
                RawDevelop.Apply(image, settings);
                return image.ToByteArray(MagickFormat.Png);
            }, token);
            token.ThrowIfCancellationRequested();
            using var stream = new MemoryStream(png);
            Preview = new Bitmap(stream);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is MagickException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Status = ex.Message;
        }
    }

    /// <summary>Writes the developed picture at full size, where the preset says, and reports it.</summary>
    [RelayCommand]
    public async Task SaveAsync()
    {
        if (!HasSource)
            return;
        var settings = Settings;
        var target = _preset.TargetFormat.Length > 0 ? _preset.TargetFormat : "png";
        var tokens = new OutputPathResolver.Tokens(_source, _loc.DisplayName(_preset), 0, DateTime.Now);
        var output = OutputPathResolver.Resolve(_preset.Output, tokens, target, File.Exists);
        if (output is null)
            return;
        Status = _loc["develop.saving"];
        try
        {
            await Task.Run(() =>
            {
                using var image = new MagickImage(_source);
                RawDevelop.Apply(image, settings);
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                image.Write(output);
            });
            Status = _loc.Format("develop.saved", Path.GetFileName(output));
        }
        catch (Exception ex) when (ex is MagickException or IOException or UnauthorizedAccessException)
        {
            Status = ex.Message;
        }
    }

    public void Dispose()
    {
        _render?.Cancel();
        _render?.Dispose();
        Preview?.Dispose();
    }
}
