using System.Collections.Generic;
using UnityEngine;
using SimuLean;
using SimuLean.Resources;
using SimuLean.Transport;

namespace SimuLean.Unity
{
    /// <summary>The view of an element that may leave a load on the member kept under it (read-only): the member's view
    /// then draws the load on itself at its node instead of under the place's own drawing of it.</summary>
    public interface IHeldLoadPlace
    {
        /// <summary>True when <paramref name="item"/>, held by its carrier in <paramref name="at"/> (this view's element or
        /// one of its ports), is drawn on the carrier.</summary>
        bool LeavesOnCarrier(Element at, Item item);
    }

    /// <summary>
    /// Pure view of a resource that moves as one piece — a vehicle (AGV, forklift), an operator walking: animates the
    /// GameObject of one spatial <see cref="TaskExecutor"/> by interpolating along the move the engine is making.
    ///
    /// THE ENGINE ESTIMATES DURATIONS, THIS CLASS ONLY ANIMATES: every frame it reads
    /// <see cref="TaskExecutor.CurrentLeg"/> (route of nodes or path of points + start / end in simulation time), computes
    /// the elapsed fraction from the clock and places the GameObject at that point; between moves it stands at the
    /// executor's location (loading, unloading, waiting). Open-ended moves stay at their start.
    ///
    /// <para><b>Forklift parts</b> (found by name, e.g. the library's <c>Forklift</c>): <c>MastInner</c> /
    /// <c>Carriage</c> lift the forks (each by half the fork height) — low to pick up, raised while carrying, lowered to
    /// put down, within the load / unload times — and the load rides on <c>LoadSocket</c>. <b>Wheels</b>: every node named
    /// <c>Wheel</c> or <c>Wheel_…</c> spins with the distance travelled, its radius read from its meshes (half their
    /// height), so a model with any number of wheel lines (an SPMT) needs no setting. <b>Lift AGV / SPMT parts</b>
    /// (<c>AGV</c>): <c>Lift</c> raises the deck by <see cref="liftStroke"/> while carrying (in step with the
    /// forks' timing).
    /// <b>Operator parts</b> (<c>Operator</c>): <c>Leg_L</c> / <c>Leg_R</c> and <c>Arm_L</c> / <c>Arm_R</c> swing
    /// with the distance walked (one stride every <see cref="strideLength"/> m), the knees (<c>Shin_L</c> / <c>Shin_R</c>,
    /// optional) bend while a foot swings forward, the arms go forward while carrying — with the elbows
    /// (<c>Forearm_L</c> / <c>Forearm_R</c>, optional) bent so the forearms hold the item — and the item rides on
    /// <c>CarrySocket</c> — unless the model has a <c>PushSocket</c> (a cage pusher): then the load is pushed on the floor
    /// there, ahead of the person, turned by the socket's yaw (<see cref="PushesLoad"/>). Joints turn RELATIVE to their rest rotation about the model's lateral axis, so skinned rigs
    /// (bones with rest rotations) and rigid node models (identity rest rotations) animate alike. Nodes are looked up
    /// among the active objects first (a prefab may hold several looks, <see cref="OperatorAppearance"/>).
    /// A vehicle with two or more places for loads (<c>CargoSlot_0</c>…, <c>Place_1</c>…, a transfer car's lanes) carries each on
    /// its own; with one, the loads of a round are stacked. Without them the carried items ride at <c>carriedItemOffset</c>. <b>A person walking the vehicle</b> (its child with
    /// an <see cref="OperatorAppearance"/>, <see cref="walker"/> set): while it drives its other end first he walks at the
    /// end that keeps him facing the motion. Nothing here feeds back into the simulation.</para>
    /// </summary>
    public class UnityVehicleAnimator : MonoBehaviour
    {
        [Tooltip("Fork height while carrying / while empty (m), forklift models.")]
        public float carryLift = 0.3f, emptyLift = 0.1f;
        [Tooltip("Turn added to the travel direction (degrees), for models that do not face +Z.")]
        public float yawOffset;
        [Tooltip("Rail vehicles (shuttles, transfer cars): keep the heading the member was spawned with and drive both ways, " +
                 "never turning to face the travel direction.")]
        public bool keepHeading;
        [Tooltip("Lift AGV models: the top plate's stroke (m), raised while carrying.")]
        public float liftStroke = 0.06f;
        [Tooltip("Operator models: distance of one stride (m) and the swing of the legs (degrees).")]
        public float strideLength = 1.4f, legSwing = 28f;
        [Tooltip("Operator models with knees / elbows: knee bend while a foot swings forward (degrees).")]
        public float kneeBend = 35f;
        [Tooltip("Radius of a wheel without a mesh to measure (m); wheels with meshes use their own size.")]
        [Min(0.01f)] public float wheelRadius = 0.10f;
        [Tooltip("A carried load keeps its world heading while the member turns under it (a round turntable): the heading it " +
                 "stood with when lifted, kept where it is set down; it turns only at a station presenting a face (a Picking " +
                 "Station's face turn, over that turn's time). Off: the load turns with the member.")]
        public bool loadKeepsHeading;
        [Tooltip("A carried load's child of this name (its carry socket) is put on the member's LoadSocket; a load without " +
                 "one rests its bottom there.")]
        public string carrySocketName = "CarrySocket";
        [Tooltip("A member kept under its load in a place (transportBy.release = When Item Leaves: a queue cell, a station) is " +
                 "drawn under that load. Lowered: its lift down, the load standing where the place draws it. Raised: its lift " +
                 "up, the load kept on it.")]
        public HeldLift heldLift = HeldLift.Lowered;
        [Tooltip("Rail vehicles that reach sideways (a tote shuttle's telescopic arms): the body stays on its track - the line " +
                 "through where it starts (its home node) along the heading it keeps - and the load, with the model's Arms / " +
                 "ArmTip, reaches across to the place it is taken from or set down at. Off (default): the body goes to the point.")]
        public bool reachFromTrack;
        [Tooltip("A vehicle walked by a person (its child with an Operator Appearance: a pallet truck's operator, a porter) " +
                 "that drives either end first: while it travels its other end first, the person goes to the end that keeps " +
                 "him walking forwards - Pulls: ahead of it, Pushes: behind it - turned to face the motion. Standing, he " +
                 "keeps the prefab's pose (at the tiller). None (default): the person keeps that pose whichever way it drives.")]
        public WalkerSide walker = WalkerSide.None;

        /// <summary>How a member kept under its load in a place shows its lift.</summary>
        public enum HeldLift { Lowered, Raised }

        /// <summary>Where the person walking a vehicle goes while it drives its other end first (<see cref="walker"/>).</summary>
        public enum WalkerSide { None, Pulls, Pushes }

        /// <summary>The holds of the member's team (who is kept under which load); null = the team this view is a child of
        /// (<see cref="UnityResourceTeam.Dispatcher"/>), looked up once.</summary>
        public CarrierHolds Holds
        {
            get
            {
                if (holds == null && !holdsLooked)
                {
                    holdsLooked = true;
                    holds = GetComponentInParent<UnityResourceTeam>()?.Dispatcher?.Holds;
                }
                return holds;
            }
            set { holds = value; holdsLooked = true; }
        }
        private CarrierHolds holds;
        private bool holdsLooked;

        /// <summary>The enabled animators (views read it every frame instead of searching the scene).</summary>
        public static IReadOnlyList<UnityVehicleAnimator> Active => active;
        private static readonly List<UnityVehicleAnimator> active = new List<UnityVehicleAnimator>();
        private void OnEnable() { if (!active.Contains(this)) active.Add(this); }
        private void OnDisable() => active.Remove(this);
        private void OnDestroy() { if (executor != null) executor.TravelStarted -= MoveStarted; }

        private TaskExecutor executor;
        private TransportNetwork network;
        private Vector3 carriedItemOffset;

        // forklift parts (optional)
        private Transform mastInner, carriage, loadSocket, liftPlate;
        private Vector3 mastInnerRest, carriageRest, liftPlateRest;
        private readonly List<(Transform t, float r)> wheels = new List<(Transform, float)>();
        private Joint legL, legR, shinL, shinR, armL, armR, foreL, foreR;
        private float walkPhase, walkAmount;
        private Vector3 lastPosition;

        // cached per leg: the polyline and its cumulative lengths
        private TravelLeg cachedLeg;
        private Vector3[] routePoints;
        private float[] cumulativeLengths;
        private float totalLength;
        private int routeStart = -1;   // the route's first node in routePoints (-1: not every node of it has a place)

        public TaskExecutor Executor => executor;

        /// <summary>Swing the operator model's legs and arms procedurally (default). A <see cref="PersonAnimator"/> playing
        /// clips turns it off; the procedural swing stays the fallback for models without clips.</summary>
        public bool ProceduralLimbs { get; set; } = true;

