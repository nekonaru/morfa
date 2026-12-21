// XLSB (Excel binary workbook): a minimal BIFF12 package written here, read through ExcelDataReader.

using System.IO.Compression;
using System.Text;
using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class XlsbTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    /// <summary>BIFF12 records: the type and the length as 7-bit varints, then the body.</summary>
    private sealed class Biff12
    {
        private readonly MemoryStream _stream = new();

        public void Record(int type, params byte[] body)
        {
            Varint(type);
            Varint(body.Length);
            _stream.Write(body);
        }

        public void Wide(string text)
        {
            var bytes = Encoding.Unicode.GetBytes(text);
            _stream.Write(BitConverter.GetBytes(text.Length));
            _stream.Write(bytes);
        }

        private void Varint(int value)
        {
            while (value >= 0x80)
            {
                _stream.WriteByte((byte)((value & 0x7F) | 0x80));
                value >>= 7;
            }
            _stream.WriteByte((byte)value);
        }

        public byte[] ToArray() => _stream.ToArray();
    }

    private static byte[] Record(int type, params byte[] body)
    {
        var biff = new Biff12();
        biff.Record(type, body);
        return biff.ToArray();
    }

    /// <summary>A workbook with one sheet holding a number and a text.</summary>
    private static void WriteXlsb(string path)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Part(string name, byte[] bytes)
        {
            using var stream = zip.CreateEntry(name).Open();
            stream.Write(bytes);
        }
        void Text(string name, string text) => Part(name, Encoding.UTF8.GetBytes(text));

        Text("[Content_Types].xml", """
            <?xml version="1.0" encoding="UTF-8"?>
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
              <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
              <Default Extension="bin" ContentType="application/vnd.ms-excel.sheet.binary.macroEnabled.main"/>
              <Override PartName="/xl/workbook.bin" ContentType="application/vnd.ms-excel.sheet.binary.macroEnabled.main"/>
              <Override PartName="/xl/worksheets/sheet1.bin" ContentType="application/vnd.ms-excel.worksheet"/>
            </Types>
            """);
        Text("_rels/.rels", """
            <?xml version="1.0" encoding="UTF-8"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.bin"/>
            </Relationships>
            """);
        Text("xl/_rels/workbook.bin.rels", """
            <?xml version="1.0" encoding="UTF-8"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.bin"/>
            </Relationships>
            """);

        // Workbook: begin, one bundle (sheet), end.
        var workbook = new Biff12();
        workbook.Record(131); // BrtBeginBook
        using (var bundle = new MemoryStream())
        {
            bundle.Write(BitConverter.GetBytes(0u)); // hidden state: visible
            bundle.Write(BitConverter.GetBytes(1u)); // sheet id
            bundle.Write(BitConverter.GetBytes(4));  // "rId1"
            bundle.Write(Encoding.Unicode.GetBytes("rId1"));
            bundle.Write(BitConverter.GetBytes(5));  // "Sales"
            bundle.Write(Encoding.Unicode.GetBytes("Sales"));
            workbook.Record(156, bundle.ToArray()); // BrtBundleSh
        }
        workbook.Record(132); // BrtEndBook
        Part("xl/workbook.bin", workbook.ToArray());

        // Sheet: begin, dimension, data (row 0: a number and a text), end.
        var sheet = new Biff12();
        sheet.Record(129); // BrtBeginSheet
        sheet.Record(148, new byte[16]); // BrtWsDim
        sheet.Record(145); // BrtBeginSheetData
        sheet.Record(0, [.. BitConverter.GetBytes(0u), .. BitConverter.GetBytes(0u), 0xFF, 0, 0, 0]); // BrtRowHdr
        sheet.Record(5, [.. BitConverter.GetBytes(0u), .. BitConverter.GetBytes(0u), .. BitConverter.GetBytes(42.5)]); // BrtCellReal
        using (var text = new MemoryStream())
        {
            text.Write(BitConverter.GetBytes(1u)); // column B
            text.Write(BitConverter.GetBytes(0u)); // style
            text.Write(BitConverter.GetBytes(5));  // "Hello"
            text.Write(Encoding.Unicode.GetBytes("Hello"));
            sheet.Record(6, text.ToArray()); // BrtCellSt
        }
        sheet.Record(146); // BrtEndSheetData
        sheet.Record(130); // BrtEndSheet
        Part("xl/worksheets/sheet1.bin", sheet.ToArray());
    }

    [Fact]
    public async Task An_XLSB_workbook_becomes_a_spreadsheet()
    {
        var dir = fx.NewFolder();
        var path = Path.Combine(dir, "book.xlsb");
        WriteXlsb(path);

        var job = await fx.ConvertAsync([path], new Preset { TargetFormat = "csv" });

        Assert.True(job.State == JobState.Completed, $"{job.Files[0].ErrorKey} {job.Files[0].ErrorDetail}");
        var csv = File.ReadAllText(job.Outputs.Single());
        Assert.Contains("42.5", csv);
        Assert.Contains("Hello", csv);
    }

    [Fact]
    public async Task A_file_that_is_not_a_workbook_is_refused()
    {
        var dir = fx.NewFolder();
        var path = Path.Combine(dir, "fake.xlsb");
        File.WriteAllText(path, "hello");

        var job = await fx.ConvertAsync([path], new Preset { TargetFormat = "csv" });

        Assert.Equal(JobState.Failed, job.State);
    }
}
