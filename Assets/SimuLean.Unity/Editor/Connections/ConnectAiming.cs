using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>An endpoint's pick area on screen (GUI points): its renderers' projected bounds, or a minimum-size square
    /// around a drawn marker. <see cref="Visible"/> is false when it is behind the camera.</summary>
    public struct AimRect
    {
        public Rect Rect;
        public bool Marker;
        public bool Visible;

        public AimRect(Rect rect, bool marker, bool visible = true)
        {
            Rect = rect;
            Marker = marker;
            Visible = visible;
        }
    }

    /// <summary>
    /// The aiming rules of the Connect tool as pure functions of screen rects and a cursor, so they can be tested without
    /// a Scene view: which endpoint is under the cursor, which valid target a drag snaps to, and the order of
    /// "Connect in order".
    /// </summary>
    public static class ConnectAiming
    {
        /// <summary>Slack around an endpoint's screen rect that still picks it: aiming at the edge of a thin conveyor or
        /// a small machine should not need pixel precision.</summary>
        public const float MarginPixels = 12f;

        /// <summary>The smallest on-screen size of a marker's pick square (objects without a mesh of their own).</summary>
        public const float MarkerMinPixels = 16f;

        /// <summary>How far (to its screen rect) a valid target attracts the cursor while connecting.</summary>
        public const float MagnetPixels = 40f;

        /// <summary>How close to a line a click selects that connection.</summary>
        public const float LinePickPixels = 10f;

        /// <summary>Distance from <paramref name="p"/> to <paramref name="r"/>; 0 inside it.</summary>
        public static float DistanceToRect(Rect r, Vector2 p)
        {
            float dx = Mathf.Max(r.xMin - p.x, 0f, p.x - r.xMax);
            float dy = Mathf.Max(r.yMin - p.y, 0f, p.y - r.yMax);
            return Mathf.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>A square of at least <paramref name="minSize"/> centred on a marker's screen point.</summary>
        public static Rect MarkerRect(Vector2 centre, float minSize = MarkerMinPixels)
            => new Rect(centre.x - minSize * 0.5f, centre.y - minSize * 0.5f, minSize, minSize);

        /// <summary>
        /// The endpoint under the cursor: every visible rect grown by <paramref name="margin"/> that contains it is a
        /// candidate; a marker wins over a meshed object (markers are small and drawn on top), then the candidate whose
        /// screen centre is nearest. -1 when none; <paramref name="exclude"/> is never picked.
        /// </summary>
        public static int Pick(Vector2 mouse, IList<AimRect> rects, float margin = MarginPixels, int exclude = -1)
        {
            int best = -1;
            bool bestMarker = false;
            float bestD = float.MaxValue;
            for (int i = 0; i < rects.Count; i++)
            {
                var a = rects[i];
                if (i == exclude || !a.Visible) continue;
                if (DistanceToRect(a.Rect, mouse) > margin) continue;
                float d = (a.Rect.center - mouse).sqrMagnitude;
                bool better = best < 0
                              || (a.Marker && !bestMarker)
                              || (a.Marker == bestMarker && d < bestD);
                if (better) { best = i; bestMarker = a.Marker; bestD = d; }
            }
            return best;
        }

        /// <summary>
        /// The valid target that attracts the cursor: the nearest (distance to its rect, 0 inside) among those for which
        /// <paramref name="valid"/> holds, within <paramref name="radius"/>; ties go to a marker, then to the nearest
        /// centre. Invalid targets never attract. -1 when none is in reach.
        /// </summary>
        public static int Magnet(Vector2 mouse, IList<AimRect> rects, Predicate<int> valid, float radius = MagnetPixels)
        {
            int best = -1;
            float bestD = float.MaxValue, bestC = float.MaxValue;
            bool bestMarker = false;
            for (int i = 0; i < rects.Count; i++)
            {
                var a = rects[i];
                if (!a.Visible || !valid(i)) continue;
                float d = DistanceToRect(a.Rect, mouse);
                if (d > radius) continue;
                float c = (a.Rect.center - mouse).sqrMagnitude;
                bool better = best < 0
                              || d < bestD - 0.01f
                              || (Mathf.Abs(d - bestD) <= 0.01f && ((a.Marker && !bestMarker) || (a.Marker == bestMarker && c < bestC)));
                if (better) { best = i; bestD = d; bestC = c; bestMarker = a.Marker; }
            }
            return best;
        }

        /// <summary>
        /// Where a connection being made would land: the magnet's valid target; but when the cursor is right on an
        /// invalid object (inside its rect, not only its margin) and no valid target is under the cursor too, that
        /// object — so the hint can say why it does not fit. Without a magnet, whatever is under the cursor (it may be
        /// invalid). -1 when nothing; <paramref name="source"/> is never the target.
        /// </summary>
        public static int DropTarget(Vector2 mouse, IList<AimRect> rects, Predicate<int> valid, int source,
                                     float radius = MagnetPixels, float margin = MarginPixels)
        {
            int magnet = Magnet(mouse, rects, i => i != source && valid(i), radius);
            int hover = Pick(mouse, rects, margin, source);
            if (hover >= 0 && !valid(hover) && rects[hover].Rect.Contains(mouse)
                && (magnet < 0 || DistanceToRect(rects[magnet].Rect, mouse) > 0f))
                return hover;
            return magnet >= 0 ? magnet : hover;
        }

        /// <summary>The order of "Connect in order": along the line's main axis — world +X or +Z, whichever the positions
        /// spread over most (<see cref="PlaceToolGeometry.MainAxisIsX"/>, as Distribute Evenly) — ties (within a
        /// millimetre) by the other horizontal axis, then the given order. A line laid out left to right, or front to
        /// back, is connected as it reads.</summary>
        public static List<T> OrderAlongFlow<T>(IList<T> items, Func<T, Vector3> position)
        {
            var keyed = new List<(T item, Vector3 p, int i)>(items.Count);
            var points = new List<Vector3>(items.Count);
            for (int i = 0; i < items.Count; i++) { Vector3 p = position(items[i]); keyed.Add((items[i], p, i)); points.Add(p); }
            bool alongX = points.Count == 0 || PlaceToolGeometry.MainAxisIsX(points);
            keyed.Sort((a, b) =>
            {
                float a1 = alongX ? a.p.x : a.p.z, b1 = alongX ? b.p.x : b.p.z;
                float a2 = alongX ? a.p.z : a.p.x, b2 = alongX ? b.p.z : b.p.x;
                if (Mathf.Abs(a1 - b1) > 1e-3f) return a1.CompareTo(b1);
                if (Mathf.Abs(a2 - b2) > 1e-3f) return a2.CompareTo(b2);
                return a.i.CompareTo(b.i);
            });
            var result = new List<T>(keyed.Count);
            foreach (var k in keyed) result.Add(k.item);
            return result;
        }
    }
}
