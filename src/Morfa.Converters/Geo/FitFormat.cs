// Garmin FIT activity files (.fit): a header, definition and data records, and a CRC. Only what a track needs is
// read: file_id (manufacturer, product, sport), record messages with a position (semicircles), session totals and
// course points. The definition table is honoured, fields are decoded by their base type, and every read is bounded
// by the record region the header names, so a damaged file cannot loop or read out of range. The CRC is not checked:
// an edited file is still readable, and nothing here trusts the content anyway.

using System.Buffers.Binary;

namespace Morfa.Converters.Geo;

internal static class FitFormat
{
    /// <summary>Largest FIT file read, in bytes.</summary>
    public const int MaxBytes = 512 * 1024 * 1024;

    /// <summary>Most messages read; a whole-day multi-sport file has far fewer.</summary>
    public const int MaxMessages = 50_000_000;

    /// <summary>Semicircles are int32 degrees * 2^31 / 180; this is the "unknown" value.</summary>
    private const int InvalidSemicircle = int.MaxValue;

    private sealed class FieldDefinition(int number, int size, byte baseType)
    {
        public int Number { get; } = number;
        public int Size { get; } = size;
        public byte BaseType { get; } = baseType;
    }

    private sealed class MessageDefinition(int globalNumber, bool bigEndian, List<FieldDefinition> fields, int length)
    {
        public int GlobalNumber { get; } = globalNumber;
        public bool BigEndian { get; } = bigEndian;
        public List<FieldDefinition> Fields { get; } = fields;
        public int Length { get; } = length;
    }

