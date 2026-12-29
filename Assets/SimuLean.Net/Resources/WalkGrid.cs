using System;
using System.Collections.Generic;
using SimuLean.Transport;

namespace SimuLean.Resources
{
    /// <summary>A point of a path (world coordinates; y = height).</summary>
    public struct WayPoint
    {
        public double X, Y, Z;
        public WayPoint(double x, double y, double z) { X = x; Y = y; Z = z; }
    }

    /// <summary>
    /// The walkable area of a layout as a grid on the horizontal plane x / z: cells of
    /// <see cref="CellSize"/> from (<see cref="OriginX"/>, <see cref="OriginZ"/>), free or blocked. Engine data —
    /// Unity bakes it from colliders or the NavMesh, a layout optimiser can change it — and paths are found here
    /// (<see cref="FindPath"/>: A* on 8 neighbours without cutting corners, then line-of-sight smoothing), so they
    /// work headless and in parallel runs.
    /// </summary>
    public sealed class WalkGrid
    {
        private readonly bool[] walkable;

        public WalkGrid(double originX, double originZ, double cellSize, int width, int depth, double y = 0)
        {
            if (!(cellSize > 0)) throw new ArgumentException("cellSize must be > 0.");
            if (width < 1 || depth < 1) throw new ArgumentException("the grid needs at least one cell.");
            OriginX = originX; OriginZ = originZ; CellSize = cellSize; Width = width; Depth = depth; Y = y;
            walkable = new bool[width * depth];
            for (int i = 0; i < walkable.Length; i++) walkable[i] = true;
            Footfall = new WalkGridFootfall(this, WalkGridFootfall.DefaultCellSize);
        }

        /// <summary>The walks over this grid in the run, per walker and footfall cell: one per grid, so everybody walking
        /// on it counts here.</summary>
        public WalkGridFootfall Footfall { get; private set; }

        /// <summary>Counts the footfall in cells of about <paramref name="cellSize"/> (a whole number of the grid's cells;
        /// ≤ 0 = <see cref="WalkGridFootfall.DefaultCellSize"/>). Before the run: what was counted is forgotten.</summary>
        public void UseFootfallCell(double cellSize)
            => Footfall = new WalkGridFootfall(this, cellSize > 0 ? cellSize : WalkGridFootfall.DefaultCellSize);

        public double OriginX { get; }
        public double OriginZ { get; }
        public double CellSize { get; }
        /// <summary>Cells along x / along z.</summary>
        public int Width { get; }
        public int Depth { get; }
        /// <summary>Height of the floor (paths' intermediate points).</summary>
        public double Y { get; }

        public bool Inside(int ix, int iz) => ix >= 0 && iz >= 0 && ix < Width && iz < Depth;
        public bool IsWalkable(int ix, int iz) => Inside(ix, iz) && walkable[iz * Width + ix];
        public void SetWalkable(int ix, int iz, bool free) { if (Inside(ix, iz)) walkable[iz * Width + ix] = free; }

        public int Cell(double v, double origin) => (int)Math.Floor((v - origin) / CellSize);
        public double CenterX(int ix) => OriginX + (ix + 0.5) * CellSize;
        public double CenterZ(int iz) => OriginZ + (iz + 0.5) * CellSize;

        /// <summary>Rows of characters (row = z index, char = x index): '#' blocked, anything else free.</summary>
        public static WalkGrid FromRows(double originX, double originZ, double cellSize, IList<string> rows, double y = 0)
        {
            if (rows == null || rows.Count == 0) throw new ArgumentException("the grid needs rows.");
            int width = 0;
            foreach (var r in rows) width = Math.Max(width, r?.Length ?? 0);
            var g = new WalkGrid(originX, originZ, cellSize, width, rows.Count, y);
            for (int iz = 0; iz < rows.Count; iz++)
                for (int ix = 0; ix < width; ix++)
                    g.SetWalkable(ix, iz, rows[iz] != null && ix < rows[iz].Length && rows[iz][ix] != '#');
            return g;
        }

        public List<string> ToRows()
        {
            var rows = new List<string>(Depth);
            var chars = new char[Width];
            for (int iz = 0; iz < Depth; iz++)
            {
                for (int ix = 0; ix < Width; ix++) chars[ix] = IsWalkable(ix, iz) ? '.' : '#';
                rows.Add(new string(chars));
            }
            return rows;
        }

