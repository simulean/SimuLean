using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Data;

namespace SimuLean.Gis
{
    /// <summary>A point on the Earth: longitude and latitude in degrees (WGS84, what GeoJSON and OpenStreetMap use).</summary>
    public struct GeoPoint : IEquatable<GeoPoint>
    {
        public double Lon, Lat;

        public GeoPoint(double lon, double lat) { Lon = lon; Lat = lat; }

        public bool Equals(GeoPoint other) => Lon == other.Lon && Lat == other.Lat;
        public override bool Equals(object o) => o is GeoPoint p && Equals(p);
        public override int GetHashCode() => Lon.GetHashCode() * 397 ^ Lat.GetHashCode();

        /// <summary>The distance to another point along the ellipsoid, in metres. For points of one region (tens of
        /// kilometres): the radii of curvature are those half way between the two.</summary>
        public double DistanceTo(GeoPoint other)
        {
            Radii((Lat + other.Lat) / 2, out double meridian, out double parallel);
            double north = (other.Lat - Lat) * Deg * meridian, east = Turn(other.Lon - Lon) * Deg * parallel;
            return Math.Sqrt(north * north + east * east);
        }

        internal const double Deg = Math.PI / 180;

        /// <summary>Degrees of longitude the short way round: a road over the 180° meridian does not go round the Earth.</summary>
        internal static double Turn(double degrees) => degrees > 180 ? degrees - 360 : degrees < -180 ? degrees + 360 : degrees;

        /// <summary>The point a <paramref name="share"/> of the way to another.</summary>
        internal GeoPoint Towards(GeoPoint other, double share) => new GeoPoint(Turn(Lon + share * Turn(other.Lon - Lon)), Lat + share * (other.Lat - Lat));

        // metres per radian of latitude and of longitude at a latitude (WGS84)
        internal static void Radii(double lat, out double meridian, out double parallel)
        {
            const double a = 6378137.0, f = 1 / 298.257223563, e2 = f * (2 - f);
            double sin = Math.Sin(lat * Deg), w = 1 - e2 * sin * sin;
            meridian = a * (1 - e2) / (w * Math.Sqrt(w));
            parallel = a / Math.Sqrt(w) * Math.Cos(lat * Deg);
        }
    }

    /// <summary>Metres east and north of an origin, for drawing a region: true at the origin's latitude, one per cent off some
    /// 70 km north or south of it. Lengths are never taken from it (<see cref="GeoPoint.DistanceTo"/>).</summary>
    public sealed class GeoProjection
    {
        private readonly double meridian, parallel;

        public GeoProjection(GeoPoint origin)
        {
            Origin = origin;
            GeoPoint.Radii(origin.Lat, out meridian, out parallel);
        }

        public GeoPoint Origin { get; }

        public void ToMetres(GeoPoint p, out double east, out double north)
        {
            east = GeoPoint.Turn(p.Lon - Origin.Lon) * GeoPoint.Deg * parallel;
            north = (p.Lat - Origin.Lat) * GeoPoint.Deg * meridian;
        }

        public GeoPoint ToGeo(double east, double north)
            => new GeoPoint(GeoPoint.Turn(Origin.Lon + east / parallel / GeoPoint.Deg), Origin.Lat + north / meridian / GeoPoint.Deg);

        /// <summary>The metres of the ground in one drawn eastwards at a latitude.</summary>
        internal double Across(double lat) { GeoPoint.Radii(lat, out _, out double there); return Math.Max(0.01, there / parallel); }
    }

    /// <summary>A road of a map as the file has it: its points in order and what the file says of it.</summary>
    public sealed class GeoRoad
    {
        public List<GeoPoint> Points { get; } = new List<GeoPoint>();
        /// <summary>The file's own id of each point (null: the file has none; points at the same coordinates are then the
        /// same point).</summary>
        public List<string> PointIds { get; set; }
        /// <summary>The name of the file it was read from (null: none).</summary>
        public string File { get; set; }
        /// <summary>Its properties (GeoJSON) or tags (OpenStreetMap).</summary>
        public Dictionary<string, string> Tags { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
    }

    /// <summary>A place of a map: a depot, a customer, a plant.</summary>
    public sealed class GeoPlace
    {
        public string Name { get; set; }
        /// <summary>The name of the file it was read from (null: none).</summary>
        public string File { get; set; }
        public GeoPoint At { get; set; }
        public Dictionary<string, string> Tags { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
    }

