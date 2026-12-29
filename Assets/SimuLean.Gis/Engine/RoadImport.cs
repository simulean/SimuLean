using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Serialization;

namespace SimuLean.Gis
{
    /// <summary>What one map file calls things.</summary>
    public sealed class RoadReading
    {
        /// <summary>The property (tag) with the class of a road (null: none has it).</summary>
        public string ClassProperty = "highway";
        /// <summary>The property with its speed limit: a number in km/h, or with <c>mph</c>.</summary>
        public string SpeedProperty = "maxspeed";
        /// <summary>Limits that name no unit are in miles per hour.</summary>
        public bool Mph;
        /// <summary>The property that says it is one-way: yes, no, or -1 (against the order of its points).</summary>
        public string OneWayProperty = "oneway";
        /// <summary>What other values of it mean: 1 along its points, -1 against them, 0 both ways.</summary>
        public Dictionary<string, int> OneWay = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        /// <summary>The file speaks OpenStreetMap's language: what it does not say, or says oddly, is not worth stopping for.</summary>
        internal bool Osm;
        /// <summary>The property with the name of a place.</summary>
        public string NameProperty = "name";
    }

    /// <summary>A class of roads to keep.</summary>
    public sealed class RoadClass
    {
        /// <summary>Its name in the data (or of some: <see cref="RoadImportSettings.Values"/>), and that of the network's class of tracks (<c>network:&lt;id&gt;.speedFactor</c>).</summary>
        public string Id;
        /// <summary>The speed on its roads that say none, in km/h (0 = no limit).</summary>
        public double KmH;
        /// <summary>Whether a place may be joined to it (not to a motorway).</summary>
        public bool Access = true;
        /// <summary>One way unless the road says otherwise (a motorway).</summary>
        public bool OneWay;

        public RoadClass() { }
        public RoadClass(string id, double kmH, bool access = true, bool oneWay = false) { Id = id; KmH = kmH; Access = access; OneWay = oneWay; }
    }

    /// <summary>How a map becomes a network (<see cref="RoadImport.Build"/>).</summary>
    public sealed class RoadImportSettings
    {
        /// <summary>The classes of roads kept: those of OpenStreetMap that a lorry drives, with usual speeds, unless said.</summary>
        public List<RoadClass> Classes = new List<RoadClass>
        {
            new RoadClass("motorway", 100, false, true), new RoadClass("motorway_link", 60, false, true),
            new RoadClass("trunk", 90, false), new RoadClass("trunk_link", 50, false),
            new RoadClass("primary", 70), new RoadClass("primary_link", 50), new RoadClass("secondary", 60), new RoadClass("secondary_link", 50),
            new RoadClass("tertiary", 50), new RoadClass("tertiary_link", 40), new RoadClass("unclassified", 40), new RoadClass("residential", 30),
            new RoadClass("living_street", 10), new RoadClass("service", 20), new RoadClass("road", 40),
        };
        /// <summary>The class of other values of the data: its id, or nothing to leave those roads out. A value with the name of a
        /// class, whatever its capitals, is that class.</summary>
        public Dictionary<string, string> Values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>The class of the roads whose data name none (null: they are left out).</summary>
        public string DefaultClass = "road";
        /// <summary>What the files call things, and what one of them does otherwise, by its name (<see cref="GeoRoad.File"/>).</summary>
        public RoadReading Reading = new RoadReading();
        public Dictionary<string, RoadReading> ReadingOf = new Dictionary<string, RoadReading>(StringComparer.Ordinal);
        /// <summary>Joins a road that ends within <see cref="JoinReach"/> metres of another without sharing a point with it.</summary>
        public bool JoinEnds;
        public double JoinReach = 1;
        /// <summary>Joins roads where they cross without a common point, unless one is a bridge, a tunnel or a class of one way (a motorway).</summary>
        public bool JoinCrossings;
        /// <summary>The properties that say who may use it, the last one present decides: with <c>no</c> or <c>private</c> the road is
        /// left out (add <c>hgv</c> for lorries).</summary>
        public List<string> AccessProperties = new List<string> { "access", "vehicle", "motor_vehicle" };
        /// <summary>The track that joins a place to its road: its class and speed.</summary>
        public RoadClass PlaceAccess = new RoadClass("access", 20);
        /// <summary>A place farther than this from every road is an error, in metres.</summary>
        public double PlaceReach = 500;
        /// <summary>How far the drawing may be from the road, in metres: points that change it less are left out (0: only those
        /// on a straight line). Lengths stay those of the road.</summary>
        public double Tolerance = 5;
        /// <summary>Metres of the ground in a unit of the drawing (100 = 1:100). Lengths and speeds are always real.</summary>
        public double Scale = 100;
        /// <summary>The point drawn at 0, 0 (null: the middle of the roads kept). Give the one of a first import to put a second
        /// one in the same place.</summary>
        public GeoPoint? Origin;
        /// <summary>Where the roads that these replace were drawn from, also when these are drawn from another point (null: none, or
        /// <see cref="Origin"/>): a map far from it is told (<see cref="RoadImportReport.Elsewhere"/>).</summary>
        public GeoPoint? Before;
        /// <summary>Whether it is meant that the map is far from <see cref="Before"/>: nothing is told then. Null: nobody said.</summary>
        public bool? MeantElsewhere;

        public RoadReading ReadingFor(string file) => file != null && ReadingOf.TryGetValue(file, out var r) ? r : Reading;

        /// <summary>The class of a value of the data (null: the data name none). False: nobody has said what it is.</summary>
        public bool TryClass(string value, out RoadClass cls)
        {
            cls = null;
            string id = value ?? DefaultClass;
            if (id == null) return true;
            if (value != null && Values.TryGetValue(value, out string said))
            {
                if (string.IsNullOrEmpty(said)) return true;
                id = said;
            }
            cls = Classes.Find(c => c.Id == id) ?? Classes.Find(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
            return cls != null || NotForVehicles.Contains(id);
        }

        // the ways of OpenStreetMap that no vehicle takes, or not yet
        private static readonly HashSet<string> NotForVehicles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "footway", "path", "cycleway", "pedestrian", "steps", "bridleway", "corridor", "elevator", "track", "raceway", "busway", "bus_guideway",
            "platform", "construction", "proposed", "planned", "abandoned", "razed", "escape", "services", "rest_area", "via_ferrata",
        };
    }

