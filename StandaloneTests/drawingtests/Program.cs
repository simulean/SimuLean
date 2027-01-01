// Standalone tests of the reader of drawings for floor plans (SimuLean.Drawings): small DXF drawings written as text here, whose lengths and places are
// worked out by hand, and the picture made of them.
// Run: dotnet run  (from StandaloneTests/drawingtests); dotnet run -- --large: also times a drawing of 200,000 lines
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SimuLean.Drawings;

static class Program
{
    static int passed, failed;
    static void Check(bool cond, string what) { if (cond) passed++; else { failed++; Console.WriteLine("  FAIL: " + what); } }
    static void Same(object actual, object expected, string what) => Check(Equals(actual, expected), $"{what}: expected '{expected}', got '{actual}'");
    static void Near(double actual, double expected, string what, double within = 1e-6) => Check(Math.Abs(actual - expected) <= within, $"{what}: expected {expected}, got {actual}");
    static void Refused(string text, string said) => Refused(Encoding.ASCII.GetBytes(text), said);
    static void Refused(byte[] bytes, string said)
    {
        try { DxfReader.Read(bytes); Check(false, $"nothing was thrown for '{said}'"); }
        catch (FormatException e) { Check(e.Message.Contains(said), $"'{said}' in \"{e.Message}\""); }
    }
    static void Run(string name, Action test)
    {
        int before = failed;
        try { test(); } catch (Exception e) { failed++; Console.WriteLine("  EXCEPTION: " + e); }
        Console.WriteLine((failed == before ? "ok   " : "FAIL ") + name);
    }

