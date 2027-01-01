using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SimuLean.Drawings
{
    /// <summary>
    /// Reads the lines of a drawing in the text form of DXF, as a floor plan needs them: seen from above, each with its layer. Blocks are opened (what is on
    /// layer 0 inside one takes the layer of where it is put), curves become short straight pieces and filled pieces their outline. Texts, hatches, dimensions and any
    /// other kind are counted and left out, and so is what belongs to the sheets to print.
    /// <para>A file comes from anywhere: whatever is wrong in it ends in a <see cref="FormatException"/> that says what to do, and what it
    /// can ask for is limited (<see cref="MaxBytes"/>, <see cref="MaxPoints"/>, <see cref="MaxSteps"/>, <see cref="MaxDepth"/>).</para>
    /// </summary>
    public static class DxfReader
    {
        internal const int MaxDepth = 50;
        internal static long MaxBytes = 600L * 1024 * 1024;
        internal static int MaxPoints = 10_000_000, MaxSteps = 10_000_000;

        // How close a curve is followed depends only on its own shape, because the unit that a drawing says is often not the one that it is drawn in: a turn in steps of
        // so many degrees, and a free curve to a part of its size. Once half of the points allowed are used, in coarser steps.
        private const double FineStep = Math.PI / 60, CoarseStep = Math.PI / 18, FinePart = 1.0 / 10000, CoarsePart = 1.0 / 1000;

        public static PlanDrawing Read(string path)
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))     // (it may be open in the CAD program)
            {
                if (file.Length > MaxBytes) throw new FormatException($"The drawing is too large: {file.Length >> 20} MB, and at most {MaxBytes >> 20} are read. In your CAD program, delete what the plan does not need, purge it and save it again.");
                var bytes = new byte[file.Length];
                for (int at = 0, n; at < bytes.Length; at += n)
                    if ((n = file.Read(bytes, at, bytes.Length - at)) == 0) throw new EndOfStreamException("The file changed while it was read: try again.");
                return Read(bytes);
            }
        }

        public static PlanDrawing Read(byte[] bytes)
        {
            bool Begins(string with, int from) { if (bytes.Length < from + with.Length) return false; for (int i = 0; i < with.Length; i++) if (bytes[from + i] != with[i]) return false; return true; }
            if (Begins("AC10", 0) || Begins("AC1.", 0) || Begins("AC2.", 0)) throw new FormatException("This is a DWG drawing, which SimuLean does not read. Open it in your CAD program, use Save As, choose DXF, and bring that file.");
            for (int i = 0; i < 16; i++)
                if (Begins(" Binary DXF", i)) throw new FormatException("This DXF is in binary form, which SimuLean does not read. In your CAD program, use Save As, choose DXF, and in its options the text form (ASCII).");
            if (bytes.Length == 0) throw new FormatException("The file is empty.");
            return new Reading(bytes).Drawing();
        }

        // ── what the file has ────────────────────────────────────────────────

        private sealed class Piece
        {
            public string Kind, Layer = "0", Block;
            public bool Left;                       // not drawn: counted
            public List<(int code, double value)> Numbers;
            public List<Piece> Corners;             // of a polyline
            public bool Odd;                        // something in it had to be a number and is not

            public double Of(int code, double otherwise = 0) { foreach (var (c, v) in Numbers) if (c == code) return v; return otherwise; }
            public bool Has(int code) => Numbers.Exists(n => n.code == code);
            public int Whole(int code, int otherwise = 0) { double v = Of(code, otherwise); return Math.Abs(v) < int.MaxValue ? (int)v : 0; }
        }

        private sealed class Block
        {
            public string Name;
            public double X, Y, Z;
            public bool Odd;
            public bool Outside;                    // another drawing that this one only names
            public readonly List<Piece> Pieces = new List<Piece>();
        }

        private static readonly HashSet<string> Drawn = new HashSet<string>(StringComparer.Ordinal) { "LINE", "LWPOLYLINE", "POLYLINE", "ARC", "CIRCLE", "ELLIPSE", "SPLINE", "MLINE", "SOLID", "TRACE", "INSERT" };

        private sealed class Reading
        {
            private readonly DxfTags tags;
            private readonly Dictionary<string, Block> blocks = new Dictionary<string, Block>(StringComparer.OrdinalIgnoreCase);
            private readonly List<Piece> pieces = new List<Piece>();
            private readonly Dictionary<string, PlanLayer> layers = new Dictionary<string, PlanLayer>(StringComparer.OrdinalIgnoreCase);
            private readonly SortedDictionary<string, int> left = new SortedDictionary<string, int>(StringComparer.Ordinal);
            private readonly Dictionary<(string layer, string kind), int> leftOn = new Dictionary<(string, string), int>();
            private readonly SortedSet<string> outside = new SortedSet<string>(StringComparer.OrdinalIgnoreCase), missing = new SortedSet<string>(StringComparer.OrdinalIgnoreCase), circular = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            private readonly HashSet<Block> open = new HashSet<Block>();
            private readonly List<double> path = new List<double>();        // x, y, z… of the stroke being made, where it is defined
            private bool tooDeep;
            private int steps, points, unitCode;

            public Reading(byte[] bytes) { tags = new DxfTags(bytes); }

            public PlanDrawing Drawing()
            {
                Sections();
                var world = Placing.Same;
                foreach (var p in pieces) Draw(p, world, null);
                var unit = PlanUnit.OfCode(unitCode);
                if (tags.Odd != null && layers.Values.All(l => l.Lines == 0)) throw new FormatException(tags.Odd);
                var notes = new List<string>();
                if (outside.Count > 0) notes.Add("It shows other drawings that are not inside this file: " + Some(outside) + ". To see them, bind them to it in your CAD program and save it again.");
                if (missing.Count > 0) notes.Add("It puts blocks that the file does not have: " + Some(missing) + ".");
                if (circular.Count > 0) notes.Add("These blocks contain themselves, and were drawn only once: " + Some(circular) + ".");
                int objects = leftOn.Where(k => OfArchitecture(k.Key.kind) && !(layers.TryGetValue(k.Key.layer, out var on) && on.Hidden)).Sum(k => k.Value);
                if (objects > 0) notes.Add($"It has {objects} {(objects == 1 ? "object" : "objects")} of an architecture program, which are not drawn: walls, doors or windows may be missing. In your CAD program, explode them, or export the drawing with plain lines, and bring that file.");
                if (tooDeep) notes.Add($"Blocks inside blocks more than {MaxDepth} deep were left out.");
                WithoutDots();
                return new PlanDrawing { Unit = unit, Notes = notes, LeftOut = left, leftOn = leftOn, emptyHidden = new HashSet<string>(layers.Values.Where(l => l.Hidden && l.Lines == 0).Select(l => l.Name), StringComparer.OrdinalIgnoreCase), Layers = layers.Values.Where(l => l.Lines > 0).OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ToList() };
            }

            // Lines of almost no length, which some programs leave behind, would be seen as dots. Each is measured against its own place: one stray line very far away says nothing of the others.
            private void WithoutDots()
            {
                foreach (var l in layers.Values)
                {
                    int to = 0, ends = 0, from = 0;
                    foreach (int end in l.ends.ToArray())
                    {
                        double x = l.points[from], y = l.points[from + 1], far = 0;
                        for (int i = from + 2; i < end; i += 2) far = Math.Max(far, Math.Max(Math.Abs(l.points[i] - x), Math.Abs(l.points[i + 1] - y)));
                        if (far > 1e-9 * Math.Max(1, Math.Max(Math.Abs(x), Math.Abs(y))))
                        {
                            if (to == from) to = end; else for (int i = from; i < end; i++) l.points[to++] = l.points[i];
                            l.ends[ends++] = to;
                        }
                        from = end;
                    }
                    l.points.RemoveRange(to, l.points.Count - to);
                    l.ends.RemoveRange(ends, l.ends.Count - ends);
                }
            }

            private static bool OfArchitecture(string kind) => kind.StartsWith("AEC", StringComparison.Ordinal) || kind == "ACAD_PROXY_ENTITY";

            private static string Some(SortedSet<string> names) => string.Join(", ", names.Take(5)) + (names.Count > 5 ? $" and {names.Count - 5} more" : "");

            // ── the sections ─────────────────────────────────────────────────

            private void Sections()
            {
                bool any = false, entities = false;
                while (Following())
                {
                    if (tags.Code != 0) { if (!any) throw NotADrawing(); continue; }
                    if (tags.Is("EOF")) break;
                    if (!tags.Is("SECTION")) { if (!any) throw NotADrawing(); continue; }
                    any = true;
                    if (!tags.Next()) throw Cut("");
                    string name = tags.Code == 2 ? tags.Word() : "";
                    switch (name)
                    {
                        case "HEADER": Header(); break;
                        case "TABLES": Tables(); break;
                        case "BLOCKS": Blocks(); break;
                        case "ENTITIES": Pieces(pieces, "ENDSEC", name); entities = true; break;
                        default:
                            while (true) { if (!Following()) { if (entities) return; throw Cut(name); } if (tags.Code == 0 && tags.Is("ENDSEC")) break; }
                            break;
                    }
                }
                // what comes after the lines is not needed for a plan: it may be missing, cut or damaged
                bool Following() { try { return tags.Next(); } catch (FormatException) when (entities) { return false; } }
                if (!any) throw NotADrawing();
                if (!entities) throw Cut("");
            }

            private static FormatException NotADrawing() => new FormatException("This is not a DXF drawing. In your CAD program, use Save As and choose DXF.");
            private static FormatException Cut(string section) => new FormatException("The drawing is not complete: the file ends " + (section.Length > 0 ? $"in the middle of its part {section}" : "before its lines") + ". Save it as DXF again in your CAD program, or copy the file again.");

            private void Header()
            {
                string variable = "", version = null, page = null;
                while (true)
                {
                    if (!tags.Next()) throw Cut("HEADER");
                    if (tags.Code == 0) break;
                    if (tags.Code == 9) variable = tags.Word();
                    else if (variable == "$ACADVER") version = tags.Word();
                    else if (variable == "$DWGCODEPAGE") page = tags.Word();
                    else if (variable == "$INSUNITS") { double u = tags.Number(); unitCode = u > 0 && u < 100 ? (int)u : 0; }
                }
                tags.Written(version, page);
            }

            private void Tables()
            {
                PlanLayer layer = null;
                bool ofLayer = false;
                while (true)
                {
                    if (!tags.Next()) throw Cut("TABLES");
                    if (tags.Code == 0)
                    {
                        if (tags.Is("ENDSEC")) return;
                        ofLayer = tags.Is("LAYER");
                        layer = null;
                    }
                    else if (!ofLayer) continue;
                    else if (tags.Code == 2) { layer = Layer(tags.Text()); foreach (bool hides in hidden) layer.Hidden |= hides; hidden.Clear(); }
                    else if (tags.Code == 70 || tags.Code == 62)
                    {
                        double v = tags.Number();
                        bool hides = tags.Code == 62 ? v < 0 : Math.Abs(v) < int.MaxValue && ((int)v & 1) != 0;       // off; frozen
                        if (layer != null) layer.Hidden |= hides; else hidden.Add(hides);
                    }
                }
            }
            private readonly List<bool> hidden = new List<bool>();      // said before the name

            private PlanLayer Layer(string name)
            {
                if (!layers.TryGetValue(name, out var l)) layers[name] = l = new PlanLayer(name);
                return l;
            }

            private void Blocks()
            {
                bool next = tags.Next();
                while (true)
                {
                    if (!next) throw Cut("BLOCKS");
                    if (tags.Code == 0 && tags.Is("ENDSEC")) return;
                    if (tags.Code != 0 || !tags.Is("BLOCK")) { next = tags.Next(); continue; }
                    var block = new Block();
                    while ((next = tags.Next()) && tags.Code != 0)
                        switch (tags.Code)
                        {
                            case 2: block.Name = tags.Text(); break;
                            case 10: block.X = tags.Number(); break;
                            case 20: block.Y = tags.Number(); break;
                            case 30: block.Z = tags.Number(); break;
                            case 70: double f = tags.Number(); block.Outside = f > 0 && f < 256 && ((int)f & 12) != 0; break;
                        }
                    block.Odd = double.IsNaN(block.X + block.Y + block.Z);
                    if (!next) throw Cut("BLOCKS");
                    Pieces(block.Pieces, "ENDBLK", "BLOCKS", true);
                    if (block.Name != null) blocks[block.Name] = block;
                    next = tags.Next();
                }
            }

            /// <summary>The pieces up to <paramref name="end"/>. <paramref name="begun"/>: the pair at hand already begins one.</summary>
            private void Pieces(List<Piece> into, string end, string section, bool begun = false)
            {
                Piece polyline = null, p = null;
                bool paper = false;
                void Close()
                {
                    if (p == null || paper) return;
                    if (p.Kind != "VERTEX") into.Add(p);
                    else if (polyline != null) { polyline.Corners.Add(p); polyline.Odd |= p.Odd; }
                }
                while (begun || tags.Next())
                {
                    begun = false;
                    if (tags.Code == 0)
                    {
                        Close();
                        p = null;
                        if (tags.Is(end)) return;
                        if (tags.Is("ENDSEC")) throw new FormatException($"The drawing is damaged: a block of its part {section} does not end. Save it as DXF again in your CAD program.");
                        string kind = tags.Word();
                        paper = false;
                        if (kind == "SEQEND") { polyline = null; continue; }
                        // the definition of a text that each copy of the block fills in: the copies have it as ATTRIB
                        if (kind == "ATTDEF" || kind == "VIEWPORT") continue;
                        p = new Piece { Kind = kind, Left = kind != "VERTEX" && !Drawn.Contains(kind) };
                        if (!p.Left) p.Numbers = new List<(int, double)>(8);
                        if (kind == "POLYLINE") { polyline = p; p.Corners = new List<Piece>(); }
                        else if (kind != "VERTEX") polyline = null;
                    }
                    else if (p == null) continue;
                    else if (tags.Code == 8) { string name = tags.Text(); p.Layer = layers.TryGetValue(name, out var known) ? known.Name : name; }     // (one text for all of them)
                    else if (tags.Code == 67) paper |= tags.Number() == 1;
                    else if (tags.Code == 60) paper |= tags.Number() == 1;      // hidden by itself
                    else if (p.Left) continue;
                    else if (tags.Code == 2 && p.Kind == "INSERT") p.Block = tags.Text();
                    else if (tags.Code >= 10 && tags.Code < 60 || tags.Code >= 66 && tags.Code < 80 || tags.Code >= 210 && tags.Code <= 230)
                    {
                        double v = tags.Number();
                        p.Odd |= double.IsNaN(v);
                        p.Numbers.Add((tags.Code, v));
                    }
                }
                throw Cut(section);
            }

            // ── the lines ────────────────────────────────────────────────────

            private void LeaveOut(string kind, string layer)
            {
                left[kind] = left.TryGetValue(kind, out int n) ? n + 1 : 1;
                var on = (layer, kind);
                leftOn[on] = leftOn.TryGetValue(on, out n) ? n + 1 : 1;
            }

            /// <summary>The work of a piece, the larger the more it says: a long one put many times may ask for more than the points that it leaves.</summary>
            private void Step(Piece p)
            {
                if ((steps += 1 + (p.Numbers?.Count ?? 0) / 8) > MaxSteps) throw new FormatException("The drawing puts blocks inside blocks too many times to be a plan. In your CAD program, save only the part that you need.");
            }

            private void Draw(Piece p, Placing at, string inside)
            {
                Step(p);
                string layer = inside != null && p.Layer == "0" ? inside : p.Layer;
                if (p.Left) { LeaveOut(p.Kind, layer); return; }
                if (p.Odd) { LeaveOut(p.Kind + PlanDrawing.Damaged, layer); return; }
                path.Clear();
                switch (p.Kind)
                {
                    case "LINE": To(p.Of(10), p.Of(20), p.Of(30)); To(p.Of(11), p.Of(21), p.Of(31)); break;
                    case "CIRCLE": at = at.Then(Axes(p)); Round(p.Of(10), p.Of(20), p.Of(30), p.Of(40), 0, 2 * Math.PI); break;
                    case "ARC":
                        at = at.Then(Axes(p));
                        double from = p.Of(50) * Math.PI / 180;
                        Round(p.Of(10), p.Of(20), p.Of(30), p.Of(40), from, Turn(from, p.Of(51) * Math.PI / 180));
                        break;
                    case "ELLIPSE": Ellipse(p); break;
                    case "LWPOLYLINE": Light(p, at.Then(Axes(p)), layer); return;
                    case "POLYLINE": Old(p, at, layer); return;
                    case "SPLINE": Spline(p, layer); break;
                    case "SOLID":
                    case "TRACE": at = at.Then(Axes(p)); Filled(p); break;
                    case "MLINE": Parallel(p, at, layer); return;
                    case "INSERT": Insert(p, at, layer); return;
                }
                if (path.Count > 0) Keep(at, layer, p.Kind);
            }

            private void To(double x, double y, double z)
            {
                // what one curve asks for is limited before it is all made
                if (path.Count / 3 + points > MaxPoints) throw TooMany();
                path.Add(x); path.Add(y); path.Add(z);
            }

            private static FormatException TooMany() => new FormatException($"The drawing has more than {MaxPoints / 1_000_000} million points. In your CAD program, save only the layers and the part that the plan needs.");

            /// <summary>The stroke made, seen from above, into its layer; false: it is not in a possible place, and it was counted.</summary>
            private bool Keep(Placing at, string layer, string kind)
            {
                var l = Layer(layer);
                int before = l.points.Count;
                double lastX = double.NaN, lastY = double.NaN;
                for (int i = 0; i < path.Count; i += 3)
                {
                    at.Put(path[i], path[i + 1], path[i + 2], out double x, out double y);
                    // (written so that what is not a number fails it)
                    if (!(Math.Abs(x) < 1e12 && Math.Abs(y) < 1e12)) { l.points.RemoveRange(before, l.points.Count - before); LeaveOut(kind + PlanDrawing.Damaged, layer); return false; }
                    if (x == lastX && y == lastY) continue;
                    l.points.Add(x); l.points.Add(y);
                    (lastX, lastY) = (x, y);
                }
                int n = l.points.Count - before;
                if (n < 4) { l.points.RemoveRange(before, n); return true; }       // seen from above it has no length: a line that goes up
                if ((points += n / 2) > MaxPoints) throw TooMany();
                l.ends.Add(l.points.Count);
                return true;
            }

            private static double Turn(double from, double to)
            {
                double turn = (to - from) % (2 * Math.PI);
                return turn <= 1e-12 ? turn + 2 * Math.PI : turn;
            }

            private bool Full => points > MaxPoints / 2;

            /// <summary>In how many pieces a turn is drawn.</summary>
            private int Cuts(double turn)
            {
                double n = Math.Ceiling(Math.Abs(turn) / (Full ? CoarseStep : FineStep) - 1e-9);
                return n >= 1 && n <= 360 ? (int)n : 1;
            }

            private void Round(double x, double y, double z, double radius, double from, double turn)
            {
                int n = Cuts(turn);
                for (int i = 0; i <= n; i++) { double a = from + turn * i / n; To(x + radius * Math.Cos(a), y + radius * Math.Sin(a), z); }
            }

            private void Ellipse(Piece p)
            {
                double x = p.Of(10), y = p.Of(20), z = p.Of(30), ax = p.Of(11), ay = p.Of(21), az = p.Of(31), ratio = p.Of(40, 1), from = p.Of(41), turn = Turn(from, p.Of(42, 2 * Math.PI));
                Normal(p, out double nx, out double ny, out double nz);
                double bx = (ny * az - nz * ay) * ratio, by = (nz * ax - nx * az) * ratio, bz = (nx * ay - ny * ax) * ratio;
                int n = Cuts(turn);
                for (int i = 0; i <= n; i++)
                {
                    double a = from + turn * i / n, c = Math.Cos(a), s = Math.Sin(a);
                    To(x + c * ax + s * bx, y + c * ay + s * by, z + c * az + s * bz);
                }
            }

            private struct Corner { public double X, Y, Bulge, Begins, Ends; }      // the last two: how wide the way to the next one begins and ends

            private void Light(Piece p, Placing at, string layer)
            {
                var corners = new List<Corner>();
                double wide = p.Of(43);
                foreach (var (code, v) in p.Numbers)
                {
                    if (code == 10) { corners.Add(new Corner { X = v, Begins = wide, Ends = wide }); continue; }
                    if (corners.Count == 0) continue;
                    var c = corners[corners.Count - 1];
                    if (code == 20) c.Y = v;
                    else if (code == 42) c.Bulge = v;
                    else if (code == 40 && wide == 0) c.Begins = v;
                    else if (code == 41 && wide == 0) c.Ends = v;
                    corners[corners.Count - 1] = c;
                }
                Way(corners, p.Of(38), (p.Whole(70) & 1) != 0, at, layer, p.Kind);
            }

            /// <summary>The polyline of the older files, whose corners are pieces of their own: on a plane, or in space.</summary>
            private void Old(Piece p, Placing at, string layer)
            {
                int flags = p.Whole(70);
                if ((flags & (16 | 64)) != 0) { LeaveOut("POLYLINE (mesh)", layer); return; }
                bool space = (flags & 8) != 0, closed = (flags & 1) != 0;
                var corners = p.Corners.Where(c => (c.Whole(70) & 16) == 0).ToList();      // without the frame of a smoothed one
                if (space)
                {
                    foreach (var c in closed && corners.Count > 0 ? corners.Append(corners[0]) : corners) To(c.Of(10), c.Of(20), c.Of(30));
                    Keep(at, layer, p.Kind);
                    return;
                }
                double begins = p.Of(40), ends = p.Of(41);
                Way(corners.ConvertAll(c => new Corner { X = c.Of(10), Y = c.Of(20), Bulge = c.Of(42), Begins = c.Of(40, begins), Ends = c.Of(41, ends) }), p.Of(30), closed, at.Then(Axes(p)), layer, p.Kind);
            }

            /// <summary>A way from corner to corner, straight or as an arc: its line or, when it is wide, as the walls of some drawings are, its two edges.</summary>
            private void Way(List<Corner> corners, double z, bool closed, Placing at, string layer, string kind)
            {
                if (corners.Count == 0) return;
                bool wide = false;
                for (int i = 0; i < corners.Count - (closed ? 0 : 1); i++) wide |= corners[i].Begins > 0 || corners[i].Ends > 0;
                To(corners[0].X, corners[0].Y, z);
                var widths = wide ? new List<(double comes, double goes)> { (0, 0) } : null;      // of each point made: how wide the way is that comes to it, and the one that leaves it
                for (int i = 0; i < corners.Count - (closed ? 0 : 1); i++)
                {
                    var c = corners[i];
                    var next = corners[(i + 1) % corners.Count];
                    double x0 = c.X, y0 = c.Y, x1 = next.X, y1 = next.Y, bulge = c.Bulge, dx = x1 - x0, dy = y1 - y0, chord = Math.Sqrt(dx * dx + dy * dy);
                    if (wide) widths[widths.Count - 1] = (widths[widths.Count - 1].comes, c.Begins);
                    if (Math.Abs(bulge) > 1e-9 && chord > 0)
                    {
                        // the bulge is the tangent of a quarter of the turn, to the left of the way when it is positive
                        double h = (1 - bulge * bulge) / (4 * bulge), cx = (x0 + x1) / 2 - dy * h, cy = (y0 + y1) / 2 + dx * h;
                        double radius = chord * (1 + bulge * bulge) / (4 * Math.Abs(bulge)), from = Math.Atan2(y0 - cy, x0 - cx), turn = 4 * Math.Atan(bulge);
                        int n = Cuts(turn);
                        for (int k = 1; k < n; k++)
                        {
                            double a = from + turn * k / n, w = c.Begins + (c.Ends - c.Begins) * k / n;
                            To(cx + radius * Math.Cos(a), cy + radius * Math.Sin(a), z);
                            widths?.Add((w, w));
                        }
                    }
                    To(x1, y1, z);
                    widths?.Add((c.Ends, 0));
                }
                if (wide) Edges(widths, z, closed, at, layer, kind); else Keep(at, layer, kind);
            }

            /// <summary>The edges of the way in <see cref="path"/>, which meet on the mitre of each corner.</summary>
            private void Edges(List<(double comes, double goes)> widths, double z, bool closed, Placing at, string layer, string kind)
            {
                // without the points that repeat the one before, which go nowhere
                var way = new List<(double x, double y, double comes, double goes)>();
                for (int i = 0; i < widths.Count; i++)
                {
                    double x = path[3 * i], y = path[3 * i + 1];
                    if (way.Count > 0 && way[way.Count - 1].x == x && way[way.Count - 1].y == y) way[way.Count - 1] = (x, y, way[way.Count - 1].comes, widths[i].goes);
                    else way.Add((x, y, widths[i].comes, widths[i].goes));
                }
                if (closed && way.Count > 1) { way[0] = (way[0].x, way[0].y, way[way.Count - 1].comes, way[0].goes); way.RemoveAt(way.Count - 1); }
                int count = way.Count;
                path.Clear();
                if (count < 2) return;
                (double x, double y) Towards(int i) { var a = way[(i + count) % count]; var b = way[(i + 1 + count) % count]; double dx = b.x - a.x, dy = b.y - a.y, l = Math.Sqrt(dx * dx + dy * dy); return (dx / l, dy / l); }
                void Corner(int i, int side, bool backwards)
                {
                    var p = way[i];
                    bool first = !closed && i == 0, last = !closed && i == count - 1;
                    var goes = last ? Towards(i - 1) : Towards(i);
                    var comes = first ? goes : Towards(i - 1);
                    double mx = -(comes.y + goes.y), my = comes.x + goes.x, whole = mx * mx + my * my;
                    void Put(double wide, (double x, double y) along)
                    {
                        // on the mitre, which is longer the sharper the corner; on a very sharp one it would be endless: square then
                        bool sharp = whole < 0.1;
                        double nx = sharp ? -along.y : 2 * mx / whole, ny = sharp ? along.x : 2 * my / whole;
                        To(p.x + side * nx * wide / 2, p.y + side * ny * wide / 2, z);
                    }
                    if (backwards) { if (!last) Put(p.goes, goes); if (!first) Put(p.comes, comes); }
                    else { if (!first) Put(p.comes, comes); if (!last) Put(p.goes, goes); }
                }
                for (int i = 0; i < count; i++) Corner(i, 1, false);
                if (closed)
                {
                    To(path[0], path[1], z);
                    if (!Keep(at, layer, kind)) return;
                    path.Clear();
                    for (int i = 0; i < count; i++) Corner(i, -1, false);
                }
                else for (int i = count - 1; i >= 0; i--) Corner(i, -1, true);
                To(path[0], path[1], z);
                Keep(at, layer, kind);
            }

            /// <summary>The outline of a filled piece of three or four corners, whose last two come crossed: the fourth is beside the first.</summary>
            private void Filled(Piece p)
            {
                bool four = p.Has(13) && (p.Of(13) != p.Of(12) || p.Of(23) != p.Of(22) || p.Of(33) != p.Of(32));
                foreach (int corner in four ? new[] { 0, 1, 3, 2, 0 } : new[] { 0, 1, 2, 0 }) To(p.Of(10 + corner), p.Of(20 + corner), p.Of(30 + corner));
            }

            private sealed class Vertex
            {
                public double X, Y, Z, WayX, WayY, WayZ, MitreX, MitreY, MitreZ;
                public readonly List<List<double>> Lines = new List<List<double>>();
            }

            /// <summary>
            /// Lines drawn together, as the two faces of a wall. Each vertex says the way to the next one, its mitre and, for each line, numbers: how far along the mitre
            /// the line passes (its scale is already in them) and then, along the way from there, where the line begins, where it breaks off, where it goes on…
            /// All of it is in the axes of the drawing, whichever way the piece faces. The caps of its ends belong to its style and are not drawn.
            /// </summary>
            private void Parallel(Piece p, Placing at, string layer)
            {
                var vertices = new List<Vertex>();
                foreach (var (code, v) in p.Numbers)
                {
                    if (code == 11) vertices.Add(new Vertex { X = v });
                    if (vertices.Count == 0) continue;
                    var last = vertices[vertices.Count - 1];
                    switch (code)
                    {
                        case 21: last.Y = v; break;
                        case 31: last.Z = v; break;
                        case 12: last.WayX = v; break;
                        case 22: last.WayY = v; break;
                        case 32: last.WayZ = v; break;
                        case 13: last.MitreX = v; break;
                        case 23: last.MitreY = v; break;
                        case 33: last.MitreZ = v; break;
                        case 74: last.Lines.Add(new List<double>()); break;
                        case 41: if (last.Lines.Count > 0) last.Lines[last.Lines.Count - 1].Add(v); break;
                    }
                }
                int lines = vertices.Count > 1 ? vertices[0].Lines.Count : 0;
                if (lines == 0 || vertices.Any(v => v.Lines.Count != lines || v.Lines.Any(l => l.Count == 0))) { LeaveOut("MLINE" + PlanDrawing.Damaged, layer); return; }
                bool closed = (p.Whole(71) & 2) != 0;
                for (int line = 0; line < lines; line++)
                {
                    (double x, double y, double z) Passes(Vertex v) { double off = v.Lines[line][0]; return (v.X + v.MitreX * off, v.Y + v.MitreY * off, v.Z + v.MitreZ * off); }
                    path.Clear();
                    for (int i = 0; i < vertices.Count - (closed ? 0 : 1); i++)
                    {
                        var v = vertices[i];
                        var from = Passes(v);
                        var to = Passes(vertices[(i + 1) % vertices.Count]);
                        var places = v.Lines[line];
                        (double x, double y, double z) Along(double far) => (from.x + v.WayX * far, from.y + v.WayY * far, from.z + v.WayZ * far);
                        // on and off in turns; the last one that is on goes up to the next vertex
                        for (int k = 1; k == 1 || k < places.Count; k += 2)
                        {
                            bool begins = k >= places.Count || places[k] == 0;
                            if (!begins && path.Count > 0) { if (!Keep(at, layer, p.Kind)) return; path.Clear(); }
                            var a = begins ? from : Along(places[k]);
                            To(a.x, a.y, a.z);
                            bool breaks = k + 1 < places.Count;
                            var b = breaks ? Along(places[k + 1]) : to;
                            To(b.x, b.y, b.z);
                            if (breaks) { if (!Keep(at, layer, p.Kind)) return; path.Clear(); }
                        }
                    }
                    if (path.Count > 0 && !Keep(at, layer, p.Kind)) return;
                }
            }

            // ── free curves ──────────────────────────────────────────────────

            private void Spline(Piece p, string layer)
            {
                int degree = p.Whole(71, 3);
                List<double> Values(int code) => p.Numbers.Where(n => n.code == code).Select(n => n.value).ToList();
                List<double> knots = Values(40), weights = Values(41), x = Values(10), y = Values(20), z = Values(30);
                if (x.Count > 0)
                {
                    while (z.Count < x.Count) z.Add(0);
                    bool ordered = true;
                    for (int i = 1; i < knots.Count; i++) ordered &= knots[i] >= knots[i - 1];
                    if (degree < 1 || degree > 25 || x.Count <= degree || y.Count != x.Count || knots.Count != x.Count + degree + 1 || !ordered) { LeaveOut("SPLINE" + PlanDrawing.Damaged, layer); return; }
                    double most = Most(x, y, z);
                    bool weighed = weights.Count == x.Count;
                    var net = new double[degree + 1, 4];
                    for (int span = degree; span < x.Count; span++)
                    {
                        double from = knots[span], to = knots[span + 1];
                        if (!(to > from)) continue;
                        int k = span;
                        (double, double, double) At(double t)
                        {
                            for (int j = 0; j <= degree; j++)
                            {
                                double w = weighed ? weights[k - degree + j] : 1;
                                net[j, 0] = x[k - degree + j] * w; net[j, 1] = y[k - degree + j] * w; net[j, 2] = z[k - degree + j] * w; net[j, 3] = w;
                            }
                            for (int r = 1; r <= degree; r++)
                                for (int j = degree; j >= r; j--)
                                {
                                    double a = knots[j + k - degree], width = knots[j + 1 + k - r] - a, f = width > 0 ? (t - a) / width : 0;
                                    for (int c = 0; c < 4; c++) net[j, c] = (1 - f) * net[j - 1, c] + f * net[j, c];
                                }
                            return (net[degree, 0] / net[degree, 3], net[degree, 1] / net[degree, 3], net[degree, 2] / net[degree, 3]);
                        }
                        Follow(At, from, to, degree, most);
                    }
                    return;
                }
                Through(Values(11), Values(21), Values(31), (p.Whole(70) & 1) != 0, p.Has(12) ? (p.Of(12), p.Of(22), p.Of(32)) : default, p.Has(13) ? (p.Of(13), p.Of(23), p.Of(33)) : default, layer);
            }

            /// <summary>How far a curve may be from what is drawn: a part of its own size.</summary>
            private double Most(params List<double>[] places) => places.Max(v => v.Max() - v.Min()) * (Full ? CoarsePart : FinePart);

            /// <summary>
            /// A curve of which only the points that it goes through are known: cubic from one to the next, with the same slope and bend on both sides of each, and the
            /// distance between them as its measure. Its ends take the direction that the file gives, or go on bending as beside them; one that closes has no ends.
            /// </summary>
            private void Through(List<double> x, List<double> y, List<double> z, bool closed, (double x, double y, double z) start, (double x, double y, double z) end, string layer)
            {
                while (z.Count < x.Count) z.Add(0);
                if (x.Count < 2 || y.Count != x.Count || z.Count != x.Count) { LeaveOut("SPLINE" + PlanDrawing.Damaged, layer); return; }
                var at = new List<double[]>();
                for (int i = 0; i < x.Count; i++) if (i == 0 || Apart(at[at.Count - 1], new[] { x[i], y[i], z[i] }) > 0) at.Add(new[] { x[i], y[i], z[i] });
                // (one whose last point is the first is drawn as a closed one)
                if (at.Count > 3 && Apart(at[0], at[at.Count - 1]) <= Most(x, y, z) / 100) { closed = true; at.RemoveAt(at.Count - 1); }
                int count = at.Count, from = 0, until = count - 1;
                if (count < 2) return;
                if (closed && count > 2)
                {
                    // some turns more on both sides, and only the middle one is drawn: what the ends do is lost in a few points
                    const int more = 20;
                    at = Enumerable.Range(-more, count + 2 * more + 1).Select(i => at[((i % count) + count) % count]).ToList();
                    (from, until) = (more, more + count);
                    start = end = default;
                }
                int n = at.Count;
                var wide = new double[n - 1];
                for (int i = 0; i < n - 1; i++) wide[i] = Apart(at[i], at[i + 1]);
                // the slope at each point, in each axis
                var slope = new double[n][];
                for (int i = 0; i < n; i++) slope[i] = new double[3];
                double startLong = Math.Sqrt(start.x * start.x + start.y * start.y + start.z * start.z), endLong = Math.Sqrt(end.x * end.x + end.y * end.y + end.z * end.z);
                for (int axis = 0; axis < 3; axis++)
                {
                    double Chord(int i) => (at[i + 1][axis] - at[i][axis]) / wide[i];
                    double Said((double x, double y, double z) d, double l) => (axis == 0 ? d.x : axis == 1 ? d.y : d.z) / l;
                    // three numbers in each row, and what they have to make; solved from the first to the last and back
                    var up = new double[n];
                    var made = new double[n];
                    (up[0], made[0]) = startLong > 1e-12 ? (0, Said(start, startLong)) : (1, 2 * Chord(0));
                    for (int i = 1; i < n; i++)
                    {
                        double low, middle, high, sum;
                        if (i < n - 1) (low, middle, high, sum) = (wide[i], 2 * (wide[i - 1] + wide[i]), wide[i - 1], 3 * (wide[i] * Chord(i - 1) + wide[i - 1] * Chord(i)));
                        else if (endLong > 1e-12) (low, middle, high, sum) = (0, 1, 0, Said(end, endLong));
                        else (low, middle, high, sum) = (1, n > 2 ? 1 : 2, 0, (n > 2 ? 2 : 3) * Chord(i - 1));
                        double pivot = middle - low * up[i - 1];
                        up[i] = high / pivot;
                        made[i] = (sum - low * made[i - 1]) / pivot;
                    }
                    slope[n - 1][axis] = made[n - 1];
                    for (int i = n - 2; i >= 0; i--) slope[i][axis] = made[i] - up[i] * slope[i + 1][axis];
                }
                double most = Most(x, y, z);
                for (int i = from; i < until; i++)
                {
                    int a = i;
                    double One(int axis, double t)
                    {
                        double u = 1 - t;
                        return u * u * (1 + 2 * t) * at[a][axis] + t * t * (1 + 2 * u) * at[a + 1][axis] + t * u * wide[a] * (u * slope[a][axis] - t * slope[a + 1][axis]);
                    }
                    Follow(t => (One(0, t), One(1, t), One(2, t)), 0, 1, count == 2 && startLong + endLong == 0 ? 1 : 2, most);
                }
            }

            private static double Apart(double[] a, double[] b) { double dx = b[0] - a[0], dy = b[1] - a[1], dz = b[2] - a[2]; return Math.Sqrt(dx * dx + dy * dy + dz * dz); }

            /// <summary>The pieces of a curve between two values, shorter where it bends.</summary>
            private void Follow(Func<double, (double x, double y, double z)> curve, double from, double to, int pieces, double most)
            {
                var a = curve(from);
                To(a.x, a.y, a.z);
                for (int i = 1; i <= pieces; i++)
                {
                    double t0 = from + (to - from) * (i - 1) / pieces, t1 = i == pieces ? to : from + (to - from) * i / pieces;
                    var b = curve(t1);
                    Halve(curve, t0, a, t1, b, pieces == 1 ? 0 : 6, most);
                    To(b.x, b.y, b.z);
                    a = b;
                }
            }

            private void Halve(Func<double, (double x, double y, double z)> curve, double t0, (double x, double y, double z) a, double t1, (double x, double y, double z) b, int deep, double most)
            {
                if (deep == 0) return;
                double t = (t0 + t1) / 2;
                var m = curve(t);
                // in three places: a curve that bends one way and then the other crosses the straight line half way
                if (!(Off(m) > most) && !(Off(curve(t0 + (t1 - t0) * 0.25)) > most) && !(Off(curve(t0 + (t1 - t0) * 0.75)) > most)) return;
                Halve(curve, t0, a, t, m, deep - 1, most);
                To(m.x, m.y, m.z);
                Halve(curve, t, m, t1, b, deep - 1, most);

                double Off((double x, double y, double z) q)
                {
                    double dx = b.x - a.x, dy = b.y - a.y, dz = b.z - a.z, whole = dx * dx + dy * dy + dz * dz;
                    double along = whole > 0 ? Math.Min(1, Math.Max(0, ((q.x - a.x) * dx + (q.y - a.y) * dy + (q.z - a.z) * dz) / whole)) : 0;
                    double ox = q.x - a.x - along * dx, oy = q.y - a.y - along * dy, oz = q.z - a.z - along * dz;
                    return Math.Sqrt(ox * ox + oy * oy + oz * oz);
                }
            }

            // ── blocks ───────────────────────────────────────────────────────

            private void Insert(Piece p, Placing at, string layer)
            {
                if (p.Block == null || !blocks.TryGetValue(p.Block, out var block)) { missing.Add(p.Block ?? "(without a name)"); LeaveOut("INSERT (its block is missing)", layer); return; }
                if (block.Odd) { LeaveOut("INSERT" + PlanDrawing.Damaged, layer); return; }
                if (block.Outside) { outside.Add(block.Name); if (block.Pieces.Count == 0) return; }
                if (block.Pieces.Count == 0) return;
                if (open.Count >= MaxDepth) { tooDeep = true; return; }
                if (!open.Add(block)) { circular.Add(block.Name); return; }
                int columns = Math.Max(1, p.Whole(70, 1)), rows = Math.Max(1, p.Whole(71, 1));
                var put = at.Then(Axes(p)).Then(Placing.Moved(p.Of(10), p.Of(20), p.Of(30))).Then(Placing.Turned(p.Of(50) * Math.PI / 180));
                var scaled = Placing.Scaled(p.Of(41, 1), p.Of(42, 1), p.Of(43, 1)).Then(Placing.Moved(-block.X, -block.Y, -block.Z));
                for (int r = 0; r < rows; r++)
                    for (int c = 0; c < columns; c++)
                    {
                        // (the columns and rows turn with the block, and keep their distance whatever its scale)
                        var one = put.Then(Placing.Moved(c * p.Of(44), r * p.Of(45), 0)).Then(scaled);
                        foreach (var q in block.Pieces) Draw(q, one, layer);
                    }
                open.Remove(block);
            }

            private static void Normal(Piece p, out double x, out double y, out double z)
            {
                x = p.Of(210); y = p.Of(220); z = p.Of(230, 1);
                double n = Math.Sqrt(x * x + y * y + z * z);
                if (n > 1e-12 && n < 1e12) { x /= n; y /= n; z /= n; } else { x = y = 0; z = 1; }
            }

            /// <summary>The axes of a flat piece, which the format derives from the direction it faces: one drawn from behind is mirrored.</summary>
            private static Placing Axes(Piece p)
            {
                Normal(p, out double x, out double y, out double z);
                if (x == 0 && y == 0 && z > 0) return Placing.Same;
                double ax, ay, az;
                if (Math.Abs(x) < 1.0 / 64 && Math.Abs(y) < 1.0 / 64) { ax = z; ay = 0; az = -x; }
                else { ax = -y; ay = x; az = 0; }
                double n = Math.Sqrt(ax * ax + ay * ay + az * az);
                ax /= n; ay /= n; az /= n;
                return new Placing(ax, y * az - z * ay, x, 0, ay, z * ax - x * az, y, 0, az, x * ay - y * ax, z, 0);
            }
        }

        /// <summary>Where a piece of a block is in the drawing: turned, scaled, mirrored and moved, in space.</summary>
        private readonly struct Placing
        {
            private readonly double a, b, c, d, e, f, g, h, i, j, k, l;
            public Placing(double a, double b, double c, double d, double e, double f, double g, double h, double i, double j, double k, double l)
            { this.a = a; this.b = b; this.c = c; this.d = d; this.e = e; this.f = f; this.g = g; this.h = h; this.i = i; this.j = j; this.k = k; this.l = l; }

            public static Placing Same => new Placing(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0);
            public static Placing Moved(double x, double y, double z) => new Placing(1, 0, 0, x, 0, 1, 0, y, 0, 0, 1, z);
            public static Placing Scaled(double x, double y, double z) => new Placing(x, 0, 0, 0, 0, y, 0, 0, 0, 0, z, 0);
            public static Placing Turned(double by) => new Placing(Math.Cos(by), -Math.Sin(by), 0, 0, Math.Sin(by), Math.Cos(by), 0, 0, 0, 0, 1, 0);

            /// <summary>This one after <paramref name="o"/>, which is inside it.</summary>
            public Placing Then(Placing o) => new Placing(
                a * o.a + b * o.e + c * o.i, a * o.b + b * o.f + c * o.j, a * o.c + b * o.g + c * o.k, a * o.d + b * o.h + c * o.l + d,
                e * o.a + f * o.e + g * o.i, e * o.b + f * o.f + g * o.j, e * o.c + f * o.g + g * o.k, e * o.d + f * o.h + g * o.l + h,
                i * o.a + j * o.e + k * o.i, i * o.b + j * o.f + k * o.j, i * o.c + j * o.g + k * o.k, i * o.d + j * o.h + k * o.l + l);

            public void Put(double x, double y, double z, out double u, out double v) { u = a * x + b * y + c * z + d; v = e * x + f * y + g * z + h; }
        }
    }
}
