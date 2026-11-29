using System;
using System.Collections.Generic;
using SimuLean.Collections;
using SimuLean.Stochastics.Streams;
using SimuLean.Resources;

namespace SimuLean.Storage
{
    /// <summary>
    /// A first-class storage element: a set of parametric
    /// <see cref="StorageLane"/>s, a stock list of the stored items (a private <see cref="SimList"/>: retrievals are
    /// list queries), pluggable location / relocation policies, and optional
    /// timed moves by resources (its <see cref="Transport"/> use: a team of cranes, forklifts, operators).
    ///
    /// Flow put-away arrives through the standard input <see cref="ILink"/>
    /// (<see cref="Receive"/>); retrievals are requested programmatically via
    /// <see cref="RequestRetrieval"/> and leave through the standard output
    /// link when one is connected, so link-driven statistics stay correct.
    ///
    /// Simplifications (by design):
    /// - Relocation moves are strictly sequential (each blocker move is issued
    ///   in the previous move's arrival callback); concurrent-crane
    ///   optimization is out of scope.
    /// - Blocker destinations are planned atomically up-front: if any blocker
    ///   has no valid home the retrieval fails with no state change. In
    ///   transport mode the plan is not revised mid-flight, and overlapping
    ///   retrievals from the same lane are not supported.
    /// - When no transport team is set — or neither a lane nor the storage has a node
    ///   (<see cref="Element.Location"/>) — the move is instantaneous at the
    ///   current simulation time. A lane without a node is at the storage's location (<see cref="NodeOf"/>): its
    ///   moves take the team's travel to it and the load / unload times. Retrieved items are carried to the storage's
    ///   own location (its outbound point). An unreachable node fails loudly.
    /// - No deferred put-away queue: the upstream element holds rejected items and retries (standard protocol).
    /// - **Put-away by the transport team** (<see cref="PutAwayByTransport"/>): a load taken in waits at the
    ///   storage's <see cref="Element.Location"/> (at most <see cref="InboundCapacity"/> of them; the upstream holds the
    ///   next) until a member loads it and carries it to its lane, whose place is reserved meanwhile; it joins the stock
    ///   (retrievable, published) when it is placed. Without a team, a location or a lane node it is placed at once.
    /// - **Physical dimensions** (<see cref="PhysicalDimensions"/>; off by default): a lane
    ///   takes a load only if its size labels fit the room of one position (<see cref="StorageLane.SlotWidth"/> …); a
    ///   missing label or a lane without a limit is not checked. One load per position (no packing by length).
    /// - A retrieved item the output does not take at once waits at the outbound point, still in the storage (its
    ///   <see cref="Unblock"/> / <see cref="SendHeldItem"/> send it when the receiver has room or a carrier loads it).
    ///   Overlapping retrievals never fetch the same item; a lane being emptied takes no put-away and
    ///   the places planned for relocated blockers are reserved.
    /// - **Published stock**: when its output is a model list (<see cref="PublishedList"/>) every
    ///   stored item is advertised there; a pull that matches one retrieves it (blockers re-homed, moves by the
    ///   <see cref="Transport"/> team) and delivers it at the puller's location, then hands it over through the list link.
    ///   A pull whose item cannot be fetched yet (its lane being dug, no room for a blocker) waits and is retried when a
    ///   retrieval ends. Any storage is then usable in a flow model (it was an end store: retrieval was programmatic).
    /// - **Pass-through** (<see cref="ReleaseAfterDwell"/>; off by default, a minimum dwell time): with an
    ///   output connection (not a list) each load is released once it has stayed <see cref="MinimumDwellTime"/> — retrieved as above
    ///   (blockers re-homed, moved by the team) and handed over when the receiver takes it. One release at a time; into a
    ///   plain push connection the next starts when the previous one has left the outbound point, while a carrier output (a
    ///   milk run, a transport link) is offered every due load as it is released, each keeping its lane place until its
    ///   carrier takes it (a train sees a full load). Off, the storage is a store: a load leaves only
    ///   when it is pulled or retrieved (connected to a sink, it fills up and nothing leaves).
    /// - **I/O nodes** (<see cref="IoNodes"/>; none by default = its <see cref="Element.Location"/>): the points where loads
    ///   come in and go out, each with a side tag. A load's I/O node is the first whose side is the load's
    ///   <see cref="IoSideLabel"/> label, else the first one: carriers drop it there, the team's put-away starts there and its
    ///   retrieval is delivered there (a programmatic retrieval may name its own point).
    /// - **Delivered to the lane** (<see cref="DeliverToLane"/>; off by default): a carrier bringing a load is sent straight
    ///   to the node of a lane chosen when it sets off (the place is reserved meanwhile), and a retrieved load that leaves by
    ///   carriers (or is not moved by a team) waits in its lane, its place kept, until its carrier collects it there — a lane
    ///   of capacity 1 on its own node is a single-load cell (a shelf pod's place on an AMR floor).
    /// - **Scores** (<see cref="ScorePolicy"/>, <see cref="RetrievalScore"/>): an expression over the load and each candidate
    ///   lane chooses where a load goes and which of the matching loads a programmatic retrieval takes.
    /// Not modelled: rail zones (two cranes on one rail) and dual-cycle counting.
    /// </summary>
    public class StorageSystem : Element, IElementMetrics
    {
        private readonly List<StorageLane> lanes = new List<StorageLane>();
        // The stock: one list entry per stored item (private — not a model list; pulls go through RequestRetrieval,
        // which re-homes blockers) and where each item sits.
        private readonly SimList stock;
        private readonly Dictionary<Item, StoredItem> records = new Dictionary<Item, StoredItem>();
        private readonly Dictionary<Item, ListEntry> entries = new Dictionary<Item, ListEntry>();
        // Targets of retrievals in progress (never chosen again) and retrieved items waiting to leave (in order).
        private readonly HashSet<Item> retrieving = new HashSet<Item>();
        private readonly List<KeyValuePair<Item, Action<Item>>> outbound = new List<KeyValuePair<Item, Action<Item>>>();
        // Items of the published stock a puller reserved whose retrieval could not start yet (lane busy, no room).
        private readonly List<Item> waitingPulls = new List<Item>();
        private bool waitingScheduled;

        private ILocationPolicy locationPolicy = new FirstAvailablePolicy();
        private IRelocationPolicy relocationPolicy;    // null → falls back to the location policy

