// Parses user page selections such as "1-3, 5, 8-, odd, even, reverse" into zero-based page indices.

using System.Text.RegularExpressions;

namespace Morfa.Domain.Conversion;

/// <summary>Page range parsing, shared by every PDF tool.</summary>
public static partial class PageRange
{
    /// <summary>The words a range accepts besides page numbers, the same in every language.</summary>
    public const string OddWord = "odd";
    public const string EvenWord = "even";
    public const string ReverseWord = "reverse";

    /// <summary>
    /// Parses a 1-based page range expression. Empty or whitespace means every page.
    /// Supported forms: <c>"3"</c>, <c>"2-5"</c>, <c>"7-"</c> (to the end), <c>"-4"</c> (from the start), comma separated,
    /// the words <c>odd</c> and <c>even</c> (alone: those pages of the document; after a span, <c>"1-10 odd"</c>: of the
    /// span) and <c>reverse</c> (which orders, it does not select; see <see cref="Ordered"/>).
    /// Invalid parts are ignored; out-of-range pages are clamped away.
    /// </summary>
    /// <returns>Sorted, distinct zero-based page indices.</returns>
    public static IReadOnlyList<int> Parse(string? expression, int pageCount) => Select(expression, pageCount, out _);

    /// <summary>
    /// <see cref="Parse"/>, in the order the pages go into one document: last page first when the range says
    /// <c>reverse</c>. For outputs that are one document (a PDF, slides, a stacked image), not one file per page.
    /// </summary>
    public static IReadOnlyList<int> Ordered(string? expression, int pageCount)
    {
        var pages = Select(expression, pageCount, out var reverse);
        return reverse ? [.. pages.Reverse()] : pages;
    }

    /// <summary>Whether the range uses <c>odd</c>, <c>even</c> or <c>reverse</c>, which older Morfa reads as every page.</summary>
    public static bool UsesWords(string? expression) =>
        expression is not null && Letters().IsMatch(expression);

    /// <summary>
    /// The pages of each comma part, in the order typed, as <see cref="Parse"/> reads them: a reversed span counts up,
    /// pages past the end are clamped away, invalid parts are ignored and a page may be in two parts. A part with no
    /// page is left out; when no part has one, or the expression is empty, the result is one part of every page.
    /// Each part is reversed when the range says <c>reverse</c>.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<int>> Parts(string? expression, int pageCount)
    {
        if (pageCount <= 0)
            return [];
        if (string.IsNullOrWhiteSpace(expression))
            return [[.. Enumerable.Range(0, pageCount)]];
        var parts = new List<IReadOnlyList<int>>();
        var reverse = false;
        foreach (var text in Split(expression))
        {
            if (ReadPart(text, pageCount) is not { } part)
                continue;
            reverse |= part.Reverse;
            if (part.Pages.Count > 0)
                parts.Add(part.Pages);
        }
        if (parts.Count == 0)
            parts.Add([.. Enumerable.Range(0, pageCount)]);
        return reverse ? [.. parts.Select(pages => (IReadOnlyList<int>)[.. pages.Reverse()])] : parts;
    }

    private static IReadOnlyList<int> Select(string? expression, int pageCount, out bool reverse)
    {
        reverse = false;
        if (pageCount <= 0)
            return [];
        if (string.IsNullOrWhiteSpace(expression))
            return [.. Enumerable.Range(0, pageCount)];

        var pages = new SortedSet<int>();
        foreach (var text in Split(expression))
        {
            if (ReadPart(text, pageCount) is not { } part)
                continue;
            reverse |= part.Reverse;
            pages.UnionWith(part.Pages);
        }
        return pages.Count == 0 ? [.. Enumerable.Range(0, pageCount)] : [.. pages];
    }

    private static string[] Split(string expression) =>
        expression.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>One comma part: its zero-based pages and whether it asks for reverse order; null when it has an unknown word.</summary>
    private static (IReadOnlyList<int> Pages, bool Reverse)? ReadPart(string text, int pageCount)
    {
        bool odd = false, even = false, reverse = false;
        foreach (Match word in Letters().Matches(text))
        {
            switch (word.Value.ToLowerInvariant())
            {
                case OddWord: odd = true; break;
                case EvenWord: even = true; break;
                case ReverseWord: reverse = true; break;
                default: return null;
            }
        }
        var raw = Letters().Replace(text, " ").Trim();
        int start, end;
        if (raw.Length == 0)
        {
            // "odd" or "even" alone: those pages of the whole document; "reverse" alone selects nothing here.
            if (odd == even)
                return ([], reverse);
            (start, end) = (1, pageCount);
        }
        else
        {
            var dash = raw.IndexOf('-');
            if (dash < 0)
            {
                if (!int.TryParse(raw, out start))
                    return ([], reverse);
                end = start;
            }
            else
            {
                var left = raw[..dash].Trim();
                var right = raw[(dash + 1)..].Trim();
                start = left.Length == 0 ? 1 : int.TryParse(left, out var l) ? l : -1;
                end = right.Length == 0 ? pageCount : int.TryParse(right, out var r) ? r : -1;
                if (start < 0 || end < 0)
                    return ([], reverse);
            }
        }
        if (start > end)
            (start, end) = (end, start);
        var first = Math.Max(1, start);
        var last = Math.Min(pageCount, end);
        // "1-10 odd": only the odd pages of the span (both words: every page of it).
        var step = odd == even ? 1 : 2;
        if (step == 2 && (first % 2 == 1) != odd)
            first++;
        var pages = new List<int>();
        for (var page = first; page <= last; page += step)
            pages.Add(page - 1);
        return (pages, reverse);
    }

    [GeneratedRegex(@"\p{L}+", RegexOptions.CultureInvariant)]
    private static partial Regex Letters();
}
