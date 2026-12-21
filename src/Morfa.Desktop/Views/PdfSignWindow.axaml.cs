using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Morfa.Desktop.Services;
using Morfa.Desktop.ViewModels;
using SkiaSharp;

namespace Morfa.Desktop.Views;

public partial class PdfSignWindow : Window
{
    private bool _drawing;

    public PdfSignWindow()
    {
        InitializeComponent();
        Motion.Track(this);
    }

    private async void OnOpened(object? sender, EventArgs e)
    {
        if (DataContext is PdfSignViewModel vm)
            await vm.LoadAsync();
    }

    protected override void OnClosed(EventArgs e)
    {
        if (DataContext is PdfSignViewModel vm)
            vm.Dispose();
        base.OnClosed(e);
    }

    /// <summary>A click on the page puts the signature's top-left corner there.</summary>
    private void OnPagePressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not PdfSignViewModel vm || sender is not Image image)
            return;
        var point = e.GetPosition(image);
        if (image.Bounds.Width <= 0 || image.Bounds.Height <= 0)
            return;
        vm.PositionX = Math.Clamp(point.X / image.Bounds.Width, 0, 1);
        vm.PositionY = Math.Clamp(point.Y / image.Bounds.Height, 0, 1);
    }

    private void OnDrawPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not PdfSignViewModel vm || sender is not Control box)
            return;
        _drawing = true;
        e.Pointer.Capture(box);
        vm.CurrentStroke.Clear();
        AddPoint(vm, box, e.GetPosition(box));
    }

    private void OnDrawMoved(object? sender, PointerEventArgs e)
    {
        if (!_drawing || DataContext is not PdfSignViewModel vm || sender is not Control box)
            return;
        AddPoint(vm, box, e.GetPosition(box));
    }

    private void OnDrawReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_drawing || DataContext is not PdfSignViewModel vm)
            return;
        _drawing = false;
        if (vm.CurrentStroke.Count > 1)
            vm.Strokes.Add([.. vm.CurrentStroke]);
        vm.CurrentStroke.Clear();
        e.Pointer.Capture(null);
    }

    /// <summary>Adds a point (0..1 of the box) and extends the line shown on the canvas.</summary>
    private void AddPoint(PdfSignViewModel vm, Control box, Point point)
    {
        if (box.Bounds.Width <= 0 || box.Bounds.Height <= 0)
            return;
        var x = (float)Math.Clamp(point.X / box.Bounds.Width, 0, 1);
        var y = (float)Math.Clamp(point.Y / box.Bounds.Height, 0, 1);
        var last = vm.CurrentStroke.Count > 0 ? vm.CurrentStroke[^1] : (SKPoint?)null;
        vm.CurrentStroke.Add(new SKPoint(x, y));
        if (last is { } previous)
        {
            Ink.Children.Add(new Line
            {
                StartPoint = new Point(previous.X * box.Bounds.Width, previous.Y * box.Bounds.Height),
                EndPoint = new Point(x * box.Bounds.Width, y * box.Bounds.Height),
                Stroke = Brushes.Black,
                StrokeThickness = 1.6,
            });
        }
    }

    private async void OnBrowsePicture(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not PdfSignViewModel vm)
            return;
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = this.FindResource("sign.picture")?.ToString(),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("PNG") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif"] }],
        });
        if (picked.Select(file => file.TryGetLocalPath()).OfType<string>().FirstOrDefault() is { } path)
            vm.PicturePath = path;
    }

    private async void OnApply(object? sender, RoutedEventArgs e)
    {
        if (DataContext is PdfSignViewModel vm)
            await vm.ApplyAsync();
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();
}