        private readonly List<StorageIoNode> ioNodes = new List<StorageIoNode>();
        // Places reserved for loads a carrier brings straight to their lane (DeliverToLane), and the lanes where retrieved
        // loads wait for their carrier, their place kept.
        private readonly Dictionary<Item, StorageLane> arriving = new Dictionary<Item, StorageLane>();
        private readonly Dictionary<Item, StorageLane> departing = new Dictionary<Item, StorageLane>();
        // Where a retrieved load waits when it was moved there (a programmatic retrieval's own point).
        private readonly Dictionary<Item, string> departFrom = new Dictionary<Item, string>();
        // Pass-through to carriers: the lane place a released load keeps while it waits at the outbound point for its carrier
        // (the outbound point holds no more loads than the lanes they came from).
        private readonly Dictionary<Item, StorageLane> keptPlace = new Dictionary<Item, StorageLane>();
        private readonly Dictionary<StorageLane, int> keptPerLane = new Dictionary<StorageLane, int>();

        /// <summary>Default label giving a load's side (<see cref="IoSideLabel"/>).</summary>
        public const string DefaultIoSideLabel = "side";

        /// <summary>Its I/O points (none = its <see cref="Element.Location"/>), in declaration order.</summary>
        public IReadOnlyList<StorageIoNode> IoNodes => ioNodes;

        /// <summary>The text label of a load naming the side of its I/O node (empty = the first I/O node).</summary>
        public string IoSideLabel { get; set; } = DefaultIoSideLabel;

        /// <summary>Carriers bring loads straight to their lane and collect retrieved loads there (see the class notes).</summary>
        public bool DeliverToLane { get; set; }

        /// <summary>Chooses among the matching loads of a programmatic retrieval (null = the stock's order: FIFO or the query's).</summary>
        public ILaneScore RetrievalScore { get; set; }

        /// <summary>A pull of the published stock prefers the matching load with the best <see cref="RetrievalScore"/> from
        /// the puller's location (<see cref="PullScore"/>, read by the puller's query as its first order key).</summary>
        public bool ScorePulls { get; set; }

        /// <summary>The score of <paramref name="item"/> for a pull by <paramref name="puller"/>: its lane's
        /// <see cref="RetrievalScore"/> with distances from the puller's location (else the load's I/O node); −∞ for a load
        /// not in a lane now (a blocker being re-homed), without a score, or whose score is not a number.</summary>
        public double PullScore(Item item, Element puller)
        {
            if (RetrievalScore == null || item == null || !records.TryGetValue(item, out StoredItem rec)) return double.NegativeInfinity;
            StorageLane lane = GetLane(rec.LaneId);
            if (lane == null) return double.NegativeInfinity;
            double score = RetrievalScore.Score(this, lane, item, puller?.Location ?? IoNodeFor(item));
            return double.IsNaN(score) ? double.NegativeInfinity : score;
        }

        /// <summary>Distance between two nodes of the model (the network's shortest route); null = unknown (lane distances
        /// then use the lanes' coordinates).</summary>
        public Func<string, string, double> NodeDistance { get; set; }

        /// <summary>A node's position (null = not a node); used when a lane has no node of its own.</summary>
        public Func<string, Coordinate?> NodePoint { get; set; }

        /// <summary>Adds an I/O node with its side tag.</summary>
        public void AddIoNode(string node, string side = null)
        {
            if (string.IsNullOrWhiteSpace(node)) throw new ArgumentException("I/O node required.", nameof(node));
            ioNodes.Add(new StorageIoNode(node.Trim(), string.IsNullOrWhiteSpace(side) ? null : side.Trim()));
        }

        /// <summary>The I/O node of <paramref name="item"/>: the first of its side (<see cref="IoSideLabel"/>), else the first;
        /// without I/O nodes the storage's <see cref="Element.Location"/>.</summary>
        public string IoNodeFor(Item item)
        {
            if (ioNodes.Count == 0) return Location;
            string side = item != null && !string.IsNullOrEmpty(IoSideLabel) ? item.GetLabelText(IoSideLabel) : null;
            if (!string.IsNullOrEmpty(side))
                foreach (StorageIoNode io in ioNodes)
                    if (io.Side == side) return io.Node;
            return ioNodes[0].Node;
        }

        /// <summary>
        /// The distance from <paramref name="point"/> (a node) to <paramref name="lane"/>: along the network to the lane's own
        /// node when both are nodes and the route is known; else straight from the node's position to the lane's coordinate;
        /// else (no point, or unknown when not <paramref name="strict"/>) straight from the reference point
        /// (<see cref="SetReferencePoint"/>, as ClosestSpot). Strict: +∞ when the point is not a node.
        /// </summary>
        public double LaneDistance(StorageLane lane, string point, bool strict = false)
        {
            if (lane == null) return double.PositiveInfinity;
            if (!string.IsNullOrEmpty(point))
            {
                if (lane.NodeId != null && NodeDistance != null)
                {
                    double d = NodeDistance(point, lane.NodeId);
                    if (!double.IsInfinity(d) && !double.IsNaN(d)) return d;
                }
                if (NodePoint != null && NodePoint(point) is Coordinate c) return lane.Coordinate.DistanceTo(c);
                if (strict) return double.PositiveInfinity;
            }
            return lane.Coordinate.DistanceTo(new Coordinate(refX, refY, refZ));
        }

        /// <summary>Resources doing its internal moves (relocations, retrievals to its location); null = instant.</summary>
        public StationResources Transport { get; set; }

        /// <summary>Load / unload time of each move by <see cref="Transport"/> (null = the resource's own times): the
        /// element's transport load / unload samplers, so one forklift handles cartons and pallets at their own pace.</summary>
        public Func<Item, double> MoveLoadTime { get; set; }
        public Func<Item, double> MoveUnloadTime { get; set; }

        /// <summary>Raised when an item leaves the stock (any retrieval, programmatic or a pull of the published stock),
        /// at the end of its move: the consumption hook of replenishment logic.</summary>
        public event Action<StorageSystem, Item> Retrieved;

        /// <summary>The model list its stock is published to: its output, when that is a <see cref="ListLink"/> (it
        /// "pushes" to the list). Null = not published.</summary>
        public ListLink PublishedList => GetOutput() as ListLink;

        /// <summary>Pulls of the published stock waiting for their item's lane (or for room to re-home blockers).</summary>
        public int WaitingPullCount => waitingPulls.Count;

        private double refX, refY, refZ;

        /// <summary>Default size labels of a load (the convention of the length-limited lane and the stacker).</summary>
        public const string DefaultLengthLabel = "length", DefaultWidthLabel = "width", DefaultHeightLabel = "height";

        /// <summary>Label of a walled container (tote, roll cage) giving the height of its inside floor, where its load rests
        /// (from its model's <c>LoadSocket</c>): a Combiner packs the parts inside it, not on its top.</summary>
        public const string DefaultLoadFloorLabel = "loadFloor";

