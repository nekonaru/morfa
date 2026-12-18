// State of the "Sign PDF" window: the page preview, the signature being made (typed, drawn or a picture) and
// where it goes on the page. The signature is stamped on a copy by PdfSigner.

using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Morfa.Converters.Pdf;
using Morfa.Desktop.Services;
using Morfa.Domain.Localization;
using Morfa.Domain.Presets;
using SkiaSharp;

namespace Morfa.Desktop.ViewModels;

public sealed partial class PdfSignViewModel : ObservableObject, IDisposable
{
    private readonly ILocalizer _loc;
    private readonly Preset _preset;
    private readonly List<(string Path, int Pages)> _documents = [];
    private int _document;
    private int _page;

    public PdfSignViewModel(IReadOnlyList<string> files, Preset preset, ILocalizer loc)
    {
        _loc = loc;
        _preset = preset;
        foreach (var file in files.Where(f => Path.GetExtension(f).Equals(".pdf", StringComparison.OrdinalIgnoreCase)))
        {
            try { _documents.Add((file, PdfPageTools.PageCount(file))); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { }
        }
    }

    public string Title => _documents.Count == 1 ? Path.GetFileName(_documents[0].Path) : _loc["sign.title"];

    public bool HasDocuments => _documents.Count > 0;

    [ObservableProperty] private Bitmap? _preview;

    /// <summary>0 typed, 1 drawn, 2 picture.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTyped), nameof(IsDrawn), nameof(IsPicture))]
    private int _mode;

    public bool IsTyped
    {
        get => Mode == 0;
        set { if (value) Mode = 0; }
    }

    public bool IsDrawn
    {
        get => Mode == 1;
        set { if (value) Mode = 1; }
    }

    public bool IsPicture
    {
        get => Mode == 2;
        set { if (value) Mode = 2; }
    }

    [ObservableProperty] private string _typed = "";
    [ObservableProperty] private bool _bold;

    /// <summary>Width of the signature as a fraction of the page.</summary>
    [ObservableProperty] private double _widthFraction = 0.25;

    /// <summary>The signature's top-left corner, as fractions of the page.</summary>
    [ObservableProperty] private double _positionX = 0.1;
    [ObservableProperty] private double _positionY = 0.8;

    [ObservableProperty] private string? _picturePath;

    /// <summary>Strokes drawn with the pointer, each a list of points in 0..1 of the drawing box.</summary>
    public List<List<SKPoint>> Strokes { get; } = [];

    /// <summary>The stroke being drawn now.</summary>
    public List<SKPoint> CurrentStroke { get; } = [];

    [ObservableProperty] private string _status = "";

    [ObservableProperty] private bool _applied;

    public string PageText => _documents.Count == 0 ? "" : _loc.Format("sign.page", _page + 1, _documents[_document].Pages);

    public bool CanPrevious => _page > 0 || _document > 0;
    public bool CanNext => _document < _documents.Count - 1 || _page < _documents[_document].Pages - 1;

    public async Task LoadAsync()
    {
        Strokes.Clear();
        OnPropertyChanged(nameof(PageText));
        OnPropertyChanged(nameof(CanPrevious));
        OnPropertyChanged(nameof(CanNext));
        if (!HasDocuments)
        {
            Status = _loc["sign.no_pdf"];
            return;
        }
        var (path, _) = _documents[_document];
        try
        {
            var preview = await Task.Run(() => PdfPageTools.Preview(path, _page));
            using var stream = new MemoryStream(preview.Png);
            Preview = new Bitmap(stream);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Status = ex.Message;
        }
    }

    [RelayCommand]
    private async Task PreviousAsync()
    {
        if (_page > 0)
            _page--;
        else if (_document > 0)
        {
            _document--;
            _page = _documents[_document].Pages - 1;
        }
        await LoadAsync();
    }

    [RelayCommand]
    private async Task NextAsync()
    {
        if (_page < _documents[_document].Pages - 1)
            _page++;
        else if (_document < _documents.Count - 1)
        {
            _document++;
            _page = 0;
        }
        await LoadAsync();
    }

    [RelayCommand]
    private void ClearStrokes()
    {
        Strokes.Clear();
        CurrentStroke.Clear();
    }

    /// <summary>Writes the signed copy next to the source (or where the preset says) and reports it.</summary>
    [RelayCommand]
    public async Task ApplyAsync()
    {
        if (!HasDocuments || (Mode == 0 && string.IsNullOrWhiteSpace(Typed)))
            return;
        var (path, pages) = _documents[_document];
        using var source = PdfSharp.Pdf.IO.PdfReader.Open(path, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import);
        var page = source.Pages[_page];
        var width = page.Width.Point;
        var height = page.Height.Point;
        var stampWidth = Math.Max(12, width * Math.Clamp(WidthFraction, 0.05, 0.9));
        var x = Math.Clamp(PositionX, 0, 1) * (width - stampWidth);
        var y = Math.Clamp(PositionY, 0, 1) * Math.Max(0, height - stampWidth / 3);

        byte[]? picture = null;
        if (Mode == 2 && PicturePath is { Length: > 0 } picturePath && File.Exists(picturePath))
            picture = await File.ReadAllBytesAsync(picturePath);
        var stamp = new SignatureStamp
        {
            Kind = Mode switch { 1 => SignatureKind.Drawn, 2 => SignatureKind.Picture, _ => SignatureKind.Typed },
            Text = Typed,
            Bold = Bold,
            Strokes = [.. Strokes.Select(stroke => (IReadOnlyList<SKPoint>)stroke)],
            Picture = picture,
        };
        var tokens = new OutputPathResolver.Tokens(path, _loc.DisplayName(_preset), 0, DateTime.Now);
        var output = OutputPathResolver.Resolve(_preset.Output, tokens, "pdf", File.Exists)
            ?? path;
        try
        {
            await Task.Run(() => PdfSigner.Sign(path, output, _page, x, y, stampWidth, stamp, CancellationToken.None));
            Status = _loc.Format("sign.saved", Path.GetFileName(output));
            Applied = true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            Status = ex.Message;
        }
    }

    public void Dispose() => Preview?.Dispose();
}
