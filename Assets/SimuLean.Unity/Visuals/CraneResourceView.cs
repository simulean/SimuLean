using System.Collections.Generic;
using UnityEngine;
using SimuLean.Resources;
using SimuLean.Transport;

namespace SimuLean.Unity
{
    /// <summary>
    /// View of a crane resource (a <see cref="TaskExecutor"/> with axis travel) on the library's
    /// crane model through its <see cref="ICraneRig"/> — the library's gantry (<see cref="GantryRig"/>, the same gantry a
    /// stacker animates by itself when it cycles by time), the hall overhead crane, a travelling-leg gantry (Goliath,
    /// welding gantry: <see cref="TravelingGantryRig"/>). Driven by the engine, never changing it:
    /// <list type="bullet">
    /// <item><b>Travel:</b> the head travels with the travel leg; with <see cref="AxisTravel"/> each horizontal axis follows
    /// its own speed / acceleration profile (the times the engine computed), so the bridge and the trolley start
    /// together and each arrives when its axis does. The head stays up.</item>
    /// <item><b>Load / unload:</b> within the step's time the head goes down to the item (load: its top where it lies;
    /// unload: where it will rest — <see cref="IItemRestPlace"/>), over it when that is beside the point (a crane's own
    /// platform), grips / releases it in the middle and goes back up. With <see cref="loadKeepsHeading"/> a lifted load
    /// keeps its heading (<see cref="ItemHeading"/>).</item>
    /// <item>The item hangs from the head from the grip until the release.</item>
    /// <item><b>Idle pose</b> (optional, <see cref="idlePart"/>): a part of the model turns while the crane has had no work
    /// for <see cref="idleAfter"/> (a quay crane's boom raised) and back as soon as it gets work.</item>
    /// </list>
    /// </summary>
    [AddComponentMenu("SimuLean/Visuals/Crane Resource View")]
    public class CraneResourceView : MonoBehaviour
    {
        [Tooltip("Share of a load / unload spent going down (the same going up; the grip / release is in between).")]
        [Range(0.1f, 0.45f)] public float lowerShare = 0.4f;
        [Tooltip("A part of the crane's model turned while the crane stands idle (a quay crane's Boom raised); empty = none (default).")]
        public string idlePart = "";
        [Tooltip("The part's turn while idle: local Euler degrees added to its rest pose (e.g. 80 about Z for a boom).")]
        public Vector3 idleRotation;
        [Tooltip("Idle this long (model time units) before the part turns; it turns back as soon as the crane gets work.")]
        [Min(0f)] public float idleAfter = 600f;
        [Tooltip("How long the part takes to turn (model time units).")]
        [Min(0f)] public float idleTurnTime = 120f;
        [Tooltip("A load it lifts keeps the heading it stood with wherever it is set down next (a container lifted by a " +
                 "stacking crane's spreader, which does not turn it): the places it goes to draw it with that heading. Off " +
                 "(default): each place draws it as it lays its loads out.")]
        public bool loadKeepsHeading;

        private TaskExecutor executor;
        private TransportNetwork points;
        private ICraneRig rig;
        private float lastU;
        private Transform idleT;
        private Quaternion idleRest;
        private bool idleResolved;
        private double idleSince = double.NaN, idleLast = double.NaN;
        private float idleU;
        private TaskStep loadStep;   // the load step whose item's place was read, and that place
        private Vector3 loadAt;

        public TaskExecutor Executor => executor;
        public ICraneRig Rig => rig;

        public void Bind(TaskExecutor executor, TransportNetwork points, ICraneRig rig)
        {
            this.executor = executor;
            this.points = points;
            this.rig = rig;
            if (Node(executor.Location ?? executor.HomeNode, out Vector3 home)) rig.SetHead(rig.PlanOf(home), rig.RestCup);
        }

        private void Update()
        {
            if (UnitySimClock.Instance == null) return;
            DrawAt(UnitySimClock.Instance.clock.GetSimulationTime());
        }

