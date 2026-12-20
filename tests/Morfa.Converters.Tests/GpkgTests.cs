// GeoPackage: a small SQLite database with two point features and one attribute column, read into GeoJSON.

using Microsoft.Data.Sqlite;
using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class GpkgTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    /// <summary>A GeoPackage binary geometry: GP header (WGS 84, no envelope) around a little-endian WKB point.</summary>
    private static byte[] PointBlob(double x, double y)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("GP"u8);
        writer.Write((byte)0);   // version
        writer.Write((byte)1);   // little endian, no envelope
        writer.Write(4326);      // srs id
        writer.Write((byte)1);   // WKB byte order: little endian
        writer.Write(1u);        // WKB point
        writer.Write(x);
        writer.Write(y);
        return stream.ToArray();
    }

    private static void WriteGpkg(string path)
    {
        using var connection = new SqliteConnection($"Data Source={path}");
        connection.Open();
        void Run(string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }
        Run("CREATE TABLE gpkg_spatial_ref_sys (srs_name TEXT, srs_id INTEGER PRIMARY KEY, organization TEXT, organization_coordsys_id INTEGER, definition TEXT)");
        Run("INSERT INTO gpkg_spatial_ref_sys VALUES ('WGS 84', 4326, 'EPSG', 4326, 'GEOGCS[\"WGS 84\",DATUM[\"WGS_1984\",SPHEROID[\"WGS 84\",6378137,298.257223563]],PRIMEM[\"Greenwich\",0],UNIT[\"degree\",0.0174532925199433]]')");
        Run("CREATE TABLE gpkg_contents (table_name TEXT PRIMARY KEY, data_type TEXT, identifier TEXT, srs_id INTEGER)");
        Run("INSERT INTO gpkg_contents VALUES ('places', 'features', 'places', 4326)");
        Run("CREATE TABLE gpkg_geometry_columns (table_name TEXT, column_name TEXT, geometry_type_name TEXT, srs_id INTEGER)");
        Run("INSERT INTO gpkg_geometry_columns VALUES ('places', 'geom', 'POINT', 4326)");
        Run("CREATE TABLE places (fid INTEGER PRIMARY KEY, name TEXT, kind INTEGER, geom BLOB)");
        using var insert = connection.CreateCommand();
        insert.CommandText = "INSERT INTO places (fid, name, kind, geom) VALUES ($fid, $name, $kind, $geom)";
        insert.Parameters.AddWithValue("$kind", 3);
        foreach (var (fid, name, x, y) in new[] { (1, "harbour", 13.405, 52.52), (2, "station", 13.41, 52.53) })
        {
            insert.Parameters.Clear();
            insert.Parameters.AddWithValue("$fid", fid);
            insert.Parameters.AddWithValue("$name", name);
            insert.Parameters.AddWithValue("$geom", PointBlob(x, y));
            insert.Parameters.AddWithValue("$kind", 3);
            insert.ExecuteNonQuery();
        }
    }

    [Fact]
    public async Task A_GeoPackage_becomes_geojson_with_attributes()
    {
        var dir = fx.NewFolder();
        var gpkg = Path.Combine(dir, "map.gpkg");
        WriteGpkg(gpkg);

        var job = await fx.ConvertAsync([gpkg], new Preset { TargetFormat = "geojson" });

        Assert.True(job.State == JobState.Completed, $"{job.Files[0].ErrorKey} {job.Files[0].ErrorDetail}");
        var json = File.ReadAllText(job.Outputs.Single());
        Assert.Contains("\"Point\"", json);
        Assert.Contains("\"harbour\"", json);
        Assert.Contains("\"station\"", json);
        Assert.Contains("\"kind\":3", json);
        Assert.Contains("\"layer\":\"places\"", json);
        Assert.Contains("52.52", json);
    }

    [Fact]
    public async Task A_file_that_is_not_a_database_is_refused()
    {
        var dir = fx.NewFolder();
        var gpkg = Path.Combine(dir, "fake.gpkg");
        File.WriteAllText(gpkg, "not sqlite");

        var job = await fx.ConvertAsync([gpkg], new Preset { TargetFormat = "geojson" });

        Assert.Equal(JobState.Failed, job.State);
    }
}
