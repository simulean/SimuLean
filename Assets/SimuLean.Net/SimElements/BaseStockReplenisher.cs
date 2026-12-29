using System;
using System.Collections.Generic;
using SimuLean.Downtime;
using SimuLean.Resources;
using SimuLean.Results;
using SimuLean.Statistics;
using SimuLean.Storage;

namespace SimuLean
{
    /// <summary>
    /// Replenishes a warehouse by truckloads of what has been consumed (base-stock policy; Intralogistics pack) — a source of unit
    /// loads (compound items: <see cref="SkuSpec.PiecesPerLoad"/> pieces each; type and label <c>sku</c> = the reference,
    /// as <see cref="PickFace"/> makes them).
    /// <list type="bullet">
    /// <item><b>Stock units.</b> Consumption and the reorder point count a SKU's stock units: a load holds
    ///   <see cref="SkuSpec.UnitsPerLoad"/> = pieces × units per piece (<see cref="SkuSpec.UnitsPerPiece"/>, written on each
    ///   piece as its label <see cref="UnitsLabel"/>; 0 = no label, a piece is one unit; a load without pieces is one).</item>
    /// <item><b>Consumption.</b> <see cref="NotifyConsumed"/> (one unit load of a SKU, or several) or
    ///   <see cref="NotifyConsumedUnits"/>, called by model logic or automatically: every item retrieved from an observed
    ///   storage is a load (<see cref="Observe(StorageSystem)"/>: the storage's <see cref="StorageSystem.Retrieved"/> event,
    ///   i.e. pulls from its published stock list and programmatic retrievals), every piece an observed picking station
    ///   picks a unit (<see cref="Observe(PickingStation)"/>: its <see cref="PickingStation.Picked"/> event; SKUs not in the
    ///   table are someone else's and ignored silently). Other SKUs not in the table are ignored (one warning).</item>
    /// <item><b>Requests.</b> Base stock (a SKU's <see cref="SkuSpec.ReorderPoint"/> &lt; 0, the default): each load's worth
    ///   consumed is requested again. Reorder point (≥ 0): whenever the SKU's inventory position — stock units on hand plus
    ///   on order (requested, in a truck or waiting to fill one), starting at its initial and pipeline loads — falls to the
    ///   reorder point, loads are requested one at a time until it is above it (also at time 0).</item>
    /// <item><b>Orders.</b> Requested loads queue in request order; whenever <see cref="TruckloadSize"/> have
    ///   accumulated, an order for exactly those loads (the requested mix) is placed. It arrives after
    ///   <see cref="LeadTime"/> (sampled; null = 0) — an absolute-time event, as arrivals are. <b>Pipeline:</b>
    ///   <see cref="SkuSpec.InitialOnOrder"/> loads per SKU are ordered at time 0, in trucks of <see cref="TruckloadSize"/>
    ///   in table order (the last may be smaller).</item>
    /// <item><b>Unloading.</b> The arrived truck (an item group: <see cref="Truck.Group"/>, type <c>Truck</c>, whose
    ///   sub-items are its loads) waits at the dock; its loads are released one by one through the output link in
    ///   order. Only within the <see cref="UnloadingWindows"/> (a <see cref="WeeklyShiftPattern"/> on the model calendar:
    ///   an internal <see cref="ShiftDowntime"/> stops the element OFF_SHIFT with its output blocked outside them) and
    ///   while it is not stopped (any downtime blocking its output). With a transport use on its output
    ///   (<see cref="ResourceTransportLink"/>, e.g. the forklift team of the storage) each load is carried — load,
    ///   travel, unload times — so one team can do both the unloading and the storage's retrievals; every waiting load
    ///   is offered so several members can unload in parallel. A load whose transport was requested before the window
    ///   closed is still carried.</item>
    /// <item><b>Initial stock.</b> <see cref="SkuSpec.InitialLoads"/> per SKU are created at time 0 and delivered at
    ///   once (a <see cref="DirectLink"/> from an internal generator, so the statistics stay link-driven) to
    ///   <see cref="InitialStockTarget"/> — default the first destination of its output link.</item>
    /// </list>
    /// Statistics: a generator (content not tracked; output = loads released). Metrics (<see cref="IElementMetrics"/>):
    /// trucks ordered / received / unloaded, loads released, lead time (mean, max), unloading time, consumed, backlog.
    /// Stock-outs show on the published stock list (<c>pending_pulls_avg</c>) and at the pick faces (<c>stockouts</c>).
    /// </summary>
    public class BaseStockReplenisher : Element, IElementMetrics
    {
        /// <summary>One reference of the table.</summary>
        public sealed class SkuSpec
        {
            public string Sku = "";
            public int PiecesPerLoad = 1;
            public int InitialLoads;
            /// <summary>Stock units per piece, written on each piece as its label <see cref="UnitsLabel"/> (0 = no label: a
            /// piece is one unit).</summary>
            public int UnitsPerPiece;
            /// <summary>Loads are requested when the inventory position (stock units) falls to this; &lt; 0 = base stock
            /// (each load's worth consumed is requested again).</summary>
            public int ReorderPoint = -1;
            /// <summary>Loads on order at time 0 (the pipeline).</summary>
            public int InitialOnOrder;
            /// <summary>Stock units in one load (≥ 1).</summary>
            public int UnitsPerLoad => Math.Max(1, PiecesPerLoad) * Math.Max(1, UnitsPerPiece);
            /// <summary>Stock units on hand plus on order (run state; consumption lowers it, a request raises it).</summary>
            public int Position { get; internal set; }
            internal int Accumulated;   // base stock: units consumed since the last request
        }

