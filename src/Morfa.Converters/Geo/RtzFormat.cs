// RTZ route exchange XML (IEC 61174) in and out. Reading accepts RTZ 1.0, 1.1 and 1.2 (matched on <route> in one of
// the three CIRM namespaces) and turns the waypoints into one route LineString (with gpx_type="route", the route name
// and per-point names when there are at least two waypoints) plus one Point feature per waypoint carrying id, name,
// radius and leg geometryType. Schedules and extensions are ignored. Writing emits RTZ 1.0 (UTF-8) to a temp file
// beside the output and moves it into place only on success. Positions are WGS 84 decimal degrees.

using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Morfa.Converters.Geo;

internal static class RtzFormat
{
    public const string Rtz10 = "http://www.cirm.org/RTZ/1/0";
    public const string Rtz11 = "http://www.cirm.org/RTZ/1/1";
    public const string Rtz12 = "http://www.cirm.org/RTZ/1/2";

    /// <summary>The largest .rtz file read: real voyage routes are kilobytes.</summary>
    public const long MaxFileBytes = 64L << 20;

    /// <summary>Most waypoints read from or written to one route.</summary>
    public const int MaxWaypoints = 100_000;

    private static readonly string[] Supported = [Rtz10, Rtz11, Rtz12];

    public static GeoDataset Read(string path, CancellationToken cancellationToken)
    {
        if (new FileInfo(path).Length > MaxFileBytes)
            throw new InvalidDataException("The RTZ route is too large.");
        XDocument document;
        using (var stream = File.OpenRead(path))
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using var reader = XmlReader.Create(stream, settings);
            document = XDocument.Load(reader);
        }
        var root = document.Root;
        if (root is null || root.Name.LocalName != "route" || !Supported.Contains(root.Name.NamespaceName))
            throw new InvalidDataException("This is not an RTZ route file (no <route> in a CIRM namespace).");

        var dataset = new GeoDataset { Name = Path.GetFileNameWithoutExtension(path) };
        var routeName = root.Elements().FirstOrDefault(e => e.Name.LocalName == "routeInfo")?.Attribute("routeName")?.Value;
        var line = new List<Coord>();
        var names = new List<object?>();
        var count = 0;
        foreach (var waypoint in root.Descendants().Where(e => e.Name.LocalName == "waypoint"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (++count > MaxWaypoints)
                throw new InvalidDataException("The RTZ route has more waypoints than Morfa can hold.");
            if (waypoint.Elements().FirstOrDefault(e => e.Name.LocalName == "position") is not { } position)
                continue;
            if (!double.TryParse(position.Attribute("lat")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
                || !double.TryParse(position.Attribute("lon")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var lon)
                || !double.IsFinite(lat) || !double.IsFinite(lon) || lat is < -90 or > 90 || lon is < -180 or > 180)
                continue;
            var coordinate = new Coord(lon, lat);
            line.Add(coordinate);
            var properties = new List<KeyValuePair<string, object?>>();
            if (waypoint.Attribute("id")?.Value is { Length: > 0 } id)
                properties.Add(new("id", id));
            if (waypoint.Attribute("name")?.Value is { Length: > 0 } name)
            {
                properties.Add(new("name", name));
                names.Add(name);
            }
            if (double.TryParse(waypoint.Attribute("radius")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var radius))
                properties.Add(new("radius", radius));
            if (waypoint.Descendants().FirstOrDefault(e => e.Name.LocalName == "leg")?.Attribute("geometryType")?.Value is { Length: > 0 } geometry)
                properties.Add(new("geometryType", geometry));
            dataset.Features.Add(new GeoFeature(new GeoPoint(coordinate), properties));
        }
        if (line.Count >= 2)
        {
            var properties = new List<KeyValuePair<string, object?>> { new("gpx_type", "route") };
            if (routeName is { Length: > 0 })
                properties.Add(new("name", routeName));
            if (names.Count == line.Count)
                properties.Add(new("point_names", string.Join(", ", names)));
            dataset.Features.Insert(0, new GeoFeature(new GeoLineString(line), properties));
        }
        return dataset;
    }

    public static void Write(GeoDataset dataset, string path, CancellationToken cancellationToken)
    {
        var coordinates = dataset.Features
            .SelectMany(feature => feature.Geometry?.Coordinates() ?? [])
            .Take(MaxWaypoints)
            .ToList();
        if (coordinates.Count == 0)
            throw new InvalidDataException("Nothing to write as an RTZ route: the data has no positions.");
        var temporary = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            var settings = new XmlWriterSettings { Indent = true, Encoding = new System.Text.UTF8Encoding(false) };
            using (var writer = XmlWriter.Create(temporary, settings))
            {
                writer.WriteStartDocument();
                writer.WriteStartElement("route", Rtz10);
                writer.WriteAttributeString("version", "1.0");
                writer.WriteStartElement("routeInfo");
                writer.WriteAttributeString("routeName", dataset.Name.Length > 0 ? dataset.Name : "Route");
                writer.WriteEndElement();
                writer.WriteStartElement("waypoints");
                var number = 1;
                foreach (var coordinate in coordinates)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    writer.WriteStartElement("waypoint");
                    writer.WriteAttributeString("id", number.ToString(CultureInfo.InvariantCulture));
                    writer.WriteAttributeString("name", $"WP {number}");
                    writer.WriteStartElement("position");
                    writer.WriteAttributeString("lat", coordinate.Y.ToString("0.#######", CultureInfo.InvariantCulture));
                    writer.WriteAttributeString("lon", coordinate.X.ToString("0.#######", CultureInfo.InvariantCulture));
                    writer.WriteEndElement();
                    writer.WriteEndElement();
                    number++;
                }
                writer.WriteEndElement();
                writer.WriteEndElement();
                writer.WriteEndDocument();
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }
}