        /// <summary>Check each load's size against the room of a lane's position (see the class notes). Off: positions only.</summary>
        public bool PhysicalDimensions { get; set; }

        /// <summary>Numeric labels giving a load's size along the lane, across it and its height (null / empty = not checked).</summary>
        public string LengthLabel { get; set; } = DefaultLengthLabel;
        public string WidthLabel { get; set; } = DefaultWidthLabel;
        public string HeightLabel { get; set; } = DefaultHeightLabel;

        /// <summary>Put-away moves by the <see cref="Transport"/> team instead of at once (see the class notes).</summary>
        public bool PutAwayByTransport { get; set; }

        /// <summary>Loads that may wait at the inbound point for the team (put-away by transport); ≥ 1.</summary>
        public int InboundCapacity { get; set; } = 1;

        /// <summary>While set, loads taken in are placed at once (no put-away move, no inbound limit): the initial stock,
        /// already in the racks when the run starts (<see cref="SimuLean.BaseStockReplenisher"/> sets it around its delivery).</summary>
        public bool StoreAtOnce { get; set; }

        /// <summary>Pass-through: each load is released to the output connection (not a list) after
        /// <see cref="MinimumDwellTime"/> (retrieved, then handed over when the receiver takes it). Off (default): a store.</summary>
        public bool ReleaseAfterDwell { get; set; }

        /// <summary>Time a load stays at least before it is released (<see cref="ReleaseAfterDwell"/>); ≥ 0.</summary>
        public double MinimumDwellTime { get; set; }

        private readonly List<Item> due = new List<Item>();   // dwell over, waiting for their release (oldest first)
        private int releasing;          // releases on their way to the outbound point
        private bool releaseScheduled;
        private int run;                // dwell events of an earlier run are ignored

        private int waitingInbound;     // taken in, not loaded by the team yet
        private int putAwaysInProgress; // taken in, not placed yet

        /// <summary>The retrieved loads waiting at the outbound point (or in their lane) for the output to take them, in the
        /// order they leave (read only: a view clears their visuals when the run ends — they are no longer stored).</summary>
        public IEnumerable<Item> OutboundItems { get { foreach (var kv in outbound) yield return kv.Key; } }

        /// <summary>Put-aways taken in and not placed yet (waiting at the inbound point or on their way).</summary>
        public int PutAwaysInProgress => putAwaysInProgress;

        /// <summary>True when the load fits one position of <paramref name="lane"/> (always without
        /// <see cref="PhysicalDimensions"/>).</summary>
        public bool Fits(StorageLane lane, Item item)
        {
            if (!PhysicalDimensions || item == null) return true;
            return Within(item, LengthLabel, lane.SlotLength) && Within(item, WidthLabel, lane.SlotWidth) && Within(item, HeightLabel, lane.SlotHeight);
        }

        private static bool Within(Item item, string label, double room)
            => !(room > 0) || string.IsNullOrEmpty(label) || !(item.GetLabelOrDefault(label, 0) > room + 1e-9);

        // A lane that can take the load now: room, SKU rule, not being emptied, and its size.
        private bool Accepts(StorageLane lane, Item item) => lane.CanAccept(item) && Fits(lane, item);

        // Put-away by the team, at its limit: the upstream holds the next load.
        private bool InboundFull => PutAwayByTransport && !StoreAtOnce && Transport != null && waitingInbound >= Math.Max(1, InboundCapacity);

        /// <summary>Blockers physically re-homed since the warm-up (or the last <see cref="Start"/>): the rehandles.
        /// Reported as <c>relocations</c>; rehandles per move are <c>relocations</c> over the element's <c>output</c>.</summary>
        public int TotalRelocations { get; private set; }

        /// <summary>Loads placed in a lane (stored at once, put away by the team or brought to their lane) since the warm-up
        /// (or the last <see cref="Start"/>).</summary>
        public int TotalPutaways { get; private set; }

        /// <summary>Items retrieved (delivered out of storage) since the warm-up (or the last <see cref="Start"/>). Not
        /// reported: retrievals are item flow, the element's <c>output</c> from the link layer.</summary>
        public int TotalRetrievals { get; private set; }

        /// <summary>Fields of the stock list, besides the item labels: <c>sku</c> (the item type), <c>depth</c> (0 = at
        /// the face of its lane), <c>storedTime</c>; and the list built-ins (<c>age</c>, <c>type</c>…).</summary>
        public static readonly string[] StockFields = { "sku", "depth", "storedTime" };

        /// <summary>The stored items and where they sit (including relocations in transit).</summary>
        public IReadOnlyCollection<StoredItem> StoredItems => records.Values;

        /// <summary>Lanes in declaration order.</summary>
        public IReadOnlyList<StorageLane> Lanes => lanes;

        public StorageSystem(string name, SimClock simClock, IVElement vElement = null)
            : base(name, simClock, vElement)
        {
            stock = new SimList(name + "/stock", simClock);
            stock.DefineFields(new[] { new ListFieldSpec { name = "sku", kind = ListFieldKind.BuiltIn, source = "item.type" } });
            stock.DefineField("depth", e => records[e.Item].DepthIndex);
            stock.DefineField("storedTime", e => records[e.Item].StoredTime);
        }

        // ── configuration ────────────────────────────────────────────────────

        /// <summary>Adds a lane. Lane ids must be unique within the system.</summary>
        public void AddLane(StorageLane lane)
        {
            if (lane == null) throw new ArgumentNullException(nameof(lane));
            if (GetLane(lane.LaneId) != null)
                throw new ArgumentException($"Duplicate lane id '{lane.LaneId}'.", nameof(lane));
            lanes.Add(lane);
        }

        /// <summary>Returns the lane with the given id, or null.</summary>
        public StorageLane GetLane(string laneId)
        {
            foreach (StorageLane lane in lanes)
                if (lane.LaneId == laneId)
                    return lane;
            return null;
        }

        /// <summary>Sets the put-away slotting policy (default <see cref="FirstAvailablePolicy"/>).</summary>
        public void SetLocationPolicy(ILocationPolicy policy)
        {
            locationPolicy = policy ?? new FirstAvailablePolicy();
        }

        /// <summary>
        /// Sets the policy used to re-home blockers during retrievals.
        /// Defaults to the location policy when unset (or when null is passed).
        /// </summary>
        public void SetRelocationPolicy(IRelocationPolicy policy)
        {
            relocationPolicy = policy;
        }

