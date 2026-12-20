// Draws one draw.io page as SVG: vertex boxes with their labels and colours from the style, edges as lines (straight
// or orthogonal) with an arrow head, from the centre of the source box to the centre of the target box.

using System.Globalization;
using System.Text;

namespace Morfa.Converters.Vector.DrawIo;

internal static class DrawIoSvg
{
    private const float Padding = 20;
    private const float FontSize = 12;

    public static string Render(DrawIoPage page)
    {
        var vertices = page.Cells.Where(c => c.Vertex && c.Width > 0 && c.Height > 0).ToList();
        var byId = vertices.ToDictionary(c => c.Id, StringComparer.Ordinal);
        var minX = vertices.Count == 0 ? 0 : vertices.Min(v => v.X) - Padding;
        var minY = vertices.Count == 0 ? 0 : vertices.Min(v => v.Y) - Padding;
        var maxX = vertices.Count == 0 ? 200 : vertices.Max(v => v.X + v.Width) + Padding;
        var maxY = vertices.Count == 0 ? 200 : vertices.Max(v => v.Y + v.Height) + Padding;
        var width = Math.Max(1, maxX - minX);
        var height = Math.Max(1, maxY - minY);
        string N(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

        var svg = new StringBuilder();
        svg.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{N(width)}\" height=\"{N(height)}\" viewBox=\"{N(minX)} {N(minY)} {N(width)} {N(height)}\">");
        svg.Append($"<rect x=\"{N(minX)}\" y=\"{N(minY)}\" width=\"{N(width)}\" height=\"{N(height)}\" fill=\"#FFFFFF\"/>");

        // Edges first, under the boxes.
        foreach (var edge in page.Cells.Where(c => c.Edge && c.Source is not null && c.Target is not null))
        {
            if (!byId.TryGetValue(edge.Source!, out var source) || !byId.TryGetValue(edge.Target!, out var target))
                continue;
            var x1 = source.X + source.Width / 2;
            var y1 = source.Y + source.Height / 2;
            var x2 = target.X + target.Width / 2;
            var y2 = target.Y + target.Height / 2;
            var stroke = edge.StyleOf("strokeColor") ?? "#666666";
            var orthogonal = edge.StyleOf("edgeStyle") is "orthogonalEdgeStyle" or "elbowEdgeStyle";
            var path = orthogonal
                ? $"M {N(x1)} {N(y1)} L {N((x1 + x2) / 2)} {N(y1)} L {N((x1 + x2) / 2)} {N(y2)} L {N(x2)} {N(y2)}"
                : $"M {N(x1)} {N(y1)} L {N(x2)} {N(y2)}";
            svg.Append($"<path d=\"{path}\" fill=\"none\" stroke=\"{Escape(stroke)}\" stroke-width=\"1.5\"/>");
            if (edge.StyleOf("endArrow") is not "none")
                svg.Append($"<circle cx=\"{N(x2)}\" cy=\"{N(y2)}\" r=\"3\" fill=\"{Escape(stroke)}\"/>");
        }

        foreach (var vertex in vertices)
        {
            var fill = vertex.StyleOf("fillColor") ?? "#FFFFFF";
            var stroke = vertex.StyleOf("strokeColor") ?? "#000000";
            var rounded = vertex.StyleOf("rounded") == "1" ? 8 : 0;
            var dashed = vertex.StyleOf("dashed") == "1" ? " stroke-dasharray=\"4 3\"" : "";
            svg.Append($"<rect x=\"{N(vertex.X)}\" y=\"{N(vertex.Y)}\" width=\"{N(vertex.Width)}\" height=\"{N(vertex.Height)}\" rx=\"{rounded}\" fill=\"{Escape(fill)}\" stroke=\"{Escape(stroke)}\" stroke-width=\"1.3\"{dashed}/>");
            if (vertex.Label.Length == 0)
                continue;
            var textColour = vertex.StyleOf("fontColor") ?? "#111111";
            var centreX = vertex.X + vertex.Width / 2;
            var lines = Wrap(vertex.Label, Math.Max(1, vertex.Width - 10));
            var first = vertex.Y + vertex.Height / 2 - (lines.Count - 1) * FontSize * 0.62;
            for (var i = 0; i < lines.Count && i * FontSize < vertex.Height; i++)
            {
                svg.Append($"<text x=\"{N(centreX)}\" y=\"{N(first + i * FontSize * 1.24 + FontSize / 3)}\" text-anchor=\"middle\" font-family=\"Segoe UI, sans-serif\" font-size=\"{N(FontSize)}\" fill=\"{Escape(textColour)}\">");
                svg.Append(Escape(lines[i])).Append("</text>");
            }
        }
        return svg.Append("</svg>").ToString();
    }

    /// <summary>Breaks a label into lines of about <paramref name="width"/> pixels (7 per character).</summary>
    private static List<string> Wrap(string label, double width)
    {
        var lines = new List<string>();
        foreach (var paragraph in label.Replace("<br>", "\n").Replace("<br/>", "\n").Replace("&nbsp;", " ").Split('\n'))
        {
            var perLine = Math.Max(8, (int)(width / 7));
            var words = paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var line = new StringBuilder();
            foreach (var word in words)
            {
                if (line.Length > 0 && line.Length + 1 + word.Length > perLine)
                {
                    lines.Add(line.ToString());
                    line.Clear();
                }
                if (line.Length > 0)
                    line.Append(' ');
                line.Append(word.Length > perLine ? word[..perLine] : word);
            }
            lines.Add(line.ToString());
        }
        return lines;
    }

    private static string Escape(string text) => System.Security.SecurityElement.Escape(text) ?? "";
}
