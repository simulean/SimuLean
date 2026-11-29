using System.Collections.Generic;
using UnityEngine;
using SimuLean.Resources;
using SimuLean.Transport;

namespace SimuLean.Unity
{
    /// <summary>
    /// View of a stacker crane member: a <see cref="TaskExecutor"/> drawn with a crane model that runs along an aisle, lifts a
    /// carriage and reaches sideways into either wall. Two library models follow its node contracts:
    /// <list type="bullet">
    /// <item>the AS/RS crane <c>ASRS/StackerCrane</c> (<c>Tools/Blender/assets/asrs.py</c>): <c>Carriage</c> lifting,
    /// <c>Forks</c> telescoping, <c>LoadSocket</c> at the fork top, the pallet centre 0.95 m in front of the mast; its mast is
    /// stretched to the rack it serves;</item>
    /// <item>the body store crane <c>BodyStore/BodyStore_Crane</c> (<c>Tools/Blender/assets/body_store.py</c>): <c>Lift</c> ›
    /// <c>Shuttle</c> › <c>SkidSocket</c>, both pivoted at the carry point 0.50 m above the floor, translated from their rest
    /// poses (the lift by the seat − 0.50, the shuttle sideways up to 2.6 m, a compartment's 2.45); it travels along the aisle,
    /// then lifts (one axis at a time), and a body keeps on the shuttle the pose it had when it was taken.</item>
    /// </list>
    /// The aisle is the line the crane was placed on (its spawn point, along its +Z). Driven by the engine, never changing it:
    /// <list type="bullet">
    /// <item><b>Travel:</b> the point the member is at along its leg (<see cref="AxisLegPath"/>: axis profiles with axes
    /// travel, else straight) is projected on the aisle: the mast runs along it so the forks face the point, the carriage
    /// rises to its height.</item>
    /// <item><b>Load / unload:</b> within the step's time the forks reach out sideways to the point (up to the reach, the
    /// side it lies on), the carriage lifts the load off (load) or sets it down (unload) half-way, and the forks come back.
    /// The point is the place of the item at the element (a storage lane's node, a resequencing bank's compartment).</item>
    /// <item>A carried item rides on the socket.</item>
    /// </list>
    /// Chosen by <see cref="UnityResourceTeam"/> for a member prefab of either contract (<see cref="IsStackerCrane"/>).
    /// </summary>
    [AddComponentMenu("SimuLean/Visuals/Stacker Crane View")]
    public class StackerCraneView : MonoBehaviour, IViewState
    {
        /// <summary>The AS/RS model's pallet centre in front of the mast (m, along −Z) and the fork top above the carriage.</summary>
        public const float SocketAhead = 0.95f, SocketHeight = 0.60f;
        /// <summary>The AS/RS model as built (<c>asrs.py</c>): its carriage lift (seats 0.60 .. 6.40), its mast height and the
        /// height above which the mast is plain (above the control cabinet, 2.15 m) — the part stretched for a taller rack.</summary>
        public const float ModelLift = 5.8f, ModelMastHeight = 8.2f, MastBandBottom = 2.3f;
        /// <summary>How far a node may lie to the side of the aisle and still be one of this crane's (the forks reach
        /// 1.35 m; the racks on both sides of one aisle, not the next aisle's).</summary>
        public const float AisleHalfWidth = 2.0f;
        /// <summary>The body store crane (<c>body_store.py</c>): its carry point above the floor (the level 1 seat), the
        /// shuttle's reach (a compartment centre is 2.45 m to the side) and the lift it is not clamped below (its masts are
        /// built to the store).</summary>
        public const float BodyStoreCarryHeight = 0.50f, BodyStoreReach = 2.6f, BodyStoreMaxLift = 20f;
        /// <summary>The body store crane keeps a taken body's pose on the shuttle when it was drawn this close (m).</summary>
        public const float GripReach = 1f;
        /// <summary>The AS/RS forks' reach (m).</summary>
        public const float AsrsReach = 1.35f;

        [Tooltip("Stretch the mast to the rack the crane serves (its highest point), the carriage lifting up to it. Off: " +
                 "the model as built (lift up to 5.8 m). The AS/RS crane only: the body store crane is built to its store.")]
        public bool fitMastToRack = true;
        [Tooltip("Furthest the forks reach into the rack on either side (m). 0 = the model's: 1.35 m for the AS/RS crane, 2.6 m " +
                 "for the body store crane.")]
        [Min(0f)] public float forkReach;
        [Tooltip("Share of a load / unload spent reaching out (the same coming back; the lift is in between).")]
        [Range(0.1f, 0.45f)] public float reachShare = 0.35f;
        [Tooltip("Lift of the carriage when it takes the load off its support (m).")]
        public float liftOff = 0.08f;

