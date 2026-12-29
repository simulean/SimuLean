using System;
using System.Collections.Generic;
using SimuLean.Collections;
using SimuLean.Resources;
using UnityEngine;

namespace SimuLean.Unity
{
    // TeamTravel and PhysicsEstimate are in Serialization/Extractors/ExtractionRules.cs (with the travel they map to);
    // the team's config is built by UnityResourceTeamExtractor

    /// <summary>A member of a resource team (an operator, a vehicle…).</summary>
    [Serializable]
    public class ResourceMemberSpec
    {
        [Tooltip("Member name (empty = team name + number).")]
        public string name = "";
        [Tooltip("The member's properties (skills, attributes) used by the requirements and the order rules, 'name = expression' " +
                 "evaluated when the member is built (e.g. skill = 'welding', level = 3); text in quotes.")]
        [SimuLean.Unity.SimuLeanExpression("memberProperty", Records = true)]
        public List<string> properties = new List<string>();
        [Tooltip("Its own load / unload times (transport), used unless the element overrides them — seconds with the team's Physical units, else model time units.")]
        [Min(0)] public float loadTime;
        [Min(0)] public float unloadTime;
        [Tooltip("Where its view appears: its own place — e.g. two robots of one team in two cells. Empty = the team's " +
                 "transform. Members moving on the network go to their home node.")]
        public Transform spawnPoint;
        [Tooltip("An object already in the scene that this member moves instead of the team's Member Prefab: the carriage of a " +
                 "lift's model, a crane's hoist. It keeps the place it has relative to the member's home node and goes back to it after the run.")]
        public Transform view;
        [Tooltip("Network, Straight or Axes travel: the node it starts at and goes back to (Return Home); a crane on a rail starts " +
                 "at its own. Empty = the team's next free parking node, else the team's Home Node.")]
        public UnityTransportNode homeNode;
        [Tooltip("A team on a rail (Use Rail): the stretch it serves, from / to along the rail's axis, measured from the " +
                 "team's position (m); To not above From = the whole rail.")]
        public float zoneFrom, zoneTo;
        [Tooltip("Network travel under traffic control: its own body length (m); 0 = the team's Vehicle Length.")]
        [Min(0f)] public float vehicleLength;
        [Tooltip("A team on a rail with level crossings: its own legs, pairs From, To of offsets along the rail's axis from its " +
                 "position (m); empty = the rail's Legs.")]
        public float[] legs = new float[0];
    }

    /// <summary>A team's rail (<c>rail.*</c>): its members stand along one axis in their order, never pass and keep the gap
    /// apart (two stacking cranes on one block, the quay cranes along a ship). Positions are measured from the team's
    /// position along the axis.</summary>
    [Serializable]
    public class TeamRailSpec
    {
        [Tooltip("The world axis the rail runs along (X or Z; Y for a vertical rail).")]
        public SimuLean.Resources.RailAxis axis = SimuLean.Resources.RailAxis.X;
        [Tooltip("The smallest distance between two neighbours' positions: their bodies and the safety distance (m).")]
        [Min(0f)] public float gap;
        [Tooltip("The rail's ends along its axis, from the team's position (m); To not above From = open ends.")]
        public float from, to;
        [Tooltip("A member gets only the work whose pick-up (and known drop) lies in its zone (the members' Zone From / To).")]
        public bool assignByZone = true;
        [Tooltip("At the run's start each member stands at a point drawn uniformly in its zone (within the rail's ends, the " +
                 "gap apart in rail order), from its own random stream, instead of at its home. Off: at its home.")]
        public bool startInZone;
        [Tooltip("Level crossings: Transport Nodes where a vehicle lane crosses this rail. A member's leg over one closes it: the " +
                 "vehicles wait (CROSSING_WAIT); a move that would bring a leg over one a vehicle is on waits for it to clear.")]
        public List<UnityTransportNode> crossings = new List<UnityTransportNode>();
        [Tooltip("The members' legs: pairs From, To of offsets along the axis from a member's position (m), e.g. a quay crane's " +
                 "two land legs -9, -7, 7, 9; widen them by half a vehicle's width. Empty: no legs, no crossing is closed.")]
        public float[] legs = new float[0];
        [Tooltip("Lanes: the name of a member property (e.g. level) whose value is the member's lane. Members with different " +
                 "values run on separate tracks of this rail (one shuttle per level of an aisle) and pass each other freely; " +
                 "those with the same value keep their order and the gap. Every member needs the property; route each " +
                 "lane's work to its members by a requirement on it. Empty: one track.")]
        public string laneKey = "";
    }

    /// <summary>
    /// A resource team in the scene its members and the dispatcher that hands
    /// them to the elements asking for them — for their process or to carry their items (each element's
    /// <c>Resources</c> section). Priority rule = the request order and the resource order (list orders; empty = FIFO
    /// if available). Driven by <see cref="UnitySimClock"/>: built before the elements initialise, started after them.
    /// Its inspector shows each member's state, utilisation and tasks in Play mode. With <b>Network</b> travel the
    /// members are spatial (vehicles, operators walking): they start at the home node, travel on the scene's
    /// <see cref="UnityTransportNetwork"/> at the team speed, and get a GameObject each (prefab or a box) animated
    /// by <see cref="UnityVehicleAnimator"/> — or, for a prefab with a gantry, <see cref="CraneResourceView"/>, and with a
    /// 6-axis arm, <see cref="RobotArmView"/>.
    /// </summary>
    [SimuLeanTool(SimuLeanToolCategories.Resources, "Resource Team", Order = 45,
        Description = "Operators (and later vehicles) assigned to stations for their process or to carry their items, by a priority rule")]
    [AddComponentMenu("SimuLean/Resource Team")]
    [SelectionBase]   // its members' edit-mode preview selects the team
    public class UnityResourceTeam : MonoBehaviour, IViewState
    {
        [Tooltip("Name of the team in the model (empty = the GameObject name).")]
        public string teamName = "";

