// Puts several PDF pages on one sheet (N-up): the pages of a PDF drawn scaled into a grid, for handouts and
// printing several pages on one sheet.

using Morfa.Domain.Presets;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace Morfa.Converters.Pdf;

internal static class PdfNUp
{
    private const double PointsPerInch = 72;
    private const double MillimetresPerInch = 25.4;

    /// <summary>
    /// Writes the selected pages of <paramref name="input"/> onto sheets of <see cref="PdfOptions.PagesPerSheet"/>
    /// pages each, row by row. The sheet takes <see cref="PdfOptions.PageSize"/> (A4 when it has no paper size), with
    /// the margins and gap in millimetres from the options.
    /// </summary>
    public static void Write(string input, string output, IReadOnlyList<int> pages, PdfOptions options, CancellationToken ct)
    {
        var perSheet = Math.Max(2, options.PagesPerSheet);
        var columns = perSheet <= 2 ? perSheet : perSheet is 6 or 9 ? 3 : 2;
        var rows = (int)Math.Ceiling(perSheet / (double)columns);
        var margin = options.MarginMm / MillimetresPerInch * PointsPerInch;
        var gap = Math.Max(0, options.SheetGapMm) / MillimetresPerInch * PointsPerInch;

        using var source = PdfReader.Open(input, PdfDocumentOpenMode.Import);
        using var target = new PdfDocument();
        var index = 0;
        while (index < pages.Count)
        {
            ct.ThrowIfCancellationRequested();
            var (width, height) = Paper(options.PageSize);
            var sheet = target.AddPage();
            sheet.Width = XUnit.FromPoint(width);
            sheet.Height = XUnit.FromPoint(height);
            using var graphics = XGraphics.FromPdfPage(sheet);
            var cellWidth = (width - 2 * margin - (columns - 1) * gap) / columns;
            var cellHeight = (height - 2 * margin - (rows - 1) * gap) / rows;
            for (var cell = 0; cell < perSheet && index < pages.Count; cell++, index++)
            {
                var page = source.Pages[pages[index]];
                var column = cell % columns;
                var row = cell / columns;
                var left = margin + column * (cellWidth + gap);
                var top = margin + row * (cellHeight + gap);
                // Keep each page's shape inside its cell, centred.
                var scale = Math.Min(cellWidth / page.Width.Point, cellHeight / page.Height.Point);
                var drawWidth = page.Width.Point * scale;
                var drawHeight = page.Height.Point * scale;
                var x = left + (cellWidth - drawWidth) / 2;
                var y = top + (cellHeight - drawHeight) / 2;
                using var form = XPdfForm.FromFile(input);
                form.PageNumber = pages[index] + 1;
                if (options.SheetBorders)
                    graphics.DrawRectangle(XPens.Gray, x, y, drawWidth, drawHeight);
                graphics.DrawImage(form, x, y, drawWidth, drawHeight);
            }
        }
        target.Save(output);
    }

    /// <summary>Paper size in points for the sheet; A4 when the option names no paper (an image-fitted page).</summary>
    private static (double Width, double Height) Paper(PdfPageSize size) => size switch
    {
        PdfPageSize.Letter => (612, 792),
        _ => (595, 842),
    };
}
