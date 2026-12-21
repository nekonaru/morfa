// Gerber RS-274X (PCB layers) drawn as SVG: coordinate format and units, aperture definitions, draws (D01), moves
// (D02), flashes (D03), linear and circular interpolation, regions (G36/G37) and dark/clear polarity.
// Clear polarity is drawn in white over the white background, which looks right for a single layer seen flat;
// multiple layers are separate files anyway. Numbers are checked and bounded before use.

using System.Globalization;
using System.Text;

namespace Morfa.Converters.Cad;

internal static class GerberDrawing
{
    /// <summary>Largest Gerber file read, in bytes.</summary>
    public const int MaxBytes = 256 * 1024 * 1024;

    /// <summary>Most drawing commands handled.</summary>
    public const int MaxCommands = 50_000_000;

    /// <summary>Most points in one arc (a full circle is sampled in more).</summary>
    private const int MaxArcSteps = 720;

    /// <summary>Millimetres of a coordinate beyond this is a damaged file.</summary>
    private const double MaxCoordinate = 1_000_000;

    private sealed record Aperture(char Shape, double Width, double Height, int Sides, double Rotation);

    public static string ToSvg(string path, CancellationToken cancellationToken)
    {
        var info = new FileInfo(path);
        if (info.Length > MaxBytes)
            throw new InvalidDataException("The Gerber file is too large.");
        var text = File.ReadAllText(path);

        var body = new StringBuilder();
        var apertures = new Dictionary<int, Aperture>();
        Aperture? aperture = null;
        var scale = 1.0;             // to millimetres
        var decimalDigits = 4;
        double x = 0, y = 0;
        var interpolation = 1;      // G01 linear, G02 clockwise, G03 counter-clockwise
        var dark = true;
        var region = false;
        var regionContour = new StringBuilder();
        var hasRegionPoint = false;
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        var commands = 0;

        void Track(double px, double py, double grow = 0)
        {
            if (!double.IsFinite(px) || !double.IsFinite(py) || Math.Abs(px) > MaxCoordinate || Math.Abs(py) > MaxCoordinate)
                throw new InvalidDataException("The Gerber file has a coordinate no board could have; it is damaged.");
            minX = Math.Min(minX, px - grow);
            maxX = Math.Max(maxX, px + grow);
            minY = Math.Min(minY, py - grow);
            maxY = Math.Max(maxY, py + grow);
        }

        string Colour() => dark ? "#1A1A1A" : "#FFFFFF";

        void Draw(double toX, double toY, double centreX, double centreY)
        {
            var width = aperture?.Width ?? 0;
            Track(x, y, width / 2);
            Track(toX, toY, width / 2);
            if (region)
            {
                if (!hasRegionPoint)
                {
                    regionContour.Append($"M {N(x)} {N(y)} ");
                    hasRegionPoint = true;
                }
                regionContour.Append($"L {N(toX)} {N(toY)} ");
                return;
            }
            var colour = Colour();
            if (interpolation == 1)
            {
                body.Append($"<line x1=\"{N(x)}\" y1=\"{N(y)}\" x2=\"{N(toX)}\" y2=\"{N(toY)}\" stroke=\"{colour}\" stroke-width=\"{N(Math.Max(width, 0.01))}\" stroke-linecap=\"round\"/>");
            }
            else
            {
                var points = Arc(x, y, toX, toY, centreX, centreY, interpolation == 2);
                body.Append($"<polyline points=\"{string.Join(' ', points.Select(p => $"{N(p.X)},{N(p.Y)}"))}\" fill=\"none\" stroke=\"{colour}\" stroke-width=\"{N(Math.Max(width, 0.01))}\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>");
            }
        }

        void Flash()
        {
            if (aperture is not { } shape)
                return;
            Track(x, y, Math.Max(shape.Width, shape.Height) / 2);
            var colour = Colour();
            switch (shape.Shape)
            {
                case 'C':
                    body.Append($"<circle cx=\"{N(x)}\" cy=\"{N(y)}\" r=\"{N(shape.Width / 2)}\" fill=\"{colour}\"/>");
                    break;
                case 'R':
                    body.Append($"<rect x=\"{N(x - shape.Width / 2)}\" y=\"{N(y - shape.Height / 2)}\" width=\"{N(shape.Width)}\" height=\"{N(shape.Height)}\" fill=\"{colour}\"/>");
                    break;
                case 'O':
                    body.Append($"<rect x=\"{N(x - shape.Width / 2)}\" y=\"{N(y - shape.Height / 2)}\" width=\"{N(shape.Width)}\" height=\"{N(shape.Height)}\" rx=\"{N(Math.Min(shape.Width, shape.Height) / 2)}\" fill=\"{colour}\"/>");
                    break;
                case 'P':
                    var radius = shape.Width / 2;
                    var points = Enumerable.Range(0, Math.Max(3, shape.Sides)).Select(i =>
                    {
                        var angle = (shape.Rotation + i * 360.0 / Math.Max(3, shape.Sides)) * Math.PI / 180;
                        return $"{N(x + radius * Math.Cos(angle))},{N(y + radius * Math.Sin(angle))}";
                    });
                    body.Append($"<polygon points=\"{string.Join(' ', points)}\" fill=\"{colour}\"/>");
                    break;
            }
        }

        var at = 0;
        while (at < text.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (++commands > MaxCommands)
                throw new InvalidDataException("The Gerber file has more commands than Morfa can hold.");
            while (at < text.Length && char.IsWhiteSpace(text[at]))
                at++;
            if (at >= text.Length)
                break;
            if (text[at] == '%')
            {
                var close = text.IndexOf('%', at + 1);
                if (close < 0)
                    close = text.Length;
                var block = text[(at + 1)..close];
                at = close + 1;
                foreach (var parameter in block.Split('*', StringSplitOptions.RemoveEmptyEntries))
                    Extended(parameter.Trim());
                continue;
            }
            var star = text.IndexOf('*', at);
            if (star < 0)
                break;
            var command = text[at..star].Trim();
            at = star + 1;
            if (command.Length == 0)
                continue;
            Ordinary(command);
        }
        if (minX > maxX)
            throw new InvalidDataException("The Gerber file draws nothing.");

        const double margin = 2;
        minX -= margin; minY -= margin; maxX += margin; maxY += margin;
        var width = Math.Max(1, maxX - minX);
        var height = Math.Max(1, maxY - minY);
        var svg = new StringBuilder();
        svg.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{N(width)}mm\" height=\"{N(height)}mm\" viewBox=\"{N(minX)} {N(minY)} {N(width)} {N(height)}\">");
        svg.Append($"<rect x=\"{N(minX)}\" y=\"{N(minY)}\" width=\"{N(width)}\" height=\"{N(height)}\" fill=\"#FFFFFF\"/>");
        svg.Append(body);
        return svg.Append("</svg>").ToString();

