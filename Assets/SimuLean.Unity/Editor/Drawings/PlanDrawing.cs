using System;
using System.Collections.Generic;
using System.Linq;

namespace SimuLean.Drawings
{
    /// <summary>A rectangle of a drawing, in its units: x to the right, y up. In doubles: a drawing in the coordinates of a country has seven figures before the point.</summary>
    public readonly struct PlanBox
    {
        public readonly double X0, Y0, X1, Y1;
        public PlanBox(double x0, double y0, double x1, double y1) { X0 = Math.Min(x0, x1); Y0 = Math.Min(y0, y1); X1 = Math.Max(x0, x1); Y1 = Math.Max(y0, y1); }
        public double Width => X1 - X0;
        public double Height => Y1 - Y0;
        public double Longest => Math.Max(Width, Height);
        public double MiddleX => (X0 + X1) / 2;
        public double MiddleY => (Y0 + Y1) / 2;
        public PlanBox Grown(double by) => new PlanBox(X0 - by, Y0 - by, X1 + by, Y1 + by);
        public bool Holds(double x, double y) => x >= X0 && x <= X1 && y >= Y0 && y <= Y1;

        /// <summary>The part of a segment inside the rectangle; false: none of it is.</summary>
        public bool Clip(ref double ax, ref double ay, ref double bx, ref double by)
        {
            double dx = bx - ax, dy = by - ay, from = 0, to = 1;
            if (!Cut(-dx, ax - X0, ref from, ref to) || !Cut(dx, X1 - ax, ref from, ref to) || !Cut(-dy, ay - Y0, ref from, ref to) || !Cut(dy, Y1 - ay, ref from, ref to)) return false;
            (ax, ay, bx, by) = (ax + from * dx, ay + from * dy, ax + to * dx, ay + to * dy);
            return true;
        }

        private static bool Cut(double slope, double room, ref double from, ref double to)
        {
            if (slope == 0) return room >= 0;
            double at = room / slope;
            if (slope < 0) from = Math.Max(from, at); else to = Math.Min(to, at);
            return from <= to;
        }
    }

    /// <summary>A unit that a drawing may be in.</summary>
    public sealed class PlanUnit
    {
        public readonly string Name;
        public readonly double Metres;
        private readonly int code;      // of $INSUNITS
        private PlanUnit(string name, double metres, int code) { Name = name; Metres = metres; this.code = code; }

        public static readonly IReadOnlyList<PlanUnit> All = new[]
        {
            new PlanUnit("Millimetres", 0.001, 4), new PlanUnit("Centimetres", 0.01, 5), new PlanUnit("Decimetres", 0.1, 14), new PlanUnit("Metres", 1, 6), new PlanUnit("Kilometres", 1000, 7),
            new PlanUnit("Inches", 0.0254, 1), new PlanUnit("Feet", 0.3048, 2), new PlanUnit("US survey feet", 1200.0 / 3937, 21), new PlanUnit("Yards", 0.9144, 10), new PlanUnit("Miles", 1609.344, 3),
        };

        /// <summary>The unit of a code of the drawing; null: it says none, or one that no plant is drawn in.</summary>
        public static PlanUnit OfCode(int code) => All.FirstOrDefault(u => u.code == code);
        public static PlanUnit Named(string name) => All.FirstOrDefault(u => u.Name == name);

        /// <summary>The scale of a drawing that somebody measured: how many metres one of its units is.</summary>
        public static PlanUnit Measured(double metres) => new PlanUnit(MeasuredName, metres, -1);
        public const string MeasuredName = "Set by a distance";
        public bool IsMeasured => code < 0;

        /// <summary>The unit of the list that a measured scale nearly is, and probably is: a door is known to a few centimetres. Null: none. Never yards, which are so near to metres that
        /// a door measured a little short would seem to be in them.</summary>
        public static PlanUnit Near(double metres) => All.Where(u => u.code != 10).OrderBy(u => Math.Abs(metres / u.Metres - 1)).ThenBy(u => u.code).FirstOrDefault(u => Math.Abs(metres / u.Metres - 1) < 0.07);

        /// <summary>A plant of these metres, on its longest side, can be so.</summary>
        public static bool Believable(double metres) => metres >= 3 && metres <= 3000;

        /// <summary>The units in which something of this size, in units of the drawing, would be a plant, without the one that is nearly another.</summary>
        public static IEnumerable<PlanUnit> BelievableFor(double longest) => All.Where(u => u.code != 21 && longest * u.Metres >= 5 && longest * u.Metres <= 2000);

        /// <summary>The likely unit of a drawing that does not say it: a plant is hundreds of metres at most, and thousands of millimetres at least.</summary>
        public static PlanUnit Likely(double longest) => Named(longest >= 1000 ? "Millimetres" : "Metres");
    }

    /// <summary>The lines of one layer: strokes, each a run of points.</summary>
    public sealed class PlanLayer
    {
        public readonly string Name;
        /// <summary>Off or frozen in the drawing.</summary>
        public bool Hidden { get; internal set; }
        /// <summary>How many strokes it has: a polyline is one.</summary>
        public int Lines => ends.Count;
        internal readonly List<double> points = new List<double>();     // x, y, x, y…
        internal readonly List<int> ends = new List<int>();             // where each stroke ends in points