        private TaskExecutor executor;
        private TransportNetwork points;
        private Transform carriage, forks, socket;
        private Vector3 origin, along, side;
        private Vector3 carriageRest, forksRest;   // the body store's parts move from their rest poses (the AS/RS's from 0)
        private bool bodyStore;
        private float storeCarry = BodyStoreCarryHeight, storeAhead;   // the body store crane's socket at rest, measured on the model
        private float lastU;
        private readonly List<Mesh> stretched = new List<Mesh>();
        private readonly Dictionary<MeshFilter, Mesh> originals = new Dictionary<MeshFilter, Mesh>();
        // the body store crane: the pose a carried item had on the socket when it was taken (its own convention kept)
        private readonly Dictionary<Item, UnityEngine.Pose> grip = new Dictionary<Item, UnityEngine.Pose>();
        private readonly List<Item> ungripped = new List<Item>();
        private Item setDown;   // the load of the unload under way already put where it is set down
        private bool framed;

        public TaskExecutor Executor => executor;

        /// <summary>Highest carriage position above the crane's floor (m): the AS/RS model's 5.8 m, or more once the mast is
        /// fitted to a taller rack (<see cref="FitTo"/>); the body store crane's <see cref="BodyStoreMaxLift"/>.</summary>
        public float MaxLift { get; private set; } = ModelLift;

        /// <summary>The AS/RS mast's height now (m): the model's 8.2 m plus the stretch.</summary>
        public float MastHeight => ModelMastHeight + (MaxLift - ModelLift);

        /// <summary>True for the body store crane's contract (<c>Lift</c> › <c>Shuttle</c> › <c>SkidSocket</c>).</summary>
        public bool IsBodyStore { get { Frame(); return bodyStore; } }

        /// <summary>The forks' reach now (m): <see cref="forkReach"/>, or the model's when 0.</summary>
        public float Reach => forkReach > 0f ? forkReach : IsBodyStore ? BodyStoreReach : AsrsReach;

        /// <summary>True when <paramref name="model"/> looks like a stacker crane: the AS/RS crane (a carriage with forks, not a
        /// forklift) or the body store crane.</summary>
        public static bool IsStackerCrane(Transform model)
            => IsBodyStoreCrane(model)
               || Find(model, "Carriage") != null && Find(model, "Forks") != null && Find(model, "Mast") == null;

        /// <summary>True when <paramref name="model"/> has the body store crane's parts (<c>Lift</c> › <c>Shuttle</c> ›
        /// <c>SkidSocket</c>).</summary>
        public static bool IsBodyStoreCrane(Transform model)
        {
            var shuttle = Find(model, "Shuttle");
            return shuttle != null && Find(shuttle, "SkidSocket") != null && shuttle.parent != null && Find(model, "Lift") != null;
        }

        public void Bind(TaskExecutor executor, TransportNetwork points)
        {
            this.executor = executor;
            this.points = points;
            grip.Clear();
            Frame();
            if (fitMastToRack && !bodyStore && points != null)
            {
                var served = new List<Vector3>();
                foreach (var n in points.Nodes) served.Add(new Vector3((float)n.X, (float)n.Y, (float)n.Z));
                FitTo(served);
            }
            Pose(Node(executor.Location ?? executor.HomeNode, out Vector3 home) ? home : origin, 0f, 0f);
        }

        // the aisle: the line the crane stands on, along its +Z; the parts of its contract
        private void Frame()
        {
            if (framed) return;
            framed = true;
            bodyStore = IsBodyStoreCrane(transform);
            carriage = Find(transform, bodyStore ? "Lift" : "Carriage");
            forks = Find(transform, bodyStore ? "Shuttle" : "Forks");
            socket = Find(transform, bodyStore ? "SkidSocket" : "LoadSocket");
            if (bodyStore)
            {
                MaxLift = BodyStoreMaxLift;
                if (carriage != null) carriageRest = carriage.localPosition;
                if (forks != null) forksRest = forks.localPosition;
            }
            origin = transform.position;
            along = transform.forward; along.y = 0f; along = along.sqrMagnitude > 1e-6f ? along.normalized : Vector3.forward;
            side = Vector3.Cross(Vector3.up, along);
            if (bodyStore && socket != null)
            {
                storeCarry = socket.position.y - origin.y;                  // the carry point above the floor (0.50 as built)
                storeAhead = -Vector3.Dot(socket.position - origin, along); // ahead of the root along −Z (0 as built)
            }
        }

