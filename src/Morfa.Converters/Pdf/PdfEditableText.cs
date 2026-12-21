// Text lines of a PDF page with where they are, for the editable PPTX: PdfPig gives the words, this groups them by
// their baseline into lines with a box, font size and weight. Coordinates are PDF points, origin bottom left; the
// caller turns them into slide positions.

using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace Morfa.Converters.Pdf;

internal static class PdfEditableText
{
    /// <summary>Most lines taken from one page; a page of text has far fewer.</summary>
    public const int MaxLines = 20_000;

    public sealed record Line(string Text, double Left, double Top, double Width, double Height, double FontSize, bool Bold);

    /// <summary>The page's text lines, top to bottom (1-based page number).</summary>
    public static List<Line> Lines(string path, int pageNumber, CancellationToken cancellationToken)
    {
        using var document = PdfDocument.Open(path);
        var page = document.GetPage(pageNumber);
        var lines = new List<Line>();
        var words = page.GetWords().ToList();
        foreach (var group in words.GroupBy(word => Math.Round(word.BoundingBox.Bottom, 0)).OrderByDescending(group => group.Key))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (lines.Count >= MaxLines)
                break;
            var ordered = group.OrderBy(word => word.BoundingBox.Left).ToList();
            var text = string.Join(" ", ordered.Select(word => word.Text)).Trim();
            if (text.Length == 0)
                continue;
            var left = ordered.Min(word => word.BoundingBox.Left);
            var right = ordered.Max(word => word.BoundingBox.Right);
            var bottom = ordered.Min(word => word.BoundingBox.Bottom);
            var top = ordered.Max(word => word.BoundingBox.Top);
            var letters = ordered.SelectMany(word => word.Letters).ToList();
            var size = letters.Count > 0 ? letters.Max(letter => letter.PointSize) : top - bottom;
            var bold = letters.Any(letter => IsBold(letter.FontName));
            // PdfPig's origin is bottom left; slides count from the top.
            lines.Add(new Line(text, left, page.Height - top, Math.Max(1, right - left), Math.Max(1, top - bottom),
                Math.Max(1, size), bold));
        }
        return lines;
    }

    private static bool IsBold(string? fontName) =>
        fontName?.Contains("Bold", StringComparison.OrdinalIgnoreCase) == true
        || fontName?.Contains("Black", StringComparison.OrdinalIgnoreCase) == true
        || fontName?.Contains("Heavy", StringComparison.OrdinalIgnoreCase) == true;
}
