using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using SimuLean.Data;
using SimuLean.Serialization;

namespace SimuLean.Gis
{
    /// <summary>A building of a map: its outline, the courtyards in it, and its height.</summary>
    public sealed class GeoBuilding
    {
        /// <summary>The outline first, then the courtyards.</summary>
        public List<List<GeoPoint>> Rings;
        /// <summary>From where to where it goes over the ground, in metres.</summary>
        public double Base, Height;
        /// <summary>The data do not say its height.</summary>
        public bool Assumed;
        /// <summary>What it is in the data (<c>house</c>, <c>industrial</c>, <c>yes</c>).</summary>
        public string Kind;
    }

    /// <summary>
    /// What a person said of the buildings of a map, as JSON: the height of those whose data do not say it, for all or by what they are, and
    /// what the data call the height: <code>{"height":7,"heights":{"industrial":10},"heightProperty":"h_max"}</code>
    /// </summary>
    public sealed class BuildingAnswers
    {
        private static readonly string[] Keys = { "height", "heights", "spread", "heightProperty", "floorsProperty", "floor" };

        /// <summary>The height of those that do not say it, in metres; null: not said.</summary>
        public double? Height;
        public Dictionary<string, double> Heights = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        /// <summary>How much those heights vary from one building to another, as a part of them (0.25: up to a quarter more or less); each building always the same.</summary>
        public double Spread;
        public string HeightProperty, FloorsProperty;
        /// <summary>The height of a floor, in metres, for data that say the floors.</summary>
        public double Floor = 3;

        public static BuildingAnswers Parse(string json) => new BuildingAnswers().With(json);

        /// <summary>Adds those of <paramref name="json"/>, which go first; returns this.</summary>
        public BuildingAnswers With(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return this;
            object o;
            try { o = MiniJson.Parse(json); }
            catch (Exception e) when (!(e is OutOfMemoryException)) { throw new FormatException("The answers are not valid JSON: " + e.Message, e); }
            if (!(o is Dictionary<string, object> said)) throw new FormatException("The answers are a JSON object, as {\"height\":7}.");
            foreach (var kv in said)
                switch (kv.Key)
                {
                    case "height": Height = Metres(kv.Key, kv.Value); break;
                    case "floor": Floor = Metres(kv.Key, kv.Value); break;
                    case "spread":
                        Spread = !(kv.Value is bool) && double.TryParse(Convert.ToString(kv.Value, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out double part) && part >= 0 && part <= 0.9
                            ? part : throw new FormatException($"Answers: 'spread' is the part the heights vary, from 0 to 0.9 (0.25: up to a quarter more or less), not '{kv.Value}'.");
                        break;
                    case "heightProperty": HeightProperty = Convert.ToString(kv.Value, CultureInfo.InvariantCulture); break;
                    case "floorsProperty": FloorsProperty = Convert.ToString(kv.Value, CultureInfo.InvariantCulture); break;
                    case "heights":
                        if (!(kv.Value is Dictionary<string, object> each)) throw new FormatException("Answers: 'heights' takes one per kind of building, as {\"heights\":{\"industrial\":10}}.");
                        foreach (var k in each) Heights[k.Key] = Metres("heights " + k.Key, k.Value);
                        break;
                    default: throw new FormatException($"Answers: '{kv.Key}' is not one.{NameSuggestions.DidYouMean(kv.Key, Keys)}");
                }
            return this;
        }

        private static double Metres(string key, object v)
        {
            if (v != null && !(v is bool) && double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && d > 0 && d <= 1000) return d;
            throw new FormatException($"Answers: '{key}' is a height in metres (over 0, up to 1000), not '{v}'.");
        }

        public string ToJson()
        {
            var o = new Dictionary<string, object>();
            if (Height.HasValue) o["height"] = Height.Value;
            if (Heights.Count > 0) o["heights"] = Heights.ToDictionary(h => h.Key, h => (object)h.Value);
            if (Spread > 0) o["spread"] = Spread;
            if (!string.IsNullOrEmpty(HeightProperty)) o["heightProperty"] = HeightProperty;
            if (!string.IsNullOrEmpty(FloorsProperty)) o["floorsProperty"] = FloorsProperty;
            if (Floor != 3) o["floor"] = Floor;
            return MiniJson.Serialize(o);
        }
    }