        /// <summary>The numeric label giving a piece's stock units (<see cref="SkuSpec.UnitsPerPiece"/>).</summary>
        public const string UnitsLabel = "units";

        /// <summary>An order: placed, arriving, unloaded.</summary>
        public sealed class Truck
        {
            public int Id;
            public double OrderTime, ArrivalTime = double.NaN, UnloadedTime = double.NaN;
            /// <summary>The ordered loads, by SKU, in consumption order.</summary>
            public List<string> Skus = new List<string>();
            /// <summary>The truck as an item group (created on arrival; its sub-items are the loads).</summary>
            public Item Group;
            public int Remaining;
        }

        private readonly List<SkuSpec> skus = new List<SkuSpec>();
        private readonly Dictionary<string, SkuSpec> bySku = new Dictionary<string, SkuSpec>();
        private readonly List<KeyValuePair<Truck, Item>> pending = new List<KeyValuePair<Truck, Item>>();   // loads at the dock
        private readonly Queue<string> consumed = new Queue<string>();
        private readonly List<Truck> trucks = new List<Truck>();
        private readonly HashSet<StorageSystem> observed = new HashSet<StorageSystem>();
        private readonly HashSet<PickingStation> observedStations = new HashSet<PickingStation>();
        private readonly HashSet<string> warned = new HashSet<string>();
        private readonly OutboundPort initialSource;
        private ShiftDowntime windows;
        private int seq, truckSeq;

        public BaseStockReplenisher(string name, SimClock simClock, IVElement vElement = null) : base(name, simClock, vElement)
        {
            StatsCollector.TracksContent = false;   // a generator: its loads never entered
            initialSource = new OutboundPort(name + "/initial", simClock, generates: true) { PortOf = this };
        }

        // ── configuration ────────────────────────────────────────────────────

        public IReadOnlyList<SkuSpec> Skus => skus;

