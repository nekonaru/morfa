// Sign PDF: draws a typed, hand-drawn or pictured signature on a copy of a PDF page, as vector outlines or an image.

using Morfa.Converters.Vector;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using SkiaSharp;

namespace Morfa.Converters.Pdf;

/// <summary>What the signature is made of.</summary>
public enum SignatureKind
{
    /// <summary>Text with a handwriting-like font outline.</summary>
    Typed,

    /// <summary>Strokes drawn with the pointer, one list of points per stroke, in 0..1 of the signature box.</summary>
    Drawn,

    /// <summary>A picture file (a photographed signature).</summary>
    Picture,
}

/// <summary>A signature to place: its content and its colour.</summary>
public sealed record SignatureStamp
{
    public SignatureKind Kind { get; init; }
    public string Text { get; init; } = "";
    public IReadOnlyList<IReadOnlyList<SKPoint>> Strokes { get; init; } = [];
    public byte[]? Picture { get; init; }
    public SKColor Color { get; init; } = SKColors.Black;
    public bool Bold { get; init; }
}

internal static class PdfSigner
{
    /// <summary>
    /// Writes <paramref name="input"/> to <paramref name="output"/> with the signature on page
    /// <paramref name="pageIndex"/>, at (<paramref name="x"/>, <paramref name="y"/>) from the page's top-left corner,
    /// <paramref name="width"/> wide (all in points), keeping the page's aspect for the height.
    /// </summary>
    public static void Sign(string input, string output, int pageIndex, double x, double y, double width,
        SignatureStamp stamp, CancellationToken ct)
    {
        using var source = PdfReader.Open(input, PdfDocumentOpenMode.Import);
        if (pageIndex < 0 || pageIndex >= source.PageCount)
            throw new ArgumentOutOfRangeException(nameof(pageIndex));
        using var target = new PdfDocument();
        for (var i = 0; i < source.PageCount; i++)
        {
            ct.ThrowIfCancellationRequested();
            target.AddPage(source.Pages[i]);
        }
        var page = target.Pages[pageIndex];
        var pageWidth = page.Width.Point;
        var pageHeight = page.Height.Point;
        width = Math.Clamp(width, 12, Math.Min(pageWidth, pageHeight * 2));
        x = Math.Clamp(x, 0, pageWidth - width);

        using var graphics = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
        var colour = XColor.FromArgb(stamp.Color.Alpha, stamp.Color.Red, stamp.Color.Green, stamp.Color.Blue);
        switch (stamp.Kind)
        {
            case SignatureKind.Picture when stamp.Picture is { Length: > 0 }:
                using (var stream = new MemoryStream(stamp.Picture))
                using (var image = XImage.FromStream(stream))
                {
                    var height = width * image.PixelHeight / image.PixelWidth;
                    graphics.DrawImage(image, x, y, width, height);
                }
                break;

            case SignatureKind.Typed:
                using (var glyphs = new GlyphOutlines())
                {
                    using var path = PdfFinishing.Outline(glyphs, stamp.Text, (float)(width / Math.Max(1, stamp.Text.Length) * 1.6), stamp.Bold);
                    var xpath = PdfFinishing.ToXPath(path);
                    graphics.DrawPath(new XSolidBrush(colour), xpath);
                }
                break;

            case SignatureKind.Drawn:
                var boxHeight = width / 3.0;
                var pen = new XPen(colour, Math.Max(0.6, boxHeight * 0.035));
                var drawn = new XGraphicsPath();
                foreach (var stroke in stamp.Strokes)
                {
                    if (stroke.Count < 2)
                        continue;
                    drawn.StartFigure();
                    for (var i = 1; i < stroke.Count; i++)
                        drawn.AddLine(x + stroke[i - 1].X * width, y + stroke[i - 1].Y * boxHeight,
                            x + stroke[i].X * width, y + stroke[i].Y * boxHeight);
                }
                graphics.DrawPath(pen, drawn);
                break;
        }
        target.Save(output);
    }
}
