// Tesseract's TSV output ("tesseract image stdout tsv") as words with their boxes: the rows of level 5 (words).

using System.Globalization;

namespace Morfa.Converters.Sensitive;

internal static class OcrTsv
{
    /// <summary>Most rows read from one TSV; a dense page has a few thousand.</summary>
    public const int MaxRows = 500_000;

    /// <summary>
    /// The words of a TSV: columns level, page, block, paragraph, line, word, left, top, width, height, confidence,
    /// text. Rows of other levels, empty texts and rows with low confidence (-1 is "no text") are left out.
    /// </summary>
    public static List<OcrWord> Words(string tsv)
    {
        var words = new List<OcrWord>();
        var rows = 0;
        foreach (var line in tsv.Replace("\r\n", "\n").Split('\n'))
        {
            if (++rows > MaxRows)
                throw new InvalidDataException("The OCR output has more rows than Morfa can hold.");
            var columns = line.Split('\t');
            if (columns.Length < 12 || !int.TryParse(columns[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var level) || level != 5)
                continue;
            var text = columns[11].Trim();
            if (text.Length == 0)
                continue;
            if (!double.TryParse(columns[6], NumberStyles.Float, CultureInfo.InvariantCulture, out var left)
                || !double.TryParse(columns[7], NumberStyles.Float, CultureInfo.InvariantCulture, out var top)
                || !double.TryParse(columns[8], NumberStyles.Float, CultureInfo.InvariantCulture, out var width)
                || !double.TryParse(columns[9], NumberStyles.Float, CultureInfo.InvariantCulture, out var height))
                continue;
            words.Add(new OcrWord(text, left, top, width, height));
        }
        return words;
    }
}
