// XPS and OpenXPS: an OPC package (ZIP) holding FixedDocumentSequence.fdseq, which names FixedDocument parts, which
// name FixedPage parts written in XAML. Each page is read in document order: <Glyphs> become text lines (by their
// origins), <ImageBrush> images become pictures. Vector <Path> drawings are left out, since the document model
// carries text, tables and pictures; the output is still a readable document.
// The package is never trusted: parts are bounded, paths stay inside the package, and page and part counts are capped.

using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace Morfa.Converters.Hwp.Hwpx;

internal static class XpsReader
{
    /// <summary>Largest part read, in bytes.</summary>
    public const int MaxPartBytes = 256 * 1024 * 1024;

    /// <summary>Most pages read from one package.</summary>
    public const int MaxPages = 10_000;

    /// <summary>XPS units are 1/96 inch; 한글 units are 1/7200 inch.</summary>
    private const double UnitsPerPixel = 7200.0 / 96.0;

    public static HDocument Read(string path, string mediaFolder, CancellationToken cancellationToken = default)
    {
        using var zip = ZipFile.OpenRead(path);
        var document = new HDocument();
        var sequence = zip.Entries
            .FirstOrDefault(e => e.Name.EndsWith(".fdseq", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException("This XPS file has no FixedDocumentSequence part.");
        var pages = new List<string>();
        Follow(zip, sequence.FullName, "DocumentReference", pages, 0, cancellationToken);
        if (pages.Count == 0)
            throw new InvalidDataException("The XPS file has no pages.");
        Directory.CreateDirectory(mediaFolder);

        foreach (var pagePath in pages.Take(MaxPages))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (zip.GetEntry(pagePath) is not { } entry)
                continue;
            var page = Load(entry);
            if (page.Root is null)
                continue;
            document.Sections.Add(ReadPage(zip, page.Root, mediaFolder, pagePath));
        }
        if (document.Sections.Count == 0)
            throw new InvalidDataException("The XPS file has no readable pages.");
        return document;
    }

    /// <summary>Collects the .fpage parts named by a sequence or document, following their references.</summary>
    private static void Follow(ZipArchive zip, string partPath, string referenceName, List<string> pages, int depth,
        CancellationToken cancellationToken)
    {
        if (depth > 8 || pages.Count >= MaxPages)
            return;
        cancellationToken.ThrowIfCancellationRequested();
        if (!partPath.EndsWith(".fpage", StringComparison.OrdinalIgnoreCase))
        {
            if (zip.GetEntry(partPath) is not { } entry)
                return;
            var document = Load(entry);
            if (document.Root is null)
                return;
            foreach (var reference in document.Root.Descendants().Where(e => e.Name.LocalName == referenceName))
            {
                if (reference.Attribute("Source")?.Value is not { Length: > 0 } source)
                    continue;
                Follow(zip, Resolve(partPath, source), "PageContent", pages, depth + 1, cancellationToken);
            }
            return;
        }
        pages.Add(partPath);
    }

    /// <summary>The part path a reference names, from the folder of the part that names it.</summary>
    private static string Resolve(string fromPart, string source)
    {
        if (source.StartsWith('/'))
            return source.TrimStart('/');
        var folder = fromPart.Contains('/') ? fromPart[..fromPart.LastIndexOf('/')] : "";
        var combined = (folder.Length > 0 ? folder + "/" : "") + source;
        var parts = new List<string>();
        foreach (var segment in combined.Split('/'))
        {
            if (segment == "..")
            {
                if (parts.Count > 0) parts.RemoveAt(parts.Count - 1);
            }
            else if (segment is not ("." or ""))
            {
                parts.Add(Uri.UnescapeDataString(segment));
            }
        }
        return string.Join('/', parts);
    }

    private static XDocument Load(ZipArchiveEntry entry)
    {
        if (entry.Length > MaxPartBytes)
            throw new InvalidDataException("An XPS part is too large.");
        using var stream = entry.Open();
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaxPartBytes,
        };
        using var reader = XmlReader.Create(stream, settings);
        return XDocument.Load(reader);
    }

