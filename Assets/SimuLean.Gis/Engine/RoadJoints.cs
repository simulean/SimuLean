using System;
using System.Collections.Generic;
using System.Linq;

namespace SimuLean.Gis
{
    // Roads that meet and share no point: layers drawn by hand, or two files.
    public static partial class RoadImport
    {
        // The stretches between two points of the lines, by the squares of ground they pass.
        private sealed class Ground
        {
            private readonly Dictionary<(long, long), List<(Line line, int i)>> cells = new Dictionary<(long, long), List<(Line, int)>>();
            private readonly double size;

            public Ground(List<Line> lines)
            {
                var lengths = new List<double>();
                foreach (var l in lines) for (int i = 1; i < l.Points.Count; i++) lengths.Add(Math.Abs(l.Points[i].East - l.Points[i - 1].East) + Math.Abs(l.Points[i].North - l.Points[i - 1].North));
                lengths.Sort();
                // by the middle one, which a few points very far away do not change; larger where the lines are very long, so that the squares they pass stay a million
                size = lengths.Count == 0 ? 50 : Math.Max(lengths.Sum() / 1e6, Math.Max(5, Math.Min(2000, 2 * lengths[lengths.Count / 2])));
                foreach (var l in lines)
                    for (int i = 1; i < l.Points.Count; i++)
                        foreach (var c in Cells(l.Points[i - 1], l.Points[i], 0))
                        {
                            if (!cells.TryGetValue(c, out var list)) cells[c] = list = new List<(Line, int)>();
                            list.Add((l, i));
                        }
            }

            private IEnumerable<(long, long)> Cells(Vertex a, Vertex b, double margin)
            {
                long Of(double v) => (long)Math.Floor(v / size);
                long x1 = Of(Math.Min(a.East, b.East) - margin), x2 = Of(Math.Max(a.East, b.East) + margin);
                for (long x = x1; x <= x2; x++)
                {
                    // the part of the stretch over this column
                    double n1 = a.North, n2 = b.North, dx = b.East - a.East;
                    if (Math.Abs(dx) > 1e-9)
                    {
                        double At(double east) => a.North + (b.North - a.North) * Math.Max(0, Math.Min(1, (east - a.East) / dx));
                        n1 = At(x * size - margin); n2 = At((x + 1) * size + margin);
                    }
                    for (long y = Of(Math.Min(n1, n2) - margin), last = Of(Math.Max(n1, n2) + margin); y <= last; y++) yield return (x, y);
                }
            }

            /// <summary>The stretches that may be within <paramref name="margin"/> of that from a to b, each once, in the order of the data.</summary>
            public IEnumerable<(Line line, int i)> Near(Vertex a, Vertex b, double margin)
            {
                var seen = new HashSet<(Line, int)>();
                foreach (var c in Cells(a, b, margin))
                    if (cells.TryGetValue(c, out var list))
                        foreach (var s in list) if (seen.Add(s)) yield return s;
            }
        }

        private static GeoProjection Project(List<Line> lines)
        {
            if (lines.Count == 0) return null;
            var ground = new GeoProjection(lines[0].Points[0].At);
            foreach (var l in lines) foreach (var v in l.Points) ground.ToMetres(v.At, out v.East, out v.North);
            return ground;
        }

        // Points to put in a line after its point i - 1, by how far along.
        private sealed class Inserts
        {
            private readonly Dictionary<Line, List<(int i, double at, Vertex v)>> of = new Dictionary<Line, List<(int, double, Vertex)>>();

            public void Add(Line line, int i, double at, Vertex v)
            {
                if (!of.TryGetValue(line, out var list)) of[line] = list = new List<(int, double, Vertex)>();
                list.Add((i, at, v));
            }

            public void Apply()
            {
                foreach (var kv in of)
                {
                    var points = new List<Vertex>();
                    var add = kv.Value.OrderBy(x => x.i).ThenBy(x => x.at).ToList();
                    int k = 0;
                    void Put(Vertex v) { if (points.Count == 0 || points[points.Count - 1] != v) points.Add(v); }
                    for (int i = 0; i < kv.Key.Points.Count; i++)
                    {
                        while (k < add.Count && add[k].i == i) Put(add[k++].v);
                        Put(kv.Key.Points[i]);
                    }
                    kv.Key.Points = points;
                }
            }
        }

