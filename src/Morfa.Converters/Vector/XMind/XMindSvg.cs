// Draws a XMind sheet as an SVG mind map growing to the right: the root on the left, every child a column further,
// each node a rounded box with its title, linked by curves. The layout is computed first (subtree heights), then the
// boxes are placed so a parent is centred on its children.

using System.Globalization;
using System.Text;

namespace Morfa.Converters.Vector.XMind;

internal static class XMindSvg
{
    private const float NodeHeight = 30;
    private const float RowGap = 12;
    private const float ColumnGap = 52;
    private const float Padding = 30;
    private const float CharacterWidth = 7.4f;
    private const float TextPadding = 16;
    private const float FontSize = 13;

    /// <summary>Box colour by depth, cycling.</summary>
    private static readonly string[] Colours =
        ["#1D3557", "#2A9D8F", "#E76F51", "#6A4C93", "#457B9D", "#8D99AE"];

    private static readonly string[] Fills =
        ["#E8EEF6", "#E3F2EF", "#FDEDE7", "#EFEAF6", "#E8F0F5", "#F0F1F3"];

    public static string Render(XMindSheet sheet)
    {
        var nodes = new List<(float X, float Y, float Width, string Title, int Depth)>();
        var links = new List<(float X1, float Y1, float X2, float Y2)>();
        Place(sheet.Root, Padding, Padding, 0, nodes, links);

        var right = nodes.Count == 0 ? Padding : nodes.Max(n => n.X + n.Width) + Padding;
        var bottom = Height(sheet.Root) + 2 * Padding;
        string N(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);

        var svg = new StringBuilder();
        svg.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{N(right)}\" height=\"{N(bottom)}\" viewBox=\"0 0 {N(right)} {N(bottom)}\">");
        svg.Append($"<rect width=\"{N(right)}\" height=\"{N(bottom)}\" fill=\"#FFFFFF\"/>");
        foreach (var (x1, y1, x2, y2) in links)
            svg.Append($"<path d=\"M {N(x1)} {N(y1)} C {N(x1 + 24)} {N(y1)}, {N(x2 - 24)} {N(y2)}, {N(x2)} {N(y2)}\" fill=\"none\" stroke=\"#B8BEC7\" stroke-width=\"1.6\"/>");
        foreach (var (x, y, width, title, depth) in nodes)
        {
            var stroke = Colours[depth % Colours.Length];
            var fill = Fills[depth % Fills.Length];
            svg.Append($"<rect x=\"{N(x)}\" y=\"{N(y)}\" width=\"{N(width)}\" height=\"{N(NodeHeight)}\" rx=\"8\" fill=\"{fill}\" stroke=\"{stroke}\" stroke-width=\"1.4\"/>");
            svg.Append($"<text x=\"{N(x + width / 2)}\" y=\"{N(y + NodeHeight / 2 + FontSize / 3)} text-anchor=\"middle\" font-family=\"Segoe UI, sans-serif\" font-size=\"{N(FontSize)}\" fill=\"{stroke}\">");
            svg.Append(Escape(title)).Append("</text>");
        }
        return svg.Append("</svg>").ToString();
    }

    /// <summary>Height of a topic's whole subtree, children stacked.</summary>
    private static float Height(XMindTopic topic) =>
        topic.Children.Count == 0
            ? NodeHeight
            : Math.Max(NodeHeight, topic.Children.Sum(Height) + RowGap * (topic.Children.Count - 1));

    private static void Place(XMindTopic topic, float x, float top, int depth,
        List<(float X, float Y, float Width, string Title, int Depth)> nodes,
        List<(float X1, float Y1, float X2, float Y2)> links)
    {
        var width = Math.Max(NodeHeight, topic.Title.Length * CharacterWidth + 2 * TextPadding);
        var height = Height(topic);
        var y = top + (height - NodeHeight) / 2;
        nodes.Add((x, y, width, topic.Title, depth));

        var childX = x + width + ColumnGap;
        var childrenHeight = topic.Children.Sum(Height) + RowGap * Math.Max(0, topic.Children.Count - 1);
        var childTop = top + (height - childrenHeight) / 2;
        foreach (var child in topic.Children)
        {
            var childHeight = Height(child);
            var childY = childTop + (childHeight - NodeHeight) / 2;
            links.Add((x + width, y + NodeHeight / 2, childX, childY + NodeHeight / 2));
            Place(child, childX, childTop, depth + 1, nodes, links);
            childTop += childHeight + RowGap;
        }
    }

    private static string Escape(string text) => System.Security.SecurityElement.Escape(text) ?? "";
}
