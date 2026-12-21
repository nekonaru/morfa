// Autodesk 3DS (binary chunk format): one mesh per object with vertices, UVs, faces and material groups.
// Only the geometry chunks are read (a 3DS can hold cameras, lights and keyframes too); Z up becomes the model's Y up.
// Chunks are bounded before reading, so a damaged length cannot allocate or loop forever.

using System.Buffers.Binary;
using System.Numerics;

namespace Morfa.Converters.Models3D;

internal static class ThreeDsFormat
{
    /// <summary>Largest 3DS file read, in bytes.</summary>
    public const int MaxBytes = 512 * 1024 * 1024;

    private const ushort Main = 0x4D4D;
    private const ushort Editor = 0x3D3D;
    private const ushort Object = 0x4000;
    private const ushort TriangleMesh = 0x4100;
    private const ushort Vertices = 0x4110;
    private const ushort Faces = 0x4120;
    private const ushort FaceMaterials = 0x4130;
    private const ushort TexCoords = 0x4140;

    public static Model3D Read(string path, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length > MaxBytes)
            throw new InvalidDataException("The 3DS file is too large.");
        if (bytes.Length < 6 || BinaryPrimitives.ReadUInt16LittleEndian(bytes) != Main)
            throw new InvalidDataException("This is not a 3DS model (it doesn't start with a 0x4D4D chunk).");
        var model = new Model3D();
        Walk(bytes, 0, bytes.Length, model, cancellationToken);
        progress?.Report(1);
        model.Validate();
        return model;
    }

    private static void Walk(byte[] bytes, int start, int end, Model3D model, CancellationToken cancellationToken)
    {
        var at = start;
        while (at + 6 <= end)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var id = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at));
            var length = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at + 2));
            if (length < 6 || at + length > end)
                return; // a damaged chunk ends this level; what was read is kept
            var body = at + 6;
            var bodyEnd = at + length;
            switch (id)
            {
                case Object:
                    // The object's name is a NUL-terminated string, then its chunks.
                    var nameEnd = Array.IndexOf(bytes, (byte)0, body, bodyEnd - body);
                    var name = nameEnd > body ? System.Text.Encoding.ASCII.GetString(bytes, body, nameEnd - body).Trim() : "";
                    ReadObject(bytes, nameEnd + 1, bodyEnd, name, model, cancellationToken);
                    break;
                case Main or Editor:
                    Walk(bytes, body, bodyEnd, model, cancellationToken);
                    break;
            }
            at += length;
        }
    }

    private static void ReadObject(byte[] bytes, int start, int end, string name, Model3D model, CancellationToken cancellationToken)
    {
        var at = start;
        while (at + 6 <= end)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var id = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at));
            var length = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at + 2));
            if (length < 6 || at + length > end)
                return;
            if (id == TriangleMesh)
                ReadMesh(bytes, at + 6, at + length, name, model, cancellationToken);
            at += length;
        }
    }

    private static void ReadMesh(byte[] bytes, int start, int end, string name, Model3D model, CancellationToken cancellationToken)
    {
        var positions = new List<Vector3>();
        var uvs = new List<Vector2>();
        var faces = new List<(int A, int B, int C, int Material)>();
        var materialAt = new Dictionary<int, int>();
        var at = start;
        while (at + 6 <= end)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var id = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at));
            var length = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at + 2));
            if (length < 6 || at + length > end)
                break;
            var body = at + 6;
            var bodyEnd = at + length;
            switch (id)
            {
                case Vertices when body + 2 <= bodyEnd:
                    var count = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(body));
                    body += 2;
                    for (var i = 0; i < count && body + 12 <= bodyEnd; i++, body += 12)
                    {
                        // 3DS is Z up; the model is Y up.
                        var x = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(body));
                        var y = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(body + 4));
                        var z = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(body + 8));
                        positions.Add(new Vector3(x, z, -y));
                    }
                    break;
                case TexCoords when body + 2 <= bodyEnd:
                    var uvCount = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(body));
                    body += 2;
                    for (var i = 0; i < uvCount && body + 8 <= bodyEnd; i++, body += 8)
                        uvs.Add(new Vector2(
                            BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(body)),
                            // 3DS has the origin at the top left.
                            1 - BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(body + 4))));
                    break;
                case Faces when body + 2 <= bodyEnd:
                    var faceCount = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(body));
                    body += 2;
                    var facesStart = faces.Count;
                    for (var i = 0; i < faceCount && body + 8 <= bodyEnd; i++, body += 8)
                        faces.Add((BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(body)),
                            BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(body + 2)),
                            BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(body + 4)), -1));
                    // Material groups are chunks inside the faces chunk, after the list.
                    var nested = body + faceCount * 8;
                    while (nested + 6 <= bodyEnd)
                    {
                        var nestedId = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(nested));
                        var nestedLength = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(nested + 2));
                        if (nestedLength < 6 || nested + nestedLength > bodyEnd)
                            break;
                        if (nestedId == FaceMaterials)
                            ReadFaceMaterials(bytes, nested + 6, nested + nestedLength, faces, facesStart, model);
                        nested += nestedLength;
                    }
                    break;
            }
            at += length;
        }
        if (faces.Count == 0)
            return;
        var part = new MeshPart { Name = name.Length > 0 ? name : "Object" };
        if (uvs.Count == positions.Count && uvs.Count > 0)
            part.TexCoords = [];
        var index = new Dictionary<(int, int), int>();
        foreach (var face in faces)
        {
            if (face.A >= positions.Count || face.B >= positions.Count || face.C >= positions.Count)
                continue;
            if (part.Material < 0)
                part.Material = face.Material;
            foreach (var vertex in new[] { face.A, face.B, face.C })
            {
                var key = (vertex, face.Material);
                if (!index.TryGetValue(key, out var written))
                {
                    written = part.AddVertex(positions[vertex], normal: null,
                        uv: vertex < uvs.Count ? uvs[vertex] : null);
                    index[key] = written;
                }
                part.Indices.Add(written);
            }
        }
        if (part.TriangleCount > 0)
            model.Parts.Add(part);
    }

    private static void ReadFaceMaterials(byte[] bytes, int start, int end, List<(int A, int B, int C, int Material)> faces, int first, Model3D model)
    {
        var material = ReadMaterial(bytes, start, end, model);
        var nameEnd = Array.IndexOf(bytes, (byte)0, start, end - start);
        var countAt = nameEnd + 1;
        if (nameEnd < 0 || countAt + 2 > end)
            return;
        var covered = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(countAt));
        for (var i = 0; i < covered && countAt + 4 + i * 2 <= end; i++)
        {
            var face = first + BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(countAt + 2 + i * 2));
            if (face >= 0 && face < faces.Count)
                faces[face] = faces[face] with { Material = material };
        }
    }

    private static int ReadMaterial(byte[] bytes, int start, int end, Model3D model)
    {
        var nameEnd = Array.IndexOf(bytes, (byte)0, start, end - start);
        var name = nameEnd > start ? System.Text.Encoding.ASCII.GetString(bytes, start, nameEnd - start).Trim() : "";
        var existing = model.Materials.FindIndex(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (existing >= 0)
            return existing;
        model.Materials.Add(new Material3D { Name = name });
        return model.Materials.Count - 1;
    }
}
