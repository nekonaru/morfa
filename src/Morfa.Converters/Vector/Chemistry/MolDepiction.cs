// 2D depiction of a MOL molecule: bonds as lines (double, triple, wedge, hash, dashed aromatic) and atom labels
// for everything but plain carbons, drawn on SkiaSharp.

using System.Globalization;
using SkiaSharp;

namespace Morfa.Converters.Vector.Chemistry;

internal static class MolDepiction
{
    private const int Padding = 36;
    private const float BondLength = 40;
    private const int MaxSide = 4096;

    /// <summary>Bonds of a ring: each atom of a bond that lies on a cycle.</summary>
    private static HashSet<(int, int)> RingBonds(MolMolecule molecule)
    {
        // A bond is in a ring when both its ends reach each other without it (BFS over few atoms is enough here).
        var neighbours = new List<int>[molecule.Atoms.Count];
        for (var i = 0; i < neighbours.Length; i++)
            neighbours[i] = [];
        foreach (var bond in molecule.Bonds)
        {
            neighbours[bond.From].Add(bond.To);
            neighbours[bond.To].Add(bond.From);
        }
        var ring = new HashSet<(int, int)>();
        foreach (var bond in molecule.Bonds)
        {
            var seen = new HashSet<int> { bond.From };
            var queue = new Queue<int>();
            queue.Enqueue(bond.From);
            var found = false;
            while (queue.Count > 0 && !found)
            {
                var at = queue.Dequeue();
                foreach (var next in neighbours[at])
                {
                    if ((at == bond.From && next == bond.To) || (at == bond.To && next == bond.From))
                        continue;
                    if (next == bond.To)
                    {
                        found = true;
                        break;
                    }
                    if (seen.Add(next))
                        queue.Enqueue(next);
                }
            }
            if (found)
            {
                ring.Add((bond.From, bond.To));
                ring.Add((bond.To, bond.From));
            }
        }
        return ring;
    }

