using Morfa.Domain.Conversion;
using Morfa.Domain.Formats;
using Morfa.Domain.Presets;

namespace Morfa.Domain.Tests;

public class PageRangeTests
{
    [Theory]
    [InlineData("", 5, new[] { 0, 1, 2, 3, 4 })]
    [InlineData("2", 5, new[] { 1 })]
    [InlineData("2-4", 5, new[] { 1, 2, 3 })]
    [InlineData("4-", 5, new[] { 3, 4 })]
    [InlineData("-2", 5, new[] { 0, 1 })]
    [InlineData("5,1, 3", 5, new[] { 0, 2, 4 })]
    [InlineData("4-2", 5, new[] { 1, 2, 3 })]
    [InlineData("9-12", 5, new[] { 0, 1, 2, 3, 4 })] // nothing valid → everything
    [InlineData("x, 2", 5, new[] { 1 })]
    public void Parses_ranges(string expression, int pages, int[] expected) =>
        Assert.Equal(expected, PageRange.Parse(expression, pages));

    [Theory]
    [InlineData("odd", 7, new[] { 0, 2, 4, 6 })]
    [InlineData("even", 7, new[] { 1, 3, 5 })]
    [InlineData("1-5 odd", 10, new[] { 0, 2, 4 })]
    [InlineData("2-6 even", 10, new[] { 1, 3, 5 })]
    [InlineData("odd even", 4, new[] { 0, 1, 2, 3 })] // both words: every page
    [InlineData("x, odd", 4, new[] { 0, 2 })]         // an unknown word drops only its own part
    public void Parses_the_odd_and_even_words(string expression, int pages, int[] expected) =>
        Assert.Equal(expected, PageRange.Parse(expression, pages));

    [Fact]
    public void Reverse_orders_one_document_last_page_first()
    {
        Assert.Equal([0, 1, 2, 3], PageRange.Parse("reverse", 4));   // selection stays ascending
        Assert.Equal([3, 2, 1, 0], PageRange.Ordered("reverse", 4));
        Assert.Equal([4, 3, 2, 1, 0], PageRange.Ordered("1-5 reverse", 5));
        Assert.Equal([3, 1], PageRange.Ordered("even reverse", 5)); // reverse reorders the selection, it does not filter
    }

    [Fact]
    public void Parts_keeps_each_comma_part_separate_and_in_order()
    {
        var parts = PageRange.Parts("3-4, 1, 7-", 8);

        Assert.Equal(3, parts.Count);
        Assert.Equal([2, 3], parts[0]);
        Assert.Equal([0], parts[1]);
        Assert.Equal([6, 7], parts[2]);
    }

    [Fact]
    public void Parts_reverses_every_part_with_reverse_and_falls_back_to_every_page()
    {
        Assert.Equal([[0, 1], [2, 3]], PageRange.Parts("1-2, 3-4", 4));
        Assert.Equal([[1, 0], [3, 2]], PageRange.Parts("1-2, 3-4 reverse", 4));
        Assert.Equal([[0, 1, 2]], PageRange.Parts("999", 3)); // nothing valid: every page once
    }

    [Fact]
    public void Uses_words_tells_old_readers_about_text_ranges()
    {
        Assert.True(PageRange.UsesWords("odd"));
        Assert.True(PageRange.UsesWords("1-5 even"));
        Assert.False(PageRange.UsesWords("1-5"));
        Assert.False(PageRange.UsesWords(""));
    }
}

public class FormatRegistryTests
{
    [Theory]
    [InlineData("a.JPEG", "jpg")]
    [InlineData("b.tif", "tiff")]
    [InlineData("c.HWPX", "hwpx")]
    [InlineData(".md", "md")]
    [InlineData("DSCF0001.HIF", "heic")] // Fujifilm's HEIF
    [InlineData("anim.apng", "apng")]
    [InlineData("scan.dicom", "dcm")]
    [InlineData("texture.rgb", "sgi")]
    public void Detects_formats(string path, string id) => Assert.Equal(id, FormatRegistry.Detect(path)?.Id);

    [Fact]
    public void Unknown_extension_is_null() => Assert.Null(FormatRegistry.Detect("x.xyz"));

    [Fact]
    public void Extensions_are_unique() =>
        Assert.Equal(
            FormatRegistry.Known.SelectMany(f => f.Extensions).Count(),
            FormatRegistry.Known.SelectMany(f => f.Extensions).Distinct(StringComparer.OrdinalIgnoreCase).Count());
}

public class BuiltInDataTests
{
    [Fact]
    public void Profiles_only_reference_existing_presets()
    {
        var ids = BuiltInData.CreatePresets().Select(p => p.Id).ToHashSet();
        foreach (var profile in BuiltInData.CreateProfiles())
            Assert.All(profile.PresetIds, id => Assert.Contains(id, ids));
    }