        private float Ahead => bodyStore ? storeAhead : SocketAhead;
        private float CarryHeight => bodyStore ? storeCarry : SocketHeight;

        /// <summary>
        /// Fits the AS/RS crane to the rack it serves (a 14 m rack was served by the 8.2 m model, its carriage stopped
        /// at 5.8 m): the highest of <paramref name="served"/> within <see cref="AisleHalfWidth"/> of the aisle sets the
        /// carriage's lift (that seat height − 0.60 above the floor), and the mast above the cabinet is stretched by what
        /// the lift exceeds the model's (the mesh above <see cref="MastBandBottom"/> scaled along Y, the top carriage moved
        /// up; the textures stretch with it). Never shorter than the model; the body store crane is left as built. Returns
        /// <see cref="MaxLift"/>.
        /// </summary>
        public float FitTo(IEnumerable<Vector3> served)
        {
            Frame();
            if (bodyStore) return MaxLift;
            float top = float.NegativeInfinity;
            foreach (var p in served)
            {
                Vector3 d = p - origin;
                if (Mathf.Abs(Vector3.Dot(d, side)) > AisleHalfWidth) continue;
                top = Mathf.Max(top, d.y - SocketHeight);
            }
            float lift = Mathf.Max(ModelLift, float.IsInfinity(top) ? ModelLift : top);
            if (Mathf.Abs(lift - MaxLift) < 1e-3f) return MaxLift;
            StretchMast(lift - ModelLift);
            MaxLift = lift;
            return MaxLift;
        }

        // The base meshes (not the carriage): y below the band kept, the band scaled, above it moved up by 'extra'.
        private void StretchMast(float extra)
        {
            var filters = GetComponentsInChildren<MeshFilter>(true);
            foreach (var mf in filters) if (!originals.ContainsKey(mf)) originals[mf] = mf.sharedMesh;   // the model's, kept
            foreach (var kv in originals) if (kv.Key != null) kv.Key.sharedMesh = kv.Value;
            ReleaseStretched();
            if (extra <= 1e-4f) return;   // the model as built
            float band = ModelMastHeight - MastBandBottom, k = (band + extra) / band;
            foreach (var mf in filters)
            {
                if (carriage != null && mf.transform.IsChildOf(carriage)) continue;
                Mesh source = originals[mf];
                mf.sharedMesh = source;
                if (source == null || !source.isReadable) continue;
                var mesh = Instantiate(source);
                mesh.name = source.name + " (fitted)";
                var v = mesh.vertices;
                Matrix4x4 toRoot = transform.worldToLocalMatrix * mf.transform.localToWorldMatrix, back = toRoot.inverse;
                for (int i = 0; i < v.Length; i++)
                {
                    Vector3 r = toRoot.MultiplyPoint3x4(v[i]);
                    r.y = WarpY(r.y, extra, k);
                    v[i] = back.MultiplyPoint3x4(r);
                }
                mesh.vertices = v;
                mesh.RecalculateBounds();
                mf.sharedMesh = mesh;
                stretched.Add(mesh);
            }
            foreach (var lod in GetComponentsInChildren<LODGroup>(true)) lod.RecalculateBounds();
        }

        private static float WarpY(float y, float extra, float k)
            => y <= MastBandBottom ? y : y < ModelMastHeight ? MastBandBottom + (y - MastBandBottom) * k : y + extra;

        private void ReleaseStretched()
        {
            foreach (var m in stretched) if (m != null) DestroyImmediate(m);
            stretched.Clear();
        }

        private void OnDestroy() => ReleaseStretched();

        /// <summary>Poses the crane at a point with the forks in (what a travel to it shows): the mast faces it along the
        /// aisle, the carriage at its height (clamped to <see cref="MaxLift"/>).</summary>
        public void PoseAt(Vector3 point)
        {
            Frame();
            Pose(point, 0f, 0f);
        }