    /// <summary>What an import read, kept and left out.</summary>
    public sealed class RoadImportReport
    {
        /// <summary>Roads of the data and roads kept.</summary>
        public int RoadsRead, RoadsKept;
        /// <summary>Kilometres of road kept, and left out because one cannot go there and back.</summary>
        public double KilometresKept, KilometresCutOff;
        /// <summary>Roads left out for their class, by class.</summary>
        public SortedDictionary<string, int> LeftOutByClass = new SortedDictionary<string, int>(StringComparer.Ordinal);
        /// <summary>Roads left out because nobody may enter.</summary>
        public int NoEntry;
        /// <summary>Roads kept that say no speed (or one that is not a number), so that of their class holds.</summary>
        public int ClassSpeed;
        /// <summary>Kilometres of road, by class, whose data say no speed: that of the class was assumed.</summary>
        public SortedDictionary<string, double> AssumedKm = new SortedDictionary<string, double>(StringComparer.Ordinal);
        /// <summary>Ends and crossings joined that shared no point in the data.</summary>
        public int EndsJoined, CrossingsJoined;
        /// <summary>Speeds and one-way values not understood, with the roads that have them.</summary>
        public SortedDictionary<string, int> NotUnderstood = new SortedDictionary<string, int>(StringComparer.Ordinal);
        /// <summary>Points with the number of another one that is elsewhere: files that number their own points.</summary>
        public int SameNumbers;
        /// <summary>What the files hold and was not read, what they lack (<see cref="GeoMap.Remarks"/>).</summary>
        public List<string> Remarks = new List<string>();
        /// <summary>Points of the roads kept, and nodes and tracks of the network.</summary>
        public int Points, Nodes, Tracks;
        /// <summary>The speed on the way between a place and its road.</summary>
        public double AccessKmH;
        /// <summary>The middle of the roads kept.</summary>
        public GeoPoint Middle;
        /// <summary>The roads are nowhere near the point given as their origin (a network's last import): in words; null when they are.</summary>
        public string Elsewhere;
        /// <summary>The places that stand on a road left out, joined to another one much farther: where, and why it was left out.</summary>
        public List<string> TakenElsewhere = new List<string>();
        /// <summary>What is worth a look before the network is used (all of it is in the text too).</summary>
        public IReadOnlyList<string> Warnings => (Elsewhere == null ? TakenElsewhere : TakenElsewhere.Prepend(Elsewhere)).ToList();
        /// <summary>The places, each with the metres to its road.</summary>
        public List<KeyValuePair<string, double>> Places = new List<KeyValuePair<string, double>>();
        /// <summary>Places whose name was changed (from → to): one that a factor path cannot hold, that something else has, or none.</summary>
        public List<KeyValuePair<string, string>> Renamed = new List<KeyValuePair<string, string>>();

        public override string ToString()
        {
            string N(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);
            string Each(SortedDictionary<string, int> d) => string.Join(", ", d.Select(k => $"{k.Key} {k.Value}"));
            var t = new List<string>
            {
                $"{RoadsKept} of {RoadsRead} roads kept, {N(KilometresKept)} km: {Nodes} nodes and {Tracks} tracks ({Points} points in the data).",
                string.Format(CultureInfo.InvariantCulture, "Their middle is at latitude {0:0.####}, longitude {1:0.####}.", Middle.Lat, Middle.Lon),
            };
            if (Elsewhere != null) t.Add(Elsewhere);
            if (LeftOutByClass.Count > 0) t.Add($"Left out for their class: {Each(LeftOutByClass)}.");
            if (NoEntry > 0) t.Add($"Left out, no entry: {NoEntry}.");
            if (KilometresCutOff > 0)
                t.Add($"Left out, {N(KilometresCutOff)} km from which one cannot go to the rest and back."
                      + (KilometresCutOff > KilometresKept / 4 ? " That is a lot. Either the map ends before those roads meet the rest (take a larger area, or the streets too), or they touch without a common point (they can be joined)." : ""));
            if (ClassSpeed > 0) t.Add($"{ClassSpeed} roads say no speed: that of their class was assumed ({string.Join(", ", AssumedKm.Select(k => $"{k.Key} {N(k.Value)} km"))}).");
            if (EndsJoined + CrossingsJoined > 0) t.Add($"Joined without a common point in the data: {EndsJoined} ends and {CrossingsJoined} crossings.");
            if (NotUnderstood.Count > 0) t.Add($"Not understood: {Each(NotUnderstood)}.");
            if (SameNumbers > 0) t.Add($"{SameNumbers} points have the number of another one more than 100 m away: taken as different points.");
            t.AddRange(Remarks);
            if (Places.Count > 0)
            {
                var far = Places.OrderByDescending(p => p.Value).First();
                t.Add($"{Places.Count} places; the farthest from its road is '{far.Key}', {N(far.Value)} m. The way between a place and its road is driven at {N(AccessKmH)} km/h (its class is access).");
            }
            t.AddRange(TakenElsewhere);
            foreach (var r in Renamed) t.Add($"The place '{r.Key}' is called '{r.Value}'.");
            t.Add("Not read: turns that are not allowed, and limits by hour, lane, direction or kind of vehicle.");
            return string.Join("\n", t);
        }
    }

    /// <summary>A network made from a map.</summary>
    public sealed class RoadImportResult
    {
        /// <summary>The network, to put in a model: nothing of the map or of this module is needed to run it.</summary>
        public NetworkConfig Network;
        public RoadImportReport Report;
        /// <summary>Metres east and north for the longitude and latitude of the map: its origin is the point drawn at 0, 0.</summary>
        public GeoProjection Projection;
    }

