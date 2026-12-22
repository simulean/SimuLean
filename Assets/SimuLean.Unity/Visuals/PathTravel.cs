using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// Items travelling one behind the other along a path (an oven, a tunnel, a conveyor-like stay): the path through ordered
    /// points, its corners optionally rounded (<see cref="PolylinePath"/>), and corners marked as <b>turntables</b> where an
    /// item stops and turns in place over a <see cref="TurnLength"/> of travel. A traveller is placed by its <i>travel</i>
    /// <c>u</c> (metres along the path plus the turns it has passed, 0 … <see cref="TravelLength"/>); its heading is the chord
    /// between the points half its span behind and ahead of it within its leg (the stretch between two turntables), so it
    /// turns gradually through a plain corner and arrives at / leaves a turntable straight. <see cref="Space"/> keeps the
    /// travellers in order with a minimum gap along the path. A path may have a <b>reversing point</b>
    /// (<see cref="BackFrom"/>): the travellers drive forward up to it and back along the rest, facing the way they came
    /// (<see cref="Facing"/>; a corner there is never rounded). Pure geometry, view side only — read by the Delay's derived
    /// view (<see cref="ConveyorDelayView"/>).
    /// </summary>
    public sealed class PathTravel
    {
        private readonly List<PolylinePath> legs = new List<PolylinePath>();
        private readonly List<float> legArc = new List<float>();      // arc length at each leg's start
        private readonly List<float> legTravel = new List<float>();   // travel at each leg's start
        private readonly List<int> tableLegs = new List<int>();       // the leg ending at each turntable, in path order
        private int backLeg = -1;                                      // the first leg travelled backing (-1: none)

        /// <summary>Length of the path (the rounded corners included, the turns not).</summary>
        public float Length { get; private set; }
        /// <summary>The travel of the whole path: its length plus one <see cref="TurnLength"/> per turntable.</summary>
        public float TravelLength { get; private set; }
        /// <summary>The travel a turn on a turntable takes (the item stands on it meanwhile).</summary>
        public float TurnLength { get; private set; }
        /// <summary>The number of turntables (legs − 1).</summary>
        public int Turntables => tableLegs.Count;
        /// <summary>The travel at the reversing point, from which the travellers back along the rest of the path
        /// (+∞: none).</summary>
        public float BackFrom => backLeg > 0 ? legTravel[backLeg] : float.PositiveInfinity;

        /// <summary>
        /// The path through <paramref name="points"/>; the interior points whose index is in <paramref name="turntables"/>
        /// are turntables (the path's ends are not), the other corners are rounded with <paramref name="cornerRadius"/>; the
        /// interior point <paramref name="backFrom"/> (if any) is the reversing point: from it on the travellers back
        /// (<see cref="Facing"/>), its corner not rounded.
        /// </summary>
        public static PathTravel Build(IList<Vector3> points, ICollection<int> turntables, float cornerRadius, float turnLength,
                                       int backFrom = -1)
        {
            var p = new PathTravel { TurnLength = Mathf.Max(0f, turnLength) };
            var leg = new List<Vector3>();
            bool afterTable = false;
            for (int i = 0; i < (points?.Count ?? 0); i++)
            {
                leg.Add(points[i]);
                bool interior = i > 0 && i < points.Count - 1;
                bool table = interior && turntables != null && turntables.Contains(i), cusp = interior && i == backFrom;
                if (!table && !cusp) continue;
                p.AddLeg(leg, cornerRadius, afterTable);
                if (cusp) p.backLeg = p.legs.Count;
                afterTable = table;
                leg = new List<Vector3> { points[i] };
            }
            p.AddLeg(leg, cornerRadius, afterTable);
            return p;
        }

        // the next leg: a turn between it and the one before when they meet at a turntable, none at the reversing point
        private void AddLeg(List<Vector3> corners, float radius, bool afterTable)
        {
            if (corners.Count == 0) return;
            if (legs.Count > 0 && afterTable) { TravelLength += TurnLength; tableLegs.Add(legs.Count - 1); }
            legArc.Add(Length);
            legTravel.Add(TravelLength);
            var leg = PolylinePath.Build(corners, radius);
            legs.Add(leg);
            Length += leg.Length;
            TravelLength += leg.Length;
        }

        /// <summary>The arc length at travel <paramref name="u"/> (a turn adds travel, not length; before the start and past
        /// the end the path goes on straight).</summary>
        public float ArcOf(float u)
        {
            if (legs.Count == 0 || u <= 0f) return u;
            for (int k = 0; k < legs.Count; k++)
            {
                float end = legTravel[k] + legs[k].Length;
                if (u < end || k == legs.Count - 1) return legArc[k] + (u - legTravel[k]);
                if (u < legTravel[k + 1]) return legArc[k] + legs[k].Length;   // turning on turntable k
            }
            return u;
        }

        /// <summary>The farthest travel at arc length <paramref name="s"/> (at a turntable's corner: its turn done).</summary>
        public float TravelOf(float s)
        {
            if (legs.Count == 0 || s <= 0f) return s;
            for (int k = 0; k < legs.Count; k++)
                if (s < legArc[k] + legs[k].Length || k == legs.Count - 1) return legTravel[k] + (s - legArc[k]);
            return s;
        }

        /// <summary>
        /// Where a traveller of half span <paramref name="halfSpan"/> stands at travel <paramref name="u"/>:
        /// <paramref name="position"/>, the direction it faces (<paramref name="heading"/>, unit), and, while it turns on a
        /// turntable, which one (<paramref name="turntable"/>, else −1) and how far through the turn (0 … 1).
        /// </summary>
        public void Pose(float u, float halfSpan, out Vector3 position, out Vector3 heading, out int turntable, out float turn)
        {
            turntable = -1; turn = 0f;
            position = Vector3.zero; heading = Vector3.right;
            if (legs.Count == 0) return;
            for (int k = 0; k < legs.Count; k++)
            {
                float end = legTravel[k] + legs[k].Length;
                if (u < end || k == legs.Count - 1)
                {
                    float s = u - legTravel[k];
                    position = legs[k].PointAt(s);
                    heading = Chord(legs[k], s, halfSpan);
                    return;
                }
                if (u < legTravel[k + 1])   // only at a turntable: the reversing point adds no travel
                {
                    position = legs[k].PointAt(legs[k].Length);
                    float f = TurnLength > 0f ? Mathf.Clamp01((u - end) / TurnLength) : 1f;
                    Vector3 from = Chord(legs[k], legs[k].Length, halfSpan), to = Chord(legs[k + 1], 0f, halfSpan);
                    heading = Turned(from, to, f * f * (3f - 2f * f));
                    turntable = tableLegs.IndexOf(k); turn = f;
                    return;
                }
            }
        }

        /// <summary>
        /// The way a traveller of half span <paramref name="halfSpan"/> at travel <paramref name="u"/> faces, for its
        /// <paramref name="heading"/> (<see cref="Pose"/>): the heading up to the reversing point; past it the opposite (it
        /// backs, facing the way it came), turned to that from the way it arrived over its own length of travel — eased, never
        /// a snap (no turn at all when the leg after the reversing point starts back along the way in).
        /// </summary>
        public Vector3 Facing(float u, float halfSpan, Vector3 heading)
        {
            if (backLeg <= 0 || u < BackFrom) return heading;
            Vector3 back = -heading;
            float f = (u - BackFrom) / (2f * Mathf.Max(halfSpan, 0.01f));
            if (f >= 1f) return back;
            var came = legs[backLeg - 1];
            return Turned(Chord(came, came.Length, halfSpan), back, f * f * (3f - 2f * f));
        }

        /// <summary>The yaw (degrees about +Y, signed) a turntable turns its item through: from the way in to the way out.</summary>
        public float TurnAngle(int turntable, float halfSpan)
        {
            if (turntable < 0 || turntable >= Turntables) return 0f;
            int k = tableLegs[turntable];
            Vector3 from = Chord(legs[k], legs[k].Length, halfSpan), to = Chord(legs[k + 1], 0f, halfSpan);
            return Vector3.SignedAngle(Flat(from), Flat(to), Vector3.up);
        }

        /// <summary>The corner of a turntable (in the path's frame) and the travel at which its turn starts.</summary>
        public Vector3 TurntableCorner(int turntable, out float turnStart)
        {
            int k = tableLegs[turntable];
            turnStart = TurnStart(turntable);
            return legs[k].PointAt(legs[k].Length);
        }

        /// <summary>
        /// Keeps travellers in order along the path: <paramref name="desired"/> is each one's own travel, the first the
        /// front one (the oldest); <paramref name="gaps"/>[i] is the least distance along the path between traveller i − 1
        /// and i (gaps[0] unused). None goes past the end — a finished one that cannot leave waits there — and each stops
        /// the gap behind the one ahead (it may queue back before the start). One held behind another passes a turntable's
        /// corner by turning (never skipping its turn). With <paramref name="spans"/> (each one's length) a turntable serves
        /// one at a time (<see cref="TurntableSeparation"/>): the next waits off the table while the one ahead turns on it
        /// and the table turns back, then closes up — all continuous in the one ahead's position. The result is written to
        /// <paramref name="travel"/>.
        /// </summary>
        public void Space(IList<float> desired, IList<float> gaps, IList<float> travel, IList<float> spans = null,
                          IList<float> ceilings = null)
        {
            float aheadArc = float.PositiveInfinity, aheadU = float.PositiveInfinity;
            for (int i = 0; i < desired.Count; i++)
            {
                float u = Mathf.Min(Mathf.Min(desired[i], TravelLength), aheadU);   // not the params overload: a frame allocates nothing
                if (ceilings != null) u = Mathf.Min(u, ceilings[i]);   // how far it may get this step (CatchUp)
                if (i > 0)
                {
                    float sep = Mathf.Max(0f, gaps[i]);
                    if (spans != null)
                        for (int k = 0; k < Turntables; k++)
                            sep = Mathf.Max(sep, TurntableSeparation(k, aheadArc, spans[i - 1], spans[i], gaps[i]));
                    float limit = aheadArc - sep;
                    u = Mathf.Min(u, HeldTravel(limit));   // also one just past a corner: never past its turn
                }
                travel[i] = u;
                aheadU = u;
                aheadArc = ArcOf(u);
            }
        }

        /// <summary>
        /// How far a traveller may get this step (a ceiling for <see cref="Space"/>): one held back behind another (at
        /// <paramref name="previous"/>, its own pace putting it at <paramref name="previousDesired"/> then and at
        /// <paramref name="desired"/> now) catches up continuously instead of jumping when what held it goes (the one ahead
        /// leaving the path): at twice its own pace, faster if that is what brings it to the end of the path exactly as its
        /// own pace does (the remaining distances kept in proportion), so it still reaches the end by the end of its stay.
        /// One at its end of the path (finished, waiting to leave) moves up at twice <paramref name="paceStep"/> (a pace seen
        /// for the travellers, as distance this step). One not held is never limited by it.
        /// </summary>
        public float CatchUp(float previous, float previousDesired, float desired, float paceStep)
        {
            float step = desired - previousDesired;
            if (step <= 1e-6f || desired >= TravelLength - 1e-5f)
                return paceStep > 0f ? previous + 2f * paceStep : float.PositiveInfinity;
            float left = TravelLength - desired;
            float ratio = left > 1e-5f ? (TravelLength - previous) / left : 2f;
            return previous + step * Mathf.Max(2f, ratio);
        }

        /// <summary>
        /// The least distance along the path between a traveller (length <paramref name="spanAhead"/>, at arc
        /// <paramref name="arcAhead"/>) and the one behind it (<paramref name="spanBehind"/>) for turntable
        /// <paramref name="turntable"/> to serve one at a time. With x the one ahead's distance past the corner: as it comes to
        /// the corner the separation grows from the gap to <c>spanBehind + TurnLength</c> (the one behind stands still),
        /// stays so while it turns, and grows with it while it leaves — the one behind waits a turn length before the table's
        /// edge (its front a span before the corner), where the table can still turn back for it — until the one ahead is
        /// clear (x = <paramref name="spanAhead"/>); then it shrinks back to the gap (the one behind comes up at up to 1.5 times
        /// the pace of the one ahead, the table turning to meet it: <see cref="TableTurn"/>). Continuous in x.
        /// </summary>
        public float TurntableSeparation(int turntable, float arcAhead, float spanAhead, float spanBehind, float gap)
        {
            float x = arcAhead - CornerArc(turntable);
            float hold = spanBehind + ReturnLength;
            spanAhead = Mathf.Max(0f, spanAhead);
            if (x <= 0f) return Mathf.Max(gap, hold + x);                       // coming to the corner, or turning on it
            if (x < spanAhead) return hold + x;                                  // leaving: the table busy
            return Mathf.Max(gap, hold + spanAhead - 0.5f * (x - spanAhead));   // clear: the one behind comes up
        }

        /// <summary>What a turntable's view keeps between steps: whether the table stands at the way out (an item turned on
        /// it and it has not turned back yet) and whether an item was turning on it at the last step.</summary>
        public struct TableState
        {
            public bool AtWayOut;
            public bool Turning;
        }

        /// <summary>
        /// How far turntable <paramref name="turntable"/> is turned (0 = aligned with the way in, 1 = with the way out, through
        /// <see cref="TurnAngle"/>) for travellers at <paramref name="travel"/> of lengths <paramref name="spans"/>, the one
        /// ahead first: with the one standing on it while it turns (eased, as its heading); at the way out while that one
        /// rolls off; then back to the way in, eased, over the <see cref="TurnLength"/> of travel after the one that left is
        /// clear (a span past the corner) — or sooner, so that it is aligned when the next one's front reaches its edge (a
        /// span before the corner): over the turn length of travel before that. Idle it stays where it is
        /// (<paramref name="state"/>, kept by the caller: the one that turned it may have left the path). Continuous as the
        /// travellers move; no item ever stands on it while it turns back, nor rolls onto it before it is aligned (the
        /// spacing, <see cref="TurntableSeparation"/>, keeps the next one off it until then).
        /// </summary>
        public float TableTurn(int turntable, IList<float> travel, IList<float> spans, ref TableState state)
        {
            if (turntable < 0 || turntable >= Turntables) return 0f;
            float start = TurnStart(turntable), end = start + TurnLength, corner = CornerArc(turntable), r = ReturnLength;
            int next = -1;
            float back = 0f;
            for (int i = 0; i < travel.Count; i++)
            {
                float u = travel[i];
                if (u >= end)
                {
                    // the nearest one past the table (the last in order): turning it back once it is clear
                    back = Mathf.Clamp01((ArcOf(u) - corner - Mathf.Max(0f, spans[i])) / r);
                    state.AtWayOut |= state.Turning;
                    state.Turning = false;
                    continue;
                }
                if (u >= start)
                {
                    float f = TurnLength > 0f ? (u - start) / TurnLength : 1f;
                    state.Turning = true;
                    return f * f * (3f - 2f * f);
                }
                if (next < 0) next = i;                                          // the first one before the table
            }
            if (state.Turning) { state.Turning = false; state.AtWayOut = true; }   // it turned and left the path
            if (!state.AtWayOut) return 0f;
            if (next >= 0)
            {
                float edge = start - Mathf.Max(0f, spans[next]);                 // its front at the table's edge
                back = Mathf.Max(back, Mathf.Clamp01((travel[next] - (edge - r)) / r));
            }
            if (back >= 1f) { state.AtWayOut = false; return 0f; }
            return 1f - back * back * (3f - 2f * back);
        }

        /// <summary>
        /// The travel of the point of the path nearest <paramref name="q"/> (in the path's frame), the path going on straight
        /// back from its start (a negative travel: before the entry, along the way in) — where an item handed over off the
        /// path's entry stands on it. <paramref name="closest"/> is that point; the distance to it says how far off the path
        /// <paramref name="q"/> is.
        /// </summary>
        public float Project(Vector3 q, out Vector3 closest)
        {
            closest = q;
            float best = float.PositiveInfinity, travel = 0f;
            for (int k = 0; k < legs.Count; k++)
            {
                var pts = legs[k].Points;
                float arc = 0f;
                for (int j = 0; j + 1 < pts.Count; j++)
                {
                    Vector3 a = pts[j], d = pts[j + 1] - a;
                    float len2 = d.sqrMagnitude, len = Mathf.Sqrt(len2);
                    if (len2 < 1e-10f) continue;
                    float f = Vector3.Dot(q - a, d) / len2;
                    f = k == 0 && j == 0 ? Mathf.Min(f, 1f) : Mathf.Clamp01(f);   // only the first stretch goes on back
                    Vector3 c = a + d * f;
                    float dist = (q - c).sqrMagnitude;
                    if (dist < best - 1e-10f)
                    {
                        best = dist;
                        closest = c;
                        travel = legTravel[k] + arc + f * len;
                    }
                    arc += len;
                }
            }
            return travel;
        }

        /// <summary>
        /// The way a traveller of half span <paramref name="halfSpan"/> at travel <paramref name="u"/> faces when only the
        /// path between travels <paramref name="from"/> and <paramref name="to"/> counts (±∞: open; the path going on
        /// straight beyond its ends): the chord over its span kept inside that stretch — the way in up to a corner, the way
        /// out after it, with no turn before the item gets there.
        /// </summary>
        public Vector3 ChordWithin(float u, float halfSpan, float from, float to)
        {
            float h = Mathf.Max(halfSpan, 0.01f), s = ArcOf(u);
            float lo = float.IsNegativeInfinity(from) ? float.NegativeInfinity : ArcOf(from);
            float hi = float.IsPositiveInfinity(to) ? float.PositiveInfinity : ArcOf(to);
            float a = Mathf.Clamp(s - h, lo, hi), b = Mathf.Clamp(s + h, lo, hi);
            if (b - a < 0.01f)
            {
                // squeezed to a point at an end of the stretch: the way the path goes into it there
                if (a >= hi) a = hi - 0.01f;
                else b = a + 0.01f;
            }
            Vector3 d = PointAtArc(b) - PointAtArc(a);
            return d.sqrMagnitude > 1e-10f ? d.normalized : Vector3.right;
        }

        // the point at arc length s (before the start and past the end the path goes on straight)
        private Vector3 PointAtArc(float s)
        {
            if (legs.Count == 0) return Vector3.zero;
            for (int k = 0; k < legs.Count; k++)
                if (s < legArc[k] + legs[k].Length || k == legs.Count - 1) return legs[k].PointAt(s - legArc[k]);
            return Vector3.zero;
        }

        /// <summary>The direction a turntable's way in arrives with (unit, in the path's frame): the chord over half a
        /// <see cref="TurnLength"/> before its corner — what the table aligns with to take the next traveller.</summary>
        public Vector3 WayIn(int turntable)
        {
            if (turntable < 0 || turntable >= Turntables) return Vector3.right;
            int k = tableLegs[turntable];
            return Chord(legs[k], legs[k].Length, TurnLength * 0.5f);
        }

        // the travel at which a turntable's turn starts; the arc of its corner; the travel a table takes to turn back
        private float TurnStart(int t) => legTravel[tableLegs[t]] + legs[tableLegs[t]].Length;
        private float CornerArc(int t) => legArc[tableLegs[t] + 1];
        private float ReturnLength => Mathf.Max(TurnLength, 0.01f);

        // the travel of one held to arc s: as TravelOf, but past a turntable's corner it turns while the limit moves on
        // (over the first min(2 TurnLength, next leg) metres), never jumping over its turn; its arc never exceeds s
        private float HeldTravel(float s)
        {
            for (int k = 0; k < Turntables; k++)
            {
                float corner = CornerArc(k), w = Mathf.Min(2f * TurnLength, legs[tableLegs[k] + 1].Length);
                if (s >= corner && s < corner + w && w > 0f) return TurnStart(k) + (s - corner) * (TurnLength + w) / w;
            }
            return TravelOf(s);
        }

        // the chord between the points half a span behind and ahead, within the leg; the path's own direction where they meet
        private static Vector3 Chord(PolylinePath leg, float s, float halfSpan)
        {
            float h = Mathf.Max(halfSpan, 0.01f);
            float a = Mathf.Clamp(s - h, 0f, leg.Length), b = Mathf.Clamp(s + h, 0f, leg.Length);
            Vector3 d = leg.PointAt(b) - leg.PointAt(a);
            if (d.sqrMagnitude > 1e-8f) return d.normalized;
            leg.Sample(s, out Vector3 dir);
            return dir.sqrMagnitude > 1e-8f ? dir.normalized : Vector3.right;
        }

        private static Vector3 Turned(Vector3 from, Vector3 to, float t)
        {
            float yaw = Vector3.SignedAngle(Flat(from), Flat(to), Vector3.up);
            Vector3 flat = Quaternion.AngleAxis(yaw * t, Vector3.up) * Flat(from);
            float y = Mathf.Lerp(from.y, to.y, t);
            return (flat * Mathf.Sqrt(Mathf.Max(0f, 1f - y * y)) + Vector3.up * y).normalized;
        }

        private static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v.sqrMagnitude > 1e-8f ? v.normalized : Vector3.right;
        }
    }
}