        [Tooltip("The members of the team (operators, vehicles, cranes) with their skills and load / unload times.")]
        public List<ResourceMemberSpec> members = new List<ResourceMemberSpec>();

        [Tooltip("Which request is served first (order by a request field: priority, age, count…, or a formula: priority * 10 + age). Empty = first come, first served: " +
                 "the jobs' Priority orders the queue only with an order by it (priority desc); preemption uses it always.")]
        public ListQuerySpec requestOrder = new ListQuerySpec();

        [Tooltip("Named orders (name = query text, e.g. Urgent = |priority desc, Nearest = |distance). Request Order Name or " +
                 "Resource Order Name may name one instead of the order written in place, which makes the order a choice for the " +
                 "Experimenter / optimiser.")]
        public List<NamedOrder> namedOrders = new List<NamedOrder>();
        [Tooltip("Optional: the named order used as the request order (overrides Request Order), or rule:Type - a dispatch rule " +
                 "(a class implementing IDispatchRule in Assets/SimuLean.UserLogic) that scores each pending request.")]
        public string requestOrderName = "";
        [Tooltip("The dispatch rule's parameters (its [RuleParameter] fields) and their values.")]
        public List<RuleParameterValue> ruleParameters = new List<RuleParameterValue>();

        [Tooltip("Which free member gets a request (order by a member field: idleTime, utilization, tasks, distance, a property…). Empty = longest idle first.")]
        public ListQuerySpec resourceOrder = new ListQuerySpec();
        [Tooltip("Optional: the named order used as the resource order (overrides Resource Order), e.g. Nearest = |distance " +
                 "against LongestIdle = (empty), for a study to compare.")]
        public string resourceOrderName = "";
        [Tooltip("Who chooses: Task First (default) = each request, in request order, its best free member; Resource First = each " +
                 "free member its best request (a request order |distance = the nearest task); Batch = the free members and the " +
                 "waiting single-member requests matched at once (least total distance, or best total score of the assignment rule).")]
        public SimuLean.Resources.AssignmentMode assignment = SimuLean.Resources.AssignmentMode.TaskFirst;
        [Tooltip("Batch: the waiting requests are matched at every multiple of this period (0 = at every request or freed member; so is a planner asked) — " +
                 "seconds with the team's Physical units, else model time units.")]
        [Min(0)] public float batchPeriod = 0;
        [Tooltip("Batch: an assignment rule (a class implementing IAssignmentRule) scoring each pair of a request and a free member; " +
                 "empty = the member's distance to the request. Its parameters go in Rule Parameters.")]
        public string assignmentRule = "";
        [Tooltip("Batch: a planner (asked at every Batch Period; 0 = at every change) that decides the batch in place of the distance or the assignment rule - a class " +
                 "implementing IFleetPlanner in Assets/SimuLean.UserLogic, or a program (Python…) registered on this computer (SimuLean window > Settings > Planners), by its " +
                 "name. Empty = none. When you need one: Assets/Docs/Planners.md.")]
        public string planner = "";
        [Tooltip("The planner's parameters and their values; one not listed keeps the planner's own value.")]
        public List<RuleParameterValue> plannerParameters = new List<RuleParameterValue>();
        [Tooltip("With a planner, or a study that compares one with none (required, above 0): a task the planner leaves out for longer than this is given by the team itself, " +
                 "ahead of the plan - seconds with the team's Physical units, else model time units.")]
        [Min(0)] public float longestWait = 0;
        [Tooltip("With a planner: the simulated time between asking for a plan and following it (0 = at once) - seconds with the team's Physical units, " +
                 "else model time units. Meanwhile the plan before is followed.")]
        [Min(0)] public float planLatency = 0;
        [Tooltip("With a planner that is told of work before it is ready: how wrong the times it is told are (0 = the expected ones; 0.3 = off by about 30 % of the time to go).")]
        [Min(0)] public float announcementError = 0;

        [Tooltip("How much each member carries, in the unit of the Load Size of what it carries (boxes, kilos); 0 = one load per trip.")]
        [Min(0)] public float capacity = 0;
        [Tooltip("With a capacity and no planner: which loads a member takes together. None: one per trip. Same Pick Up: the others that wait at " +
                 "the same place, in request order, while they fit. Any Pick Up: it goes on to other pick-ups until it is full or nothing " +
                 "waits, then delivers.")]
        public SimuLean.Resources.RoundRule rounds = SimuLean.Resources.RoundRule.None;
        [Tooltip("How long a member that is not full waits at its last pick-up for more loads, once in a round (0 = it leaves with what there is) - " +
                 "seconds with the team's Physical units, else model time units.")]
        [Min(0)] public float fillWait = 0;
        [Tooltip("Off: the wait is one in a round, at the last pick-up. On: up to that long at each place it picks up at, while it has room; " +
                 "then it goes on to the place of the first request in the Request Order.")]
        public bool waitAtEachPickUp = false;
        [Tooltip("In which order a round puts its loads down. Nearest: the nearest place first, then the nearest to that one. As Loaded: in the order " +
                 "they were loaded. Last Loaded First: only what is at the door comes out (a lorry unloaded from behind).")]
        public SimuLean.Resources.DropOrder dropOrder = SimuLean.Resources.DropOrder.Nearest;
        [Tooltip("Collecting while it delivers: the most a round may be lengthened in all, in metres, for loads that wait anywhere; at every stop it looks again. " +
                 "0 = only what is on its way. -1 = it collects nothing once it delivers. The drops it had keep their order. Not used with a planner.")]
        [Min(-1)] public float maxDetour = -1;
        [Tooltip("Only loads for the same place in a round (a lift that serves one level per trip).")]
        public bool oneDrop = false;