        // Joins the ends that touch nothing to the road within reach, another or a later stretch of their own: to its nearest point when that is within reach, else between two
        // of them, where the end becomes a point of that road. Returns how many.
        private static int Ends(List<Line> lines, double reach)
        {
            var drawn = Project(lines);
            var uses = new Dictionary<Vertex, int>();
            foreach (var l in lines) foreach (var v in l.Points) uses[v] = uses.TryGetValue(v, out int n) ? n + 1 : 1;
            var ground = new Ground(lines);
            var inserts = new Inserts();
            var became = new Dictionary<Vertex, Vertex>();
            int joined = 0;
            foreach (var line in lines)
            {
                double[] along = null;   // how far along itself each of its points is
                foreach (int end in new[] { 0, line.Points.Count - 1 })
                {
                    Vertex v = line.Points[end];
                    if (uses[v] != 1) continue;
                    if (along == null)
                    {
                        along = new double[line.Points.Count];
                        for (int i = 1; i < along.Length; i++) along[i] = along[i - 1] + line.Points[i - 1].At.DistanceTo(line.Points[i].At);
                    }
                    double wide = drawn.Across(v.At.Lat);   // (the ground there, not the drawing)
                    Vertex point = null;
                    Line road = null;
                    double nearest = reach, side = reach, where = 0;
                    int stretch = 0;
                    foreach (var (other, i) in ground.Near(v, v, reach / Math.Min(1, wide)))
                    {
                        if (other == line && !((end == 0 ? along[i - 1] : along[along.Length - 1] - along[i]) > 3 * reach)) continue;
                        Vertex a = other.Points[i - 1], b = other.Points[i];
                        foreach (var p in new[] { a, b })
                        {
                            if (other.Apart && p != other.Points[0] && p != other.Points[other.Points.Count - 1]) continue;   // a bridge is met at its ends
                            double de = (p.East - v.East) * wide, d = Math.Sqrt(de * de + (p.North - v.North) * (p.North - v.North));
                            if (d <= nearest && (point == null || d < nearest) && !became.ContainsKey(p)) { nearest = d; point = p; }
                        }
                        double dx = (b.East - a.East) * wide, dy = b.North - a.North, sq = dx * dx + dy * dy, ve = (v.East - a.East) * wide;
                        if (!(sq > 0) || other.Apart) continue;
                        double t = (ve * dx + (v.North - a.North) * dy) / sq;
                        if (t <= 0 || t >= 1) continue;
                        double far = Math.Abs(ve * dy - (v.North - a.North) * dx) / Math.Sqrt(sq);
                        if (far <= side && (road == null || far < side)) { side = far; road = other; stretch = i; where = t; }
                    }
                    if (point != null) { became[v] = point; uses[point]++; }
                    else if (road != null) { inserts.Add(road, stretch, where, v); uses[v]++; }
                    else continue;
                    joined++;
                }
            }
            inserts.Apply();
            if (became.Count > 0)
                foreach (var l in lines)
                    for (int i = 0; i < l.Points.Count; i++) if (became.TryGetValue(l.Points[i], out var to)) l.Points[i] = to;
            return joined;
        }

        // The ends that still touch nothing and stop within `reach` of a road they do not meet: where they are and how far from it, the
        // nearest first. A road that meets that one elsewhere is a branch of it, not a gap.
        private static List<(double far, Vertex end)> Gaps(List<Line> lines, double reach)
        {
            var drawn = Project(lines);
            var uses = new Dictionary<Vertex, int>();
            foreach (var l in lines) foreach (var v in l.Points) uses[v] = uses.TryGetValue(v, out int n) ? n + 1 : 1;
            var through = new Dictionary<Vertex, List<Line>>();
            foreach (var l in lines)
                foreach (var v in l.Points)
                {
                    if (uses[v] == 1) continue;
                    if (!through.TryGetValue(v, out var there)) through[v] = there = new List<Line>();
                    there.Add(l);
                }
            var ground = new Ground(lines);
            var gaps = new List<(double far, Vertex end)>();
            foreach (var line in lines)
            {
                var meets = new HashSet<Line>();
                foreach (var v in line.Points) if (through.TryGetValue(v, out var there)) meets.UnionWith(there);
                foreach (int end in new[] { 0, line.Points.Count - 1 })
                {
                    Vertex v = line.Points[end];
                    if (uses[v] != 1) continue;
                    double nearest = double.PositiveInfinity, wide = drawn.Across(v.At.Lat);
                    foreach (var (other, i) in ground.Near(v, v, reach / Math.Min(1, wide)))
                    {
                        if (other == line || other.Apart || meets.Contains(other)) continue;
                        Vertex a = other.Points[i - 1], b = other.Points[i];
                        double dx = (b.East - a.East) * wide, dy = b.North - a.North, sq = dx * dx + dy * dy, ve = (v.East - a.East) * wide;
                        double t = sq > 0 ? Math.Max(0, Math.Min(1, (ve * dx + (v.North - a.North) * dy) / sq)) : 0;
                        double east = t * dx - ve, north = a.North + t * dy - v.North;
                        nearest = Math.Min(nearest, Math.Sqrt(east * east + north * north));
                    }
                    if (nearest <= reach) gaps.Add((nearest, v));
                }
            }
            return gaps.OrderBy(g => g.far).ThenBy(g => g.end.Id, StringComparer.Ordinal).ToList();
        }

