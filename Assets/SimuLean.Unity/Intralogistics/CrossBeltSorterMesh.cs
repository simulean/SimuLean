using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SimuLean.Unity
{
    /// <summary>
    /// The generated look of a cross-belt sorter: its deck (side rails and the track under the carriers, swept along a
    /// <see cref="SorterLoop"/>, on legs), one carrier of each kind (<see cref="SorterCarrier"/>) and a chute. Two sub-meshes each: 0 the frame, 1 the track, the belt or the
    /// sheet.
    /// </summary>
    public static class CrossBeltSorterMesh
    {
        /// <summary>From the edge of the carriers' belt to the outside of the side rail (m).</summary>
        public const float RailOffset = 0.09f;
        /// <summary>How far the rails stand below the floor of tilting trays, so that a tray clears them as it tips (m).</summary>
        public const float TrayRise = 0.2f;
        private const float TrayDepth = 0.03f;
        private const float RailWidth = 0.05f, RailDepth = 0.24f, LegSize = 0.08f, LegSpacing = 2.4f, TurnStep = 5f;

        /// <summary>The deck of <paramref name="loop"/>: the carriers' belts at <paramref name="deckHeight"/>,
        /// <paramref name="beltWidth"/> across.</summary>
        public static Mesh Deck(SorterLoop loop, float deckHeight, float beltWidth)
        {
            var frame = new Builder();
            var track = new Builder();
            var line = Samples(loop);
            float half = beltWidth / 2f, bottom = Mathf.Max(0.05f, deckHeight - RailDepth);
            frame.Sweep(line, half + RailOffset - RailWidth, half + RailOffset, bottom, deckHeight + 0.01f);
            frame.Sweep(line, -half - RailOffset, -half - RailOffset + RailWidth, bottom, deckHeight + 0.01f);
            track.Sweep(line, -half - RailOffset + RailWidth, half + RailOffset - RailWidth, bottom, bottom + 0.03f);
            int legs = Mathf.Max(4, Mathf.RoundToInt(loop.Length / LegSpacing));
            float across = half + RailOffset - LegSize / 2f;
            for (int i = 0; i < legs; i++)
            {
                Vector3 p = loop.At(loop.Length * i / legs, out Vector3 dir), side = SorterLoop.Outwards(dir);
                frame.Box(p + side * across + Vector3.up * (bottom / 2f), dir, new Vector3(LegSize, bottom, LegSize));
                frame.Box(p - side * across + Vector3.up * (bottom / 2f), dir, new Vector3(LegSize, bottom, LegSize));
                frame.Box(p + Vector3.up * (bottom - LegSize / 2f), dir, new Vector3(2f * across, LegSize, LegSize));
            }
            return Combine("SorterDeck", frame, track);
        }

        /// <summary>What carries a tilting tray: a trolley on the track, a post and the hinge. Its origin as the tray's.</summary>
        public static Mesh TrayTrolley(float pitch, float beltWidth)
        {
            var body = new Builder();
            var hinge = new Builder();
            float foot = -TrayRise - 0.14f;
            body.Box(new Vector3(0f, foot, 0f), Vector3.forward, new Vector3(beltWidth * 0.7f, 0.10f, pitch * 0.6f));
            body.Box(new Vector3(0f, (foot - TrayDepth) / 2f, 0f), Vector3.forward, new Vector3(beltWidth * 0.16f, -foot - TrayDepth, pitch * 0.2f));
            hinge.Box(new Vector3(0f, -TrayDepth - 0.03f, 0f), Vector3.forward, new Vector3(0.07f, 0.06f, pitch * 0.62f));
            return Combine("SorterTrayTrolley", body, hinge);
        }

        /// <summary>A tilting tray: its origin at the centre of its floor's top, travelling along +Z; low at the sides an item slides
        /// off, higher at the front and the back.</summary>
        public static Mesh Tray(float pitch, float beltWidth)
        {
            const float wall = 0.03f, end = 0.07f, lip = 0.02f;
            var rim = new Builder();
            var floor = new Builder();
            float length = pitch * 0.9f, half = beltWidth / 2f;
            floor.Box(new Vector3(0f, -TrayDepth / 2f, 0f), Vector3.forward, new Vector3(beltWidth - 2f * wall, TrayDepth, length - 2f * wall));
            foreach (float z in new[] { -1f, 1f })
                rim.Box(new Vector3(0f, (end - TrayDepth) / 2f, z * (length - wall) / 2f), Vector3.forward, new Vector3(beltWidth, end + TrayDepth, wall));
            foreach (float x in new[] { -1f, 1f })
                rim.Box(new Vector3(x * (half - wall / 2f), (lip - TrayDepth) / 2f, 0f), Vector3.forward, new Vector3(wall, lip + TrayDepth, length - 2f * wall));
            return Combine("SorterTray", rim, floor);
        }

        /// <summary>A flat plate, next to the ones before and after it (a carousel): its origin at the centre of its top.</summary>
        public static Mesh Plate(float pitch, float beltWidth)
        {
            var body = new Builder();
            var plate = new Builder();
            body.Box(new Vector3(0f, -0.10f, 0f), Vector3.forward, new Vector3(beltWidth * 0.5f, 0.12f, pitch * 0.4f));
            plate.Box(new Vector3(0f, -0.02f, 0f), Vector3.forward, new Vector3(beltWidth + 0.02f, 0.04f, pitch * 0.97f));
            return Combine("SorterPlate", body, plate);
        }

        /// <summary>One carrier with a cross belt: its origin at the centre of its belt's top, travelling along +Z.</summary>
        public static Mesh Carrier(float pitch, float beltWidth)
        {
            var body = new Builder();
            var belt = new Builder();
            body.Box(new Vector3(0f, -0.10f, 0f), Vector3.forward, new Vector3(beltWidth * 0.7f, 0.10f, pitch * 0.5f));
            body.Box(new Vector3(beltWidth * 0.48f, -0.025f, 0f), Vector3.forward, new Vector3(beltWidth * 0.04f, 0.06f, pitch * 0.86f));
            body.Box(new Vector3(-beltWidth * 0.48f, -0.025f, 0f), Vector3.forward, new Vector3(beltWidth * 0.04f, 0.06f, pitch * 0.86f));
            belt.Box(new Vector3(0f, -0.025f, 0f), Vector3.forward, new Vector3(beltWidth * 0.92f, 0.05f, pitch * 0.86f));
            return Combine("SorterCarrier", body, belt);
        }

        /// <summary>A chute: its sheet from <paramref name="topHeight"/> at the origin down to <paramref name="footHeight"/>,
        /// <paramref name="run"/> metres along +Z on the floor, between two side walls, on two pairs of legs.</summary>
        public static Mesh Chute(float width, float topHeight, float footHeight, float run)
        {
            const float sheetDepth = 0.02f, wall = 0.02f, wallHeight = 0.14f, leg = 0.05f;
            var frame = new Builder();
            var sheet = new Builder();
            float half = width / 2f;
            Vector3 top = Vector3.up * topHeight, foot = Vector3.up * footHeight + Vector3.forward * run;
            sheet.Beam(top, foot, -half + wall, half - wall, -sheetDepth, 0f);
            foreach (float x in new[] { -half, half - wall }) frame.Beam(top, foot, x, x + wall, -0.06f, wallHeight);
            foreach (float share in new[] { 0.3f, 0.9f })
            {
                Vector3 at = Vector3.Lerp(top, foot, share);
                float height = at.y - sheetDepth;
                Vector3 floor = new Vector3(0f, 0f, at.z);
                foreach (float side in new[] { -1f, 1f })
                    frame.Box(floor + Vector3.right * (side * (half - leg / 2f)) + Vector3.up * (height / 2f), Vector3.forward, new Vector3(leg, height, leg));
                frame.Box(floor + Vector3.up * (height - leg), Vector3.forward, new Vector3(width - 2f * leg, leg, leg));
            }
            return Combine("SorterChute", frame, sheet);
        }

        // the loop as points with their direction: the straights' ends and the turns in small steps, the first one not repeated
        private static List<(Vector3 point, Vector3 dir)> Samples(SorterLoop loop)
        {
            var line = new List<(Vector3, Vector3)>();
            int steps = Mathf.CeilToInt(180f / TurnStep);
            foreach (float from in new[] { loop.Straight, 2f * loop.Straight + loop.HalfTurn })
                for (int i = 0; i <= steps; i++)
                {
                    Vector3 p = loop.At(Mathf.Min(from + loop.HalfTurn * i / steps, loop.Length - 1e-4f), out Vector3 dir);
                    line.Add((p, dir));
                }
            return line;
        }

        private static Mesh Combine(string name, Builder a, Builder b)
        {
            var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            var v = new List<Vector3>(a.V); v.AddRange(b.V);
            var n = new List<Vector3>(a.N); n.AddRange(b.N);
            var uv = new List<Vector2>(a.Uv); uv.AddRange(b.Uv);
            mesh.SetVertices(v);
            mesh.SetNormals(n);
            mesh.SetUVs(0, uv);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(a.T, 0);
            mesh.SetTriangles(b.T.ConvertAll(i => i + a.V.Count), 1);
            mesh.RecalculateBounds();
            return mesh;
        }

        private sealed class Builder
        {
            public readonly List<Vector3> V = new List<Vector3>(), N = new List<Vector3>();
            public readonly List<Vector2> Uv = new List<Vector2>();
            public readonly List<int> T = new List<int>();

            // a quad facing `normal`, whatever the order its corners go round
            private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb)
            {
                int i = V.Count;
                V.Add(a); V.Add(b); V.Add(c); V.Add(d);
                N.Add(na); N.Add(nb); N.Add(nb); N.Add(na);
                float along = Vector3.Distance(a, b), up = Vector3.Distance(a, d);
                Uv.Add(Vector2.zero); Uv.Add(new Vector2(along, 0f)); Uv.Add(new Vector2(along, up)); Uv.Add(new Vector2(0f, up));
                bool front = Vector3.Dot(Vector3.Cross(b - a, c - a), na) > 0f;
                T.AddRange(front ? new[] { i, i + 1, i + 2, i, i + 2, i + 3 } : new[] { i, i + 2, i + 1, i, i + 3, i + 2 });
            }

            /// <summary>A rectangle (across <paramref name="x0"/>…<paramref name="x1"/> to the right of the travel, up
            /// <paramref name="y0"/>…<paramref name="y1"/>) swept round the closed line.</summary>
            public void Sweep(List<(Vector3 point, Vector3 dir)> line, float x0, float x1, float y0, float y1)
            {
                for (int k = 0; k < line.Count; k++)
                {
                    var (p, dp) = line[k];
                    var (q, dq) = line[(k + 1) % line.Count];
                    Vector3 sp = SorterLoop.Outwards(dp), sq = SorterLoop.Outwards(dq);
                    Vector3 Corner(Vector3 at, Vector3 side, float x, float y) => at + side * x + Vector3.up * y;
                    Quad(Corner(p, sp, x0, y1), Corner(q, sq, x0, y1), Corner(q, sq, x1, y1), Corner(p, sp, x1, y1), Vector3.up, Vector3.up);
                    Quad(Corner(p, sp, x0, y0), Corner(q, sq, x0, y0), Corner(q, sq, x1, y0), Corner(p, sp, x1, y0), Vector3.down, Vector3.down);
                    Quad(Corner(p, sp, x1, y0), Corner(q, sq, x1, y0), Corner(q, sq, x1, y1), Corner(p, sp, x1, y1), sp, sq);
                    Quad(Corner(p, sp, x0, y0), Corner(q, sq, x0, y0), Corner(q, sq, x0, y1), Corner(p, sp, x0, y1), -sp, -sq);
                }
            }

            /// <summary>A rectangle (as in <see cref="Sweep"/>, its heights from the line) from <paramref name="a"/> to
            /// <paramref name="b"/>, closed at both ends.</summary>
            public void Beam(Vector3 a, Vector3 b, float x0, float x1, float y0, float y1)
            {
                Vector3 dir = (b - a).normalized, side = Vector3.Cross(Vector3.up, dir).normalized, up = Vector3.Cross(dir, side);
                Vector3 At(Vector3 p, float x, float y) => p + side * x + Vector3.up * y;
                Quad(At(a, x0, y1), At(b, x0, y1), At(b, x1, y1), At(a, x1, y1), up, up);
                Quad(At(a, x0, y0), At(b, x0, y0), At(b, x1, y0), At(a, x1, y0), -up, -up);
                Quad(At(a, x1, y0), At(b, x1, y0), At(b, x1, y1), At(a, x1, y1), side, side);
                Quad(At(a, x0, y0), At(b, x0, y0), At(b, x0, y1), At(a, x0, y1), -side, -side);
                Quad(At(a, x0, y0), At(a, x1, y0), At(a, x1, y1), At(a, x0, y1), -dir, -dir);
                Quad(At(b, x0, y0), At(b, x1, y0), At(b, x1, y1), At(b, x0, y1), dir, dir);
            }

            /// <summary>A box of <paramref name="size"/> centred at <paramref name="c"/>, its z along <paramref name="forward"/>.</summary>
            public void Box(Vector3 c, Vector3 forward, Vector3 size)
            {
                Vector3 z = forward.normalized * (size.z / 2f), y = Vector3.up * (size.y / 2f), x = Vector3.Cross(Vector3.up, forward).normalized * (size.x / 2f);
                void Face(Vector3 n, Vector3 u, Vector3 w) => Quad(c + n - u - w, c + n + u - w, c + n + u + w, c + n - u + w, n.normalized, n.normalized);
                Face(x, z, y); Face(-x, z, y); Face(y, x, z); Face(-y, x, z); Face(z, x, y); Face(-z, x, y);
            }
        }
    }
}