        [Header("Travel")]
        [Tooltip("Straight (default): the members go in straight lines between the elements at the team speed, no obstacles (as " +
                 "a mobile resource); each element without a location gets a point in front of it. Abstract: no " +
                 "position, travel takes no time (or the element's defined travel time); the members stand at the team. " +
                 "Network: on the transport network. Grid: around obstacles (walk grid, A*).")]
        public TeamTravel travel = TeamTravel.Straight;
        [Tooltip("Network travel: the network (empty = the scene's).")]
        public UnityTransportNetwork network;
        [Tooltip("Network travel under traffic control: one vehicle per track (the network's capacity, or the track's own) and, " +
                 "when the network reserves its nodes, per node; vehicles wait at nodes, deadlocks are resolved and counted.")]
        public bool traffic;
        [Tooltip("Traffic control: what the members do about deadlocks. Resolve (default): drive on; a deadlock is resolved when it " +
                 "forms (the vehicle closing it is let through) and counted. Avoid: enter a node only when the traffic can " +
                 "still be scheduled to rest, else wait — it needs the network's Node Capacity (1) and one-way aisles; entries it " +
                 "cannot certify are counted (uncertified_entries).")]
        public SimuLean.Resources.TrafficDeadlocks trafficDeadlocks = SimuLean.Resources.TrafficDeadlocks.Resolve;
        [Tooltip("Network travel: the way a member takes: the shortest, or the one that takes it the least time at the speed it has " +
                 "(not the same where the network's tracks have speed limits).")]
        public SimuLean.Resources.RouteCriterion routeBy = SimuLean.Resources.RouteCriterion.Distance;
        [Tooltip("Traffic control: time to turn 90° on the spot at a node where the heading changes (in proportion for other " +
                 "angles); 0 = turning takes no time. Seconds with Physical units, else model time units.")]
        [Min(0f)] public float turnTime;
        [Tooltip("Traffic control: the vehicles drive either end first (a container AGV with all-wheel steer): a turn takes the " +
                 "smaller angle to either end, so a vehicle backs out of a dead end (a rack bay, a parking spur) instead of " +
                 "turning round, and its view drives it backwards.")]
        public bool bidirectional;
        [Tooltip("Traffic control on reserved nodes (the network's Node Capacity): a member's body length behind its point (m); 0 = " +
                 "a point. A member holds every node behind it within its length plus the gap and gives each up as its tail " +
                 "clears it, so vehicles queue nose to tail. A member's own Vehicle Length goes first.")]
        [Min(0f)] public float vehicleLength;
        [Tooltip("Traffic control on reserved nodes: the clear distance a member keeps behind its tail to the next vehicle (m).")]
        [Min(0f)] public float vehicleGap;
        [Tooltip("Traffic control: a member whose route meets a closed level crossing takes another way round it when there is " +
                 "one, else waits and looks again when a crossing opens or closes. Counted as reroutes.")]
        public bool rerouteAtCrossings;
        [Tooltip("With Re-route Around Closed Crossings: a member still waiting at a closed crossing after this time looks for " +
                 "another way again (0 = only when a crossing changes). Seconds with Physical units, else model time units.")]
        [Min(0f)] public float rerouteRetry;
        [Tooltip("Matrix travel: the distance matrix.")]
        public UnityTravelMatrix matrix;
        [Tooltip("Grid travel: the walkable area (free movement around obstacles, paths by A*).")]
        public UnityWalkGrid walkGrid;
        [Tooltip("Unity Physics travel: the model estimating distances (uses this team's walk grid / matrix / network).")]
        public PhysicsEstimate physicsEstimate = PhysicsEstimate.Grid;
        [Tooltip("Unity Physics travel: the measured times, fitted (Travel Calibration tool) — required for headless runs.")]
        public TravelCalibrationAsset calibration;
        [Tooltip("Axes travel: max speed per axis (Unity x, y = vertical, z); 0 = the axis does not move.")]
        public Vector3 axisSpeed = new Vector3(1f, 0.5f, 1f);
        [Tooltip("Axes travel: acceleration per axis (0 = instant).")]
        public Vector3 axisAccel = Vector3.zero;
        [Tooltip("Axes travel: axes move one after the other (else together: the slowest axis decides).")]
        public bool axesSequential;
        [Tooltip("Spatial travel: node where the members start (Straight travel: empty = the team's position).")]
        [SimuLeanHelp("A Transport Node of the scene's network. Straight travel uses it too (the members start there and, with " +
                      "returnHome, go back there); Straight without one: the team's own position; Network without one: the network's first node.")]
        public UnityTransportNode homeNode;
        [Tooltip("Network or Straight travel: parking nodes the members share, one member each. Members without a home of their own start " +
                 "on them in order; with Return Home a member goes after each task to the nearest free one instead of its " +
                 "home (spread over the floor, not stacked on one node).")]
        public List<UnityTransportNode> parkingNodes = new List<UnityTransportNode>();
        [Tooltip("Spatial travel: after each task a member walks back to the home node and is free only there (a waiting point). " +
                 "Off: a free member waits where its last task ended.")]
        public bool returnHome;
        [Tooltip("Network or Straight travel with Parking Nodes: a freed member with nothing to do drives to the nearest free " +
                 "parking node and stays available on the way (any request takes it). Replaces Return Home's walk.")]
        public bool parkWhenIdle;
        [Tooltip("Spatial travel: a task already given to a member that must wait before it starts is waited for where it " +
                 "starts — the member travels there empty at once, then waits. Off: it waits where it is.")]
        public bool approachBeforeStart;
        [Tooltip("Spatial travel: a member carrying to or fetching from an element riding on another member (a crane's platform) " +
                 "goes to its place when it sets off, and under traffic control re-plans on its way when that member moves. " +
                 "Off: the place of when the move was given, then on from there.")]
        public bool followRiders;
        [Tooltip("The members have batteries (the Energy settings): they use energy driving and working and charge at the " +
                 "chargers. Off: no energy (setting any Energy value turns it on).")]
        public bool useEnergy;
        [Tooltip("Batteries and the charging policy (used with Use Energy).")]
        public TeamEnergySpec energy = new TeamEnergySpec();
        [Tooltip("After each task a member is not free until it is turned round — a bay or a bed cleaned, a vehicle readied: " +
                 "the Turnaround's time, with its crew when it names a team. The member shows SETUP meanwhile " +
                 "(WAITING_FOR_RESOURCE while its crew comes). Off: free at once (setting any Turnaround value turns it on).")]
        public bool useTurnaround;
        [Tooltip("The turnaround after each task (used with Use Turnaround): its time and its optional crew.")]
        public TeamTurnaroundSpec turnaround = new TeamTurnaroundSpec();
        [Tooltip("Axes or Straight travel: the members share one rail (Rail), stand along it in their order and never pass; " +
                 "a move waits (ZONE_WAIT) for the stretch it sweeps. Off: no rail.")]
        public bool useRail;
        [Tooltip("The rail (used with Use Rail) and, per member, its zone (Zone From / To).")]
        public TeamRailSpec rail = new TeamRailSpec();
        [Tooltip("A member's breakdown or shift end (an Immediate stop) during work that has a preemption mode: Hand Over = the " +
                 "work goes back to the queue and any member that meets the requirements takes it (default); Wait For Same = it " +
                 "waits, paused, for that member. Work without a preemption mode keeps its member through the stop.")]
        public SimuLean.Resources.ResourceStopPolicy jobOnMemberStop = SimuLean.Resources.ResourceStopPolicy.HandOver;
        [Tooltip("Spatial travel: speed — distance per second with Physical units, else distance per model time unit.")]
        [Min(0.0001f)] public float speed = 1f;
        [Tooltip("Spatial travel: the speed while a member carries something; 0 = the same as Speed.")]
        [Min(0f)] public float speedLoaded;
        [Tooltip("Units of the speeds, accelerations and the members' load / unload times. Model: per model time unit (the clock's " +
                 "Time Unit). Physical: per second (m/s, s), converted with the clock's Time Unit at build — e.g. 1.2 m/s in a 1 h model.")]
        public SimuLean.Serialization.ResourceUnits units = SimuLean.Serialization.ResourceUnits.Model;

