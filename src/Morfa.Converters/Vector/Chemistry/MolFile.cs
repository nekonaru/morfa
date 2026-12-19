// MDL MOL (CTfile V2000) reader: 2D chemical structures.
// Reads the published V2000 connection table: 3-line header, counts line, atom block (x, y, z, element symbol,
// charge code, isotope), bond block (1-based atom indices, bond type 1-4, stereo 0/1/4/6) and the property block
// (M  CHG, M  ISO, M  END). Stops cleanly at M  END, so a single-record SDF file is accepted. V3000 files are
// refused with their own message. File size, line length, atom and bond counts are bounded before allocation.

using System.Globalization;

namespace Morfa.Converters.Vector.Chemistry;

/// <summary>Bond order from a V2000 bond block.</summary>
internal enum MolBondType
{
    Single = 1,
    Double = 2,
    Triple = 3,
    Aromatic = 4,
}

/// <summary>Bond stereochemistry code from a V2000 bond block.</summary>
internal enum MolBondStereo
{
    None = 0,
    Up = 1,
    CisTransEither = 3,
    Either = 4,
    Down = 6,
}

/// <summary>One atom in a MOL V2000 connection table. <see cref="Charge"/> and <see cref="Isotope"/> come from the atom line or M CHG / M ISO.</summary>
internal readonly record struct MolAtom(double X, double Y, double Z, string Symbol, int Charge, int Isotope);

/// <summary>One bond: zero-based atom indices, its order and stereo code.</summary>
internal readonly record struct MolBond(int From, int To, MolBondType Type, MolBondStereo Stereo);

/// <summary>A whole V2000 connection table.</summary>
internal sealed record MolMolecule(string Title, IReadOnlyList<MolAtom> Atoms, IReadOnlyList<MolBond> Bonds);

internal static class MolFile
{
    /// <summary>Largest file read, in bytes.</summary>
    public const int MaxBytes = 32 * 1024 * 1024;

    /// <summary>Most atoms and bonds read from one file.</summary>
    public const int MaxAtoms = 500_000;
    public const int MaxBonds = 1_000_000;

    /// <summary>Longest line taken into account.</summary>
    private const int MaxLine = 1024;

    public static MolMolecule Read(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists)
            throw new FileNotFoundException("The MOL file is gone.", path);
        if (info.Length > MaxBytes)
            throw new InvalidDataException("The MOL file is too large.");
        var lines = File.ReadAllLines(path);
        if (lines.Length >= 4 && lines[3].Contains("V3000", StringComparison.Ordinal))
            throw new InvalidDataException("This is a V3000 MOL file; Morfa reads V2000 only. Save it as V2000 in your editor.");
        if (lines.Length < 4)
            throw new InvalidDataException("The MOL file is damaged: it has no counts line.");
        if (lines.Any(line => line.Length > MaxLine))
            throw new InvalidDataException("The MOL file is damaged: a line is too long.");

        var title = lines[0].Trim();
        var counts = lines[3];
        var atomCount = Number(counts, 0, 3);
        var bondCount = Number(counts, 3, 3);
        if (atomCount <= 0 || atomCount > MaxAtoms || bondCount < 0 || bondCount > MaxBonds)
            throw new InvalidDataException("The MOL file is damaged: its counts line is not usable.");
        if (lines.Length < 4 + atomCount + bondCount)
            throw new InvalidDataException("The MOL file is damaged: fewer atoms or bonds than it says.");

        var atoms = new List<MolAtom>(atomCount);
        for (var i = 0; i < atomCount; i++)
        {
            var line = lines[4 + i];
            if (line.Length < 34)
                throw new InvalidDataException($"The MOL file is damaged: atom line {i + 1} is too short.");
            var x = Float(line, 0, 10);
            var y = Float(line, 10, 10);
            var z = Float(line, 20, 10);
            var symbol = line.Substring(31, 3).Trim();
            if (symbol.Length == 0)
                throw new InvalidDataException($"The MOL file is damaged: atom line {i + 1} has no element.");
            var chargeCode = line.Length > 36 ? Number(line, 36, 3) : 0;
            var charge = chargeCode switch { 1 => 3, 2 => 2, 3 => 1, 5 => -1, 6 => -2, 7 => -3, _ => 0 };
            // Normalise the element's capitalisation ("CL" -> "Cl") without a big table: first letter upper, rest lower.
            symbol = char.ToUpperInvariant(symbol[0]) + symbol[1..].ToLowerInvariant();
            atoms.Add(new MolAtom(x, y, z, symbol, charge, 0));
        }

        var bonds = new List<MolBond>(bondCount);
        for (var i = 0; i < bondCount; i++)
        {
            var line = lines[4 + atomCount + i];
            if (line.Length < 9)
                throw new InvalidDataException($"The MOL file is damaged: bond line {i + 1} is too short.");
            var from = Number(line, 0, 3) - 1;
            var to = Number(line, 3, 3) - 1;
            var type = Number(line, 6, 3);
            var stereo = line.Length > 9 ? Number(line, 9, 3) : 0;
            if (from < 0 || to < 0 || from >= atomCount || to >= atomCount || from == to)
                throw new InvalidDataException($"The MOL file is damaged: bond {i + 1} points at a missing atom.");
            bonds.Add(new MolBond(from, to, type is >= 1 and <= 4 ? (MolBondType)type : MolBondType.Single,
                Enum.IsDefined(typeof(MolBondStereo), stereo) ? (MolBondStereo)stereo : MolBondStereo.None));
        }

        // Property block: charges and isotopes written there override the atom line.
        for (var i = 4 + atomCount + bondCount; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.StartsWith("M  END", StringComparison.Ordinal))
                break;
            if (line.StartsWith("M  CHG", StringComparison.Ordinal) || line.StartsWith("M  ISO", StringComparison.Ordinal))
            {
                var pairs = Number(line, 6, 3);
                for (var p = 0; p < pairs; p++)
                {
                    var atom = Number(line, 10 + p * 8, 3) - 1;
                    var value = Number(line, 14 + p * 8, 3);
                    if (atom < 0 || atom >= atoms.Count)
                        continue;
                    if (line[3] == 'C')
                        atoms[atom] = atoms[atom] with { Charge = value };
                    else
                        atoms[atom] = atoms[atom] with { Isotope = value };
                }
            }
        }
        return new MolMolecule(title, atoms, bonds);
    }

    private static int Number(string line, int start, int length) =>
        start + length <= line.Length && int.TryParse(line.AsSpan(start, length), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0;

    private static double Float(string line, int start, int length) =>
        double.TryParse(line.AsSpan(start, Math.Min(length, line.Length - start)), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0;
}