    private static HSection ReadPage(ZipArchive zip, XElement page, string mediaFolder, string pagePath)
    {
        var section = new HSection();
        var width = Attribute(page, "Width") is { } w && double.TryParse(w, NumberStyles.Float, CultureInfo.InvariantCulture, out var px) ? px : 816;
        var height = Attribute(page, "Height") is { } h && double.TryParse(h, NumberStyles.Float, CultureInfo.InvariantCulture, out var py) ? py : 1056;
        // 10 mm margins around the page, in 한글 units (1 mm is 7200/25.4).
        section.Page = new HPage((int)Math.Round(width * UnitsPerPixel), (int)Math.Round(height * UnitsPerPixel),
            2835, 2835, 2835, 2835, 0, 0, 0);

        // Glyph runs by line (their origin Y), then pictures, in document order.
        var lines = new List<TextLine>();
        foreach (var element in page.Descendants())
        {
            switch (element.Name.LocalName)
            {
                case "Glyphs":
                    if (Attribute(element, "UnicodeString") is not { Length: > 0 } text)
                        break;
                    var x = Number(element, "OriginX");
                    var y = Number(element, "OriginY");
                    var size = Number(element, "FontRenderingEmSize");
                    var em = size > 0 ? size : 12;
                    var colour = ColourOf(Attribute(element, "Fill"));
                    var line = lines.FirstOrDefault(l => Math.Abs(l.Y - y) < em * 0.5);
                    if (line is null)
                    {
                        line = new TextLine(y);
                        lines.Add(line);
                    }
                    line.Runs.Add(new GlyphRun(x, text, (int)Math.Round(em * 0.75 * 100), colour));
                    break;
                case "ImageBrush":
                    if (Attribute(element, "ImageSource") is { Length: > 0 } source)
                        AddPicture(zip, Resolve(pagePath, source), mediaFolder, section);
                    break;
            }
        }
        foreach (var line in lines.OrderBy(l => l.Y))
        {
            var paragraph = new HParagraph();
            foreach (var run in line.Runs.OrderBy(r => r.X))
                paragraph.Inlines.Add(new HText(run.Text, new HCharFormat(Size: run.Size, Color: run.Colour)));
            section.Blocks.Add(paragraph);
        }
        return section;
    }

    private sealed record GlyphRun(double X, string Text, int Size, string Colour);

    private sealed class TextLine(double y)
    {
        public double Y { get; } = y;
        public List<GlyphRun> Runs { get; } = [];
    }

    private static void AddPicture(ZipArchive zip, string part, string mediaFolder, HSection section)
    {
        if (zip.GetEntry(part) is not { } entry || entry.Length > MaxPartBytes)
            return;
        var name = "xps-" + Guid.NewGuid().ToString("N")[..8] + Path.GetExtension(part);
        var target = Path.Combine(mediaFolder, name);
        using (var input = entry.Open())
        using (var output = File.Create(target))
            input.CopyTo(output);
        var paragraph = new HParagraph();
        paragraph.Inlines.Add(new HImage(target));
        section.Blocks.Add(paragraph);
    }

    private static string? Attribute(XElement element, string name) =>
        element.Attributes().FirstOrDefault(a => a.Name.LocalName == name)?.Value;

    private static double Number(XElement element, string name) =>
        Attribute(element, name) is { } text && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
            ? value
            : 0;

    /// <summary>The colour of a brush attribute: "#AARRGGBB" or a named colour; black when unreadable.</summary>
    private static string ColourOf(string? brush)
    {
        if (brush is null)
            return "#000000";
        var text = brush.Trim();
        if (text.StartsWith("sc#", StringComparison.OrdinalIgnoreCase))
            text = text[3..];
        if (text.StartsWith('#'))
        {
            var hex = text[1..];
            return hex.Length switch
            {
                8 => "#" + hex[2..],
                6 => "#" + hex,
                _ => "#000000",
            };
        }
        return text.ToLowerInvariant() switch
        {
            "black" => "#000000",
            "white" => "#FFFFFF",
            "red" => "#FF0000",
            "green" => "#008000",
            "blue" => "#0000FF",
            _ => "#000000",
        };
    }
}