        /// <summary>The speed in distance per model time unit (the clock's unit applied to physical units).</summary>
        public float SimSpeed
        {
            get
            {
                double unit = UnitySimClock.Instance != null && UnitySimClock.Instance.TimeUnitSeconds > 0 ? UnitySimClock.Instance.TimeUnitSeconds : 1.0;
                return units == SimuLean.Serialization.ResourceUnits.Physical ? (float)(speed * unit) : speed;
            }
        }

        [Header("Visualization")]
        [Tooltip("The look of each member: a library model, a prefab or an object of the scene (a tractor with its carts under it makes a train that bends in the turns). Empty = a box.")]
        public GameObject memberPrefab;
        [Tooltip("Gantries already in the scene driven by the members, in order (e.g. a gantry stacker's own gantry). " +
                 "Members without one get the member prefab; a prefab with a gantry (GantryRig / Head) is fitted to the team's points.")]
        public List<GantryRig> craneRigs = new List<GantryRig>();
        [Tooltip("Unity Physics travel: where a carried item rides relative to its member (local, m; default 0.75 m up).")]
        public Vector3 carriedItemOffset = new Vector3(0f, 0.75f, 0f);
        [Tooltip("Show the members in Play mode (spatial teams move; abstract ones stand at the team or their spawn point).")]
        public bool showMembers = true;
        [Tooltip("A member's load keeps its world heading while the member turns under it (a robot under a shelf pod): it " +
                 "keeps the heading it stood with when lifted, stands with it where it is set down, and turns only at a " +
                 "station that presents a face (a Picking Station's face turn, over that turn's time). Off (default): the " +
                 "load turns with the member.")]
        public bool loadKeepsHeading;
        [Tooltip("Rail vehicles that reach sideways (a tote shuttle's telescopic arms): each member's body stays on its track - " +
                 "the line through its home node along the heading it keeps - and its load, with the model's Arms / ArmTip, " +
                 "reaches across to the place it takes it from or sets it down at (a lane point beside the aisle). Off " +
                 "(default): the body goes to the point. View only.")]
        public bool reachFromTrack;
        [Tooltip("With Use Energy: a small battery bar over each member, and the Lamp of a charger model standing on a charger " +
                 "node lit while a member charges there (views only; off by default).")]
        public bool showBatteries;
        [Tooltip("Crane members (a travelling gantry, a quay crane): keep the model's size, the trolley's travel, a part turned " +
                 "while idle (a boom raised). Defaults: fitted to the points it works at, nothing turned.")]
        public CraneViewOptions craneView = new CraneViewOptions();

        private readonly List<GameObject> memberViews = new List<GameObject>();
        private SimuLean.Transport.TransportNetwork builtNetwork;

