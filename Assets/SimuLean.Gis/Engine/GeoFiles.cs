using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using SimuLean.Data;

namespace SimuLean.Gis
{
    /// <summary>
    /// Reads roads and places from a map file: <b>GeoJSON</b> (lines are roads, points are places; what a GIS program or a
    /// public data service exports) or <b>OpenStreetMap XML</b> (<c>.osm</c>: ways with a <c>highway</c> tag are roads, nodes with the
    /// asked tag are places, and pieces of ground with it, at their middle). Nothing is chosen or dropped here except what is neither; <see cref="RoadImport"/> does that.
    /// </summary>
    public static class GeoFiles
    {
        /// <summary>Reads a file, told apart by its content. <paramref name="placeTag"/>: which points are places, <c>key</c> or
        /// <c>key=value</c> (null: every point of a GeoJSON file, none of an OpenStreetMap one). <paramref name="shapes"/>: the
        /// pieces of ground too (the polygons of a GeoJSON file, the buildings of an OpenStreetMap one).</summary>
        public static GeoMap Read(string path, string placeTag = null, bool shapes = false)
        {
            try
            {
                var map = Parse(TextOf(path), placeTag, shapes);
                map.ReadFrom(Path.GetFileName(path));
                return map;
            }
            catch (FormatException e) { throw new FormatException($"'{Path.GetFileName(path)}': {e.Message}", e); }
        }