    /// <summary>
    /// Makes a network from the roads and places of a map (<see cref="GeoFiles"/>). Roads meet at the points they share; what cannot
    /// be reached from the rest and back is left out; each place is a node, joined to the nearest road; points that only
    /// draw a curve are left out while the length stays the road's. The same map and settings give the same network, name by name.
    /// </summary>
    public static partial class RoadImport
    {
        private sealed class Vertex
        {
            public string Id;
            public GeoPoint At;
            public double East, North;
            public bool Place;
            public readonly List<Piece> Pieces = new List<Piece>();
        }

        // A stretch of road between two points, A to B.
        private sealed class Piece
        {
            public Vertex A, B;
            public RoadClass Class;
            public double KmH, Length;
            public bool Forward, Backward, Access;
            public bool Done;

            public Vertex Other(Vertex v) => v == A ? B : A;
            public bool Goes(Vertex from) => from == A ? Forward : Backward;
            public bool LikeOn(Piece next, Vertex joint)
                => Class == next.Class && KmH == next.KmH && Goes(Other(joint)) == next.Goes(joint) && Goes(joint) == next.Goes(next.Other(joint));
        }

        /// <summary>The network of <paramref name="map"/>. Fails with everything wrong in it: places too far from a road.</summary>
        public static RoadImportResult Build(GeoMap map, RoadImportSettings settings = null)
        {
            settings = settings ?? new RoadImportSettings();
            Check(settings);
            var report = new RoadImportReport { AccessKmH = settings.PlaceAccess.KmH, Remarks = map.Remarks() };
            var vertices = new List<Vertex>();
            var lines = Lines(map, settings, report, vertices);
            if (settings.JoinEnds) report.EndsJoined = Ends(lines, settings.JoinReach);
            if (settings.JoinCrossings) report.CrossingsJoined = Crossings(lines, settings.JoinReach, vertices, true);
            var pieces = Pieces(lines);
            if (pieces.Count == 0)
                throw new FormatException("No road to keep. " + (map.Roads.Count == 0 ? string.Join(" ", new[] { "The data have none." }.Concat(report.Remarks)) : report.ToString()));
            var all = pieces;
            pieces = LargestPart(vertices, pieces, report);
            var leftOut = pieces.Count < all.Count ? new LeftOut(all, pieces) : null;

            report.Middle = Middle(pieces);
            GeoPoint origin = settings.Origin ?? report.Middle;
            var projection = new GeoProjection(origin);
            foreach (var v in vertices) projection.ToMetres(v.At, out v.East, out v.North);
            foreach (var p in pieces) { p.A.Pieces.Add(p); p.B.Pieces.Add(p); }

            if (settings.MeantElsewhere != true && (settings.Before ?? settings.Origin) is GeoPoint before) report.Elsewhere = ElsewhereThan(before, pieces, report.Middle, settings.Origin != null ? settings.Scale : 0);

            var places = Join(map, settings, report, projection, vertices, leftOut, ref pieces);
            var network = Write(settings, places, vertices, pieces, report);
            report.Nodes = network.Nodes.Count;
            report.Tracks = network.Tracks.Count;
            return new RoadImportResult { Network = network, Report = report, Projection = projection };
        }

        // A map farther from the place of the one before it than it is large (and than 10 km): another place. A scale of 0: it is
        // drawn from its own middle, not that far away in the scene.
        private static string ElsewhereThan(GeoPoint origin, List<Piece> pieces, GeoPoint middle, double scale)
        {
            const double Near = 10000;
            double nearest = double.PositiveInfinity, reach = 0;
            foreach (var p in pieces)
            {
                nearest = Math.Min(nearest, origin.DistanceTo(p.A.At));
                reach = Math.Max(reach, middle.DistanceTo(p.A.At));
            }
            double usual = Math.Max(Near, 2 * reach);
            if (nearest <= usual) return null;
            bool turned = Math.Abs(middle.Lon) <= 90 && new GeoPoint(middle.Lat, middle.Lon).DistanceTo(origin) <= usual;
            string N(double v) => v.ToString(v < 10 ? "0.#" : "0", CultureInfo.InvariantCulture);
            return $"This map lies {N(nearest / 1000)} km from the one the network had{(scale > 0 ? $", and is drawn {N(nearest / scale / 1000)} km away from it in the scene" : "")}. " +
                   (turned ? "Its latitude and longitude are the wrong way round: exchanged, it would lie there. Correct the file and import it again."
                           : "If it is meant to be the same region, its coordinates are wrong (latitude and longitude the wrong way round?); if it is another one, import it on a network of its own, or answer elsewhere = yes to have it on this one.");
        }

        private static void Check(RoadImportSettings s)
        {
            if (!(s.Scale > 0) || double.IsInfinity(s.Scale)) throw new FormatException("The scale must be > 0 (metres of the ground in a unit of the drawing).");
            if (!(s.Tolerance >= 0) || !(s.PlaceReach >= 0) || !(s.JoinReach >= 0)) throw new FormatException("The tolerance and the reach of a place or a joint must be 0 or more metres.");
            var ids = new HashSet<string>(StringComparer.Ordinal) { "network" };
            foreach (var c in s.Classes.Concat(new[] { s.PlaceAccess }))
            {
                if (Clean(c.Id) != c.Id || c.Id.Length == 0) throw new FormatException($"The class of roads '{c.Id}' needs a name without . : | ; = or quotes.");
                if (!ids.Add(c.Id)) throw new FormatException($"The name '{c.Id}' of a class of roads is taken (by another class or the network itself).");
                if (!(c.KmH >= 0) || double.IsInfinity(c.KmH)) throw new FormatException($"The speed of the class '{c.Id}' must be 0 (no limit) or more km/h.");
            }
        }

        // ── from roads to pieces between shared points ───────────────────────

        // A road kept, with what its data say of it.
        private sealed class Line
        {
            public RoadClass Class;
            public double KmH;
            /// <summary>Over or under the rest: a bridge or a tunnel.</summary>
            public bool Forward, Backward, Apart;
            public List<Vertex> Points = new List<Vertex>();
        }

        internal static string TagOf(GeoRoad road, string key) => key != null && road.Tags.TryGetValue(key, out string v) && v.Trim().Length > 0 ? v.Trim() : null;

