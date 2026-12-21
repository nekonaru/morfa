// XMind mind maps (.xmind): a ZIP with content.json (XMind 2020 and later) or content.xml (before), both read into
// one topic tree (title, notes, children). Sheets become pages when drawn. The archive is never trusted: entries are
// bounded and the JSON tree depth and node count are capped.

using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace Morfa.Converters.Vector.XMind;

/// <summary>One topic: its title and its child topics in order.</summary>
internal sealed record XMindTopic(string Title, IReadOnlyList<XMindTopic> Children);

/// <summary>One sheet of a workbook: its title and its root topic.</summary>
internal sealed record XMindSheet(string Title, XMindTopic Root);

internal static class XMindFile
{
    /// <summary>Largest entry read from the archive, in bytes.</summary>
    public const int MaxEntryBytes = 256 * 1024 * 1024;

    /// <summary>Deepest topic tree and most topics read.</summary>
    public const int MaxDepth = 256;
    public const int MaxTopics = 200_000;

    public static IReadOnlyList<XMindSheet> Read(string path, CancellationToken cancellationToken)
    {
        using var zip = ZipFile.OpenRead(path);
        var json = zip.GetEntry("content.json");
        var xml = zip.GetEntry("content.xml");
        if (json is not null)
            return ReadJson(ReadEntry(json), cancellationToken);
        if (xml is not null)
            return ReadXml(ReadEntry(xml), cancellationToken);
        throw new InvalidDataException("This XMind file has no content (no content.json or content.xml inside).");
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry)
    {
        if (entry.Length > MaxEntryBytes)
            throw new InvalidDataException("The XMind content is too large.");
        using var stream = entry.Open();
        using var memory = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (memory.Length + read > MaxEntryBytes)
                throw new InvalidDataException("The XMind content is too large.");
            memory.Write(buffer, 0, read);
        }
        return memory.ToArray();
    }

    private static List<XMindSheet> ReadJson(byte[] bytes, CancellationToken cancellationToken)
    {
        using var document = JsonDocument.Parse(bytes);
        var sheets = new List<XMindSheet>();
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("The XMind content.json is not a list of sheets.");
        foreach (var sheet in document.RootElement.EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var title = sheet.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()! : "Sheet";
            if (!sheet.TryGetProperty("rootTopic", out var root) || root.ValueKind != JsonValueKind.Object)
                continue;
            var count = 0;
            sheets.Add(new XMindSheet(title, Topic(root, 0, ref count, cancellationToken)));
        }
        if (sheets.Count == 0)
            throw new InvalidDataException("The XMind file has no topics.");
        return sheets;
    }

    private static XMindTopic Topic(JsonElement element, int depth, ref int count, CancellationToken cancellationToken)
    {
        if (depth > MaxDepth)
            throw new InvalidDataException("The XMind map nests too deeply.");
        if (++count > MaxTopics)
            throw new InvalidDataException("The XMind map has more topics than Morfa can hold.");
        if ((count & 0xFFF) == 0)
            cancellationToken.ThrowIfCancellationRequested();
        var title = element.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()! : "";
        var children = new List<XMindTopic>();
        if (element.TryGetProperty("children", out var childObject) && childObject.ValueKind == JsonValueKind.Object)
        {
            foreach (var group in childObject.EnumerateObject())
            {
                if (group.Value.ValueKind != JsonValueKind.Array)
                    continue;
                foreach (var child in group.Value.EnumerateArray())
                {
                    if (child.ValueKind == JsonValueKind.Object)
                        children.Add(Topic(child, depth + 1, ref count, cancellationToken));
                }
            }
        }
        return new XMindTopic(title, children);
    }

    private static List<XMindSheet> ReadXml(byte[] bytes, CancellationToken cancellationToken)
    {
        XDocument document;
        using (var stream = new MemoryStream(bytes))
        {
            var settings = new System.Xml.XmlReaderSettings
            {
                DtdProcessing = System.Xml.DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaxEntryBytes,
            };
            using var reader = System.Xml.XmlReader.Create(stream, settings);
            document = XDocument.Load(reader);
        }
        var sheets = new List<XMindSheet>();
        var count = 0;
        foreach (var sheet in document.Descendants().Where(e => e.Name.LocalName == "sheet"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var title = sheet.Elements().FirstOrDefault(e => e.Name.LocalName == "title")?.Value ?? "Sheet";
            if (sheet.Elements().FirstOrDefault(e => e.Name.LocalName == "topic") is not { } root)
                continue;
            sheets.Add(new XMindSheet(title, XmlTopic(root, 0, ref count)));
        }
        if (sheets.Count == 0)
            throw new InvalidDataException("The XMind file has no topics.");
        return sheets;
    }

    private static XMindTopic XmlTopic(XElement element, int depth, ref int count)
    {
        if (depth > MaxDepth)
            throw new InvalidDataException("The XMind map nests too deeply.");
        if (++count > MaxTopics)
            throw new InvalidDataException("The XMind map has more topics than Morfa can hold.");
        var title = element.Elements().FirstOrDefault(e => e.Name.LocalName == "title")?.Value ?? "";
        // <children><topics type="attached"><topic> ... </topic></topics></children>
        var children = new List<XMindTopic>();
        foreach (var topics in element.Elements().Where(e => e.Name.LocalName == "children")
                     .SelectMany(childrenElement => childrenElement.Elements().Where(e => e.Name.LocalName == "topics")))
        {
            foreach (var child in topics.Elements().Where(e => e.Name.LocalName == "topic"))
                children.Add(XmlTopic(child, depth + 1, ref count));
        }
        return new XMindTopic(title, children);
    }
}