        // In the encoding it says, else in UTF-8; what is in neither is refused: a place would be called otherwise.
        private static string TextOf(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            var encoding = (Encoding)new UTF8Encoding(false, true);
            var said = Regex.Match(Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 200)), @"^[^<]*<\?xml[^>]*\bencoding\s*=\s*[""']([\w.:\-]+)");
            if (said.Success)
                try { encoding = Encoding.GetEncoding(said.Groups[1].Value, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback); }
                catch (ArgumentException e) { throw new FormatException($"its encoding '{said.Groups[1].Value}' is not known here: save it in UTF-8.", e); }
            try { using (var r = new StreamReader(new MemoryStream(bytes), encoding, true)) return r.ReadToEnd(); }
            catch (DecoderFallbackException e) { throw new FormatException("its text is not in UTF-8: save it in UTF-8 (accents would be lost).", e); }
        }

        /// <summary>Reads the text of a file (<see cref="Read"/>).</summary>
        public static GeoMap Parse(string text, string placeTag = null, bool shapes = false)
        {
            string start = (text ?? "").TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            if (start.StartsWith("{", StringComparison.Ordinal)) return ParseGeoJson(start, placeTag, shapes);
            if (start.StartsWith("<", StringComparison.Ordinal)) return ParseOsm(start, placeTag, shapes);
            if (start.Length == 0) throw new FormatException("it is empty.");
            throw new FormatException("neither GeoJSON nor OpenStreetMap XML (a compressed .pbf, a shapefile: export it as GeoJSON).");
        }

        // ── GeoJSON ──────────────────────────────────────────────────────────

        private static GeoMap ParseGeoJson(string text, string placeTag, bool shapes)
        {
            object parsed;
            try { parsed = MiniJson.Parse(text); }
            catch (Exception e) when (!(e is OutOfMemoryException)) { throw new FormatException("not valid JSON: " + e.Message, e); }
            var root = parsed as Dictionary<string, object> ?? throw new FormatException("the JSON is not an object.");
            // the standard has one system, longitude and latitude; older files may name it
            string crs = root.GetObject("crs")?.GetObject("properties")?.GetString("name");
            if (crs != null && crs.IndexOf("CRS84", StringComparison.OrdinalIgnoreCase) < 0 && !crs.EndsWith("4326", StringComparison.Ordinal)
                && !crs.EndsWith("4258", StringComparison.Ordinal))   // Europe's ETRS89: the same degrees within a metre
                throw new FormatException($"its coordinates are in '{crs}'; export it in WGS84 longitude and latitude (EPSG:4326).");
            var map = new GeoMap();
            var isPlace = PlaceTest(placeTag);
            switch (root.GetString("type"))
            {
                case "FeatureCollection":
                    foreach (var f in root.GetList("features") ?? new List<object>())
                        if (f is Dictionary<string, object> feature) Feature(map, feature, isPlace, shapes);
                    break;
                case "Feature": Feature(map, root, isPlace, shapes); break;
                default: throw new FormatException($"GeoJSON of type '{root.GetString("type")}': a FeatureCollection was expected.");
            }
            return map;
        }

        // the test of a tag, key or key=value (null: none was asked for)
        private static Func<Dictionary<string, string>, bool> PlaceTest(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) return null;
            int eq = tag.IndexOf('=');
            string key = (eq > 0 ? tag.Substring(0, eq) : tag).Trim(), value = eq > 0 ? tag.Substring(eq + 1).Trim() : null;
            return tags => tags.TryGetValue(key, out string v) && (value == null || v == value);
        }

        private static void Feature(GeoMap map, Dictionary<string, object> feature, Func<Dictionary<string, string>, bool> isPlace, bool shapes)
        {
            var geometry = feature.GetObject("geometry");
            if (geometry == null) return;
            var tags = new Dictionary<string, string>(StringComparer.Ordinal);
            void Add(Dictionary<string, object> from)
            {
                if (from == null) return;
                foreach (var kv in from)
                    if (kv.Value is Dictionary<string, object> inner) { if (kv.Key == "tags") Add(inner); }
                    else if (kv.Value != null && !(kv.Value is List<object>)) tags[kv.Key] = Convert.ToString(kv.Value, CultureInfo.InvariantCulture);
            }
            Add(feature.GetObject("properties"));
            var c = geometry.GetList("coordinates") ?? new List<object>();
            switch (geometry.GetString("type"))
            {
                case "LineString": Line(map, c, tags); break;
                case "MultiLineString":
                    foreach (var line in c) Line(map, line as List<object>, tags);
                    break;
                case "Point": Point(c); break;
                case "MultiPoint":
                    foreach (var p in c) Point(p as List<object>);
                    break;
                case "Polygon" when shapes: Shape(c); break;
                case "MultiPolygon" when shapes:
                    foreach (var p in c) Shape(p as List<object>);
                    break;
                case "Polygon" when isPlace != null && isPlace(tags): Ground(c); break;
                case "MultiPolygon" when isPlace != null && isPlace(tags): Ground(c.Count > 0 ? c[0] as List<object> : null); break;
                default:
                    string type = geometry.GetString("type") ?? "(none)";
                    map.NotRead[type] = map.NotRead.TryGetValue(type, out int n) ? n + 1 : 1;
                    break;
            }
            // a piece of ground that is a place: at the middle of its outline
            void Ground(List<object> rings)
            {
                var outline = new List<GeoPoint>();
                foreach (var p in (rings != null && rings.Count > 0 ? rings[0] as List<object> : null) ?? new List<object>()) outline.Add(PointOf(p as List<object>));
                if (outline.Count == 0) return;
                tags.TryGetValue("name", out string name);
                var place = new GeoPlace { Name = name, At = MiddleOf(outline) };
                foreach (var t in tags) place.Tags[t.Key] = t.Value;
                map.Places.Add(place);
            }
            void Shape(List<object> rings)
            {
                if (rings == null || rings.Count == 0) return;
                var s = new GeoShape();
                foreach (var ring in rings)
                {
                    var points = new List<GeoPoint>();
                    foreach (var p in ring as List<object> ?? new List<object>()) points.Add(PointOf(p as List<object>));
                    if (points.Count > 2) s.Rings.Add(points);
                    else if (s.Rings.Count == 0) return;        // (no outline: nothing to have holes in)
                }
                foreach (var t in tags) s.Tags[t.Key] = t.Value;
                map.Shapes.Add(s);
            }
            void Point(List<object> at)
            {
                tags.TryGetValue("name", out string name);
                var place = new GeoPlace { Name = name };
                foreach (var t in tags) place.Tags[t.Key] = t.Value;
                if (isPlace == null || isPlace(tags)) { place.At = PointOf(at); map.Places.Add(place); return; }
                try { place.At = PointOf(at); } catch (FormatException) { }     // (nothing is made of it)
                map.LeftOut.Add(place);
            }
        }

        private static void Line(GeoMap map, List<object> points, Dictionary<string, string> tags)
        {
            if (points == null || points.Count < 2) return;
            var road = new GeoRoad();
            foreach (var p in points) road.Points.Add(PointOf(p as List<object>));
            foreach (var t in tags) road.Tags[t.Key] = t.Value;
            map.Roads.Add(road);
        }

        private static GeoPoint PointOf(List<object> c)
        {
            if (c == null || c.Count < 2 || !Number(c[0], out double lon) || !Number(c[1], out double lat))
                throw new FormatException("a point without two numbers.");
            return Checked(lon, lat);
        }

        private static bool Number(object o, out double v)
        {
            v = o is double d ? d : o is long l ? l : double.NaN;
            return !double.IsNaN(v);
        }

        // The middle of the rectangle round some points.
        private static GeoPoint MiddleOf(List<GeoPoint> points)
        {
            double w = 0, e = 0, s = points[0].Lat, n = s, from = points[0].Lon;
            foreach (var p in points)
            {
                double east = GeoPoint.Turn(p.Lon - from);
                w = Math.Min(w, east); e = Math.Max(e, east); s = Math.Min(s, p.Lat); n = Math.Max(n, p.Lat);
            }
            return new GeoPoint(GeoPoint.Turn(from + (w + e) / 2), (s + n) / 2);
        }

        private static GeoPoint Checked(double lon, double lat)
        {
            if (!(Math.Abs(lon) <= 180 && Math.Abs(lat) <= 90))
                throw new FormatException(string.Format(CultureInfo.InvariantCulture,
                    "the point ({0}, {1}) is not a longitude and a latitude in degrees; export the data in WGS84 (EPSG:4326).", lon, lat));
            return new GeoPoint(lon, lat);
        }

        // ── OpenStreetMap XML ────────────────────────────────────────────────

        private static GeoMap ParseOsm(string text, string placeTag, bool shapes)
        {
            var map = new GeoMap();
            var isPlace = PlaceTest(placeTag);
            var points = new Dictionary<string, GeoPoint>(StringComparer.Ordinal);
            var ways = new List<GeoRoad>();
            var wayOf = new Dictionary<string, GeoRoad>(StringComparer.Ordinal);
            var groups = new List<Group>();
            try
            {
                using (var x = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, IgnoreComments = true, IgnoreWhitespace = true }))
                {
                    x.MoveToContent();
                    if (x.Name != "osm") throw new FormatException($"XML of '{x.Name}': an OpenStreetMap file starts with 'osm'.");
                    GeoRoad way = null;
                    Group group = null;
                    GeoPlace node = null;
                    while (x.Read())
                    {
                        if (x.NodeType == XmlNodeType.EndElement)
                        {
                            if (x.Name == "node") EndNode();
                            else if (x.Name == "way") { if (way != null) ways.Add(way); way = null; }
                            else if (x.Name == "relation") { if (group != null) groups.Add(group); group = null; }
                            continue;
                        }
                        if (x.NodeType != XmlNodeType.Element) continue;
                        switch (x.Name)
                        {
                            case "node":
                                if (x.GetAttribute("lat") == null || Deleted(x)) break;
                                string id = Id(x, "id");
                                node = new GeoPlace { At = Checked(Degrees(x, "lon"), Degrees(x, "lat")) };
                                points[id] = node.At;
                                if (x.IsEmptyElement) node = null;
                                break;
                            case "way":
                                way = new GeoRoad { PointIds = new List<string>() };
                                if (x.IsEmptyElement || Deleted(x)) way = null;
                                else if (x.GetAttribute("id") is string own) wayOf[own] = way;
                                break;
                            case "relation": group = !x.IsEmptyElement && !Deleted(x) ? new Group() : null; break;
                            case "member":
                                if (group != null && x.GetAttribute("type") == "way") group.Ways.Add((Id(x, "ref"), x.GetAttribute("role") == "inner"));
                                break;
                            case "nd":
                                if (way == null) break;
                                string of = Id(x, "ref");
                                way.PointIds.Add(of);
                                if (x.GetAttribute("lat") != null) points[of] = Checked(Degrees(x, "lon"), Degrees(x, "lat"));   // a query that puts them here
                                break;
                            case "tag":
                                var tags = way?.Tags ?? node?.Tags ?? group?.Tags;
                                if (tags != null) tags[x.GetAttribute("k") ?? ""] = x.GetAttribute("v") ?? "";
                                break;
                        }
                    }
                    void EndNode()
                    {
                        if (node != null && isPlace != null && isPlace(node.Tags))
                        {
                            node.Tags.TryGetValue("name", out string name);
                            node.Name = name;
                            map.Places.Add(node);
                        }
                        else if (node != null && !shapes) map.Offer(node.Tags);
                        node = null;
                    }
                }
            }
            catch (XmlException e) { throw new FormatException("not valid XML: " + e.Message, e); }
            if (isPlace != null)
                foreach (var (tags, outline) in Grounds(ways, wayOf, groups, points, isPlace))
                {
                    tags.TryGetValue("name", out string name);
                    var place = new GeoPlace { Name = name, At = MiddleOf(outline) };
                    foreach (var t in tags) place.Tags[t.Key] = t.Value;
                    map.Places.Add(place);
                }
            if (map.Places.Count > 0) map.Offered.Clear();      // the tag is a good one: what lacks it is not asked for
            else if (!shapes)
            {
                foreach (var (tags, _) in Grounds(ways, wayOf, groups, points, t => GeoMap.ShopOrAmenity(t) != null)) map.Offer(tags);
                if (isPlace != null) map.NothingHas[""] = placeTag.Trim();
            }
            foreach (var w in ways)
            {
                if (!w.Tags.ContainsKey("highway")) continue;
                // an extract cut at its edge names nodes it does not hold: the road breaks there
                GeoRoad piece = null;
                bool any = false, gap = false, broken = false;
                foreach (string id in w.PointIds)
                {
                    if (!points.TryGetValue(id, out GeoPoint at)) { gap = any; End(); continue; }
                    any = true;
                    broken |= gap;
                    if (piece == null) { piece = new GeoRoad { PointIds = new List<string>() }; foreach (var t in w.Tags) piece.Tags[t.Key] = t.Value; }
                    piece.PointIds.Add(id);
                    piece.Points.Add(at);
                }
                End();
                if (!any && w.PointIds.Count > 0) map.RoadsWithoutPoints++;
                if (broken) map.RoadsBroken++;
                void End()
                {
                    if (piece != null && piece.Points.Count > 1) map.Roads.Add(piece);
                    piece = null;
                }
            }
            if (shapes) Buildings(map, ways, wayOf, groups, points);
            return map;
        }

        private static bool Closed(GeoRoad way) => way.PointIds.Count > 3 && way.PointIds[0] == way.PointIds[way.PointIds.Count - 1];

        // What is drawn with an outline and passes the test (a supermarket is a building as often as a point), each once.
        private static List<(Dictionary<string, string> tags, List<GeoPoint> outline)> Grounds(List<GeoRoad> ways, Dictionary<string, GeoRoad> wayOf, List<Group> groups, Dictionary<string, GeoPoint> points, Func<Dictionary<string, string>, bool> isPlace)
        {
            var found = new List<(Dictionary<string, string>, List<GeoPoint>)>();
            var taken = new HashSet<GeoRoad>();
            foreach (var g in groups)
            {
                if (!isPlace(g.Tags) || !g.Tags.TryGetValue("type", out string type) || type != "multipolygon") continue;
                var ids = new List<string>();
                foreach (var m in g.Ways) if (!m.inner && wayOf.TryGetValue(m.way, out var w)) { ids.AddRange(w.PointIds); taken.Add(w); }
                Add(g.Tags, ids);
            }
            foreach (var w in ways)
                if (!taken.Contains(w) && Closed(w) && isPlace(w.Tags)) Add(w.Tags, w.PointIds);
            return found;
            void Add(Dictionary<string, string> tags, List<string> ids)
            {
                var outline = ids.FindAll(points.ContainsKey).ConvertAll(i => points[i]);
                if (outline.Count > 0) found.Add((tags, outline));
            }
        }

        // a shape made of several lines
        private sealed class Group
        {
            public readonly List<(string way, bool inner)> Ways = new List<(string, bool)>();
            public readonly Dictionary<string, string> Tags = new Dictionary<string, string>(StringComparer.Ordinal);
        }

        // The buildings of an OpenStreetMap file: a closed line, or a relation of outlines and holes. One the file does not hold whole is left out.
        private static void Buildings(GeoMap map, List<GeoRoad> ways, Dictionary<string, GeoRoad> wayOf, List<Group> groups, Dictionary<string, GeoPoint> points)
        {
            // a line may be tagged as the building its relation is: once is enough
            var taken = new HashSet<GeoRoad>();
            foreach (var g in groups)
            {
                if (!g.Tags.ContainsKey("building") || !g.Tags.TryGetValue("type", out string type) || type != "multipolygon") continue;
                var inner = Closed(g, true);
                foreach (var outer in Closed(g, false))
                    Add(g.Tags, outer, inner.FindAll(h => Around(outer.ConvertAll(i => points[i]), points[h.Find(i => !outer.Contains(i)) ?? h[0]])));
            }
            foreach (var w in ways)
                if (!taken.Contains(w) && w.Tags.ContainsKey("building") && w.PointIds.Count > 3 && w.PointIds[0] == w.PointIds[w.PointIds.Count - 1] && w.PointIds.TrueForAll(points.ContainsKey))
                    Add(w.Tags, w.PointIds, new List<List<string>>());
            void Add(Dictionary<string, string> tags, List<string> outer, List<List<string>> inner)
            {
                var s = new GeoShape();
                s.Rings.Add(outer.ConvertAll(i => points[i]));
                foreach (var h in inner) s.Rings.Add(h.ConvertAll(i => points[i]));
                foreach (var t in tags) s.Tags[t.Key] = t.Value;
                map.Shapes.Add(s);
            }
            // the lines of a relation end to end, either way round
            List<List<string>> Closed(Group g, bool inner)
            {
                var left = new List<(List<string> ids, GeoRoad way)>();
                foreach (var m in g.Ways)
                    if (m.inner == inner && wayOf.TryGetValue(m.way, out var w) && w.PointIds.Count > 1 && w.PointIds.TrueForAll(points.ContainsKey)) left.Add((new List<string>(w.PointIds), w));
                var rings = new List<List<string>>();
                while (left.Count > 0)
                {
                    var (ring, first) = left[0];
                    var of = new List<GeoRoad> { first };
                    left.RemoveAt(0);
                    while (ring[0] != ring[ring.Count - 1])
                    {
                        string end = ring[ring.Count - 1];
                        int i = left.FindIndex(l => l.ids[0] == end || l.ids[l.ids.Count - 1] == end);
                        if (i < 0) break;
                        var (next, way) = left[i];
                        of.Add(way);
                        left.RemoveAt(i);
                        if (next[0] != end) next.Reverse();
                        ring.AddRange(next.GetRange(1, next.Count - 1));
                    }
                    if (ring.Count > 3 && ring[0] == ring[ring.Count - 1])
                    {
                        rings.Add(ring);
                        if (!inner) taken.UnionWith(of);
                    }
                }
                return rings;
            }
        }

        internal static bool Around(List<GeoPoint> ring, GeoPoint p)
        {
            bool inside = false;
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
                if (ring[i].Lat > p.Lat != ring[j].Lat > p.Lat && p.Lon < (ring[j].Lon - ring[i].Lon) * (p.Lat - ring[i].Lat) / (ring[j].Lat - ring[i].Lat) + ring[i].Lon) inside = !inside;
            return inside;
        }

        // marked in an editor and not sent yet
        private static bool Deleted(XmlReader x) => x.GetAttribute("action") == "delete";

        private static string Id(XmlReader x, string attribute)
            => x.GetAttribute(attribute) ?? throw new FormatException($"a '{x.Name}' without its {attribute}.");

        private static double Degrees(XmlReader x, string attribute)
            => double.TryParse(x.GetAttribute(attribute), NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
                ? v : throw new FormatException($"node {x.GetAttribute("id")} without a {attribute}.");
    }
}
