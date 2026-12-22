using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The screen and floor geometry of the <see cref="SimuLeanPlaceTool"/>, kept free of editor state so it can be tested:
    /// the turn ring sized in pixels round the selection's projected footprint, what the cursor is over (the ring's band,
    /// a knob, inside the ring), the click-versus-drag threshold, and the align / distribute layouts.
    /// <para>A projection is a function from a world point to (GUI x, GUI y, depth); a depth of zero or less is behind the
    /// camera.</para>
    /// </summary>
    public static class PlaceToolGeometry
    {
        /// <summary>Gap, in pixels, between the selection's projected footprint and the ring.</summary>
        public const float RingMarginPx = 28f;
        /// <summary>Half-width, in pixels, of the band round the ring that turns.</summary>
        public const float RingBandPx = 7f;
        /// <summary>Radius, in pixels, within which a knob is grabbed.</summary>
        public const float KnobHitPx = 10f;
        /// <summary>A selection smaller than this on screen (pixels across) shows no ring.</summary>
        public const float MinFootprintPx = 12f;
        /// <summary>A press that moves less than this (pixels) before release is a click, not a drag.</summary>
        public const float DragThresholdPx = 4f;
        /// <summary>Points the ring is sampled with, on screen.</summary>
        public const int RingSamples = 48;

        /// <summary>What the cursor is over, as far as the ring is concerned.</summary>
        public enum RingHit { Outside, Inside, Band, Knob }

        /// <summary>True when the press at <paramref name="down"/> has become a drag at <paramref name="now"/>.</summary>
        public static bool IsDrag(Vector2 down, Vector2 now, float threshold = DragThresholdPx)
            => (now - down).sqrMagnitude >= threshold * threshold;

        /// <summary>The four corners of <paramref name="bounds"/>' horizontal footprint at height <paramref name="y"/>.</summary>
        public static Vector3[] FootprintCorners(Bounds bounds, float y)
        {
            Vector3 c = bounds.center, e = bounds.extents;
            return new[]
            {
                new Vector3(c.x - e.x, y, c.z - e.z), new Vector3(c.x + e.x, y, c.z - e.z),
                new Vector3(c.x + e.x, y, c.z + e.z), new Vector3(c.x - e.x, y, c.z + e.z),
            };
        }

        /// <summary>Projects <paramref name="world"/> points; null when any of them is behind the camera.</summary>
        public static Vector2[] Project(IList<Vector3> world, Func<Vector3, Vector3> project)
        {
            var result = new Vector2[world.Count];
            for (int i = 0; i < world.Count; i++)
            {
                Vector3 p = project(world[i]);
                if (p.z <= 0f) return null;
                result[i] = new Vector2(p.x, p.y);
            }
            return result;
        }

        /// <summary>The horizontal circle of <paramref name="radius"/> about <paramref name="pivot"/>, on screen (null when
        /// part of it is behind the camera).</summary>
        public static Vector2[] ProjectRing(Vector3 pivot, float radius, Func<Vector3, Vector3> project, int samples = RingSamples)
        {
            var world = new Vector3[samples];
            for (int i = 0; i < samples; i++)
            {
                float a = 2f * Mathf.PI * i / samples;
                world[i] = pivot + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * radius;
            }
            return Project(world, project);
        }

        /// <summary>The four knob positions on the ring (world): north (+Z), east (+X), south, west.</summary>
        public static Vector3[] KnobPositions(Vector3 pivot, float radius) => new[]
        {
            pivot + Vector3.forward * radius, pivot + Vector3.right * radius,
            pivot + Vector3.back * radius, pivot + Vector3.left * radius,
        };

        /// <summary>The largest distance between two of <paramref name="points"/> (their size across on screen).</summary>
        public static float Extent(IList<Vector2> points)
        {
            float max = 0f;
            for (int i = 0; i < points.Count; i++)
                for (int j = i + 1; j < points.Count; j++)
                    max = Mathf.Max(max, (points[i] - points[j]).sqrMagnitude);
            return Mathf.Sqrt(max);
        }

        /// <summary>
        /// The world radius of the turn ring about <paramref name="pivot"/>: the smallest one whose every point on screen is
        /// at least <paramref name="marginPx"/> outside the projected <paramref name="footprint"/> (a polygon of world
        /// points). Sized in pixels, so the ring never covers the object however far the camera is; -1 when no ring fits —
        /// the footprint is tiny on screen (under <see cref="MinFootprintPx"/>), seen edge-on, or the ring would run behind
        /// the camera — and the tool shows none (turning stays in the context menu).
        /// </summary>
        public static float RingRadius(Vector3 pivot, IList<Vector3> footprint, Func<Vector3, Vector3> project,
                                       float marginPx = RingMarginPx)
        {
            Vector2[] screen = Project(footprint, project);
            if (screen == null || Extent(screen) < MinFootprintPx) return -1f;
            Vector2[] hull = ConvexHull(screen);

            float start = 0f;
            foreach (Vector3 c in footprint)
                start = Mathf.Max(start, new Vector2(c.x - pivot.x, c.z - pivot.z).magnitude);
            start = Mathf.Max(start, 1e-3f);

            bool Clear(float r)
            {
                Vector2[] ring = ProjectRing(pivot, r, project);
                if (ring == null) return false;
                foreach (Vector2 p in ring)
                    if (InsidePolygon(p, hull) || DistanceToPolygon(p, hull) < marginPx) return false;
                return true;
            }

            float lo = start, hi = start;
            int doublings = 0;
            while (!Clear(hi))
            {
                if (++doublings > 24) return -1f;
                lo = hi;
                hi *= 2f;
            }
            if (hi == start) return hi;
            for (int i = 0; i < 12; i++)
            {
                float mid = 0.5f * (lo + hi);
                if (Clear(mid)) hi = mid; else lo = mid;
            }
            return hi;
        }

        /// <summary>
        /// What <paramref name="mouse"/> is over: a knob (within <paramref name="knobPx"/> of one), the ring's band (within
        /// <paramref name="bandPx"/> of the closed <paramref name="ring"/>), inside the ring, or outside it.
        /// </summary>
        public static RingHit HitRing(Vector2 mouse, Vector2[] ring, IList<Vector2> knobs,
                                      float bandPx = RingBandPx, float knobPx = KnobHitPx)
        {
            if (ring == null || ring.Length < 3) return RingHit.Outside;
            if (knobs != null)
                foreach (Vector2 k in knobs)
                    if ((mouse - k).sqrMagnitude <= knobPx * knobPx) return RingHit.Knob;
            if (DistanceToPolygon(mouse, ring) <= bandPx) return RingHit.Band;
            return InsidePolygon(mouse, ring) ? RingHit.Inside : RingHit.Outside;
        }

        /// <summary>Distance from <paramref name="p"/> to the closed polygon <paramref name="poly"/>'s outline.</summary>
        public static float DistanceToPolygon(Vector2 p, IList<Vector2> poly)
        {
            if (poly.Count == 1) return (p - poly[0]).magnitude;
            float best = float.MaxValue;
            for (int i = 0; i < poly.Count; i++)
                best = Mathf.Min(best, DistanceToSegment(p, poly[i], poly[(i + 1) % poly.Count]));
            return best;
        }

        private static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float len2 = ab.sqrMagnitude;
            float t = len2 < 1e-12f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2);
            return (p - (a + t * ab)).magnitude;
        }

        /// <summary>True when <paramref name="p"/> is strictly inside the closed polygon <paramref name="poly"/> (even-odd).</summary>
        public static bool InsidePolygon(Vector2 p, IList<Vector2> poly)
        {
            bool inside = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                Vector2 a = poly[i], b = poly[j];
                if ((a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
            }
            return inside;
        }

        /// <summary>The convex hull of <paramref name="points"/> (monotone chain), counter-clockwise in a y-up frame.</summary>
        public static Vector2[] ConvexHull(IList<Vector2> points)
        {
            var pts = new List<Vector2>(points);
            pts.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
            if (pts.Count < 3) return pts.ToArray();
            var hull = new Vector2[2 * pts.Count];
            int k = 0;
            for (int i = 0; i < pts.Count; i++)
            {
                while (k >= 2 && Cross(hull[k - 2], hull[k - 1], pts[i]) <= 0f) k--;
                hull[k++] = pts[i];
            }
            for (int i = pts.Count - 2, t = k + 1; i >= 0; i--)
            {
                while (k >= t && Cross(hull[k - 2], hull[k - 1], pts[i]) <= 0f) k--;
                hull[k++] = pts[i];
            }
            Array.Resize(ref hull, Mathf.Max(1, k - 1));
            return hull;
        }

        private static float Cross(Vector2 o, Vector2 a, Vector2 b) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);

        /// <summary>Compass bearing (degrees, clockwise from +Z seen from above) of <paramref name="to"/> from
        /// <paramref name="from"/> — the sense in which a positive yaw about <c>Vector3.up</c> turns.</summary>
        public static float Bearing(Vector3 from, Vector3 to) => Mathf.Atan2(to.x - from.x, to.z - from.z) * Mathf.Rad2Deg;

        /// <summary>
        /// Positions in a row: with <paramref name="alongX"/> every one takes the Z of
        /// <paramref name="positions"/>[<paramref name="reference"/>] (a row running along X), otherwise its X (a row along Z).
        /// Heights and the other coordinate are kept.
        /// </summary>
        public static Vector3[] AlignInRow(IList<Vector3> positions, int reference, bool alongX)
        {
            var result = new Vector3[positions.Count];
            Vector3 r = positions[reference];
            for (int i = 0; i < positions.Count; i++)
            {
                Vector3 p = positions[i];
                result[i] = alongX ? new Vector3(p.x, p.y, r.z) : new Vector3(r.x, p.y, p.z);
            }
            return result;
        }

        /// <summary>
        /// Positions spaced evenly along the dominant horizontal axis (the one, X or Z, over which they spread most): the two
        /// extreme ones stay, the others are set at equal steps between them in their current order along that axis; the
        /// other coordinates are kept. The result is in the order of <paramref name="positions"/>.
        /// </summary>
        public static Vector3[] DistributeEvenly(IList<Vector3> positions)
        {
            int n = positions.Count;
            var result = new Vector3[n];
            for (int i = 0; i < n; i++) result[i] = positions[i];
            if (n < 3) return result;
            bool alongX = MainAxisIsX(positions);
            float Axis(Vector3 p) => alongX ? p.x : p.z;

            var order = new int[n];
            for (int i = 0; i < n; i++) order[i] = i;
            Array.Sort(order, (a, b) => { int c = Axis(positions[a]).CompareTo(Axis(positions[b])); return c != 0 ? c : a.CompareTo(b); });
            float first = Axis(positions[order[0]]), last = Axis(positions[order[n - 1]]);
            for (int k = 1; k < n - 1; k++)
            {
                float v = Mathf.Lerp(first, last, (float)k / (n - 1));
                Vector3 p = positions[order[k]];
                result[order[k]] = alongX ? new Vector3(v, p.y, p.z) : new Vector3(p.x, p.y, v);
            }
            return result;
        }

        /// <summary>True when the positions spread at least as much along X as along Z (their dominant horizontal axis).</summary>
        public static bool MainAxisIsX(IList<Vector3> positions) => Spread(positions, true) >= Spread(positions, false);

        private static float Spread(IList<Vector3> positions, bool x)
        {
            float min = float.MaxValue, max = float.MinValue;
            foreach (Vector3 p in positions)
            {
                float v = x ? p.x : p.z;
                min = Mathf.Min(min, v); max = Mathf.Max(max, v);
            }
            return max - min;
        }
    }
}
