// Studiomdl data (SMD): Valve's text 3D format. Only the "triangles" section is read (positions, normals, UVs,
// grouped by material); the skeleton and animation sections are ignored, so the mesh comes out in its bind pose.
// Source's axes (X right, Y forward, Z up) become the model's Y up, and its top-left UV origin becomes bottom left.

using System.Globalization;
using System.Numerics;

namespace Morfa.Converters.Models3D;

internal static class SmdFormat
{
    /// <summary>Largest SMD file read, in bytes.</summary>
    public const int MaxBytes = 256 * 1024 * 1024;

    public static Model3D Read(string path, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var info = new FileInfo(path);
        if (info.Length > MaxBytes)
            throw new InvalidDataException("The SMD file is too large.");
        var model = new Model3D();
        var parts = new Dictionary<string, MeshPart>(StringComparer.OrdinalIgnoreCase);
        var materials = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        MeshPart? part = null;
        var corners = new List<(Vector3 Position, Vector3 Normal, Vector2 Uv)>();
        var inTriangles = false;
        var lines = File.ReadLines(path).ToArray();
        for (var number = 0; number < lines.Length; number++)
        {
            if ((number & 0x3FFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            var line = lines[number].Trim();
            if (line.Length == 0)
                continue;
            if (!inTriangles)
            {
                if (line.Equals("triangles", StringComparison.OrdinalIgnoreCase))
                    inTriangles = true;
                continue;
            }
            if (line.Equals("end", StringComparison.OrdinalIgnoreCase))
                break;
            var tokens = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 1)
            {
                // A material name: the triangles after it go into its part.
                corners.Clear();
                if (!parts.TryGetValue(tokens[0], out part))
                {
                    part = new MeshPart { Name = tokens[0], Normals = [], TexCoords = [] };
                    if (!materials.TryGetValue(tokens[0], out var material))
                    {
                        material = model.Materials.Count;
                        model.Materials.Add(new Material3D { Name = tokens[0] });
                        materials[tokens[0]] = material;
                    }
                    part.Material = material;
                    parts[tokens[0]] = part;
                    model.Parts.Add(part);
                }
                continue;
            }
            // parent x y z nx ny nz u v links...
            if (tokens.Length < 9 || part is null
                || !float.TryParse(tokens[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                || !float.TryParse(tokens[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
                || !float.TryParse(tokens[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var z)
                || !float.TryParse(tokens[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var nx)
                || !float.TryParse(tokens[5], NumberStyles.Float, CultureInfo.InvariantCulture, out var ny)
                || !float.TryParse(tokens[6], NumberStyles.Float, CultureInfo.InvariantCulture, out var nz)
                || !float.TryParse(tokens[7], NumberStyles.Float, CultureInfo.InvariantCulture, out var u)
                || !float.TryParse(tokens[8], NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                continue;
            // Source: X right, Y forward, Z up. Model: Y up.
            corners.Add((new Vector3(x, z, -y), new Vector3(nx, nz, -ny), new Vector2(u, 1 - v)));
            if (corners.Count == 3)
            {
                var indices = corners.Select(c => part.AddVertex(c.Position, c.Normal, c.Uv)).ToArray();
                part.Indices.AddRange(indices);
                corners.Clear();
            }
        }
        if (model.Parts.Count == 0)
            throw new InvalidDataException("The SMD file has no triangles section with geometry.");
        progress?.Report(1);
        model.Validate();
        return model;
    }
}
