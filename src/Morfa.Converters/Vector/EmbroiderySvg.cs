// The SVG of an embroidery design, shared by the DST, JEF and PES readers: each thread's stitched runs as lines, one
// colour per thread, at the design's real size in millimetres.

using System.Globalization;
using System.Text;

namespace Morfa.Converters.Vector;

internal static class EmbroiderySvg
{
    /// <summary>Fallback thread colours, cycled, for designs whose chart has no colour for a thread.</summary>
    private static readonly string[] Palette =
        ["#1D3557", "#E63946", "#2A9D8F", "#F4A261", "#6A4C93", "#264653", "#E9C46A", "#8D99AE"];

    public static string Fallback(int thread) => Palette[thread % Palette.Length];

    /// <summary>
    /// The design as SVG at its real size. <paramref name="threads"/> are the stitched runs of each thread as (x, y)
    /// in 0.1 mm with Y up, and <paramref name="colorOf"/> gives the colour of thread <c>t</c>.
    /// </summary>
    public static string Write(IReadOnlyList<List<List<(int X, int Y)>>> threads, Func<int, string> colorOf)
    {
        var points = threads.SelectMany(t => t).SelectMany(r => r).ToList();
        if (points.Count == 0)
            throw new InvalidDataException("The embroidery design has no stitches.");
        const int margin = 20; // 2 mm around the design
        int minX = points.Min(p => p.X) - margin, maxX = points.Max(p => p.X) + margin;
        int minY = points.Min(p => p.Y) - margin, maxY = points.Max(p => p.Y) + margin;
        int width = maxX - minX, height = maxY - minY;
        string Mm(int tenths) => (tenths / 10.0).ToString("0.#", CultureInfo.InvariantCulture);

        var svg = new StringBuilder();
        svg.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{Mm(width)}mm\" height=\"{Mm(height)}mm\" viewBox=\"0 0 {width} {height}\">");
        svg.Append($"<rect width=\"{width}\" height=\"{height}\" fill=\"#FFFFFF\"/>");
        for (var t = 0; t < threads.Count; t++)
        {
            // A thread about 0.4 mm thick; Y flipped, the designs count it upwards.
            svg.Append($"<g fill=\"none\" stroke=\"{colorOf(t)}\" stroke-width=\"4\" stroke-linecap=\"round\" stroke-linejoin=\"round\">");
            foreach (var run in threads[t])
                svg.Append("<polyline points=\"").AppendJoin(' ', run.Select(p => $"{p.X - minX},{maxY - p.Y}")).Append("\"/>");
            svg.Append("</g>");
        }
        return svg.Append("</svg>").ToString();
    }
}
