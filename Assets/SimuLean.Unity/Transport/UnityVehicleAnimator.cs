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
    /// <para><b>Forklift parts</b> (found by name, e.g. the library's <c>Art/Models/Forklift</c>): <c>MastInner</c> /
    /// <c>Carriage</c> lift the forks (each by half the fork height) — low to pick up, raised while carrying, lowered to
    /// put down, within the load / unload times — and the load rides on <c>LoadSocket</c>. <b>Wheels</b>: every node named
    /// <c>Wheel</c> or <c>Wheel_…</c> spins with the distance travelled, its radius read from its meshes (half their
    /// height), so a model with any number of wheel lines (an SPMT) needs no setting. <b>Lift AGV / SPMT parts</b>
    /// (<c>Art/Models/AGV</c>): <c>Lift</c> raises the deck by <see cref="liftStroke"/> while carrying (in step with the
    /// forks' timing).
    /// <b>Operator parts</b> (<c>Art/Models/Operator</c>): <c>Leg_L</c> / <c>Leg_R</c> and <c>Arm_L</c> / <c>Arm_R</c> swing
    /// with the distance walked (one stride every <see cref="strideLength"/> m), the knees (<c>Shin_L</c> / <c>Shin_R</c>,
    /// optional) bend while a foot swings forward, the arms go forward while carrying — with the elbows
    /// (<c>Forearm_L</c> / <c>Forearm_R</c>, optional) bent so the forearms hold the item — and the item rides on
    /// <c>CarrySocket</c>. Joints turn RELATIVE to their rest rotation about the model's lateral axis, so skinned rigs
    /// (bones with rest rotations) and rigid node models (identity rest rotations) animate alike. Nodes are looked up
    /// among the active objects first (a prefab may hold several looks, <see cref="OperatorAppearance"/>).
    /// Without them the carried items ride at <c>carriedItemOffset</c>. Nothing here feeds back into the simulation.</para>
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

        /// <summary>How a member kept under its load in a place shows its lift.</summary>
        public enum HeldLift { Lowered, Raised }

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

        public TaskExecutor Executor => executor;

        /// <summary>Swing the operator model's legs and arms procedurally (default). A <see cref="PersonAnimator"/> playing
        /// clips turns it off; the procedural swing stays the fallback for models without clips.</summary>
        public bool ProceduralLimbs { get; set; } = true;

        /// <summary>Binds this view to its executor and the network its locations are points of.</summary>
        public void Bind(TaskExecutor executor, TransportNetwork network, Vector3 carriedItemOffset)
        {
            this.executor = executor;
            this.network = network;
            this.carriedItemOffset = carriedItemOffset;
            // bound views are listed even where OnEnable does not run (a model stepped in edit mode)
            if (isActiveAndEnabled && !active.Contains(this)) active.Add(this);
            mastInner = FindDeep(transform, "MastInner"); carriage = FindDeep(transform, "Carriage"); loadSocket = FindDeep(transform, "LoadSocket") ?? FindDeep(transform, "CarrySocket");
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
        }

        // A person at a station — working there, loading or unloading its items — stands at its staff position (StaffSocket
        // / OperatorSocket, else in front of it — StationModel.StaffPosition), not at its location node, which may be inside
        // the machine (a view, the model's times are unchanged). The walks to and from it are drawn to and from
        // that position: a machine's replaces the node; a box (an EntrySocket: its node is at the door) adds the way in from
        // the door, so nobody walks through its walls.
        private Vector3 workOffset;
        /// <summary>True while a person steps to (or from) its work position (its walk is shown).</summary>
        public bool Stepping { get; private set; }
        private PersonAnimator personView;
        private bool personLooked;

        private bool IsPerson
        {
            get
            {
                if (!personLooked) { personView = GetComponentInChildren<PersonAnimator>(true); personLooked = true; }
                return personView != null;
            }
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
            throughDoor = StationModel.Position(station, StationModel.EntrySocket) != null;
            p = StationModel.StaffPosition(station, out _);
            p.y = node.y;
            return true;
        }

        private Vector3 WorkOffset(TravelLeg leg, Vector3 at)
        {
            Stepping = false;
            if (leg != null || !IsPerson) { workOffset = Vector3.zero; return workOffset; }   // a walk: its route is drawn as is
            var station = StationAt(executor.Location);
            workOffset = Vector3.zero;
            if (station == null) return workOffset;
            Vector3 spot = StationModel.StaffPosition(station, out Vector3 face);
            workOffset = spot - at; workOffset.y = 0f;   // the walk ended there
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
            if (leg == null)
            {
                if (TryNode(executor.Location, out Vector3 at))
                {
                    // a member on a walk grid stays on its floor: a rack level's point is reached by its lift
                    if (executor.TravelModel is GridTravel grid) { reach = Mathf.Max(0f, at.y - (float)grid.Grid.Y); at.y = (float)grid.Grid.Y; }
                    position = at;
                }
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
                // a new segment: the heading it turns from is the one it has now
                if (!ReferenceEquals(leg, turnLeg) || leg.SegmentIndex != turnSegment)
                {
                    turnLeg = leg; turnSegment = leg.SegmentIndex; turnFrom = transform.rotation;
                }
                if (!keepHeading && dir.sqrMagnitude > 1e-6f)
                {
                    var heading = Quaternion.LookRotation(dir.normalized, Vector3.up) * Quaternion.Euler(0, yawOffset, 0);
                    // turning on the spot at the node takes the engine's turn time: it rotates, not snaps
                    transform.rotation = executor.IsWorkPaused && leg.SegmentTurnTime > 0 && now < leg.SegmentStartTime
                        ? transform.rotation
                        : LoadHeading.TurnPose(turnFrom, heading, leg.SegmentStartTime, leg.SegmentTurnTime, now);
                }
            }
            else
            {
                if (!ReferenceEquals(leg, cachedLeg)) CacheRoute(leg);
                float t = (float)leg.Fraction(now);
                // kinematic travel (axes with acceleration): the position follows the axis profiles, not the time fraction
                if (executor.TravelModel is AxisTravel && routePoints.Length == 2 && leg.Path == null)
                    position = AxisLegPath.Along(executor.TravelModel, leg, routePoints[0], routePoints[1], now);
                else position = PointAlongRoute(t);
                Vector3 dir = PointAlongRoute(Mathf.Min(1f, t + 0.01f)) - PointAlongRoute(t);
                dir.y = 0;
                if (!keepHeading && dir.sqrMagnitude > 1e-6f)
                    transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up) * Quaternion.Euler(0, yawOffset, 0);
            }
            // a person walking straight to or from a shelf location (a storage lane's automatic point, at its level's height)
            // walks on the floor it lives on and reaches up: never up into the air; other raised points (a platform) keep
            // their height
            if (IsPerson && executor.TravelModel is StraightTravel && ShelfLeg(leg) && TryNode(executor.HomeNode, out Vector3 home))
                position.y = home.y;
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
            bool onFloor = PlaceDrawsHeld(out _);   // the place draws the load (the one rule, Draws)
            if (onFloor) lift = emptyLift;
            Lift(lift);
            Walk(executor.Carried.Count > 0 || riding != null);

            if (executor.Carried.Count == 0 && riding == null) { pivotAboveBottomOf.Clear(); carrySocketOf.Clear(); }
            foreach (Item carried in executor.Carried)
                if (!(onFloor && ReferenceEquals(carried.vItem, heldLoad))) Ride(carried, position, now);
            if (riding != null && !Contains(executor.Carried, riding)) Ride(riding, position, now);
        }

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

        // the turn of the segment being driven (traffic): the leg and segment it was taken for, and the heading it starts from
        private TravelLeg turnLeg;
        private int turnSegment = -1;
        private Quaternion turnFrom = Quaternion.identity;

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
            if (loadSocket != null)
            {
                Quaternion rotation = LoadRotation(item, go, now);
                // its carry socket, looked up once per load (null: none)
                if (!carrySocketOf.TryGetValue(go, out var socket))
                    carrySocketOf[go] = socket = LoadHeading.FindSocket(go.transform, carrySocketName);
                if (socket != null) { LoadHeading.PlaceBySocket(go.transform, socket, loadSocket.position, rotation); return; }
                if (!pivotAboveBottomOf.TryGetValue(go, out float pivotAboveBottom))
                    pivotAboveBottomOf[go] = pivotAboveBottom = go.transform.position.y - Bottom(go);
                go.transform.position = loadSocket.position + Vector3.up * pivotAboveBottom;
                go.transform.rotation = rotation;
            }
            else go.transform.position = position + carriedItemOffset;
        }

        // the load's turn on the carrier: the member's heading, or with Load Keeps Heading its own (ItemHeading: the one it
        // stood with when lifted), changed only by a face turn of the place it is held in (IFacePresentingPlace)
        private Quaternion LoadRotation(Item item, GameObject go, double now)
        {
            if (!loadKeepsHeading)
            {
                // a container with a heading of its own turns with this member: it is set down with the heading it arrives with
                if (ItemHeading.TryGet(go, out _)) ItemHeading.Set(go, transform.eulerAngles.y);
                return transform.rotation;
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
            if (leg.Path != null)
            {
                foreach (var w in leg.Path) points.Add(new Vector3((float)w.X, (float)w.Y, (float)w.Z));
            }
            else if (leg.Route != null)
            {
                foreach (string id in leg.Route) if (TryNode(id, out Vector3 p)) points.Add(p);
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
                if (Entry(leg.From, out Vector3 start, out bool doorOut)) { if (doorOut) points.Insert(0, start); else points[0] = start; }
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