        // The crossings without a common point of roads at the same level, of a road with itself too; joined when asked. Returns how many.
        private static int Crossings(List<Line> lines, double reach, List<Vertex> vertices, bool join)
        {
            var level = lines.FindAll(l => !l.Apart && !l.Class.OneWay);
            Project(lines);
            var ground = new Ground(level);
            var order = new Dictionary<Line, int>();
            foreach (var l in level) order[l] = order.Count;
            var inserts = new Inserts();
            var made = new Dictionary<string, Vertex>(StringComparer.Ordinal);
            foreach (var v in vertices) made[v.Id] = v;
            var counted = new HashSet<(Line, Line, Vertex)>();
            var projection = lines.Count > 0 ? new GeoProjection(lines[0].Points[0].At) : null;
            var added = new HashSet<Vertex>();
            int crossings = 0;
            foreach (var line in level)
                for (int i = 1; i < line.Points.Count; i++)
                {
                    Vertex a = line.Points[i - 1], b = line.Points[i];
                    foreach (var (other, j) in ground.Near(a, b, 0))
                    {
                        if (order[other] < order[line] || other == line && j <= i + 1) continue;
                        Vertex c = other.Points[j - 1], d = other.Points[j];
                        if (a == c || a == d || b == c || b == d) continue;
                        double ax = b.East - a.East, ay = b.North - a.North, cx = d.East - c.East, cy = d.North - c.North, cross = ax * cy - ay * cx;
                        if (Math.Abs(cross) < 1e-9) continue;
                        double t = ((c.East - a.East) * cy - (c.North - a.North) * cx) / cross, u = ((c.East - a.East) * ay - (c.North - a.North) * ax) / cross;
                        if (!(t >= 0 && t <= 1 && u >= 0 && u <= 1)) continue;
                        double first = a.At.DistanceTo(b.At), second = c.At.DistanceTo(d.At);
                        Vertex At(Vertex from, Vertex to, double at, double length) => at * length <= reach ? from : (1 - at) * length <= reach ? to : null;
                        Vertex mine = At(a, b, t, first), its = At(c, d, u, second), joint = mine ?? its;
                        if (joint == null)
                        {
                            var at = projection.ToGeo(a.East + t * ax, a.North + t * ay);
                            string id = IdOf(at);
                            if (!made.TryGetValue(id, out joint)) made[id] = joint = new Vertex { Id = id, At = at, East = a.East + t * ax, North = a.North + t * ay };
                            if (join) added.Add(joint);
                        }
                        if (other != line && line.Points.Contains(joint) && other.Points.Contains(joint) || !counted.Add((line, other, joint))) continue;
                        crossings++;
                        if (!join) continue;
                        if (joint != mine) inserts.Add(line, i, t, joint);
                        // (a point of each within reach: this road passes by the other's too)
                        inserts.Add(other, j, u, joint);
                    }
                }
            if (join) { inserts.Apply(); var had = new HashSet<Vertex>(vertices); vertices.AddRange(added.Where(v => !had.Contains(v)).OrderBy(v => v.Id, StringComparer.Ordinal)); }
            return crossings;
        }

        internal const double GapReach = 25;   // metres: a wider one is a road that ends there

        /// <summary>What the roads of a map lack where they meet, and the gaps wider than what is joined.</summary>
        internal static void Joints(GeoMap map, RoadImportSettings s, out int ends, out int crossings, out double largestShare, out List<(double far, GeoPoint at)> gaps)
        {
            var vertices = new List<Vertex>();
            var lines = Lines(map, s, new RoadImportReport(), vertices, unknownToo: true);
            ends = Ends(lines, s.JoinReach);
            gaps = Gaps(lines, Math.Max(GapReach, s.JoinReach)).ConvertAll(g => (g.far, g.end.At));
            crossings = Crossings(lines, s.JoinReach, vertices, false);
            // the share of the largest part that hangs together, with the ends joined
            var root = new Dictionary<Vertex, Vertex>();
            Vertex Root(Vertex v)
            {
                while (root.TryGetValue(v, out var up) && up != v) { if (root.TryGetValue(up, out var next)) root[v] = next; v = up; }
                return v;
            }
            foreach (var l in lines) for (int i = 1; i < l.Points.Count; i++) { Vertex a = Root(l.Points[i - 1]), b = Root(l.Points[i]); if (a != b) root[a] = b; }
            var length = new Dictionary<Vertex, double>();
            double total = 0;
            foreach (var l in lines)
                for (int i = 1; i < l.Points.Count; i++)
                {
                    double d = l.Points[i - 1].At.DistanceTo(l.Points[i].At);
                    Vertex r = Root(l.Points[i]);
                    length[r] = (length.TryGetValue(r, out double had) ? had : 0) + d;
                    total += d;
                }
            largestShare = total > 0 ? length.Values.Max() / total : 1;
        }
    }
}