    [Theory]
    [InlineData("\"left90\"", ImageRotation.Left90)]
    [InlineData("\"Rotate180\"", ImageRotation.Rotate180)]
    [InlineData("3", ImageRotation.Rotate180)]
    [InlineData("\"Left90, Rotate180\"", ImageRotation.None)] // flags OR'd into another value
    [InlineData("\"2\"", ImageRotation.None)] // a number in a string isn't a name
    [InlineData("\"Sideways\"", ImageRotation.None)]
    [InlineData("null", ImageRotation.None)]
    public void Saved_enum_values_are_read_by_name_and_anything_else_is_the_default(string json, ImageRotation expected)
    {
        var options = new System.Text.Json.JsonSerializerOptions { Converters = { new LenientEnumJsonConverter<ImageRotation>() } };
        Assert.Equal(expected, System.Text.Json.JsonSerializer.Deserialize<ImageRotation>(json, options));
    }

    [Fact]
    public void A_group_clone_keeps_its_kind_and_members()
    {
        var group = new Preset { Kind = PresetKind.Group, SubPresetIds = ["to-png", "to-jpg"] };
        var clone = group.Clone();
        Assert.True(clone.IsGroup);
        Assert.Equal(["to-png", "to-jpg"], clone.SubPresetIds);
        clone.SubPresetIds.Add("to-webp");
        Assert.Equal(2, group.SubPresetIds.Count); // a copy, not the same list
        Assert.False(new Preset { SubPresetIds = ["to-png"] }.IsGroup); // members alone don't make a group
    }

    [Fact]
    public void Built_in_groups_fan_out_existing_conversions_on_no_default_donut()
    {
        var presets = BuiltInData.CreatePresets().ToDictionary(p => p.Id);
        var groups = presets.Values.Where(p => p.IsGroup).ToList();
        Assert.NotEmpty(groups);
        foreach (var group in groups)
        {
            Assert.InRange(group.SubPresetIds.Count, 1, Preset.MaxSubPresets);
            Assert.All(group.SubPresetIds, id => Assert.False(presets[id].IsGroup, id));
        }
        Assert.DoesNotContain(BuiltInData.CreateProfiles(), p => p.PresetIds.Any(id => presets[id].IsGroup));
    }

    [Fact]
    public void Only_compress_into_one_archive_presets_take_folders()
    {
        var presets = BuiltInData.CreatePresets().ToDictionary(p => p.Id);
        Assert.True(presets["zip-all"].PacksIntoOneArchive);
        Assert.False(presets["to-zip"].PacksIntoOneArchive); // one archive for each file
        Assert.False(presets["extract"].PacksIntoOneArchive); // a folder is no archive to pack into
        Assert.False(presets["to-pdf"].PacksIntoOneArchive);
        Assert.False(new Preset { TargetFormat = "pdf", Archive = { CombineIntoOne = true } }.PacksIntoOneArchive);
    }

    [Fact]
    public void Preset_ids_are_unique()
    {
        var presets = BuiltInData.CreatePresets();
        Assert.Equal(presets.Count, presets.Select(p => p.Id).Distinct().Count());
    }

    [Fact]
    public void Exactly_one_fallback_profile() =>
        Assert.Single(BuiltInData.CreateProfiles(), p => p.IsFallback);

    [Fact]
    public void Preset_targets_are_known_formats()
    {
        foreach (var preset in BuiltInData.CreatePresets())
        {
            if (preset.IsGroup)
                Assert.Equal(Preset.GroupTarget, preset.TargetFormat); // none an older Morfa could run it with
            else
                Assert.True(preset.TargetFormat == BuiltInData.SameAsSource || FormatRegistry.FindById(preset.TargetFormat) is not null, preset.Id);
        }
    }

    [Theory]
    [InlineData("mp4", "png", true)]
    [InlineData("mkv", "jpg", true)]
    [InlineData("mov", "webp", false)] // frames are PNG or JPG only
    [InlineData("mp4", "jpeg", false)] // a format id, not an extension
    [InlineData("gif", "png", false)] // a picture, not a video
    [InlineData("mp3", "png", false)]
    public void Every_frame_is_saved_for_videos_to_png_or_jpg(string source, string target, bool expected)
    {
        Assert.Equal(expected, new Preset { TargetFormat = target, Media = { SaveEveryFrame = true } }.SavesFramesOf(source));
        Assert.False(new Preset { TargetFormat = target }.SavesFramesOf(source));
    }

    [Fact]
    public void Extract_frames_preset_is_properly_configured()
    {
        var presets = BuiltInData.CreatePresets();
        var pngPreset = Assert.Single(presets, p => p.Id == "extract-frames-png" || p.NameKey == "preset.extract_frames_png");

        Assert.Equal("png", pngPreset.TargetFormat);
        Assert.True(pngPreset.Media.SaveEveryFrame);
        Assert.Equal(1, pngPreset.Media.FrameInterval);

        var jpgPreset = Assert.Single(presets, p => p.Id == "extract-frames-jpg" || p.NameKey == "preset.extract_frames_jpg");

        Assert.Equal("jpg", jpgPreset.TargetFormat);
        Assert.True(jpgPreset.Media.SaveEveryFrame);
        Assert.Equal(1, jpgPreset.Media.FrameInterval);
        Assert.Equal(90, jpgPreset.Image.Quality);

        // Ensure they are NOT added to any default donut profile to prevent accidental frame splitting
        var profiles = BuiltInData.CreateProfiles();
        foreach (var profile in profiles)
        {
            Assert.DoesNotContain(pngPreset.Id, profile.PresetIds);
            Assert.DoesNotContain(jpgPreset.Id, profile.PresetIds);
        }
    }
}