    /// <summary>A piece of ground of a map with an outline: a building.</summary>
    public sealed class GeoShape
    {
        /// <summary>The outline, then the holes in it; each closed or not by its first point again.</summary>
        public List<List<GeoPoint>> Rings { get; } = new List<List<GeoPoint>>();
        public Dictionary<string, string> Tags { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
    }

    /// <summary>What was read from the map files: roads and places.</summary>
    public sealed class GeoMap
    {
        public List<GeoRoad> Roads { get; } = new List<GeoRoad>();
        public List<GeoPlace> Places { get; } = new List<GeoPlace>();

        /// <summary>The pieces of ground with an outline, when they were asked for (<see cref="MapBuildings"/>).</summary>
        public List<GeoShape> Shapes { get; } = new List<GeoShape>();

        /// <summary>Points of the files left out because they lack the tag asked for.</summary>
        public List<GeoPlace> LeftOut { get; } = new List<GeoPlace>();

        /// <summary>By file, the shops and amenities (<c>shop=bakery</c>, how many) of an OpenStreetMap file read without a tag, or with one that
        /// nothing in it has: they are not places then.</summary>
        public Dictionary<string, SortedDictionary<string, int>> Offered { get; } = new Dictionary<string, SortedDictionary<string, int>>(StringComparer.Ordinal);

        /// <summary>By file, the tag asked for that nothing in an OpenStreetMap file has.</summary>
        public Dictionary<string, string> NothingHas { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

        internal void Offer(Dictionary<string, string> tags) { if (ShopOrAmenity(tags) is string tag) Offer("", tag, 1); }

        internal static string ShopOrAmenity(Dictionary<string, string> tags)
        {
            foreach (string key in new[] { "shop", "amenity" })
                if (tags.TryGetValue(key, out string value) && value.Length > 0 && value != "no") return key + "=" + value;
            return null;
        }

        private void Offer(string file, string tag, int count)
        {
            if (!Offered.TryGetValue(file, out var of)) Offered[file] = of = new SortedDictionary<string, int>(StringComparer.Ordinal);
            of[tag] = (of.TryGetValue(tag, out int n) ? n : 0) + count;
        }

        // Everything in it was read from this file.
        internal void ReadFrom(string file)
        {
            foreach (var r in Roads) r.File = file;
            foreach (var p in Places.Concat(LeftOut)) p.File = file;
            if (NothingHas.TryGetValue("", out string tag)) { NothingHas.Remove(""); NothingHas[file] = tag; }
            if (!Offered.TryGetValue("", out var of)) return;
            Offered.Remove("");
            Offered[file] = of;
        }

        /// <summary>Shapes of the files that are neither roads nor places (areas, for instance), by their type.</summary>
        public SortedDictionary<string, int> NotRead { get; } = new SortedDictionary<string, int>(StringComparer.Ordinal);

        /// <summary>Roads of which the files lack every point, and roads that lack some between two they have.</summary>
        public int RoadsWithoutPoints { get; set; }
        /// <inheritdoc cref="RoadsWithoutPoints"/>
        public int RoadsBroken { get; set; }

        /// <summary>What the files hold and was not read, what they lack, and what looks like a mistake.</summary>
        public List<string> Remarks()
        {
            var t = new List<string>();
            foreach (var kv in NotRead) t.Add($"Shapes of type {kv.Key}, {kv.Value}: not read (roads are lines and places are points).");
            foreach (var of in LeftOut.GroupBy(p => p.File ?? "", StringComparer.Ordinal)) t.Add(WithoutTheTag(of.Key, of.ToList()));
            foreach (var kv in Offered) if (!NothingHas.ContainsKey(kv.Key)) t.Add(NotAskedFor(kv.Key, null, kv.Value));
            foreach (var kv in NothingHas) t.Add(NotAskedFor(kv.Key, kv.Value, Offered.TryGetValue(kv.Key, out var of) ? of : null));
            if (RoadsWithoutPoints > 0) t.Add($"Roads whose points are not in the file: {RoadsWithoutPoints}, left out. Ask the server for the points too (in an Overpass query, (._;>;); before out).");
            if (RoadsBroken > 0) t.Add($"Roads that lack points in the middle: {RoadsBroken}. They are cut there, as at the edge of an extract; if it is not its edge, ask for the points too.");
            double longest = 0;
            GeoPoint from = default, to = default;
            foreach (var r in Roads)
                for (int i = 1; i < r.Points.Count; i++)
                    if (r.Points[i - 1].DistanceTo(r.Points[i]) is double d && d > longest) { longest = d; from = r.Points[i - 1]; to = r.Points[i]; }
            if (longest > 300000)
                t.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture, "A road goes {0:0} km straight, from latitude {1:0.####}, longitude {2:0.####} to {3:0.####}, {4:0.####}: a point may be wrong.",
                                    longest / 1000, from.Lat, from.Lon, to.Lat, to.Lon));
            return t;
        }

