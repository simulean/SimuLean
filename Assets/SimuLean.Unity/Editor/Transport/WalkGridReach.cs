using System.Collections.Generic;
using System.Linq;
using SimuLean.Resources;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// What a walk grid cannot reach: the work places (an element's staff position and staff places), ways in / out and
    /// transport nodes inside its area that stand in a blocked cell or in a free area apart from the one its teams start
    /// in (with no team on it, its largest) — a room behind a wall without a passable door, a bay closed by a counter. The
    /// grid's inspector lists them; <c>simulean_validate</c> reports, as an error, each that belongs to an element a team
    /// travelling on that grid serves. Reads the baked rows (stale lists are baked again first).
    /// </summary>
    public static class WalkGridReach
    {
        /// <summary>A place people go: what it is, where, and the element it belongs to (none for a transport node).</summary>
        public sealed class Spot
        {
            public string What;
            public Vector3 At;
            public SElement Element;
            public string Name;
            public override string ToString() => string.Format(System.Globalization.CultureInfo.InvariantCulture,
                                                               "{0}'s {1} at [{2:0.##}, {3:0.##}]", Name, What, At.x, At.z);
        }

        /// <summary>The teams that travel on <paramref name="g"/> (<c>Travel = Grid</c> with this grid).</summary>
        public static List<UnityResourceTeam> TeamsOn(UnityWalkGrid g)
        {
            var list = new List<UnityResourceTeam>();
            if (g == null) return list;
            foreach (var t in UnityCompat.FindAll<UnityResourceTeam>())
                if (t.gameObject.scene == g.gameObject.scene && t.travel == TeamTravel.Grid
                    && t.walkGrid == g)
                    list.Add(t);
            return list;
        }

        /// <summary>The places of <paramref name="g"/>'s scene inside its area that it cannot reach.</summary>
        public static List<Spot> Unreachable(UnityWalkGrid g)
        {
            var list = new List<Spot>();
            // the rows as baked: a check reads, it never bakes
            if (g == null || g.rows == null || g.rows.Count == 0) return list;
            Vector3 origin = g.Origin;
            var grid = WalkGrid.FromRows(origin.x, origin.z, g.cellSize, g.rows, origin.y);
            int w = grid.Width, d = grid.Depth;
            var area = new int[w * d];
            var sizes = new List<int> { 0 };
            var queue = new Queue<int>();
            for (int i = 0; i < area.Length; i++)
            {
                if (area[i] != 0 || !grid.IsWalkable(i % w, i / w)) continue;
                int id = sizes.Count, size = 0;
                area[i] = id;
                queue.Enqueue(i);
                while (queue.Count > 0)
                {
                    int c = queue.Dequeue(), cx = c % w, cz = c / w;
                    size++;
                    for (int k = 0; k < 4; k++)
                    {
                        int nx = cx + (k == 0 ? 1 : k == 1 ? -1 : 0), nz = cz + (k == 2 ? 1 : k == 3 ? -1 : 0);
                        if (!grid.IsWalkable(nx, nz) || area[nz * w + nx] != 0) continue;
                        area[nz * w + nx] = id;
                        queue.Enqueue(nz * w + nx);
                    }
                }
                sizes.Add(size);
            }
            // where its teams start, else its largest free area
            var start = new HashSet<int>();
            foreach (var t in TeamsOn(g))
            {
                int a = AreaAt(grid, area, t.homeNode != null ? t.homeNode.transform.position : t.transform.position);
                if (a > 0) start.Add(a);
            }
            if (start.Count == 0 && sizes.Count > 1)
            {
                int best = 1;
                for (int i = 2; i < sizes.Count; i++) if (sizes[i] > sizes[best]) best = i;
                start.Add(best);
            }
            foreach (var s in Spots(g))
            {
                if (!grid.Inside(grid.Cell(s.At.x, grid.OriginX), grid.Cell(s.At.z, grid.OriginZ))) continue;
                int a = AreaAt(grid, area, s.At);
                if (a == 0 || !start.Contains(a)) list.Add(s);
            }
            return list;
        }

        /// <summary>The errors of <c>simulean_validate</c>: each place a grid cannot reach that belongs to an element a team
        /// on that grid serves (in <paramref name="root"/>'s subtree, or the active scene).</summary>
        public static IEnumerable<string> ProblemsIn(GameObject root)
        {
            var scene = root != null ? root.scene : EditorSceneManager.GetActiveScene();
            foreach (var g in UnityCompat.FindAll<UnityWalkGrid>())
            {
                if (g.gameObject.scene != scene) continue;
                var teams = TeamsOn(g);
                if (teams.Count == 0 || g.NeedsBake) continue;   // unbaked or stale rows: the run bakes them first
                var served = ServedBy(teams, scene);
                var closed = Unreachable(g).Where(s => s.Element != null && served.ContainsKey(s.Element)
                                                       && (root == null || s.Element.transform.IsChildOf(root.transform))).ToList();
                if (closed.Count == 0) continue;
                var (finer, left) = Finer(g, closed);
                foreach (var s in closed)
                    yield return $"Walk grid '{g.name}': {s} cannot be reached by {string.Join(", ", served[s.Element])}, which travel(s) on " +
                                 "this grid: " + (finer > 0f && !left.Contains(s)
                                     ? string.Format(System.Globalization.CultureInfo.InvariantCulture,
                                                     "its cells of {0:0.##} m are too coarse for the way there, cells of {1:0.##} m reach it — simulean_set " +
                                                     "object='{2}' key=cellSize value={1:0.##}, and bake again (simulean_invoke object='{2}' action=Bake).",
                                                     g.cellSize, finer, g.name)
                                     : "a wall without a passable door or an obstacle closes it — open it, or add the obstacle " +
                                       "to the grid's Exclude list, and bake again.");
            }
        }

        // the finer cells tried for a place that is closed, and how many a check bakes at most
        private static readonly float[] FinerCells = { 0.2f, 0.1f };
        private const int MostCells = 400000;

        // the cell size that opens most of the places closed (0 = none does) and those it leaves closed. The grid is baked with
        // it and put back as it was: nothing is changed.
        private static (float cell, HashSet<Spot> left) Finer(UnityWalkGrid g, List<Spot> closed)
        {
            float best = 0f;
            var left = new HashSet<Spot>(closed);
            if (g.source == UnityWalkGrid.BakeSource.NavMesh) return (best, left);
            var (cell, rows, with, from) = (g.cellSize, g.rows, g.bakedWith, g.bakedFrom);
            try
            {
                foreach (float c in FinerCells)
                {
                    if (left.Count == 0 || c > cell * 0.99f || g.size.x / c * (g.size.y / c) > MostCells) continue;
                    g.cellSize = c;
                    g.Bake();
                    var still = Unreachable(g);
                    var closedStill = new HashSet<Spot>(closed.Where(s => still.Exists(o => o.Element == s.Element && o.What == s.What && o.At == s.At)));
                    if (closedStill.Count < left.Count) (best, left) = (c, closedStill);
                }
            }
            finally { (g.cellSize, g.rows, g.bakedWith, g.bakedFrom) = (cell, rows, with, from); }
            return (best, left);
        }

        // the places people go: each element's work place, staff places and ways in / out; the transport nodes
        private static IEnumerable<Spot> Spots(UnityWalkGrid g)
        {
            var scene = g.gameObject.scene;
            foreach (var se in UnityCompat.FindAll<SElement>())
            {
                if (se.gameObject.scene != scene) continue;
                var places = ServicePlaces.Of(se);
                var staff = places.Of(PlaceRole.Staff);
                if (staff.Count == 0)
                    yield return new Spot { What = "work place", At = StationModel.StaffPosition(se, out _), Element = se, Name = se.name };
                foreach (var p in staff)
                    yield return new Spot { What = "staff place " + p.name, At = p.position, Element = se, Name = se.name };
                if (places.WayIn != null) yield return new Spot { What = "way in", At = places.WayIn.position, Element = se, Name = se.name };
                if (places.WayOut != null) yield return new Spot { What = "way out", At = places.WayOut.position, Element = se, Name = se.name };
            }
            foreach (var n in UnityCompat.FindAll<UnityTransportNode>())
                if (n.gameObject.scene == scene) yield return new Spot { What = "transport node", At = n.transform.position, Name = n.name };
        }

        // the free area of the free cell nearest to p within SceneWalkPaths.Reach cells (a place at a box's door, or inside
        // an element's margin, is reached from beside it — as a walk joins the grid); 0 when none
        private static int AreaAt(WalkGrid grid, int[] area, Vector3 p)
        {
            int cx = grid.Cell(p.x, grid.OriginX), cz = grid.Cell(p.z, grid.OriginZ);
            if (grid.IsWalkable(cx, cz)) return area[cz * grid.Width + cx];
            for (int r = 1; r <= SceneWalkPaths.Reach; r++)
            {
                int best = 0, bestD = int.MaxValue;
                for (int dz = -r; dz <= r; dz++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (System.Math.Max(System.Math.Abs(dx), System.Math.Abs(dz)) != r || !grid.IsWalkable(cx + dx, cz + dz)) continue;
                        int d = dx * dx + dz * dz;
                        if (d < bestD) { bestD = d; best = area[(cz + dz) * grid.Width + cx + dx]; }
                    }
                if (bestD < int.MaxValue) return best;
            }
            return 0;
        }

        // the elements whose fields name one of the teams
        private static Dictionary<SElement, List<string>> ServedBy(List<UnityResourceTeam> teams, UnityEngine.SceneManagement.Scene scene)
        {
            var set = new HashSet<UnityResourceTeam>(teams);
            var served = new Dictionary<SElement, List<string>>();
            foreach (var e in UnityCompat.FindAll<SElement>())
            {
                if (e.gameObject.scene != scene) continue;
                var p = new SerializedObject(e).GetIterator();
                while (p.Next(true))
                {
                    if (p.propertyType != SerializedPropertyType.ObjectReference || !(p.objectReferenceValue is UnityResourceTeam team)
                        || !set.Contains(team)) continue;
                    if (!served.TryGetValue(e, out var list)) served[e] = list = new List<string>();
                    if (!list.Contains(team.name)) list.Add(team.name);
                }
            }
            return served;
        }
    }
}
