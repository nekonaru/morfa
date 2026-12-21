// jamovi .omv: a ZIP package with a manifest, metadata.json and column-major data.bin.

using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class OmvTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    /// <summary>An OMV with one integer column of three rows (the last one missing) and one decimal column.</summary>
    private static void WriteOmv(string path, int archiveVersion = 12)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using (var meta = zip.CreateEntry("meta").Open())
            meta.Write(Encoding.UTF8.GetBytes($"jamovi-Archive-Version: {archiveVersion}.0.0\n"));
        using (var metadata = zip.CreateEntry("metadata.json").Open())
            metadata.Write(Encoding.UTF8.GetBytes("""
                { "dataSet": { "rowCount": 3, "fields": [
                    { "name": "score", "dataType": "Integer" },
                    { "name": "ratio", "dataType": "Decimal" },
                    { "name": "filter", "columnType": "Filter", "active": true, "dataType": "Integer" } ] } }
                """));
        using var data = zip.CreateEntry("data.bin").Open();
        var buffer = new byte[4];
        foreach (var value in new[] { 10, 20, int.MinValue })
        {
            BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
            data.Write(buffer);
        }
        foreach (var value in new[] { 1.5, double.NaN, 2.25 })
            data.Write(BitConverter.GetBytes(value));
        // The active filter column's block is still in the file; it is read through and left out.
        for (var row = 0; row < 3; row++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(buffer, 1);
            data.Write(buffer);
        }
    }

    [Fact]
    public async Task A_jamovi_file_becomes_a_spreadsheet()
    {
        var dir = fx.NewFolder();
        var omv = Path.Combine(dir, "study.omv");
        WriteOmv(omv);

        var job = await fx.ConvertAsync([omv], new Preset { TargetFormat = "csv" });

        Assert.Equal(JobState.Completed, job.State);
        var csv = File.ReadAllText(job.Outputs.Single());
        Assert.Contains("score", csv);
        Assert.Contains("ratio", csv);
        Assert.DoesNotContain("filter", csv); // an active filter column is left out, like jamovi's own CSV export
        Assert.Contains("10", csv);
        Assert.Contains("1.5", csv);
    }

    [Fact]
    public async Task A_newer_jamovi_archive_is_refused()
    {
        var dir = fx.NewFolder();
        var omv = Path.Combine(dir, "future.omv");
        WriteOmv(omv, archiveVersion: 99);

        var job = await fx.ConvertAsync([omv], new Preset { TargetFormat = "csv" });

        Assert.Equal(JobState.Failed, job.State);
        Assert.Contains("99", job.Files[0].ErrorDetail ?? "");
    }
}