    /// <summary>Which buildings: those within some metres of a few points (the places of a model), or those of a rectangle.</summary>
    public sealed class BuildingRequest
    {
        public GeoArea? Area;
        public List<GeoPoint> Points = new List<GeoPoint>();
        public double Metres = 300;

        /// <summary>The largest ground asked for, in square kilometres, and the most points.</summary>
        public const double MaxSquareKm = 100;
        public const int MaxPoints = 200;

        public double SquareKm => Area?.SquareKm ?? Points.Count * Math.PI * Metres * Metres / 1e6;

        public void Check()
        {
            if (!Area.HasValue && Points.Count == 0) throw new FormatException("There is no place to look for buildings round: say an area.");
            if (!Area.HasValue && !(Metres > 0 && Metres <= 5000)) throw new FormatException("The distance round each place must be over 0 and up to 5 km.");
            if (!Area.HasValue && Points.Count > MaxPoints) throw new FormatException($"There are {Points.Count} places; the most to ask round at once is {MaxPoints}: say an area.");
            if (SquareKm > MaxSquareKm)
                throw new FormatException(string.Format(CultureInfo.InvariantCulture, "That is {0:0} km² of ground; the most is {1:0}: a town has thousands of buildings in each. Ask for less round the places, or a smaller area.", SquareKm, MaxSquareKm));
        }

        /// <summary>Whether a point is where it was asked.</summary>
        public bool Has(GeoPoint p)
        {
            if (Area is GeoArea a) return p.Lon >= a.West && p.Lon <= a.East && p.Lat >= a.South && p.Lat <= a.North;
            foreach (var c in Points)
                if (Math.Abs(c.Lat - p.Lat) * 110000 <= Metres && c.DistanceTo(p) <= Metres) return true;
            return false;
        }

        /// <summary>Whether a side of an outline passes where it was asked.</summary>
        internal bool Crosses(List<GeoPoint> ring)
        {
            for (int i = 0; i < ring.Count; i++)
            {
                GeoPoint p = ring[i], q = ring[(i + 1) % ring.Count];
                double dx = GeoPoint.Turn(q.Lon - p.Lon), dy = q.Lat - p.Lat;
                if (Area is GeoArea a)
                {
                    // the part of the side within the rectangle
                    double from = 0, to = 1;
                    foreach (var (step, room) in new[] { (-dx, p.Lon - a.West), (dx, a.East - p.Lon), (-dy, p.Lat - a.South), (dy, a.North - p.Lat) })
                        if (step == 0) { if (room < 0) from = 2; }
                        else if (step < 0) from = Math.Max(from, room / step);
                        else to = Math.Min(to, room / step);
                    if (from <= to) return true;
                    continue;
                }
                foreach (var c in Points)
                {
                    GeoPoint.Radii(c.Lat, out double north, out double east);
                    north *= GeoPoint.Deg; east *= GeoPoint.Deg;
                    double x = dx * east, y = dy * north, px = GeoPoint.Turn(c.Lon - p.Lon) * east, py = (c.Lat - p.Lat) * north, sq = x * x + y * y;
                    double t = sq > 0 ? Math.Max(0, Math.Min(1, (px * x + py * y) / sq)) : 0;
                    if ((px - t * x) * (px - t * x) + (py - t * y) * (py - t * y) <= Metres * Metres) return true;
                }
            }
            return false;
        }

        /// <summary>The question to an Overpass server: the outlines tagged as buildings, with their points, as OpenStreetMap XML.</summary>
        public string Query()
        {
            string D(double v) => GeoArea.Degrees(v);
            var where = Area is GeoArea a ? new List<string> { $"({D(a.South)},{D(a.West)},{D(a.North)},{D(a.East)})" }
                                          : Points.Select(p => $"(around:{Metres.ToString("0.#", CultureInfo.InvariantCulture)},{D(p.Lat)},{D(p.Lon)})").ToList();
            return "[out:xml][timeout:90];(" + string.Concat(where.Select(w => $"way[\"building\"]{w};relation[\"building\"][\"type\"=\"multipolygon\"]{w};")) + ");(._;>;);out body;";
        }
    }

    /// <summary>The buildings of a map file: their heights, what the data do not say, their download and their shape.</summary>
    public static class MapBuildings
    {
        /// <summary>The most drawn at once.</summary>
        public const int Most = 20000;
        /// <summary>The height proposed when too few buildings of the data say theirs: two floors.</summary>
        public const double Usual = 6;

        private static readonly string[] HeightNames = { "height", "building:height", "building_height", "est_height" }, FloorNames = { "building:levels", "levels", "floors", "num_floors" };