        // Their names; and, when nothing of that file has the tag, how to take them all: the tag was meant for another file, perhaps.
        private string WithoutTheTag(string file, List<GeoPlace> points)
        {
            string Name(GeoPlace p)
            {
                if (!string.IsNullOrWhiteSpace(p.Name)) return $"'{p.Name}'";
                foreach (var tag in p.Tags) if (tag.Value.Any(char.IsLetter)) return $"'{tag.Key}={tag.Value}'";
                return string.Format(CultureInfo.InvariantCulture, "the one at latitude {0:0.####}, longitude {1:0.####}", p.At.Lat, p.At.Lon);
            }
            string said = $"{(file.Length > 0 ? $"'{file}': " : "")}{points.Count} {(points.Count == 1 ? "point" : "points")} without the tag of the places, left out: " +
                          $"{string.Join(", ", points.Take(5).Select(Name))}{(points.Count > 5 ? $" and {points.Count - 5} more" : "")}.";
            if (file.Length == 0 || Places.Exists(p => p.File == file)) return said;
            return said + $" Nothing in that file has the tag. If its points are the places, give it none: answers={TagOf(file, "")} (in the window, its Tag of the Places empty).";
        }

        // asked: the tag that nothing in the file has (null: none was asked for)
        private static string NotAskedFor(string file, string asked, SortedDictionary<string, int> tags)
        {
            string its = file.Length > 0 ? $"'{file}'" : "The file", nothing = asked != null ? $"{its} has nothing with the tag '{asked}', so no places come from it. " : null;
            if (tags == null) return nothing + "It has no shops nor amenities.";
            var keys = tags.GroupBy(t => t.Key.Substring(0, t.Key.IndexOf('='))).OrderByDescending(k => k.Sum(t => t.Value)).ToList();
            string Of(IGrouping<string, KeyValuePair<string, int>> key)
            {
                var most = key.OrderByDescending(t => t.Value).ToList();
                return $"{key.Key} {key.Sum(t => t.Value)} ({string.Join(", ", most.Take(3).Select(t => $"{t.Key.Substring(key.Key.Length + 1)} {t.Value}"))}{(most.Count > 3 ? "…" : "")})";
            }
            string example = keys[0].OrderByDescending(t => t.Value).First().Key;
            return (nothing != null ? nothing + "It has " : its + " has points or outlines that were not read, as no tag says which are places: ") + string.Join(", ", keys.Select(Of)) + ". " +
                   $"To have some as places, say their tag: answers={TagOf(file, example)} (in the window, Tag of the Places).";
        }

        private static string TagOf(string file, string tag)
            => MiniJson.Serialize(new Dictionary<string, object> { ["tag"] = file.Length > 0 ? new Dictionary<string, object> { [file] = tag } : (object)tag });

        /// <summary>Adds a place; returns this.</summary>
        public GeoMap Place(string name, double lon, double lat)
        {
            Places.Add(new GeoPlace { Name = name, At = new GeoPoint(lon, lat) });
            return this;
        }

        /// <summary>Adds everything of <paramref name="other"/> (roads in one file, places in another); returns this.</summary>
        public GeoMap Add(GeoMap other)
        {
            Roads.AddRange(other.Roads);
            Places.AddRange(other.Places);
            Shapes.AddRange(other.Shapes);
            LeftOut.AddRange(other.LeftOut);
            foreach (var of in other.NothingHas) NothingHas[of.Key] = of.Value;
            foreach (var of in other.Offered) foreach (var tag in of.Value) Offer(of.Key, tag.Key, tag.Value);
            RoadsWithoutPoints += other.RoadsWithoutPoints;
            RoadsBroken += other.RoadsBroken;
            foreach (var k in other.NotRead) NotRead[k.Key] = (NotRead.TryGetValue(k.Key, out int n) ? n : 0) + k.Value;
            return this;
        }
    }
}