        // a property of yes or no, as the programs that write maps say them
        private static bool Says(GeoRoad road, string key)
        {
            string v = TagOf(road, key)?.ToLowerInvariant();
            return v != null && v != "no" && v != "none" && v != "null" && v != "false" && v != "f" && v != "n" && v != "0";
        }

        private static readonly RoadClass Unknown = new RoadClass("?", 0);

        private static List<Line> Lines(GeoMap map, RoadImportSettings s, RoadImportReport report, List<Vertex> vertices, bool unknownToo = false)
        {
            var byId = new Dictionary<string, Vertex>(StringComparer.Ordinal);
            var others = new HashSet<string>(StringComparer.Ordinal);
            Vertex At(GeoRoad road, int i)
            {
                string its = road.PointIds?[i], id = its != null ? "n" + its.Replace('-', 'm') : IdOf(road.Points[i]), key = id;
                // a negative one is an editor's own until the data are sent: that of another file is another point
                if (its != null && its.StartsWith("-", StringComparison.Ordinal)) key += " " + IdOf(road.Points[i]);
                if (byId.TryGetValue(key, out var v))
                {
                    if (its == null || key != id || v.At.Equals(road.Points[i]) || v.At.DistanceTo(road.Points[i]) <= 100) return v;
                    // two files that number their points 1, 2, 3…
                    others.Add(id);
                    key += " " + IdOf(road.Points[i]);
                    if (byId.TryGetValue(key, out v)) return v;
                    report.SameNumbers++;
                }
                string name = id;
                if (key != id) for (int n = 2; !others.Add(name); n++) name = id + "_" + n.ToString(CultureInfo.InvariantCulture);
                byId[key] = v = new Vertex { Id = name, At = road.Points[i] };
                vertices.Add(v);
                return v;
            }
            void Odd(string what) => report.NotUnderstood[what] = report.NotUnderstood.TryGetValue(what, out int n) ? n + 1 : 1;

            var lines = new List<Line>();
            foreach (var road in map.Roads)
            {
                report.RoadsRead++;
                var reading = s.ReadingFor(road.File);
                string value = TagOf(road, reading.ClassProperty), named = value ?? s.DefaultClass ?? "(none)";
                if (!s.TryClass(value, out var cls) && unknownToo) cls = Unknown;
                if (cls == null || TagOf(road, "area") == "yes")
                {
                    if (cls != null) named += " (an area)";
                    report.LeftOutByClass[named] = report.LeftOutByClass.TryGetValue(named, out int n) ? n + 1 : 1;
                    continue;
                }
                string who = s.AccessProperties.Select(k => TagOf(road, k)).LastOrDefault(v => v != null);
                if (who == "no" || who == "private") { report.NoEntry++; continue; }
                report.RoadsKept++;
                var line = new Line { Class = cls, Apart = Says(road, "bridge") || Says(road, "tunnel") };
                for (int i = 0; i < road.Points.Count; i++) line.Points.Add(At(road, i));
                string says = TagOf(road, reading.SpeedProperty);
                line.KmH = SpeedOf(says, reading.Mph);
                if (double.IsNaN(line.KmH))
                {
                    report.ClassSpeed++;
                    report.AssumedKm[cls.Id] = (report.AssumedKm.TryGetValue(cls.Id, out double km) ? km : 0) + LengthOf(road) / 1000;
                    if (says != null && says != "none" && !NoNumber(says)) Odd($"{reading.SpeedProperty}={says}");
                    line.KmH = cls.KmH;
                }
                string oneWay = TagOf(road, reading.OneWayProperty);
                int? way = WayOf(oneWay, reading);
                if (way == null)
                {
                    if (oneWay != null) Odd($"{reading.OneWayProperty}={oneWay}");
                    string junction = TagOf(road, "junction");
                    way = cls.OneWay || junction == "roundabout" || junction == "circular" ? 1 : 0;
                }
                line.Forward = way >= 0;
                line.Backward = way <= 0;
                report.Points += road.Points.Count;
                lines.Add(line);
            }
            return lines;
        }

        /// <summary>1 along the points, -1 against them, 0 both ways; null: not said, or not understood.</summary>
        internal static int? WayOf(string value, RoadReading reading)
        {
            if (value == null) return null;
            if (reading.OneWay.TryGetValue(value, out int said)) return said;
            switch (value.ToLowerInvariant())
            {
                case "yes": case "true": case "1": case "f": return 1;      // (F, T, B: from, to, both)
                case "-1": case "reverse": case "t": return -1;
                case "no": case "false": case "0": case "b": return 0;
                default: return null;
            }
        }

        internal static double LengthOf(GeoRoad road)
        {
            double length = 0;
            for (int i = 1; i < road.Points.Count; i++) length += road.Points[i - 1].DistanceTo(road.Points[i]);
            return length;
        }

        private static List<Piece> Pieces(List<Line> lines)
        {
            // one piece per pair of points and direction: roads drawn twice are one, and of two over each other the faster is used
            var best = new Dictionary<(Vertex, Vertex), Piece>();
            var order = new List<(Vertex, Vertex)>();
            foreach (var line in lines)
                for (int i = 1; i < line.Points.Count; i++)
                {
                    Vertex a = line.Points[i - 1], b = line.Points[i];
                    if (a == b) continue;
                    var p = new Piece { A = a, B = b, Class = line.Class, KmH = line.KmH, Access = line.Class.Access && !line.Apart, Length = a.At.DistanceTo(b.At) };
                    if (line.Forward) Offer(a, b, p);
                    if (line.Backward) Offer(b, a, p);
                }
            void Offer(Vertex from, Vertex to, Piece p)
            {
                var key = (from, to);
                if (!best.TryGetValue(key, out var old)) { best[key] = p; order.Add(key); }
                else
                {
                    if (Speed(p) > Speed(old)) best[key] = p;
                    if (p.Access != old.Access) p.Access = old.Access = true;   // a place may be joined to one of them
                }
            }
            double Speed(Piece p) => p.KmH > 0 ? p.KmH : double.PositiveInfinity;

            var result = new List<Piece>();
            foreach (var key in order)
            {
                var p = best[key];
                if (p.Done) continue;
                bool both = best.TryGetValue((key.Item2, key.Item1), out var back) && back.Class == p.Class && back.KmH == p.KmH;
                if (both) back.Done = p.Done = true;
                result.Add(new Piece { A = key.Item1, B = key.Item2, Class = p.Class, KmH = p.KmH, Length = p.Length, Access = p.Access, Forward = true, Backward = both });
            }
            return result;
        }