        /// <summary>What was found, and what the data do not say.</summary>
        public sealed class Look
        {
            public List<GeoBuilding> Buildings = new List<GeoBuilding>();
            /// <summary>Those whose height neither the data nor the person say, by what they are.</summary>
            public SortedDictionary<string, int> Unsaid = new SortedDictionary<string, int>(StringComparer.Ordinal);
            /// <summary>The height proposed for them: the middle one of those that say theirs, or <see cref="Usual"/>.</summary>
            public double Proposal = Usual;
            /// <summary>How many say it.</summary>
            public int Said;
            /// <summary>Properties with numbers, when no building says its height: one may be it, by another name.</summary>
            public List<string> Properties = new List<string>();
            public bool Open => Unsaid.Count > 0;
        }

        /// <summary>The buildings of <paramref name="shapes"/> that <paramref name="where"/> asks for (null: all).</summary>
        public static Look Of(IEnumerable<GeoShape> shapes, BuildingAnswers answers, BuildingRequest where = null)
        {
            var all = shapes.ToList();
            // a layer of buildings may not say of each that it is one; a file of everything does
            if (all.Exists(s => s.Tags.ContainsKey("building"))) all.RemoveAll(s => !s.Tags.TryGetValue("building", out string b) || b == "no");
            all.RemoveAll(s => s.Tags.TryGetValue("location", out string l) && l == "underground");
            // (a large hall may have no corner in what is asked)
            if (where != null) all.RemoveAll(s => !s.Rings[0].Exists(where.Has) && !where.Crosses(s.Rings[0]) && !where.Points.Exists(p => GeoFiles.Around(s.Rings[0], p)));
            if (all.Count > Most) throw new FormatException($"There are {all.Count} buildings there; the most drawn is {Most}: ask for less round the places, or a smaller area.");
            foreach (string named in new[] { answers.HeightProperty, answers.FloorsProperty })
                if (!string.IsNullOrEmpty(named) && all.Count > 0 && !all.Exists(s => s.Tags.ContainsKey(named)))
                    throw new FormatException($"No building has a property '{named}'.{NameSuggestions.DidYouMean(named, all.SelectMany(s => s.Tags.Keys).Distinct().ToList())}");

            var look = new Look();
            foreach (var s in all)
            {
                string kind = s.Tags.TryGetValue("building", out string k) && k.Length > 0 ? k : "yes";
                double? height = Said(s.Tags, answers.HeightProperty, HeightNames, 1) ?? Said(s.Tags, answers.FloorsProperty, FloorNames, answers.Floor);
                double from = Said(s.Tags, null, new[] { "min_height", "building:min_height" }, 1) ?? Said(s.Tags, null, new[] { "building:min_level", "min_level" }, answers.Floor) ?? 0;
                look.Buildings.Add(new GeoBuilding { Rings = s.Rings, Kind = kind, Height = height ?? 0, Base = height.HasValue && from < height ? from : 0, Assumed = !height.HasValue });
            }
            var said = look.Buildings.Where(b => !b.Assumed).Select(b => b.Height).OrderBy(h => h).ToList();
            look.Said = said.Count;
            if (said.Count >= 10) look.Proposal = Math.Round(said[said.Count / 2], 1);
            foreach (var b in look.Buildings.Where(b => b.Assumed))
            {
                double? h = answers.Heights.TryGetValue(b.Kind, out double of) ? of : answers.Height;
                if (h.HasValue) b.Height = Math.Round(h.Value * (1 + answers.Spread * Chance(b.Rings[0][0])), 1);
                else { look.Unsaid[b.Kind] = (look.Unsaid.TryGetValue(b.Kind, out int n) ? n : 0) + 1; b.Height = look.Proposal; }
            }
            if (said.Count == 0)
                look.Properties = all.SelectMany(s => s.Tags).Where(t => Metres(t.Value).HasValue).GroupBy(t => t.Key).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Key).Take(20).ToList();
            return look;
        }

        // from -1 to 1, by where the building is: the same one each time it is raised, whatever others there are
        private static double Chance(GeoPoint at)
        {
            ulong h = 14695981039346656037;
            foreach (long part in new[] { (long)Math.Round(at.Lon * 1e6), (long)Math.Round(at.Lat * 1e6) }) h = (h ^ (ulong)part) * 1099511628211;
            h ^= h >> 33;
            h *= 0xff51afd7ed558ccd;
            h ^= h >> 33;
            return (h >> 11) / (double)(1UL << 53) * 2 - 1;
        }