        void Extended(string parameter)
        {
            if (parameter.StartsWith("FS", StringComparison.Ordinal))
            {
                // %FSLAX46Y46*%: leading zeros omitted, absolute, 4 integer and 6 decimal digits.
                var xAt = parameter.IndexOf('X');
                var yAt = parameter.IndexOf('Y');
                if (xAt > 0 && yAt > xAt)
                    decimalDigits = Digit(parameter, xAt + 2);

                static int Digit(string text, int index) =>
                    index < text.Length && char.IsAsciiDigit(text[index]) ? text[index] - '0' : 0;
            }
            else if (parameter.StartsWith("MO", StringComparison.Ordinal))
            {
                scale = parameter.Contains("IN", StringComparison.OrdinalIgnoreCase) ? 25.4 : 1.0;
            }
            else if (parameter.StartsWith("AD", StringComparison.Ordinal))
            {
                // %ADD10C,0.5*%
                var d = parameter.IndexOf('D');
                var shapeAt = d + 1;
                while (shapeAt < parameter.Length && char.IsAsciiDigit(parameter[shapeAt])) shapeAt++;
                if (shapeAt >= parameter.Length || !int.TryParse(parameter[(d + 1)..shapeAt], out var number))
                    return;
                var shape = parameter[shapeAt];
                var values = parameter[(shapeAt + 1)..].TrimStart(',')
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : 0)
                    .ToArray();
                var first = values.Length > 0 ? values[0] * scale : 0;
                var second = values.Length > 1 ? values[1] * scale : first;
                var sides = values.Length > 2 ? (int)Math.Clamp(values[2], 3, 64) : 3;
                var rotation = values.Length > 3 ? values[3] : 0;
                apertures[number] = new Aperture(shape, first, second, sides, rotation);
            }
            else if (parameter.StartsWith("LP", StringComparison.Ordinal))
            {
                dark = !parameter.Contains('C');
            }
        }

        void Ordinary(string command)
        {
            if (command.StartsWith("G04", StringComparison.Ordinal) || command.StartsWith("M02", StringComparison.Ordinal))
                return;
            double? nx = null, ny = null, ci = null, cj = null;
            int? d = null;
            var index = 0;
            while (index < command.Length)
            {
                var letter = char.ToUpperInvariant(command[index]);
                index++;
                var start = index;
                while (index < command.Length && (char.IsAsciiDigit(command[index]) || command[index] is '-' or '+' or '.')) index++;
                if (start == index)
                    continue;
                var number = double.TryParse(command[start..index], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : 0;
                switch (letter)
                {
                    case 'G':
                        switch ((int)number)
                        {
                            case 1: interpolation = 1; break;
                            case 2: interpolation = 2; break;
                            case 3: interpolation = 3; break;
                            case 36: region = true; hasRegionPoint = false; regionContour.Clear(); break;
                            case 37:
                                if (region && hasRegionPoint)
                                    body.Append($"<path d=\"{regionContour}Z\" fill=\"{(dark ? "#1A1A1A" : "#FFFFFF")}\"/>");
                                region = false;
                                hasRegionPoint = false;
                                regionContour.Clear();
                                break;
                        }
                        break;
                    case 'X': nx = number; break;
                    case 'Y': ny = number; break;
                    case 'I': ci = number; break;
                    case 'J': cj = number; break;
                    case 'D': d = (int)number; break;
                }
            }
            if (nx is not null || ny is not null)
            {
                var toX = nx is { } vx ? vx / Math.Pow(10, decimalDigits) * scale : x;
                var toY = ny is { } vy ? vy / Math.Pow(10, decimalDigits) * scale : y;
                var centreX = ci is { } ix ? x + ix / Math.Pow(10, decimalDigits) * scale : x;
                var centreY = cj is { } jy ? y + jy / Math.Pow(10, decimalDigits) * scale : y;
                switch (d ?? 1)
                {
                    case 1: Draw(toX, toY, centreX, centreY); break;
                    case 2:
                        Track(toX, toY);
                        if (region)
                            hasRegionPoint = false; // a new contour of the same region
                        break;
                    case 3: x = toX; y = toY; Flash(); break;
                }
                x = toX;
                y = toY;
            }
            else if (d is { } select && select >= 10)
            {
                aperture = apertures.GetValueOrDefault(select);
            }
            else if (d == 3)
            {
                Flash();
            }
        }
    }

    private static string N(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Points along an arc from (x1, y1) to (x2, y2) around (cx, cy).</summary>
    private static List<(double X, double Y)> Arc(double x1, double y1, double x2, double y2, double cx, double cy, bool clockwise)
    {
        var radius = Math.Sqrt((x1 - cx) * (x1 - cx) + (y1 - cy) * (y1 - cy));
        if (radius < 1e-9 || radius > MaxCoordinate)
            return [(x1, y1), (x2, y2)];
        var start = Math.Atan2(y1 - cy, x1 - cx);
        var end = Math.Atan2(y2 - cy, x2 - cx);
        var sweep = end - start;
        if (clockwise)
        {
            while (sweep >= 0) sweep -= 2 * Math.PI;
        }
        else
        {
            while (sweep <= 0) sweep += 2 * Math.PI;
        }
        var steps = Math.Clamp((int)Math.Ceiling(Math.Abs(sweep) / (Math.PI / 36)), 2, MaxArcSteps);
        var points = new List<(double X, double Y)>(steps + 1);
        for (var i = 0; i <= steps; i++)
        {
            var angle = start + sweep * i / steps;
            points.Add(i == steps ? (x2, y2) : (cx + radius * Math.Cos(angle), cy + radius * Math.Sin(angle)));
        }
        return points;
    }
}
