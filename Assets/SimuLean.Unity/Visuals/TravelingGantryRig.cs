using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The mechanics of a travelling-leg gantry crane — the library's Goliath crane (<c>GoliathCrane</c>) and
    /// welding gantry (<c>WeldingGantry</c>): the <c>Bridge</c> with its legs (<c>Leg_W</c> /
    /// <c>Leg_E</c>) travels along local Z on two ground rails (<c>Rail_W</c> / <c>Rail_E</c>), the <c>Trolley</c> along
    /// the girder (local X), the <c>Head</c> hangs below it on <c>Ropes</c> (a torch slides on its mast), and a load's top
    /// hangs at <c>HookSocket</c>. <see cref="Fit"/> resizes the crane (span = rail centre distance, rail length): the legs
    /// and rails move, the girder and the rails stretch. With <see cref="fixedGeometry"/> (a quay crane, modelled to size)
    /// it is never resized: the trolley travels over <see cref="trolleyRange"/> and the bridge along the stretch of its
    /// runway the team's points need. An <see cref="ICraneRig"/> for <see cref="CraneResourceView"/>. View only.
    /// </summary>
    [AddComponentMenu("SimuLean/Visuals/Traveling Gantry Rig")]
    public class TravelingGantryRig : MonoBehaviour, ICraneRig
    {
        [Tooltip("Span (rail centre distance, local X) and rail length (local Z); 0 = as modelled.")]
        [Min(0f)] public float span;
        [Min(0f)] public float length;
        [Tooltip("Closest the head comes to a leg (along the girder) and to a rail end (along the runway), m.")]
        [Min(0f)] public float reachAcross = 2.5f, reachAlong = 3f;
        [Tooltip("Lowest cup height above the floor (m).")]
        [Min(0f)] public float lowestCup = 0.05f;
        [Tooltip("Keep the model's geometry: the crane is never resized or turned (a quay crane modelled to size); its bridge " +
                 "travels along its rails (local Z) over the stretch the team's points need. Off (default): fitted to the points.")]
        public bool fixedGeometry;
        [Tooltip("The trolley's travel along the girder (frame x, m: from, to), e.g. -31.25 … 77.25 for a quay crane's back-reach and " +
                 "outreach (sea on +X); (0, 0) = the span less the reach across (default).")]
        public Vector2 trolleyRange;

        private Transform bridge, trolley, head, ropes, socket, legW, legE, railW, railE, girder;
        private Vector3 bridgeRest, trolleyRest, headRest, ropesScale, railScale, girderScale;
        private float s0, l0, ropeRest;
        private Vector2 offset;      // the cup's plan beside the trolley / bridge position (a torch beside the girder)
        private bool ready;
        private Vector2 runway;      // fixed geometry: the bridge's travel (frame z of the cup) the points need
        private bool hasRunway;
        private Vector3 railAxis;    // on a team's rail: the rail's world axis (zero = not on a rail)
        private float railFrom = float.NaN, railTo = float.NaN;   // its ends along that axis (world; NaN = open)

        public float Span => span > 0 ? span : s0;
        public float Length => length > 0 ? length : l0;
        public bool HasHead => Ready() && head != null;
        public float RestCup { get; private set; }
        public Vector2 Plan { get; private set; }
        public float Cup { get; private set; }

        private bool Ready()
        {
            if (ready) return true;
            bridge = Find("Bridge"); trolley = Find("Trolley"); head = Find("Head"); ropes = Find("Ropes");
            socket = Find("HookSocket"); legW = Find("Leg_W"); legE = Find("Leg_E"); railW = Find("Rail_W"); railE = Find("Rail_E");
            girder = Find("Girder");
            if (bridge != null) bridgeRest = bridge.localPosition;
            if (trolley != null) trolleyRest = trolley.localPosition;
            if (head != null) headRest = head.localPosition;
            if (ropes != null) ropesScale = ropes.localScale;
            if (railW != null) railScale = railW.localScale;
            if (girder != null) girderScale = girder.localScale;
            s0 = legW != null && legE != null ? Mathf.Abs(legE.localPosition.x - legW.localPosition.x) : 10f;
            l0 = railW != null ? Mathf.Max(1f, LocalLength(railW)) : 20f;
            ready = true;
            if (head != null)
            {
                Vector3 c = transform.InverseTransformPoint(CupPoint());
                RestCup = c.y; Plan = new Vector2(c.x, c.z); Cup = RestCup;
                offset = new Vector2(c.x - (trolley != null ? trolleyRest.x : 0f), c.z - (bridge != null ? bridgeRest.z : 0f));
                ropeRest = ropes != null ? Mathf.Max(0.01f, ropes.position.y - head.position.y) : 0f;
            }
            if (!fixedGeometry && (span > 0 || length > 0)) Fit(Span, Length);
            return true;
        }

        private void Awake() => Ready();

        private Vector3 CupPoint() => socket != null ? socket.position : head.position;

        // the rail's modelled length along the frame's Z (its renderers, at rest scale)
        private float LocalLength(Transform rail)
        {
            float min = float.MaxValue, max = float.MinValue;
            foreach (var r in rail.GetComponentsInChildren<Renderer>(true))
            {
                var b = r.bounds;
                foreach (var z in new[] { transform.InverseTransformPoint(b.min).z, transform.InverseTransformPoint(b.max).z })
                { min = Mathf.Min(min, z); max = Mathf.Max(max, z); }
            }
            return max > min ? max - min : 0f;
        }

        private Transform Find(string n) => FindDeep(transform, n);

        private static Transform FindDeep(Transform root, string n)
        {
            if (root.name == n) return root;
            foreach (Transform c in root) { var r = FindDeep(c, n); if (r != null) return r; }
            return null;
        }

        /// <summary>Resizes the crane to <paramref name="newSpan"/> × <paramref name="newLength"/> (m).</summary>
        public void Fit(float newSpan, float newLength)
        {
            Ready();
            if (fixedGeometry) { SetHead(Plan, Cup); return; }   // modelled to size: never resized
            span = Mathf.Max(2f * reachAcross + 1f, newSpan);
            length = Mathf.Max(2f * reachAlong + 1f, newLength);
            float hs = span / 2f;
            Side(legW, hs); Side(legE, hs);
            Side(railW, hs); Side(railE, hs);
            foreach (var r in new[] { railW, railE })
                if (r != null) r.localScale = new Vector3(railScale.x, railScale.y, railScale.z * length / l0);
            if (girder != null) girder.localScale = new Vector3(girderScale.x * span / s0, girderScale.y, girderScale.z);
            SetHead(Plan, Cup);
        }

        // keeps the side of a leg / rail (the model's west may be either sign of x)
        private static void Side(Transform t, float hs)
        {
            if (t == null) return;
            float s = Mathf.Sign(t.localPosition.x == 0 ? 1f : t.localPosition.x);
            t.localPosition = new Vector3(s * hs, t.localPosition.y, t.localPosition.z);
        }

        /// <summary>Turns the runway along the longer side of the points, centres the crane on them and fits it so the
        /// head reaches each (with <paramref name="margin"/>).</summary>
        public void FitAround(IEnumerable<Vector3> worldPoints, float margin = 1f)
        {
            Ready();
            if (fixedGeometry)
            {
                // where it stands and how it is turned are the scene's: only the bridge's travel along the runway
                float from = float.MaxValue, to = float.MinValue;
                foreach (var w in worldPoints) { float z = transform.InverseTransformPoint(w).z; from = Mathf.Min(from, z); to = Mathf.Max(to, z); }
                if (from > to) return;
                runway = new Vector2(Mathf.Min(from - margin, Plan.y), Mathf.Max(to + margin, Plan.y));
                hasRunway = true;
                return;
            }
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            foreach (var w in worldPoints) { minX = Mathf.Min(minX, w.x); maxX = Mathf.Max(maxX, w.x); minZ = Mathf.Min(minZ, w.z); maxZ = Mathf.Max(maxZ, w.z); }
            if (minX > maxX) return;
            bool alongX = maxX - minX > maxZ - minZ;
            transform.rotation = Quaternion.Euler(0f, alongX ? 90f : 0f, 0f);
            transform.position = new Vector3((minX + maxX) / 2f, transform.position.y, (minZ + maxZ) / 2f);
            float across = alongX ? maxZ - minZ : maxX - minX, along = alongX ? maxX - minX : maxZ - minZ;
            Fit(across + 2f * (reachAcross + margin), along + 2f * (reachAlong + margin));
        }

        /// <summary>Whether the crane is on a team's rail (<see cref="FollowRail"/>).</summary>
        public bool FollowsRail => railAxis != Vector3.zero;

        /// <summary>
        /// Puts the crane on a team's rail (<see cref="CraneViewOptions.followRail"/>): its bridge travels over the rail between
        /// <paramref name="from"/> and <paramref name="to"/> (world coordinates along <paramref name="worldAxis"/>; NaN = an
        /// open end, not clamped) instead of the stretch of the points it was fitted to. Where the crane stands and how it is
        /// turned stay the scene's: its runway (frame Z) must lie along the rail (a warning otherwise). View only.
        /// </summary>
        public void FollowRail(Vector3 worldAxis, float from, float to)
        {
            Ready();
            worldAxis.y = 0f;
            if (worldAxis.sqrMagnitude < 1e-8f) return;
            worldAxis.Normalize();
            if (Mathf.Abs(Vector3.Dot(transform.forward, worldAxis)) < 0.99f)
                Debug.LogWarning($"[SimuLean] Crane '{name}': its runway (local Z) does not lie along its team's rail; turn the team " +
                                 "(or the member's spawn point) so the crane's bridge travels along the rail.", this);
            railAxis = worldAxis;
            railFrom = !float.IsNaN(from) && !float.IsNaN(to) && to > from ? from : float.NaN;
            railTo = float.IsNaN(railFrom) ? float.NaN : to;
            SetHead(Plan, Cup);
        }

        // the bridge's travel on the rail, in the frame (z of the cup): the rail's ends, or unbounded at an open end
        private Vector2 RailRunway()
        {
            if (float.IsNaN(railFrom)) return new Vector2(float.NegativeInfinity, float.PositiveInfinity);
            float here = Vector3.Dot(transform.position, railAxis);
            float a = transform.InverseTransformPoint(transform.position + railAxis * (railFrom - here)).z;
            float b = transform.InverseTransformPoint(transform.position + railAxis * (railTo - here)).z;
            return new Vector2(Mathf.Min(a, b), Mathf.Max(a, b));
        }

        /// <summary>Poses the head: plan (frame x, z) and cup height (frame y), clamped to the travel limits.</summary>
        public void SetHead(Vector2 plan, float cup)
        {
            if (!Ready() || head == null) return;
            float hx = Span / 2f - reachAcross, hz = Length / 2f - reachAlong;
            Vector2 across = trolleyRange.x < trolleyRange.y ? trolleyRange : new Vector2(-hx + offset.x, hx + offset.x);
            Vector2 along = FollowsRail ? RailRunway()
                : fixedGeometry && hasRunway ? runway : new Vector2(-hz + offset.y, hz + offset.y);
            plan = new Vector2(Mathf.Clamp(plan.x, across.x, across.y), Mathf.Clamp(plan.y, along.x, along.y));
            cup = Mathf.Clamp(cup, lowestCup, RestCup);
            Plan = plan; Cup = cup;
            if (bridge != null) bridge.localPosition = new Vector3(bridgeRest.x, bridgeRest.y, plan.y - offset.y);
            if (trolley != null) trolley.localPosition = new Vector3(plan.x - offset.x, trolleyRest.y, trolleyRest.z);
            float drop = RestCup - cup;
            head.localPosition = headRest + Vector3.down * drop;
            if (ropes != null && ropeRest > 0)
                ropes.localScale = new Vector3(ropesScale.x, ropesScale.y * (ropeRest + drop) / ropeRest, ropesScale.z);
        }

        public Vector3 CupWorld => transform.TransformPoint(new Vector3(Plan.x, Cup, Plan.y));

        public Vector2 PlanOf(Vector3 world) { var p = transform.InverseTransformPoint(world); return new Vector2(p.x, p.z); }

        public float HeightOf(Vector3 world) => transform.InverseTransformPoint(world).y;
    }
}