        /// <summary>Binds this view to its executor and the network its locations are points of.</summary>
        public void Bind(TaskExecutor executor, TransportNetwork network, Vector3 carriedItemOffset)
        {
            if (this.executor != null) this.executor.TravelStarted -= MoveStarted;
            this.executor = executor;
            executor.TravelStarted += MoveStarted;
            moves.Clear();
            if (executor.CurrentLeg != null) moves.Add(executor.CurrentLeg);
            headingLeg = null;
            trackHeading = null;
            this.network = network;
            this.carriedItemOffset = carriedItemOffset;
            // bound views are listed even where OnEnable does not run (a model stepped in edit mode)
            if (isActiveAndEnabled && !active.Contains(this)) active.Add(this);
            mastInner = FindDeep(transform, "MastInner"); carriage = FindDeep(transform, "Carriage");
            // the deck a vehicle carries on (LoadSocket) first; a person who pushes his load (PushSocket: a roll cage on
            // the floor ahead of him) before his hands (CarrySocket), which only a person carrying small items uses
            Transform deck = FindDeep(transform, "LoadSocket");
            pushSocket = deck == null ? FindDeep(transform, "PushSocket") : null;
            loadSocket = deck ?? pushSocket ?? FindDeep(transform, "CarrySocket");
            hasDeck = deck != null;
            places = MilkRunTrainView.CargoPlaces(transform);
            if (places.Count < 2) places.Clear();   // one place is its load socket's business
            placeOf.Clear();
            takeStep = null;
            DropEmptyCarrier();
            escortCarrier = null;
            PushesCarrier = false;
            BindPush();
            legL = Joint.Of(FindDeep(transform, "Leg_L"), transform); legR = Joint.Of(FindDeep(transform, "Leg_R"), transform);
            shinL = Joint.Of(FindDeep(transform, "Shin_L"), transform); shinR = Joint.Of(FindDeep(transform, "Shin_R"), transform);
            armL = Joint.Of(FindDeep(transform, "Arm_L"), transform); armR = Joint.Of(FindDeep(transform, "Arm_R"), transform);
            foreL = Joint.Of(FindDeep(transform, "Forearm_L"), transform); foreR = Joint.Of(FindDeep(transform, "Forearm_R"), transform);
            if (mastInner != null) mastInnerRest = mastInner.localPosition;
            if (carriage != null) carriageRest = carriage.localPosition;
            liftPlate = FindDeep(transform, "Lift");
            if (liftPlate != null) liftPlateRest = liftPlate.localPosition;
            wheels.Clear();
            wheels.AddRange(FindWheels(transform, wheelRadius));
            holds = null; holdsLooked = false;   // the team of this run
            if (TryNode(executor.Location ?? executor.HomeNode, out Vector3 p)) transform.position = p;
            lastPosition = transform.position;
            Lift(emptyLift);
            // the track: through its home node (else where it is bound), along the heading it keeps (its travel axis, without
            // the model's yaw offset) — a view bound again mid-run beside the aisle keeps the same track
            trackOrigin = TryNode(executor.HomeNode, out Vector3 homeAt) ? homeAt : transform.position;
            trackAlong = transform.rotation * Quaternion.Euler(0f, -yawOffset, 0f) * Vector3.forward;
            trackAlong.y = 0f;
            trackAlong = trackAlong.sqrMagnitude > 1e-6f ? trackAlong.normalized : Vector3.forward;
            arms = FindDeep(transform, "Arms"); armTip = FindDeep(transform, "ArmTip");
            if (arms != null) armsRest = arms.localPosition;
            if (armTip != null) armTipRest = armTip.localPosition;
            reachItem = null;
            reachOffset = Vector3.zero;
            BindWalker();
            trailers?.Straighten();
            trailers = KeepsHeading ? null : TrailerChain.Of(transform, yawOffset);
        }

        // the carts of a member that is a whole train (null: none)
        private TrailerChain trailers;
        private readonly List<GameObject> onTrailers = new List<GameObject>();

        // A person who pushes his load (a PushSocket node: the cage pusher): the socket's place and yaw in the member's frame,
        // read once from the prefab's pose (the clips sway the bone under it; the load stays steady on the floor)
        private Transform pushSocket;
        private Vector3 pushRest;
        private float pushYaw;

        private void BindPush()
        {
            if (pushSocket == null) return;
            pushRest = transform.InverseTransformPoint(pushSocket.position);
            Vector3 f = transform.InverseTransformDirection(pushSocket.forward);
            f.y = 0f;
            pushYaw = f.sqrMagnitude > 1e-6f ? Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg : 0f;
        }

        /// <summary>True when this member pushes what it carries along the floor ahead of it (its model has a
        /// <c>PushSocket</c> and no <c>LoadSocket</c>): the load stands there with its bottom on the floor the member walks
        /// on, turned by the socket's yaw, and the person plays the push walk (<see cref="PersonAnimator.Pushing"/>).</summary>
        public bool PushesLoad => pushSocket != null || PushesCarrier;

        /// <summary>True when this person pushes a carrier now (a bed, a stretcher: one with a <c>DriverSocket</c>) — the one
        /// under the load it carries, the one under the item its process job travels with (<c>processBy.release =
        /// AtElement</c>: a crew held with its patient), or an empty one it walks back — standing at the carrier's driver
        /// point (<see cref="ItemCarrier.DriverPoint"/>). The person plays the push walk while it moves.</summary>
        public bool PushesCarrier { get; private set; }

        // a person's load socket is his hands (or none), not a vehicle's deck: a load on a pushed carrier is pushed instead
        private bool hasDeck;

        // the pushed load's heading: the member's turned by the socket's yaw (a roll cage leads with its open side)
        private Quaternion PushHeading => transform.rotation * Quaternion.Euler(0f, pushYaw, 0f);

        // where the pushed load's pivot goes: under the socket, its bottom on the floor the member stands on
        private Vector3 PushPivot(GameObject load, Dictionary<GameObject, float> heights)
        {
            if (!heights.TryGetValue(load, out float pivotAboveBottom))
                heights[load] = pivotAboveBottom = load.transform.position.y - Bottom(load);
            Vector3 p = transform.TransformPoint(pushRest);
            p.y = transform.position.y + pivotAboveBottom;
            return p;
        }

        // the person walking the vehicle (walker): his pose in the prefab, and the vehicle's extent along its travel axis
        // in his parent's frame (its renderers but his), so he keeps the same gap at the other end
        private Transform walkerT;
        private Vector3 walkerRestPosition, walkerAxis = Vector3.forward, walkerUp = Vector3.up;
        private Quaternion walkerRestRotation;
        private float walkerMin, walkerMax;

        private void BindWalker()
        {
            if (walker == WalkerSide.None) return;
            // the person shown (an active one), else any
            Transform found = null;
            foreach (bool inactiveToo in new[] { false, true })
            {
                foreach (var look in GetComponentsInChildren<OperatorAppearance>(inactiveToo))
                    if (look.transform != transform) { found = look.transform; break; }
                if (found != null) break;
            }
            if (found == null) { walkerT = null; return; }
            // bound again mid-run (possibly turned round): the prefab's pose was taken the first time
            if (found != walkerT) { walkerT = found; walkerRestPosition = found.localPosition; walkerRestRotation = found.localRotation; }
            Transform frame = walkerT.parent;
            Vector3 along = transform.rotation * Quaternion.Euler(0f, -yawOffset, 0f) * Vector3.forward;
            walkerAxis = frame.InverseTransformDirection(along).normalized;
            walkerUp = frame.InverseTransformDirection(transform.up).normalized;
            walkerMin = walkerMax = 0f;
            bool any = false;
            // the vehicle's meshes in their own frames (a world box grows when the vehicle stands at an angle); no text,
            // lines or particles
            foreach (var r in GetComponentsInChildren<Renderer>(false))
            {
                if (!r.enabled || r.transform.IsChildOf(walkerT) || !(r is MeshRenderer || r is SkinnedMeshRenderer)
                    || r.GetComponent<TextMesh>() != null) continue;
                Bounds b = r.localBounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    float a = Vector3.Dot(frame.InverseTransformPoint(r.transform.TransformPoint(corner)), walkerAxis);
                    if (!any) { walkerMin = walkerMax = a; any = true; }
                    else { walkerMin = Mathf.Min(walkerMin, a); walkerMax = Mathf.Max(walkerMax, a); }
                }
            }
        }

        // the walker in the prefab's pose, or - driving its other end first - at the end that keeps him walking forwards,
        // the same gap off the vehicle, turned round to face the motion
        private void PlaceWalker(bool reversed)
        {
            if (walkerT == null) return;
            if (!reversed || walker == WalkerSide.None) { walkerT.localPosition = walkerRestPosition; walkerT.localRotation = walkerRestRotation; return; }
            float along = Vector3.Dot(walkerRestPosition, walkerAxis);
            Vector3 across = walkerRestPosition - walkerAxis * along;
            float gap = along >= (walkerMin + walkerMax) * 0.5f ? along - walkerMax : walkerMin - along;
            // travelling towards -axis: its leading end is the min end
            float end = walker == WalkerSide.Pulls ? walkerMin - gap : walkerMax + gap;
            walkerT.localPosition = across + walkerAxis * end;
            walkerT.localRotation = Quaternion.AngleAxis(180f, walkerUp) * walkerRestRotation;
        }

        // reach from the track (reachFromTrack): the track, the arms and the load reaching out now
        private Vector3 trackOrigin, trackAlong = Vector3.forward;
        private Transform arms, armTip;
        private Vector3 armsRest, armTipRest;
        private Item reachItem;
        private Vector3 reachOffset;

        private bool KeepsHeading => keepHeading || reachFromTrack;

        /// <summary>The point of its track (<see cref="reachFromTrack"/>) abreast of <paramref name="p"/>, at its height, and
        /// <paramref name="lateral"/> the horizontal way from there across to <paramref name="p"/>.</summary>
        public Vector3 OnTrack(Vector3 p, out Vector3 lateral)
        {
            Vector3 d = p - trackOrigin;
            d.y = 0f;
            Vector3 along = trackAlong * Vector3.Dot(d, trackAlong);
            lateral = d - along;
            return new Vector3(trackOrigin.x + along.x, p.y, trackOrigin.z + along.z);
        }