        private static double? Said(Dictionary<string, string> tags, string named, string[] usual, double times)
        {
            if (!string.IsNullOrEmpty(named)) return tags.TryGetValue(named, out string v) ? Metres(v) * times : null;
            foreach (string n in usual)
                foreach (var t in tags)
                    if (string.Equals(t.Key, n, StringComparison.OrdinalIgnoreCase) && Metres(t.Value) is double d) return d * times;
            return null;
        }

        // '12', '12.5 m', '40 ft', "40'"; null: anything else, or a height no building has
        private static double? Metres(string text)
        {
            var m = Regex.Match(text ?? "", @"^\s*([0-9]+(?:\.[0-9]+)?)\s*(m|ft|')?\s*$");
            if (!m.Success) return null;
            double v = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * (m.Groups[2].Value.Length > 0 && m.Groups[2].Value != "m" ? 0.3048 : 1);
            return v > 0 && v <= 1000 ? v : (double?)null;
        }

        /// <summary>Downloads the buildings of <paramref name="request"/> into <paramref name="path"/> (<c>.osm</c>): there only when the whole answer came
        /// and has some. Sends the area, or the points and the distance, and <paramref name="agent"/>, nothing else.</summary>
        public static int Save(RoadSource source, BuildingRequest request, string path, string agent, CancellationToken cancel = default, Action<long> progress = null)
        {
            string wrong = source.Kind != RoadSource.Way.Overpass ? $"'{source.Name}' is not a server of OpenStreetMap data" : source.Problem();
            if (wrong != null) throw new FormatException(wrong + ".");
            request.Check();
            string part = path + ".part";
            try
            {
                RoadDownload.Ask(source, agent, cancel, (HttpClient http, CancellationToken stop) => RoadDownload.Overpass(http, source, request.Query(), part, stop, progress));
                int found;
                try { found = GeoFiles.Read(part, shapes: true).Shapes.Count; }
                catch (FormatException e) { throw new IOException($"The answer of {source.Name} is not a map: {e.Message}", e); }
                if (found == 0) throw new IOException($"{source.Name} has no building there.");
                if (File.Exists(path)) File.Delete(path);
                File.Move(part, path);
                return found;
            }
            finally { if (File.Exists(part)) File.Delete(part); }
        }
    }

    /// <summary>
    /// The shape of some buildings, in metres from the origin of a map: <c>x</c> east, <c>y</c> up, <c>z</c> north. Walls and roofs apart, flat faces, each
    /// turned out (the cross product of a triangle's sides in its order points where its normal does).
    /// </summary>
    public sealed class BuildingShape
    {
        public readonly List<float> Points = new List<float>(), Normals = new List<float>();
        public readonly List<int> Walls = new List<int>(), Roofs = new List<int>();
        /// <summary>The buildings drawn, those whose outline crosses itself or has no ground inside, and the courtyards that could not be cut out.</summary>
        public int Drawn, Wrong, Filled;

        public static BuildingShape Of(IEnumerable<GeoBuilding> buildings, GeoProjection ground)
        {
            var shape = new BuildingShape();
            foreach (var b in buildings) if (shape.Add(b, ground)) shape.Drawn++; else shape.Wrong++;
            return shape;
        }

        private bool Add(GeoBuilding b, GeoProjection ground)
        {
            var rings = new List<List<Flat>>();
            foreach (var r in b.Rings)
            {
                var ring = Clean(r.Select(p => { ground.ToMetres(p, out double e, out double n); return new Flat(e, n); }));
                double turn = Area(ring);
                if (ring.Count < 3 || Math.Abs(turn) < 0.5) { if (rings.Count == 0) return false; continue; }
                // the outline to the left, the courtyards to the right: what is inside is always on the left
                if (turn > 0 != (rings.Count == 0)) ring.Reverse();
                rings.Add(ring);
            }
            if (Tangled(rings[0], rings[0])) return false;
            // a courtyard that touches the outline, or one drawn twice, cannot be cut out: it is left as roof
            int said = rings.Count;
            for (int i = rings.Count - 1; i > 0; i--)
                if (Enumerable.Range(0, i + 1).Any(k => Tangled(rings[i], rings[k]) || k > 0 && k < i && rings[i].TrueForAll(p => rings[k].Exists(q => Same(p, q))))) rings.RemoveAt(i);
            if (!Triangles(rings, out var roof))
            {
                rings.RemoveRange(1, rings.Count - 1);
                if (!Triangles(rings, out roof)) return false;
            }
            Filled += said - rings.Count;
            foreach (var ring in rings)
                for (int i = 0; i < ring.Count; i++)
                {
                    Flat p = ring[i], q = ring[(i + 1) % ring.Count];
                    double dx = q.X - p.X, dy = q.Y - p.Y, long_ = Math.Sqrt(dx * dx + dy * dy);
                    int at = Points.Count / 3;
                    foreach (var (x, y, z) in new[] { (p.X, b.Base, p.Y), (q.X, b.Base, q.Y), (q.X, b.Height, q.Y), (p.X, b.Height, p.Y) }) Point(x, y, z, dy / long_, 0, -dx / long_);
                    Walls.AddRange(new[] { at, at + 2, at + 1, at, at + 3, at + 2 });
                }
            Flats(roof, b.Height, 1);
            if (b.Base > 0) Flats(roof, b.Base, -1);        // seen from below
            return true;
        }