        /// <summary>Draws the crane at model time <paramref name="now"/> from its member's state (each frame; tests call it
        /// directly).</summary>
        public void DrawAt(double now)
        {
            if (executor == null || rig == null || !rig.HasHead) return;
            IdlePose(now);

            // Horizontal: along the leg (axis profiles) or at its location.
            Vector2 plan = rig.Plan;
            var leg = executor.CurrentLeg;
            if (leg != null) plan = AlongLeg(leg, now);
            else if (Node(executor.Location, out Vector3 at)) plan = rig.PlanOf(at);

            // Vertical: up, except while loading / unloading.
            float cup = rig.RestCup;
            var step = executor.CurrentStep;
            Item gripped = null;
            bool releasedStepItem = false;
            float reach = 0f;   // of the load gear towards the step's item
            if (step != null && (step.Kind == StepKind.Load || step.Kind == StepKind.Unload))
            {
                float u = StepFraction(now);
                float target = TargetCup(step, at: Node(executor.Location, out Vector3 here) ? here : rig.CupWorld, out Vector3? over);
                float down = lowerShare, up = 1f - lowerShare;
                float k = u < down ? Ease(u / down) : u < up ? 1f : 1f - Ease((u - up) / (1f - up));
                cup = Mathf.Lerp(rig.RestCup, target, k);
                reach = k;
                // over the place where the load lies / will rest (a platform's socket beside the point), there and back
                // with the head's way down and up
                if (over.HasValue) plan = Vector2.Lerp(plan, rig.PlanOf(over.Value), k);
                float grip = 0.5f;
                if (step.Kind == StepKind.Load && u >= grip)
                {
                    gripped = step.Item;
                    if (loadKeepsHeading && gripped.vItem is GameObject held && held != null) ItemHeading.Keep(held);
                }
                if (step.Kind == StepKind.Unload && u >= grip) releasedStepItem = true;
            }
            rig.SetHead(plan, cup);

            Vector3 cupW = rig.CupWorld;
            foreach (var item in executor.Carried)
                if (!(releasedStepItem && item == step.Item)) Hang(item, cupW);
            if (gripped != null && !Contains(executor.Carried, gripped)) Hang(gripped, cupW);
            HoldWithGear(gripped, releasedStepItem, step, reach);
        }

        // The crane's load gear (a spreader beam) holds the load that hangs, and reaches for the one it goes down to / lets go
        private void HoldWithGear(Item gripped, bool released, TaskStep step, float reach)
        {
            var gear = rig.LoadGear;
            if (gear == null) return;
            Item held = gripped;
            foreach (var item in executor.Carried)
                if (held == null && !(released && item == step.Item)) held = item;
            if (held != null) gear.Hold(held.vItem as GameObject, 1f);
            else if (step != null) gear.Hold(step.Item?.vItem as GameObject, reach);
            else gear.Release();
        }

        /// <summary>Copies a team's idle pose and load heading (<see cref="CraneViewOptions"/>) onto this view.</summary>
        public void Apply(CraneViewOptions options)
        {
            if (options == null) return;
            if (options.loadKeepsHeading) loadKeepsHeading = true;
            if (string.IsNullOrWhiteSpace(options.idlePart)) return;
            idlePart = options.idlePart.Trim();
            idleRotation = options.idleRotation;
            idleAfter = options.idleAfter;
            idleTurnTime = options.idleTurnTime;
            idleResolved = false;
        }