        // reachFromTrack: how far the arms are out (0 in .. 1 at the place) and the load with them, through a load (out, the
        // load picked up half-way, back with it) or an unload (out with it, set down at 60 %, back without it); the reach is
        // across to where the load rests in the place (its rest place), else to the point the engine has the member at
        private void Reach(TaskStep step, float u, TravelLeg leg, Vector3 pointLateral)
        {
            reachItem = null;
            reachOffset = Vector3.zero;
            if (!reachFromTrack) return;
            float arm = 0f, load = 0f;
            if (leg == null && step != null && !float.IsNaN(u))
            {
                if (step.Kind == StepKind.Load) { arm = u < 0.5f ? u * 2f : 2f - 2f * u; load = u >= 0.5f ? arm : 0f; }
                else if (step.Kind == StepKind.Unload) { arm = u < 0.6f ? u / 0.6f : 1f - (u - 0.6f) / 0.4f; load = u < 0.6f ? u / 0.6f : 1f; }
            }
            Vector3 across = pointLateral;
            if (arm > 0f && step.Item != null && RestOfStep(step, step.Item, out Vector3 rest)) OnTrack(rest, out across);
            if (load > 0f) { reachItem = step.Item; reachOffset = across * load; }
            Vector3 half = across * (arm * 0.5f);
            if (arms != null) arms.localPosition = armsRest + (arms.parent != null ? arms.parent.InverseTransformVector(half) : half);
            if (armTip != null) armTip.localPosition = armTipRest + (armTip.parent != null ? armTip.parent.InverseTransformVector(half) : half);
        }

        // where the load of a load / unload step rests in its place (asked once per step), false when no place says
        private bool RestOfStep(TaskStep step, Item item, out Vector3 pivot)
        {
            if (!ReferenceEquals(restStep, step))
            {
                restStep = step;
                restKnown = ItemRestPlaces.Find(item, executor.Location, executor, out restPivot);
            }
            pivot = restPivot;
            return restKnown;
        }

        // A person at a station — working there, loading or unloading its items — stands at its staff position (its first
        // staff place, else in front of it — StationModel.StaffPosition), not at its location node, which may be inside
        // the machine (a view, the model's times are unchanged). The walks to and from it are drawn to and from
        // that position: a machine's replaces the node; a box (a Way_In: its node is at the door) adds the way in from
        // the door, so nobody walks through its walls.
        private Vector3 workOffset;
        /// <summary>True while a person steps to (or from) its work position (its walk is shown).</summary>
        public bool Stepping { get; private set; }
        private bool isPerson;
        private bool personLooked;

        // a person: an animated look, or a people-rigged model without an animator (a library FBX as the member's look)
        private bool IsPerson
        {
            get
            {
                if (!personLooked) { isPerson = PersonAnimator.IsPersonLook(gameObject); personLooked = true; }
                return isPerson;
            }
        }

        // the elements by their work nodes (a bay's node): the first element listing it (built once per run)
        private static Dictionary<string, (SElement element, Transform node)> workNodeAt;
        private static SimClock workNodesOf;

        private static (SElement element, Transform node) WorkNodeStation(string nodeId)
        {
            var clock = UnitySimClock.Instance != null ? UnitySimClock.Instance.clock : null;
            if (workNodeAt == null || workNodesOf != clock)
            {
                workNodeAt = new Dictionary<string, (SElement, Transform)>();
                workNodesOf = clock;
                foreach (var e in UnityCompat.FindAll<SElement>())
                    if (e != null && e.workNodes != null)
                        foreach (var n in e.workNodes)
                            if (n != null && !workNodeAt.ContainsKey(n.NodeId)) workNodeAt[n.NodeId] = (e, n.transform);
            }
            return nodeId != null && workNodeAt.TryGetValue(nodeId, out var s) && s.element != null ? s : default;
        }

        // the stations by their location node (built once per run)
        private static Dictionary<string, SElement> stationAt;
        private static SimClock stationsOf;

        private static SElement StationAt(string nodeId)
        {
            var clock = UnitySimClock.Instance != null ? UnitySimClock.Instance.clock : null;
            if (stationAt == null || stationsOf != clock)
            {
                stationAt = new Dictionary<string, SElement>();
                stationsOf = clock;
                // several elements at one node (a buffer before its station): the one that processes
                foreach (var e in UnityCompat.FindAll<SElement>())
                {
                    if (e == null) continue;
                    // an element without a location: the point a straight team goes to (SceneExtractor.AutoPointPrefix)
                    string id = e.location != null ? e.location.NodeId : SceneExtractor.AutoPointPrefix + SceneExtractor.ElementId(e);
                    if (!stationAt.TryGetValue(id, out var had) || (!(had is IProcessResourceUser) && e is IProcessResourceUser)) stationAt[id] = e;
                }
            }
            return nodeId != null && stationAt.TryGetValue(nodeId, out var s) && s != null ? s : null;
        }

        // where a person's walk to / from node nodeId is drawn to / from: the station's staff position; through the node
        // first (throughDoor) when the station has a door
        private bool Entry(string nodeId, out Vector3 p, out bool throughDoor)
        {
            p = default; throughDoor = false;
            var station = IsPerson ? StationAt(nodeId) : null;
            if (station == null || !TryNode(nodeId, out Vector3 node)) return false;
            throughDoor = ServicePlaces.Of(station).WayIn != null;
            p = ServiceRule.StaffPosition(station, this, out _, ServedAt(station));
            p.y = FloorOf(station, p, node.y);
            return true;
        }

        // where the item this member works on stands, at a station with several slots: it takes the staff place by it, and
        // leaves the one it had when it goes from one item to the next of the same station
        private Vector3? ServedAt(SElement station)
        {
            if (!(station is IServesByItem server) || server.ServiceSlots <= 1 || !(server.ItemServedBy(executor) is Item item)
                || !(item.vItem is GameObject go) || go == null) return null;
            if (!ReferenceEquals(served, item))
            {
                served = item;
                ServiceRule.ReleaseStaff(this);
            }
            return go.transform.position;
        }
        private Item served;

        // the height of the floor a person stands on at the station: the station's own (IWorkFloor), else the ground
        private static float FloorOf(SElement station, Vector3 at, float ground) =>
            station != null && station.TryGetComponent(out IWorkFloor own) && own.FloorAt(at, out float height) ? height : ground;