        public UnityTransportNetwork Network => network != null ? network : UnityCompat.FindAny<UnityTransportNetwork>();

        public string TeamName => string.IsNullOrEmpty(teamName) ? gameObject.name : teamName;

        /// <summary>The dispatcher (null before the run initialises).</summary>
        public ResourceDispatcher Dispatcher { get; private set; }

        /// <summary>The members built for the current run.</summary>
        public IReadOnlyList<TaskExecutor> Executors => executors;

        /// <summary>The member a view of this team stands for (the view or an object under it; the member views carry the
        /// member's name); null when it is none of them.</summary>
        public TaskExecutor ExecutorOf(GameObject view)
        {
            for (var t = view != null ? view.transform : null; t != null && t != transform; t = t.parent)
                foreach (var ex in executors)
                    if (ex != null && ex.Name == t.name) return ex;
            return null;
        }
        private readonly List<TaskExecutor> executors = new List<TaskExecutor>();

        /// <summary>Builds the dispatcher and its members (before the elements initialise).</summary>
        /// <summary>
        /// Binds the team the model factory built for this run (scene runs build the whole model from the scene's config,
        /// as headless runs do): its dispatcher and members, and the model's points / network for the member views.
        /// </summary>
        public void Bind(ResourceDispatcher dispatcher, SimuLean.Transport.TransportNetwork points)
        {
            Dispatcher = dispatcher;
            executors.Clear();
            if (dispatcher != null) executors.AddRange(dispatcher.Members);
            builtNetwork = travel != TeamTravel.Abstract ? points : null;
            if (travel == TeamTravel.UnityPhysics)
            {
                var sim = UnitySimClock.Instance;
                if (sim != null && sim.RunAsFastAsPossible)
                {
                    Debug.LogWarning($"[SimuLean] Resource team '{TeamName}' moves with Unity physics: maximum speed is turned off for this run.");
                    sim.RunAsFastAsPossible = false;
                }
            }
        }

        /// <summary>The run started: one view per spatial member.</summary>
        public void OnRunStarted() { SpawnMemberViews(); AddBatteryViews(); }

        /// <summary>
        /// The run is cleared (Restart / Stop): the item views its members carry and the member views go, as the
        /// elements' (they stayed in the scene, the member views still pointing at the old model).
        /// </summary>
        public void ClearViews()
        {
            foreach (var ex in executors)
                foreach (var item in ex.Carried)
                    if (item?.vItem is GameObject carried && carried != null) UnityCompat.DestroyObject(carried);
            RemoveViews();
        }

        private void RemoveViews()
        {
            foreach (var go in memberViews) if (go != null) UnityCompat.DestroyObject(go);
            memberViews.Clear();
            foreach (var (own, shown) in standIns) if (own != null) own.SetActive(shown);
            standIns.Clear();
        }

        // the scene's objects that members move (ResourceMemberSpec.view), hidden while a run draws them on their member
        private readonly List<(GameObject own, bool shown)> standIns = new List<(GameObject, bool)>();

        // one object, one member; and never what holds the team, which hiding would switch off
        private bool CanMove(Transform own, int member)
        {
            if (own == null) return false;
            string why = transform.IsChildOf(own) ? "holds the team itself" : standIns.Exists(s => s.own == own.gameObject) ? "is moved by another member" : null;
            if (why != null) Debug.LogWarning($"[SimuLean] Resource team '{TeamName}': the View of member '{executors[member].Name}', '{own.name}', {why}; the member is drawn as if it had none.", this);
            return why == null;
        }

        // A member that moves an object of the scene: a point at its home node with a copy of the object where it stands,
        // so that the scene's own is never moved nor taken out of its model.
        private GameObject MemberOf(Transform own, int member)
        {
            string home = executors[member].HomeNode;   // its own, a parking place or the team's: the engine's choice
            var at = home != null ? builtNetwork.GetNode(home) : null;
            var go = new GameObject();
            go.transform.SetPositionAndRotation(at != null ? new Vector3((float)at.X, (float)at.Y, (float)at.Z) : own.position, own.rotation);
            var copy = Instantiate(own.gameObject, own.position, own.rotation, go.transform);
            copy.name = "View";
            copy.transform.localScale = own.lossyScale;
            standIns.Add((own.gameObject, own.gameObject.activeSelf));
            own.gameObject.SetActive(false);
            copy.SetActive(true);
            return go;
        }

        /// <summary>The object of the scene that member <paramref name="member"/> moves (<see cref="ResourceMemberSpec.view"/>), or null.</summary>
        public Transform ViewOf(int member) => member >= 0 && member < members.Count ? members[member]?.view : null;

        /// <summary>The members' views of this run, in member order (a scene gantry a member drives — <see cref="craneRigs"/> —
        /// is its view; null for a member not drawn): empty before the run or with <see cref="showMembers"/> off.</summary>
        public IReadOnlyList<GameObject> MemberViews
        {
            get
            {
                var byName = new Dictionary<string, GameObject>();
                foreach (var go in memberViews) if (go != null) byName[go.name] = go;
                var views = new List<GameObject>(executors.Count);
                for (int i = 0; i < executors.Count; i++)
                {
                    GantryRig rig = craneRigs != null && i < craneRigs.Count ? craneRigs[i] : null;
                    views.Add(rig != null && showMembers && builtNetwork != null ? rig.gameObject
                              : byName.TryGetValue(executors[i].Name, out var go) ? go : null);
                }
                return views;
            }
        }