        /// <summary>Adds (or replaces) a reference of the table; returns it (its reorder point, units per piece and pipeline
        /// are set on it).</summary>
        public SkuSpec AddSku(string sku, int piecesPerLoad, int initialLoads = 0)
        {
            if (string.IsNullOrEmpty(sku)) throw new ArgumentException($"Replenisher '{Name}': a SKU has no name.");
            var spec = new SkuSpec { Sku = sku, PiecesPerLoad = Math.Max(0, piecesPerLoad), InitialLoads = Math.Max(0, initialLoads) };
            if (bySku.TryGetValue(sku, out SkuSpec old)) skus.Remove(old);
            skus.Add(spec);
            bySku[sku] = spec;
            return spec;
        }

        /// <summary>The inventory position of <paramref name="sku"/> (stock units on hand + on order); 0 when it is not in
        /// the table.</summary>
        public int PositionOf(string sku) => sku != null && bySku.TryGetValue(sku, out SkuSpec s) ? s.Position : 0;

        /// <summary>Unit loads per truck: an order is placed each time this many have been consumed (≥ 1).</summary>
        public int TruckloadSize { get; set; } = 1;

        /// <summary>Order → arrival time (null = 0; expressions see this element).</summary>
        public IRandomSampler LeadTime { get; set; }

        /// <summary>When trucks may be unloaded (null = always).</summary>
        public WeeklyShiftPattern UnloadingWindows { get; set; }

        /// <summary>Item type of the loads / pieces (null or empty = the SKU).</summary>
        public string LoadType { get; set; }
        public string PieceType { get; set; }

        /// <summary>Size (width, height, length) given to the loads it creates where their labels set none (their 3D model
        /// in a scene, <see cref="Item.SetSizeWhereMissing"/>); null = none.</summary>
        public double[] LoadModelSize { get; set; }

        /// <summary>Size given to the pieces it creates where their labels set none (their 3D model); null = none.</summary>
        public double[] PieceModelSize { get; set; }

        /// <summary>Where the initial stock goes (null = the first destination of the output link).</summary>
        public Element InitialStockTarget { get; set; }

        // ── state / counters ─────────────────────────────────────────────────

        public int TrucksOrdered { get; private set; }
        public int TrucksReceived { get; private set; }
        public int TrucksUnloaded { get; private set; }
        public int LoadsReleased { get; private set; }
        /// <summary>Loads' worth consumed (stock units ÷ the units of a load).</summary>
        public double ConsumedCount { get; private set; }
        /// <summary>Requested loads not yet ordered (waiting to fill a truck).</summary>
        public int Backlog => consumed.Count;
        /// <summary>Loads waiting at the dock.</summary>
        public int AtDock => pending.Count;
        /// <summary>The loads waiting at the dock, in release order.</summary>
        public IEnumerable<Item> DockLoads { get { foreach (var p in pending) yield return p.Value; } }
        public StatTally LeadTimes { get; } = new StatTally();
        public StatTally UnloadTimes { get; } = new StatTally();
        /// <summary>Every order of the run (placed, arrived, unloaded).</summary>
        public IReadOnlyList<Truck> Trucks => trucks;

        public event Action<BaseStockReplenisher, Truck> OrderPlaced, TruckArrived, TruckUnloaded;
        /// <summary>A load was created (truck arrival or initial stock), before it leaves — a view gives it a visual here.</summary>
        public event Action<BaseStockReplenisher, Item> LoadCreated;

        // ── consumption ──────────────────────────────────────────────────────

        /// <summary>Counts every item retrieved from <paramref name="storage"/> as one load consumed (once per storage).</summary>
        public void Observe(StorageSystem storage)
        {
            if (storage == null || !observed.Add(storage)) return;
            storage.Retrieved += (s, item) => NotifyConsumed(PickFace.SkuOf(item));
        }

        /// <summary>Counts every piece <paramref name="station"/> picks as one stock unit consumed (once per station); SKUs
        /// not in its table are another supplier's and ignored silently.</summary>
        public void Observe(PickingStation station)
        {
            if (station == null || !observedStations.Add(station)) return;
            station.Picked += (s, sku, pieces) => { if (sku != null && bySku.TryGetValue(sku, out SkuSpec spec)) Consume(spec, pieces); };
        }