        internal PlanLayer(string name) { Name = name; }

        /// <summary>Calls <paramref name="each"/> with the two ends of every straight piece.</summary>
        public void Segments(Action<double, double, double, double> each)
        {
            int at = 0;
            foreach (int end in ends)
            {
                for (int i = at + 2; i < end; i += 2) each(points[i - 2], points[i - 1], points[i], points[i + 1]);
                at = end;
            }
        }
    }

    /// <summary>What a drawing of a plant has that a floor plan can show: the lines of its layers, seen from above.</summary>
    public sealed class PlanDrawing
    {
        /// <summary>The layers that have lines, by name.</summary>
        public IReadOnlyList<PlanLayer> Layers { get; internal set; } = Array.Empty<PlanLayer>();
        /// <summary>The unit that the drawing says; null: it says none.</summary>
        public PlanUnit Unit { get; internal set; }
        /// <summary>What it has and is not drawn: how many, by the name that the file gives to its kind (TEXT, HATCH…).</summary>
        public IReadOnlyDictionary<string, int> LeftOut { get; internal set; } = new Dictionary<string, int>();
        internal Dictionary<(string layer, string kind), int> leftOn = new Dictionary<(string, string), int>();
        internal HashSet<string> emptyHidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);      // the layers off or frozen that have no lines, and so are not in Layers
        /// <summary>What whoever brings it should know, in sentences.</summary>
        public IReadOnlyList<string> Notes { get; internal set; } = Array.Empty<string>();

        /// <summary>The rectangle that the lines of some layers take, in whole or inside <paramref name="within"/>; null: there are none.</summary>
        public static PlanBox? Extent(IEnumerable<PlanLayer> layers, PlanBox? within = null)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            void Take(double x, double y) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
            foreach (var layer in layers)
            {
                if (within is PlanBox box) layer.Segments((ax, ay, bx, by) => { if (box.Clip(ref ax, ref ay, ref bx, ref by)) { Take(ax, ay); Take(bx, by); } });
                else for (int i = 0; i < layer.points.Count; i += 2) Take(layer.points[i], layer.points[i + 1]);
            }
            return x0 > x1 ? (PlanBox?)null : new PlanBox(x0, y0, x1, y1);
        }

        /// <summary>The end of a line of some layers that is nearest to a place, and not farther than <paramref name="within"/>; null: none.</summary>
        public static (double x, double y)? Nearest(IEnumerable<PlanLayer> layers, double x, double y, double within)
        {
            double best = within * within;
            (double, double)? found = null;
            foreach (var layer in layers)
                for (int i = 0; i < layer.points.Count; i += 2)
                {
                    double dx = layer.points[i] - x, dy = layer.points[i + 1] - y, far = dx * dx + dy * dy;
                    if (far <= best) (best, found) = (far, (layer.points[i], layer.points[i + 1]));
                }
            return found;
        }

        /// <summary>What is not drawn of the layers that are taken, in words: without those of <paramref name="layersOut"/> and those that are hidden in the drawing and have no lines.</summary>
        public string LeftOutInWords(ICollection<string> layersOut) => InWords(leftOn.Where(k => !layersOut.Contains(k.Key.layer) && !emptyHidden.Contains(k.Key.layer) && !k.Key.kind.EndsWith(Damaged, StringComparison.Ordinal)).Select(k => (k.Key.kind, k.Value)));

        internal const string Damaged = " (damaged)";

        /// <summary>The pieces of those layers that are damaged in the file, and so not drawn, in words; empty: none.</summary>
        public string DamagedInWords(ICollection<string> layersOut) => InWords(leftOn.Where(k => !layersOut.Contains(k.Key.layer) && k.Key.kind.EndsWith(Damaged, StringComparison.Ordinal)).Select(k => (k.Key.kind.Substring(0, k.Key.kind.Length - Damaged.Length), k.Value)));

        /// <summary>What was left out, in words: <c>120 texts, 14 hatches, 3 MLINE</c>; empty: nothing.</summary>
        public string LeftOutInWords() => InWords(LeftOut.Select(k => (k.Key, k.Value)));

        private static string InWords(IEnumerable<(string kind, int n)> all)
        {
            string Word(string kind) => kind.EndsWith("TEXT", StringComparison.Ordinal) || kind == "ATTRIB" ? "text" : kind.EndsWith("HATCH", StringComparison.Ordinal) ? "hatch" : kind.Contains("DIMENSION") ? "dimension" : kind;
            string Count(int n, string word) => n + " " + word + (n == 1 || word.Any(char.IsUpper) ? "" : word == "hatch" ? "es" : "s");
            return string.Join(", ", all.GroupBy(k => Word(k.kind)).Select(g => (g.Key, n: g.Sum(k => k.n))).OrderByDescending(g => g.n).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => Count(g.n, g.Key)));
        }
    }
}