        /// <summary>What the team shows now: its travel, and per member its view, where it stands and the member's view's
        /// own state (a stacker crane's carriage). Read-only.</summary>
        public void DescribeView(ViewState view)
        {
            view.Set("travel", travel.ToString());
            if (!showMembers) view.Set("shown", false);
            var views = MemberViews;
            for (int i = 0; i < executors.Count; i++)
            {
                var go = views[i];
                var part = new ViewPart { Name = executors[i].Name, Role = "member", View = go, Executor = executors[i],
                                          At = go != null ? go.transform.position : transform.position };
                if (go != null)
                    foreach (var own in go.GetComponents<IViewState>())
                    {
                        var sub = new ViewState();
                        own.DescribeView(sub);
                        part.Values.AddRange(sub.Values);
                    }
                view.Parts.Add(part);
            }
        }

        // One animated GameObject per spatial member (views only: skipped headless).
        /// <summary>Where member <paramref name="member"/>'s view appears: its spawn point, else the team's transform.</summary>
        public Transform SpawnPointOf(int member)
            => member >= 0 && member < members.Count && members[member] != null && members[member].spawnPoint != null
                ? members[member].spawnPoint : transform;

        private void SpawnMemberViews()
        {
            var preview = transform.Find("MembersPreview");   // the editor's preview of the members gives way to the run's
            if (preview != null) UnityCompat.DestroyObject(preview.gameObject);
            RemoveViews();
            if (!showMembers) return;
            if (builtNetwork == null) { SpawnStandingViews(); return; }
            for (int i = 0; i < executors.Count; i++)
            {
                var ex = executors[i];
                GantryRig rig = craneRigs != null && i < craneRigs.Count ? craneRigs[i] : null;
                if (rig != null)
                {
                    // A gantry already in the scene (e.g. a gantry stacker's): the member drives it.
                    var sceneView = rig.GetComponent<CraneResourceView>();
                    Bind(sceneView != null ? sceneView : rig.gameObject.AddComponent<CraneResourceView>(), ex, rig);
                    continue;
                }
                GameObject go;
                // its own spawn point, else the team's transform
                Transform spawn = SpawnPointOf(i);
                if (CanMove(ViewOf(i), i)) go = MemberOf(ViewOf(i), i);
                else if (memberPrefab != null) go = Instantiate(memberPrefab, spawn.position, spawn.rotation);
                else
                {
                    // a box standing on the floor (the member's pivot is its ground point)
                    go = new GameObject();
                    go.transform.SetPositionAndRotation(spawn.position, spawn.rotation);
                    var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    box.transform.SetParent(go.transform, false);
                    box.transform.localPosition = new Vector3(0f, 0.25f, 0f);
                    box.transform.localScale = new Vector3(0.8f, 0.5f, 1.2f);
                }
                go.name = ex.Name;
                go.transform.SetParent(transform, worldPositionStays: true);
                memberViews.Add(go);
                // before the views find the joints; on a child for members that push a carrier (a porter with a bed)
                var look = go.GetComponentInChildren<OperatorAppearance>(true);
                if (look != null) look.ForMember(i);

                if (travel == TeamTravel.UnityPhysics)
                {
                    var member = go.GetComponent<PhysicsTravelMember>();
                    if (member == null) member = go.AddComponent<PhysicsTravelMember>();
                    member.carriedOffset = carriedItemOffset;
                    member.Bind(ex, builtNetwork, SimSpeed);
                    continue;
                }
                // an AS/RS stacker crane (a carriage with forks on a mast, no forklift mast): runs along its aisle
                if (StackerCraneView.IsStackerCrane(go.transform))
                {
                    var stacker = go.GetComponent<StackerCraneView>();
                    (stacker != null ? stacker : go.AddComponent<StackerCraneView>()).Bind(ex, builtNetwork);
                    continue;
                }
                ICraneRig crane = FitCrane(go);
                if (crane != null)
                {
                    var view = go.GetComponent<CraneResourceView>();
                    if (view == null) view = go.AddComponent<CraneResourceView>();
                    view.Apply(craneView);
                    Bind(view, ex, crane);
                    continue;
                }
                // A level-luffing crane (nodes Slew / Jib): its hook follows the member's axes; travel, slew and luff
                // are solved.
                var luffing = go.GetComponent<LevelLuffingCraneView>();
                if (luffing == null && HasChild(go.transform, "Slew") && HasChild(go.transform, "Jib"))
                    luffing = go.AddComponent<LevelLuffingCraneView>();
                if (luffing != null)
                {
                    luffing.Bind(ex, builtNetwork);
                    continue;
                }
                // A prefab with a 6-axis arm: its tool follows the member's axes, the joints are solved.
                var arm = go.GetComponentInChildren<RobotArmRig>();
                if (arm == null && HasChild(go.transform, "A1") && HasChild(go.transform, "A6")) arm = go.AddComponent<RobotArmRig>();
                if (arm != null)
                {
                    var armView = go.GetComponent<RobotArmView>();
                    (armView != null ? armView : go.AddComponent<RobotArmView>()).Bind(ex, builtNetwork, arm);
                    continue;
                }
                var animator = go.GetComponent<UnityVehicleAnimator>();
                if (animator == null) animator = go.AddComponent<UnityVehicleAnimator>();
                if (loadKeepsHeading) animator.loadKeepsHeading = true;   // the team's choice over the prefab's (a prefab may turn it on by itself)
                if (reachFromTrack) animator.reachFromTrack = true;
                animator.Bind(ex, builtNetwork, carriedItemOffset);
            }
        }

        private void Bind(CraneResourceView view, TaskExecutor ex, ICraneRig rig) => view.Bind(ex, builtNetwork, rig);