        // km/h; NaN: it says none that can be used
        internal static double SpeedOf(string text, bool mph = false)
        {
            double least = double.NaN;
            foreach (string part in (text ?? "").Split(';'))
            {
                string t = part.Trim();
                double unit = mph ? 1.609344 : 1;
                if (t.EndsWith("mph", StringComparison.OrdinalIgnoreCase)) { unit = 1.609344; t = t.Substring(0, t.Length - 3).Trim(); }
                else if (t.EndsWith("km/h", StringComparison.OrdinalIgnoreCase)) { unit = 1; t = t.Substring(0, t.Length - 4).Trim(); }
                if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v > 0 && !double.IsInfinity(v))
                    least = double.IsNaN(least) ? v * unit : Math.Min(least, v * unit);
            }
            return least;
        }

        // how some programs write that a limit is not known
        internal static bool NoNumber(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v <= 0;

        // A name from where it is (about a centimetre), so that a corrected file does not rename the rest.
        private static string IdOf(GeoPoint p)
        {
            string N(double v) => ((long)Math.Round(v * 1e7)).ToString(CultureInfo.InvariantCulture).Replace('-', 'm');
            return "p" + N(p.Lon <= -179.99999995 ? 180 : p.Lon) + "_" + N(p.Lat);   // (180° east and west are one place)
        }

        // What a factor path (network:<name>.capacity) can hold.
        internal static string Clean(string name)
        {
            var c = (name ?? "").ToCharArray();
            for (int i = 0; i < c.Length; i++) if (".:|;=\"'[]{}\t\r\n".IndexOf(c[i]) >= 0) c[i] = ' ';
            return string.Join(" ", new string(c).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
        }

        private static GeoPoint Middle(List<Piece> pieces)
        {
            double w = double.MaxValue, e = double.MinValue, s = double.MaxValue, n = double.MinValue;
            foreach (var p in pieces)
                foreach (var v in new[] { p.A, p.B })
                { w = Math.Min(w, v.At.Lon); e = Math.Max(e, v.At.Lon); s = Math.Min(s, v.At.Lat); n = Math.Max(n, v.At.Lat); }
            if (e - w > 180)   // over the 180° meridian
            {
                w = 180; e = -180;
                foreach (var p in pieces) foreach (var v in new[] { p.A, p.B }) if (v.At.Lon > 0) w = Math.Min(w, v.At.Lon); else e = Math.Max(e, v.At.Lon);
                e += 360;
            }
            return new GeoPoint(Math.Round(GeoPoint.Turn((w + e) / 2), 6), Math.Round((s + n) / 2, 6));
        }

        // ── the largest part where one can go from any point to any other ────

        private static List<Piece> LargestPart(List<Vertex> vertices, List<Piece> pieces, RoadImportReport report)
        {
            var index = new Dictionary<Vertex, int>(vertices.Count);
            for (int i = 0; i < vertices.Count; i++) index[vertices[i]] = i;
            var next = new List<int>[vertices.Count];
            for (int i = 0; i < next.Length; i++) next[i] = new List<int>();
            foreach (var p in pieces)
            {
                int a = index[p.A], b = index[p.B];
                if (p.Forward) next[a].Add(b);
                if (p.Backward) next[b].Add(a);
            }
            int[] part = Parts(next, out int count);
            var length = new double[count];
            double total = 0;
            foreach (var p in pieces)
            {
                total += p.Length;
                if (part[index[p.A]] == part[index[p.B]]) length[part[index[p.A]]] += p.Length;
            }
            int largest = 0;
            for (int i = 1; i < count; i++) if (length[i] > length[largest]) largest = i;
            if (!(length[largest] > 0)) throw new FormatException("No part of the roads kept lets one go and come back. " + report);
            report.KilometresKept = length[largest] / 1000;
            var kept = pieces.FindAll(p => part[index[p.A]] == largest && part[index[p.B]] == largest);
            if (kept.Count < pieces.Count) report.KilometresCutOff = (total - length[largest]) / 1000;
            vertices.RemoveAll(v => part[index[v]] != largest);
            return kept;
        }

        // The piece nearest to a point and where on it (0 its A, 1 its B); null without any.
        private static Piece NearestTo(GeoPoint at, IEnumerable<Piece> pieces, out double where)
        {
            Piece nearest = null;
            double least = double.MaxValue;
            where = 0;
            // (measured where it is: the drawing is true at the latitude of its origin only)
            GeoPoint.Radii(at.Lat, out double north, out double east);
            north *= GeoPoint.Deg; east *= GeoPoint.Deg;
            foreach (var p in pieces)
            {
                double dx = GeoPoint.Turn(p.B.At.Lon - p.A.At.Lon) * east, dy = (p.B.At.Lat - p.A.At.Lat) * north;
                double px = GeoPoint.Turn(at.Lon - p.A.At.Lon) * east, py = (at.Lat - p.A.At.Lat) * north;
                double sq = dx * dx + dy * dy, t = sq > 0 ? Math.Max(0, Math.Min(1, (px * dx + py * dy) / sq)) : 0;
                double ex = px - t * dx, ey = py - t * dy, d = ex * ex + ey * ey;
                if (d < least) { least = d; nearest = p; where = t; }
            }
            return nearest;
        }

        private static double MetresTo(GeoPoint at, IEnumerable<Piece> pieces)
            => NearestTo(at, pieces, out double where) is Piece p ? at.DistanceTo(p.A.At.Towards(p.B.At, where)) : double.PositiveInfinity;

        // The roads from which one cannot go to the rest and back, for the places that stand on them.
        private sealed class LeftOut
        {
            // a place that much nearer to one of them than to a road kept belongs to it (a lane beside its road is no matter)
            private const double Much = 200;
            // (beyond this many comparisons the metres that are missing are not measured)
            private const long Measured = 20_000_000;

            private readonly List<Piece> kept, cut;
            private readonly Dictionary<Vertex, Vertex> parent = new Dictionary<Vertex, Vertex>();
            private readonly Dictionary<Vertex, string> why = new Dictionary<Vertex, string>();   // by group of roads that touch

            public LeftOut(List<Piece> all, List<Piece> kept)
            {
                this.kept = kept;
                var keeps = new HashSet<Piece>(kept);
                cut = all.FindAll(p => !keeps.Contains(p));
                foreach (var p in all)
                {
                    Vertex a = Group(p.A), b = Group(p.B);
                    if (a != b) parent[a] = b;
                }
            }

            private Vertex Group(Vertex v)
            {
                if (!parent.ContainsKey(v)) parent[v] = v;
                Vertex top = v;
                while (parent[top] != top) top = parent[top];
                while (parent[v] != top) { var next = parent[v]; parent[v] = top; v = next; }
                return top;
            }

            /// <summary>"… m from a road left out, because …" when one of them is much nearer than <paramref name="far"/>, else null.</summary>
            public string Beside(GeoPoint at, double far)
            {
                if (far <= Much) return null;
                var road = NearestTo(at, cut.Where(p => p.Access), out double where);
                if (road == null) return null;
                double near = at.DistanceTo(road.A.At.Towards(road.B.At, where));
                if (near > far / 2 || far - near < Much) return null;
                var group = Group(road.A);
                if (!why.TryGetValue(group, out string because)) why[group] = because = Because(group);
                return string.Format(CultureInfo.InvariantCulture, "{0:0} m from one left out, {1}", near, because);
            }

            // two stretches meet somewhere between their ends
            private static bool Cross(Piece p, Piece k)
            {
                // the side of a–b on which c lies
                double Side(GeoPoint a, GeoPoint b, GeoPoint c)
                    => GeoPoint.Turn(b.Lon - a.Lon) * (c.Lat - a.Lat) - (b.Lat - a.Lat) * GeoPoint.Turn(c.Lon - a.Lon);
                return Side(p.A.At, p.B.At, k.A.At) * Side(p.A.At, p.B.At, k.B.At) < 0 && Side(k.A.At, k.B.At, p.A.At) * Side(k.A.At, k.B.At, p.B.At) < 0;
            }

            private string Because(Vertex group)
            {
                if (group == Group(kept[0].A))
                    return "from which one cannot go to the rest and back: a one-way road on the way (correct its direction in the map if it goes both ways)";
                var its = cut.FindAll(p => Group(p.A) == group);
                var points = new HashSet<Vertex>(its.SelectMany(p => new[] { p.A, p.B }));
                double gap = double.PositiveInfinity;
                if (((long)points.Count + its.Count) * kept.Count <= Measured)
                {
                    if (its.Exists(p => kept.Exists(k => Cross(p, k))))
                        return "which crosses the rest without a common point (join the crossings, or correct the map; a bridge joins nothing)";
                    foreach (var v in points) gap = Math.Min(gap, MetresTo(v.At, kept));
                    foreach (var v in new HashSet<Vertex>(kept.SelectMany(p => new[] { p.A, p.B }))) gap = Math.Min(gap, MetresTo(v.At, its));
                }
                return "which does not touch the rest" + (double.IsInfinity(gap) ? "" : string.Format(CultureInfo.InvariantCulture, ": {0:0.#} m are missing", gap)) +
                       (gap <= 25 ? string.Format(CultureInfo.InvariantCulture, " (join them with joinReach {0:0}, or correct the map)", Math.Floor(gap) + 1) : " (correct the map, or take the roads between them too)");
            }
        }

        // Tarjan's strongly connected components, with a stack of its own (a road network is deep).
        private static int[] Parts(List<int>[] next, out int count)
        {
            int n = next.Length, time = 0;
            count = 0;
            int[] seen = new int[n], low = new int[n], part = new int[n], at = new int[n];
            for (int i = 0; i < n; i++) part[i] = -1;
            var open = new Stack<int>();
            var calls = new Stack<int>();
            for (int root = 0; root < n; root++)
            {
                if (seen[root] != 0) continue;
                calls.Push(root);
                while (calls.Count > 0)
                {
                    int v = calls.Peek();
                    if (seen[v] == 0) { seen[v] = low[v] = ++time; open.Push(v); }
                    if (at[v] < next[v].Count)
                    {
                        int w = next[v][at[v]++];
                        if (seen[w] == 0) calls.Push(w);
                        else if (part[w] < 0) low[v] = Math.Min(low[v], seen[w]);
                        continue;
                    }
                    calls.Pop();
                    if (calls.Count > 0) low[calls.Peek()] = Math.Min(low[calls.Peek()], low[v]);
                    if (low[v] != seen[v]) continue;
                    int u;
                    do { u = open.Pop(); part[u] = count; } while (u != v);
                    count++;
                }
            }
            return part;
        }

        // ── the places ───────────────────────────────────────────────────────

        // What to do about places that no road is near of. One beside a road left out says its own, and a larger reach would take it to the wrong road.
        private static string WayOut(RoadImportSettings s, double farthest, bool noRoad, bool onOneLeftOut)
        {
            const double Believable = 20000;
            if (noRoad) return " The map has only motorways, bridges or tunnels there: import one with the lesser roads too.";
            if (farthest == 0) return "";
            if (farthest > Believable) return " Look at the coordinates of what is so far (latitude and longitude the wrong way round?), or import a map that reaches it.";
            string way = " Correct the coordinates, or import a map that has the road to the place.";
            if (onOneLeftOut) return way;
            string reach = (Math.Ceiling(farthest / 100) * 100).ToString(CultureInfo.InvariantCulture);
            return way + $" If it really is that far from the road, a larger reach joins it in a straight line, driven at {s.PlaceAccess.KmH.ToString(CultureInfo.InvariantCulture)} km/h: " +
                   $"answers={{\"reach\":{reach}}} (in the window, Reach of a Place).";
        }

        // Each place is a vertex joined to the nearest point of a road, which is cut there. Returns the places.
        private static List<Vertex> Join(GeoMap map, RoadImportSettings s, RoadImportReport report, GeoProjection projection, List<Vertex> vertices, LeftOut leftOut, ref List<Piece> pieces)
        {
            var places = new List<Vertex>();
            var wrong = new List<string>();
            double farthest = 0;
            bool noRoad = false, onOneLeftOut = false;
            var names = new HashSet<string>(vertices.Select(v => v.Id), StringComparer.Ordinal) { "network" };
            foreach (var c in s.Classes) names.Add(c.Id);
            names.Add(s.PlaceAccess.Id);
            var cuts = new Dictionary<Piece, List<(double at, Vertex place, double far)>>();
            // pieces over the same two points (the two directions of a road that differ) are cut at once, by the first of them
            List<Piece> Over(Piece p) => p.A.Pieces.FindAll(o => o.Other(p.A) == p.B);
            var joined = new List<Piece>();
            void Access(Vertex place, Vertex road, double far)
            {
                joined.Add(new Piece { A = place, B = road, Class = s.PlaceAccess, KmH = s.PlaceAccess.KmH, Forward = true, Backward = true, Length = far });
                report.Places.Add(new KeyValuePair<string, double>(place.Id, far));
            }
            string GivenTo(GeoPlace place)
            {
                string property = s.ReadingFor(place.File).NameProperty;
                return property == "" ? null : property != "name" && property != null && place.Tags.TryGetValue(property, out string other) ? other : place.Name;
            }
            var said = new HashSet<string>(map.Places.Select(p => Clean(GivenTo(p))), StringComparer.Ordinal);
            foreach (var place in map.Places)
            {
                string given = GivenTo(place), name = Clean(given);
                if (name.Length == 0)
                    for (int i = places.Count + 1; name.Length == 0 || names.Contains(name) || said.Contains(name); i++) name = "Place " + i.ToString(CultureInfo.InvariantCulture);
                // shops of one chain, a place called as a class of roads: the second has a number, one that no other place has as its name
                string own = name;
                for (int i = 2; names.Contains(name) || name != own && said.Contains(name); i++) name = own + " " + i.ToString(CultureInfo.InvariantCulture);
                names.Add(name);
                if (name != given) report.Renamed.Add(new KeyValuePair<string, string>(given ?? "", name));
                var v = new Vertex { Id = name, At = place.At, Place = true };
                projection.ToMetres(v.At, out v.East, out v.North);
                places.Add(v);
                var nearest = NearestTo(v.At, pieces.Where(p => p.Access), out double where);
                if (nearest == null) { wrong.Add($"'{name}': no road that a place may be joined to"); noRoad = true; continue; }
                var on = nearest.A.At.Towards(nearest.B.At, where);
                double far = v.At.DistanceTo(on);
                string beside = leftOut?.Beside(v.At, far);
                if (far > s.PlaceReach)
                {
                    if (beside == null) farthest = Math.Max(farthest, far); else onOneLeftOut = true;
                    wrong.Add(string.Format(CultureInfo.InvariantCulture, beside == null ? "'{0}' is {1:0} m from the nearest road (the reach is {2:0} m)"
                                                : "'{0}' is {1:0} m from the nearest road that was kept (the reach is {2:0} m), and {3}. A larger reach would take it to the other road", name, far, s.PlaceReach, beside));
                    continue;
                }
                if (beside != null) report.TakenElsewhere.Add(string.Format(CultureInfo.InvariantCulture, "The place '{0}' is joined to a road {1:0} m away, and it is {2}. Its ways are those of the other road.", name, far, beside));
                if (where * nearest.Length < 0.5) Access(v, nearest.A, far);
                else if ((1 - where) * nearest.Length < 0.5) Access(v, nearest.B, far);
                else
                {
                    var first = Over(nearest)[0];
                    if (!cuts.TryGetValue(first, out var list)) cuts[first] = list = new List<(double, Vertex, double)>();
                    list.Add((first.A == nearest.A ? where : 1 - where, v, far));
                }
            }
            if (wrong.Count > 0)
                throw new FormatException("Places: " + string.Join("; ", wrong.Take(10)) + (wrong.Count > 10 ? $"; and {wrong.Count - 10} more" : "") + "." + WayOut(s, farthest, noRoad, onOneLeftOut));

            var result = new List<Piece>();
            var gone = new HashSet<Piece>();
            foreach (var p in pieces)
            {
                if (gone.Contains(p)) continue;
                if (!cuts.TryGetValue(p, out var list)) { result.Add(p); continue; }
                var over = Over(p);
                foreach (var o in over) { gone.Add(o); p.A.Pieces.Remove(o); p.B.Pieces.Remove(o); }
                Vertex from = p.A;
                double begin = 0;
                foreach (var (at, place, far) in list.OrderBy(c => c.at))
                {
                    if (from == p.A || (at - begin) * p.Length >= 0.5)   // places side by side share the point
                    {
                        var cut = new Vertex { At = p.A.At.Towards(p.B.At, at) };
                        cut.Id = IdOf(cut.At);
                        for (int i = 2; !names.Add(cut.Id); i++) cut.Id = IdOf(cut.At) + "_" + i.ToString(CultureInfo.InvariantCulture);   // a road over another
                        projection.ToMetres(cut.At, out cut.East, out cut.North);
                        vertices.Add(cut);
                        Part(from, cut, at - begin);
                        from = cut; begin = at;
                    }
                    Access(place, from, far);
                }
                Part(from, p.B, 1 - begin);
                void Part(Vertex a, Vertex b, double share)
                {
                    foreach (var o in over)
                    {
                        bool same = o.A == p.A;
                        var piece = new Piece { A = same ? a : b, B = same ? b : a, Class = o.Class, KmH = o.KmH, Access = o.Access, Forward = o.Forward, Backward = o.Backward, Length = o.Length * share };
                        a.Pieces.Add(piece); b.Pieces.Add(piece);
                        result.Add(piece);
                    }
                }
            }
            foreach (var p in joined) { p.A.Pieces.Add(p); p.B.Pieces.Add(p); result.Add(p); }
            pieces = result;
            return places;
        }

        // ── the network ──────────────────────────────────────────────────────

        // The decimals of a coordinate in the drawing, and what the last one is worth.
        private const int Decimals = 4;
        internal const double Grain = 1e-4;

        private static NetworkConfig Write(RoadImportSettings s, List<Vertex> places, List<Vertex> vertices, List<Piece> pieces, RoadImportReport report)
        {
            // a point where the road only goes on is not a node by itself
            bool Junction(Vertex v) => v.Place || v.Pieces.Count != 2 || v.Pieces[0].Other(v) == v.Pieces[1].Other(v) || !v.Pieces[0].LikeOn(v.Pieces[1], v);
            var stretches = new List<List<Vertex>>();
            var along = new List<List<Piece>>();
            foreach (var p in pieces) p.Done = false;
            void Walk(Vertex from, Piece first)
            {
                var points = new List<Vertex> { from };
                var over = new List<Piece>();
                Vertex v = from;
                for (Piece p = first; ; p = v.Pieces[0] == p ? v.Pieces[1] : v.Pieces[0])
                {
                    p.Done = true;
                    v = p.Other(v);
                    points.Add(v); over.Add(p);
                    if (v == from || Junction(v)) break;
                }
                stretches.Add(points); along.Add(over);
            }
            foreach (var v in places.Concat(vertices))
                if (Junction(v)) foreach (var p in v.Pieces) if (!p.Done) Walk(v, p);
            foreach (var v in vertices)      // a ring that nothing joins
                foreach (var p in v.Pieces) if (!p.Done) Walk(v, p);

            // a track is known by its ends: a second road between the same two nodes keeps a point of its own, a ring two
            var direct = new HashSet<(Vertex, Vertex)>();
            foreach (var points in stretches) if (points.Count == 2) { direct.Add((points[0], points[1])); direct.Add((points[1], points[0])); }
            var used = new HashSet<Vertex>(places);
            var tracks = new List<NetworkTrackConfig>();
            for (int i = 0; i < stretches.Count; i++)
            {
                var points = stretches[i];
                var over = along[i];
                int last = points.Count - 1;
                bool[] keep = Simplified(points, s.Tolerance);
                int atLeast = points[0] == points[last] ? 2 : direct.Contains((points[0], points[last])) ? 1 : 0;
                if (last > 1) KeepAtLeast(atLeast, keep, over);
                if (last > 1 && keep.Count(k => k) == 2) { direct.Add((points[0], points[last])); direct.Add((points[last], points[0])); }
                int from = 0;
                double length = 0;
                bool forward = over[0].Goes(points[0]), backward = over[0].Goes(points[1]);
                var cls = over[0].Class;
                used.Add(points[0]);
                for (int k = 1; k <= last; k++)
                {
                    length += over[k - 1].Length;
                    if (!keep[k]) continue;
                    used.Add(points[k]);
                    Vertex a = points[forward ? from : k], b = points[forward ? k : from];
                    tracks.Add(new NetworkTrackConfig
                    {
                        From = a.Id, To = b.Id, Length = Math.Round(length, 2), Bidirectional = forward && backward, Profile = cls.Id,
                        MaxSpeed = over[0].KmH == cls.KmH ? 0 : Speed(over[0].KmH),
                    });
                    from = k; length = 0;
                }
            }

            var network = new NetworkConfig();
            foreach (var v in places.Concat(vertices))
                if (used.Contains(v)) network.Nodes.Add(NetworkNodeConfig.Of(v.Id, Math.Round(v.East / s.Scale, Decimals), 0, Math.Round(v.North / s.Scale, Decimals)));
            foreach (var c in s.Classes.Concat(new[] { s.PlaceAccess }))
                if (tracks.Exists(t => t.Profile == c.Id)) network.Profiles.Add(NetworkProfileConfig.Of(c.Id, Speed(c.KmH)));
            network.Tracks.AddRange(tracks);
            return network;
        }

        private static double Speed(double kmH) => Math.Round(kmH / 3.6, 4);

        // Douglas and Peucker's: the ends stay, and between two that stay the farthest from their line while it is over the tolerance.
        private static bool[] Simplified(List<Vertex> points, double tolerance)
        {
            var keep = new bool[points.Count];
            keep[0] = keep[points.Count - 1] = true;
            var spans = new Stack<(int, int)>();
            spans.Push((0, points.Count - 1));
            while (spans.Count > 0)
            {
                var (i, j) = spans.Pop();
                double most = tolerance;
                int far = -1;
                double ax = points[i].East, ay = points[i].North, dx = points[j].East - ax, dy = points[j].North - ay, sq = dx * dx + dy * dy;
                for (int k = i + 1; k < j; k++)
                {
                    double px = points[k].East - ax, py = points[k].North - ay;
                    double t = sq > 0 ? Math.Max(0, Math.Min(1, (px * dx + py * dy) / sq)) : 0;
                    double d = Math.Sqrt((px - t * dx) * (px - t * dx) + (py - t * dy) * (py - t * dy));
                    if (d > most) { most = d; far = k; }
                }
                if (far < 0) continue;
                keep[far] = true;
                spans.Push((i, far)); spans.Push((far, j));
            }
            return keep;
        }

        // At least so many points between the ends, spread along the road.
        private static void KeepAtLeast(int count, bool[] keep, List<Piece> over)
        {
            int inner = keep.Length - 2, have = keep.Count(k => k) - 2;
            double total = over.Sum(p => p.Length);
            for (int want = 1; want <= count && have < Math.Min(count, inner); want++)
            {
                double at = 0, target = total * want / (count + 1), least = double.MaxValue;
                int best = -1;
                for (int k = 1; k < keep.Length - 1; k++)
                {
                    at += over[k - 1].Length;
                    if (!keep[k] && Math.Abs(at - target) < least) { least = Math.Abs(at - target); best = k; }
                }
                keep[best] = true;
                have++;
            }
        }
    }
}