        /// <summary><paramref name="quantity"/> unit loads of <paramref name="sku"/> were consumed: may place orders.</summary>
        public void NotifyConsumed(string sku, int quantity = 1)
        {
            if (quantity > 0 && Known(sku, out SkuSpec spec)) Consume(spec, quantity * spec.UnitsPerLoad);
        }

        /// <summary><paramref name="units"/> stock units of <paramref name="sku"/> were consumed: may place orders.</summary>
        public void NotifyConsumedUnits(string sku, int units)
        {
            if (units > 0 && Known(sku, out SkuSpec spec)) Consume(spec, units);
        }

        private bool Known(string sku, out SkuSpec spec)
        {
            spec = null;
            if (sku != null && bySku.TryGetValue(sku, out spec)) return true;
            if (warned.Add(sku ?? "")) SimLog.Warning($"[BaseStockReplenisher] '{Name}': consumed SKU '{sku}' is not in its table — ignored.");
            return false;
        }

        private void Consume(SkuSpec spec, int units)
        {
            if (units <= 0) return;
            int perLoad = spec.UnitsPerLoad;
            ConsumedCount += units / (double)perLoad;
            spec.Position -= units;
            if (spec.ReorderPoint < 0)
            {
                spec.Accumulated += units;
                while (spec.Accumulated >= perLoad) { spec.Accumulated -= perLoad; Request(spec); }
            }
            else while (spec.Position <= spec.ReorderPoint) Request(spec);
            PlaceFullTrucks();
        }

        // One load of the SKU requested: on order from now on.
        private void Request(SkuSpec spec)
        {
            consumed.Enqueue(spec.Sku);
            spec.Position += spec.UnitsPerLoad;
        }

        private void PlaceFullTrucks()
        {
            int size = Math.Max(1, TruckloadSize);
            while (consumed.Count >= size)
            {
                var truck = new Truck { Id = ++truckSeq, OrderTime = simClock.GetSimulationTime() };
                for (int i = 0; i < size; i++) truck.Skus.Add(consumed.Dequeue());
                PlaceOrder(truck);
            }
        }

        // Time 0: the pipeline's trucks (table order, the last may be smaller), then the reorder points already reached.
        private void StartOrders()
        {
            int size = Math.Max(1, TruckloadSize);
            Truck truck = null;
            foreach (var s in skus)
                for (int k = 0; k < s.InitialOnOrder; k++)
                {
                    if (truck == null) truck = new Truck { Id = ++truckSeq, OrderTime = simClock.GetSimulationTime() };
                    truck.Skus.Add(s.Sku);
                    if (truck.Skus.Count == size) { PlaceOrder(truck); truck = null; }
                }
            if (truck != null) PlaceOrder(truck);
            foreach (var s in skus)
                if (s.ReorderPoint >= 0) while (s.Position <= s.ReorderPoint) Request(s);
            PlaceFullTrucks();
        }

        private void PlaceOrder(Truck truck)
        {
            trucks.Add(truck);
            TrucksOrdered++;
            OrderPlaced?.Invoke(this, truck);
            double lead = Math.Max(0, SimuLean.Expressions.Samplers.Sample(LeadTime, null, this));
            simClock.Schedule(() => Arrive(truck), lead);
        }

        private void Arrive(Truck truck)
        {
            double now = simClock.GetSimulationTime();
            truck.ArrivalTime = now;
            TrucksReceived++;
            LeadTimes.Update(now - truck.OrderTime);
            truck.Group = new Item(now);
            truck.Group.SetId("Truck", truck.Id, 0);
            foreach (string sku in truck.Skus)
            {
                Item load = CreateLoad(bySku[sku]);
                truck.Group.AddItem(load);
                pending.Add(new KeyValuePair<Truck, Item>(truck, load));
            }
            truck.Remaining = truck.Skus.Count;
            TruckArrived?.Invoke(this, truck);
            if (truck.Remaining == 0) Unloaded(truck);
            TryRelease();
        }

