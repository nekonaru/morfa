// jamovi data files (.omv): a ZIP package with a manifest (meta or META-INF/MANIFEST.MF), metadata.json, an optional
// xdata.json, column-major data.bin and an optional strings.bin. Only the data table is read; analyses, results and
// active Filter columns are ignored. Read into Morfa's Workbook, like XLSX and ODS.

using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Morfa.Domain.Conversion;

namespace Morfa.Converters.Office.Sheets;

internal static class OmvReader
{
    /// <summary>Excel's sheet row limit minus the header row.</summary>
    public const int MaxDataRows = 1_048_575;

    /// <summary>Excel's sheet column limit.</summary>
    public const int MaxColumns = 16_384;

    /// <summary>Most cells a workbook may hold.</summary>
    public const long MaxCells = 10_000_000;

    /// <summary>Total cell text characters across the workbook.</summary>
    public const long MaxTextCharacters = 512L * 1024 * 1024;

    /// <summary>Highest jamovi archive major version supported.</summary>
    public const int MaxArchiveMajorVersion = 12;

    private const int MaxManifestBytes = 1024 * 1024;
    private const int MaxJsonBytes = 64 * 1024 * 1024;
    private const int MaxStringsBytes = 256 * 1024 * 1024;

    private enum FieldKind
    {
        Integer,
        Decimal,
        TextLevels,
        TextId,
    }

    private sealed record Field(string Name, FieldKind Kind, bool IsActiveFilter);

    private sealed record Metadata(int RowCount, List<Field> Fields);