        private Vector3 WorkOffset(TravelLeg leg, Vector3 at)
        {
            Stepping = false;
            if (leg != null || !IsPerson)
            {
                // a walk: its route is drawn as is, and the staff place it held is free for another
                if (leg != null) ServiceRule.ReleaseStaff(this);
                workOffset = Vector3.zero;
                return workOffset;
            }
            var station = StationAt(executor.Location);
            Vector3? near = null;
            if (station == null)
            {
                var wn = WorkNodeStation(executor.Location);
                if (wn.node != null) { station = wn.element; near = wn.node.position; }
            }
            near ??= ServedAt(station);
            workOffset = Vector3.zero;
            // idle (no task, nothing carried): it waits at a free staff place near its node (a staff base, a nurses' station),
            // else in a spaced block — never on one spot with the others waiting there
            if (executor.CurrentTask == null && executor.Carried.Count == 0)
            {
                ServiceRule.ReleaseWork(this);
                Vector3 rest = ServiceRule.RestPosition(this, executor.Location, at, station, out Vector3? restFace);
                workOffset = rest - at; workOffset.y = FloorOf(station, rest, at.y) - at.y;
                if (restFace.HasValue)
                {
                    Vector3 l = restFace.Value - rest; l.y = 0f;
                    if (l.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(l.normalized, Vector3.up);
                }
                return workOffset;
            }
            ServiceRule.ReleaseRest(this);
            if (station == null) { ServiceRule.ReleaseStaff(this); return workOffset; }
            Vector3 spot = ServiceRule.StaffPosition(station, this, out Vector3 face, near);
            workOffset = spot - at; workOffset.y = FloorOf(station, spot, at.y) - at.y;   // the walk ended there
            Vector3 look = face - spot; look.y = 0f;
            if (look.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(look.normalized, Vector3.up);
            return workOffset;
        }

        private void Update()
        {
            if (executor == null || UnitySimClock.Instance == null) return;
            Animate(UnitySimClock.Instance.clock.GetSimulationTime(), UnitySimClock.Instance.TimeUnitSeconds);
        }

        /// <summary>Places the member and its load for simulation time <paramref name="now"/>: what every frame does, callable
        /// without a running clock (tests). Every turn is timed in simulation time (<paramref name="secondsPerUnit"/> is not
        /// needed by it). Read-only for the model.</summary>
        public void Animate(double now, double secondsPerUnit)
        {
            if (executor == null) return;
            TravelLeg leg = executor.CurrentLeg;
            Vector3 position = transform.position;
            float reach = 0f;   // a raised location's height above the floor, reached by the forks
            bool reversed = false;   // driving its other end first (a bidirectional traffic track)
            trailers?.Straighten();   // the member and its load are placed as one straight body, then bent along its way
            EndMoves(leg);
            if (leg == null)
            {
                if (TryNode(executor.Location, out Vector3 at))
                {
                    // a member on a walk grid stays on its floor: a rack level's point is reached by its lift
                    if (executor.TravelModel is GridTravel grid) { reach = Mathf.Max(0f, at.y - (float)grid.Grid.Y); at.y = (float)grid.Grid.Y; }
                    position = at;
                }
                // arrived: the turn of the last track it drove is over, even when no frame was drawn while it drove it (a
                // fast clock): it stands square on that track, as the engine has it, and so does what it hands over
                if (trackHeading.HasValue) { transform.rotation = trackHeading.Value; trackHeading = null; }
            }
            else if (leg.IsOpenEnded && leg.SegmentIndex >= 0 && leg.Route != null && leg.SegmentIndex + 1 < leg.Route.Count)
            {
                // traffic: segment by segment, standing at the node while waiting for the next one
                TryNode(leg.Route[leg.SegmentIndex], out Vector3 a);
                TryNode(leg.Route[leg.SegmentIndex + 1], out Vector3 b);
                double d = leg.SegmentEndTime - leg.SegmentStartTime;
                if (!executor.IsWorkPaused) segFraction = d > 0 ? Mathf.Clamp01((float)((now - leg.SegmentStartTime) / d)) : 1f;
                position = Vector3.Lerp(a, b, segFraction);
                Vector3 dir = b - a; dir.y = 0;
                // a new segment: the heading it turns from is the one the track before it left
                if (!KeepsHeading && (!ReferenceEquals(leg, headingLeg) || leg.SegmentIndex != headingSegment))
                {
                    PassNodes(leg, leg.SegmentIndex);
                    turnFrom = HeadingAfter(leg, leg.SegmentIndex - 1);
                    trackHeading = SegmentHeading(leg, leg.SegmentIndex, turnFrom);
                    headingLeg = leg; headingSegment = leg.SegmentIndex;
                }
                if (!KeepsHeading && dir.sqrMagnitude > 1e-6f)
                {
                    var heading = trackHeading ?? transform.rotation;
                    // turning on the spot at the node takes the engine's turn time: it rotates, not snaps
                    transform.rotation = executor.IsWorkPaused && leg.SegmentTurnTime > 0 && now < leg.SegmentStartTime
                        ? transform.rotation
                        : LoadHeading.TurnPose(turnFrom, heading, leg.SegmentStartTime, leg.SegmentTurnTime, now);
                    // its other end first by the heading it shows now (part-way through a turn too)
                    reversed = LeadsWithEitherEnd && Vector3.Dot(transform.rotation * Quaternion.Euler(0, -yawOffset, 0) * Vector3.forward, dir) < 0f;
                }
            }
            else
            {
                if (!ReferenceEquals(leg, cachedLeg)) CacheRoute(leg);
                if (trackHeading.HasValue) { transform.rotation = trackHeading.Value; trackHeading = null; }
                float t = (float)leg.Fraction(now);
                // kinematic travel (axes with acceleration): the position follows the axis profiles, not the time fraction
                if (executor.TravelModel is AxisTravel && routePoints.Length == 2 && leg.Path == null)
                    position = AxisLegPath.Along(executor.TravelModel, leg, routePoints[0], routePoints[1], now);
                else position = PointAlongRoute(t);
                Vector3 dir = PointAlongRoute(Mathf.Min(1f, t + 0.01f)) - PointAlongRoute(t);
                // held back by the speed limit of some tracks: where it is by when it passes each node, not at an even pace
                if (routeStart >= 0 && leg.StepAt(now, out int onStep, out double stepDone))
                {
                    Vector3 from = routePoints[routeStart + onStep], to = routePoints[routeStart + onStep + 1];
                    position = Vector3.Lerp(from, to, (float)stepDone);
                    dir = to - from;
                }
                dir.y = 0;
                // (under traffic it still waits for its first track: it stands as it is, and turns when that track begins)
                bool waiting = leg.IsOpenEnded && executor.TravelModel is TrafficNetworkTravel;
                if (!KeepsHeading && !waiting && dir.sqrMagnitude > 1e-6f)
                    transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up) * Quaternion.Euler(0, yawOffset, 0);
            }
            PlaceWalker(reversed);
            // a person walking straight to or from a shelf location (a storage lane's automatic point, at its level's height)
            // walks on the floor it lives on and reaches up: never up into the air; other raised points (a platform) keep
            // their height
            if (IsPerson && executor.TravelModel is StraightTravel && ShelfLeg(leg) && TryNode(executor.HomeNode, out Vector3 home))
                position.y = home.y;
            // a vehicle reaching from its track: the body abreast of the point, on the track; the load reaches across
            Vector3 pointLateral = Vector3.zero;
            if (reachFromTrack) position = OnTrack(position, out pointLateral);
            position += WorkOffset(leg, position);
            transform.position = position;
            // kept under its load in a place: under the load as the place draws it (the load on the floor), or the load
            // kept on its raised lift — it follows the load from place to place. A place that leaves the load on its carrier
            // (a picking station's source container at the bay) does not draw it: the load rides on the member at its node.
            GameObject heldLoad = leg == null ? HeldLoad() : null;
            bool keptOnCarrier = heldLoad != null && HeldOnCarrier();
            if (heldLoad != null && !keptOnCarrier)
            {
                position = UnderLoad(heldLoad, position);
                if (reachFromTrack) position = OnTrack(position, out _);   // a reaching vehicle stays on its track
                transform.position = position;
            }
            SpinWheels(position);

            // Forks and the load (forklift models): low to pick up / put down, raised while carrying.
            var step = executor.CurrentStep;
            float u = StepFraction(now);
            Item riding = null;
            float lift = executor.Carried.Count > 0 ? carryLift : emptyLift;
            float low = Mathf.Max(0.02f, reach);   // where the forks take or set down the load: the floor, or the rack level
            if (step != null && step.Kind == StepKind.Load && !float.IsNaN(u))
            {
                lift = u < 0.5f ? Mathf.Lerp(emptyLift, low, u * 2f) : Mathf.Lerp(low, carryLift, (u - 0.5f) * 2f);
                // picked up half-way through the load time — unless another member still has it (its carrier until the
                // hand-over draws it: one writer per load)
                if (u >= 0.5f && !CarriedByAnother(step.Item)) riding = step.Item;
            }
            else if (step != null && step.Kind == StepKind.Unload && !float.IsNaN(u))
            {
                // set down at 60 % of the unload time: the lift stays down under it, and the load rides on the member until
                // the engine hands it to the place — a load the member still carries is drawn by it (Draws), no one else
                lift = u < 0.6f ? Mathf.Lerp(carryLift, low, u / 0.6f) : low;
            }
            // up on the loads it already has while it is lifted, down from them while it is put down
            stacking = riding ?? (step != null && step.Kind == StepKind.Unload && !float.IsNaN(u) ? step.Item : null);
            stacked = riding != null ? (u - 0.5f) * 2f : 1f - Mathf.Clamp01(u / 0.6f);
            FacePickUp(step, u, leg, riding);
            Reach(step, u, leg, pointLateral);
            bool onFloor = PlaceDrawsHeld(out _);   // the place draws the load (the one rule, Draws)
            if (onFloor) lift = emptyLift;
            Lift(lift);
            Walk(executor.Carried.Count > 0 || riding != null);

            if (executor.Carried.Count == 0 && riding == null) { pivotAboveBottomOf.Clear(); carrySocketOf.Clear(); deckLiftOf.Clear(); sizeOf.Clear(); }
            // the carriers pushed are few and kept from frame to frame (a crew pushes its patient's while it carries nothing)
            if (driverPointOf.Count > 32) driverPointOf.Clear();
            PushesCarrier = false;
            FreePlaces(riding);
            KeepTakePose(step, riding);
            foreach (Item carried in executor.Carried)
                if (!(onFloor && ReferenceEquals(carried.vItem, heldLoad))) Ride(carried, position, now);
            if (riding != null && !Contains(executor.Carried, riding)) Ride(riding, position, now);
            GlidePickUp(step, u, riding);
            GlideAcross(step, u, riding);
            KeepOnRestPlace(step, u, riding);
            bool loaded = executor.Carried.Count > 0 || riding != null;
            if (!loaded && leg == null) Escort();
            else escortCarrier = null;
            WalkBackEmpty(leg, loaded);
            if (trailers != null)
            {
                onTrailers.Clear();
                foreach (Item it in executor.Carried)
                    if (it.vItem is GameObject go && go != null && !(onFloor && go == heldLoad)) onTrailers.Add(go);
                if (riding?.vItem is GameObject taken && taken != null && !onTrailers.Contains(taken)) onTrailers.Add(taken);
                trailers.Bend(onTrailers);
            }
        }

        // ── pushed carriers (a bed, a stretcher: ItemCarrier with a DriverSocket) ────────────────────

        // each carrier's driver point in its own frame, per lead (its meshes are measured once for the foot end)
        private readonly Dictionary<(Transform, ItemCarrier.CarrierLead), Vector3?> driverPointOf = new Dictionary<(Transform, ItemCarrier.CarrierLead), Vector3?>();

        private bool DriverPoint(Transform carrier, ItemCarrier.CarrierLead lead, out Vector3 local)
        {
            if (!driverPointOf.TryGetValue((carrier, lead), out var known))
                driverPointOf[(carrier, lead)] = known = ItemCarrier.DriverPoint(carrier, lead, out Vector3 found) ? found : (Vector3?)null;
            local = known ?? default;
            return known.HasValue;
        }

        // a person (no deck, no push socket) pushes a load that rides on a carrier with a driver socket
        private bool PushesCarrierOf(GameObject load, out Transform carrier)
        {
            carrier = null;
            if (hasDeck || pushSocket != null || !IsPerson || load == null) return false;
            carrier = ItemCarrier.Of(load);
            return carrier != null && DriverPoint(carrier, ItemCarrier.CarrierLead.Foot, out _);
        }

        // the member's heading on the floor, without the model's yaw offset
        private Vector3 Facing
        {
            get
            {
                Vector3 f = transform.rotation * Quaternion.Euler(0f, -yawOffset, 0f) * Vector3.forward;
                f.y = 0f;
                return f.sqrMagnitude > 1e-6f ? f.normalized : Vector3.forward;
            }
        }

        // the carrier (and its item) at the member: its driver point at his feet, its foot end ahead (lead Foot) or its head
        // end ahead and he at the foot end (lead Head), level
        private void PushCarrier(GameObject load, Transform carrier, ItemCarrier.CarrierLead lead)
        {
            if (!DriverPoint(carrier, lead, out Vector3 local)) return;
            Vector3 f = Facing;
            Quaternion r = Quaternion.LookRotation(lead == ItemCarrier.CarrierLead.Foot ? f : -f, Vector3.up);
            Vector3 at = transform.position - r * Vector3.Scale(carrier.lossyScale, local);
            if (load != null) ItemCarrier.PoseByCarrier(load.transform, carrier, at, r);
            else carrier.SetPositionAndRotation(at, r);
            PushesCarrier = true;
        }

        // the lead of the move carrying the item: that of the element it is unloaded into (its carrier view's lead)
        private TaskSequence leadTask;
        private Item leadItem;
        private ItemCarrier.CarrierLead leadOfMove;

        private ItemCarrier.CarrierLead LeadOfMove(Item item)
        {
            var task = executor.CurrentTask;
            if (ReferenceEquals(task, leadTask) && ReferenceEquals(item, leadItem)) return leadOfMove;
            leadTask = task; leadItem = item; leadOfMove = ItemCarrier.CarrierLead.Foot;
            if (task == null) return leadOfMove;
            for (int i = Mathf.Max(0, task.CurrentStep); i < task.Steps.Count; i++)
            {
                var s = task.Steps[i];
                if (s.Kind == StepKind.Unload && ReferenceEquals(s.Item, item)) { leadOfMove = ItemCarrier.LeadInto(s.Node); break; }
            }
            return leadOfMove;
        }

        // ── the crew held with its item (processBy.release = AtElement) ─────

        // the carrier of the item this member's process job travels with, pushed this frame (null: none)
        private Transform escortCarrier;
        private static SimContext usersOf;
        private static readonly List<StationResources> travellingUsers = new List<StationResources>();

        /// <summary>The item this member travels with now: a process job with <c>release = AtElement</c> holds it with that
        /// item (<see cref="StationResources.TravelingWith"/>), or null.</summary>
        public Item TravelingWith()
        {
            var context = executor?.GetSimClock()?.Context;
            if (context == null) return null;
            if (!ReferenceEquals(context, usersOf))
            {
                usersOf = context;
                travellingUsers.Clear();
                foreach (var e in context.Elements)
                    if (e is IResourceUser u && u.Resources != null && u.Resources.Release == ProcessRelease.AtElement) travellingUsers.Add(u.Resources);
            }
            foreach (var r in travellingUsers)
            {
                var item = r.TravelingWith(executor);
                if (item != null) return item;
            }
            return null;
        }

        // a person held with an item on a pushed carrier stands at that carrier's driver point, wherever its place draws it
        // (the lead of the element it is in), and walks with it from place to place
        private void Escort()
        {
            escortCarrier = null;
            if (!IsPerson || hasDeck || pushSocket != null || emptyCarrier != null) return;
            var item = TravelingWith();
            if (!(item?.vItem is GameObject v) || v == null || !v.activeInHierarchy || DrawsOnCarrier(item)) return;
            var carrier = ItemCarrier.Of(v);
            var lead = ItemCarrier.LeadAt(item);
            if (carrier == null || !DriverPoint(carrier, lead, out Vector3 local)) return;
            Vector3 along = carrier.forward; along.y = 0f;
            if (along.sqrMagnitude < 1e-6f) return;
            along.Normalize();
            Vector3 at = carrier.TransformPoint(local);
            at.y = carrier.position.y;
            Vector3 facing = lead == ItemCarrier.CarrierLead.Foot ? along : -along;
            transform.SetPositionAndRotation(at, Quaternion.LookRotation(facing, Vector3.up) * Quaternion.Euler(0f, yawOffset, 0f));
            escortCarrier = carrier;
            PushesCarrier = true;
        }

        // ── the empty carrier walked back ──────────────────────────────────

        private Transform emptyCarrier;
        private bool emptyCarrierMoved;

        /// <summary>Hands <paramref name="carrier"/>, just taken off its item (a stretcher swapped for the bay's trolley), to the
        /// person pushing it: he walks it back empty, foot first, and leaves it where his walk ends. False when no one
        /// pushes it (the caller removes it).</summary>
        public static bool TakeEmptyCarrier(Transform carrier)
        {
            if (carrier == null) return false;
            foreach (var a in active)
            {
                if (a == null || a.executor == null || !a.IsPerson) continue;
                bool pushedIt = ReferenceEquals(a.escortCarrier, carrier);
                if (!pushedIt)
                    foreach (var c in a.executor.Carried)
                        if (c?.vItem is GameObject v && v != null && ReferenceEquals(ItemCarrier.Of(v), carrier)) { pushedIt = true; break; }
                if (!pushedIt) continue;
                a.DropEmptyCarrier();
                a.emptyCarrier = carrier;
                a.emptyCarrierMoved = false;
                a.escortCarrier = null;
                carrier.name = ItemCarrier.CarrierChild + " (empty)";
                return true;
            }
            return false;
        }

        /// <summary>The empty carrier this person walks back now, or null.</summary>
        public Transform EmptyCarrier => emptyCarrier;

        private void WalkBackEmpty(TravelLeg leg, bool loaded)
        {
            if (emptyCarrier == null) return;
            // done with it: its walk back over (it stood still after moving), or it takes another load
            if (loaded || (leg == null && emptyCarrierMoved)) { DropEmptyCarrier(); return; }
            if (leg != null) emptyCarrierMoved = true;
            PushCarrier(null, emptyCarrier, ItemCarrier.CarrierLead.Foot);
        }

        private void DropEmptyCarrier()
        {
            if (emptyCarrier != null) UnityCompat.DestroyObject(emptyCarrier.gameObject);
            emptyCarrier = null;
            emptyCarrierMoved = false;
        }

        // A pushed load picked up where it stands (PushSocket): the pusher turns to face it during the first half of the
        // load time, and the load leaves its place from the pose the place drew it in, sliding over the second half to
        // the push socket — never a jump to his socket (a load still raised by its place, or one beside him, would show
        // for a frame where it does not stand). The step being picked up, the turn and the pose it left its place with.
        private TaskStep pickStep;
        private Quaternion pickTurnFrom, pickTurnTo;
        private bool pickPoseKept;
        private Vector3 pickFrom;
        private Quaternion pickFromRotation;

        private void FacePickUp(TaskStep step, float u, TravelLeg leg, Item riding)
        {
            if (leg != null || step == null || step.Kind != StepKind.Load || float.IsNaN(u)) return;
            if (!(step.Item?.vItem is GameObject go) || go == null) return;
            bool carrier = PushesCarrierOf(go, out Transform pushed);
            if (pushSocket == null && !carrier) return;
            if (!ReferenceEquals(step, pickStep))
            {
                // a new pick-up: the turn towards the load as its place draws it now; a pushed carrier's person turns along
                // it instead (its end that leads the move ahead), so the carrier keeps its heading and only rolls to him
                pickStep = step;
                pickPoseKept = false;
                pickTurnFrom = pickTurnTo = transform.rotation;
                Vector3 toLoad = go.transform.position - transform.position; toLoad.y = 0f;
                if (carrier)
                {
                    Vector3 along = pushed.forward; along.y = 0f;
                    if (LeadOfMove(step.Item) == ItemCarrier.CarrierLead.Head) along = -along;
                    toLoad = along;
                }
                if (!KeepsHeading && toLoad.sqrMagnitude > 0.05f * 0.05f)
                    pickTurnTo = Quaternion.LookRotation(toLoad.normalized, Vector3.up) * Quaternion.Euler(0f, yawOffset, 0f);
            }
            transform.rotation = Quaternion.Slerp(pickTurnFrom, pickTurnTo, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(u * 2f)));
            // the pose the load leaves its place with: read before this frame draws it on the member
            if (riding != null && !pickPoseKept && ReferenceEquals(riding, step.Item))
            {
                pickPoseKept = true;
                pickFrom = go.transform.position;
                pickFromRotation = go.transform.rotation;
            }
        }

