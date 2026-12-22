using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// A closed industrial hall assembled from the building kit's own components (§4.7.1): four
    /// <see cref="UnityModularWall"/>s run counter-clockwise on the kit's 2 m grid with their doors, a portal frame at most
    /// <see cref="Spec.Bay"/> apart along the long sides — two <see cref="UnitySteelColumn"/>s and an IPE roof beam
    /// (<see cref="UnityModularStrip"/>) across — and gable columns on the short sides. One builder for the
    /// <i>GameObject ▸ SimuLean ▸ Visuals ▸ Building ▸ Workshop with Crane</i> menu and the dressing of a scene (<c>simulean_place_model
    /// action=dress kits=building</c>): the kit draws, this only sizes and places its pieces. Editor only (the kit's pieces
    /// are loaded from the asset database).
    /// </summary>
    internal static class IndustrialHall
    {
        public enum Wall { South, East, North, West }

        /// <summary>A door in a wall: the first 2 m cell it takes (from the wall's start, counter-clockwise), sectional (2
        /// cells) or personnel (1 cell), the SimuLean sign over it.</summary>
        public struct Door
        {
            public Wall Wall;
            public int Cell;
            public bool Sectional;
            public bool Sign;
        }

        /// <summary>The hall: inside length along X and depth along Z (m; whole 2 m cells), panel rows above the plinth, the
        /// longest bay between frames, the crane rail's height carried by brackets on the side columns (0 = none), the doors.</summary>
        public sealed class Spec
        {
            public float Width = 24f, Depth = 18f;
            public int Rows = 7;
            public float Bay = 8f;
            public float CraneRail;
            public readonly List<Door> Doors = new List<Door>();
            /// <summary>The frames' places along X and the gable columns' along Z (local to the centre) when given; null =
            /// evenly spaced at most <see cref="Bay"/> apart (<see cref="ColumnLines"/>).</summary>
            public float[] Frames, Gables;
            /// <summary>Roof beams over the frames (default on): off for a hall seen from above (a demo's overview).</summary>
            public bool RoofBeams = true;

            /// <summary>Floor to the top of the walls' coping (m).</summary>
            public float WallHeight => UnityModularWall.PlinthHeight + Rows * UnityModularWall.RowHeight + UnityModularWall.CopingHeight;
            /// <summary>Floor to the columns' cap plates (m): the roof beams sit just under the coping.</summary>
            public float ColumnHeight => WallHeight - 0.58f;
            /// <summary>The wall's cells along a side.</summary>
            public int Cells(Wall w) => Mathf.Max(1, Mathf.RoundToInt((w == Wall.South || w == Wall.North ? Width : Depth) / UnityModularWall.Cell));
        }

        /// <summary>The column axis' distance (m) from the walls' inner face.</summary>
        public const float ColumnInset = 0.32f;

        /// <summary>The fewest and most panel rows of a wall.</summary>
        public const int MinRows = 3, MaxRows = 24;

        /// <summary>The panel rows for a wall at least <paramref name="height"/> m high (plinth and coping included).</summary>
        public static int RowsFor(float height)
            => Mathf.Clamp(Mathf.CeilToInt(height - UnityModularWall.PlinthHeight - UnityModularWall.CopingHeight - 1e-3f), MinRows, MaxRows);

        /// <summary>Where a wall starts (local to the hall's centre, on the floor), its direction and its length: the walls run
        /// counter-clockwise seen from above, each with its inside on its left.</summary>
        public static (Vector3 start, Vector3 dir, float length) Line(Spec spec, Wall wall)
        {
            float x0 = -spec.Width / 2f, z0 = -spec.Depth / 2f;
            switch (wall)
            {
                case Wall.South: return (new Vector3(x0, 0f, z0), Vector3.right, spec.Width);
                case Wall.East: return (new Vector3(-x0, 0f, z0), Vector3.forward, spec.Depth);
                case Wall.North: return (new Vector3(-x0, 0f, -z0), Vector3.left, spec.Width);
                default: return (new Vector3(x0, 0f, -z0), Vector3.back, spec.Depth);
            }
        }

        private static float Yaw(Wall wall) => wall == Wall.South ? 0f : wall == Wall.East ? -90f : wall == Wall.North ? 180f : 90f;

        /// <summary>The columns' places along X (side frames) and along Z (gable columns, the corners left out), local to
        /// the centre: evenly spaced, at most <see cref="Spec.Bay"/> apart.</summary>
        public static (float[] frames, float[] gables) ColumnLines(Spec spec)
        {
            if (spec.Frames != null && spec.Gables != null) return (spec.Frames, spec.Gables);
            float[] Spaced(float length, bool ends)
            {
                float run = Mathf.Max(0.1f, length - 2f * ColumnInset);
                int bays = Mathf.Max(1, Mathf.CeilToInt(run / Mathf.Max(1f, spec.Bay) - 1e-3f));
                var list = new List<float>();
                for (int i = ends ? 0 : 1; i <= (ends ? bays : bays - 1); i++) list.Add(-run / 2f + run * i / bays);
                return list.ToArray();
            }
            return (spec.Frames ?? Spaced(spec.Width, true), spec.Gables ?? Spaced(spec.Depth, false));
        }

        /// <summary>Where the columns stand along a wall (m from its start, counter-clockwise): the frames' columns on the
        /// long sides, the gable columns on the short ones (the corner frames on both). A door keeps clear of them.</summary>
        public static List<float> ColumnsAlong(Spec spec, Wall wall)
        {
            var (frames, gables) = ColumnLines(spec);
            float hw = spec.Width / 2f, hd = spec.Depth / 2f;
            var list = new List<float>();
            switch (wall)
            {
                case Wall.South: foreach (var x in frames) list.Add(x + hw); break;
                case Wall.North: foreach (var x in frames) list.Add(hw - x); break;
                case Wall.East: foreach (var z in gables) list.Add(z + hd); list.Add(ColumnInset); list.Add(spec.Depth - ColumnInset); break;
                default: foreach (var z in gables) list.Add(hd - z); list.Add(ColumnInset); list.Add(spec.Depth - ColumnInset); break;
            }
            list.Sort();
            return list;
        }

        /// <summary>
        /// Makes room for a door at <paramref name="cell"/> of <paramref name="wall"/>: the wall's columns that stand in it
        /// move just past its nearer edge (a frame with both its columns and its beam; a gable column with its twin on the
        /// other short wall), as a hall frames its doors. Refused — nothing changes — when a corner column stands in it, when
        /// a moved column would pass a neighbour or come within 1 m of it, or would stand in another door.
        /// </summary>
        public static bool MakeRoom(Spec spec, Wall wall, int cell, bool sectional)
        {
            if (spec.Frames == null || spec.Gables == null)
            {
                var (f, g) = ColumnLines(spec);
                spec.Frames = (float[])f.Clone();
                spec.Gables = (float[])g.Clone();
            }
            float lo = cell * UnityModularWall.Cell - DoorColumnClearance, hi = (cell + (sectional ? 2 : 1)) * UnityModularWall.Cell + DoorColumnClearance;
            bool longSide = wall == Wall.South || wall == Wall.North;
            float hw = spec.Width / 2f, hd = spec.Depth / 2f;
            float Along(float v) => wall == Wall.South ? v + hw : wall == Wall.North ? hw - v : wall == Wall.East ? v + hd : hd - v;
            float Back(float u) => wall == Wall.South ? u - hw : wall == Wall.North ? hw - u : wall == Wall.East ? u - hd : hd - u;
            var line = longSide ? spec.Frames : spec.Gables;
            var moved = (float[])line.Clone();
            for (int i = 0; i < line.Length; i++)
            {
                float u = Along(line[i]);
                if (u <= lo || u >= hi) continue;
                if (longSide && (i == 0 || i == line.Length - 1)) return false;   // a corner frame stays
                moved[i] = Back(u - lo < hi - u ? lo - 0.01f : hi + 0.01f);
            }
            // in order, a metre apart and clear of the corners
            float limit = (longSide ? hw : hd) - ColumnInset - 1f;
            for (int i = 0; i < moved.Length; i++)
            {
                if (!longSide && Mathf.Abs(moved[i]) > limit) return false;
                if (i > 0 && moved[i] - moved[i - 1] < 1f) return false;
            }
            var keep = line;
            if (longSide) spec.Frames = moved; else spec.Gables = moved;
            if (spec.Doors.All(d => DoorClear(spec, d.Wall, d.Cell, d.Sectional))) return true;
            if (longSide) spec.Frames = keep; else spec.Gables = keep;
            return false;
        }

        /// <summary>The half width (m) a door keeps clear round a column's axis: the HEB flange and a hand's breadth.</summary>
        public const float DoorColumnClearance = 0.3f;

        /// <summary>Whether a door starting at <paramref name="cell"/> stands clear of the wall's columns.</summary>
        public static bool DoorClear(Spec spec, Wall wall, int cell, bool sectional)
        {
            float a = cell * UnityModularWall.Cell, b = (cell + (sectional ? 2 : 1)) * UnityModularWall.Cell;
            return ColumnsAlong(spec, wall).All(c => c < a - DoorColumnClearance || c > b + DoorColumnClearance);
        }

        /// <summary>Builds the hall under <paramref name="root"/> (its local origin = the hall's centre on the floor) and
        /// answers how many columns and roof beams it has.</summary>
        public static (int columns, int beams) Build(GameObject root, Spec spec)
        {
            foreach (Wall w in new[] { Wall.South, Wall.East, Wall.North, Wall.West })
            {
                var (start, _, length) = Line(spec, w);
                var wall = Child<UnityModularWall>(root, "Wall_" + w, start, Yaw(w));
                wall.length = length;
                wall.rows = spec.Rows;
                wall.windowRows = spec.Rows >= 3 ? new List<int> { spec.Rows - 2 } : new List<int>();
                wall.darkRows = spec.Rows >= 2 ? new List<int> { spec.Rows - 1 } : new List<int>();
                foreach (var d in spec.Doors)
                    if (d.Wall == w)
                        wall.openings.Add(new UnityModularWall.Opening
                        {
                            type = d.Sectional ? UnityModularWall.OpeningType.SectionalDoor : UnityModularWall.OpeningType.PersonnelDoor,
                            cell = d.Cell, sign = d.Sign,
                        });
                wall.Rebuild();
            }

            float colH = spec.ColumnHeight, zs = -spec.Depth / 2f + ColumnInset;
            bool crane = spec.CraneRail > 0f;
            var (frames, gables) = ColumnLines(spec);
            int columns = 0;
            for (int i = 0; i < frames.Length; i++)
            {
                Column(root, $"Column_S{i}", new Vector3(frames[i], 0f, zs), 0f, colH, spec.CraneRail, crane);
                Column(root, $"Column_N{i}", new Vector3(frames[i], 0f, -zs), 180f, colH, spec.CraneRail, crane);
                columns += 2;
                if (!spec.RoofBeams) continue;
                var beam = Child<UnityModularStrip>(root, $"Beam_{i}", new Vector3(frames[i], colH + 0.40f, zs - 0.15f), 0f);
                beam.length = spec.Depth - 2f * ColumnInset + 0.30f;
                beam.segment = ModularKit.Load(ModularKit.BuildingKit, "Beam_Segment");
                beam.cap = ModularKit.Load(ModularKit.BuildingKit, "Beam_End");
                beam.Rebuild();
            }
            float xg = spec.Width / 2f - ColumnInset;
            foreach (int sx in new[] { 1, -1 })
                for (int j = 0; j < gables.Length; j++)
                {
                    float z = gables[j];
                    // two gable columns a side are N and S (the workshop's names); more are numbered too
                    string tag = (sx > 0 ? "E" : "W") + (z > 0 ? "N" : "S") + (gables.Length > 2 ? j.ToString() : "");
                    Column(root, $"Column_Gable{tag}", new Vector3(sx * xg, 0f, z), sx > 0 ? -90f : 90f, colH, spec.CraneRail, false);
                    columns++;
                }
            return (columns, frames.Length);
        }

        private static T Child<T>(GameObject root, string name, Vector3 pos, float yaw) where T : ModularAssetBehaviour
        {
            var go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            return go.AddComponent<T>();         // builds once with defaults; the caller rebuilds after configuring
        }

        private static void Column(GameObject root, string name, Vector3 pos, float yaw, float h, float rail, bool bracket)
        {
            var c = Child<UnitySteelColumn>(root, name, pos, yaw);
            c.height = h;
            c.bracket = bracket;
            c.guard = bracket;
            if (rail > 0f) c.railHeight = rail;
            c.Rebuild();
        }
    }
}
