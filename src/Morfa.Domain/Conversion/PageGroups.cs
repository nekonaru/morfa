// Split PDF: which of the chosen pages go into which file (one page each, so many each, a number of equal
// parts, or one file per range typed) and the suffix each file's name ends with.

using Morfa.Domain.Presets;

namespace Morfa.Domain.Conversion;

public static class PageGroups
{
    /// <summary>The highest number of pages per file or of parts the editor takes.</summary>
    public const int MaxSize = 9999;

    /// <summary>
    /// The pages in the files a split writes: with <see cref="PdfOptions.SplitRanges"/> one file per comma part of
    /// <paramref name="range"/> as <see cref="PageRange.Parts"/> reads it, else <see cref="PageRange.Ordered"/> pages
    /// grouped by <see cref="Of(IReadOnlyList{int}, PdfOptions)"/>.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<int>> Of(string? range, int pageCount, PdfOptions options) =>
        options.SplitRanges ? PageRange.Parts(range, pageCount) : Of(PageRange.Ordered(range, pageCount), options);

    /// <summary>
    /// The pages in the files a split writes, in order: <see cref="PdfOptions.SplitParts"/> files of the same length
    /// when set (the first ones a page longer when it does not divide evenly); else
    /// <see cref="PdfOptions.SplitEvery"/> pages to a file, the last taking what is left; else one page per file.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<int>> Of(IReadOnlyList<int> pages, PdfOptions options)
    {
        if (pages.Count == 0)
            return [];
        if (options.SplitParts > 1)
        {
            // More parts than pages: one page each, not empty files.
            var count = Math.Min(options.SplitParts, pages.Count);
            var groups = new List<IReadOnlyList<int>>(count);
            var at = 0;
            for (var i = 0; i < count; i++)
            {
                var length = pages.Count / count + (i < pages.Count % count ? 1 : 0);
                groups.Add([.. pages.Skip(at).Take(length)]);
                at += length;
            }
            return groups;
        }
        return [.. pages.Chunk(Math.Max(1, options.SplitEvery))];
    }

    /// <summary>What a split file's name ends with: <c>_p5</c> for one page, <c>_p51-100</c> for several (first and last).</summary>
    public static string Suffix(IReadOnlyList<int> group) =>
        group.Count == 1 ? $"_p{group[0] + 1}" : $"_p{group[0] + 1}-{group[^1] + 1}";

    /// <summary>
    /// The suffix of each group, numbering repeats (<c>_p7-10</c>, then <c>_p7-10 (2)</c>) so a page in two ranges does
    /// not overwrite or skip the first file.
    /// </summary>
    public static IReadOnlyList<string> Suffixes(IReadOnlyList<IReadOnlyList<int>> groups)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var suffixes = new List<string>(groups.Count);
        foreach (var group in groups)
        {
            var suffix = Suffix(group);
            var count = seen[suffix] = seen.GetValueOrDefault(suffix) + 1;
            suffixes.Add(count == 1 ? suffix : $"{suffix} ({count})");
        }
        return suffixes;
    }
}