        // The idle pose: the part turns once the crane has had no task for idleAfter, and back as soon as it gets one, eased
        // over idleTurnTime of model time (drawn only: the crane's work is the engine's)
        private void IdlePose(double now)
        {
            if (string.IsNullOrWhiteSpace(idlePart) || idleRotation == Vector3.zero) return;
            if (!idleResolved)
            {
                idleResolved = true;
                idleT = FindDeep(transform, idlePart.Trim());
                if (idleT != null) idleRest = idleT.localRotation;
                else Debug.LogWarning($"[SimuLean] Crane '{name}': no part '{idlePart}' to turn while idle.", this);
            }
            if (idleT == null) return;
            bool idle = executor.CurrentTask == null && executor.Carried.Count == 0;
            if (!idle) idleSince = double.NaN;
            else if (double.IsNaN(idleSince)) idleSince = now;
            bool turned = idle && now - idleSince >= idleAfter;
            double dt = double.IsNaN(idleLast) ? 0 : System.Math.Max(0, now - idleLast);
            idleLast = now;
            idleU = Mathf.MoveTowards(idleU, turned ? 1f : 0f, idleTurnTime > 0 ? (float)(dt / idleTurnTime) : 1f);
            idleT.localRotation = idleRest * Quaternion.Euler(idleRotation * Ease(idleU));
        }

        private static Transform FindDeep(Transform root, string n)
        {
            if (root.name == n) return root;
            foreach (Transform c in root) { var r = FindDeep(c, n); if (r != null) return r; }
            return null;
        }

        // The head height (frame y) for the step: the item's top where it lies (load) or where it will rest (unload): where
        // the destination's view will draw it (IItemRestPlace: a storage lane's stack top, a riding platform's socket, a
        // truck's load), else on the point itself. `over`: the place to go down over (the item's, the rest place's), or
        // null for the point itself.
        private float TargetCup(TaskStep step, Vector3 at, out Vector3? over)
        {
            over = null;
            var go = step.Item?.vItem as GameObject;
            if (step.Kind == StepKind.Load && go != null && !Contains(executor.Carried, step.Item))
            {
                // where it lay when the step began: once gripped the view hangs it under the head
                if (!ReferenceEquals(step, loadStep)) { loadStep = step; loadAt = go.transform.position; }
                over = loadAt;
                return rig.HeightOf(new Vector3(at.x, Top(go), at.z));
            }
            if (step.Kind == StepKind.Unload && go != null && ItemRestPlaces.Find(step.Item, executor.Location, executor, out Vector3 pivot))
            {
                over = pivot;
                return rig.HeightOf(new Vector3(at.x, pivot.y + Top(go) - go.transform.position.y, at.z));
            }
            float h = go != null ? Top(go) - Bottom(go) : 0.5f;
            return rig.HeightOf(at) + h;
        }

        // Only the plan (x / z) is used: the head stays up while travelling.
        private Vector2 AlongLeg(TravelLeg leg, double now)
        {
            Node(leg.From, out Vector3 a);
            Node(leg.To, out Vector3 b);
            return rig.PlanBetween(rig.PlanOf(a), rig.PlanOf(b), (float)leg.Fraction(now),
                                   rig.PlanOf(AxisLegPath.Along(executor.TravelModel, leg, a, b, now)));
        }

        private float StepFraction(double now)
        {
            double a = executor.StepStartTime, b = executor.StepEndTime;
            if (executor.IsWorkPaused) return lastU;
            if (double.IsNaN(a) || double.IsNaN(b) || b <= a) return lastU = 1f;
            return lastU = Mathf.Clamp01((float)((now - a) / (b - a)));
        }

        // The item hangs under the head: its top at the cup.
        private void Hang(Item item, Vector3 cupWorld)
        {
            if (!(item?.vItem is GameObject go) || go == null) return;
            float topAbovePivot = Top(go) - go.transform.position.y;
            go.transform.position = cupWorld - Vector3.up * topAbovePivot;
        }

        private bool Node(string id, out Vector3 p)
        {
            p = default;
            TransportNode n = id != null ? points?.GetNode(id) : null;
            if (n == null) return false;
            p = new Vector3((float)n.X, (float)n.Y, (float)n.Z);
            return true;
        }

        private static bool Contains(IReadOnlyList<Item> list, Item it) { foreach (var x in list) if (x == it) return true; return false; }

        private static float Top(GameObject go)
        {
            float max = float.MinValue; bool any = false;
            foreach (var r in go.GetComponentsInChildren<Renderer>()) { max = Mathf.Max(max, r.bounds.max.y); any = true; }
            return any ? max : go.transform.position.y;
        }