    public static Workbook Read(string path, CancellationToken cancellationToken)
    {
        using var zip = ZipFile.OpenRead(path);

        var archiveVersion = ReadArchiveVersion(zip)
            ?? throw Refused("The archive does not contain a jamovi manifest (meta or META-INF/MANIFEST.MF with jamovi-Archive-Version).");
        if (TryParseMajorVersion(archiveVersion, out var major) && major > MaxArchiveMajorVersion)
            throw new ConversionRefusedException("error.omv_newer_version", archiveVersion);

        var metadataEntry = zip.GetEntry("metadata.json") ?? throw Refused("Missing metadata.json in jamovi archive.");
        var metadata = ReadMetadata(metadataEntry);

        var kept = metadata.Fields.Count(f => !f.IsActiveFilter);
        if ((long)metadata.RowCount * kept > MaxCells)
            throw TooLarge($"over {MaxCells:N0} cells");

        var dataEntry = zip.GetEntry("data.bin") ?? throw Refused("Missing data.bin in jamovi archive.");
        var labels = zip.GetEntry("xdata.json") is { } xdata ? ReadLabels(xdata) : new Dictionary<string, Dictionary<int, string>>(StringComparer.Ordinal);
        byte[]? strings = null;
        if (metadata.RowCount > 0 && metadata.Fields.Any(f => !f.IsActiveFilter && f.Kind == FieldKind.TextId)
            && zip.GetEntry("strings.bin") is { } stringsEntry)
            strings = ReadBoundedBytes(stringsEntry, MaxStringsBytes, "strings.bin");

        var sheetName = Path.GetFileNameWithoutExtension(path);
        var sheet = new Worksheet(string.IsNullOrWhiteSpace(sheetName) ? "Data" : sheetName);
        // Header row: the column names, as jamovi's own CSV export writes them.
        var column = 0;
        var outputColumns = new int[metadata.Fields.Count];
        for (var i = 0; i < metadata.Fields.Count; i++)
        {
            outputColumns[i] = -1;
            if (metadata.Fields[i].IsActiveFilter)
                continue;
            outputColumns[i] = column;
            sheet.Set(0, column, new SheetCell(metadata.Fields[i].Name, CellStyle.Default));
            column++;
        }

        var textLeft = MaxTextCharacters;
        try
        {
            using var stream = dataEntry.Open();
            using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: false);
            foreach (var (field, index) in metadata.Fields.Select((field, index) => (field, index)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (field.IsActiveFilter)
                {
                    Skip(stream, (long)metadata.RowCount * (field.Kind == FieldKind.Decimal ? 8L : 4L), cancellationToken);
                    continue;
                }
                var col = outputColumns[index];
                for (var row = 0; row < metadata.RowCount; row++)
                {
                    if ((row & 0xFFFF) == 0)
                        cancellationToken.ThrowIfCancellationRequested();
                    switch (field.Kind)
                    {
                        case FieldKind.Decimal:
                            var number = reader.ReadDouble();
                            if (double.IsNaN(number))
                                continue;
                            var numberText = number.ToString("R", CultureInfo.InvariantCulture);
                            SpendText(ref textLeft, numberText.Length);
                            sheet.Set(row + 1, col, new SheetCell(numberText, CellStyle.Default, IsNumber: double.IsFinite(number)));
                            break;
                        case FieldKind.Integer:
                            // The raw integer, not its label, as jamovi's CSV export writes it.
                            var integer = reader.ReadInt32();
                            if (integer == int.MinValue)
                                continue;
                            var integerText = integer.ToString(CultureInfo.InvariantCulture);
                            SpendText(ref textLeft, integerText.Length);
                            sheet.Set(row + 1, col, new SheetCell(integerText, CellStyle.Default, IsNumber: true));
                            break;
                        case FieldKind.TextLevels:
                            labels.TryGetValue(field.Name, out var map);
                            var level = reader.ReadInt32();
                            if (level == int.MinValue)
                                continue;
                            var label = map is not null && map.TryGetValue(level, out var found)
                                ? found
                                : level.ToString(CultureInfo.InvariantCulture);
                            if (label.Length == 0)
                                continue;
                            SpendText(ref textLeft, label.Length);
                            sheet.Set(row + 1, col, new SheetCell(label, CellStyle.Default));
                            break;
                        case FieldKind.TextId:
                            var offset = reader.ReadInt32();
                            if (offset == int.MinValue)
                                continue;
                            var text = strings is null
                                ? offset.ToString(CultureInfo.InvariantCulture)
                                : NullTerminated(strings, offset, ref textLeft);
                            if (text.Length == 0)
                                continue;
                            sheet.Set(row + 1, col, new SheetCell(text, CellStyle.Default));
                            break;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is EndOfStreamException or InvalidDataException)
        {
            throw Refused("Truncated or damaged data.bin in jamovi archive.");
        }

        var book = new Workbook();
        book.Sheets.Add(sheet);
        return book;
    }

    private static string? ReadArchiveVersion(ZipArchive zip)
    {
        foreach (var name in new[] { "meta", "META-INF/MANIFEST.MF" })
        {
            if (zip.GetEntry(name) is not { } entry)
                continue;
            var text = Encoding.UTF8.GetString(ReadBoundedBytes(entry, MaxManifestBytes, name));
            foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
            {
                var colon = line.IndexOf(':');
                if (colon > 0 && line[..colon].Trim().Equals("jamovi-Archive-Version", StringComparison.OrdinalIgnoreCase))
                    return line[(colon + 1)..].Trim();
            }
        }
        return null;
    }

    private static bool TryParseMajorVersion(string version, out int major)
    {
        major = 0;
        var majorPart = version.Split('.')[0].Trim();
        if (majorPart.Length == 0)
            return false;
        if (int.TryParse(majorPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out major))
            return true;
        if (majorPart.IndexOfAnyExceptInRange('0', '9') < 0)
        {
            major = int.MaxValue;
            return true;
        }
        return false;
    }

    private static Metadata ReadMetadata(ZipArchiveEntry entry)
    {
        using var document = Parse(ReadBoundedBytes(entry, MaxJsonBytes, "metadata.json"), "metadata.json");
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("dataSet", out var dataSet)
            || dataSet.ValueKind != JsonValueKind.Object)
            throw Refused("metadata.json does not contain a dataSet object.");
        if (!dataSet.TryGetProperty("rowCount", out var rowCountElement) || rowCountElement.ValueKind != JsonValueKind.Number
            || !rowCountElement.TryGetInt64(out var rowCount))
            throw Refused("metadata.json has a missing or invalid rowCount.");
        if (rowCount < 0)
            throw Refused("metadata.json has a negative rowCount.");
        if (rowCount > MaxDataRows)
            throw TooLarge($"over {MaxDataRows:N0} rows");
        if (!dataSet.TryGetProperty("fields", out var fieldsElement) || fieldsElement.ValueKind != JsonValueKind.Array)
            throw Refused("metadata.json is missing its fields array.");
        if (fieldsElement.GetArrayLength() > MaxColumns)
            throw TooLarge($"over {MaxColumns:N0} columns");

        var fields = new List<Field>();
        foreach (var field in fieldsElement.EnumerateArray())
        {
            if (field.ValueKind != JsonValueKind.Object)
                throw Refused("metadata.json contains a non-object field entry.");
            var name = OptionalString(field, "name") ?? "";
            var columnType = OptionalString(field, "columnType") ?? "Data";
            var measureType = OptionalString(field, "measureType") ?? "Nominal";
            var dataType = OptionalString(field, "dataType");
            if (string.IsNullOrEmpty(dataType))
            {
                // Older jamovi files omit dataType and encode text/continuous through measureType.
                if (measureType.Equals("NominalText", StringComparison.OrdinalIgnoreCase))
                {
                    dataType = "Text";
                    measureType = "Nominal";
                }
                else
                {
                    dataType = measureType.Equals("Continuous", StringComparison.OrdinalIgnoreCase) ? "Decimal" : "Integer";
                }
            }
            var kind = dataType.Equals("Decimal", StringComparison.OrdinalIgnoreCase)
                ? FieldKind.Decimal
                : dataType.Equals("Text", StringComparison.OrdinalIgnoreCase)
                    ? measureType.Equals("ID", StringComparison.OrdinalIgnoreCase) ? FieldKind.TextId : FieldKind.TextLevels
                    : FieldKind.Integer;
            var isFilter = columnType.Equals("Filter", StringComparison.OrdinalIgnoreCase) && OptionalBool(field, "active");
            fields.Add(new Field(name, kind, isFilter));
        }
        return new Metadata((int)rowCount, fields);
    }

    private static Dictionary<string, Dictionary<int, string>> ReadLabels(ZipArchiveEntry entry)
    {
        using var document = Parse(ReadBoundedBytes(entry, MaxJsonBytes, "xdata.json"), "xdata.json");
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw Refused("xdata.json root is not a JSON object.");
        var result = new Dictionary<string, Dictionary<int, string>>(StringComparer.Ordinal);
        foreach (var column in document.RootElement.EnumerateObject())
        {
            if (column.Value.ValueKind != JsonValueKind.Object
                || !column.Value.TryGetProperty("labels", out var labels)
                || labels.ValueKind != JsonValueKind.Array)
                continue;
            var map = new Dictionary<int, string>();
            foreach (var item in labels.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Array || item.GetArrayLength() < 2)
                    continue;
                if (item[0].ValueKind != JsonValueKind.Number || !item[0].TryGetInt32(out var raw))
                    continue;
                var label = item[1].ValueKind switch
                {
                    JsonValueKind.String => item[1].GetString(),
                    JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => item[1].GetRawText(),
                    _ => null,
                };
                if (label is not null)
                    map[raw] = label;
            }
            result[column.Name] = map;
        }
        return result;
    }

    private static JsonDocument Parse(byte[] bytes, string name)
    {
        try
        {
            return JsonDocument.Parse(bytes);
        }
        catch (JsonException)
        {
            throw Refused($"Malformed {name} in jamovi archive.");
        }
    }

    private static string? OptionalString(JsonElement obj, string property)
    {
        if (!obj.TryGetProperty(property, out var value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind != JsonValueKind.String)
            throw Refused($"metadata.json field property '{property}' is not a string.");
        return value.GetString();
    }

    private static bool OptionalBool(JsonElement obj, string property)
    {
        if (!obj.TryGetProperty(property, out var value) || value.ValueKind == JsonValueKind.Null)
            return false;
        if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            return value.GetBoolean();
        throw Refused($"metadata.json field property '{property}' is not a boolean.");
    }

    private static string NullTerminated(byte[] strings, int offset, ref long textLeft)
    {
        if (offset < 0 || offset >= strings.Length)
            throw Refused($"String offset {offset} is out of range for strings.bin ({strings.Length} bytes).");
        var end = Array.IndexOf(strings, (byte)0, offset);
        if (end < 0)
            throw Refused("Unterminated string entry in jamovi strings.bin.");
        var length = end - offset;
        if (length == 0)
            return "";
        // UTF-16 characters never outnumber UTF-8 bytes, so this bounds the allocation too.
        SpendText(ref textLeft, length);
        return Encoding.UTF8.GetString(strings, offset, length);
    }

    private static void SpendText(ref long textLeft, long amount)
    {
        textLeft -= amount;
        if (textLeft < 0)
            throw TooLarge($"over {MaxTextCharacters:N0} characters");
    }

    private static void Skip(Stream stream, long bytes, CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];
        var remaining = bytes;
        while (remaining > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var chunk = (int)Math.Min(remaining, buffer.Length);
            stream.ReadExactly(buffer.AsSpan(0, chunk));
            remaining -= chunk;
        }
    }

    private static byte[] ReadBoundedBytes(ZipArchiveEntry entry, int maxBytes, string name)
    {
        if (entry.Length > maxBytes)
            throw TooLarge($"{name}: over {maxBytes:N0} bytes");
        try
        {
            using var stream = entry.Open();
            using var memory = new MemoryStream();
            var buffer = new byte[8192];
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (memory.Length + read > maxBytes)
                    throw TooLarge($"{name}: over {maxBytes:N0} bytes");
                memory.Write(buffer, 0, read);
            }
            return memory.ToArray();
        }
        catch (InvalidDataException)
        {
            throw Refused($"Damaged {name} entry in jamovi archive.");
        }
    }

    private static ConversionRefusedException Refused(string reason) => new("error.unsupported_source", reason);

    private static ConversionRefusedException TooLarge(string detail) => new("error.document_too_large", detail);
}
