using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>The kind of a piece of a conveyor's shape (<see cref="ConveyorSegment"/>).</summary>
    public enum ConveyorSegmentKind
    {
        /// <summary>A level straight of <see cref="ConveyorSegment.length"/>.</summary>
        Straight = 0,
        /// <summary>A level arc of <see cref="ConveyorSegment.radius"/> (centre line) turning by <see cref="ConveyorSegment.angle"/>.</summary>
        Arc = 1,
        /// <summary>A straight of <see cref="ConveyorSegment.length"/> (horizontal) rising by <see cref="ConveyorSegment.rise"/>
        /// (negative: falling): one pitched straight, its ends meeting the level pieces at a kink.</summary>
        Incline = 2,
    }

    /// <summary>The conveying surface a generated conveyor shows.</summary>
    public enum ConveyorSurface
    {
        /// <summary>Driven rollers (the default).</summary>
        Roller = 0,
        /// <summary>A belt over a slider bed.</summary>
        Belt = 1,
        /// <summary>Close-pitched idle rollers (a gravity conveyor).</summary>
        GravityRoller = 2,
        /// <summary>A trough sheet with side walls (a chute).</summary>
        Slide = 3,
    }

    /// <summary>One piece of a conveyor's centre line, in flow order (<see cref="UnityRollerConveyor.segments"/>).</summary>
    [System.Serializable]
    public struct ConveyorSegment
    {
        [Tooltip("Straight, Arc or Incline.")]
        public ConveyorSegmentKind kind;
        [Tooltip("Straight / Incline: the horizontal length (m).")]
        [Min(0f)] public float length;
        [Tooltip("Arc: the centre-line radius (m).")]
        [Min(0f)] public float radius;
        [Tooltip("Arc: the turn (degrees, 0–180).")]
        [Range(0f, 180f)] public float angle;
        [Tooltip("Arc: turns to the right of the flow (else to the left).")]
        public bool right;
        [Tooltip("Incline: the height gained over the piece (m; negative = down).")]
        public float rise;

        public static ConveyorSegment Straight(float length) => new ConveyorSegment { kind = ConveyorSegmentKind.Straight, length = length };
        public static ConveyorSegment Arc(float radius, float angle, bool right) =>
            new ConveyorSegment { kind = ConveyorSegmentKind.Arc, radius = radius, angle = angle, right = right };
        public static ConveyorSegment Incline(float length, float rise) => new ConveyorSegment { kind = ConveyorSegmentKind.Incline, length = length, rise = rise };

        /// <summary>The length of its centre line (m).</summary>
        public float CentreLength
        {
            get
            {
                switch (kind)
                {
                    case ConveyorSegmentKind.Arc: return Mathf.Max(0f, radius) * Mathf.Deg2Rad * Mathf.Clamp(angle, 0f, 180f);
                    case ConveyorSegmentKind.Incline: return Mathf.Sqrt(length * length + rise * rise);
                    default: return Mathf.Max(0f, length);
                }
            }
        }
    }

    /// <summary>
    /// A conveyor's centre line from its segments, in the conveyor's own frame: it starts at the origin heading along +Z
    /// (the run direction of <see cref="UnityRollerConveyor"/>), up +Y, at height 0 (the bed height is added by the caller);
    /// a right turn turns towards +X. Pure geometry, read by the bed's mesh, the lane's drawn path and its model length (the
    /// lane extractor writes it as <c>laneLengths</c>). An incline is one straight slope (no vertical transition arcs: the
    /// path and the length are the slope's).
    /// </summary>
    public static class ConveyorShape
    {
        /// <summary>A straight is split into pieces no longer than this for the drawn path (m).</summary>
        public const float MaxStep = 0.25f;
        /// <summary>An arc is split into pieces of at most this turn (degrees).</summary>
        public const float MaxTurnStep = 7.5f;

        /// <summary>The centre line's length (m): the sum of the segments' centre lengths.</summary>
        public static float Length(IReadOnlyList<ConveyorSegment> segments)
        {
            float l = 0f;
            if (segments != null) foreach (var s in segments) l += s.CentreLength;
            return l;
        }

        /// <summary>One pose on the centre line: position, heading (unit, horizontal) and pitch (the slope's angle, radians).</summary>
        public struct Pose
        {
            public Vector3 Position;
            public Vector3 Heading;
            public float Slope;
            public float Distance;   // along the centre line from the start
        }

        /// <summary>The centre line as poses: the start, then the end of every step of every segment (straights in steps of
        /// at most <see cref="MaxStep"/>, arcs of at most <see cref="MaxTurnStep"/>).</summary>
        public static List<Pose> Sample(IReadOnlyList<ConveyorSegment> segments)
        {
            var poses = new List<Pose>();
            Vector3 p = Vector3.zero, h = Vector3.forward;
            float d = 0f;
            poses.Add(new Pose { Position = p, Heading = h, Slope = 0f, Distance = 0f });
            if (segments == null) return poses;
            foreach (var s in segments)
            {
                switch (s.kind)
                {
                    case ConveyorSegmentKind.Arc:
                    {
                        float angle = Mathf.Clamp(s.angle, 0f, 180f), r = Mathf.Max(0f, s.radius);
                        if (!(angle > 0f) || !(r > 0f)) break;
                        int n = Mathf.Max(1, Mathf.CeilToInt(angle / MaxTurnStep));
                        float step = angle / n * (s.right ? 1f : -1f);
                        Vector3 side = Quaternion.Euler(0f, s.right ? 90f : -90f, 0f) * h;   // towards the arc's centre
                        Vector3 c = p + side * r;
                        for (int i = 1; i <= n; i++)
                        {
                            var q = Quaternion.Euler(0f, step * i, 0f);
                            Vector3 np = c + q * (p - c);
                            d += r * Mathf.Deg2Rad * Mathf.Abs(step);
                            poses.Add(new Pose { Position = np, Heading = (q * h).normalized, Slope = 0f, Distance = d });
                        }
                        h = (Quaternion.Euler(0f, step * n, 0f) * h).normalized;
                        p = poses[poses.Count - 1].Position;
                        break;
                    }
                    case ConveyorSegmentKind.Incline:
                    {
                        float run = Mathf.Max(0f, s.length);
                        if (!(run > 0f) && Mathf.Abs(s.rise) < 1e-6f) break;
                        float slope = Mathf.Atan2(s.rise, Mathf.Max(1e-6f, run));
                        int n = Mathf.Max(1, Mathf.CeilToInt(s.CentreLength / MaxStep));
                        Vector3 start = p;
                        for (int i = 1; i <= n; i++)
                        {
                            float f = (float)i / n;
                            Vector3 np = start + h * (run * f) + Vector3.up * (s.rise * f);
                            d += s.CentreLength / n;
                            poses.Add(new Pose { Position = np, Heading = h, Slope = slope, Distance = d });
                        }
                        p = poses[poses.Count - 1].Position;
                        break;
                    }
                    default:
                    {
                        float len = Mathf.Max(0f, s.length);
                        if (!(len > 0f)) break;
                        int n = Mathf.Max(1, Mathf.CeilToInt(len / MaxStep));
                        Vector3 start = p;
                        for (int i = 1; i <= n; i++)
                        {
                            d += len / n;
                            poses.Add(new Pose { Position = start + h * (len * i / n), Heading = h, Slope = 0f, Distance = d });
                        }
                        p = poses[poses.Count - 1].Position;
                        break;
                    }
                }
            }
            return poses;
        }

        /// <summary>The centre line's points (<see cref="Sample"/>'s positions).</summary>
        public static List<Vector3> Points(IReadOnlyList<ConveyorSegment> segments)
        {
            var poses = Sample(segments);
            var pts = new List<Vector3>(poses.Count);
            foreach (var x in poses) pts.Add(x.Position);
            return pts;
        }

        /// <summary>The end of the centre line and its heading there (in the shape's frame).</summary>
        public static Pose End(IReadOnlyList<ConveyorSegment> segments)
        {
            var poses = Sample(segments);
            return poses[poses.Count - 1];
        }

        /// <summary>True when the shape is more than one level straight (an existing bed is one straight of its length).</summary>
        public static bool IsShaped(IReadOnlyList<ConveyorSegment> segments)
        {
            if (segments == null || segments.Count == 0) return false;
            return segments.Count > 1 || segments[0].kind != ConveyorSegmentKind.Straight;
        }
    }
}