        /// <summary>Poses the crane at a point with the forks out to it by <paramref name="share"/> (0 = in, 1 = at the
        /// point, within the reach): what a load / unload there shows half-way.</summary>
        public void PoseReaching(Vector3 point, float share)
        {
            Frame();
            Pose(point, Mathf.Clamp(Vector3.Dot(point - origin, side), -Reach, Reach) * Mathf.Clamp01(share), 0f);
        }

        /// <summary>The carriage's height above its lowest position now (m): for the AS/RS crane above the crane's floor, for
        /// the body store crane above the level 1 seat.</summary>
        public float CarriageLift => carriage != null ? carriage.localPosition.y - carriageRest.y : 0f;

        /// <summary>Where a carried item sits now (the socket's world position; the crane's own when it has none).</summary>
        public Vector3 SocketPosition => socket != null ? socket.position : transform.position;

        /// <summary>The carriage and forks now: the carriage's world position and lift, the forks' reach to the side (m, + =
        /// the crane's right). Read-only.</summary>
        public void DescribeView(ViewState view)
        {
            if (carriage != null) view.Set("carriage", carriage.position);
            view.Set("lift", CarriageLift);
            view.Set("maxLift", MaxLift);
            if (forks != null) view.Set("forks", forks.localPosition.x - forksRest.x);
            if (socket != null) view.Set("socket", socket.position);
        }

        private void Update()
        {
            if (executor == null || UnitySimClock.Instance == null || UnitySimClock.Instance.clock == null) return;
            DrawAt(UnitySimClock.Instance.clock.GetSimulationTime());
        }

        /// <summary>Draws the crane and what it carries as the engine has it at <paramref name="now"/> (what each frame
        /// does). Read-only.</summary>
        public void DrawAt(double now)
        {
            if (executor == null) return;
            Frame();
            Vector3 at = transform.position;
            var leg = executor.CurrentLeg;
            if (leg != null && Node(leg.From, out Vector3 a) && Node(leg.To, out Vector3 b))
                at = bodyStore && !(executor.TravelModel is AxisTravel) ? AisleThenLift(leg, a, b, now)
                                                                        : AxisLegPath.Along(executor.TravelModel, leg, a, b, now);
            else if (Node(executor.Location, out Vector3 here)) at = here;

            float reach = 0f, lift = 0f, full = 0f;
            var step = executor.CurrentStep;
            Item gripped = null;
            bool released = false;
            if (step != null && (step.Kind == StepKind.Load || step.Kind == StepKind.Unload))
            {
                float u = StepFraction(now);
                full = Mathf.Clamp(Vector3.Dot(at - origin, side), -Reach, Reach);
                float outEnd = reachShare, inStart = 1f - reachShare;
                float k = u < outEnd ? Ease(u / outEnd) : u < inStart ? 1f : 1f - Ease((u - inStart) / (1f - inStart));
                reach = full * k;
                bool loading = step.Kind == StepKind.Load;
                // half-way the load is taken off (lifted) or set down (lowered)
                float half = Ease(Mathf.InverseLerp(0.4f, 0.6f, u));
                lift = loading ? liftOff * half : liftOff * (1f - half);
                if (loading && u >= 0.5f) gripped = step.Item;
                if (!loading && u >= 0.5f) released = true;
            }
            // the load set down half-way through the unload stays where it was set down: placed there once, from the pose the
            // crane had at that instant — a long frame (a fast run) may first draw the unload past half-way, and the load
            // must not stay where the frame before left it, metres back along the aisle
            if (released && socket != null && step.Item != setDown && Contains(executor.Carried, step.Item))
            {
                Pose(at, full, 0f);
                Ride(step.Item);
                setDown = step.Item;
            }
            if (!released) setDown = null;
            Pose(at, reach, lift);

            if (socket == null) return;
            var carried = executor.Carried;
            foreach (var item in carried)
                if (!(released && item == step.Item)) Ride(item);
            if (gripped != null && !Contains(carried, gripped)) Ride(gripped);
            if (bodyStore) ForgetGrips(carried, gripped, released ? step.Item : null);
        }

