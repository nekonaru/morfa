// OpenStreetMap .osm XML: nodes become points (with their tags), ways become lines, and closed ways with area tags
// become polygons. Relations and untagged nodes are left out. Read with a streaming XML reader, so a big extract is
// not loaded as a tree.

using System.Xml;

namespace Morfa.Converters.Geo;

internal static class OsmFormat
{
    /// <summary>Most features kept; a whole-planet extract has more than memory allows.</summary>
    public const int MaxFeatures = 2_000_000;

    /// <summary>Tags that make a closed way an area rather than a loop of a road.</summary>
    private static readonly string[] AreaTags =
        ["building", "landuse", "natural", "leisure", "amenity", "shop", "tourism", "water", "waterway", "area",
            "boundary", "place", "power", "historic", "military", "office", "public_transport"];

    public static GeoDataset Read(string path, CancellationToken cancellationToken)
    {
        var dataset = new GeoDataset { Name = Path.GetFileNameWithoutExtension(path) };
        var nodes = new Dictionary<long, Coord>();
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        using var stream = File.OpenRead(path);
        using var xml = XmlReader.Create(stream, settings);
        List<KeyValuePair<string, object?>>? tags = null;
        List<long>? refs = null;
        long id = 0;
        double lat = double.NaN, lon = double.NaN;
        var elements = 0;
        while (xml.Read())
        {
            if (++elements % 50_000 == 0)
                cancellationToken.ThrowIfCancellationRequested();
            if (xml.NodeType == XmlNodeType.EndElement)
            {
                End(xml.LocalName);
                continue;
            }
            if (xml.NodeType != XmlNodeType.Element)
                continue;
            switch (xml.LocalName)
            {
                case "node":
                    id = Long(xml.GetAttribute("id"));
                    lat = Double(xml.GetAttribute("lat"));
                    lon = Double(xml.GetAttribute("lon"));
                    if (double.IsFinite(lat) && double.IsFinite(lon))
                        nodes[id] = new Coord(lon, lat);
                    tags = [];
                    break;
                case "way":
                    refs = [];
                    tags = [];
                    break;
                case "tag" when tags is not null:
                    var key = xml.GetAttribute("k");
                    if (!string.IsNullOrEmpty(key))
                        tags.Add(new KeyValuePair<string, object?>(key, xml.GetAttribute("v")));
                    break;
                case "nd" when refs is not null:
                    refs.Add(Long(xml.GetAttribute("ref")));
                    break;
            }
            if (xml.IsEmptyElement)
                End(xml.LocalName);

            void End(string name)
            {
                if (name == "node" && tags is { Count: > 0 } && nodes.TryGetValue(id, out var point))
                {
                    Add(new GeoPoint(point), tags);
                    tags = null;
                }
                else if (name == "way" && refs is { Count: > 1 } wayRefs && tags is not null)
                {
                    var line = wayRefs.Select(r => nodes.TryGetValue(r, out var c) ? c : (Coord?)null).ToList();
                    if (!line.Contains(null))
                    {
                        var points = line.Select(c => c!.Value).ToList();
                        var closed = wayRefs[0] == wayRefs[^1] && points.Count > 3;
                        var area = closed && (tags.Any(t => Array.Exists(AreaTags, a => a.Equals(t.Key, StringComparison.Ordinal)))
                            || tags.Any(t => t.Key == "area" && t.Value as string == "yes"));
                        Add(area ? new GeoPolygon([points]) : new GeoLineString(points), tags);
                    }
                    refs = null;
                    tags = null;
                }
            }
        }
        return dataset;

        void Add(GeoGeometry geometry, List<KeyValuePair<string, object?>> properties)
        {
            if (dataset.Features.Count >= MaxFeatures)
                throw new InvalidDataException("The OpenStreetMap file has more features than Morfa can hold.");
            dataset.Features.Add(new GeoFeature(geometry, properties));
        }
    }

    private static long Long(string? text) => long.TryParse(text, out var value) ? value : 0;

    private static double Double(string? text) =>
        double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value)
            ? value
            : double.NaN;
}
