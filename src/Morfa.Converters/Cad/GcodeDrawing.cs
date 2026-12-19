// G-code of 3D printers and CNC machines as a top-view toolpath (SVG): the moves of the XY plane as polylines.
// Only motion is read: G0/G1 lines and arcs, G2/G3, the G17/18/19 plane (XY is drawn), G20/G21 units and G90/G91
// absolute/relative. When the program extrudes (E), only moves that extrude are drawn (the print); without E (a CNC
// job) every feed move is. Comments (; and parentheses), M codes and unknown words are ignored. Coordinates are
// checked to be finite and bounded before use.

using System.Globalization;
using System.Text;

namespace Morfa.Converters.Cad;

internal static class GcodeDrawing
{
    /// <summary>Largest G-code file read, in bytes.</summary>
    public const int MaxBytes = 256 * 1024 * 1024;

    /// <summary>Most lines read; a large print has millions.</summary>
    public const int MaxLines = 20_000_000;

    /// <summary>A coordinate beyond this many millimetres is a damaged file, not a toolpath.</summary>
    public const double MaxCoordinate = 1_000_000;

    public static string ToSvg(string path, CancellationToken cancellationToken)
    {
        var info = new FileInfo(path);
        if (info.Length > MaxBytes)
            throw new InvalidDataException("The G-code file is too large.");
        var moves = new List<(List<(double X, double Y)> Points, bool Extruding, bool Rapid)>();
        double x = 0, y = 0, z = 0, e = 0;
        var absolute = true;
        var scale = 1.0; // to millimetres
        var plane = 17;
        var lineCount = 0;

        foreach (var raw in File.ReadLines(path))
        {
            if (++lineCount > MaxLines)
                throw new InvalidDataException("The G-code file has more lines than Morfa can hold.");
            if ((lineCount & 0xFFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            var line = Strip(raw);
            if (line.Length == 0)
                continue;
            var words = Words(line);
            if (words.Count == 0)
                continue;
            var command = words[0];
            foreach (var word in words)
            {
                switch (word)
                {
                    case "G20": scale = 25.4; break;
                    case "G21": scale = 1; break;
                    case "G90": absolute = true; break;
                    case "G91": absolute = false; break;
                    case "G17" or "G18" or "G19": plane = int.Parse(word[1..], CultureInfo.InvariantCulture); break;
                }
            }
            if (command is not ("G0" or "G00" or "G1" or "G01" or "G2" or "G02" or "G3" or "G03"))
                continue;
            var values = new Dictionary<char, double>();
            foreach (var word in words)
            {
                if (word[0] is 'X' or 'Y' or 'Z' or 'E' or 'I' or 'J' or 'R'
                    && double.TryParse(word[1..], NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                    && double.IsFinite(value))
                    values[word[0]] = value;
            }
            var targetX = values.TryGetValue('X', out var nx) ? (absolute ? nx : x + nx) : x;
            var targetY = values.TryGetValue('Y', out var ny) ? (absolute ? ny : y + ny) : y;
            var targetZ = values.TryGetValue('Z', out var nz) ? (absolute ? nz : z + nz) : z;
            var targetE = values.TryGetValue('E', out var ne) ? (absolute ? ne : e + ne) : e;
            if (Math.Abs(targetX) > MaxCoordinate || Math.Abs(targetY) > MaxCoordinate || Math.Abs(targetZ) > MaxCoordinate)
                throw new InvalidDataException("The G-code has a coordinate no machine could reach; the file is damaged.");

            var extruding = targetE > e;
            var rapid = command is "G0" or "G00";
            if (command is "G2" or "G02" or "G3" or "G03" && plane == 17)
            {
                var centreX = values.TryGetValue('I', out var i) ? x + i : x;
                var centreY = values.TryGetValue('J', out var j) ? y + j : y;
                var arc = Arc(x, y, targetX, targetY, centreX, centreY, command is "G2" or "G02");
                if (arc.Count > 1)
                    moves.Add((arc, extruding, rapid));
            }
            else if (targetX != x || targetY != y)
            {
                moves.Add(([(x, y), (targetX, targetY)], extruding, rapid));
            }
            x = targetX;
            y = targetY;
            z = targetZ;
            e = targetE;
        }

        // A file that extrudes draws only what it prints (the travel between is left out); a CNC file (no E at all)
        // draws every feed move, its rapid positioning left out.
        var hasExtrusion = moves.Any(move => move.Extruding);
        var runs = new List<List<(double X, double Y)>>();
        List<(double X, double Y)>? run = null;
        foreach (var move in moves)
        {
            var draw = hasExtrusion ? move.Extruding : !move.Rapid;
            if (!draw)
            {
                if (run is { Count: > 1 })
                    runs.Add(run);
                run = null;
                continue;
            }
            run ??= [move.Points[0]];
            foreach (var point in move.Points.Skip(1))
            {
                if (run[^1] != point)
                    run.Add(point);
            }
        }
        if (run is { Count: > 1 })
            runs.Add(run);
        if (runs.Count == 0)
            throw new InvalidDataException("The G-code has no moves to draw.");
        var points = runs.SelectMany(line => line).ToList();
        return Svg(runs, points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y), scale);
    }

    private static string Svg(List<List<(double X, double Y)>> lines, double minX, double minY, double maxX, double maxY, double scale)
    {
        const double margin = 2;
        minX = minX * scale - margin; maxX = maxX * scale + margin;
        minY = minY * scale - margin; maxY = maxY * scale + margin;
        var width = Math.Max(1, maxX - minX);
        var height = Math.Max(1, maxY - minY);
        string N(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
        var svg = new StringBuilder();
        svg.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{N(width)}mm\" height=\"{N(height)}mm\" viewBox=\"0 0 {N(width)} {N(height)}\">");
        svg.Append($"<rect width=\"{N(width)}\" height=\"{N(height)}\" fill=\"#FFFFFF\"/>");
        svg.Append("<g fill=\"none\" stroke=\"#222222\" stroke-width=\"0.3\" stroke-linecap=\"round\" stroke-linejoin=\"round\">");
        foreach (var line in lines)
            svg.Append("<polyline points=\"")
                .AppendJoin(' ', line.Select(p => $"{N(p.X * scale - minX)},{N(maxY - p.Y * scale)}"))
                .Append("\"/>");
        svg.Append("</g></svg>");
        return svg.ToString();
    }

    /// <summary>Points along an arc, from (x1, y1) to (x2, y2) around (cx, cy), at most a quarter circle apart.</summary>
    private static List<(double X, double Y)> Arc(double x1, double y1, double x2, double y2, double cx, double cy, bool clockwise)
    {
        var radius = Math.Sqrt((x1 - cx) * (x1 - cx) + (y1 - cy) * (y1 - cy));
        if (radius < 1e-9 || radius > MaxCoordinate)
            return [];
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
        var steps = Math.Max(2, (int)Math.Ceiling(Math.Abs(sweep) / (Math.PI / 16)));
        var points = new List<(double X, double Y)>(steps + 1) { (x1, y1) };
        for (var step = 1; step <= steps; step++)
        {
            var angle = start + sweep * step / steps;
            points.Add((cx + radius * Math.Cos(angle), cy + radius * Math.Sin(angle)));
        }
        points[^1] = (x2, y2);
        return points;
    }

    /// <summary>The line without comments.</summary>
    private static string Strip(string line)
    {
        var cut = line.IndexOf(';');
        if (cut >= 0)
            line = line[..cut];
        var open = line.IndexOf('(');
        while (open >= 0)
        {
            var close = line.IndexOf(')', open + 1);
            if (close < 0)
                return line[..open].Trim();
            line = line[..open] + line[(close + 1)..];
            open = line.IndexOf('(');
        }
        return line.Trim();
    }

    /// <summary>The words of a line without spaces, upper-cased ("g1 x10 y2.5" -> "G1", "X10", "Y2.5").</summary>
    private static List<string> Words(string line)
    {
        var words = new List<string>();
        var at = 0;
        while (at < line.Length)
        {
            while (at < line.Length && char.IsWhiteSpace(line[at])) at++;
            if (at >= line.Length) break;
            var start = at;
            at++;
            while (at < line.Length && !char.IsWhiteSpace(line[at]) && !char.IsLetter(line[at])) at++;
            words.Add(line[start..at].ToUpperInvariant());
        }
        return words;
    }
}