        // An abstract team has no positions: each member stands at its spawn point (members sharing the team's transform
        // side by side along its right), so a team is always seen. View only: nothing follows the engine.
        private void SpawnStandingViews()
        {
            if (memberPrefab == null) return;
            int shared = 0;
            for (int i = 0; i < executors.Count; i++)
            {
                if (ViewOf(i) != null) continue;   // the scene's own object stands for it
                Transform spawn = SpawnPointOf(i);
                Vector3 at = spawn.position;
                if (spawn == transform) at += transform.right * (1.2f * shared++);
                var go = Instantiate(memberPrefab, at, spawn.rotation);
                go.name = executors[i].Name;
                go.transform.SetParent(transform, worldPositionStays: true);
                memberViews.Add(go);
                var look = go.GetComponentInChildren<OperatorAppearance>(true);
                if (look != null) look.ForMember(i);
            }
        }

        /// <summary>The crane rig of a member instance: its own (Goliath, hall crane…), else the library gantry
        /// (<see cref="GantryRig"/>, added) when it has a <c>Bridge</c> and a <c>Head</c>; null when it is not a crane. The
        /// run fits it around <see cref="ReachPoints"/>, and so does the editor's preview of the members.</summary>
        /// <summary>The crane rig of <paramref name="member"/> (a view of this team's) with the team's <see cref="craneView"/>
        /// options, covering the points it works at; null when it is no crane.</summary>
        public ICraneRig FitCrane(GameObject member)
        {
            var crane = CraneRigOf(member);
            if (crane == null) return null;
            craneView?.ApplyTo(crane);
            crane.FitAround(ReachPoints(), 1f);   // a crane covers the points it works at (fixed geometry: its runway only)
            PutOnRail(crane);                     // on the team's rail: its bridge over the whole rail
            return crane;
        }

        /// <summary>Whether the team's crane members follow its rail (<see cref="CraneViewOptions.followRail"/> with
        /// <see cref="useRail"/> on a horizontal axis).</summary>
        public bool CranesFollowRail
            => craneView != null && craneView.followRail && useRail && rail != null && rail.axis != SimuLean.Resources.RailAxis.Y;

        /// <summary>Poses a crane's head at member <paramref name="member"/>'s home, up (the editor's preview of cranes on a
        /// rail: each where its run starts; the run's view does the same from the engine's member).</summary>
        public void PoseAtHome(ICraneRig crane, int member)
        {
            var home = member >= 0 && member < members.Count ? members[member]?.homeNode : null;
            if (crane != null && home != null) crane.SetHead(crane.PlanOf(home.transform.position), crane.RestCup);
        }

        // a travelling gantry on the team's rail: its bridge between the rail's ends (measured from the team's position, as
        // the extractor does)
        private void PutOnRail(ICraneRig crane)
        {
            if (!CranesFollowRail || !(crane is TravelingGantryRig gantry)) return;
            Vector3 axis = rail.axis == SimuLean.Resources.RailAxis.X ? Vector3.right : Vector3.forward;
            float origin = Vector3.Dot(transform.position, axis);
            bool closed = rail.to > rail.from;
            gantry.FollowRail(axis, closed ? origin + rail.from : float.NaN, closed ? origin + rail.to : float.NaN);
        }

        /// <summary>The crane rig of a member instance: its own (Goliath, hall crane…); else, for a model with a <c>Bridge</c>
        /// and a <c>Head</c> (a library model used as it is), the library gantry (<see cref="GantryRig"/>) when it has the
        /// gantry's posts (<c>Leg_SW</c>), else a travelling gantry (<see cref="TravelingGantryRig"/>: a quay crane, a
        /// stacking crane); null when it is not a crane.</summary>
        public static ICraneRig CraneRigOf(GameObject member)
        {
            var crane = member.GetComponentInChildren<ICraneRig>();
            if (crane == null && IsLibraryGantry(member.transform))
                crane = HasChild(member.transform, "Leg_SW") ? member.AddComponent<GantryRig>() : (ICraneRig)member.AddComponent<TravelingGantryRig>();
            return crane;
        }

        /// <summary>True when the member prefab is a crane (see <see cref="CraneRigOf"/>), without changing it.</summary>
        public static bool IsCraneMember(GameObject prefab) =>
            prefab != null && (prefab.GetComponentInChildren<ICraneRig>(true) != null || IsLibraryGantry(prefab.transform)
            );

        private static bool IsLibraryGantry(Transform root) => HasChild(root, "Head") && HasChild(root, "Bridge");

        private static bool HasChild(Transform root, string n)
        {
            if (root.name == n) return true;
            foreach (Transform c in root) if (HasChild(c, n)) return true;
            return false;
        }

        /// <summary>Where the team works: its home and the locations of the elements that use it (for a stacker in
        /// crane mode, its pick and position nodes).</summary>
        public List<Vector3> ReachPoints()
        {
            var pts = new List<Vector3>();
            if (homeNode != null) pts.Add(homeNode.transform.position);
            foreach (var el in UnityCompat.FindAll<SElement>())
            {
                bool uses = (el.processBy != null && el.processBy.team == this) || (el.transportBy != null && el.transportBy.team == this);
                if (!uses) continue;
                if (el.pickupLocation != null) pts.Add(el.pickupLocation.transform.position);
                if (el.location != null) pts.Add(el.location.transform.position);
                else if (ExtractionRules.UsesAutoPoints(travel)) pts.Add(AutoPoint(el));   // the extractor's point in front of it
                if (el is UnityStacker st && st.pickNode != null)
                {
                    pts.Add(st.pickNode.transform.position);
                    foreach (var n in st.positionNodes) if (n != null) pts.Add(n.transform.position);
                }
                foreach (var next in el.nextElements)
                    if (next != null && el.transportBy != null && el.transportBy.team == this)
                    {
                        if (next.location != null) pts.Add(next.location.transform.position);
                        else if (ExtractionRules.UsesAutoPoints(travel)) pts.Add(AutoPoint(next));
                    }
            }
            if (homeNode == null && ExtractionRules.UsesAutoPoints(travel)) pts.Add(transform.position);
            return pts;
        }

