// Split grouping: which pages go into which file and how each file is named.

using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Domain.Tests;

public class PageGroupsTests
{
    [Fact]
    public void One_page_per_file_by_default()
    {
        var groups = PageGroups.Of([0, 1, 2], new PdfOptions());

        Assert.Equal(3, groups.Count);
        Assert.Equal(["_p1", "_p2", "_p3"], PageGroups.Suffixes(groups));
    }

    [Fact]
    public void Split_every_chunks_the_pages_and_names_first_to_last()
    {
        var groups = PageGroups.Of(Enumerable.Range(0, 10).ToList(), new PdfOptions { SplitEvery = 4 });

        Assert.Equal([[0, 1, 2, 3], [4, 5, 6, 7], [8, 9]], groups);
        Assert.Equal(["_p1-4", "_p5-8", "_p9-10"], PageGroups.Suffixes(groups));
    }

    [Fact]
    public void Split_parts_makes_equal_files_with_the_remainder_first()
    {
        var groups = PageGroups.Of(Enumerable.Range(0, 10).ToList(), new PdfOptions { SplitParts = 3 });

        Assert.Equal([4, 3, 3], groups.Select(g => g.Count));
    }

    [Fact]
    public void More_parts_than_pages_gives_one_page_per_file()
    {
        var groups = PageGroups.Of([0, 1], new PdfOptions { SplitParts = 10 });

        Assert.Equal(2, groups.Count);
    }

    [Fact]
    public void Split_ranges_uses_the_comma_parts_including_a_page_twice()
    {
        var groups = PageGroups.Of("1-2, 2-3", 5, new PdfOptions { SplitPages = true, SplitRanges = true });

        Assert.Equal([[0, 1], [1, 2]], groups);
        Assert.Equal(["_p1-2", "_p2-3"], PageGroups.Suffixes(groups));
    }

    [Fact]
    public void Repeated_groups_are_numbered_so_none_is_overwritten()
    {
        var groups = PageGroups.Of("1-2, 1-2", 5, new PdfOptions { SplitPages = true, SplitRanges = true });

        Assert.Equal(["_p1-2", "_p1-2 (2)"], PageGroups.Suffixes(groups));
    }

    [Fact]
    public void Reverse_two_ranges_into_one_document_keeps_each_part_together()
    {
        var groups = PageGroups.Of("1-2, 3-4 reverse", 4, new PdfOptions { SplitPages = true, SplitRanges = true });

        Assert.Equal([[1, 0], [3, 2]], groups);
    }
}