    public static SKBitmap Draw(MolMolecule molecule)
    {
        if (molecule.Atoms.Count == 0)
            throw new InvalidDataException("The MOL file has no atoms.");
        var minX = molecule.Atoms.Min(a => a.X);
        var maxX = molecule.Atoms.Max(a => a.X);
        var minY = molecule.Atoms.Min(a => a.Y);
        var maxY = molecule.Atoms.Max(a => a.Y);
        var lengths = molecule.Bonds
            .Select(b => Math.Sqrt(Math.Pow(molecule.Atoms[b.From].X - molecule.Atoms[b.To].X, 2)
                + Math.Pow(molecule.Atoms[b.From].Y - molecule.Atoms[b.To].Y, 2)))
            .Where(l => l > 1e-6)
            .Order()
            .ToList();
        var typical = lengths.Count > 0 ? lengths[lengths.Count / 2] : 1;
        var scale = BondLength / Math.Max(typical, 1e-6);
        var width = (int)Math.Ceiling((maxX - minX) * scale) + 2 * Padding;
        var height = (int)Math.Ceiling((maxY - minY) * scale) + 2 * Padding;
        width = Math.Clamp(width, 1, MaxSide);
        height = Math.Clamp(height, 1, MaxSide);

        var bitmap = new SKBitmap(new SKImageInfo(width, height));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        using var line = new SKPaint { Color = SKColors.Black, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.6f };
        using var text = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        using var font = new SKFont(SKTypeface.Default, 15);
        using var wedge = new SKPaint { Color = SKColors.Black, IsAntialias = true, Style = SKPaintStyle.Fill };

        SKPoint Point(int atom) => new((float)((molecule.Atoms[atom].X - minX) * scale + Padding),
            (float)((maxY - molecule.Atoms[atom].Y) * scale + Padding));

        var centroid = new SKPoint(
            (float)((molecule.Atoms.Average(a => a.X) - minX) * scale + Padding),
            (float)((maxY - molecule.Atoms.Average(a => a.Y)) * scale + Padding));
        static SKPoint Add(SKPoint p, SKPoint q) => new(p.X + q.X, p.Y + q.Y);
        static SKPoint Sub(SKPoint p, SKPoint q) => new(p.X - q.X, p.Y - q.Y);
        static SKPoint Scale(SKPoint p, float f) => new(p.X * f, p.Y * f);

        var ring = RingBonds(molecule);
        foreach (var bond in molecule.Bonds)
        {
            var a = Point(bond.From);
            var b = Point(bond.To);
            var direction = new SKPoint(b.X - a.X, b.Y - a.Y);
            var length = direction.Length;
            if (length < 0.01f)
                continue;
            var unit = new SKPoint(direction.X / length, direction.Y / length);
            var normal = new SKPoint(-unit.Y, unit.X);
            switch (bond.Type)
            {
                case MolBondType.Double:
                    if (ring.Contains((bond.From, bond.To)))
                    {
                        // Inner line on the ring side, shortened.
                        var centre = new SKPoint((a.X + b.X) / 2, (a.Y + b.Y) / 2);
                        var towardsCentre = new SKPoint(centroid.X - centre.X, centroid.Y - centre.Y);
                        var side = towardsCentre.X * normal.X + towardsCentre.Y * normal.Y >= 0 ? 1 : -1;
                        var offset = new SKPoint(normal.X * side * 5, normal.Y * side * 5);
                        canvas.DrawLine(Add(a, offset), Add(b, offset), line);
                        canvas.DrawLine(a, b, line);
                    }
                    else
                    {
                        var offset = new SKPoint(normal.X * 3, normal.Y * 3);
                        canvas.DrawLine(Add(a, offset), Add(b, offset), line);
                        canvas.DrawLine(Sub(a, offset), Sub(b, offset), line);
                    }
                    break;
                case MolBondType.Triple:
                    canvas.DrawLine(a, b, line);
                    canvas.DrawLine(Add(a, Scale(normal, 4)), Add(b, Scale(normal, 4)), line);
                    canvas.DrawLine(Sub(a, Scale(normal, 4)), Sub(b, Scale(normal, 4)), line);
                    break;
                case MolBondType.Aromatic:
                    canvas.DrawLine(a, b, line);
                    for (var t = 0.15f; t < 0.9f; t += 0.2f)
                    {
                        var start = Add(Add(a, Scale(direction, t)), Scale(normal, 4));
                        var end = Add(Add(a, Scale(direction, t + 0.1f)), Scale(normal, 4));
                        canvas.DrawLine(start, end, line);
                    }
                    break;
                case MolBondType.Single when bond.Stereo == MolBondStereo.Up:
                    using (var builder = new SKPathBuilder())
                    {
                        builder.MoveTo(a);
                        builder.LineTo(Add(b, Scale(normal, 5)));
                        builder.LineTo(Sub(b, Scale(normal, 5)));
                        builder.Close();
                        using var triangle = builder.Detach();
                        canvas.DrawPath(triangle, wedge);
                    }
                    break;
                case MolBondType.Single when bond.Stereo == MolBondStereo.Down:
                    for (var t = 0.1f; t < 1f; t += 0.12f)
                    {
                        var at = Add(a, Scale(direction, t));
                        var halfWidth = 5 * t;
                        canvas.DrawLine(Add(at, Scale(normal, halfWidth)), Sub(at, Scale(normal, halfWidth)), line);
                    }
                    break;
                default:
                    canvas.DrawLine(a, b, line);
                    break;
            }
        }

        for (var i = 0; i < molecule.Atoms.Count; i++)
        {
            var atom = molecule.Atoms[i];
            var label = Label(atom, molecule.Bonds.Count(b => b.From == i || b.To == i));
            if (label.Length == 0)
                continue;
            var point = Point(i);
            var size = font.MeasureText(label, out var bounds);
            canvas.DrawText(label, point.X - size / 2, point.Y + (bounds.Bottom - bounds.Top) / 2 - bounds.Bottom, SKTextAlign.Left, font, text);
        }
        return bitmap;
    }

    /// <summary>The atom's text: carbon is unlabelled unless charged, isotopic or isolated; others carry implicit H.</summary>
    private static string Label(MolAtom atom, int bonds)
    {
        var hydrogen = atom.Symbol == "C" ? 0 : Math.Max(0, (atom.Symbol switch
        {
            "N" => 3,
            "O" => 2,
            "S" => 2,
            "P" => 3,
            "B" => 3,
            "F" or "Cl" or "Br" or "I" => 1,
            _ => 0,
        } + atom.Charge) - bonds);
        var core = atom.Symbol + (hydrogen == 1 ? "H" : hydrogen > 1 ? $"H{hydrogen}" : "");
        if (atom.Symbol == "C" && atom.Charge == 0 && atom.Isotope == 0 && bonds > 0)
            return "";
        var isotope = atom.Isotope > 0 ? atom.Isotope.ToString(CultureInfo.InvariantCulture) : "";
        var charge = atom.Charge switch { 1 => "+", -1 => "-", > 1 => $"{atom.Charge}+", < -1 => $"{-atom.Charge}-", _ => "" };
        return isotope + core + charge;
    }
}