        private void Flats(List<Flat> triangles, double height, int up)
        {
            for (int i = 0; i < triangles.Count; i += 3)
            {
                int at = Points.Count / 3;
                for (int k = 0; k < 3; k++) Point(triangles[i + k].X, height, triangles[i + k].Y, 0, up, 0);
                Roofs.AddRange(up > 0 ? new[] { at, at + 2, at + 1 } : new[] { at, at + 1, at + 2 });
            }
        }

        private void Point(double x, double y, double z, double nx, double ny, double nz)
        {
            Points.Add((float)x); Points.Add((float)y); Points.Add((float)z);
            Normals.Add((float)nx); Normals.Add((float)ny); Normals.Add((float)nz);
        }

        // ── a flat outline in triangles ──────────────────────────────────────

        private readonly struct Flat
        {
            public readonly double X, Y;
            public Flat(double x, double y) { X = x; Y = y; }
        }

        // without the point that closes it, nor one on the last or in the middle of a straight side
        private static List<Flat> Clean(IEnumerable<Flat> points)
        {
            var ring = new List<Flat>();
            foreach (var p in points) if (ring.Count == 0 || Far(ring[ring.Count - 1], p)) ring.Add(p);
            while (ring.Count > 1 && !Far(ring[0], ring[ring.Count - 1])) ring.RemoveAt(ring.Count - 1);
            for (int i = ring.Count - 1; i >= 0 && ring.Count > 3; i--)
            {
                Flat a = ring[(i + ring.Count - 1) % ring.Count], b = ring[i], c = ring[(i + 1) % ring.Count];
                if (Math.Abs(Cross(a, b, c)) < 1e-3 * Math.Sqrt((c.X - a.X) * (c.X - a.X) + (c.Y - a.Y) * (c.Y - a.Y))) ring.RemoveAt(i);
            }
            return ring;
        }

        private static bool Far(Flat a, Flat b) => Math.Abs(a.X - b.X) > 0.02 || Math.Abs(a.Y - b.Y) > 0.02;