        // The body store crane on a straight leg: along the aisle first, then the lift (the shares of the leg's time in
        // proportion to each axis's distance; the leg's end points and time are the engine's).
        private Vector3 AisleThenLift(TravelLeg leg, Vector3 a, Vector3 b, double now)
        {
            float f = (float)leg.Fraction(now);
            Vector3 d = b - a;
            float run = Vector3.Dot(d, along), climb = d.y;
            float da = Mathf.Abs(run), dl = Mathf.Abs(climb);
            if (da + dl < 1e-6f) return Vector3.Lerp(a, b, f);
            float t = f * (da + dl);
            float sa = da > 1e-6f ? Mathf.Clamp01(t / da) : 1f;
            float sl = dl > 1e-6f ? Mathf.Clamp01((t - da) / dl) : 1f;
            return a + along * (run * sa) + Vector3.up * (climb * sl) + side * (Vector3.Dot(d, side) * (f >= 1f ? 1f : 0f));
        }

        // The mast along the aisle so the carry point faces the point, the carriage at its height, the forks out.
        private void Pose(Vector3 point, float reach, float lift)
        {
            float s = Vector3.Dot(point - origin, along);
            transform.position = origin + along * (s + Ahead);
            if (carriage != null)
            {
                var p = carriage.localPosition;
                p.y = carriageRest.y + Mathf.Clamp(point.y - origin.y - CarryHeight, 0f, MaxLift) + lift;
                carriage.localPosition = p;
            }
            if (forks != null)
            {
                var f = forks.localPosition;
                f.x = forksRest.x + (Vector3.Dot(side, transform.right) >= 0f ? reach : -reach);
                forks.localPosition = f;
            }
        }

        // An item rides on the socket: on the AS/RS forks its bottom on the socket; on the body store shuttle with the pose
        // it had on the socket when it was taken (a body on its skid as its element drew it: set down as it was taken) — when
        // it was drawn within GripReach of the socket; farther (taken where it is not drawn), bottom on the socket as well.
        private void Ride(Item item)
        {
            if (!(item?.vItem is GameObject go) || go == null) return;
            if (bodyStore)
            {
                if (!grip.TryGetValue(item, out UnityEngine.Pose held))
                {
                    held = new UnityEngine.Pose(socket.InverseTransformPoint(go.transform.position), Quaternion.Inverse(socket.rotation) * go.transform.rotation);
                    if (held.position.magnitude > GripReach) held = new UnityEngine.Pose(Vector3.up * Below(go), Quaternion.identity);
                    grip[item] = held;
                }
                go.transform.SetPositionAndRotation(socket.TransformPoint(held.position), socket.rotation * held.rotation);
                return;
            }
            go.transform.SetPositionAndRotation(socket.position + Vector3.up * Below(go), transform.rotation);
        }

        // how far an item's pivot is above its lowest point: measured once per carried item (a renderer search every frame
        // for a body on its skid was a frame's cost)
        private float Below(GameObject go)
        {
            if (ReferenceEquals(go, belowOf)) return below;
            float bottom = float.MaxValue; bool any = false;
            foreach (var r in go.GetComponentsInChildren<Renderer>()) { bottom = Mathf.Min(bottom, r.bounds.min.y); any = true; }
            belowOf = go;
            below = any ? go.transform.position.y - bottom : 0f;
            return below;
        }

        private GameObject belowOf;
        private float below;

        // the grips of items no longer on the shuttle (set down, handed over) are forgotten
        private void ForgetGrips(IReadOnlyList<Item> carried, Item gripped, Item setDown)
        {
            if (grip.Count == 0) return;
            ungripped.Clear();
            foreach (var kv in grip)
                if (kv.Key == setDown || kv.Key != gripped && !Contains(carried, kv.Key)) ungripped.Add(kv.Key);
            foreach (var it in ungripped) grip.Remove(it);
        }

        private float StepFraction(double now)
        {
            double a = executor.StepStartTime, b = executor.StepEndTime;
            if (executor.IsWorkPaused) return lastU;
            if (double.IsNaN(a) || double.IsNaN(b) || b <= a) return lastU = 1f;
            return lastU = Mathf.Clamp01((float)((now - a) / (b - a)));
        }

        private bool Node(string id, out Vector3 p)
        {
            p = default;
            TransportNode n = id != null ? points?.GetNode(id) : null;
            if (n == null) return false;
            p = new Vector3((float)n.X, (float)n.Y, (float)n.Z);
            return true;
        }

        private static Transform Find(Transform root, string name)
        {
            if (root == null) return null;
            if (root.name == name) return root;
            foreach (Transform c in root) { var t = Find(c, name); if (t != null) return t; }
            return null;
        }

        private static bool Contains(IReadOnlyList<Item> list, Item it) { foreach (var x in list) if (x == it) return true; return false; }

        private static float Ease(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }
    }
}
