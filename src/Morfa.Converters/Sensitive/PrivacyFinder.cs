// Finds what should not stay readable on a scanned or photographed page: e-mail addresses, phone numbers and card
// numbers, among the words an OCR engine read with their boxes. Pure logic (no OCR here): the words come from
// Tesseract's TSV, and the boxes it returns are what the Clean tool covers.
// A card number counts only when its digits pass the Luhn check; a phone number needs 7 to 15 digits; text is joined
// per line with one space, so a number split over words ("4111 1111") is still one number.

using System.Text;
using System.Text.RegularExpressions;

namespace Morfa.Converters.Sensitive;

/// <summary>One word as the OCR read it: its text and its box in pixels, top-left origin.</summary>
internal sealed record OcrWord(string Text, double X, double Y, double Width, double Height);

/// <summary>One thing to cover: what it was taken for and the box around every word of it.</summary>
internal sealed record SensitiveBox(string Kind, double X, double Y, double Width, double Height);

internal static partial class PrivacyFinder
{
    /// <summary>Most words taken from one page; a dense page has a few thousand.</summary>
    public const int MaxWords = 200_000;

    /// <summary>Words closer than this (pixels) are on the same line.</summary>
    private const double LineTolerance = 6;

    public static List<SensitiveBox> Find(IReadOnlyList<OcrWord> words)
    {
        var boxes = new List<SensitiveBox>();
        foreach (var line in Lines(words))
        {
            var text = new StringBuilder();
            var owner = new List<int>();
            for (var i = 0; i < line.Count; i++)
            {
                if (i > 0)
                {
                    text.Append(' ');
                    owner.Add(i - 1);
                }
                foreach (var c in line[i].Text)
                {
                    text.Append(c);
                    owner.Add(i);
                }
            }
            var joined = text.ToString();
            var taken = new List<(int Start, int End, string Kind)>();

            foreach (Match match in Card().Matches(joined))
            {
                if (Luhn(match.Value))
                    taken.Add((match.Index, match.Index + match.Length, "card"));
            }
            foreach (Match match in Email().Matches(joined))
            {
                if (!taken.Any(t => Overlaps(t.Start, t.End, match.Index, match.Index + match.Length)))
                    taken.Add((match.Index, match.Index + match.Length, "email"));
            }
            foreach (Match match in Phone().Matches(joined))
            {
                var digits = match.Value.Count(char.IsAsciiDigit);
                if (digits is < 7 or > 15)
                    continue;
                if (taken.Any(t => Overlaps(t.Start, t.End, match.Index, match.Index + match.Length)))
                    continue;
                taken.Add((match.Index, match.Index + match.Length, "phone"));
            }

            foreach (var (start, end, kind) in taken)
            {
                var covered = Enumerable.Range(start, end - start).Where(i => i < owner.Count).Select(i => owner[i]).Distinct().ToList();
                if (covered.Count == 0)
                    continue;
                var left = covered.Min(i => line[i].X);
                var top = covered.Min(i => line[i].Y);
                var right = covered.Max(i => line[i].X + line[i].Width);
                var bottom = covered.Max(i => line[i].Y + line[i].Height);
                boxes.Add(new SensitiveBox(kind, left, top, Math.Max(1, right - left), Math.Max(1, bottom - top)));
            }
        }
        return boxes;
    }

    private static bool Overlaps(int aStart, int aEnd, int bStart, int bEnd) => aStart < bEnd && bStart < aEnd;

    /// <summary>Words grouped in lines (by their vertical middle), each line left to right.</summary>
    private static List<List<OcrWord>> Lines(IReadOnlyList<OcrWord> words)
    {
        var lines = new List<List<OcrWord>>();
        foreach (var word in words.Take(MaxWords).Where(w => w.Text.Trim().Length > 0).OrderBy(w => w.Y + w.Height / 2))
        {
            var middle = word.Y + word.Height / 2;
            var line = lines.LastOrDefault();
            if (line is null || Math.Abs(line.Average(w => w.Y + w.Height / 2) - middle) > Math.Max(LineTolerance, word.Height / 2))
            {
                line = [];
                lines.Add(line);
            }
            line.Add(word);
        }
        foreach (var line in lines)
            line.Sort((a, b) => a.X.CompareTo(b.X));
        return lines;
    }

    /// <summary>The Luhn checksum of a card number's digits (spaces and dashes ignored).</summary>
    public static bool Luhn(string text)
    {
        var digits = text.Where(char.IsAsciiDigit).Select(c => c - '0').ToArray();
        if (digits.Length is < 12 or > 19)
            return false;
        var sum = 0;
        var even = false;
        for (var i = digits.Length - 1; i >= 0; i--)
        {
            var digit = digits[i];
            if (even)
            {
                digit *= 2;
                if (digit > 9)
                    digit -= 9;
            }
            sum += digit;
            even = !even;
        }
        return sum % 10 == 0;
    }

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex Email();

    [GeneratedRegex(@"(?:\+?\d[\d ()\-]{5,}\d)", RegexOptions.CultureInvariant)]
    private static partial Regex Phone();

    [GeneratedRegex(@"\b(?:\d[ \-]?){12,18}\d\b", RegexOptions.CultureInvariant)]
    private static partial Regex Card();
}