        /// <summary>The free cell nearest to (ix, iz) (itself if free); false if the grid has none.</summary>
        public bool NearestWalkable(int ix, int iz, out int fx, out int fz)
        {
            ix = Math.Max(0, Math.Min(Width - 1, ix)); iz = Math.Max(0, Math.Min(Depth - 1, iz));
            int maxR = Math.Max(Width, Depth);
            for (int r = 0; r <= maxR; r++)
            {
                double best = double.MaxValue; fx = fz = -1;
                for (int dz = -r; dz <= r; dz++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != r || !IsWalkable(ix + dx, iz + dz)) continue;
                        double d = dx * dx + dz * dz;
                        if (d < best) { best = d; fx = ix + dx; fz = iz + dz; }
                    }
                if (fx >= 0) return true;
            }
            fx = fz = -1;
            return false;
        }

        /// <summary>
        /// Makes the point (<paramref name="x"/>, <paramref name="z"/>) reachable: when its cell is blocked, opens a lane of
        /// cells, one wide and joined side to side (A* takes no diagonal step between two blocked cells), from it to the
        /// nearest free cell. A dead end: it joins one free area and crosses none — a lane that would touch two separate
        /// free areas (a point inside a thin wall) is not opened, since it would be a doorway through the wall. True when
        /// it opened a cell; false when the point is outside the grid, already free, the grid has no free cell, or the lane
        /// would join two areas.
        /// </summary>
        public bool OpenTo(double x, double z)
        {
            int px = Cell(x, OriginX), pz = Cell(z, OriginZ);
            if (!Inside(px, pz) || IsWalkable(px, pz) || !NearestWalkable(px, pz, out int fx, out int fz)) return false;
            int nx = Math.Abs(fx - px), nz = Math.Abs(fz - pz), sx = Math.Sign(fx - px), sz = Math.Sign(fz - pz);
            int cx = px, cz = pz, doneX = 0, doneZ = 0;
            var lane = new List<int>();
            if (!IsWalkable(cx, cz)) lane.Add(cz * Width + cx);
            while (doneX < nx || doneZ < nz)
            {
                // step along the axis that is behind on the straight line from the point to the free cell
                bool alongX = doneZ >= nz || (doneX < nx && (doneX + 0.5) * nz < (doneZ + 0.5) * nx);
                if (alongX) { cx += sx; doneX++; } else { cz += sz; doneZ++; }
                if (!IsWalkable(cx, cz)) lane.Add(cz * Width + cx);
            }
            if (JoinsTwoAreas(lane)) return false;
            foreach (int c in lane) walkable[c] = true;
            return true;
        }

        /// <summary>
        /// Makes every one of <paramref name="points"/> reachable (<see cref="OpenTo(double, double)"/>), in the order of their
        /// cells: a lane opened for one is a free cell for the next, so the order given would change the rows. Returns how many
        /// opened a cell.
        /// </summary>
        public int OpenTo(IEnumerable<(double x, double z)> points)
        {
            var cells = new SortedSet<int>();
            foreach (var (x, z) in points)
            {
                int ix = Cell(x, OriginX), iz = Cell(z, OriginZ);
                if (Inside(ix, iz)) cells.Add(iz * Width + ix);
            }
            int opened = 0;
            foreach (int c in cells) if (OpenTo(CenterX(c % Width), CenterZ(c / Width))) opened++;
            return opened;
        }

