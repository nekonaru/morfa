// OGC GeoPackage (.gpkg) vector feature reader through SQLite: gpkg_contents names the feature tables,
// gpkg_geometry_columns the geometry column and gpkg_spatial_ref_sys the coordinate system. Geometries are the
// GeoPackage binary header (GP, version, flags, srs id, optional envelope) around standard WKB. Attribute columns
// become feature properties; other BLOB columns are left out.
// Everything is bounded: tables, features and coordinates are capped, WKB nesting is limited, and only SELECTs run.

using System.Buffers.Binary;
using Microsoft.Data.Sqlite;
using Morfa.Domain.Conversion;

namespace Morfa.Converters.Geo;

internal static class GpkgFormat
{
    /// <summary>Most features read across all tables.</summary>
    public const int MaxFeatures = 1_000_000;

    /// <summary>Most coordinate positions read.</summary>
    public const long MaxCoordinates = 20_000_000;

    /// <summary>Most tables read.</summary>
    public const int MaxTables = 1_000;

    /// <summary>Deepest WKB nesting (GeometryCollection inside Multi* inside ...).</summary>
    private const int MaxWkbDepth = 32;

    /// <summary>Coordinates read so far in this conversion (one instance per file, so parallel ones don't share it).</summary>
    private sealed class Reading
    {
        public long Coordinates;
    }