        private static float Bottom(GameObject go)
        {
            float min = float.MaxValue; bool any = false;
            foreach (var r in go.GetComponentsInChildren<Renderer>()) { min = Mathf.Min(min, r.bounds.min.y); any = true; }
            return any ? min : go.transform.position.y;
        }

        private static float Ease(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }
    }

    /// <summary>
    /// A team's options for its crane members' views (<see cref="UnityResourceTeam.craneView"/>), applied when the run spawns
    /// them and in the editor's preview: keep the model's size (<see cref="TravelingGantryRig.fixedGeometry"/>), the trolley's
    /// travel (<see cref="TravelingGantryRig.trolleyRange"/>), the cranes laid along the team's rail (<see cref="followRail"/>),
    /// a part turned while idle and the lifted loads keeping their heading (<see cref="CraneResourceView"/>).
    /// The defaults change nothing: the crane fitted to its points, nothing turned. View only.
    /// </summary>
    [System.Serializable]
    public class CraneViewOptions
    {
        [Tooltip("Members on the team's rail (Use Rail) — quay cranes along a ship, twin stacking cranes on a block: each crane's " +
                 "bridge travels over the rail's whole length, so each is drawn where its member is along it (turn the team so " +
                 "the cranes' runways lie along the rail). Travelling gantries only. Off (default): the stretch of the points the " +
                 "team works at.")]
        public bool followRail;
        [Tooltip("Keep the crane model's geometry (a travelling gantry such as a quay crane, modelled to size): never resized " +
                 "or turned, its bridge travelling along its rails over the stretch the team's points need.")]
        public bool fixedGeometry;
        [Tooltip("The trolley's travel along the girder (frame x, m: from, to), e.g. -31.25 to 77.25 for a quay crane's back-reach and " +
                 "outreach (sea on +X); (0, 0) = the span less the reach (default).")]
        public Vector2 trolleyRange;
        [Tooltip("A part of the crane's model turned while the crane stands idle (a quay crane's Boom raised); empty = none.")]
        public string idlePart = "";
        [Tooltip("The part's turn while idle: local Euler degrees added to its rest pose (e.g. 80 about Z for a boom).")]
        public Vector3 idleRotation;
        [Tooltip("Idle this long (model time units) before the part turns; it turns back as soon as the crane gets work.")]
        [Min(0f)] public float idleAfter = 600f;
        [Tooltip("How long the part takes to turn (model time units).")]
        [Min(0f)] public float idleTurnTime = 120f;
        [Tooltip("A load the cranes lift keeps the heading it stood with wherever they set it down (a stacking crane's " +
                 "spreader does not turn the box: it stays along the block on a truck as in the stack). Off (default): each " +
                 "place draws it as it lays its loads out.")]
        public bool loadKeepsHeading;

        [Tooltip("What the hall crane carries under its hook to hold long, wide loads: a load gear model such as the Shipbuilding " +
                 "pack's SpreaderBeam, whose slings reach the load's lugs. A finish of the crane: the run does not change. " +
                 "Empty = the crane prefab's own, the bare hook by default. Hall cranes only.")]
        public GameObject loadGear;

        [Tooltip("Floor to the rails of the hall crane (m), when the loads it carries must pass over others: a hall for ship blocks is " +
                 "20 m high and more. 0 (default) = from the points the crane works at. Hall cranes only.")]
        [Min(0f)] public float railHeight;

        /// <summary>Puts the geometry options on a travelling gantry's rig, the load gear on a hall crane's.</summary>
        public void ApplyTo(ICraneRig rig)
        {
            if (loadGear != null && rig is UnityOverheadCrane hall) hall.loadGear = loadGear;
            if (railHeight > 0f && rig is UnityOverheadCrane high) high.railHeight = Mathf.Max(high.railHeight, railHeight);
            if (!(rig is TravelingGantryRig g)) return;
            if (fixedGeometry) g.fixedGeometry = true;
            if (trolleyRange.x < trolleyRange.y) g.trolleyRange = trolleyRange;
        }
    }
}