        // True when the free cells beside the lane (side to side: A* takes no diagonal step between blocked cells) do not all
        // belong to one free area.
        private bool JoinsTwoAreas(List<int> lane)
        {
            var inLane = new HashSet<int>(lane);
            var beside = new List<int>();
            foreach (int c in lane)
            {
                int ix = c % Width, iz = c / Width;
                foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    int x = ix + dx, z = iz + dz;
                    if (IsWalkable(x, z) && !inLane.Contains(z * Width + x)) beside.Add(z * Width + x);
                }
            }
            if (beside.Count <= 1) return false;
            var seen = new HashSet<int> { beside[0] };
            var queue = new Queue<int>();
            queue.Enqueue(beside[0]);
            while (queue.Count > 0)
            {
                int c = queue.Dequeue();
                int ix = c % Width, iz = c / Width;
                foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    int x = ix + dx, z = iz + dz, k = z * Width + x;
                    if (IsWalkable(x, z) && seen.Add(k)) queue.Enqueue(k);
                }
            }
            foreach (int c in beside) if (!seen.Contains(c)) return true;
            return false;
        }

        /// <summary>
        /// Shortest path between two free cells: A* on 8 neighbours (straight 1, diagonal √2; a diagonal step needs
        /// both orthogonal neighbours free — no corner cutting), then smoothed by line of sight. Cells from start to
        /// goal; null if unreachable.
        /// </summary>
        public List<(int x, int z)> FindPath(int sx, int sz, int gx, int gz)
        {
            if (!IsWalkable(sx, sz) || !IsWalkable(gx, gz)) return null;
            if (sx == gx && sz == gz) return new List<(int, int)> { (sx, sz) };
            int n = Width * Depth, start = sz * Width + sx, goal = gz * Width + gx;
            var g = new double[n];
            var from = new int[n];
            var closed = new bool[n];
            for (int i = 0; i < n; i++) { g[i] = double.PositiveInfinity; from[i] = -1; }
            g[start] = 0;
            var open = new MinHeap();
            open.Push(start, Heuristic(sx, sz, gx, gz));
            while (open.Count > 0)
            {
                int cur = open.Pop();
                if (closed[cur]) continue;
                if (cur == goal) break;
                closed[cur] = true;
                int cx = cur % Width, cz = cur / Width;
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dz == 0) continue;
                        int nx = cx + dx, nz = cz + dz;
                        if (!IsWalkable(nx, nz)) continue;
                        if (dx != 0 && dz != 0 && (!IsWalkable(cx + dx, cz) || !IsWalkable(cx, cz + dz))) continue;
                        int ni = nz * Width + nx;
                        if (closed[ni]) continue;
                        double cost = g[cur] + (dx != 0 && dz != 0 ? Math.Sqrt(2) : 1);
                        if (cost < g[ni])
                        {
                            g[ni] = cost; from[ni] = cur;
                            open.Push(ni, cost + Heuristic(nx, nz, gx, gz));
                        }
                    }
            }
            if (from[goal] < 0) return null;
            var path = new List<(int, int)>();
            for (int c = goal; c != -1; c = from[c]) path.Add((c % Width, c / Width));
            path.Reverse();
            return Smooth(path);
        }

        // Octile distance: admissible for 8 neighbours.
        private static double Heuristic(int ax, int az, int bx, int bz)
        {
            int dx = Math.Abs(ax - bx), dz = Math.Abs(az - bz);
            return Math.Max(dx, dz) + (Math.Sqrt(2) - 1) * Math.Min(dx, dz);
        }

        // Keeps a cell only when the straight line from the last kept one to the next would cross a blocked cell.
        private List<(int x, int z)> Smooth(List<(int x, int z)> path)
        {
            if (path.Count <= 2) return path;
            var result = new List<(int, int)> { path[0] };
            int anchor = 0;
            for (int i = 2; i < path.Count; i++)
                if (!LineOfSight(path[anchor].x, path[anchor].z, path[i].x, path[i].z))
                {
                    result.Add(path[i - 1]);
                    anchor = i - 1;
                }
            result.Add(path[path.Count - 1]);
            return result;
        }

        /// <summary>True when the segment between two cell centres crosses only free cells (sampled finely, and
        /// both cells beside every diagonal crossing free: no squeezing between two blocked corners).</summary>
        public bool LineOfSight(int ax, int az, int bx, int bz)
        {
            double x0 = ax + 0.5, z0 = az + 0.5, x1 = bx + 0.5, z1 = bz + 0.5;
            int steps = (int)Math.Ceiling(Math.Max(Math.Abs(x1 - x0), Math.Abs(z1 - z0)) * 4) + 1;
            int px = ax, pz = az;
            for (int s = 0; s <= steps; s++)
            {
                double t = (double)s / steps;
                int cx = (int)Math.Floor(x0 + (x1 - x0) * t), cz = (int)Math.Floor(z0 + (z1 - z0) * t);
                if (!IsWalkable(cx, cz)) return false;
                if (cx != px && cz != pz && (!IsWalkable(cx, pz) || !IsWalkable(px, cz))) return false;
                px = cx; pz = cz;
            }
            return true;
        }

        private sealed class MinHeap
        {
            private readonly List<(int item, double key)> h = new List<(int, double)>();
            public int Count => h.Count;

            public void Push(int item, double key)
            {
                h.Add((item, key));
                int i = h.Count - 1;
                while (i > 0)
                {
                    int p = (i - 1) / 2;
                    if (h[p].key <= h[i].key) break;
                    var t = h[p]; h[p] = h[i]; h[i] = t; i = p;
                }
            }

            public int Pop()
            {
                int top = h[0].item;
                h[0] = h[h.Count - 1];
                h.RemoveAt(h.Count - 1);
                int i = 0;
                while (true)
                {
                    int l = 2 * i + 1, r = l + 1, m = i;
                    if (l < h.Count && h[l].key < h[m].key) m = l;
                    if (r < h.Count && h[r].key < h[m].key) m = r;
                    if (m == i) break;
                    var t = h[m]; h[m] = h[i]; h[i] = t; i = m;
                }
                return top;
            }
        }
    }

    /// <summary>
    /// The footfall of a <see cref="WalkGrid"/>: per walker (a resource team, or the items that walk by themselves out of
    /// an element) and per footfall cell — a square of whole grid cells, about a metre by default: where people walk
    /// needs no finer —, the walks that crossed it and the time they spent in it since the run's start or the warm-up. A
    /// walk counts when it ends (as its distance does), all of it: each cell it crossed once, and its duration shared
    /// among them by the length of its path inside each. Only walks with model time reach it (a member's travel leg, an
    /// item's walk); it draws no random number and schedules nothing. The one source of the grid's footfall: the results
    /// read it (<c>RunResults.FootfallOf</c>), never a view.
    /// </summary>
    public sealed class WalkGridFootfall : IWarmupStatistics
    {
        /// <summary>The side of a footfall cell when the grid says nothing (m).</summary>
        public const double DefaultCellSize = 1.0;
        /// <summary>The kinds of walker: a resource team, the items walking out of an element.</summary>
        public const string Team = "team", Items = "items";

        /// <summary>What one walker walked on the grid.</summary>
        public sealed class Walker
        {
            /// <summary><see cref="Team"/> or <see cref="Items"/>, and the team's or the element's name.</summary>
            public string Kind, Name;
            /// <summary>Per footfall cell (index z · <see cref="WalkGridFootfall.Width"/> + x): the walks that crossed it
            /// and the time they spent in it.</summary>
            public int[] Passes;
            public double[] Time;
            /// <summary>Walks counted.</summary>
            public int Walks;
        }

        private readonly WalkGrid grid;
        private readonly List<Walker> walkers = new List<Walker>();
        private readonly Dictionary<(string, string), Walker> byKey = new Dictionary<(string, string), Walker>();
        private readonly Dictionary<int, double> lengthIn = new Dictionary<int, double>();   // one walk's cells, reused
        private double from;

        public WalkGridFootfall(WalkGrid grid, double cellSize)
        {
            this.grid = grid ?? throw new ArgumentNullException(nameof(grid));
            if (!(cellSize > 0)) throw new ArgumentException("cellSize must be > 0.", nameof(cellSize));
            Factor = Math.Max(1, (int)Math.Round(cellSize / grid.CellSize));
            Width = (grid.Width + Factor - 1) / Factor;
            Depth = (grid.Depth + Factor - 1) / Factor;
        }

        /// <summary>Grid cells along a footfall cell's side.</summary>
        public int Factor { get; }
        /// <summary>The side of a footfall cell (m).</summary>
        public double CellSize => grid.CellSize * Factor;
        /// <summary>Footfall cells along x / along z.</summary>
        public int Width { get; }
        public int Depth { get; }
        public double CenterX(int fx) => grid.OriginX + (fx + 0.5) * CellSize;
        public double CenterZ(int fz) => grid.OriginZ + (fz + 0.5) * CellSize;

        /// <summary>The model's time (set by the model when it starts; without one the counts start at 0).</summary>
        public Func<double> Clock { get; set; }
        /// <summary>The time the counts start at (the run's start or the warm-up).</summary>
        public double From => from;

        /// <summary>Who walked on the grid, in the order they first did.</summary>
        public IReadOnlyList<Walker> Walkers => walkers;

        /// <summary>The walker of that kind and name, or null when it never walked here.</summary>
        public Walker Of(string kind, string name) => byKey.TryGetValue((kind ?? "", name ?? ""), out var w) ? w : null;

        /// <summary>Counts one ended walk of a walker along <paramref name="path"/> (world points) that took
        /// <paramref name="duration"/>: a pass in each footfall cell it crossed, its time shared by the length inside
        /// each. The parts outside the grid are left out.</summary>
        public void Record(string kind, string name, IReadOnlyList<WayPoint> path, double duration)
        {
            if (path == null || path.Count == 0) return;
            kind = kind ?? ""; name = name ?? "";
            lengthIn.Clear();
            double total = CellsAlong(path, lengthIn);
            if (lengthIn.Count == 0) return;
            if (!byKey.TryGetValue((kind, name), out var w))
            {
                w = new Walker { Kind = kind, Name = name, Passes = new int[Width * Depth], Time = new double[Width * Depth] };
                byKey[(kind, name)] = w; walkers.Add(w);
            }
            bool timed = duration > 0 && !double.IsInfinity(duration) && !double.IsNaN(duration);
            foreach (var kv in lengthIn)
            {
                w.Passes[kv.Key]++;
                if (timed) w.Time[kv.Key] += total > 0 ? duration * kv.Value / total : duration / lengthIn.Count;
            }
            w.Walks++;
        }

        /// <summary>The footfall cells (z · <see cref="Width"/> + x) a path crosses with the length of the path inside
        /// each — every segment cut where it crosses a cell's side, exactly —; returns the path's length (inside the grid or
        /// not). A path of one point is in its cell with no length.</summary>
        public double CellsAlong(IReadOnlyList<WayPoint> path, IDictionary<int, double> into)
        {
            double size = CellSize;
            void Add(double x, double z, double length)
            {
                int ix = grid.Cell(x, grid.OriginX), iz = grid.Cell(z, grid.OriginZ);
                if (!grid.Inside(ix, iz)) return;
                int c = iz / Factor * Width + ix / Factor;
                into.TryGetValue(c, out double l);
                into[c] = l + length;
            }
            // where a segment from a (by d) crosses the cells' sides along one axis, as fractions of the segment
            void Cuts(double a, double d, double origin)
            {
                if (d == 0) return;
                double u0 = (a - origin) / size, u1 = (a + d - origin) / size;
                int first = (int)Math.Floor(Math.Min(u0, u1)) + 1, last = (int)Math.Ceiling(Math.Max(u0, u1)) - 1;
                for (int n = first; n <= last; n++)
                {
                    double t = (origin + n * size - a) / d;
                    if (t > 0 && t < 1) cuts.Add(t);
                }
            }
            if (path.Count == 1) Add(path[0].X, path[0].Z, 0);
            double total = 0;
            for (int i = 1; i < path.Count; i++)
            {
                double x0 = path[i - 1].X, z0 = path[i - 1].Z, dx = path[i].X - x0, dz = path[i].Z - z0;
                double length = Math.Sqrt(dx * dx + dz * dz);
                total += length;
                if (length == 0) { Add(x0, z0, 0); continue; }
                cuts.Clear();
                Cuts(x0, dx, grid.OriginX); Cuts(z0, dz, grid.OriginZ);
                cuts.Sort();
                double from = 0;
                for (int k = 0; k <= cuts.Count; k++)
                {
                    double to = k < cuts.Count ? cuts[k] : 1;
                    if (to > from) { double mid = (from + to) / 2; Add(x0 + dx * mid, z0 + dz * mid, length * (to - from)); }
                    from = to;
                }
            }
            return total;
        }
        private readonly List<double> cuts = new List<double>();

        /// <summary>Forgets the walks counted so far (the warm-up; a new run); the count starts now.</summary>
        public void ResetStatistics()
        {
            foreach (var w in walkers) { Array.Clear(w.Passes, 0, w.Passes.Length); Array.Clear(w.Time, 0, w.Time.Length); w.Walks = 0; }
            from = Clock?.Invoke() ?? 0;
        }
    }

    /// <summary>One footfall cell of a walk grid for one walker (<c>RunResults.Footfall</c>, the <c>footfall</c> table).</summary>
    public sealed class WalkGridCellStatistics
    {
        /// <summary>The walk grid's id; the walker's kind (<see cref="WalkGridFootfall.Team"/> /
        /// <see cref="WalkGridFootfall.Items"/>) and name (the team; the element its items walk out of).</summary>
        public string Grid, Kind, Walker;
        /// <summary>The footfall cell (x and z index) and its centre (world).</summary>
        public int X, Z;
        public double CenterX, CenterZ;
        /// <summary>The cell's side (m).</summary>
        public double CellSize;
        /// <summary>Walks that crossed the cell.</summary>
        public int Passes;
        /// <summary>The mean number of walkers in the cell over the observed period (the time walked in it over that
        /// period).</summary>
        public double OccupancyAvg;
    }

    /// <summary>
    /// One solid object seen from above, laid on a <see cref="WalkGrid"/>: the parts of its triangles between two heights
    /// (above the floor, below the walkers' heads) mark every cell they overlap, each cell grown by a clearance on all
    /// sides; <see cref="Apply"/> then blocks those cells and the pockets they close in — a machine drawn by its skin
    /// blocks its whole footprint — except a pocket that holds a cell someone must stand in (a room, a booth with its
    /// operator inside). What lies wholly below or above the band (floor markings, roofs, crane runways) blocks nothing,
    /// and a wall's door gap stays open. Pure geometry: the scene bake feeds it the models' meshes, a layout tool can feed
    /// it footprints.
    /// </summary>
    public sealed class WalkGridSolid
    {
        private readonly WalkGrid grid;
        private readonly double yLow, yHigh, half;
        private readonly HashSet<int> marked = new HashSet<int>();
        private int x0 = int.MaxValue, x1 = int.MinValue, z0 = int.MaxValue, z1 = int.MinValue;

        /// <param name="yLow">The band's bottom (world height; what lies wholly below it is floor).</param>
        /// <param name="yHigh">The band's top (what lies wholly above it is overhead).</param>
        /// <param name="clearance">Margin around the solid (m): a cell is marked when it, grown by this on every side,
        /// overlaps the solid.</param>
        public WalkGridSolid(WalkGrid grid, double yLow, double yHigh, double clearance)
        {
            this.grid = grid ?? throw new ArgumentNullException(nameof(grid));
            if (!(yHigh > yLow)) throw new ArgumentException("the band needs yHigh > yLow.");
            this.yLow = yLow; this.yHigh = yHigh;
            half = grid.CellSize * 0.5 + Math.Max(0, clearance);
        }

        /// <summary>Cells marked by the triangles so far (pockets not counted).</summary>
        public int MarkedCells => marked.Count;

        /// <summary>Adds one triangle (world coordinates; y = height).</summary>
        public void AddTriangle(double ax, double ay, double az, double bx, double by, double bz, double cx, double cy, double cz)
        {
            var poly = new List<(double x, double y, double z)> { (ax, ay, az), (bx, by, bz), (cx, cy, cz) };
            poly = ClipY(poly, yLow, true);
            if (poly.Count > 0) poly = ClipY(poly, yHigh, false);
            if (poly.Count == 0) return;

            double minX = double.MaxValue, maxX = double.MinValue, minZ = double.MaxValue, maxZ = double.MinValue;
            foreach (var p in poly)
            {
                minX = Math.Min(minX, p.x); maxX = Math.Max(maxX, p.x);
                minZ = Math.Min(minZ, p.z); maxZ = Math.Max(maxZ, p.z);
            }
            // the cells whose grown square can reach the polygon's box: centre within half of it
            double cs = grid.CellSize;
            int ix0 = Math.Max(0, (int)Math.Ceiling((minX - half - grid.OriginX) / cs - 0.5));
            int ix1 = Math.Min(grid.Width - 1, (int)Math.Floor((maxX + half - grid.OriginX) / cs - 0.5));
            int iz0 = Math.Max(0, (int)Math.Ceiling((minZ - half - grid.OriginZ) / cs - 0.5));
            int iz1 = Math.Min(grid.Depth - 1, (int)Math.Floor((maxZ + half - grid.OriginZ) / cs - 0.5));
            for (int iz = iz0; iz <= iz1; iz++)
                for (int ix = ix0; ix <= ix1; ix++)
                {
                    int key = iz * grid.Width + ix;
                    if (marked.Contains(key) || !Overlaps(poly, grid.CenterX(ix), grid.CenterZ(iz), half)) continue;
                    marked.Add(key);
                    x0 = Math.Min(x0, ix); x1 = Math.Max(x1, ix); z0 = Math.Min(z0, iz); z1 = Math.Max(z1, iz);
                }
        }

        /// <summary>Adds a box turned in space: its centre, its three half axes (each a vector) — e.g. a model whose mesh
        /// cannot be read.</summary>
        public void AddBox(double cx, double cy, double cz, double[] axisX, double[] axisY, double[] axisZ)
        {
            var c = new (double x, double y, double z)[8];
            for (int i = 0; i < 8; i++)
            {
                double u = (i & 1) == 0 ? -1 : 1, v = (i & 2) == 0 ? -1 : 1, w = (i & 4) == 0 ? -1 : 1;
                c[i] = (cx + u * axisX[0] + v * axisY[0] + w * axisZ[0],
                        cy + u * axisX[1] + v * axisY[1] + w * axisZ[1],
                        cz + u * axisX[2] + v * axisY[2] + w * axisZ[2]);
            }
            // the six faces, two triangles each (corner index bits: 1 = +x, 2 = +y, 4 = +z)
            int[] q = { 0, 1, 3, 2, 4, 5, 7, 6, 0, 1, 5, 4, 2, 3, 7, 6, 0, 2, 6, 4, 1, 3, 7, 5 };
            for (int f = 0; f < 24; f += 4)
            {
                Tri(c[q[f]], c[q[f + 1]], c[q[f + 2]]);
                Tri(c[q[f]], c[q[f + 2]], c[q[f + 3]]);
            }
        }

        private void Tri((double x, double y, double z) a, (double x, double y, double z) b, (double x, double y, double z) c)
            => AddTriangle(a.x, a.y, a.z, b.x, b.y, b.z, c.x, c.y, c.z);

        /// <summary>
        /// Blocks the marked cells and the pockets they close in (cells the solid surrounds, side to side), except a
        /// pocket holding one of <paramref name="keepOpen"/> (cell indices iz · Width + ix). Returns the cells it blocked
        /// that were free.
        /// </summary>
        public int Apply(ICollection<int> keepOpen = null)
        {
            if (marked.Count == 0) return 0;
            var solid = new HashSet<int>(marked);
            // the box around the marked cells and one more cell: what its border reaches is outside
            int bx0 = Math.Max(0, x0 - 1), bx1 = Math.Min(grid.Width - 1, x1 + 1);
            int bz0 = Math.Max(0, z0 - 1), bz1 = Math.Min(grid.Depth - 1, z1 + 1);
            var outside = new HashSet<int>();
            var queue = new Queue<int>();
            for (int iz = bz0; iz <= bz1; iz++)
                for (int ix = bx0; ix <= bx1; ix++)
                    // a side cut by the grid's edge seeds nothing: the edge closes the area, so a body standing across
                    // it is still solid inside
                    if ((ix == bx0 && x0 > 0) || (ix == bx1 && x1 < grid.Width - 1)
                        || (iz == bz0 && z0 > 0) || (iz == bz1 && z1 < grid.Depth - 1))
                        Seed(ix, iz, outside, queue);
            Flood(queue, outside, bx0, bx1, bz0, bz1);
            for (int iz = bz0; iz <= bz1; iz++)
                for (int ix = bx0; ix <= bx1; ix++)
                {
                    int key = iz * grid.Width + ix;
                    if (solid.Contains(key) || outside.Contains(key)) continue;
                    // a pocket: gathered, then solid unless someone must stand in it
                    var pocket = new HashSet<int>();
                    var q = new Queue<int>();
                    Seed(ix, iz, pocket, q);
                    Flood(q, pocket, bx0, bx1, bz0, bz1);
                    bool room = false;
                    if (keepOpen != null) foreach (int c in pocket) if (keepOpen.Contains(c)) { room = true; break; }
                    foreach (int c in pocket) { outside.Add(c); if (!room) solid.Add(c); }
                }
            int blocked = 0;
            foreach (int key in solid)
            {
                int ix = key % grid.Width, iz = key / grid.Width;
                if (grid.IsWalkable(ix, iz)) blocked++;
                grid.SetWalkable(ix, iz, false);
            }
            return blocked;

            void Seed(int ix, int iz, HashSet<int> seen, Queue<int> into)
            {
                int key = iz * grid.Width + ix;
                if (!marked.Contains(key) && seen.Add(key)) into.Enqueue(key);
            }

            void Flood(Queue<int> into, HashSet<int> seen, int ax0, int ax1, int az0, int az1)
            {
                while (into.Count > 0)
                {
                    int key = into.Dequeue();
                    int ix = key % grid.Width, iz = key / grid.Width;
                    if (ix > ax0) Seed(ix - 1, iz, seen, into);
                    if (ix < ax1) Seed(ix + 1, iz, seen, into);
                    if (iz > az0) Seed(ix, iz - 1, seen, into);
                    if (iz < az1) Seed(ix, iz + 1, seen, into);
                }
            }
        }

        // Sutherland–Hodgman against one horizontal plane: keeps y >= level (keepAbove) or y <= level.
        private static List<(double x, double y, double z)> ClipY(List<(double x, double y, double z)> poly, double level, bool keepAbove)
        {
            var result = new List<(double x, double y, double z)>(poly.Count + 2);
            for (int i = 0; i < poly.Count; i++)
            {
                var a = poly[i]; var b = poly[(i + 1) % poly.Count];
                bool ina = keepAbove ? a.y >= level : a.y <= level, inb = keepAbove ? b.y >= level : b.y <= level;
                if (ina) result.Add(a);
                if (ina != inb)
                {
                    double t = (level - a.y) / (b.y - a.y);
                    result.Add((a.x + (b.x - a.x) * t, level, a.z + (b.z - a.z) * t));
                }
            }
            return result;
        }

        // Separating axes between the polygon seen from above (convex) and the square of half side h at (cx, cz). Touching
        // counts as overlapping: a wall on a cell border closes both cells, so nothing slips through it.
        private static bool Overlaps(List<(double x, double y, double z)> poly, double cx, double cz, double h)
        {
            if (!Separates(poly, 1, 0, cx, cz, h) && !Separates(poly, 0, 1, cx, cz, h))
            {
                for (int i = 0; i < poly.Count; i++)
                {
                    var a = poly[i]; var b = poly[(i + 1) % poly.Count];
                    double nx = -(b.z - a.z), nz = b.x - a.x;
                    if (nx * nx + nz * nz < 1e-18) continue;
                    if (Separates(poly, nx, nz, cx, cz, h)) return false;
                }
                return true;
            }
            return false;
        }

        private static bool Separates(List<(double x, double y, double z)> poly, double nx, double nz, double cx, double cz, double h)
        {
            double min = double.MaxValue, max = double.MinValue;
            foreach (var p in poly)
            {
                double d = p.x * nx + p.z * nz;
                min = Math.Min(min, d); max = Math.Max(max, d);
            }
            double c = cx * nx + cz * nz, r = h * (Math.Abs(nx) + Math.Abs(nz));
            double eps = 1e-9 * (Math.Abs(nx) + Math.Abs(nz));
            return max < c - r - eps || min > c + r + eps;
        }
    }

    /// <summary>
    /// Travel over a <see cref="WalkGrid"/> (operators, forklifts moving freely around obstacles): the locations'
    /// coordinates (points of a <see cref="TransportNetwork"/>) are placed on the nearest free cell, the path is found
    /// by the grid's A*, its length ÷ speed is the time, and the leg carries the path's points for views — all on the grid's
    /// floor (<see cref="WalkGrid.Y"/>), a location's height ignored: a member never drives up to a rack level's point.
    /// Paths are cached per pair of locations for the run.
    /// </summary>
    public sealed class GridTravel : ITravelModel, ITravelTimes
    {
        private readonly Dictionary<string, (double length, WayPoint[] path)> cache = new Dictionary<string, (double, WayPoint[])>();

        public GridTravel(WalkGrid grid, TransportNetwork points, double speed)
        {
            Grid = grid ?? throw new ArgumentNullException(nameof(grid));
            Points = points ?? throw new ArgumentNullException(nameof(points));
            if (!(speed > 0)) throw new ArgumentException("speed must be > 0.", nameof(speed));
            Speed = speed;
        }

        public WalkGrid Grid { get; }
        public TransportNetwork Points { get; }
        public double Speed { get; }
        /// <summary>The speed while it carries something (0 = <see cref="Speed"/>).</summary>
        public double SpeedLoaded { get; set; }
        /// <summary>Who walks with it, for the grid's footfall: the kind (<see cref="WalkGridFootfall.Team"/> /
        /// <see cref="WalkGridFootfall.Items"/>) and the team's or the element's name.</summary>
        public string WalkerKind { get; set; } = WalkGridFootfall.Team;
        public string Walker { get; set; } = "";

        /// <summary>A walk of its walker ended along <paramref name="path"/> after <paramref name="duration"/>: the
        /// grid's footfall counts it.</summary>
        public void Walked(IReadOnlyList<WayPoint> path, double duration) => Grid.Footfall.Record(WalkerKind, Walker, path, duration);

        public double Distance(string from, string to) => from == to ? 0 : Path(from, to).length;

        /// <summary>The expected time of a move, without other traffic (NaN = unknown, +∞ = no way).</summary>
        public double TimeOf(string from, string to, bool loaded) => Distance(from, to) / (loaded && SpeedLoaded > 0 ? SpeedLoaded : Speed);

        public bool SameTimesAs(ITravelModel other)
            => ReferenceEquals(other, this)
               || (other is GridTravel g && g.Grid == Grid && g.Points == Points && g.Speed == Speed && g.SpeedLoaded == SpeedLoaded);

        public TravelPlan Plan(TaskExecutor executor, string from, string to)
        {
            var p = Path(from, to);
            if (double.IsPositiveInfinity(p.length))
                throw new InvalidOperationException($"'{executor?.Name}' cannot walk from '{from}' to '{to}': no free path on the walk grid.");
            return new TravelPlan { Route = new[] { from, to }, Distance = p.length, Duration = p.length / TravelSpeed.Of(executor, Speed, SpeedLoaded), Path = p.path };
        }

        private (double length, WayPoint[] path) Path(string from, string to)
        {
            string key = from + "\u0001" + to;
            if (cache.TryGetValue(key, out var hit)) return hit;
            var result = (double.PositiveInfinity, (WayPoint[])null);
            var a = Points.GetNode(from); var b = Points.GetNode(to);
            if (a != null && b != null
                && Grid.NearestWalkable(Grid.Cell(a.X, Grid.OriginX), Grid.Cell(a.Z, Grid.OriginZ), out int ax, out int az)
                && Grid.NearestWalkable(Grid.Cell(b.X, Grid.OriginX), Grid.Cell(b.Z, Grid.OriginZ), out int bx, out int bz))
            {
                var cells = Grid.FindPath(ax, az, bx, bz);
                if (cells != null)
                {
                    // on the grid's floor end to end: a location above it (a rack level's point) is reached by the
                    // member's lift, not by driving up to it
                    var pts = new List<WayPoint> { new WayPoint(a.X, Grid.Y, a.Z) };
                    for (int i = 1; i < cells.Count - 1; i++)
                        pts.Add(new WayPoint(Grid.CenterX(cells[i].x), Grid.Y, Grid.CenterZ(cells[i].z)));
                    pts.Add(new WayPoint(b.X, Grid.Y, b.Z));
                    double len = 0;
                    for (int i = 1; i < pts.Count; i++)
                    {
                        double dx = pts[i].X - pts[i - 1].X, dz = pts[i].Z - pts[i - 1].Z;
                        len += Math.Sqrt(dx * dx + dz * dz);
                    }
                    result = (len, pts.ToArray());
                }
            }
            cache[key] = result;
            return result;
        }
    }
}
