// Property lists (.plist): the settings and data files of macOS and iOS apps, in two kinds read into the data tree.
// The XML kind is read by what its elements say (<dict>, <array>, <integer>, ...), not as plain XML; the binary kind
// ("bplist00") by the layout Apple documents in CFBinaryPList.c.
// How a value comes out:
// - dict -> object (keys in file order), array and set -> array, string -> text, true / false, integer -> integer of
//   any size, real -> float, null (binary only) -> null;
// - date -> a date as written in RFC 3339 (binary dates count seconds from 2001-01-01 UTC);
// - data -> the bytes as Base64 text; a UID (NSKeyedArchiver files) -> {"CF$UID": number}, as plutil writes it.
// Files are never trusted: every offset, length and reference of a binary plist is checked before it is used, a
// value that holds itself is refused, and depth and total value count are capped.

using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Morfa.Converters.Data;

internal static class PlistData
{
    /// <summary>The key a UID is written under, as <c>plutil -convert json</c> writes it.</summary>
    public const string UidKey = "CF$UID";

    /// <summary>Most values a binary plist may hold once shared values are counted each time they are used.</summary>
    private const int MaxValues = 1_000_000;

    private static readonly DateTime AppleEpoch = new(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public static object? Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length == 0)
            throw new InvalidDataException("The property list is empty.");
        return bytes.Length >= 8 && bytes.AsSpan(0, 8).SequenceEqual("bplist00"u8)
            ? new Binary(bytes).ReadDocument()
            : ReadXml(bytes);
    }

    // ───────────────────────── XML ─────────────────────────

    private static object? ReadXml(byte[] bytes)
    {
        XDocument document;
        using (var stream = new MemoryStream(bytes))
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 256L * 1024 * 1024,
            };
            using var reader = XmlReader.Create(stream, settings);
            document = XDocument.Load(reader);
        }
        var root = document.Root;
        if (root is null)
            throw new InvalidDataException("The property list has no content.");
        var value = string.Equals(root.Name.LocalName, "plist", StringComparison.OrdinalIgnoreCase)
            ? root.Elements().FirstOrDefault()
            : root;
        return value is null ? null : XmlValue(value, 0);
    }

    private static object? XmlValue(XElement element, int depth)
    {
        if (depth > DataTree.MaxDepth)
            throw new InvalidDataException("The property list nests too deeply.");
        switch (element.Name.LocalName.ToLowerInvariant())
        {
            case "dict":
                var map = new DataMap();
                var children = element.Elements().ToList();
                for (var i = 0; i < children.Count;)
                {
                    if (children[i].Name.LocalName != "key")
                        throw new InvalidDataException("A <dict> entry has no <key>.");
                    var key = children[i].Value;
                    var value = i + 1 < children.Count ? XmlValue(children[i + 1], depth + 1) : null;
                    map[key] = value;
                    i += 2;
                }
                return map;
            case "array":
                return element.Elements().Select(child => XmlValue(child, depth + 1)).ToList();
            case "string":
            case "key":
                return element.Value;
            case "integer":
                return DataTree.Number(element.Value.Trim());
            case "real":
                return double.Parse(element.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture);
            case "true":
                return true;
            case "false":
                return false;
            case "date":
                return DateTimeOffset.TryParse(element.Value.Trim(), CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out var date)
                    ? new DataDate(date.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture))
                    : new DataDate(element.Value.Trim());
            case "data":
                return Convert.ToBase64String(Convert.FromBase64String(element.Value.Trim()));
            default:
                throw new InvalidDataException($"Unknown property list element <{element.Name.LocalName}>.");
        }
    }

    // ───────────────────────── Binary ─────────────────────────

    /// <summary>
    /// One "bplist00" file: a trailer at the end names the object count, the top object, the offset table and the
    /// width of offsets and references. Reading follows references from the top object, never trusting them.
    /// </summary>
    private sealed class Binary
    {
        private readonly byte[] _bytes;
        private readonly int _offsetSize;
        private readonly int _refSize;
        private readonly long _count;
        private readonly long _top;
        private readonly long _table;
        private int _values;

        public Binary(byte[] bytes)
        {
            _bytes = bytes;
            if (bytes.Length < 8 + 32)
                throw Damaged();
            var trailer = bytes.AsSpan(bytes.Length - 32);
            _offsetSize = trailer[6];
            _refSize = trailer[7];
            _count = (long)BinaryPrimitives.ReadUInt64BigEndian(trailer[8..]);
            _top = (long)BinaryPrimitives.ReadUInt64BigEndian(trailer[16..]);
            _table = (long)BinaryPrimitives.ReadUInt64BigEndian(trailer[24..]);
            if (_offsetSize is < 1 or > 8 || _refSize is < 1 or > 8 || _count <= 0 || _count > MaxValues
                || _top < 0 || _top >= _count || _table < 8 || _table + _count * _offsetSize > bytes.Length - 32)
                throw Damaged();
        }

        public object? ReadDocument() => ReadObject(_top, 0, []);

        private object? ReadObject(long index, int depth, HashSet<long> inside)
        {
            if (index < 0 || index >= _count)
                throw Damaged();
            if (depth > DataTree.MaxDepth || ++_values > MaxValues)
                throw new InvalidDataException("The property list is too large or nests too deeply.");
            if (!inside.Add(index))
                throw new InvalidDataException("The property list refers to itself.");
            try
            {
                var at = OffsetOf(index);
                var marker = _bytes[at];
                var type = marker >> 4;
                var info = marker & 0xF;
                var body = at + 1L;
                switch (type)
                {
                    case 0x0:
                        return info switch { 0x8 => false, 0x9 => true, _ => null };
                    case 0x1 when info <= 4:
                        return IntegerAt(body, 1 << info);
                    case 0x2 when info is 2 or 3:
                        return RealAt(body, 1 << info);
                    case 0x3 when info == 0x3:
                        Need(body, 8);
                        var date = AppleEpoch.AddSeconds(BinaryPrimitives.ReadDoubleBigEndian(_bytes.AsSpan((int)body, 8)));
                        return new DataDate(date.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
                    case 0x4:
                        var dataLength = Length(ref body, info);
                        Need(body, dataLength);
                        return Convert.ToBase64String(_bytes, (int)body, (int)dataLength);
                    case 0x5:
                        var asciiLength = Length(ref body, info);
                        Need(body, asciiLength);
                        return Encoding.ASCII.GetString(_bytes, (int)body, (int)asciiLength);
                    case 0x6:
                        var textLength = Length(ref body, info);
                        Need(body, textLength * 2);
                        return Encoding.BigEndianUnicode.GetString(_bytes, (int)body, (int)textLength * 2);
                    case 0x8:
                        return UnsignedAt(body, info + 1);
                    case 0xA or 0xB or 0xC:
                        var count = Length(ref body, info);
                        var list = new List<object?>();
                        for (var i = 0; i < count; i++)
                            list.Add(ReadObject(RefAt(body + i * _refSize), depth + 1, inside));
                        return list;
                    case 0xD:
                        var entries = Length(ref body, info);
                        var map = new DataMap();
                        for (var i = 0; i < entries; i++)
                        {
                            var key = ReadObject(RefAt(body + i * _refSize), depth + 1, inside);
                            map[DataTree.Text(key)] = ReadObject(RefAt(body + (entries + i) * _refSize), depth + 1, inside);
                        }
                        return map;
                    default:
                        throw Damaged();
                }
            }
            finally
            {
                inside.Remove(index);
            }
        }

        /// <summary>A length stored after a marker: its low nibble, or an integer object when that is 0xF.</summary>
        private long Length(ref long body, int info)
        {
            if (info != 0xF)
                return info;
            var at = OffsetOf(RefAt(body));
            body += _refSize;
            if ((_bytes[at] >> 4) != 0x1)
                throw Damaged();
            var size = 1 << (_bytes[at] & 0xF);
            if (size > 8)
                throw Damaged();
            return UnsignedAt(at + 1L, size);
        }

        private long OffsetOf(long index)
        {
            // The offset table sits after the objects, so this read is bounded by the trailer, not by _table.
            var at = _table + index * _offsetSize;
            if (index < 0 || index >= _count || at + _offsetSize > _bytes.Length - 32)
                throw Damaged();
            long offset = 0;
            for (var i = 0; i < _offsetSize; i++)
                offset = (offset << 8) | _bytes[at + i];
            if (offset < 8 || offset >= _table)
                throw Damaged();
            return offset;
        }

        private long RefAt(long position)
        {
            Need(position, _refSize);
            return UnsignedAt(position, _refSize);
        }

        private object IntegerAt(long position, int size)
        {
            if (size is 0 or > 16)
                throw Damaged();
            Need(position, size);
            if (size <= 8)
                return UnsignedAt(position, size);
            return new BigInteger(_bytes.AsSpan((int)position, size), isUnsigned: false, isBigEndian: true);
        }

        private double RealAt(long position, int size)
        {
            Need(position, size);
            return size switch
            {
                4 => BinaryPrimitives.ReadSingleBigEndian(_bytes.AsSpan((int)position, 4)),
                8 => BinaryPrimitives.ReadDoubleBigEndian(_bytes.AsSpan((int)position, 8)),
                _ => throw Damaged(),
            };
        }

        private long UnsignedAt(long position, int size)
        {
            Need(position, size);
            long value = 0;
            for (var i = 0; i < size; i++)
                value = (value << 8) | _bytes[position + i];
            return value;
        }

        private void Need(long position, long size)
        {
            if (position < 0 || size < 0 || position + size > _table)
                throw Damaged();
        }

        private static InvalidDataException Damaged() => new("The property list is damaged.");
    }
}