    public static GeoDataset Read(string path, CancellationToken cancellationToken)
    {
        var dataset = new GeoDataset { Name = Path.GetFileNameWithoutExtension(path) };
        var reading = new Reading();
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        try
        {
            connection.Open();
        }
        catch (SqliteException ex)
        {
            throw new InvalidDataException("This is not a GeoPackage (SQLite) file Morfa can read.", ex);
        }

        var tables = new List<(string Table, string Geometry, int Srs)>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT c.table_name, g.column_name, c.srs_id
                FROM gpkg_contents c
                JOIN gpkg_geometry_columns g ON g.table_name = c.table_name
                WHERE c.data_type = 'features'
                ORDER BY c.table_name
                """;
            try
            {
                using var reader = command.ExecuteReader();
                while (reader.Read() && tables.Count < MaxTables)
                    tables.Add((reader.GetString(0), reader.GetString(1), reader.IsDBNull(2) ? 0 : reader.GetInt32(2)));
            }
            catch (SqliteException)
            {
                throw new InvalidDataException("This GeoPackage has no readable feature tables.");
            }
        }

        var crsRead = new Dictionary<int, string?>();
        foreach (var (table, geometryColumn, srs) in tables)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!crsRead.TryGetValue(srs, out var definition))
            {
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT definition FROM gpkg_spatial_ref_sys WHERE srs_id = $id";
                command.Parameters.AddWithValue("$id", srs);
                try
                {
                    definition = command.ExecuteScalar() as string;
                }
                catch (SqliteException)
                {
                    definition = null;
                }
                crsRead[srs] = definition;
            }
            if (dataset.Features.Count == 0 && definition is { Length: > 0 } wkt)
            {
                try
                {
                    dataset.Crs = GeoCrs.FromWkt(wkt);
                    dataset.CrsDeclared = true;
                }
                catch (ConversionRefusedException)
                {
                    // An unknown system keeps WGS 84; the notice for unknown coordinates covers it.
                }
            }
            ReadTable(connection, table, geometryColumn, dataset, reading, cancellationToken);
        }
        return dataset;
    }

    private static void ReadTable(SqliteConnection connection, string table, string geometryColumn, GeoDataset dataset,
        Reading reading, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        // The table name is a database identifier, quoted, never taken from the user's text as SQL.
        command.CommandText = $"SELECT * FROM \"{table.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        using var reader = command.ExecuteReader();
        var columns = Enumerable.Range(0, reader.FieldCount)
            .Select(i => (Name: reader.GetName(i), Index: i))
            .ToList();
        var geometryAt = columns.Where(c => c.Name.Equals(geometryColumn, StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Index).DefaultIfEmpty(-1).First();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (dataset.Features.Count >= MaxFeatures)
                throw new InvalidDataException("The GeoPackage has more features than Morfa can hold.");
            GeoGeometry? geometry = null;
            if (!reader.IsDBNull(geometryAt) && reader.GetValue(geometryAt) is byte[] blob)
                geometry = Decode(blob, reading);
            var properties = new List<KeyValuePair<string, object?>>();
            foreach (var (name, index) in columns)
            {
                if (index == geometryAt || reader.IsDBNull(index))
                    continue;
                switch (reader.GetValue(index))
                {
                    case byte[]:
                        break; // other binary columns are left out, like Filee's reader
                    case long value:
                        properties.Add(new(name, value));
                        break;
                    case double value:
                        properties.Add(new(name, value));
                        break;
                    case string value:
                        properties.Add(new(name, value));
                        break;
                }
            }
            properties.Add(new("layer", table));
            dataset.Features.Add(new GeoFeature(geometry, properties));
        }
    }

    /// <summary>A GeoPackage geometry blob: header then WKB.</summary>
    private static GeoGeometry? Decode(byte[] blob, Reading reading)
    {
        if (blob.Length < 8 || blob[0] != 'G' || blob[1] != 'P')
            throw new InvalidDataException("The GeoPackage has a geometry that is not GeoPackage binary.");
        var flags = blob[3];
        if ((flags & 0x10) != 0)
            return null; // empty geometry
        var envelope = (flags >> 1) & 0x07 switch
        {
            1 => 32, // XY
            2 => 48, // XYZ
            3 => 48, // XYM
            4 => 64, // XYZM
            _ => 0,
        };
        var at = 8 + envelope;
        if (at > blob.Length)
            throw new InvalidDataException("The GeoPackage has a cut-off geometry.");
        return Wkb(blob, ref at, 0, reading);
    }

    /// <summary>One WKB geometry at <paramref name="at"/>; the position moves behind it.</summary>
    private static GeoGeometry? Wkb(byte[] data, ref int at, int depth, Reading reading)
    {
        if (depth > MaxWkbDepth)
            throw new InvalidDataException("The GeoPackage has a geometry nested too deeply.");
        Need(data, at, 5);
        var little = data[at] == 1;
        var type = (int)U32(data, at + 1, little);
        at += 5;
        // ISO types carry the dimension in the thousands (1001 point Z, 2001 point M, 3001 ZM).
        var baseType = type % 1000;
        var hasZ = type / 1000 is 1 or 3;
        switch (baseType)
        {
            case 1: // Point
                return new GeoPoint(Point(data, ref at, little, hasZ));
            case 2: // LineString
                return new GeoLineString(Line(data, ref at, little, hasZ, reading));
            case 3: // Polygon
                {
                    Need(data, at, 4);
                    var rings = (int)U32(data, at, little);
                    at += 4;
                    if (rings is < 0 or > 1_000_000)
                        throw new InvalidDataException("The GeoPackage has a polygon with a bad ring count.");
                    var list = new List<IReadOnlyList<Coord>>(rings);
                    for (var i = 0; i < rings; i++)
                        list.Add(Line(data, ref at, little, hasZ, reading));
                    return new GeoPolygon(list);
                }
            case 4: // MultiPoint
            case 5: // MultiLineString
            case 6: // MultiPolygon
            case 7: // GeometryCollection
                {
                    Need(data, at, 4);
                    var count = (int)U32(data, at, little);
                    at += 4;
                    if (count is < 0 or > 1_000_000)
                        throw new InvalidDataException("The GeoPackage has a collection with a bad count.");
                    var parts = new List<GeoGeometry>(count);
                    for (var i = 0; i < count; i++)
                        if (Wkb(data, ref at, depth + 1, reading) is { } part)
                            parts.Add(part);
                    return new GeoCollection(parts);
                }
            default:
                throw new InvalidDataException($"The GeoPackage has an unknown geometry type ({type}).");
        }
    }

    private static IReadOnlyList<Coord> Line(byte[] data, ref int at, bool little, bool hasZ, Reading reading)
    {
        Need(data, at, 4);
        var count = (int)U32(data, at, little);
        at += 4;
        if (count is < 0 or > 10_000_000)
            throw new InvalidDataException("The GeoPackage has a line with a bad point count.");
        reading.Coordinates += count;
        if (reading.Coordinates > MaxCoordinates)
            throw new InvalidDataException("The GeoPackage has more coordinates than Morfa can hold.");
        var points = new List<Coord>(count);
        for (var i = 0; i < count; i++)
            points.Add(Point(data, ref at, little, hasZ));
        return points;
    }

    private static Coord Point(byte[] data, ref int at, bool little, bool hasZ)
    {
        var size = hasZ ? 24 : 16;
        Need(data, at, size);
        var x = F64(data, at, little);
        var y = F64(data, at + 8, little);
        var z = hasZ ? F64(data, at + 16, little) : double.NaN;
        at += size;
        return new Coord(x, y, z);
    }

    private static uint U32(byte[] data, int at, bool little) => little
        ? BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at, 4))
        : BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(at, 4));

    private static double F64(byte[] data, int at, bool little) => little
        ? BinaryPrimitives.ReadDoubleLittleEndian(data.AsSpan(at, 8))
        : BinaryPrimitives.ReadDoubleBigEndian(data.AsSpan(at, 8));

    private static void Need(byte[] data, int at, int size)
    {
        if (at < 0 || size < 0 || at + size > data.Length)
            throw new InvalidDataException("The GeoPackage has a cut-off geometry.");
    }
}
