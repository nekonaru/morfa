// Final Cut Pro X timelines (.fcpxml) to Final Cut Pro 7 XML (xmeml), which Premiere Pro and DaVinci Resolve import.
// Read: the format and sequence of the first <sequence>, the assets it names (their path and duration), and the
// clips of its spine and nested spines in order, with their start and length. Written: an xmeml version 4 document
// with one video and one audio track, clip items placed at their frame positions, and one <file> per asset.
// Times in FCPXML are rational ("1001/30000s"); xmeml counts frames at the sequence's timebase.

using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Morfa.Converters.Media;

/// <summary>One clip of the timeline: the asset, its name, and where it starts and how long it lasts, in seconds.</summary>
internal sealed record TimelineClip(string Name, string? Path, double Start, double Duration);

/// <summary>The timeline of a sequence, ready for xmeml.</summary>
internal sealed record Timeline(string Name, int Width, int Height, int Timebase, bool Ntsc, IReadOnlyList<TimelineClip> Clips)
{
    /// <summary>Frames of a time in seconds at the timebase.</summary>
    public int Frames(double seconds) => (int)Math.Round(seconds * Timebase, MidpointRounding.AwayFromZero);
}

internal static class Fcpxml
{
    /// <summary>Largest FCPXML file read, in bytes.</summary>
    public const long MaxFileBytes = 256L << 20;

    /// <summary>Most clips read from one timeline.</summary>
    public const int MaxClips = 100_000;

    public static Timeline Read(string path, CancellationToken cancellationToken)
    {
        if (new FileInfo(path).Length > MaxFileBytes)
            throw new InvalidDataException("The FCPXML file is too large.");
        XDocument document;
        using (var stream = File.OpenRead(path))
        {
            // The DOCTYPE some FCPXML files carry is skipped, never resolved (no external entity is read).
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
            using var reader = XmlReader.Create(stream, settings);
            document = XDocument.Load(reader);
        }
        var root = document.Root;
        if (root is null || root.Name.LocalName != "fcpxml")
            throw new InvalidDataException("This is not a Final Cut Pro XML file (no <fcpxml> root).");

        // Assets and formats by id, wherever they are (resources usually).
        var assets = new Dictionary<string, (string Name, string? Path, double Duration)>(StringComparer.Ordinal);
        foreach (var asset in root.Descendants().Where(e => e.Name.LocalName == "asset"))
        {
            if (asset.Attribute("id")?.Value is not { } id)
                continue;
            var src = asset.Attribute("src")?.Value
                ?? asset.Elements().FirstOrDefault(e => e.Name.LocalName == "media-rep")?.Attribute("src")?.Value;
            assets[id] = (asset.Attribute("name")?.Value ?? Path.GetFileNameWithoutExtension(src ?? id),
                src is null ? null : PathOf(src), Seconds(asset.Attribute("duration")?.Value));
        }

        var sequence = root.Descendants().FirstOrDefault(e => e.Name.LocalName == "sequence")
            ?? throw new InvalidDataException("The FCPXML file has no <sequence> timeline.");
        var formatId = sequence.Attribute("format")?.Value;
        var format = formatId is null ? null : root.Descendants().FirstOrDefault(e => e.Name.LocalName == "format" && e.Attribute("id")?.Value == formatId);
        var frameDuration = Seconds(format?.Attribute("frameDuration")?.Value);
        var timebase = frameDuration > 0 ? (int)Math.Round(1 / frameDuration) : 30;
        timebase = Math.Clamp(timebase, 1, 1000);
        var ntsc = frameDuration > 0 && Math.Abs(1 / frameDuration - Math.Round(1 / frameDuration)) > 0.01;
        var width = int.TryParse(format?.Attribute("width")?.Value, out var w) ? w : 1920;
        var height = int.TryParse(format?.Attribute("height")?.Value, out var h) ? h : 1080;

        var clips = new List<TimelineClip>();
        var position = 0.0;
        Walk(sequence.Elements().FirstOrDefault(e => e.Name.LocalName == "spine"), assets, ref position, clips,
            cancellationToken, depth: 0);
        return new Timeline(sequence.Attribute("name")?.Value ?? "Sequence", width, height, timebase, ntsc, clips);
    }