        private void GlidePickUp(TaskStep step, float u, Item riding)
        {
            if (riding == null || !pickPoseKept || !ReferenceEquals(step, pickStep)) return;
            if (!(riding.vItem is GameObject go) || go == null) return;
            if (pushSocket == null && !PushesCarrierOf(go, out _)) return;
            float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((u - 0.5f) * 2f));
            go.transform.SetPositionAndRotation(Vector3.Lerp(pickFrom, go.transform.position, t),
                                                Quaternion.Slerp(pickFromRotation, go.transform.rotation, t));
        }

        // A load set down onto a place, or lifted off one, is never drawn below where it rests there (a storage lane's
        // stack, a rack's arms: the place's IItemRestPlace): a lifting AGV's deck goes on down under it and leaves it on the
        // arms, or comes up under it and lifts it off — the load does not dip with the deck.
        private void KeepOnRestPlace(TaskStep step, float u, Item riding)
        {
            if (step == null || float.IsNaN(u) || (step.Kind != StepKind.Unload && step.Kind != StepKind.Load)) return;
            Item item = step.Item;
            if (!(item?.vItem is GameObject go) || go == null) return;
            if (!ReferenceEquals(item, riding) && !Contains(executor.Carried, item)) return;   // drawn by its place
            if (!RestOfStep(step, item, out _)) return;   // the rest place, asked once per step
            Vector3 p = go.transform.position;
            // only a place under the load (a rack's arms over the deck): a place beside it or far above (a stack beside the
            // point, a crane's platform) is reached by that place's own hand-over, never by lifting the load where it is
            float dx = p.x - restPivot.x, dz = p.z - restPivot.z;
            if (dx * dx + dz * dz > RestUnderLoad * RestUnderLoad || restPivot.y - p.y > RestReach) return;
            if (p.y < restPivot.y) go.transform.position = new Vector3(p.x, restPivot.y, p.z);
        }

        // the step whose rest place was asked, and the answer
        private TaskStep restStep;
        private bool restKnown;
        private Vector3 restPivot;

        /// <summary>A rest place counts as under the load within this horizontal distance (m) and this height above it (m).</summary>
        public const float RestUnderLoad = 1.5f, RestReach = 1f;

        // the one case a place, not the member, draws a load the member has: kept under it, standing (no leg), lowered, in
        // a place that does not leave it on its carrier
        private bool PlaceDrawsHeld(out GameObject heldLoad)
        {
            heldLoad = executor != null && executor.CurrentLeg == null ? HeldLoad() : null;
            return heldLoad != null && heldLift == HeldLift.Lowered && !HeldOnCarrier();
        }

        /// <summary>True when this member draws <paramref name="item"/> on itself now (carry socket on its load socket): it
        /// carries or holds it, unless it stands lowered under it in a place that draws it. THE rule for every view: a place
        /// never positions an item a member draws (<see cref="DrawsOnCarrier"/>), whatever place lists it.</summary>
        public bool Draws(Item item)
        {
            if (executor == null || item == null || !Contains(executor.Carried, item)) return false;
            return !(PlaceDrawsHeld(out var held) && ReferenceEquals(item.vItem, held));
        }

        // another member's executor has the item on it (Carried)
        private bool CarriedByAnother(Item item)
        {
            if (item == null) return false;
            foreach (var a in active)
                if (a != null && a != this && a.executor != null && a.executor != executor && Contains(a.executor.Carried, item)) return true;
            return false;
        }

        /// <summary>True when some member's view draws <paramref name="item"/> on itself now (<see cref="Draws"/>): places
        /// skip it.</summary>
        public static bool DrawsOnCarrier(Item item)
        {
            if (item == null) return false;
            foreach (var a in active) if (a != null && a.Draws(item)) return true;
            return false;
        }

        /// <summary>The visual of the load this member is kept under in a place now (its team's hold, the load in an element),
        /// or null: not held, or moving it on.</summary>
        public GameObject HeldLoad()
        {
            var h = Holds?.HeldBy(executor);
            return h != null && h.At != null && h.Item?.vItem is GameObject go && go != null ? go : null;
        }

        /// <summary>True when the place this member's held load is in leaves it on the member (<see cref="IHeldLoadPlace"/>):
        /// the member stays at its node and the load rides on it, turning there for its face.</summary>
        public bool HeldOnCarrier()
        {
            var h = Holds?.HeldBy(executor);
            return h?.At?.vElement is IHeldLoadPlace place && place.LeavesOnCarrier(h.At, h.Item);
        }

        // where it stands under a load the place has drawn: its LoadSocket under the load's carry socket (LoadHeading.CarrierUnder),
        // else its pivot under the load's, on the floor it stands on (standing)
        private Vector3 UnderLoad(GameObject load, Vector3 standing)
        {
            if (!carrySocketOf.TryGetValue(load, out var socket))
                carrySocketOf[load] = socket = LoadHeading.FindSocket(load.transform, carrySocketName);
            if (loadSocket != null && socket != null) return LoadHeading.CarrierUnder(transform, loadSocket, socket);
            Vector3 p = load.transform.position;
            p.y = standing.y;
            return p;
        }

        // the turn of the segment being driven (traffic): the heading it starts from
        private Quaternion turnFrom = Quaternion.identity;
        // the heading of the last track followed (null once it is shown: the member's own is it), and up to which segment of
        // which move that is
        private Quaternion? trackHeading;
        private TravelLeg headingLeg;
        private int headingSegment = -1;

        // the moves begun and not yet ended here, oldest first: a fast clock ends some, or their last tracks, between two
        // frames, and the member must still stand with the heading they left. Past the limit the oldest go (a view that is
        // not drawn): the heading comes from the last ones.
        private readonly List<TravelLeg> moves = new List<TravelLeg>();
        private const int MovesKept = 16;

        private void MoveStarted(TaskExecutor member, TravelLeg leg)
        {
            if (moves.Count >= MovesKept) moves.RemoveAt(0);
            moves.Add(leg);
        }

        // the moves ended since the last frame leave their heading
        private void EndMoves(TravelLeg current)
        {
            while (moves.Count > 0 && !ReferenceEquals(moves[0], current))
            {
                var leg = moves[0];
                moves.RemoveAt(0);
                if (KeepsHeading) continue;
                PassNodes(leg, leg.IsOpenEnded || leg.Route == null ? leg.SegmentIndex : leg.Route.Count - 1);
                if (leg.IsOpenEnded) trackHeading = HeadingAfter(leg, leg.SegmentIndex);
                // a timed move cut short did not reach its last track
                else if (moves.Count > 0 || leg.To == executor.Location) trackHeading = HeadingAtEnd(leg);
                headingLeg = null;
            }
        }

        // the nodes a move drove through since the last known, up to `last`: the trailers follow round them too
        private void PassNodes(TravelLeg leg, int last)
        {
            if (trailers == null || leg.Route == null) return;
            for (int i = ReferenceEquals(leg, headingLeg) ? headingSegment + 1 : 0; i <= last && i < leg.Route.Count; i++)
                if (TryNode(leg.Route[i], out Vector3 at)) trailers.Passed(at);
        }

        // a vehicle that drives either end first (its team's option)
        private bool LeadsWithEitherEnd => executor.TravelModel is TrafficNetworkTravel t && t.Bidirectional;

        // the heading with which a traffic move leaves segment `last`, through every one it drove since the last known
        private Quaternion HeadingAfter(TravelLeg leg, int last)
        {
            Quaternion h = trackHeading ?? transform.rotation;
            if (leg.Route == null) return h;
            for (int i = ReferenceEquals(leg, headingLeg) ? headingSegment + 1 : 0; i <= last; i++) h = SegmentHeading(leg, i, h);
            return h;
        }

        // the heading on a segment, coming from `from`: along the track; a vehicle that drives either end first leads with the
        // end nearer the track's direction (backs out of a dead end), as the engine times its turn
        private Quaternion SegmentHeading(TravelLeg leg, int segment, Quaternion from)
        {
            if (segment < 0 || segment + 1 >= leg.Route.Count
                || !TryNode(leg.Route[segment], out Vector3 a) || !TryNode(leg.Route[segment + 1], out Vector3 b)) return from;
            Vector3 dir = b - a; dir.y = 0f;
            if (dir.sqrMagnitude <= 1e-6f) return from;
            if (LeadsWithEitherEnd && Vector3.Dot(from * Quaternion.Euler(0f, -yawOffset, 0f) * Vector3.forward, dir) < 0f) dir = -dir;
            return Quaternion.LookRotation(dir.normalized, Vector3.up) * Quaternion.Euler(0f, yawOffset, 0f);
        }

        // the heading with which a timed move ends: along the last stretch of its way that is not straight up or down
        private Quaternion HeadingAtEnd(TravelLeg leg)
        {
            // (the nodes themselves, not the drawn way: that one takes a staff place at its ends, for a move already over)
            int points = leg.Path?.Count ?? leg.Route?.Count ?? 2;
            for (int i = points - 1; i > 0; i--)
            {
                if (!PointOf(leg, i - 1, out Vector3 a) || !PointOf(leg, i, out Vector3 b)) continue;
                Vector3 dir = b - a; dir.y = 0f;
                if (dir.sqrMagnitude > 1e-6f) return Quaternion.LookRotation(dir.normalized, Vector3.up) * Quaternion.Euler(0f, yawOffset, 0f);
            }
            return trackHeading ?? transform.rotation;
        }

        private bool PointOf(TravelLeg leg, int i, out Vector3 p)
        {
            if (leg.Path == null) return TryNode(leg.Route != null ? leg.Route[i] : i == 0 ? leg.From : leg.To, out p);
            p = new Vector3((float)leg.Path[i].X, (float)leg.Path[i].Y, (float)leg.Path[i].Z);
            return true;
        }

        private readonly Dictionary<GameObject, Transform> carrySocketOf = new Dictionary<GameObject, Transform>();

        private float lastU = float.NaN;
        private float segFraction;

        private TaskStep lastUStep;

        private float StepFraction(double now)
        {
            var step = executor.CurrentStep;
            // stopped: the forks freeze too — at the fraction of THIS step; a step begun while stopped has none yet (a
            // fraction kept from the step before would show a load picked up — ridden — before it is loaded)
            if (executor.IsWorkPaused) return ReferenceEquals(step, lastUStep) ? lastU : float.NaN;
            lastUStep = step;
            double a = executor.StepStartTime, b = executor.StepEndTime;
            if (double.IsNaN(a) || double.IsNaN(b) || b <= a) return lastU = float.NaN;
            return lastU = Mathf.Clamp01((float)((now - a) / (b - a)));
        }

        // each carried load's pivot height above its bottom, measured once per load (a renderer search every frame for every
        // vehicle is costly in a large fleet; a load turns only about the vertical, which keeps its height); forgotten
        // when the vehicle is empty
        private readonly Dictionary<GameObject, float> pivotAboveBottomOf = new Dictionary<GameObject, float>();

        private void Ride(Item item, Vector3 position, double now)
        {
            if (!(item?.vItem is GameObject go) || go == null) return;
            if (PushesCarrierOf(go, out Transform carrier))
            {
                // on its own carrier (a patient on a bed): pushed from the carrier's driver point, the move's end first
                PushCarrier(go, carrier, LeadOfMove(item));
                return;
            }
            if (PlaceOf(item) is Transform place)
            {
                go.transform.rotation = loadKeepsHeading ? LoadRotation(item, go, now) : place.rotation;
                go.transform.position = OnPlace(place, go);
                return;
            }
            if (pushSocket != null)
            {
                // pushed on the floor ahead of the person, never lifted to his hands
                go.transform.rotation = LoadRotation(item, go, now);
                go.transform.position = PushPivot(go, pivotAboveBottomOf);
            }
            else if (loadSocket != null)
            {
                Quaternion rotation = LoadRotation(item, go, now);
                // its carry socket, looked up once per load (null: none)
                if (!carrySocketOf.TryGetValue(go, out var socket))
                    carrySocketOf[go] = socket = LoadHeading.FindSocket(go.transform, carrySocketName);
                if (socket != null) LoadHeading.PlaceBySocket(go.transform, socket, loadSocket.position, rotation);
                else
                {
                    go.transform.position = loadSocket.position + Vector3.up * PivotAboveBottom(go);
                    go.transform.rotation = rotation;
                }
            }
            else go.transform.position = position + carriedItemOffset;
            go.transform.position += OnTheStack(item, go);
            if (ReferenceEquals(item, reachItem)) go.transform.position += reachOffset;   // out on the arms (reachFromTrack)
        }

        private float PivotAboveBottom(GameObject go)
        {
            if (!pivotAboveBottomOf.TryGetValue(go, out float h)) pivotAboveBottomOf[go] = h = go.transform.position.y - Bottom(go);
            return h;
        }

        // ── places side by side (a lift's carriage, a transfer car) ──────────
        // each load keeps the first place that was free when it came, until it leaves; more loads than places stand on the others
        private List<Transform> places = new List<Transform>();
        private readonly Dictionary<Item, int> placeOf = new Dictionary<Item, int>();
        private readonly List<Item> left = new List<Item>();

        private void FreePlaces(Item riding)
        {
            if (placeOf.Count == 0) return;
            left.Clear();
            foreach (var kv in placeOf) if (kv.Key != riding && !Contains(executor.Carried, kv.Key)) left.Add(kv.Key);
            foreach (var item in left) placeOf.Remove(item);
        }

        private Transform PlaceOf(Item item)
        {
            if (places.Count == 0) return null;
            if (!placeOf.TryGetValue(item, out int k))
            {
                int fewest = int.MaxValue;
                for (int i = 0; i < places.Count; i++)
                {
                    int on = 0;
                    foreach (var kv in placeOf) if (kv.Value == i) on++;
                    if (on < fewest) { fewest = on; k = i; }
                }
                placeOf[item] = k;
            }
            return places[k];
        }

        // on its place, above what already stands there
        private Vector3 OnPlace(Transform place, GameObject load) => place.position + Vector3.up * (PivotAboveBottom(load) + StackedUnder(load, place));

        // a load goes straight across between the place it waits at and its own on the vehicle: over the second half of the
        // load time, and over the first 60 % of the unload time
        private TaskStep takeStep;
        private Vector3 takeFrom;
        private Quaternion takeFromRotation;

        private void KeepTakePose(TaskStep step, Item riding)
        {
            if (places.Count == 0 || riding == null || ReferenceEquals(step, takeStep) || !(riding.vItem is GameObject go) || go == null) return;
            takeStep = step;
            takeFrom = go.transform.position;
            takeFromRotation = go.transform.rotation;
        }

        private void GlideAcross(TaskStep step, float u, Item riding)
        {
            if (places.Count == 0 || step == null || float.IsNaN(u) || step.Item == null || !placeOf.ContainsKey(step.Item)
                || !(step.Item.vItem is GameObject go) || go == null) return;
            var t = go.transform;
            if (ReferenceEquals(step.Item, riding) && ReferenceEquals(step, takeStep))
            {
                float across = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((u - 0.5f) * 2f));
                t.SetPositionAndRotation(Vector3.Lerp(takeFrom, t.position, across), Quaternion.Slerp(takeFromRotation, t.rotation, across));
            }
            else if (step.Kind == StepKind.Unload && RestOfStep(step, step.Item, out Vector3 rest))
                t.position = Vector3.Lerp(t.position, rest, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(u / 0.6f)));
        }

        // the loads of a round stand on one another in the order they were taken: the height of those under this one (0 with one load)
        private float StackedUnder(GameObject load, Transform place = null)
        {
            float h = 0f;
            foreach (Item c in executor.Carried)
            {
                if (ReferenceEquals(c.vItem, load)) break;
                if (!(c.vItem is GameObject under) || under == null || (placeOf.TryGetValue(c, out int k) ? places[k] : null) != place) continue;
                h += SizeOf(under).y;
            }
            return h;
        }

        // Its place on the loads under it. One being lifted goes up beside them and then in over them (put down: the same, back),
        // so that it does not pass through them.
        private Vector3 OnTheStack(Item item, GameObject go)
        {
            float h = StackedUnder(go);
            if (h <= 0f || !ReferenceEquals(item, stacking)) return Vector3.up * h;
            float aside = 0f;
            foreach (Item c in executor.Carried)
                if (c.vItem is GameObject other && other != null) aside = Mathf.Max(aside, SizeOf(other).x);
            return Vector3.up * (h * Mathf.Clamp01(stacked / 0.7f)) + transform.right * (aside * (1f - Mathf.Clamp01((stacked - 0.7f) / 0.3f)));
        }

        // a load's widest side on the floor, whatever its turn (x), and its height (y)
        private Vector2 SizeOf(GameObject load)
        {
            if (sizeOf.TryGetValue(load, out Vector2 size)) return size;
            float wide = 0f;
            foreach (var r in load.GetComponentsInChildren<Renderer>())
                wide = Mathf.Max(wide, new Vector2(r.bounds.size.x, r.bounds.size.z).magnitude);
            return sizeOf[load] = new Vector2(wide, Mathf.Max(0f, Top(load) - Bottom(load)));
        }

        private Item stacking;   // the load being lifted or put down, and how much of its height in the stack it has
        private float stacked;

        // each carried load's size, measured once
        private readonly Dictionary<GameObject, Vector2> sizeOf = new Dictionary<GameObject, Vector2>();

        /// <summary>Where a load stands on this member's deck now (its carry socket on the member's <c>LoadSocket</c>, else its
        /// bottom there; without a load socket at the carried-item offset), turned as the member would carry it — without
        /// moving it: a place handing a load over (<see cref="RideSocketLayout.StepHandOver"/>) draws it between there and
        /// its own socket. False without a bound member or a load.</summary>
        public bool DeckPose(GameObject load, out Vector3 position, out Quaternion rotation)
        {
            position = default; rotation = transform.rotation;
            if (executor == null || load == null) return false;
            var lt = load.transform;
            if (loadKeepsHeading) rotation = Quaternion.Euler(0f, lt.eulerAngles.y, 0f);
            foreach (var kv in placeOf)
                if (ReferenceEquals(kv.Key.vItem, load))
                {
                    if (!loadKeepsHeading) rotation = places[kv.Value].rotation;
                    position = OnPlace(places[kv.Value], load);
                    return true;
                }
            if (pushSocket != null)
            {
                if (!loadKeepsHeading) rotation = PushHeading;
                position = PushPivot(load, deckLiftOf) + Vector3.up * StackedUnder(load);
                return true;
            }
            if (loadSocket == null) { position = transform.position + carriedItemOffset + Vector3.up * StackedUnder(load); return true; }
            if (!carrySocketOf.TryGetValue(load, out var socket))
                carrySocketOf[load] = socket = LoadHeading.FindSocket(lt, carrySocketName);
            if (socket != null)
            {
                // the socket's offset from the pivot in the load's frame, turned to the deck's heading
                Vector3 local = Quaternion.Inverse(lt.rotation) * (socket.position - lt.position);
                position = loadSocket.position - rotation * local + Vector3.up * StackedUnder(load);
                return true;
            }
            if (!deckLiftOf.TryGetValue(load, out float pivotAboveBottom))
                deckLiftOf[load] = pivotAboveBottom = lt.position.y - Bottom(load);
            position = loadSocket.position + Vector3.up * (pivotAboveBottom + StackedUnder(load));
            return true;
        }

        // a handed-over load's pivot height above its bottom, measured once (DeckPose)
        private readonly Dictionary<GameObject, float> deckLiftOf = new Dictionary<GameObject, float>();

        // the load's turn on the carrier: the member's heading, or with Load Keeps Heading its own (ItemHeading: the one it
        // stood with when lifted), changed only by a face turn of the place it is held in (IFacePresentingPlace)
        private Quaternion LoadRotation(Item item, GameObject go, double now)
        {
            if (!loadKeepsHeading)
            {
                // a container with a heading of its own turns with this member: it is set down with the heading it arrives with
                Quaternion turn = pushSocket != null ? PushHeading : transform.rotation;
                if (ItemHeading.TryGet(go, out _)) ItemHeading.Set(go, turn.eulerAngles.y);
                return turn;
            }
            ItemHeading.Keep(go);
            // its heading, or a face turn still under way (cut short by leaving the bay: it ends turning on the move)
            float yaw = ItemHeading.Displayed(go, now);
            var h = Holds?.HeldBy(executor);
            if (h != null && h.Item == item && h.At?.vElement is IFacePresentingPlace place
                && place.FaceTurn(h.At, item, transform.position, out float target, out double start, out double duration))
                yaw = ItemHeading.Turning(go, target, start, duration, now);
            return Quaternion.Euler(0f, yaw, 0f);
        }

        private void Lift(float h)
        {
            if (mastInner != null) mastInner.localPosition = mastInnerRest + Vector3.up * (h / 2f);
            if (carriage != null) carriage.localPosition = carriageRest + Vector3.up * (h / 2f);
            // the AGV plate: down at the pick-up / set-down height, fully up while carrying
            if (liftPlate != null)
                liftPlate.localPosition = liftPlateRest + Vector3.up * (liftStroke * Mathf.InverseLerp(Mathf.Min(0.02f, carryLift), carryLift, h));
        }

        // legs and arms of an operator model: a stride per strideLength walked, easing to standing when still.
        // Angles about the model's lateral axis: + = backwards for a limb hanging down.
        private void Walk(bool carrying)
        {
            if (!ProceduralLimbs || (legL.t == null && armL.t == null)) return;
            float dt = Time.deltaTime;
            float target = walkStep > 1e-4f ? 1f : 0f;
            walkAmount = Mathf.MoveTowards(walkAmount, target, dt * 4f);
            float s = Mathf.Sin(walkPhase) * legSwing * walkAmount;
            float c = Mathf.Cos(walkPhase) * walkAmount;
            legL.Set(s);
            legR.Set(-s);
            shinL.Set(kneeBend * Mathf.Max(0f, -c));        // the knee bends while that foot swings forward
            shinR.Set(kneeBend * Mathf.Max(0f, c));
            bool elbows = foreL.t != null;
            float arm = carrying ? (elbows ? -35f : -70f) : 0f;
            armL.Set(arm + (carrying ? 0f : -s * 0.8f));
            armR.Set(arm + (carrying ? 0f : s * 0.8f));
            float elbow = carrying ? -55f : -8f - 10f * walkAmount;
            foreL.Set(elbow);
            foreR.Set(elbow);
        }

        /// <summary>A limb joint turned relative to its rest rotation about the model's lateral axis.</summary>
        private struct Joint
        {
            public Transform t;
            private Quaternion rest;
            private Vector3 axis;

            public static Joint Of(Transform t, Transform model) => t == null ? default : new Joint
            {
                t = t, rest = t.localRotation,
                axis = Quaternion.Inverse(t.rotation) * model.right,   // the lateral axis in the joint's own frame
            };

            public void Set(float degrees)
            {
                if (t != null) t.localRotation = rest * Quaternion.AngleAxis(degrees, axis);
            }
        }

        private float walkStep;

        private void SpinWheels(Vector3 position)
        {
            Vector3 d = position - lastPosition; d.y = 0;
            float dist = d.magnitude;
            walkStep = dist;
            if (strideLength > 0) walkPhase = (walkPhase + dist / strideLength * 2f * Mathf.PI) % (2f * Mathf.PI);
            if (dist > 0 && wheels.Count > 0)
            {
                float sign = Vector3.Dot(d, transform.forward) >= 0 ? 1f : -1f;
                foreach (var w in wheels) w.t.Rotate(Vector3.right, sign * dist / w.r * Mathf.Rad2Deg, Space.Self);
            }
            lastPosition = position;
        }

        // ── helpers ──────────────────────────────────────────────────────────

        /// <summary>The model's wheels: every active node named <c>Wheel</c> / <c>Wheel_…</c> (not inside
        /// another wheel; a <c>Wheelchair</c> is not one), with its radius
        /// = half the height of its meshes (the vertical extent of a wheel standing on its axle does not change as it
        /// spins), else <paramref name="fallbackRadius"/>.</summary>
        public static List<(Transform wheel, float radius)> FindWheels(Transform root, float fallbackRadius)
        {
            var found = new List<(Transform, float)>();
            void Walk(Transform t)
            {
                if (!t.gameObject.activeInHierarchy) return;
                if (t != root && (t.name == "Wheel" || t.name.StartsWith("Wheel_", System.StringComparison.Ordinal)))
                {
                    float r = 0;
                    foreach (var rd in t.GetComponentsInChildren<Renderer>()) r = Mathf.Max(r, rd.bounds.extents.y);
                    found.Add((t, r > 0.005f ? r : fallbackRadius));
                    return;
                }
                foreach (Transform c in t) Walk(c);
            }
            Walk(root);
            return found;
        }

        // by index: a foreach over the interface boxes its enumerator, and every view asks this per item per member per frame
        // (DrawsOnCarrier)
        private static bool Contains(IReadOnlyList<Item> list, Item it)
        {
            if (list == null) return false;
            for (int i = 0; i < list.Count; i++) if (list[i] == it) return true;
            return false;
        }

        private static float Bottom(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) return go.transform.position.y;
            float min = float.MaxValue;
            foreach (var r in rs) min = Mathf.Min(min, r.bounds.min.y);
            return min;
        }

        private static float Top(GameObject go)
        {
            float max = float.MinValue;
            foreach (var r in go.GetComponentsInChildren<Renderer>()) max = Mathf.Max(max, r.bounds.max.y);
            return max == float.MinValue ? go.transform.position.y : max;
        }

        // the first active match (a prefab may hold several looks), else any
        private static Transform FindDeep(Transform root, string n) => FindDeep(root, n, true) ?? FindDeep(root, n, false);

        private static Transform FindDeep(Transform root, string n, bool activeOnly)
        {
            if (activeOnly && !root.gameObject.activeInHierarchy) return null;
            if (root.name == n) return root;
            foreach (Transform c in root) { var r = FindDeep(c, n, activeOnly); if (r != null) return r; }
            return null;
        }

        // the leg goes to or from a storage lane's automatic point, or the member stands at one
        private bool ShelfLeg(TravelLeg leg)
        {
            bool Shelf(string id) => id != null && id.StartsWith(UnityStorageSystem.AutoLanePrefix, System.StringComparison.Ordinal);
            return leg != null ? Shelf(leg.To) || Shelf(leg.From) : Shelf(executor.Location);
        }

        private bool TryNode(string id, out Vector3 p)
        {
            p = default;
            TransportNode n = id != null ? network?.GetNode(id) : null;
            if (n == null) return false;
            p = new Vector3((float)n.X, (float)n.Y, (float)n.Z);
            return true;
        }

        private void CacheRoute(TravelLeg leg)
        {
            cachedLeg = leg;
            var points = new List<Vector3>();
            routeStart = -1;
            if (leg.Path != null)
            {
                foreach (var w in leg.Path) points.Add(new Vector3((float)w.X, (float)w.Y, (float)w.Z));
            }
            else if (leg.Route != null)
            {
                foreach (string id in leg.Route) if (TryNode(id, out Vector3 p)) points.Add(p);
                if (points.Count == leg.Route.Count) routeStart = 0;
            }
            else
            {
                if (TryNode(leg.From, out Vector3 a)) points.Add(a);
                if (TryNode(leg.To, out Vector3 b)) points.Add(b);
            }
            if (points.Count == 0) points.Add(transform.position);
            // a person's walk to / from a machine starts and ends at its entry, not inside it (a view)
            if (leg.Path == null && points.Count >= 2)
            {
                if (Entry(leg.From, out Vector3 start, out bool doorOut)) { if (doorOut) { points.Insert(0, start); if (routeStart == 0) routeStart = 1; } else points[0] = start; }
                if (Entry(leg.To, out Vector3 end, out bool doorIn)) { if (doorIn) points.Add(end); else points[points.Count - 1] = end; }
            }
            routePoints = points.ToArray();
            cumulativeLengths = new float[routePoints.Length];
            totalLength = 0f;
            for (int i = 1; i < routePoints.Length; i++)
            {
                totalLength += Vector3.Distance(routePoints[i - 1], routePoints[i]);
                cumulativeLengths[i] = totalLength;
            }
        }

        /// <summary>Position at fraction <paramref name="t"/> ∈ [0,1] of the polyline length.</summary>
        private Vector3 PointAlongRoute(float t)
        {
            if (routePoints.Length == 1 || totalLength <= 0f) return routePoints[routePoints.Length - 1];
            float target = t * totalLength;
            for (int i = 1; i < routePoints.Length; i++)
            {
                if (target <= cumulativeLengths[i])
                {
                    float segStart = cumulativeLengths[i - 1];
                    float segLen = cumulativeLengths[i] - segStart;
                    return Vector3.Lerp(routePoints[i - 1], routePoints[i], segLen > 0f ? (target - segStart) / segLen : 1f);
                }
            }
            return routePoints[routePoints.Length - 1];
        }
    }
}