        /// <summary>A full unit load of <paramref name="spec"/> (type / label <c>sku</c> = the reference, pieces likewise).</summary>
        public Item CreateLoad(SkuSpec spec)
        {
            double now = simClock.GetSimulationTime();
            var load = new Item(now);
            load.SetId(string.IsNullOrEmpty(LoadType) ? spec.Sku : LoadType, ++seq, 0);
            load.SetLabelText(PickFace.SkuLabel, spec.Sku);
            load.SetSizeWhereMissing(LoadModelSize);
            for (int p = 0; p < spec.PiecesPerLoad; p++)
            {
                var piece = new Item(now);
                piece.SetId(string.IsNullOrEmpty(PieceType) ? spec.Sku : PieceType, ++seq, 0);
                piece.SetLabelText(PickFace.SkuLabel, spec.Sku);
                if (spec.UnitsPerPiece > 0) piece.SetLabelValue(UnitsLabel, spec.UnitsPerPiece);
                piece.SetSizeWhereMissing(PieceModelSize);
                load.AddItem(piece);
            }
            LoadCreated?.Invoke(this, load);
            return load;
        }

        // ── release ──────────────────────────────────────────────────────────

        private bool TryRelease()
        {
            bool any = false;
            ILink output = GetOutput();
            if (output != null && !IsOutputBlocked)
            {
                for (int i = 0; i < pending.Count;)
                {
                    var p = pending[i];
                    if (SendOut(p.Value)) { pending.RemoveAt(i); Released(p.Key); any = true; continue; }
                    if (output is ResourceTransportLink) { i++; continue; }   // each load gets its own transport request
                    break;                                                   // plain link: in order
                }
                if (output is ListLink list) foreach (var p in pending) list.Advertise(p.Value, this);
            }
            UpdateState();
            return any;
        }

        /// <summary>Hands over a specific load at the dock (its transporter loads it, or a list pull reserved it).</summary>
        public override bool SendHeldItem(Item item)
        {
            int i = -1;   // the first match, by index: no closure at every send
            for (int k = 0; k < pending.Count; k++) if (pending[k].Value == item) { i = k; break; }
            if (i < 0 || !SendOut(item)) return false;
            var truck = pending[i].Key;
            pending.RemoveAt(i);
            Released(truck);
            UpdateState();
            return true;
        }

        private void Released(Truck truck)
        {
            LoadsReleased++;
            vElement.ReportState("Exit");
            if (--truck.Remaining == 0) Unloaded(truck);
        }

        private void Unloaded(Truck truck)
        {
            truck.UnloadedTime = simClock.GetSimulationTime();
            TrucksUnloaded++;
            UnloadTimes.Update(truck.UnloadedTime - truck.ArrivalTime);
            TruckUnloaded?.Invoke(this, truck);
        }

        private void UpdateState() => SetState(pending.Count > 0 ? ElementState.BLOCKED : ElementState.IDLE);

        // ── lifecycle ────────────────────────────────────────────────────────

        /// <summary>Warm-up: trucks, loads released, loads consumed and the lead / unloading times restart; the backlog and
        /// the inventory positions are state (requested, not yet ordered; on hand + on order) and carry on.</summary>
        public override void ResetStatistics()
        {
            base.ResetStatistics();
            TrucksOrdered = TrucksReceived = TrucksUnloaded = LoadsReleased = 0;
            ConsumedCount = 0;
            LeadTimes.Reset(); UnloadTimes.Reset();
        }

        /// <summary>The item labels it writes itself.</summary>
        public override IEnumerable<string> OwnLabels => new[] { PickFace.SkuLabel, UnitsLabel };