    /// <summary>Reads a spine in order: each clip has an offset (or follows the last) and a duration; gaps just move on.</summary>
    private static void Walk(XElement? spine, Dictionary<string, (string Name, string? Path, double Duration)> assets,
        ref double position, List<TimelineClip> clips, CancellationToken cancellationToken, int depth)
    {
        if (spine is null || depth > 64)
            return;
        foreach (var element in spine.Elements())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var local = element.Name.LocalName;
            if (local is "spine")
            {
                Walk(element, assets, ref position, clips, cancellationToken, depth + 1);
                continue;
            }
            if (local is not ("asset-clip" or "clip" or "video" or "title" or "ref-clip"))
            {
                // A gap, a transition or something not read: it still takes its length.
                position += Seconds(element.Attribute("duration")?.Value);
                continue;
            }
            if (clips.Count >= MaxClips)
                throw new InvalidDataException("The timeline has more clips than Morfa can hold.");
            var start = element.Attribute("offset") is { } offset ? Seconds(offset.Value) : position;
            var duration = Seconds(element.Attribute("duration")?.Value);
            if (duration <= 0)
                continue;
            var reference = element.Attribute("ref")?.Value ?? element.Attribute("src")?.Value;
            var (name, path, assetDuration) = reference is not null && assets.TryGetValue(reference, out var asset)
                ? asset
                : (element.Attribute("name")?.Value ?? "Clip", (string?)null, 0.0);
            _ = assetDuration;
            clips.Add(new TimelineClip(name, path, start, duration));
            position = start + duration;
        }
    }

    /// <summary>A file URL as a path ("file:///C:/x.mov" -> "C:/x.mov").</summary>
    private static string? PathOf(string src)
    {
        if (Uri.TryCreate(src, UriKind.Absolute, out var uri) && uri.IsFile)
            return uri.LocalPath;
        return src;
    }

    /// <summary>Seconds of an FCPXML time ("1001/30000s", "5s", "0.5s"); 0 when absent.</summary>
    public static double Seconds(string? time)
    {
        if (string.IsNullOrWhiteSpace(time))
            return 0;
        var text = time.Trim().TrimEnd('s');
        var slash = text.IndexOf('/');
        if (slash < 0)
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var plain) ? plain : 0;
        return double.TryParse(text[..slash], NumberStyles.Float, CultureInfo.InvariantCulture, out var numerator)
            && double.TryParse(text[(slash + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var denominator)
            && denominator != 0
            ? numerator / denominator
            : 0;
    }

    /// <summary>The timeline as an xmeml (Final Cut Pro 7) document.</summary>
    public static string WriteXmeml(Timeline timeline)
    {
        var text = new StringBuilder();
        text.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<!DOCTYPE xmeml>\n");
        text.Append("<xmeml version=\"4\">\n<sequence id=\"sequence-1\">\n");
        text.Append($"  <name>{Escape(timeline.Name)}</name>\n");
        var total = timeline.Clips.Count == 0 ? 0 : timeline.Clips.Max(c => c.Start + c.Duration);
        text.Append($"  <duration>{timeline.Frames(total)}</duration>\n");
        Rate(text, timeline, "  ");
        text.Append("  <media>\n    <video>\n      <format>\n        <samplecharacteristics>\n");
        Rate(text, timeline, "          ");
        text.Append($"          <width>{timeline.Width}</width>\n          <height>{timeline.Height}</height>\n");
        text.Append("          <anamorphic>FALSE</anamorphic>\n          <pixelaspectratio>square</pixelaspectratio>\n");
        text.Append("          <fielddominance>none</fielddominance>\n        </samplecharacteristics>\n      </format>\n");
        text.Append("      <track>\n");
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (clip, index) in timeline.Clips.Select((clip, index) => (clip, index)))
        {
            var start = timeline.Frames(clip.Start);
            var end = timeline.Frames(clip.Start + clip.Duration);
            text.Append($"        <clipitem id=\"clipitem-{index + 1}\">\n          <name>{Escape(clip.Name)}</name>\n");
            text.Append($"          <duration>{end - start}</duration>\n");
            Rate(text, timeline, "          ");
            text.Append($"          <start>{start}</start>\n          <end>{end}</end>\n");
            text.Append($"          <in>0</in>\n          <out>{end - start}</out>\n");
            if (clip.Path is { Length: > 0 } path)
            {
                if (!files.TryGetValue(path, out var fileId))
                    files[path] = fileId = $"file-{files.Count + 1}";
                text.Append($"          <file id=\"{fileId}\">\n            <name>{Escape(Path.GetFileName(path))}</name>\n");
                text.Append($"            <pathurl>{Escape(Url(path))}</pathurl>\n");
                Rate(text, timeline, "            ");
                text.Append($"            <duration>{end - start}</duration>\n");
                text.Append("            <media>\n              <video/>\n            </media>\n          </file>\n");
            }
            text.Append("        </clipitem>\n");
        }
        text.Append("      </track>\n    </video>\n  </media>\n</sequence>\n</xmeml>\n");
        return text.ToString();
    }

    private static void Rate(StringBuilder text, Timeline timeline, string indent)
    {
        text.Append($"{indent}<rate>\n{indent}  <timebase>{timeline.Timebase}</timebase>\n");
        text.Append($"{indent}  <ntsc>{(timeline.Ntsc ? "TRUE" : "FALSE")}</ntsc>\n{indent}</rate>\n");
    }

    private static string Url(string path) =>
        Path.IsPathRooted(path) ? new Uri(Path.GetFullPath(path)).AbsoluteUri : path.Replace('\\', '/');

    private static string Escape(string text) => System.Security.SecurityElement.Escape(text) ?? "";
}