    public static GeoDataset Read(string path, CancellationToken cancellationToken)
    {
        var info = new FileInfo(path);
        if (info.Length > MaxBytes)
            throw new InvalidDataException("The FIT file is too large.");
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length < 14)
            throw Damaged("it is shorter than its header");
        var headerSize = bytes[0];
        if (headerSize is not (12 or 14) || bytes.Length < headerSize)
            throw Damaged("its header size is wrong");
        if (!bytes.AsSpan(8, 4).SequenceEqual(".FIT"u8))
            throw new InvalidDataException("This is not a Garmin FIT file (it has no \".FIT\" header).");
        var dataSize = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4));
        var end = headerSize + dataSize;
        if (dataSize <= 0 || end > bytes.Length)
            throw Damaged("its data size runs past the file");

        var dataset = new GeoDataset { Name = Path.GetFileNameWithoutExtension(path) };
        var definitions = new MessageDefinition?[16];
        var track = new List<Coord>();
        List<KeyValuePair<string, object?>> trackProperties = [];
        var messages = 0;
        int at = headerSize;
        while (at < end)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (++messages > MaxMessages)
                throw new InvalidDataException("The FIT file has more messages than Morfa can hold.");
            var header = bytes[at++];
            if ((header & 0x80) != 0)
            {
                // Compressed timestamp header: local type in bits 5-6, a time offset in bits 0-4.
                var local = (header >> 5) & 0x3;
                var definition = definitions[local] ?? throw Damaged("a compressed record has no definition");
                if (at + definition.Length > end)
                    throw Damaged("a record runs past the data");
                ReadMessage(definition, bytes.AsSpan(at, definition.Length), track, trackProperties);
                at += definition.Length;
            }
            else if ((header & 0x40) != 0)
            {
                // Definition message.
                var local = header & 0xF;
                var hasDeveloperFields = (header & 0x20) != 0;
                if (at + 5 > end)
                    throw Damaged("a definition runs past the data");
                var bigEndian = bytes[at + 1] == 1;
                var globalNumber = bigEndian
                    ? BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(at + 2))
                    : BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at + 2));
                var fieldCount = bytes[at + 4];
                at += 5;
                var fields = new List<FieldDefinition>(fieldCount);
                var length = 0;
                for (var i = 0; i < fieldCount; i++)
                {
                    if (at + 3 > end)
                        throw Damaged("a field definition runs past the data");
                    fields.Add(new FieldDefinition(bytes[at], bytes[at + 1], bytes[at + 2]));
                    length += bytes[at + 1];
                    at += 3;
                }
                if (hasDeveloperFields)
                {
                    if (at >= end)
                        throw Damaged("a developer field count is missing");
                    var developerCount = bytes[at++];
                    if (at + developerCount * 3 > end)
                        throw Damaged("developer field definitions run past the data");
                    for (var i = 0; i < developerCount; i++)
                    {
                        length += bytes[at + 1];
                        at += 3;
                    }
                }
                definitions[local] = new MessageDefinition(globalNumber, bigEndian, fields, length);
            }
            else
            {
                // Data message of a defined local type.
                var local = header & 0xF;
                var definition = definitions[local] ?? throw Damaged("a record has no definition");
                if (at + definition.Length > end)
                    throw Damaged("a record runs past the data");
                ReadMessage(definition, bytes.AsSpan(at, definition.Length), track, trackProperties);
                at += definition.Length;
            }
        }

        if (track.Count >= 2)
            dataset.Features.Add(new GeoFeature(new GeoLineString(track), trackProperties));
        else if (track.Count == 1)
            dataset.Features.Add(new GeoFeature(new GeoPoint(track[0]), trackProperties));
        return dataset;
    }

    private static void ReadMessage(MessageDefinition definition, ReadOnlySpan<byte> body,
        List<Coord> track, List<KeyValuePair<string, object?>> trackProperties)
    {
        var at = 0;
        double latitude = double.NaN, longitude = double.NaN, altitude = double.NaN;
        foreach (var field in definition.Fields)
        {
            if (at + field.Size > body.Length)
                return;
            var value = body.Slice(at, field.Size);
            at += field.Size;
            switch (definition.GlobalNumber)
            {
                case 0: // file_id
                    if (field.Number == 0 && field.Size == 1 && value[0] is 4 or 6) // activity or course
                        trackProperties.Add(new("type", value[0] == 4 ? "activity" : "course"));
                    else if (field.Number == 1)
                        trackProperties.Add(new("manufacturer", Number(value, definition.BigEndian, field.BaseType)));
                    else if (field.Number == 3)
                        trackProperties.Add(new("product", Number(value, definition.BigEndian, field.BaseType)));
                    break;
                case 18: // session: the sport and the totals
                    if (field.Number == 5) // sport
                        trackProperties.Add(new("sport", Sport(value[0])));
                    else if (field.Number == 7 || field.Number == 9) // total elapsed / distance
                        trackProperties.Add(new(field.Number == 7 ? "elapsed_s" : "distance", Scaled(value, definition.BigEndian, field.BaseType, 1000.0)));
                    break;
                case 20: // record
                    if (field.Number == 0)
                        latitude = Degrees(value, definition.BigEndian, field.BaseType);
                    else if (field.Number == 1)
                        longitude = Degrees(value, definition.BigEndian, field.BaseType);
                    else if (field.Number == 2)
                        altitude = Scaled(value, definition.BigEndian, field.BaseType, 5.0) - 500;
                    break;
            }
        }
        if (definition.GlobalNumber == 20 && double.IsFinite(latitude) && double.IsFinite(longitude))
            track.Add(new Coord(longitude, latitude, double.IsFinite(altitude) ? altitude : double.NaN));
    }

    private static string Sport(byte value) => value switch
    {
        0 => "generic",
        1 => "running",
        2 => "cycling",
        5 => "swimming",
        11 => "walking",
        17 => "hiking",
        21 => "rowing",
        24 => "skiing",
        35 => "paddling",
        _ => value.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };

    /// <summary>A position in degrees, or NaN for the "unknown" semicircle value.</summary>
    private static double Degrees(ReadOnlySpan<byte> value, bool bigEndian, byte baseType)
    {
        var raw = (int)Signed(value, bigEndian, baseType);
        return raw == InvalidSemicircle ? double.NaN : raw * (180.0 / 2147483648.0);
    }

    /// <summary>A scaled value (distance in cm to metres, altitude in 1/5 m); unknown stays NaN.</summary>
    private static double Scaled(ReadOnlySpan<byte> value, bool bigEndian, byte baseType, double scale)
    {
        var raw = Number(value, bigEndian, baseType);
        var invalid = value.Length switch
        {
            1 => 0xFFul,
            2 => 0xFFFFul,
            4 => 0xFFFFFFFFul,
            8 => ulong.MaxValue,
            _ => 0ul,
        };
        return raw == invalid ? double.NaN : raw / scale;
    }

    private static ulong Number(ReadOnlySpan<byte> value, bool bigEndian, byte baseType)
    {
        return value.Length switch
        {
            1 => value[0],
            2 => bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(value) : BinaryPrimitives.ReadUInt16LittleEndian(value),
            4 => bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(value) : BinaryPrimitives.ReadUInt32LittleEndian(value),
            8 => bigEndian ? BinaryPrimitives.ReadUInt64BigEndian(value) : BinaryPrimitives.ReadUInt64LittleEndian(value),
            _ => 0,
        };
    }

    private static long Signed(ReadOnlySpan<byte> value, bool bigEndian, byte baseType) => value.Length switch
    {
        1 => (sbyte)value[0],
        2 => bigEndian ? BinaryPrimitives.ReadInt16BigEndian(value) : BinaryPrimitives.ReadInt16LittleEndian(value),
        4 => bigEndian ? BinaryPrimitives.ReadInt32BigEndian(value) : BinaryPrimitives.ReadInt32LittleEndian(value),
        8 => bigEndian ? BinaryPrimitives.ReadInt64BigEndian(value) : BinaryPrimitives.ReadInt64LittleEndian(value),
        _ => 0,
    };

    private static InvalidDataException Damaged(string detail) =>
        new($"The FIT file is damaged: {detail}.");
}
