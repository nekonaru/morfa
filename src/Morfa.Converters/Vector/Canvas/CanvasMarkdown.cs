// Obsidian Canvas (JSON Canvas) to Markdown: nodes in file order, groups as headings, text as text, files and links
// as links. The board's layout (positions, edges) has no place in Markdown, so it is left out.

using System.Text;
using System.Text.Json;

namespace Morfa.Converters.Vector.Canvas;

internal static class CanvasMarkdown
{
    /// <summary>Largest canvas file read, in bytes.</summary>
    public const int MaxBytes = 64 * 1024 * 1024;

    public static string Write(string path, string title)
    {
        var info = new FileInfo(path);
        if (info.Length > MaxBytes)
            throw new InvalidDataException("The canvas is too large.");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("nodes", out var nodes)
            || nodes.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("This is not a JSON Canvas file: it has no nodes.");

        var text = new StringBuilder();
        text.Append("# ").Append(title).Append("\n\n");
        var count = 0;
        foreach (var node in nodes.EnumerateArray())
        {
            if (node.ValueKind != JsonValueKind.Object)
                continue;
            var type = String(node, "type") ?? "";
            switch (type)
            {
                case "group":
                    var label = String(node, "label");
                    if (!string.IsNullOrWhiteSpace(label))
                        text.Append("## ").Append(label).Append("\n\n");
                    break;
                case "text":
                    var body = String(node, "text");
                    if (!string.IsNullOrWhiteSpace(body))
                        text.Append(body.TrimEnd()).Append("\n\n");
                    break;
                case "file":
                    var file = String(node, "file");
                    if (!string.IsNullOrWhiteSpace(file))
                        text.Append("[").Append(Path.GetFileName(file)).Append("](").Append(file.Replace(' ', '%')).Append(")\n\n");
                    break;
                case "link":
                    var url = String(node, "url");
                    if (!string.IsNullOrWhiteSpace(url))
                        text.Append("[").Append(url).Append("](").Append(url).Append(")\n\n");
                    break;
            }
            count++;
        }
        if (count == 0)
            throw new InvalidDataException("The canvas has no nodes to write.");
        return text.ToString().TrimEnd() + "\n";
    }

    private static string? String(JsonElement node, string name) =>
        node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