    static PlanDrawing Read(Dxf d, Encoding encoding = null) => DxfReader.Read((encoding ?? Encoding.ASCII).GetBytes(d.Text()));
    static PlanLayer Of(PlanDrawing d, string layer) => d.Layers.SingleOrDefault(l => l.Name == layer) ?? throw new Exception($"no layer '{layer}' among {string.Join(", ", d.Layers.Select(l => l.Name))}");
    static double Length(PlanLayer l) { double sum = 0; l.Segments((ax, ay, bx, by) => sum += Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay))); return sum; }
    static double Length(PlanDrawing d) => d.Layers.Sum(Length);
    static void Box(PlanDrawing d, double x0, double y0, double x1, double y1, string what, double within = 1e-6)
    {
        var b = PlanDrawing.Extent(d.Layers) ?? throw new Exception(what + ": nothing drawn");
        Check(Math.Abs(b.X0 - x0) <= within && Math.Abs(b.Y0 - y0) <= within && Math.Abs(b.X1 - x1) <= within && Math.Abs(b.Y1 - y1) <= within, $"{what}: expected {x0} {y0} {x1} {y1}, got {b.X0} {b.Y0} {b.X1} {b.Y1}");
    }

    static int Main(string[] args)
    {
        Run("a line", () =>
        {
            var d = Read(new Dxf().Says("$INSUNITS", 70, 6).Line("WALLS", 1, 2, 4, 6));
            Near(Length(Of(d, "WALLS")), 5, "length");
            Same(d.Layers[0].Lines, 1, "lines");
            Same(d.LeftOut.Count + d.Notes.Count, 0, "nothing left out, nothing to say");
            Box(d, 1, 2, 4, 6, "where");
        });
        Run("a polyline, closed and with a bulge", () =>
        {
            Near(Length(Read(new Dxf().Put("LWPOLYLINE", "W", 90, 4, 70, 1, 43, 0.0, 10, 0.0, 20, 0.0, 10, 30.0, 20, 0.0, 10, 30.0, 20, 20.0, 10, 0.0, 20, 20.0))), 100, "the four sides");
            Near(Length(Read(new Dxf().Put("LWPOLYLINE", "W", 90, 4, 70, 0, 10, 0.0, 20, 0.0, 10, 30.0, 20, 0.0, 10, 30.0, 20, 20.0, 10, 0.0, 20, 20.0))), 80, "open");
            // a half circle from (0, 0) to (20, 0) that passes below: the turn is to the left
            var below = Read(new Dxf().Put("LWPOLYLINE", "W", 90, 2, 70, 0, 10, 0.0, 20, 0.0, 42, 1.0, 10, 20.0, 20, 0.0));
            Near(Length(below), Math.PI * 10, "half a circle", 0.01);
            Box(below, 0, -10, 20, 0, "below", 1e-3);
            Box(Read(new Dxf().Put("LWPOLYLINE", "W", 90, 2, 70, 0, 10, 0.0, 20, 0.0, 42, -1.0, 10, 20.0, 20, 0.0)), 0, 0, 20, 10, "above", 1e-3);
            // a quarter of a circle of radius 10 with its centre at the origin
            double quarter = Math.Tan(Math.PI / 8);
            var q = Read(new Dxf().Put("LWPOLYLINE", "W", 90, 2, 70, 0, 10, 10.0, 20, 0.0, 42, quarter, 10, 0.0, 20, 10.0));
            Near(Length(q), Math.PI * 5, "a quarter", 0.005);
            bool on = true;
            Of(q, "W").Segments((ax, ay, bx, by) => on &= Math.Abs(Math.Sqrt(ax * ax + ay * ay) - 10) < 1e-9);
            Check(on, "its points are on the circle");
            // three quarters: the large arc
            Near(Length(Read(new Dxf().Put("LWPOLYLINE", "W", 90, 2, 70, 0, 10, 10.0, 20, 0.0, 42, Math.Tan(3 * Math.PI / 8), 10, 0.0, 20, -10.0))), Math.PI * 15, "three quarters", 0.02);
            // the closing side has the bulge of the last corner: two halves make the whole
            Near(Length(Read(new Dxf().Put("LWPOLYLINE", "W", 90, 2, 70, 1, 10, 0.0, 20, 0.0, 42, 1.0, 10, 20.0, 20, 0.0, 42, 1.0))), Math.PI * 20, "a circle of two corners", 0.02);
        });
        Run("the polyline of the older files", () =>
        {
            Dxf Old(int flags) => new Dxf().Put("POLYLINE", "W", 66, 1, 10, 0.0, 20, 0.0, 30, 0.0, 70, flags).Put("VERTEX", "W", 10, 0.0, 20, 0.0, 30, 0.0).Put("VERTEX", "W", 10, 3.0, 20, 0.0, 30, 0.0)
                .Put("VERTEX", "W", 10, 100.0, 20, 100.0, 30, 0.0, 70, 16).Put("VERTEX", "W", 10, 3.0, 20, 4.0, 30, 0.0).Put("SEQEND", "W").Line("X", 0, 0, 1, 0);
            Near(Length(Of(Read(Old(0)), "W")), 7, "open, without the frame of the smoothed one");
            Near(Length(Of(Read(Old(1)), "W")), 12, "closed");
            Near(Length(Of(Read(Old(9)), "W")), 12, "in space, closed");
            Same(Of(Read(Old(0)), "X").Lines, 1, "what comes after it");
            Near(Length(Read(new Dxf().Put("POLYLINE", "W", 66, 1, 70, 0).Put("VERTEX", "W", 10, 0.0, 20, 0.0, 42, 1.0).Put("VERTEX", "W", 10, 2.0, 20, 0.0).Put("SEQEND", "W"))), Math.PI, "with a bulge", 0.01);
            var mesh = Read(Old(16));
            Same(mesh.LeftOut["POLYLINE (mesh)"], 1, "a mesh is left out");
            Same(mesh.Layers.Count, 1, "only the line");
        });
        Run("circles, arcs and ellipses", () =>
        {
            Near(Length(Read(new Dxf().Says("$INSUNITS", 70, 6).Put("CIRCLE", "C", 10, 5.0, 20, 5.0, 40, 2.0))), 4 * Math.PI, "circle", 0.02);
            var arc = Read(new Dxf().Says("$INSUNITS", 70, 6).Put("ARC", "C", 10, 0.0, 20, 0.0, 40, 10.0, 50, 350.0, 51, 80.0));
            Near(Length(arc), 10 * Math.PI / 2, "an arc that goes through zero", 0.005);
            Box(arc, 10 * Math.Cos(80 * Math.PI / 180), -10 * Math.Sin(10 * Math.PI / 180), 10, 10 * Math.Sin(80 * Math.PI / 180), "where", 0.01);
            var ellipse = Read(new Dxf().Says("$INSUNITS", 70, 6).Put("ELLIPSE", "C", 10, 1.0, 20, 1.0, 30, 0.0, 11, 0.0, 21, 4.0, 31, 0.0, 40, 0.5, 41, 0.0, 42, 2 * Math.PI));
            Box(ellipse, -1, -3, 3, 5, "an ellipse standing", 0.01);
            Near(Length(ellipse), 19.3769, "its length (Ramanujan)", 0.03);
            Near(Length(Read(new Dxf().Says("$INSUNITS", 70, 6).Put("ELLIPSE", "C", 10, 0.0, 20, 0.0, 11, 3.0, 21, 0.0, 40, 1.0, 41, Math.PI, 42, 2 * Math.PI))), 3 * Math.PI, "half of one", 0.01);
        });
        Run("a curve is followed the same whatever unit the drawing says", () =>
        {
            // how far a curve, given by its formula, is from what is drawn of it
            double Worst(PlanDrawing d, Func<double, (double x, double y)> curve)
            {
                double worst = 0;
                for (int i = 0; i <= 1000; i++)
                {
                    var (px, py) = curve(i / 1000.0);
                    double best = double.MaxValue;
                    foreach (var l in d.Layers) l.Segments((ax, ay, bx, by) =>
                    {
                        double dx = bx - ax, dy = by - ay, t = Math.Max(0, Math.Min(1, ((px - ax) * dx + (py - ay) * dy) / (dx * dx + dy * dy)));
                        best = Math.Min(best, Math.Sqrt((px - ax - t * dx) * (px - ax - t * dx) + (py - ay - t * dy) * (py - ay - t * dy)));
                    });
                    worst = Math.Max(worst, best);
                }
                return worst;
            }
            string Bent(int unit, double k, double top)
            {
                var d = new Dxf().Says("$INSUNITS", 70, unit).Put("SPLINE", "S", 71, 3, 40, 0.0, 40, 0.0, 40, 0.0, 40, 0.0, 40, 1.0, 40, 1.0, 40, 1.0, 40, 1.0, 10, 0.0, 20, 0.0, 10, 10 * k, 20, top * k, 10, 20 * k, 20, -top * k, 10, 30 * k, 20, 0.0);
                return d.Text();
            }
            foreach (int unit in new[] { 0, 4, 6 })
            {
                foreach (double r in new[] { 0.05, 5, 100, 20000 })
                    Check(Worst(Read(new Dxf().Says("$INSUNITS", 70, unit).Put("CIRCLE", "C", 10, 0.0, 20, 0.0, 40, r)), t => (r * Math.Cos(2 * Math.PI * t), r * Math.Sin(2 * Math.PI * t))) < r / 2500, $"a circle of {r}, unit {unit}");
                // an S that is the same on both sides crosses its straight line half way
                foreach (double k in new[] { 1.0, 1000.0 })
                    foreach (double top in new[] { 20.0, 3.0 })
                    {
                        double off = Worst(DxfReader.Read(Encoding.ASCII.GetBytes(Bent(unit, k, top))), t => (30 * t * k, 3 * t * (1 - t) * (1 - t) * top * k - 3 * t * t * (1 - t) * top * k));
                        Check(off < 0.005 * k, $"an S of 30 by {top}, times {k}, unit {unit}: {off / k}");
                    }
            }
            // eight points of a circle, closed by its flag or by its last point, and three quarters of it with its directions at the ends
            object[] Eight(int points) => Enumerable.Range(0, points).SelectMany(i => new object[] { 11, 5 * Math.Cos(i * Math.PI / 4), 21, 5 * Math.Sin(i * Math.PI / 4), 31, 0.0 }).ToArray();
            (double, double) Round(double t) => (5 * Math.Cos(2 * Math.PI * t), 5 * Math.Sin(2 * Math.PI * t));
            double flag = Worst(Read(new Dxf().Put("SPLINE", "S", new object[] { 70, 9, 71, 3, 74, 8 }.Concat(Eight(8)).ToArray())), Round), last = Worst(Read(new Dxf().Put("SPLINE", "S", new object[] { 70, 8, 71, 3, 74, 9 }.Concat(Eight(9)).ToArray())), Round);
            Check(flag < 0.01, $"closed by its flag: {flag}");
            Check(last < 0.01, $"closed by its last point: {last}");
            double part = Worst(Read(new Dxf().Put("SPLINE", "S", new object[] { 70, 8, 71, 3, 74, 7, 12, 0.0, 22, 1.0, 32, 0.0, 13, 1.0, 23, 0.0, 33, 0.0 }.Concat(Eight(7)).ToArray())), t => Round(t * 0.75));
            Check(part < 0.02, $"open, with its directions: {part}");
            part = Worst(Read(new Dxf().Put("SPLINE", "S", new object[] { 70, 8, 71, 3, 74, 7 }.Concat(Eight(7)).ToArray())), t => Round(t * 0.75));
            Check(part < 0.1, $"open, without them: {part}");
            // once many points are used, in fewer pieces
            int most = DxfReader.MaxPoints;
            try
            {
                DxfReader.MaxPoints = 400;
                var many = new Dxf();
                for (int i = 0; i < 4; i++) many.Put("CIRCLE", "C" + i, 10, 0.0, 20, 0.0, 40, 1.0);
                var r = Read(many);
                int Pieces(string layer) { int n = 0; Of(r, layer).Segments((a, b, c, d) => n++); return n; }
                Same(Pieces("C0") + " " + Pieces("C3"), "120 36", "the first and the last of many circles");
            }
            finally { DxfReader.MaxPoints = most; }
        });
        Run("a wide polyline, by its two edges", () =>
        {
            Dxf Wide(double w, int closed, params (double x, double y)[] at) => new Dxf().Put("LWPOLYLINE", "W", new object[] { 90, at.Length, 70, closed, 43, w }.Concat(at.SelectMany(a => new object[] { 10, a.x, 20, a.y })).ToArray());
            var wall = Read(Wide(300, 0, (0, 0), (5000, 0)));
            Near(Length(wall), 2 * (5000 + 300), "a straight wall of 300: its outline");
            Box(wall, 0, -150, 5000, 150, "where");
            Near(Length(Read(Wide(0.4, 0, (0, 0), (10, 0), (10, 10)))), 9.8 * 2 + 10.2 * 2 + 0.8, "round a corner, on its mitre", 1e-9);
            var room = Read(Wide(0.5, 1, (0, 0), (10, 0), (10, 6), (0, 6)));
            Near(Length(room), 2 * (9.5 + 5.5) + 2 * (10.5 + 6.5), "closed: inside and outside", 1e-9);
            Same(room.Layers[0].Lines, 2, "two lines");
            Box(room, -0.25, -0.25, 10.25, 6.25, "its outside");
            // half a circle of radius 10 and 2 wide: two halves, of 9 and of 11, and the two ends
            Near(Length(Read(new Dxf().Put("LWPOLYLINE", "W", 90, 2, 70, 0, 43, 2.0, 10, 0.0, 20, 0.0, 42, 1.0, 10, 20.0, 20, 0.0))), Math.PI * 20 + 4, "a round wall", 0.05);
            Near(Length(Read(new Dxf().Put("LWPOLYLINE", "W", 90, 2, 70, 0, 10, 0.0, 20, 0.0, 40, 6.0, 41, 0.0, 10, 4.0, 20, 0.0))), 16, "the head of an arrow");
            var old = new Dxf().Put("POLYLINE", "W", 66, 1, 70, 0, 40, 2.0, 41, 2.0).Put("VERTEX", "W", 10, 0.0, 20, 0.0).Put("VERTEX", "W", 10, 7.0, 20, 0.0).Put("SEQEND", "W");
            Near(Length(Read(old)), 18, "of the older files");
            Box(Read(new Dxf().Put("LWPOLYLINE", "W", 90, 2, 70, 0, 43, 2.0, 10, 1.0, 20, 0.0, 10, 5.0, 20, 0.0, 210, 0.0, 220, 0.0, 230, -1.0)), -5, -1, -1, 1, "seen from behind");
            Near(Length(Read(Wide(0, 0, (0, 0), (5000, 0)))), 5000, "without width, one line");
            Same(Read(Wide(2, 0, (3, 3), (3, 3))).Layers.Count, 0, "one that goes nowhere");
        });
        Run("free curves", () =>
        {
            Near(Length(Read(new Dxf().Put("SPLINE", "S", 70, 8, 71, 1, 72, 5, 73, 3, 40, 0.0, 40, 0.0, 40, 1.0, 40, 2.0, 40, 2.0, 10, 0.0, 20, 0.0, 30, 0.0, 10, 3.0, 20, 4.0, 30, 0.0, 10, 3.0, 20, 10.0, 30, 0.0))), 11, "of degree 1: its corners");
            // a quarter of a circle of radius 10, exact with weights
            double w = Math.Sqrt(0.5);
            var quarter = Read(new Dxf().Says("$INSUNITS", 70, 6).Put("SPLINE", "S", 70, 4, 71, 2, 40, 0.0, 40, 0.0, 40, 0.0, 40, 1.0, 40, 1.0, 40, 1.0, 41, 1.0, 41, w, 41, 1.0, 10, 10.0, 20, 0.0, 30, 0.0, 10, 10.0, 20, 10.0, 30, 0.0, 10, 0.0, 20, 10.0, 30, 0.0));
            Near(Length(quarter), 5 * Math.PI, "with weights", 0.02);
            bool on = true;
            quarter.Layers[0].Segments((ax, ay, bx, by) => on &= Math.Abs(Math.Sqrt(bx * bx + by * by) - 10) < 1e-9);
            Check(on, "its points are on the circle");
            // a parabola: y = x (10 - x) / 5, whose top is 5
            Box(Read(new Dxf().Says("$INSUNITS", 70, 6).Put("SPLINE", "S", 71, 2, 40, 0.0, 40, 0.0, 40, 0.0, 40, 1.0, 40, 1.0, 40, 1.0, 10, 0.0, 20, 0.0, 30, 0.0, 10, 5.0, 20, 10.0, 30, 0.0, 10, 10.0, 20, 0.0, 30, 0.0)), 0, 0, 10, 5, "without weights", 0.02);
            Near(Length(Read(new Dxf().Put("SPLINE", "S", 71, 3, 11, 0.0, 21, 0.0, 31, 0.0, 11, 5.0, 21, 0.0, 31, 0.0, 11, 12.0, 21, 0.0, 31, 0.0))), 12, "only the points that it goes through", 1e-6);
            var bad = Read(new Dxf().Put("SPLINE", "S", 71, 3, 40, 0.0, 40, 1.0, 10, 0.0, 20, 0.0, 10, 1.0, 20, 1.0).Line("L", 0, 0, 1, 0));
            Same(bad.LeftOut["SPLINE (damaged)"], 1, "one whose knots do not match is counted");
            Same(bad.Layers.Count, 1, "and the rest is drawn");
        });
        Run("lines drawn together, as the faces of a wall", () =>
        {
            string Points(PlanLayer l) { var s = new StringBuilder(); l.Segments((ax, ay, bx, by) => s.Append(FormattableString.Invariant($"{ax:0.###},{ay:0.###}>{bx:0.###},{by:0.###} "))); return s.ToString().Replace("-0,", "0,").TrimEnd(); }
            var square = new[] { (0.0, 0.0), (10.0, 0.0), (10.0, 10.0) };
            var wall = Read(new Dxf().Wall("W", square, new[] { 0.2, -0.2 }));
            Same(Points(Of(wall, "W")), "0,0.2>9.8,0.2 9.8,0.2>9.8,10 0,-0.2>10.2,-0.2 10.2,-0.2>10.2,10", "a square corner: both faces meet on its mitre");
            Same(Of(wall, "W").Lines, 2, "two lines");
            Same(wall.LeftOut.Count, 0, "nothing left out");

            // a turn of 60 degrees: each side of the inner face is shorter by 0.3 tan 30, and of the outer one longer
            double c = 0.5, s = Math.Sqrt(3) / 2, cut = 0.3 * Math.Tan(Math.PI / 6);
            var slant = new[] { (0.0, 0.0), (10.0, 0.0), (10 + 10 * c, 10 * s) };
            var inner = Read(new Dxf().Wall("W", slant, new[] { 0.3 }));
            Near(Length(inner), 20 - 2 * cut, "inside a corner that is not square", 1e-9);
            Near(Length(Read(new Dxf().Wall("W", slant, new[] { -0.3 }))), 20 + 2 * cut, "outside it", 1e-9);
            Box(inner, 0, 0.3, 10 + 10 * c - 0.3 * s, 10 * s + 0.3 * c, "where", 1e-9);
            Near(Length(Read(new Dxf().Wall("W", slant, new[] { 0.0 }))), 20, "the one in the middle", 1e-9);

            var room = new[] { (0.0, 0.0), (10.0, 0.0), (10.0, 6.0), (0.0, 6.0) };
            var closed = Read(new Dxf().Wall("W", room, new[] { 0.25, -0.25 }, true));
            Near(Length(closed), 2 * (9.5 + 5.5) + 2 * (10.5 + 6.5), "closed", 1e-9);
            Box(closed, -0.25, -0.25, 10.25, 6.25, "its outer face", 1e-9);
            Near(Length(Read(new Dxf().Wall("W", room, new[] { 0.25, -0.25 }))), 9.75 + 5.5 + 9.75 + 10.25 + 6.5 + 10.25, "the same, open", 1e-9);

            // an opening from 3 to 4 of the first side, in both faces; then one that reaches the corner
            Same(Points(Of(Read(new Dxf().Wall("W", square, new[] { 0.2, -0.2 }, false, (i, k, off) => i == 0 ? new[] { off, 0.0, 3.0, 4.0 } : null)), "W")),
                "0,0.2>3,0.2 4,0.2>9.8,0.2 9.8,0.2>9.8,10 0,-0.2>3,-0.2 4,-0.2>10.2,-0.2 10.2,-0.2>10.2,10", "a door");
            Same(Points(Of(Read(new Dxf().Wall("W", square, new[] { 0.0 }, false, (i, k, off) => i == 0 ? new[] { off, 0.0, 7.0 } : null)), "W")), "0,0>7,0 10,0>10,10", "off up to the corner");
            Same(Points(Of(Read(new Dxf().Wall("W", square, new[] { 0.0 }, false, (i, k, off) => i == 1 ? new[] { off, 2.0 } : null)), "W")), "0,0>10,0 10,2>10,10", "off from the corner");
            Same(Points(Of(Read(new Dxf().Wall("W", square, new[] { 0.0 }, false, (i, k, off) => new[] { off })), "W")), "0,0>10,0 10,0>10,10", "one that says only where it passes");

            var d = new Dxf();
            d.Block("ROOM", 0, 0, () => d.Wall("0", square, new[] { 0.2, -0.2 }));
            Box(Read(d.Insert("PLACES", "ROOM", 100, 50, 41, -1.0)), 89.8, 49.8, 100, 60, "mirrored in a block", 1e-9);
            Near(Length(Of(Read(d), "PLACES")), 40, "on the layer of where it is put", 1e-9);
            var twice = new Dxf();
            twice.Block("ROOM", 0, 0, () => twice.Wall("0", square, new[] { 0.2, -0.2 }));
            Near(Length(Read(twice.Insert("PLACES", "ROOM", 0, 0, 41, 2.0, 42, 2.0, 50, 30.0))), 80, "scaled and turned", 1e-9);
            // its points are in the axes of the drawing, and not in those of the way that it faces
            Same(Points(Of(Read(new Dxf().Wall("W", square, new[] { 0.2 }, false, null, 210, 0.0, 220, 0.0, 230, -1.0)), "W")), "0,0.2>9.8,0.2 9.8,0.2>9.8,10", "facing down it is not mirrored");

            var bad = Read(new Dxf().Put("MLINE", "W", 71, 1, 72, 2, 73, 1, 11, 0.0, 21, 0.0, 74, 2, 41, 0.0, 41, 0.0, 11, 5.0, 21, 0.0).Put("MLINE", "W").Wall("W", square, new[] { 1e200 }).Line("L", 0, 0, 1, 0));
            Same(bad.LeftOut["MLINE (damaged)"], 3, "what does not match or cannot be is counted");
            Same(bad.Layers.Count, 1, "and the rest is drawn");
        });
        Run("filled pieces, by their outline", () =>
        {
            // the format gives the last two corners crossed
            Dxf Square(string kind, params object[] pairs) => new Dxf().Put(kind, "S", new object[] { 10, 1.0, 20, 1.0, 11, 4.0, 21, 1.0, 12, 1.0, 22, 5.0, 13, 4.0, 23, 5.0 }.Concat(pairs).ToArray());
            Near(Length(Read(Square("SOLID"))), 14, "four corners: its sides, without diagonals");
            Near(Length(Read(Square("TRACE"))), 14, "the same by its other name");
            Same(Read(Square("SOLID")).Layers[0].Lines, 1, "one line");
            Box(Read(Square("SOLID")), 1, 1, 4, 5, "where");
            Box(Read(Square("SOLID", 210, 0.0, 220, 0.0, 230, -1.0)), -4, 1, -1, 5, "facing down it is mirrored");
            Near(Length(Read(new Dxf().Put("SOLID", "S", 10, 0.0, 20, 0.0, 11, 3.0, 21, 0.0, 12, 3.0, 22, 4.0, 13, 3.0, 23, 4.0))), 12, "three corners, the last one twice");
            Near(Length(Read(new Dxf().Put("SOLID", "S", 10, 0.0, 20, 0.0, 11, 3.0, 21, 0.0, 12, 3.0, 22, 4.0))), 12, "three corners");
            var d = new Dxf();
            Box(Read(d.Block("COLUMN", 0, 0, () => d.Put("SOLID", "0", 10, 0.0, 20, 0.0, 11, 1.0, 21, 0.0, 12, 0.0, 22, 2.0, 13, 1.0, 23, 2.0)).Insert("L", "COLUMN", 10, 0, 41, -1.0)), 9, 0, 10, 2, "mirrored in a block");
        });
        Run("blocks: turned, scaled, mirrored, in rows and columns", () =>
        {
            Dxf With(params object[] pairs) { var d = new Dxf(); return d.Block("MACHINE", 1, 1, () => d.Line("0", 1, 1, 5, 1).Line("BODY", 1, 1, 1, 3)).Insert("PLACES", "machine", 10, 20, pairs); }
            var plain = Read(With());
            Box(plain, 10, 20, 14, 22, "its base point goes where it is put");
            Near(Length(Of(plain, "PLACES")), 4, "what is on layer 0 takes the layer of where it is put");
            Near(Length(Of(plain, "BODY")), 2, "the rest keeps its own");
            Box(Read(With(50, 90.0)), 8, 20, 10, 24, "turned a quarter to the left");
            Box(Read(With(41, 2.0, 42, 3.0)), 10, 20, 18, 26, "scaled");
            Box(Read(With(41, -1.0)), 6, 20, 10, 22, "mirrored");
            Box(Read(With(41, 2.0, 42, 1.0, 50, 90.0)), 8, 20, 10, 28, "scaled and then turned");
            var many = Read(With(70, 3, 71, 2, 44, 10.0, 45, 5.0, 41, 0.5, 42, 0.5));
            Same(many.Layers.Sum(l => l.Lines), 12, "three columns of two rows");
            Box(many, 10, 20, 32, 26, "the distances are not scaled");
            Box(Read(With(70, 2, 44, 10.0, 50, 90.0)), 8, 20, 10, 34, "and turn with it");
            // drawn from behind: the format mirrors its x
            Box(Read(With(210, 0.0, 220, 0.0, 230, -1.0)), -14, 20, -10, 22, "seen from behind");
            Box(Read(new Dxf().Put("ARC", "A", 10, 5.0, 20, 0.0, 40, 1.0, 50, 0.0, 51, 90.0, 210, 0.0, 220, 0.0, 230, -1.0)), -6, 0, -5, 1, "an arc seen from behind", 1e-3);
        });
        Run("blocks inside blocks", () =>
        {
            var d = new Dxf();
            d.Block("INNER", 0, 0, () => d.Line("0", 0, 0, 1, 0)).Block("MIDDLE", 0, 0, () => d.Insert("0", "INNER", 2, 0, 41, -1.0).Insert("STEEL", "INNER", 0, 3, 50, 90.0)).Insert("CELL", "MIDDLE", 100, 0, 41, 2.0, 42, 2.0).Insert("OTHER", "MIDDLE", 0, 0);
            var r = Read(d);
            Near(Length(Of(r, "CELL")), 2, "layer 0 through two blocks");
            Near(Length(Of(r, "OTHER")), 1, "and by the other way");
            Near(Length(Of(r, "STEEL")), 3, "a layer named half way");
            var cell = PlanDrawing.Extent(new[] { Of(r, "CELL") }).Value;
            Check(Math.Abs(cell.X0 - 102) < 1e-9 && Math.Abs(cell.X1 - 104) < 1e-9, $"the mirror is inside the scale: {cell.X0} to {cell.X1}");
        });
        Run("blocks that contain themselves, are missing or are another drawing", () =>
        {
            var d = new Dxf();
            d.Block("A", 0, 0, () => d.Line("0", 0, 0, 1, 0).Insert("0", "B", 1, 0)).Block("B", 0, 0, () => d.Insert("0", "a", 1, 0)).Insert("L", "A", 0, 0).Insert("L", "NOWHERE", 0, 0);
            d.Block("SITE", 0, 0, () => { }, 4).Insert("L", "SITE", 0, 0);
            var r = Read(d);
            Near(Length(r), 1, "drawn once");
            Same(r.Notes.Count, 3, "three things to know");
            Check(r.Notes.Any(n => n.Contains("contain themselves") && n.Contains("A")), "which one");
            Check(r.Notes.Any(n => n.Contains("other drawings") && n.Contains("SITE")), "the other drawing");
            Check(r.Notes.Any(n => n.Contains("NOWHERE")), "the missing one");

            var deep = new Dxf();
            deep.Block("B0", 0, 0, () => deep.Line("0", 0, 0, 1, 0));
            for (int i = 1; i <= 2000; i++) { int inner = i - 1; deep.Block("B" + i, 0, 0, () => deep.Line("0", 0, 0, 1, 0).Insert("0", "B" + inner, 0, 0)); }
            var made = Read(deep.Insert("L", "B2000", 0, 0));
            Same(made.Layers[0].Lines, DxfReader.MaxDepth, "as deep as is followed");
            Check(made.Notes.Any(n => n.Contains("deep")), "and it is said");
        });
        Run("a file that asks for too much is refused, soon", () =>
        {
            var clock = Stopwatch.StartNew();
            var d = new Dxf();
            d.Block("B0", 0, 0, () => d.Put("TEXT", "0", 1, "x"));
            for (int i = 1; i <= 40; i++) { int inner = i - 1; d.Block("B" + i, 0, 0, () => d.Insert("0", "B" + inner, 0, 0).Insert("0", "B" + inner, 1, 0)); }
            Refused(d.Insert("L", "B40", 0, 0).Text(), "too many times");
            var grid = new Dxf();
            Refused(grid.Block("B", 0, 0, () => grid.Line("0", 0, 0, 1, 0)).Insert("L", "B", 0, 0, 70, 2000000000, 71, 2000000000, 44, 1.0, 45, 1.0).Text(), "million points");
            var idle = new Dxf();
            idle.Block("B", 0, 0, () => idle.Put("LWPOLYLINE", "0", Enumerable.Range(0, 20000).SelectMany(i => new object[] { 10, 0.0, 20, 0.0 }).ToArray()));
            Refused(idle.Insert("L", "B", 0, 0, 70, 2000000, 44, 1.0).Text(), "too many times");
            Console.WriteLine($"       {clock.Elapsed.TotalSeconds:0.0} s");
            long most = DxfReader.MaxBytes;
            string path = Path.GetTempFileName();
            try { DxfReader.MaxBytes = 100; File.WriteAllText(path, new Dxf().Line("L", 0, 0, 1, 0).Text()); DxfReader.Read(path); Check(false, "a large file"); }
            catch (FormatException e) { Check(e.Message.Contains("too large"), e.Message); }
            finally { DxfReader.MaxBytes = most; File.Delete(path); }
        });
        Run("damaged files say what to do", () =>
        {
            string good = new Dxf().Layer("L").Line("L", 0, 0, 1000, 0).Text();
            Refused("", "empty");
            Refused("hello, this is a letter\nof two lines", "not a DXF drawing");
            Refused("0\nLINE\n8\nL\n", "not a DXF drawing");
            Refused(new byte[5000], "not a DXF drawing");
            Refused("AC1032\0\0\0\0", "This is a DWG drawing");
            Refused(Encoding.ASCII.GetBytes("Some CAD Binary DXF\r\n\u001a\0"), "binary form");
            Refused(good.Replace("1000\r\n", "1,000\r\n"), "'1,000' is not a number");
            Refused(good.Replace(" 11\r\n", "eleven\r\n"), "'eleven' is not a code");
            Refused(new Dxf().Text().Replace("ENTITIES", "NOTHING"), "not complete");
            // cut at any place, it is refused or what it has is whole
            int lines = 0;
            for (int cut = 0; cut < good.Length; cut++)
                try { lines = DxfReader.Read(Encoding.ASCII.GetBytes(good.Substring(0, cut))).Layers.Count; Check(lines == 1, $"cut at {cut}, it was read without its line"); }
                catch (FormatException) { }
            Same(lines, 1, "what comes after the lines may be missing");
            // a value that is not a number takes away its piece and not the rest
            foreach (string value in new[] { "-nan(ind)", "1.#QNAN", "1.#INF", "", "abc", "1e400" })
            {
                var rest = DxfReader.Read(Encoding.ASCII.GetBytes(new Dxf().Line("L", 0, 0, 777, 0).Line("M", 0, 0, 1, 0).Text().Replace("777\r\n", value + "\r\n")));
                Same(rest.Layers.Count + " " + rest.LeftOutInWords(), "1 1 LINE (damaged)", $"'{value}' for a number");
            }
            var odder = new Dxf();
            odder.Block("B", 777, 0, () => odder.Line("0", 0, 0, 1, 0)).Insert("L", "B", 0, 0).Put("POLYLINE", "L", 70, 0).Put("VERTEX", "L", 10, 0.0).Put("VERTEX", "L", 10, 777).Put("SEQEND", "L").Line("M", 0, 0, 1, 0);
            Same(DxfReader.Read(Encoding.ASCII.GetBytes(odder.Text().Replace("777\r\n", "x\r\n"))).LeftOutInWords(), "1 INSERT (damaged), 1 POLYLINE (damaged)", "in a block and in a corner");
            // what comes after the lines does not matter
            foreach (string after in new[] { "  0\r\nSECTION\r\n  2\r\nOBJECTS\r\n  0\r\nXRECORD\r\n  1\r\na\r\nb\r\nc\r\n  0\r\nENDSEC\r\n", "rubbish\r\n", "  0\r\nSECTION\r\n  2\r\n" })
                Same(DxfReader.Read(Encoding.ASCII.GetBytes(new Dxf().Line("L", 0, 0, 5, 0).Text().Replace("  0\r\nSECTION\r\n  2\r\nOBJECTS\r\n", after))).Layers.Count, 1, "a broken part after the lines");
            foreach (string changed in new[] { "\r\n" + good, "\n\n  \r\n" + good, good.Replace("\r\n", "\r\r\n"), good.Replace("\r\n", "\n"), good.Replace("\r\n", "\r") })
                Near(Length(DxfReader.Read(Encoding.ASCII.GetBytes(changed))), 1000, "blank lines before it, and other ends of line");
            Refused("\n\nhello\nthere\n", "not a DXF drawing");
            var odd = Read(new Dxf().Line("L", 0, 0, 1e300, 0).Line("L", 0, 0, double.NaN, 1).Line("M", 0, 0, 1, 0).Put("CIRCLE", "M", 10, 0.0, 20, 0.0, 40, 1e200).Line("L", 3, 3, 3, 3));
            Same(odd.Layers.Count, 1, "impossible places are not drawn");
            Same(odd.LeftOut["LINE (damaged)"] + odd.LeftOut["CIRCLE (damaged)"], 3, "and are counted");
        });
        Run("any bytes end in a message", () =>
        {
            var d = new Dxf();
            byte[] good = Encoding.ASCII.GetBytes(d.Says("$INSUNITS", 70, 4).Layer("L", 1).Block("B", 0, 0, () => d.Put("LWPOLYLINE", "0", 90, 2, 70, 1, 10, 0.0, 20, 0.0, 42, 1.0, 10, 2.0, 20, 0.0))
                .Wall("W", new[] { (0.0, 0.0), (3.0, 0.0), (3.0, 3.0) }, new[] { 0.1, -0.1 }, true, (i, k, off) => i == 1 ? new[] { off, 0.0, 1.0, 2.0 } : null).Put("SOLID", "W", 10, 0.0, 20, 0.0, 11, 1.0, 21, 0.0, 12, 0.0, 22, 1.0, 13, 1.0, 23, 1.0)
                .Insert("L", "B", 0, 0, 70, 2, 71, 2, 44, 3.0, 45, 3.0).Put("SPLINE", "S", 71, 1, 40, 0.0, 40, 0.0, 40, 1.0, 40, 1.0, 10, 0.0, 20, 0.0, 10, 1.0, 20, 1.0).Put("ELLIPSE", "S", 10, 0.0, 20, 0.0, 11, 1.0, 21, 0.0, 40, 0.5).Text());
            var random = new System.Random(7);
            int read = 0, refused = 0;
            for (int i = 0; i < 4000; i++)
            {
                var bytes = (byte[])good.Clone();
                for (int k = random.Next(1, 6); k > 0; k--) bytes[random.Next(bytes.Length)] = (byte)(random.Next(3) == 0 ? random.Next(256) : "0123456789-.eE\r\n "[random.Next(17)]);
                try { var r = DxfReader.Read(bytes); if (PlanDrawing.Extent(r.Layers) is PlanBox b) PlanPicture.Of(r.Layers, b, 64, 1000, 0.01); read++; }
                catch (FormatException) { refused++; }
            }
            Check(read > 0 && refused > 0, $"{read} read, {refused} refused");
        });
        Run("layers off or frozen, and their names in any letters", () =>
        {
            var d = Read(new Dxf().Layer("Walls").Layer("OFF", 0, -3).Layer("FROZEN", 1).Layer("LOCKED", 4).Layer("EMPTY").Line("WALLS", 0, 0, 1, 0).Line("off", 0, 0, 1, 0).Line("FROZEN", 0, 0, 1, 0).Line("LOCKED", 0, 0, 1, 0).Line("UNSAID", 0, 0, 1, 0));
            Same(string.Join(" ", d.Layers.Select(l => l.Name + (l.Hidden ? "-" : ""))), "FROZEN- LOCKED OFF- UNSAID Walls", "those with lines, once each");
            string name = "Tuber\u00EDa \u00D1", cyrillic = "\u0421\u0442\u0435\u043D\u044B";
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            string Of(Dxf f, Encoding e) => Read(f, e).Layers[0].Name;
            Same(Of(new Dxf().Says("$ACADVER", 1, "AC1015").Says("$DWGCODEPAGE", 3, "ANSI_1252").Line(name, 0, 0, 1, 0), Encoding.GetEncoding(1252)), name, "an older file of the west");
            Same(Of(new Dxf().Says("$ACADVER", 1, "AC1015").Says("$DWGCODEPAGE", 3, "ANSI_1251").Line(cyrillic, 0, 0, 1, 0), Encoding.GetEncoding(1251)), cyrillic, "in the letters of its code page");
            Same(Of(new Dxf().Says("$ACADVER", 1, "AC1032").Says("$DWGCODEPAGE", 3, "ANSI_1252").Line(name, 0, 0, 1, 0), new UTF8Encoding(false)), name, "a later one, in UTF-8");
            Same(Of(new Dxf().Says("$ACADVER", 1, "AC1032").Line(name, 0, 0, 1, 0), new UTF8Encoding(true)), name, "with its mark");
            Same(Of(new Dxf().Says("$ACADVER", 1, "AC1009").Line(name, 0, 0, 1, 0), Encoding.GetEncoding(1252)), name, "one that says no code page");
            Same(Of(new Dxf().Says("$ACADVER", 1, "AC1032").Line(name, 0, 0, 1, 0), Encoding.GetEncoding(1252)), name, "one that says UTF-8 and is not");
            Same(Of(new Dxf().Says("$ACADVER", 1, "AC1015").Says("$DWGCODEPAGE", 3, "ANSI_1252").Line("A\\U+0421B", 0, 0, 1, 0), Encoding.ASCII), "A\u0421B", "a letter written by its number");
            Same(Of(new Dxf().Says("$ACADVER", 1, "AC1015").Says("$DWGCODEPAGE", 3, "martian_99999").Line("A", 0, 0, 1, 0), Encoding.ASCII), "A", "a code page that there is not");
        });
        Run("what is left out is counted, and the sheets to print are not read", () =>
        {
            var d = new Dxf();
            d.Block("TAG", 0, 0, () => d.Put("ATTDEF", "0", 1, "x").Line("0", 0, 0, 1, 0).Put("TEXT", "0", 1, "x"));
            d.Put("TEXT", "T", 10, 0.0, 1, "one").Put("MTEXT", "T", 1, "two").Put("HATCH", "H", 10, 0.0, 91, 1, 10, 5.0).Put("DIMENSION", "D", 10, 9999.0).Put("WIPEOUT", "W").Insert("L", "TAG", 0, 0, 66, 1).Put("ATTRIB", "L", 1, "value").Put("SEQEND", "L");
            d.Put("LINE", "SHEET", 67, 1, 10, 0.0, 20, 0.0, 11, 420.0, 21, 0.0).Put("LINE", "GHOST", 60, 1, 10, 0.0, 20, 0.0, 11, 420.0, 21, 0.0).Put("VIEWPORT", "SHEET", 67, 1);
            var r = Read(d);
            Same(r.LeftOutInWords(), "4 texts, 1 WIPEOUT, 1 dimension, 1 hatch", "in words");
            Same(string.Join(" ", r.Layers.Select(l => l.Name)), "L", "only what the model has");
            Same(r.Notes.Count, 0, "nothing to say of it");
            var on = Read(new Dxf().Layer("NOTES", 0, -7).Layer("OFF", 1).Put("TEXT", "NOTES", 1, "a").Put("TEXT", "NOTES", 1, "b").Put("TEXT", "OFF", 1, "c").Line("OFF", 0, 0, 1, 0).Put("TEXT", "WALLS", 1, "d").Put("HATCH", "WALLS").Line("WALLS", 0, 0, 1, 0).Put("TEXT", "ONLY", 1, "e"));
            Same(on.LeftOutInWords(), "5 texts, 1 hatch", "all of it");
            Same(on.LeftOutInWords(new[] { "OFF" }), "2 texts, 1 hatch", "on the layers that are taken");
            Same(on.LeftOutInWords(new[] { "OFF", "WALLS" }), "1 text", "without the walls");
            Same(Read(new Dxf().Layer("W", 1).Put("AEC_WALL", "W").Line("L", 0, 0, 1, 0)).Notes.Count, 0, "objects of a hidden layer are not told");
            var walls = Read(new Dxf().Put("AEC_WALL", "W").Put("AEC_DOOR", "W").Put("ACAD_PROXY_ENTITY", "W", 90, 498).Line("L", 0, 0, 1, 0));
            Check(walls.Notes.Count == 1 && walls.Notes[0].Contains("3 objects") && walls.Notes[0].Contains("walls") && walls.Notes[0].Contains("explode"), "objects of an architecture program are told in plain words");
        });
        Run("a line of almost no length leaves no dot", () =>
        {
            var d = Read(new Dxf().Line("L", 0, 0, 50, 0).Line("L", 3, 3, 3 + 1e-13, 3).Line("L", 0, 5, 0, 5.01).Line("DOTS", 7, 7, 7, 7 + 1e-12).Line("L", 1, 1, 2, 1));
            Same(d.Layers.Count + " " + Of(d, "L").Lines, "1 3", "the short one that can be seen stays");
            Near(Length(d), 51.01, "and the rest is as it was", 1e-9);
            Same(Of(Read(new Dxf().Line("L", 548000, 4815000, 548000.02, 4815000).Line("L", 548000, 4815000, 548040, 4815000)), "L").Lines, 2, "two centimetres in the coordinates of a country");
            var stray = Read(new Dxf().Line("COLUMNS", 0, 0, 0.3, 0).Line("COLUMNS", 8, 0, 8.3, 0).Line("FAR", 1e9, 0, 1e9 + 50, 0).Line("FAR", 1e9, 5, 1e9 + 0.1, 5));
            Same(Of(stray, "COLUMNS").Lines + " " + Of(stray, "FAR").Lines, "2 1", "a stray line very far away takes nothing from the others");
        });
        Run("the damaged pieces are told apart from what is not drawn", () =>
        {
            var d = Read(new Dxf().Line("L", 0, 0, 1, 0).Put("TEXT", "L", 1, "x").Put("SPLINE", "L", 71, 3, 40, 0.0, 10, 0.0, 20, 0.0).Put("SPLINE", "M", 71, 3, 40, 0.0, 10, 0.0, 20, 0.0));
            Same(d.LeftOutInWords(new string[0]) + "; " + d.DamagedInWords(new string[0]) + "; " + d.DamagedInWords(new[] { "M" }), "1 text; 2 SPLINE; 1 SPLINE", "each in its words, on the layers that are taken");
        });
        Run("the end of a line that is nearest to a place", () =>
        {
            var d = Read(new Dxf().Line("A", 0, 0, 10, 0).Line("B", 10.3, 0, 20, 0));
            Same(PlanDrawing.Nearest(d.Layers, 10.1, 0.1, 1), (10.0, 0.0), "the nearest");
            Same(PlanDrawing.Nearest(d.Layers.Where(l => l.Name == "B"), 10.1, 0.1, 1), (10.3, 0.0), "of the layers that are taken");
            Same(PlanDrawing.Nearest(d.Layers, 5, 0, 1), null, "none near enough");
        });
        Run("units", () =>
        {
            Same(string.Join(" ", PlanUnit.BelievableFor(48.1).Select(u => u.Name)), "Metres Feet Yards", "in what 48.1 is a plant");
            Check(!PlanUnit.Believable(48.1 * 0.001) && PlanUnit.Believable(75.8) && !PlanUnit.Believable(481000), "what a plant measures");
            Same(PlanUnit.Near(0.9926)?.Name + " " + PlanUnit.Near(0.95 / 0.9)?.Name + " " + PlanUnit.Near(0.90 / 0.95)?.Name + " " + PlanUnit.Near(0.9144)?.Name + " " + PlanUnit.Near(0.3)?.Name + " " + PlanUnit.Near(0.05)?.Name, "Metres Metres Metres  Feet ", "a measured scale that is nearly a unit, and one of a sheet at 1:50");
            Check(PlanUnit.Measured(0.05).IsMeasured && !PlanUnit.Named("Metres").IsMeasured, "a measured scale is no unit of the list");
            foreach (var (code, name, metres) in new[] { (4, "Millimetres", 0.001), (6, "Metres", 1), (1, "Inches", 0.0254), (5, "Centimetres", 0.01), (2, "Feet", 0.3048) })
            {
                var u = Read(new Dxf().Says("$INSUNITS", 70, code).Line("L", 0, 0, 1, 0)).Unit;
                Same(u?.Name, name, "code " + code);
                Near(u.Metres, metres, name);
            }
            Same(Read(new Dxf().Says("$INSUNITS", 70, 0).Line("L", 0, 0, 1, 0)).Unit, null, "none said");
            Same(Read(new Dxf().Line("L", 0, 0, 1, 0)).Unit, null, "nothing said");
            Same(Read(new Dxf().Says("$INSUNITS", 70, 11).Line("L", 0, 0, 1, 0)).Unit, null, "one that no plant is drawn in");
            Same(PlanUnit.Likely(24000).Name + PlanUnit.Likely(24).Name, "MillimetresMetres", "the likely one");
        });
        Run("a computer that writes decimals with a comma", () =>
        {
            var before = CultureInfo.CurrentCulture;
            try { CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("es-ES"); Near(Length(Read(new Dxf().Line("L", 0.25, 0, 1.75, 0))), 1.5, "length"); }
            finally { CultureInfo.CurrentCulture = before; }
        });
        Run("what lies far is left out by a rectangle", () =>
        {
            // a plant of 24 x 14 m in the coordinates of a country, and a title block 5 km away
            double x = 548000000, y = 4815000000;
            var d = Read(new Dxf().Says("$INSUNITS", 70, 4).Put("LWPOLYLINE", "WALLS", 90, 4, 70, 1, 10, x, 20, y, 10, x + 24000, 20, y, 10, x + 24000, 20, y + 14000, 10, x, 20, y + 14000)
                .Line("WALLS", x + 12000, y - 40000, x + 12000, y + 5000).Line("TITLE", x + 5000000, y, x + 5000100, y));
            Near(PlanDrawing.Extent(d.Layers).Value.Width, 5000100, "whole");
            var near = PlanDrawing.Extent(d.Layers, new PlanBox(x - 3000, y - 2000, x + 30000, y + 20000)).Value;
            Near(near.Width, 24000, "the rectangle closes on what it holds");
            Near(near.Height, 16000, "and a line that leaves it is cut");
            Same(PlanDrawing.Extent(d.Layers, new PlanBox(0, 0, 10, 10)), null, "where there is nothing");
            var picture = PlanPicture.Of(d.Layers, near, 8192, 0.1, 35);
            Near(picture.Scale, 0.1, "no finer than is asked");
            Check(picture.Width % 4 == 0 && picture.Height % 4 == 0 && Math.Abs(picture.Width - 2404) <= 4, $"{picture.Width} x {picture.Height}");
            byte At(double px, double py) => picture.Grey[(int)((py - picture.Covers.Y0) * picture.Scale) * picture.Width + (int)((px - picture.Covers.X0) * picture.Scale)];
            Same(At(x + 24000, y + 7000), PlanPicture.Line, "a wall where it is, at the edge of the picture");
            Same(At(x + 12000, y + 2000), PlanPicture.Line, "the line that was cut");
            Same(At(x + 12000, y + 9000), (byte)0, "nothing where there is nothing");
        });
        Run("the picture", () =>
        {
            var d = Read(new Dxf().Line("L", 0, 0, 100, 0).Line("L", 0, 0, 0, 50).Line("SLOPE", 0, 0, 100, 50));
            var box = PlanDrawing.Extent(d.Layers).Value;
            var p = PlanPicture.Of(d.Layers, box, 1000, 1000, 0.5);
            Same(p.Width, 1000, "the longest side");
            Near(p.Covers.Width / p.Width, p.Covers.Height / p.Height, "square points", 1e-12);
            // across a slanted line, far from the others
            int column = (int)((60 - p.Covers.X0) * p.Scale);
            double across = Enumerable.Range(0, p.Height).Skip((int)(10 * p.Scale)).Sum(row => (double)p.Grey[row * p.Width + column]) / PlanPicture.Line;
            Near(across / p.Scale, 0.5 * Math.Sqrt(1.25), "its thickness", 0.02);
            var tiny = PlanPicture.Of(d.Layers, box, 64, 1000, 0.001);
            Check(tiny.Grey.Any(g => g > 150), "a thin line is still seen in a small picture");
            var upright = PlanPicture.Of(Read(new Dxf().Line("L", 5, 0, 5, 9)).Layers, new PlanBox(5, 0, 5, 9), 256, 1000, 0.1);
            Check(upright.Width >= 4 && upright.Grey.Any(g => g == PlanPicture.Line), "a single upright line");
            var thin = PlanPicture.Of(Read(new Dxf().Line("L", 0, 0, 1e6, 0)).Layers, new PlanBox(0, 0, 1e6, 0), 8192, 1000, 0.035);
            Check(thin.Width == 8192 && thin.Height <= 8, $"a very long one: {thin.Width} x {thin.Height}");
        });
        if (args.Contains("--large")) Large(args.FirstOrDefault(a => a.EndsWith(".dxf")));
        Console.WriteLine($"\n{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    // a plant of 200 x 120 m in millimetres: 200,000 pieces, a fifth of them arcs, and blocks
    static void Large(string save)
    {
        var d = new Dxf().Says("$INSUNITS", 70, 4).Layer("WALLS").Layer("MACHINES").Layer("PIPES");
        d.Block("PUMP", 0, 0, () => d.Put("CIRCLE", "0", 10, 0.0, 20, 0.0, 40, 300.0).Line("0", -400, 0, 400, 0));
        var random = new System.Random(1);
        for (int i = 0; i < 150000; i++) { double x = random.Next(200000), y = random.Next(120000); if (i % 2 == 0) d.Line("WALLS", x, y, Math.Min(200000, x + random.Next(3000)), y); else d.Line("PIPES", x, y, x, Math.Min(120000, y + random.Next(3000))); }
        for (int i = 0; i < 40000; i++) d.Put("ARC", "MACHINES", 10, 1000.0 + random.Next(198000), 20, 1000.0 + random.Next(118000), 40, 100.0 + random.Next(700), 50, 0.0, 51, 90.0 + random.Next(200));
        for (int i = 0; i < 5000; i++) d.Insert("MACHINES", "PUMP", 1000 + random.Next(198000), 1000 + random.Next(118000));
        byte[] bytes = Encoding.ASCII.GetBytes(d.Text());
        if (save != null) File.WriteAllBytes(save, bytes);
        var clock = Stopwatch.StartNew();
        var r = DxfReader.Read(bytes);
        double read = clock.Elapsed.TotalSeconds;
        clock.Restart();
        var box = PlanDrawing.Extent(r.Layers).Value;
        PlanPicture.Of(r.Layers, box, 900, 1, 35);
        double preview = clock.Elapsed.TotalSeconds;
        clock.Restart();
        var p = PlanPicture.Of(r.Layers, box, 8192, 0.1, 67);
        Console.WriteLine($"large: {r.Layers.Sum(l => l.Lines)} lines, {bytes.Length / 1e6:0} MB: read in {read:0.00} s, preview in {preview:0.00} s, {p.Width} x {p.Height} in {clock.Elapsed.TotalSeconds:0.00} s");
    }
}