        /// <summary>Reference point (e.g. inbound dock) for distance-based policies.</summary>
        public void SetReferencePoint(double x, double y, double z)
        {
            refX = x;
            refY = y;
            refZ = z;
        }

        // ── put-away (flow, via Link) ────────────────────────────────────────

        /// <summary>
        /// Flow put-away: the location policy picks a lane among those that can
        /// accept the item. Returns false when no lane accepts (the upstream
        /// element blocks and retries via the link protocol).
        /// </summary>
        public override bool Receive(Item theItem)
        {
            if (theItem != null && arriving.TryGetValue(theItem, out StorageLane promised))
            {
                // brought straight to its lane by its carrier: the place reserved when it set off
                arriving.Remove(theItem);
                var placed = new StoredItem { Item = theItem, StoredTime = simClock.GetSimulationTime() };
                SetState(ElementState.PROCESSING);
                records[theItem] = placed;
                promised.PlaceReserved(placed);
                Listed(theItem);
                SetState(ElementState.IDLE);
                Published(theItem);
                return true;
            }
            if (InboundFull) return false;
            StorageLane chosen = ChooseLane(theItem);
            if (chosen == null)
                return false;

            if (PutAwayByTransport && !StoreAtOnce && Transport != null && IoNodeFor(theItem) != null && NodeOf(chosen) != null)
            {
                PutAway(theItem, chosen);
                return true;
            }

            SetState(ElementState.PROCESSING);
            StoredItem record = chosen.Store(theItem, simClock.GetSimulationTime());
            records[theItem] = record;
            Listed(theItem);
            SetState(ElementState.IDLE);
            Published(theItem);
            return true;
        }

        // The lane the location policy gives a load among those that take it now (null = none).
        private StorageLane ChooseLane(Item item)
        {
            var candidates = new List<StorageLane>();
            foreach (StorageLane lane in lanes)
                if (Accepts(lane, item))
                    candidates.Add(lane);
            if (candidates.Count == 0) return null;
            return locationPolicy.SelectLane(candidates, item, BuildContext(IoNodeFor(item)));
        }

        // A load placed in its lane joins the stock (listed, shown, counted) ...
        private void Listed(Item item)
        {
            entries[item] = stock.PushItem(item, this);
            vElement.LoadItem(item);
            TotalPutaways++;
        }

        // ... then is published (pullable from the model list) and its dwell starts.
        private void Published(Item item)
        {
            PublishedList?.Advertise(item, this);
            StartDwell(item);
        }

        /// <summary>Its I/O node; with <see cref="DeliverToLane"/>, the node of the lane the load is given now (its place
        /// reserved until it is delivered).</summary>
        public override string ArrivalNodeFor(Item item)
        {
            if (!DeliverToLane || item == null) return IoNodeFor(item);
            if (arriving.TryGetValue(item, out StorageLane promised)) return NodeOf(promised);   // asked again (a new carrier)
            StorageLane chosen = ChooseLane(item);
            if (chosen == null || chosen.NodeId == null) return IoNodeFor(item);   // put away from the I/O node on arrival
            chosen.Reserve(item);
            arriving[item] = chosen;
            return NodeOf(chosen);
        }

        /// <summary>Where a retrieved load waits for its carrier: its lane (collected there), the point it was delivered to,
        /// else its I/O node.</summary>
        public override string DepartureNodeFor(Item item)
        {
            if (item != null && departing.TryGetValue(item, out StorageLane lane)) return NodeOf(lane);
            if (item != null && departFrom.TryGetValue(item, out string at)) return at;
            return IoNodeFor(item);
        }

        // A put-away by the team: the place is reserved, the load waits at the inbound point until a member loads it (the
        // upstream may then send the next) and joins the stock where it is placed.
        private void PutAway(Item item, StorageLane lane)
        {
            lane.Reserve(item);
            waitingInbound++;
            putAwaysInProgress++;
            var record = new StoredItem { Item = item, StoredTime = simClock.GetSimulationTime() };
            records[item] = record;   // in no lane while it travels (as a relocated blocker)
            Move(item, IoNodeFor(item), NodeOf(lane), placed =>
            {
                putAwaysInProgress--;
                record.StoredTime = simClock.GetSimulationTime();
                lane.PlaceReserved(record);
                Listed(placed);
                Published(placed);
                ScheduleWaitingPulls();   // its lane takes retrievals again
                ScheduleRelease();
            }, loaded =>
            {
                waitingInbound--;
                GetInput()?.NotifyAvailable(this);   // room at the inbound point
            });
        }

        // A lane that is not Direct and has a place promised to a load on its way (a put-away or a relocated blocker): the
        // load will land at the face, so no retrieval digs in it meanwhile.
        // A place reserved for a load on its way here (not one kept for a released load waiting for its carrier).
        private bool AwaitingArrival(StorageLane lane) => lane.Reserved - KeptIn(lane) > 0 && lane.AccessDiscipline != AccessDiscipline.Direct;

        private int KeptIn(StorageLane lane) => keptPerLane.TryGetValue(lane, out int n) ? n : 0;

        private void Keep(Item item, StorageLane lane)
        {
            lane.Reserve(item);
            keptPlace[item] = lane;
            keptPerLane[lane] = KeptIn(lane) + 1;
        }

        // ── retrieval ────────────────────────────────────────────────────────

        /// <summary>
        /// Requests the retrieval of the best stored item matching <paramref name="query"/> (a list query over the
        /// stock: e.g. <c>ListQuery.All.Where("sku", ListOp.Equal, "A")</c>; FIFO when it has no order, FEFO with
        /// <c>.OrderBy("expiry")</c>; null = the oldest item).
        ///
        /// Blockers in front of the target are re-homed by the relocation
        /// policy; destinations are planned atomically before anything moves.
        /// With a transport system, blocker moves and the final target move are
        /// chained sequentially at realistic times; otherwise everything
        /// happens instantly at the current simulation time.
        ///
        /// When the target finally leaves it is delivered through the output
        /// link if one is connected (so exit/entry statistics fire normally),
        /// and <paramref name="onRetrieved"/> is invoked.
        ///
        /// Returns false when no item matches or a blocker cannot be re-homed
        /// (no state is changed in that case).
        /// </summary>
        public bool RequestRetrieval(ListQuery query, Action<Item> onRetrieved) => RequestRetrieval(query, onRetrieved, null);

