using System.Collections.Generic;
using SimuLean.Resources;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The walk grid's way between two points of the scene, for the views: an item the model moves in no time (a
    /// connection without a walk) is drawn walking along the scene's walk grid, round the walls, instead of straight
    /// through them (<see cref="PersonAnimator"/>). Read only: the model's times are unchanged, and a scene without a
    /// baked grid keeps the straight line. The grids are read once and kept while they live (a re-bake reads its new rows).
    /// </summary>
    public static class SceneWalkPaths
    {
        private sealed class Known { public UnityWalkGrid Source; public List<string> Rows; public WalkGrid Grid; }

        private static readonly List<Known> grids = new List<Known>();
        private static float nextLook = float.NegativeInfinity;
        private static readonly List<(int x, int z)> none = new List<(int x, int z)>();

        /// <summary>The farthest a point may stand from a free cell (cells) and still be joined to the grid.</summary>
        public const int Reach = 3;

        /// <summary>Forgets the grids (a new scene, a test).</summary>
        public static void Forget() { grids.Clear(); nextLook = float.NegativeInfinity; }

        /// <summary>Adds to <paramref name="into"/> the corners of the grid's way from <paramref name="a"/> to
        /// <paramref name="b"/> (both ends left out), at <paramref name="y"/>. False, adding nothing, when no baked grid holds
        /// both points, either is far from a free cell, they share a cell or no way joins them.</summary>
        public static bool Corners(Vector3 a, Vector3 b, float y, List<Vector3> into)
        {
            var grid = GridFor(a, b);
            if (grid == null) return false;
            if (!Near(grid, a, out int ax, out int az) || !Near(grid, b, out int bx, out int bz)) return false;
            if (ax == bx && az == bz) return false;
            var cells = grid.FindPath(ax, az, bx, bz);
            if (cells == null || cells.Count < 3) return false;
            for (int i = 1; i < cells.Count - 1; i++)
                into.Add(new Vector3((float)(grid.OriginX + (cells[i].x + 0.5) * grid.CellSize), y,
                                     (float)(grid.OriginZ + (cells[i].z + 0.5) * grid.CellSize)));
            return true;
        }

        /// <summary>True when a baked walk grid holds <paramref name="p"/> and blocks its cell (a wall, a model).</summary>
        public static bool Blocked(Vector3 p)
        {
            var grid = GridFor(p, p);
            return grid != null && !grid.IsWalkable(grid.Cell(p.x, grid.OriginX), grid.Cell(p.z, grid.OriginZ));
        }

        /// <summary>True when a baked walk grid holds <paramref name="p"/>.</summary>
        public static bool Covers(Vector3 p) => GridFor(p, p) != null;

        private static WalkGrid GridFor(Vector3 a, Vector3 b)
        {
            // the scene's grids, looked up again at most once a second (one added, baked or removed since)
            bool lost = false;
            foreach (var k in grids) if (k.Source == null) lost = true;
            if (lost || Time.realtimeSinceStartup >= nextLook)
            {
                nextLook = Time.realtimeSinceStartup + 1f;
                var kept = new List<Known>(grids);
                grids.Clear();
                foreach (var g in UnityCompat.FindAll<UnityWalkGrid>())
                {
                    if (g.rows == null || g.rows.Count == 0) continue;
                    grids.Add(kept.Find(k => k.Source == g) ?? new Known { Source = g });
                }
            }
            foreach (var k in grids)
            {
                if (k.Source == null || k.Source.rows == null || k.Source.rows.Count == 0) continue;
                if (k.Grid == null || !ReferenceEquals(k.Rows, k.Source.rows))
                {
                    Vector3 o = k.Source.Origin;
                    k.Grid = WalkGrid.FromRows(o.x, o.z, k.Source.cellSize, k.Source.rows, o.y);
                    k.Rows = k.Source.rows;
                }
                var grid = k.Grid;
                if (grid.Inside(grid.Cell(a.x, grid.OriginX), grid.Cell(a.z, grid.OriginZ))
                    && grid.Inside(grid.Cell(b.x, grid.OriginX), grid.Cell(b.z, grid.OriginZ)))
                    return grid;
            }
            return null;
        }

        // the free cell nearest to p, within Reach cells
        private static bool Near(WalkGrid grid, Vector3 p, out int x, out int z)
        {
            int cx = grid.Cell(p.x, grid.OriginX), cz = grid.Cell(p.z, grid.OriginZ);
            x = cx; z = cz;
            if (grid.IsWalkable(cx, cz)) return true;
            for (int r = 1; r <= Reach; r++)
            {
                double best = double.MaxValue;
                for (int dz = -r; dz <= r; dz++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (System.Math.Max(System.Math.Abs(dx), System.Math.Abs(dz)) != r || !grid.IsWalkable(cx + dx, cz + dz)) continue;
                        double d = dx * dx + dz * dz;
                        if (d < best) { best = d; x = cx + dx; z = cz + dz; }
                    }
                if (best < double.MaxValue) return true;
            }
            return false;
        }
    }
}
