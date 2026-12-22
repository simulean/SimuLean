using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// Lays a conveyor lane along a centre line (<c>simulean_add_element route=</c>): one lane whose own bed
    /// (<see cref="UnityRollerConveyor"/>) is shaped by the route — a straight per leg and an arc at each point that turns,
    /// of the joiner's radius for the lane's width (<see cref="ConveyorJoiner.CurveRadius"/>) — so the lane's length, its
    /// drawn path and its joints are the bed's centre line. A route without a turn is a straight lane. Editor only, undoable.
    /// </summary>
    internal static class ConveyorRoute
    {
        /// <summary>The roller top of a laid lane above the floor (m). Why: the usual conveying height of tote and carton lines,
        /// the height of the library's Transfer bodies.</summary>
        public const float RollerTop = 0.85f;

        /// <summary>A route's width when none is given (m): a carton lane (650 mm between frames).</summary>
        public const float CartonWidth = 0.76f;

        /// <summary>Two legs within this (degrees) run on: no arc between them.</summary>
        public const float InLine = 2f;

        /// <summary>A point may turn by at most this (degrees): a sharper turn is a U-turn, two corners.</summary>
        public const float MaxTurn = 170f;

        internal static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        private static float R(float v) => Mathf.Round(v * 1000f) / 1000f;

        /// <summary>Rebuilds the bed meshes of the scene's lanes: after a refused command is reverted, their fields are back but
        /// a mesh rebuilt in place is not.</summary>
        internal static void RebuildRollers(UnityEngine.SceneManagement.Scene scene)
        {
            foreach (var r in UnityCompat.FindAll<UnityRollerConveyor>(true))
                if (r != null && r.gameObject.scene == scene && r.GetComponent<MeshFilter>() != null) r.Rebuild();
        }

        /// <summary>
        /// Lays <paramref name="lane"/> (a Conveyor: one lane with its own bed) along <paramref name="route"/> ('x,z;x,z;…' on
        /// the floor at <paramref name="y"/>), <paramref name="laneWidth"/> wide (0 = <see cref="CartonWidth"/>): its bed shaped
        /// from the first point, its roller top at <see cref="RollerTop"/>, the lane's exit at the last point facing the last
        /// leg and its length the centre line's. Refused (nothing changed) for a point turning more than <see cref="MaxTurn"/>
        /// or a leg too short for the arcs at its ends.
        /// </summary>
        public static Dictionary<string, object> LayRoute(UnityLengthLimitedQueue lane, string route, float laneWidth, float y)
        {
            var pts = new List<Vector3>();
            foreach (var part in (route ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var xz = part.Split(',');
                if (xz.Length != 2 || !float.TryParse(xz[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
                    || !float.TryParse(xz[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float z))
                    throw new ArgumentException($"route: '{part.Trim()}' is not a point 'x,z' (metres; points separated by ';').");
                pts.Add(new Vector3(x, y, z));
            }
            if (pts.Count < 2) throw new ArgumentException("route: at least two points 'x,z;x,z'.");
            if (lane.laneLengths == null || lane.laneLengths.Count != 1) throw new ArgumentException($"route lays a lane of one lane: '{lane.name}' has {lane.laneLengths?.Count ?? 0}.");
            var bed = ConveyorLayout.StraightOf(lane) ?? throw new ArgumentException($"route: '{lane.name}' has no bed of its own (a Conveyor has one).");
            float width = laneWidth > 0f ? laneWidth : CartonWidth;
            var (segments, pieces) = Shape(pts, width);

            Undo.RecordObject(lane, "Lay conveyor route");
            Undo.RecordObject(lane.transform, "Lay conveyor route");
            Undo.RecordObject(bed, "Lay conveyor route");
            Undo.RecordObject(bed.transform, "Lay conveyor route");
            var first = (pts[1] - pts[0]).normalized;
            var last = (pts[pts.Count - 1] - pts[pts.Count - 2]).normalized;
            lane.transform.SetPositionAndRotation(pts[pts.Count - 1], Quaternion.LookRotation(Vector3.Cross(last, Vector3.up), Vector3.up));
            lane.itemHeight = RollerTop;
            bed.width = width;
            bed.bedHeight = RollerTop;
            if (ConveyorShape.IsShaped(segments))
            {
                bed.segments = segments;
                bed.transform.SetPositionAndRotation(pts[0], Quaternion.LookRotation(first, Vector3.up));
            }
            else
            {
                // one leg: the straight bed, fitted to the lane's length from its exit
                bed.segments = new List<ConveyorSegment>();
                lane.laneLengths[0] = segments[0].length;
            }
            bed.Rebuild();
            lane.FitLaneViews();
            EditorUtility.SetDirty(bed);
            EditorUtility.SetDirty(bed.transform);
            EditorUtility.SetDirty(lane);
            EditorUtility.SetDirty(lane.transform);
            var row = new Dictionary<string, object> { ["points"] = pts.Count, ["pieces"] = pieces, ["length"] = R(lane.laneLengths[0]) };
            if (lane.speed > 0f) row["transit"] = R(lane.laneLengths[0] / lane.speed);
            return row;
        }

        /// <summary>The bed's segments for a centre line on the floor and their description: a straight per leg (shortened by
        /// the arcs at its ends) and an arc at each point that turns. Throws for a repeated point, a turn over
        /// <see cref="MaxTurn"/> or a leg shorter than its arcs need.</summary>
        internal static (List<ConveyorSegment> segments, List<string> pieces) Shape(List<Vector3> pts, float width)
        {
            var dirs = new List<Vector3>();
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                var d = pts[i + 1] - pts[i];
                d.y = 0f;
                if (d.magnitude < 0.01f) throw new ArgumentException($"route: points {i + 1} and {i + 2} are the same.");
                dirs.Add(d.normalized);
            }
            float r = ConveyorJoiner.CurveRadius(width);
            var turns = new float[pts.Count];      // signed (positive: right), at each inner point
            var tangents = new float[pts.Count];   // the arc's reach along each leg from the point
            for (int i = 1; i + 1 < pts.Count; i++)
            {
                float turn = Vector3.SignedAngle(dirs[i - 1], dirs[i], Vector3.up);
                if (Mathf.Abs(turn) <= InLine) continue;
                if (Mathf.Abs(turn) > MaxTurn)
                    throw new ArgumentException($"route: point {i + 1} turns {turn:0}°, more than {MaxTurn:0}° (a U-turn is two corners: add a point).");
                turns[i] = turn;
                tangents[i] = r * Mathf.Tan(Mathf.Abs(turn) / 2f * Mathf.Deg2Rad);
            }
            var segments = new List<ConveyorSegment>();
            var pieces = new List<string>();
            for (int i = 0; i < dirs.Count; i++)
            {
                float leg = Vector3.Distance(new Vector3(pts[i].x, 0f, pts[i].z), new Vector3(pts[i + 1].x, 0f, pts[i + 1].z));
                float straight = leg - tangents[i] - tangents[i + 1];
                if (straight < -1e-3f)
                    throw new ArgumentException($"route: leg {i + 1} is {F(leg)} m, shorter than the arcs at its ends need ({F(tangents[i] + tangents[i + 1])} m " +
                                                $"at radius {F(r)} m): move its points apart.");
                if (straight > 1e-3f)
                {
                    // legs in line run on as one straight
                    if (segments.Count > 0 && segments[segments.Count - 1].kind == ConveyorSegmentKind.Straight)
                    {
                        var s = segments[segments.Count - 1];
                        s.length += straight;
                        segments[segments.Count - 1] = s;
                        pieces[pieces.Count - 1] = $"straight {F(s.length)} m";
                    }
                    else
                    {
                        segments.Add(ConveyorSegment.Straight(straight));
                        pieces.Add($"straight {F(straight)} m");
                    }
                }
                if (i + 1 < dirs.Count && turns[i + 1] != 0f)
                {
                    float a = Mathf.Abs(turns[i + 1]);
                    segments.Add(ConveyorSegment.Arc(r, a, turns[i + 1] > 0f));
                    pieces.Add($"arc {a:0.#}° {(turns[i + 1] > 0f ? "right" : "left")} (radius {F(r)} m)");
                }
            }
            if (segments.Count == 0) throw new ArgumentException("route: no length left between its points.");
            return (segments, pieces);
        }
    }
}