        /// <summary>Where a Straight or Grid team goes at an element without a location: where a person works at it, on its floor
        /// (the point the extractor adds).</summary>
        public static Vector3 AutoPoint(SElement element)
        {
            Vector3 p = StationModel.StaffPosition(element, out _);
            p.y = element.transform.position.y;
            return p;
        }

        /// <summary>True when the members are robot arms (the member prefab has a <see cref="RobotArmRig"/> or the nodes
        /// A1 … A6): they work at a station's work socket, not in front of it.</summary>
        public bool MembersAreArms
            => memberPrefab != null && (memberPrefab.GetComponentInChildren<RobotArmRig>(true) != null
                                        || (HasChild(memberPrefab.transform, "A1") && HasChild(memberPrefab.transform, "A6")));

        /// <summary>Adds <paramref name="n"/> members named <c>Team_k</c> (editor helper).</summary>
        public void AddMembers(int n)
        {
            for (int i = 0; i < n; i++) members.Add(new ResourceMemberSpec { name = $"{TeamName}_{members.Count + 1}" });
        }

        // The battery bars over the members and the lamps of the chargers (views only, with Show Batteries).
        private void AddBatteryViews()
        {
            if (!showBatteries || !useEnergy) return;
            var lamps = ChargerLamps();
            foreach (var go in memberViews)   // the views this run spawned (not a scene gantry)
            {
                if (go == null) continue;
                var ex = FindExecutor(go.name);
                if (ex?.Battery == null) continue;
                var view = go.GetComponent<ResourceBatteryView>() ?? go.AddComponent<ResourceBatteryView>();
                view.Bind(ex, lamps);
            }
        }

        private TaskExecutor FindExecutor(string name)
        {
            foreach (var ex in executors) if (ex != null && ex.Name == name) return ex;
            return null;
        }

        /// <summary>The lamp of the charger model standing on each charger node, by node id: every renderer under (or on) the
        /// nearest object named <c>Lamp</c> within <see cref="ResourceBatteryView.LampReach"/> of the node on the floor — a
        /// model's <c>Lamp</c> node holds one renderer per LOD. None when there is no such model.</summary>
        public Dictionary<string, Renderer[]> ChargerLamps()
        {
            var map = new Dictionary<string, Renderer[]>();
            if (energy?.chargers == null || energy.chargers.Count == 0) return map;
            var lamps = new List<Transform>();
            foreach (var t in UnityCompat.FindAll<Transform>())
                if (t != null && t.name == "Lamp" && t.GetComponentsInChildren<Renderer>(true).Length > 0) lamps.Add(t);
            foreach (var node in energy.chargers)
            {
                if (node == null) continue;
                Transform best = null;
                float bestD = ResourceBatteryView.LampReach;
                foreach (var t in lamps)
                {
                    Vector3 d = t.position - node.transform.position;
                    float flat = new Vector2(d.x, d.z).magnitude;
                    if (flat <= bestD) { best = t; bestD = flat; }
                }
                if (best != null) map[node.NodeId] = best.GetComponentsInChildren<Renderer>(true);
            }
            return map;
        }
    }

    /// <summary>A team's batteries and charging policy (<c>energy.*</c>, exported with <see cref="UnityResourceTeam.useEnergy"/>):
    /// the engine's <c>EnergySettings</c>. Thresholds are fractions of the capacity; uses and the charge rate per hour.</summary>
    [Serializable]
    public class TeamEnergySpec
    {
        [Tooltip("A battery's capacity, in any energy unit (kWh, %…) the uses and the charge rate share.")]
        [Min(0.0001f)] public float capacity = 100f;
        [Tooltip("The charge at the start of a run (fraction of the capacity).")]
        [Range(0f, 1f)] public float initial = 1f;
        [Tooltip("Energy per distance unit driven empty.")]
        [Min(0f)] public float usePerDistanceEmpty;
        [Tooltip("Energy per distance unit driven with a load.")]
        [Min(0f)] public float usePerDistanceLoaded;
        [Tooltip("Energy per hour while not working for a task (idle, waiting, stopped).")]
        [Min(0f)] public float usePerHourIdle;
        [Tooltip("Energy per hour while working for a task.")]
        [Min(0f)] public float usePerHourBusy;
        [Tooltip("Energy gained per hour at a charger.")]
        [Min(0.0001f)] public float chargeRate = 100f;
        [Tooltip("Under this charge (fraction) at the end of a task a member drives to the nearest free charger (or waits for " +
                 "one) and charges to Charge To, not available meanwhile.")]
        [Range(0f, 1f)] public float chargeBelow = 0.2f;
        [Tooltip("Where a charge ends (fraction).")]
        [Range(0f, 1f)] public float chargeTo = 0.9f;
        [Tooltip("A free member under this charge (fraction) charges at a free charger while staying available (0 = never).")]
        [Range(0f, 1f)] public float opportunityBelow;
        [Tooltip("An opportunity charge gives way to any request once the charge reaches this (fraction; 0 = from its start).")]
        [Range(0f, 1f)] public float releaseAbove;
        [Tooltip("The charger nodes, one member each (empty: a member charges where it stands).")]
        public List<UnityTransportNode> chargers = new List<UnityTransportNode>();
    }
}