        /// <summary>
        /// <see cref="RequestRetrieval(ListQuery, Action{Item})"/> delivered at <paramref name="deliverTo"/> (a node: the
        /// requesting station's; null = the load's I/O node). With a <see cref="RetrievalScore"/> the matching loads are
        /// scored by their lane (distances from <paramref name="deliverTo"/>) and the best one that can be fetched now is
        /// taken (ties: the stock's order); without one, the first in the stock's order (FIFO, or the query's order).
        /// </summary>
        public bool RequestRetrieval(ListQuery query, Action<Item> onRetrieved, string deliverTo)
        {
            // an item another retrieval is already fetching is not a candidate, nor one a puller of the
            // published stock has reserved or is waiting for
            ListQuery free = FreeQuery(query ?? ListQuery.All);
            if (RetrievalScore == null)
            {
                if (!stock.TryPeek(free, out ListEntry found))
                    return false;
                return TryRetrieve(records[found.Item], onRetrieved, deliverTo);
            }
            foreach (StoredItem candidate in ScoredCandidates(free, deliverTo))
                if (TryRetrieve(candidate, onRetrieved, deliverTo))
                    return true;
            return false;
        }

        // The matching loads in a lane, best score first (ties: the stock's order).
        private List<StoredItem> ScoredCandidates(ListQuery free, string deliverTo)
        {
            var scored = new List<KeyValuePair<StoredItem, double>>();
            foreach (ListEntry e in stock.Ordered(free))
            {
                StoredItem rec = records[e.Item];
                StorageLane lane = GetLane(rec.LaneId);
                if (lane == null) continue;   // in transit
                scored.Add(new KeyValuePair<StoredItem, double>(rec, RetrievalScore.Score(this, lane, e.Item, deliverTo ?? IoNodeFor(e.Item))));
            }
            var order = new List<int>(scored.Count);
            for (int i = 0; i < scored.Count; i++) order.Add(i);
            order.Sort((a, b) => { int c = scored[b].Value.CompareTo(scored[a].Value); return c != 0 ? c : a.CompareTo(b); });
            var result = new List<StoredItem>(scored.Count);
            foreach (int i in order) result.Add(scored[i].Key);
            return result;
        }

        // Starts the retrieval of one stored load when it can be fetched now (false, nothing changed, otherwise).
        private bool TryRetrieve(StoredItem target, Action<Item> onRetrieved, string deliverTo)
        {
            ListLink published = PublishedList;
            StorageLane sourceLane = GetLane(target.LaneId);
            if (sourceLane == null)
                return false;      // in transit (a blocker being relocated) — not retrievable now
            if (AwaitingArrival(sourceLane))
                return false;      // a load is on its way to its face

            List<StoredItem> blockers = sourceLane.GetBlockers(target);
            foreach (StoredItem blocker in blockers)
                if (retrieving.Contains(blocker.Item))
                    return false;  // behind another retrieval's target in the same lane: not supported

            // Plan every blocker's destination up-front so the retrieval is
            // atomic: any unplaceable blocker fails the request with no moves.
            List<PlannedMove> plan = PlanRelocations(blockers, sourceLane);
            if (plan == null)
                return false;

            published?.Withdraw(target.Item);   // no longer pullable from the model list
            StartChain(plan, target, sourceLane, deliverTo ?? IoNodeFor(target.Item), item => Deliver(item, onRetrieved));
            return true;
        }

        // The query of a retrieval: the caller's, over the free stock. Built once per caller's query and reused while the
        // next request brings the same one; one slot, so nothing piles up.
        private ListQuery freeOf, freeQuery;

        private ListQuery FreeQuery(ListQuery query)
        {
            if (!ReferenceEquals(freeOf, query))
            {
                freeQuery = query.Where(e => !retrieving.Contains(e.Item) && !waitingPulls.Contains(e.Item) && IsUnreserved(e.Item));
                freeOf = query;
            }
            return freeQuery;
        }

        private bool IsUnreserved(Item item)
        {
            ListLink published = PublishedList;
            return published == null || published.ReservedFor(item) == null;
        }

        // A retrieval: marks the target, its lane and the reserved destinations, then runs the moves.
        private void StartChain(List<PlannedMove> plan, StoredItem target, StorageLane sourceLane, string deliverTo, Action<Item> onDone,
                                Element keepAt = null)
        {
            retrieving.Add(target.Item);
            sourceLane.RetrievalsInProgress++;
            foreach (PlannedMove move in plan) move.Destination.Reserve(move.Blocker.Item);
            ExecuteChain(plan, 0, target, sourceLane, deliverTo, onDone, keepAt);
        }

        /// <summary>
        /// Picks a destination for each blocker (face-first order), accounting
        /// for the capacity and SKU consequences of earlier planned moves.
        /// Returns null when any blocker has no valid home.
        /// </summary>
        private List<PlannedMove> PlanRelocations(List<StoredItem> blockers, StorageLane sourceLane)
        {
            var plan = new List<PlannedMove>();
            var plannedCount = new Dictionary<StorageLane, int>();
            var plannedSku = new Dictionary<StorageLane, string>();

            LocationContext ctx = BuildContext(NodeOf(sourceLane));   // re-homed near the lane being dug
            IRelocationPolicy policy = GetEffectiveRelocationPolicy();

            foreach (StoredItem blocker in blockers)
            {
                var candidates = new List<StorageLane>();
                foreach (StorageLane lane in lanes)
                    if (!ReferenceEquals(lane, sourceLane) && lane.RetrievalsInProgress == 0 && Fits(lane, blocker.Item) &&
                        CanAcceptPlanned(lane, blocker.Item, plannedCount, plannedSku))
                        candidates.Add(lane);

                StorageLane destination = policy.SelectLane(candidates, blocker.Item, ctx);
                if (destination == null)
                    return null;

                plan.Add(new PlannedMove(blocker, destination));

                int extra;
                plannedCount.TryGetValue(destination, out extra);
                plannedCount[destination] = extra + 1;

                if (destination.SkuConstraint == SkuConstraint.SingleSku &&
                    destination.Count == 0 && !plannedSku.ContainsKey(destination))
                    plannedSku[destination] = blocker.Item.Name;
            }
            return plan;
        }