        private static double Cross(Flat a, Flat b, Flat c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

        private static double Area(List<Flat> ring)
        {
            double s = 0;
            for (int i = 0; i < ring.Count; i++) { Flat p = ring[i], q = ring[(i + 1) % ring.Count]; s += p.X * q.Y - q.X * p.Y; }
            return s / 2;
        }

        // Cuts ears: each courtyard is first joined to the outline by a cut to a corner seen from it; one with none leaves the list. False: no way
        // to cut it all.
        private static bool Triangles(List<List<Flat>> rings, out List<Flat> triangles)
        {
            triangles = new List<Flat>();
            var ring = new List<Flat>(rings[0]);
            foreach (var hole in rings.Skip(1).OrderByDescending(h => h.Max(p => p.X)).ToList()) if (!Join(ring, hole, rings)) rings.Remove(hole);
            var left = Enumerable.Range(0, ring.Count).ToList();
            for (int i = 0, tried = 0; left.Count > 2;)
            {
                int n = left.Count;
                Flat a = ring[left[(i + n - 1) % n]], b = ring[left[i % n]], c = ring[left[(i + 1) % n]];
                double turn = Cross(a, b, c);
                if (turn > 1e-9 && !left.Exists(k => Inside(ring[k], a, b, c))
                    // (where two courtyards are cut to the same corner, only one of its two points sees the other end)
                    && (n <= 4 || Opens(ring[left[(i + n - 2) % n]], a, b, c) && Opens(b, c, ring[left[(i + 2) % n]], a)) 
                    // (one in the middle of a side goes, unless another point stands there: the side would pass through it. When nothing else is left, it goes too)
                    || Math.Abs(turn) <= 1e-9 && (tried >= n || !left.Exists(k => k != left[i % n] && Same(ring[k], b))))
                {
                    if (turn > 1e-9) { triangles.Add(a); triangles.Add(b); triangles.Add(c); }
                    left.RemoveAt(i % n);
                    i = i % n == 0 ? left.Count - 1 : i % n - 1;
                    tried = 0;
                }
                else { i = (i + 1) % n; if (++tried > 2 * n) return false; }
            }
            return true;
        }

        // whether p is on the inner side of the corner at b, or along one of its sides
        private static bool Opens(Flat a, Flat b, Flat c, Flat p)
            => Cross(a, b, c) >= 0 ? Cross(a, b, p) >= -1e-9 && Cross(b, c, p) >= -1e-9 : Cross(a, b, p) >= -1e-9 || Cross(b, c, p) >= -1e-9;

        // whether a side of one crosses a side of the other (touching is not crossing)
        private static bool Tangled(List<Flat> one, List<Flat> other)
        {
            for (int i = 0; i < one.Count; i++)
            {
                Flat p = one[i], q = one[(i + 1) % one.Count];
                double left = Math.Min(p.X, q.X), right = Math.Max(p.X, q.X), low = Math.Min(p.Y, q.Y), high = Math.Max(p.Y, q.Y);
                for (int k = one == other ? i + 1 : 0; k < other.Count; k++)
                {
                    Flat a = other[k], b = other[(k + 1) % other.Count];
                    if (a.X < left && b.X < left || a.X > right && b.X > right || a.Y < low && b.Y < low || a.Y > high && b.Y > high) continue;
                    if (Cross(p, q, a) * Cross(p, q, b) < 0 && Cross(a, b, p) * Cross(a, b, q) < 0) return true;
                }
            }
            return false;
        }

        // inside the triangle or on its sides, but not one of its corners (a cut passes twice by the same place)
        private static bool Inside(Flat p, Flat a, Flat b, Flat c)
            => !Same(p, a) && !Same(p, b) && !Same(p, c) && Cross(a, b, p) >= 0 && Cross(b, c, p) >= 0 && Cross(c, a, p) >= 0;

        private static bool Same(Flat a, Flat b) => a.X == b.X && a.Y == b.Y;

        private static bool Join(List<Flat> ring, List<Flat> hole, List<List<Flat>> rings)
        {
            int from = 0;
            for (int i = 1; i < hole.Count; i++) if (hole[i].X > hole[from].X) from = i;
            Flat p = hole[from];
            foreach (int k in Enumerable.Range(0, ring.Count).OrderBy(k => (ring[k].X - p.X) * (ring[k].X - p.X) + (ring[k].Y - p.Y) * (ring[k].Y - p.Y)))
            {
                Flat q = ring[k];
                // the cut must leave the corner towards the inside, and cross nothing
                Flat before = ring[(k + ring.Count - 1) % ring.Count], after = ring[(k + 1) % ring.Count];
                bool convex = Cross(before, q, after) >= 0, inside = convex ? Cross(before, q, p) > 0 && Cross(q, after, p) > 0 : Cross(before, q, p) > 0 || Cross(q, after, p) > 0;
                if (!inside || Crosses(p, q, ring) || rings.Skip(1).Any(r => Crosses(p, q, r))) continue;
                var way = new List<Flat>();
                for (int i = 0; i <= hole.Count; i++) way.Add(hole[(from + i) % hole.Count]);
                way.Add(q);
                ring.InsertRange(k + 1, way);
                return true;
            }
            return false;
        }

        private static bool Crosses(Flat p, Flat q, List<Flat> ring)
        {
            for (int i = 0; i < ring.Count; i++)
            {
                Flat a = ring[i], b = ring[(i + 1) % ring.Count];
                if (Same(a, p) || Same(a, q) || Same(b, p) || Same(b, q)) continue;
                double s = Cross(p, q, a), t = Cross(p, q, b), u = Cross(a, b, p), v = Cross(a, b, q);
                if (s * t <= 0 && u * v <= 0) return true;
            }
            return false;
        }
    }
}