        public override void Start()
        {
            base.Start();
            pending.Clear(); consumed.Clear(); trucks.Clear(); warned.Clear();
            seq = truckSeq = 0;
            TrucksOrdered = TrucksReceived = TrucksUnloaded = LoadsReleased = 0;
            ConsumedCount = 0;
            LeadTimes.Reset(); UnloadTimes.Reset();
            bool orders = false;
            foreach (var s in skus)
            {
                s.Position = (s.InitialLoads + s.InitialOnOrder) * s.UnitsPerLoad;
                s.Accumulated = 0;
                orders |= s.InitialOnOrder > 0 || s.ReorderPoint >= 0;
            }
            initialSource.Start();
            windows?.CancelPending();
            windows = null;
            if (UnloadingWindows != null)
            {
                windows = new ShiftDowntime(this, UnloadingWindows, simClock)
                {
                    Name = Name + "/unloading", State = ElementState.OFF_SHIFT, Mode = StopMode.Immediate,
                    BlockInput = false, BlockOutput = true,
                };
                windows.Start();
            }
            bool initial = false;
            foreach (var s in skus) initial |= s.InitialLoads > 0;
            if (initial) simClock.Schedule(DeliverInitialStock, 0);   // after every element has started (the storage too)
            if (orders) simClock.Schedule(StartOrders, 0);            // none without a pipeline or a reorder point: no event
            UpdateState();
        }

        private void DeliverInitialStock()
        {
            Element target = InitialStockTarget ?? FirstDestination();
            var link = target != null ? new DirectLink(target) : null;
            var storage = target as SimuLean.Storage.StorageSystem;
            if (storage != null) storage.StoreAtOnce = true;   // the initial stock is in place at the start, not put away
            try
            {
                DeliverInitialLoads(link);
            }
            finally
            {
                if (storage != null) storage.StoreAtOnce = false;
            }
        }

        private void DeliverInitialLoads(DirectLink link)
        {
            foreach (var spec in skus)
                for (int k = 0; k < spec.InitialLoads; k++)
                {
                    Item load = CreateLoad(spec);
                    if (link != null && link.SendItem(load, initialSource)) continue;
                    // No target, or it refused (full): released through the output like a truck's load.
                    SimLog.Warning($"[BaseStockReplenisher] '{Name}': initial load of '{spec.Sku}' could not be stored at once — released through the output.");
                    var t = new Truck { Id = 0, OrderTime = 0, ArrivalTime = 0, Remaining = 1 };
                    pending.Add(new KeyValuePair<Truck, Item>(t, load));
                }
            TryRelease();
        }

        private Element FirstDestination()
        {
            switch (GetOutput())
            {
                case GeneralLink g: return g.Outputs.Count > 0 ? g.Outputs[0] : null;
                case ResourceTransportLink r: return r.Destinations.Count > 0 ? r.Destinations[0] : null;
                default: return null;
            }
        }

        // ── Element contract ─────────────────────────────────────────────────

        /// <summary>Loads at the dock (arrived, not yet handed over).</summary>
        public override int GetQueueLength() => pending.Count;
        public override int GetFreeCapacity() => 0;
        public override bool CheckAvailability(Item theItem) => false;
        public override bool Receive(Item theItem) => false;
        /// <summary>Downstream has room, or a window opened / a stop ended: releases the waiting loads.</summary>
        public override bool Unblock() => TryRelease();

        public void ReportMetrics(Action<string, double> set)
        {
            set(ResultMetrics.TrucksOrdered, TrucksOrdered);
            set(ResultMetrics.TrucksReceived, TrucksReceived);
            set(ResultMetrics.TrucksUnloaded, TrucksUnloaded);
            set(ResultMetrics.LoadsReleased, LoadsReleased);
            set(ResultMetrics.LeadTimeAvg, LeadTimes.Average);
            set(ResultMetrics.LeadTimeMax, LeadTimes.Max);
            set(ResultMetrics.UnloadTimeAvg, UnloadTimes.Average);
            set(ResultMetrics.Consumed, ConsumedCount);
            set(ResultMetrics.Backlog, Backlog);
        }
    }
}