        /// <summary>
        /// <see cref="StorageLane.CanAccept"/> extended with the capacity/SKU
        /// effects of moves already planned in this retrieval.
        /// </summary>
        private static bool CanAcceptPlanned(StorageLane lane, Item item,
                                             Dictionary<StorageLane, int> plannedCount,
                                             Dictionary<StorageLane, string> plannedSku)
        {
            int extra;
            plannedCount.TryGetValue(lane, out extra);
            if (lane.FreeCapacity - extra <= 0)
                return false;

            if (lane.SkuConstraint == SkuConstraint.SingleSku)
            {
                string existing = lane.Count > 0 ? lane.Contents[0].Item.Name : lane.ReservedSku;
                if (existing == null)
                    plannedSku.TryGetValue(lane, out existing);
                if (existing != null && existing != item.Name)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Executes move <paramref name="index"/> of the plan, then recurses
        /// from the arrival callback; after the last blocker, moves the target
        /// out and delivers it. With no transport (or missing node ids) every
        /// callback runs synchronously — the whole chain is instantaneous.
        /// </summary>
        private void ExecuteChain(List<PlannedMove> plan, int index, StoredItem target,
                                  StorageLane sourceLane, string deliverTo, Action<Item> onDone, Element keepAt = null)
        {
            if (index < plan.Count)
            {
                PlannedMove move = plan[index];
                sourceLane.Remove(move.Blocker);            // leaves the face when its move starts
                Action<Item> onArrival = delegate
                {
                    move.Destination.PlaceReserved(move.Blocker);   // its reserved place; StoredTime preserved
                    TotalRelocations++;
                    ExecuteChain(plan, index + 1, target, sourceLane, deliverTo, onDone, keepAt);
                };

                if (!Move(move.Blocker.Item, NodeOf(sourceLane), NodeOf(move.Destination), onArrival))
                    onArrival(move.Blocker.Item);           // instantaneous fallback
            }
            else
            {
                sourceLane.Remove(target);
                Action<Item> onArrival = delegate
                {
                    stock.Take(entries[target.Item]);   // leaves the stock (its storage time is the list's wait)
                    entries.Remove(target.Item);
                    records.Remove(target.Item);
                    retrieving.Remove(target.Item);
                    sourceLane.RetrievalsInProgress--;
                    TotalRetrievals++;
                    Retrieved?.Invoke(this, target.Item);
                    // where it waits for its carrier: the point it was delivered to (when not its I/O node)
                    if (!departing.ContainsKey(target.Item) && deliverTo != IoNodeFor(target.Item)) departFrom[target.Item] = deliverTo;
                    onDone(target.Item);
                    ScheduleWaitingPulls();   // its lane is free again: waiting pulls may start
                    ScheduleRelease();
                };

                // delivered to the lane and carried out by the output's carriers (a transport team on the connection, a milk
                // run): the carrier collects it in its lane — the team moves only what it puts away
                bool collected = DeliverToLane && (GetOutput() is ResourceTransportLink || GetOutput() is SimuLean.Resources.MilkRun);
                if (collected || !Move(target.Item, NodeOf(sourceLane), deliverTo, onArrival, null, keepAt))
                {
                    // no team move: it waits in its lane, its place kept until it leaves
                    if (DeliverToLane) { sourceLane.Reserve(target.Item); departing[target.Item] = sourceLane; }
                    onArrival(target.Item);
                }
            }
        }

        /// <summary>The node a lane's loads are moved from / to: its own, else the storage's <see cref="Element.Location"/>
        /// (a rack whose lanes had no node moved every load at once although it had a
        /// transport team and a location).</summary>
        public string NodeOf(StorageLane lane) => lane?.NodeId ?? Location;

        /// <summary>A timed move by its transport team: travel to <paramref name="from"/>, load, travel to
        /// <paramref name="to"/>, unload, then <paramref name="onArrival"/>. False (nothing requested) without a
        /// team or a node — the caller moves it at once.</summary>
        private bool Move(Item item, string from, string to, Action<Item> onArrival, Action<Item> onLoaded = null, Element keepAt = null)
        {
            if (Transport == null || from == null || to == null) return false;
            var request = new ResourceRequest(this, TaskType.Transport, (r, got) =>
            {
                Func<double> load = MoveLoadTime != null ? () => MoveLoadTime(item) : (Func<double>)null;
                Func<double> unload = MoveUnloadTime != null ? () => MoveUnloadTime(item) : (Func<double>)null;
                if (got.Count > 1)
                {
                    // several carriers together: they gather at `from`, the lead loads and carries, the others with it
                    new CarrierGroup(this, r, Transport.Dispatcher, Transport.Preemptable, from, "Move " + item.GetId(), "Help " + item.GetId(),
                        (lead, carrier) => lead.Load(item, load, onLoaded).Travel(to).Unload(item, unload).Callback(() => onArrival(item)))
                        .Start(got);
                    return;
                }
                var task = new TaskSequence(TaskType.Transport, this, "Move " + item.GetId())
                {
                    Priority = r.Priority, Preemptable = Transport.Preemptable,
                };
                // its carrier can be taken on its way, empty, to `from` (preemption): the move asks for a carrier again
                task.Interruption = new EmptyLegMove(() => Move(item, from, to, onArrival, onLoaded, keepAt));
                task.Travel(from).Load(item, load, onLoaded).Travel(to);
                if (keepAt == null)
                {
                    task.Unload(item, unload).Callback(() => onArrival(item));
                }
                else
                {
                    // the carrier delivers with the load still on and may stay under it in the puller (KeptRetrieval)
                    var kept = new KeptRetrieval { Item = item, Carrier = got[0], At = keepAt, UnloadTime = unload };
                    task.Callback(() => { keptNow = kept; try { onArrival(item); } finally { keptNow = null; } })
                        .HoldUntil(kept.Ready, ResourceStates.HELD).Expand(kept.Next);
                }
                got[0].Execute(task);
            }, new List<ResourceRequirement>(Transport.Requirements).ToArray());
            request.Priority = Transport.Priority?.Invoke(item) ?? 1;
            request.Preempt = Transport.Preempt;
            request.Location = from;
            Transport.Dispatcher.Request(request);
            return true;
        }

        /// <summary>
        /// Hands a retrieved item downstream: it waits at the outbound point, in order, and leaves through the output
        /// link (stats fire via the link layer) when the receiver takes it — at once, when it has room later
        /// (<see cref="Unblock"/>) or when a carrier loads it (<see cref="SendHeldItem"/>); the requester's callback
        /// runs when it leaves. Without an output link it leaves at once, to the callback. An item the
        /// output refuses waits at the outbound point: it never leaves without its exit, so a carrier can take it.
        /// </summary>
        private void Deliver(Item item, Action<Item> onRetrieved)
        {
            vElement.UnloadItem(item);
            // No output, or the published stock list (not a destination: the item would be listed again): a programmatic
            // retrieval hands the item to its callback only.
            if (GetOutput() == null || GetOutput() is ListLink)
            {
                Left(item, onRetrieved);
                return;
            }
            outbound.Add(new KeyValuePair<Item, Action<Item>>(item, onRetrieved));
            Unblock();
        }

        private void Left(Item item, Action<Item> onRetrieved)
        {
            departFrom.Remove(item);
            if (departing.TryGetValue(item, out StorageLane lane) || keptPlace.TryGetValue(item, out lane))
            {
                departing.Remove(item);
                if (keptPlace.Remove(item)) keptPerLane[lane]--;
                lane.Unreserve();          // its place in the lane is free now
                ScheduleWaitingPulls();
            }
            ILink input = GetInput();
            if (input != null)
                input.NotifyAvailable(this);
            onRetrieved?.Invoke(item);
            ScheduleRelease();   // the outbound point is free: the next due load may go
        }

        // ── pass-through (minimum dwell time) ────────────────────────────────

        // A load joined the stock: with a pass-through output its release is due after the dwell.
        private void StartDwell(Item item)
        {
            if (!ReleaseAfterDwell || GetOutput() == null || GetOutput() is ListLink) return;   // a connection (a carrier's too), not a list
            int thisRun = run;
            simClock.Schedule(() =>
            {
                if (thisRun != run || !records.ContainsKey(item)) return;
                due.Add(item);
                ReleaseDue();
            }, Math.Max(0, MinimumDwellTime));
        }

        private void ScheduleRelease()
        {
            if (due.Count == 0 || releaseScheduled) return;
            releaseScheduled = true;
            simClock.Schedule(() => { releaseScheduled = false; ReleaseDue(); }, 0);
        }

        // Starts the release of the oldest due load that can be fetched now (its lane not waiting for a load, its
        // blockers re-homed), one at a time: none while another is on its way. Into a plain push connection none either
        // while another waits at the outbound point (they leave in order); a carrier output (a milk run, a transport link)
        // is offered every released load at once — each keeps its lane place until its carrier takes it — so a train
        // waiting for a full load, or loading several, sees them all (one at a time, it only ever saw one).
        private void ReleaseDue()
        {
            bool inOrder = GetOutput() is GeneralLink;
            if (releasing > 0 || (inOrder && outbound.Count > 0)) return;
            for (int i = 0; i < due.Count; i++)
            {
                Item item = due[i];
                if (!records.TryGetValue(item, out StoredItem target) || retrieving.Contains(item)) { due.RemoveAt(i--); continue; }
                StorageLane lane = GetLane(target.LaneId);
                if (lane == null || AwaitingArrival(lane)) continue;
                List<StoredItem> blockers = lane.GetBlockers(target);
                bool behindAnother = false;
                foreach (StoredItem b in blockers) if (retrieving.Contains(b.Item)) { behindAnother = true; break; }
                if (behindAnother) continue;
                List<PlannedMove> plan = PlanRelocations(blockers, lane);
                if (plan == null) continue;   // no room to re-home its blockers yet
                due.RemoveAt(i);
                releasing++;
                // into carriers its place is kept from now (nothing put away takes it while the load is on its way out)
                // until its carrier takes it (Left); one waiting in its lane (DeliverToLane) keeps it by `departing`
                if (!inOrder && !DeliverToLane) Keep(item, lane);
                StartChain(plan, target, lane, IoNodeFor(item), released => { releasing--; Deliver(released, null); });
                return;
            }
        }

        private bool draining;

        /// <summary>Offers the retrieved items waiting at the outbound point, oldest first: into a plain push link in
        /// order, while it takes them; a carrier or a list is offered every one (each gets its request / listing).
        /// True when at least one left.</summary>
        public override bool Unblock()
        {
            if (draining) return false;   // a retrieval completed inside a send: the running loop takes its item too
            draining = true;
            bool any = false;
            try
            {
                bool inOrder = GetOutput() is GeneralLink;
                for (int i = 0; i < outbound.Count;)
                {
                    var next = outbound[i];
                    if (SendOut(next.Key))
                    {
                        outbound.Remove(next);
                        any = true;
                        Left(next.Key, next.Value);
                        continue;
                    }
                    if (inOrder) break;
                    i++;
                }
            }
            finally { draining = false; }
            ProcessWaitingPulls();
            return any;
        }

        /// <summary>Hands a specific waiting item over (its carrier loads it, a list hands it to a puller). An item of the
        /// published stock a puller reserved starts its retrieval (or waits for its lane); at the end of the move it is
        /// handed over through the list link.</summary>
        public override bool SendHeldItem(Item item)
        {
            int i = -1;   // the first match, by index: no closure at every send
            for (int k = 0; k < outbound.Count; k++) if (outbound[k].Key == item) { i = k; break; }
            if (i >= 0)
            {
                if (!SendOut(item)) return false;
                var held = outbound[i];
                outbound.RemoveAt(i);
                Left(held.Key, held.Value);
                return true;
            }
            if (item == null || !records.ContainsKey(item)) return false;
            if (retrieving.Contains(item) || waitingPulls.Contains(item)) return true;   // on its way / already waiting
            waitingPulls.Add(item);
            ProcessWaitingPulls();
            return true;
        }

        // ── published stock (pulls from the model list) ─────────────────────

        private void ScheduleWaitingPulls()
        {
            if (waitingPulls.Count == 0 || waitingScheduled) return;
            waitingScheduled = true;
            simClock.Schedule(() => { waitingScheduled = false; ProcessWaitingPulls(); }, 0);
        }

        // Starts the waiting published retrievals that can start now, in the order they were pulled.
        private void ProcessWaitingPulls()
        {
            for (int i = 0; i < waitingPulls.Count;)
            {
                if (TryStartPublished(waitingPulls[i])) waitingPulls.RemoveAt(i);
                else i++;
            }
        }

        private bool TryStartPublished(Item item)
        {
            if (!records.TryGetValue(item, out StoredItem target) || retrieving.Contains(item)) return true;   // gone / started
            StorageLane lane = GetLane(target.LaneId);
            if (lane == null || AwaitingArrival(lane)) return false; // a blocker in transit / a load on its way here: later
            List<StoredItem> blockers = lane.GetBlockers(target);
            foreach (StoredItem b in blockers) if (retrieving.Contains(b.Item)) return false;   // behind another retrieval
            List<PlannedMove> plan = PlanRelocations(blockers, lane);
            if (plan == null) return false;                          // no room to re-home the blockers yet
            Element puller = PublishedList?.ReservedFor(item);
            StartChain(plan, target, lane, puller?.Location ?? IoNodeFor(item), HandOverRetrieved, KeepsCarrierAt(puller));
            return true;
        }

        /// <summary>When its carriers are released after a pull of the published stock: at the delivery (default) or,
        /// <see cref="TransportRelease.WhenItemLeaves"/>, kept under the load in a puller that carries its items on with the
        /// same team (<see cref="ResourceTransportLink.CarriesOnWith"/>) — the rule of a direct transport link.</summary>
        public TransportRelease Release { get; set; }

        // the puller where the carrier of this retrieval stays under its load (null: it unloads there)
        private Element KeepsCarrierAt(Element puller)
            => Release == TransportRelease.WhenItemLeaves && puller != null && Transport != null
               && ResourceTransportLink.CarriesOnWith(puller, Transport.Dispatcher) ? puller : null;

        // The end of a retrieval whose carrier may stay under its load in the puller: its move runs HandOverRetrieved with
        // this set, which registers the hold before the hand-over (the puller may send the item on while it receives it).
        private KeptRetrieval keptNow;

        private sealed class KeptRetrieval
        {
            public Item Item; public TaskExecutor Carrier; public Element At; public Func<double> UnloadTime;
            public CarrierHold Hold;   // null: not kept (refused, or another puller): the carrier unloads

            public bool Ready() => Hold == null || Hold.Ready();
            public void Next(TaskSequence task)
            {
                if (Hold != null) Hold.RunNext(task);
                else task.Unload(Item, UnloadTime);
            }
        }

        // End of a published retrieval: the item waits at the puller's location and leaves through the list link to the
        // puller that reserved it (if it refuses now, the link lists it again and its next pull takes it).
        private void HandOverRetrieved(Item item)
        {
            vElement.UnloadItem(item);
            outbound.Add(new KeyValuePair<Item, Action<Item>>(item, null));
            KeptRetrieval kept = keptNow != null && keptNow.Item == item ? keptNow : null;
            CarrierHolds holds = Transport?.Dispatcher?.Holds;
            CarrierHold hold = null;
            if (kept != null && PublishedList?.ReservedFor(item) == kept.At)
            {
                hold = holds.Begin(item, kept.Carrier);
                holds.Place(hold, kept.At);
            }
            if (SendOut(item))
            {
                outbound.RemoveAll(p => p.Key == item);
                Left(item, null);
                if (hold != null) holds.Delivered(hold, simClock.GetSimulationTime());
            }
            else if (hold != null)
            {
                holds.Place(hold, null);
                holds.Withdraw(hold);
                hold = null;
            }
            if (kept != null) kept.Hold = hold;
        }

        // ── Element contract ─────────────────────────────────────────────────

        /// <summary>True when any lane can accept the item.</summary>
        public override bool CheckAvailability(Item theItem)
        {
            if (theItem != null && arriving.ContainsKey(theItem)) return true;   // its place reserved when its carrier set off
            if (InboundFull) return false;
            foreach (StorageLane lane in lanes)
                if (Accepts(lane, theItem))
                    return true;
            return false;
        }

        /// <summary>Items in the storage: stored (including in-transit relocations and retrievals on their way out), put-aways
        /// not placed yet and retrieved ones waiting at the outbound point.</summary>
        public override int GetQueueLength() => stock.Count + outbound.Count + putAwaysInProgress;

        /// <summary>Sum of free positions over all lanes, counting the places reserved for loads a carrier brings straight to
        /// their lane: those loads also hold a promise of room (<see cref="Element.PromiseRoom"/>), counted once.</summary>
        public override int GetFreeCapacity()
        {
            int free = arriving.Count;
            foreach (StorageLane lane in lanes)
                free += lane.FreeCapacity;
            return free;
        }

        /// <summary>Model reset: empties every lane, the entity list and the counters.</summary>
        public override void Start()
        {
            foreach (StorageLane lane in lanes)
                lane.Clear();
            stock.Reset();
            records.Clear();
            entries.Clear();
            retrieving.Clear();
            outbound.Clear();
            waitingPulls.Clear();
            waitingScheduled = false;
            waitingInbound = 0;
            putAwaysInProgress = 0;
            due.Clear();
            releasing = 0;
            releaseScheduled = false;
            run++;
            arriving.Clear();
            departing.Clear();
            departFrom.Clear();
            keptPlace.Clear();
            keptPerLane.Clear();
            TotalRelocations = 0;
            TotalRetrievals = 0;
            TotalPutaways = 0;
            base.Start();
        }

        /// <summary>Warm-up: the put-away, relocation and retrieval counters restart with the other statistics.</summary>
        public override void ResetStatistics()
        {
            base.ResetStatistics();
            TotalRelocations = 0;
            TotalRetrievals = 0;
            TotalPutaways = 0;
        }

        /// <summary>Its own counters: <c>relocations</c> (blockers re-homed to reach a load), <c>putaways</c>,
        /// <c>retrievals</c>, and <c>occupancy</c> — the link layer's time-weighted content (<c>content_avg</c>) over the total
        /// lane capacity, read, not recomputed.</summary>
        public void ReportMetrics(Action<string, double> set)
        {
            set(Results.ResultMetrics.Relocations, TotalRelocations);
            set(Results.ResultMetrics.Putaways, TotalPutaways);
            set(Results.ResultMetrics.Retrievals, TotalRetrievals);
            int capacity = 0;
            foreach (StorageLane lane in lanes) capacity += lane.Capacity;
            set(Results.ResultMetrics.Occupancy, capacity > 0 ? GetStatsContentAvgTW() / capacity : 0);
        }

        // ── internals ────────────────────────────────────────────────────────

        private LocationContext BuildContext(string from)
        {
            return new LocationContext
            {
                System = this,
                Clock = simClock,
                RandomStream = CreateRandomStream,
                RefX = refX,
                RefY = refY,
                RefZ = refZ,
                From = from,
            };
        }

        private IRandomEngine CreateRandomStream()
        {
            return simClock.Context.CreateRandomStream(Name, "locationPolicy");
        }

        private IRelocationPolicy GetEffectiveRelocationPolicy()
        {
            if (relocationPolicy != null)
                return relocationPolicy;

            var asRelocation = locationPolicy as IRelocationPolicy;
            return asRelocation ?? new LocationPolicyAdapter(locationPolicy);
        }

        /// <summary>Adapts a pure <see cref="ILocationPolicy"/> to the relocation role.</summary>
        private sealed class LocationPolicyAdapter : IRelocationPolicy
        {
            private readonly ILocationPolicy inner;
            public LocationPolicyAdapter(ILocationPolicy inner) { this.inner = inner; }

            public StorageLane SelectLane(IReadOnlyList<StorageLane> candidates, Item item, LocationContext ctx)
                => inner.SelectLane(candidates, item, ctx);
        }

        private struct PlannedMove
        {
            public readonly StoredItem Blocker;
            public readonly StorageLane Destination;

            public PlannedMove(StoredItem blocker, StorageLane destination)
            {
                Blocker = blocker;
                Destination = destination;
            }
        }
    }
}
