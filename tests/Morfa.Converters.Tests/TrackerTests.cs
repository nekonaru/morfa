// Tracker modules: the demuxer check that decides whether FFmpeg can play them, and the format list.

using Morfa.Converters.Media;
using Morfa.Domain.Formats;

namespace Morfa.Converters.Tests;

public class TrackerTests
{
    [Fact]
    public void The_tracker_formats_are_known_and_have_no_sound_of_their_own_but_ffmpeg_edges()
    {
        foreach (var id in new[] { "xm", "it", "s3m" })
        {
            var format = FormatRegistry.FindById(id);
            Assert.NotNull(format);
            Assert.True(format!.Sound);
            Assert.False(format.Writable);
            Assert.True(FfmpegConverter.TrackerModules.Contains(id));
        }
    }

    [Theory]
    [InlineData("libopenmpt", true)]
    [InlineData("libmodplug", true)]
    [InlineData("mov,mp4,m4a", false)]
    public void Only_an_ffmpeg_with_a_module_demuxer_plays_trackers(string demuxer, bool reads)
    {
        var demuxers = FfmpegConverter.ParseDemuxers($"  D  {demuxer}  Something\n  d  image2  An image\n");
        Assert.Equal(reads, FfmpegConverter.ReadsTrackerModules(demuxers));
    }

    [Fact]
    public void An_unreadable_demuxer_list_is_assumed_to_have_modules()
    {
        Assert.True(FfmpegConverter.ReadsTrackerModules(null));
    }
}
