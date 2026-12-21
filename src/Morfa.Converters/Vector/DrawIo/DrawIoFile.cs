// draw.io diagrams (.drawio, .dio): an mxfile of pages, each an mxGraphModel of mxCell elements (vertices with a
// geometry, edges linking them by id). The XML is read directly; a page stored compressed (deflate then Base64, the
// editor's default) is unpacked first. Styles are the editor's "key=value;key=value" strings.

using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace Morfa.Converters.Vector.DrawIo;

/// <summary>One shape of a page: a vertex (a box) or an edge (a link between two boxes).</summary>
internal sealed record DrawIoCell(string Id, string Label, string Style, bool Vertex, bool Edge,
    string? Source, string? Target, double X, double Y, double Width, double Height)
{
    /// <summary>A style value ("fillColor=#fff;rounded=1" -> "rounded" gives "1"), or null.</summary>
    public string? StyleOf(string key)
    {
        foreach (var pair in Style.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = pair.IndexOf('=');
            if (equals > 0 && pair[..equals].Trim() == key)
                return pair[(equals + 1)..].Trim();
        }
        return null;
    }
}

internal sealed record DrawIoPage(string Name, IReadOnlyList<DrawIoCell> Cells);

internal static class DrawIoFile
{
    /// <summary>Largest file read, in bytes.</summary>
    public const int MaxBytes = 256 * 1024 * 1024;

    /// <summary>Most pages read from one file.</summary>
    public const int MaxPages = 1000;

    public static IReadOnlyList<DrawIoPage> Read(string path, CancellationToken cancellationToken)
    {
        var info = new FileInfo(path);
        if (info.Length > MaxBytes)
            throw new InvalidDataException("The draw.io file is too large.");
        XDocument document;
        if (!TryLoad(File.ReadAllBytes(path), out document))
            throw new InvalidDataException("This is not a draw.io diagram (its XML can't be read).");
        var root = document.Root;
        if (root is null)
            throw new InvalidDataException("The draw.io file is empty.");
        var pages = new List<DrawIoPage>();
        // A plain mxGraphModel file has one implicit page; an mxfile has a <diagram> per page.
        var diagrams = root.Name.LocalName == "mxfile"
            ? root.Elements().Where(e => e.Name.LocalName == "diagram").ToList()
            : [root];
        foreach (var diagram in diagrams)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (pages.Count >= MaxPages)
                throw new InvalidDataException("The draw.io file has more pages than Morfa can hold.");
            var name = diagram.Attribute("name")?.Value ?? $"Page {pages.Count + 1}";
            XElement? model = diagram.Name.LocalName == "mxGraphModel" ? diagram : diagram.Elements().FirstOrDefault(e => e.Name.LocalName == "mxGraphModel");
            if (model is null && diagram.Value.Trim().Length > 0)
            {
                // A compressed page: deflate, Base64, URL encoded.
                if (Unpack(diagram.Value) is { } xml && TryLoad(xml, out var inner))
                    model = inner.Root;
            }
            if (model is null)
                continue;
            var cells = new List<DrawIoCell>();
            foreach (var cell in model.Descendants().Where(e => e.Name.LocalName == "mxCell"))
            {
                var geometry = cell.Elements().FirstOrDefault(e => e.Name.LocalName == "mxGeometry");
                double Number(string name) =>
                    double.TryParse(geometry?.Attribute(name)?.Value, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : 0;
                cells.Add(new DrawIoCell(
                    cell.Attribute("id")?.Value ?? "",
                    cell.Attribute("value")?.Value ?? "",
                    cell.Attribute("style")?.Value ?? "",
                    cell.Attribute("vertex")?.Value == "1",
                    cell.Attribute("edge")?.Value == "1",
                    cell.Attribute("source")?.Value,
                    cell.Attribute("target")?.Value,
                    Number("x"), Number("y"), Number("width"), Number("height")));
            }
            pages.Add(new DrawIoPage(name, cells));
        }
        if (pages.Count == 0)
            throw new InvalidDataException("The draw.io file has no pages with shapes.");
        return pages;
    }

    private static bool TryLoad(byte[] bytes, out XDocument document)
    {
        try
        {
            using var stream = new MemoryStream(bytes);
            var settings = new System.Xml.XmlReaderSettings
            {
                DtdProcessing = System.Xml.DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaxBytes,
            };
            using var reader = System.Xml.XmlReader.Create(stream, settings);
            document = XDocument.Load(reader);
            return true;
        }
        catch (System.Xml.XmlException)
        {
            document = new XDocument();
            return false;
        }
    }

    /// <summary>The XML of a compressed page: URL-decode, Base64, raw deflate.</summary>
    private static byte[]? Unpack(string text)
    {
        try
        {
            var base64 = Uri.UnescapeDataString(text.Trim());
            var compressed = Convert.FromBase64String(base64);
            using var input = new MemoryStream(compressed);
            using var inflate = new DeflateStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            var buffer = new byte[8192];
            int read;
            while ((read = inflate.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (output.Length + read > MaxBytes)
                    return null;
                output.Write(buffer, 0, read);
            }
            return output.ToArray();
        }
        catch (Exception ex) when (ex is FormatException or InvalidDataException or UriFormatException)
        {
            return null;
        }
    }
}
