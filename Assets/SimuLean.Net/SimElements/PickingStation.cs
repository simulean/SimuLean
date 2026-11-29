using System;
using System.Collections.Generic;

namespace SimuLean
{
    /// <summary>
    /// Outbound port through which a <see cref="PickingStation"/> sends the
    /// non-picked (surplus) items back into the model. Wire its output link to
    /// wherever returns should go (storage, a queue, a sink). If left unwired,
    /// returned items are discarded and counted in <see cref="DiscardedCount"/>.
    /// Sending through this port keeps link-layer statistics correct.
    /// </summary>
    public class ReturnsPort : Element
    {
        private readonly List<Item> pending = new List<Item>();

        /// <summary>The port its items come from, whole (a picking station's stock port for its source containers); null =
        /// none. A carrier kept under an item there carries it on from here.</summary>
        public Element ReceivesFrom { get; set; }

        /// <summary>Items dropped because no returns link was wired.</summary>
        public int DiscardedCount { get; private set; }

        public ReturnsPort(string name, SimClock simClock, IVElement vElement = null)
            : base(name, simClock, vElement)
        {
        }

        public override void Start()
        {
            base.Start();
            pending.Clear();
            DiscardedCount = 0;
        }

        /// <summary>Queues an item for return and tries to push it out.</summary>
        public void Dispatch(Item theItem)
        {
            pending.Add(theItem);
            TryFlush();
        }

        /// <summary>Pushes pending returns until the downstream blocks. True when drained.</summary>
        public bool TryFlush()
        {
            ILink outLink = GetOutput();
            if (outLink == null)
            {
                // No returns destination wired — discard (counted).
                DiscardedCount += pending.Count;
                pending.Clear();
                return true;
            }
            // carried by a team: every item waiting is offered (each gets its own carrier and leaves when it is loaded);
            // a plain link: in order, until one is refused
            bool carried = OutputRequestsCarriers;
            for (int i = 0; i < pending.Count;)
            {
                if (outLink.SendItem(pending[i], this)) { pending.RemoveAt(i); continue; }
                if (!carried) return false;   // downstream blocked; retried on Unblock()
                i++;
            }
            return pending.Count == 0;
        }

        /// <summary>Hands over a waiting item its carrier has loaded (a transport output).</summary>
        public override bool SendHeldItem(Item item)
        {
            int i = pending.IndexOf(item);
            if (i < 0 || GetOutput() == null || !GetOutput().SendItem(item, this)) return false;
            pending.RemoveAt(i);
            return true;
        }

        public override int  GetQueueLength()               => pending.Count;
        public override int  GetFreeCapacity()              => int.MaxValue;
        public override bool CheckAvailability(Item theItem) => false;   // outbound-only port
        public override bool Receive(Item theItem)           => false;
        public override bool Unblock()                       => TryFlush();
    }

    /// <summary>Which open order a <see cref="PickingStation"/> holding several (<see cref="PickingStation.OpenOrders"/>)
    /// picks a line for next, among the lines a source container present can serve.</summary>
    public enum OpenOrderRule
    {
        /// <summary>The oldest open order (the first to enter) that has a line the containers present serve.</summary>
        OldestOrder,
        /// <summary>The open order with the fewest lines left (the one a line brings nearest to completion); ties by age.</summary>
        NearestCompletion,
    }

    /// <summary>
    /// Picking / kitting station. A container (order) item arrives on the main
    /// input; stock items of various SKUs accumulate in a <see cref="SkuStockPort"/>.
    /// The pick list (SKU → qty) for each container is resolved through an
    /// <see cref="IPickListSource"/> chain (e.g. SQLite table → container labels
    /// → static table). When the whole list is satisfiable from stock the
    /// station picks the items into the container (as sub-items), processes for
    /// a sampled delay, and sends the container out (one container at a time,
    /// <see cref="SingleJobStation"/>, optional resources). AFTER each completed pick
    /// cycle, all remaining (non-picked) stock is flushed in batch through the
    /// <see cref="ReturnsPort"/> — unless <see cref="ReturnLeftovers"/> is off (a goods-to-person station whose bins keep
    /// their stock between containers).
    /// <para><b>Source containers</b> (<see cref="SourceContainers"/>; off by default) — goods-to-person picking: what arrives at
    /// the stock port is a container holding stock of several SKUs (a shelf pod, a tote), its stock per SKU on its numeric
    /// labels <see cref="StockLabelPrefix"/><c>&lt;SKU&gt;</c>. Each line of the order (SKU → qty) is picked from a source
    /// present that holds the SKU: the source is turned first when the line names a face (the order's label
    /// <see cref="FaceLabelPrefix"/><c>&lt;SKU&gt;</c>, else the source's) other than the one it presents (its label
    /// <see cref="FaceLabel"/>, updated when the turn starts — a view turns the container on it): <see cref="FaceTurnBaseTime"/>
    /// + <see cref="FaceTurnTime"/> per step between adjacent faces (of <see cref="Faces"/>); then the pick takes
    /// <see cref="LineTime"/> and moves the pieces (new items of the SKU) into the order container, lowering the source's
    /// stock label. The station is PROCESSING while it turns and picks. When every line is picked the order's own process runs
    /// (<c>delayStrategy</c>) and it leaves. A source that served a line is returned through the returns port when no line of
    /// the current order — or of the next one, when it is already waiting and enters as this one leaves — needs it
    /// (pile-on: several lines from one presentation); a source that served nothing waits for an order that needs it, unless
    /// the stock port is full while a line waits for another source (then the sources no line needs go back, oldest first).
    /// A line that asks more than the source holds takes the rest from the next source that has the SKU.</para>
    /// <para><b>Several open orders</b> (<see cref="OpenOrders"/> &gt; 1, source-container mode only — a put wall): orders
    /// enter while a place is free and are held open in the station, each in its own container on a put-wall cell
    /// (<see cref="PutWallCell"/>); one line at a time, of any open order a source present serves, chosen by
    /// <see cref="OpenOrderRule"/>. An order whose last line is picked goes into the job slot: its own process runs and it
    /// leaves by the one output (link-layer statistics as for any item), not in arrival order; no line is picked meanwhile
    /// (one operator). A source no open line needs goes back after a line that completed no order.</para>
    /// </summary>
    public class PickingStation : SingleJobStation, IElementMetrics
    {
        private readonly IPickListSource pickListSource;

        private readonly SkuStockPort stockPort;
        private readonly ReturnsPort  returnsPort;

        private Dictionary<string, int> currentPickList;

        /// <summary>True (the default): the stock not picked leaves through the returns port after each container (an
        /// order kitted from stock brought for it). False: it stays in the stock port for the next containers.</summary>
        public bool ReturnLeftovers { get; set; } = true;

        // ── source containers (goods-to-person) ──

        /// <summary>Default label prefixes and face label of the source-container mode.</summary>
        public const string DefaultStockLabelPrefix = "stock_", DefaultFaceLabel = "face", DefaultFaceLabelPrefix = "face_";

        /// <summary>The stock port receives source containers whose labels hold their stock (see the class notes).</summary>
        public bool SourceContainers
        {
            get => sourceContainers;
            set
            {
                sourceContainers = value;
                // a source container goes in by the stock port and out by the returns port: one passage for a carrier
                // that stays under it (ResourceTransportLink.CarriesOnWith, TransportMoves.HeldIn)
                stockPort.PassesTo = value ? returnsPort : null;
                returnsPort.ReceivesFrom = value ? stockPort : null;
            }
        }
        private bool sourceContainers;
        /// <summary>A source's stock of SKU X is its numeric label <c>&lt;prefix&gt;X</c>.</summary>
        public string StockLabelPrefix { get; set; } = DefaultStockLabelPrefix;
        /// <summary>The source's label of the face it presents (a number 1..<see cref="Faces"/>).</summary>
        public string FaceLabel { get; set; } = DefaultFaceLabel;
        /// <summary>A line's face: the order's label <c>&lt;prefix&gt;X</c>, else the source's (absent = no turn).</summary>
        public string FaceLabelPrefix { get; set; } = DefaultFaceLabelPrefix;
        /// <summary>Faces of a source container (4: a turn step is a quarter turn).</summary>
        public int Faces { get; set; } = 4;
        /// <summary>Time per step between adjacent faces.</summary>
        public double FaceTurnTime { get; set; }
        /// <summary>Time added once to every turn (start and stop).</summary>
        public double FaceTurnBaseTime { get; set; }
        /// <summary>Time of one line's pick (the order container as the item); null = 0.</summary>
        public IRandomSampler LineTime { get; set; }

        /// <summary>Orders held open at once (source-container mode; 1 = one order at a time, in its job slot). More: a put
        /// wall of that many order containers, every line of any of them picked from the sources present (class notes).</summary>
        public int OpenOrders { get; set; } = 1;
        /// <summary>Which open order a line is picked for next (with <see cref="OpenOrders"/> &gt; 1).</summary>
        public OpenOrderRule OpenOrderRule { get; set; } = OpenOrderRule.OldestOrder;

        // several orders open at once: held in the station, the job slot only for an order's own process and exit
        private bool Wall => sourceContainers && OpenOrders > 1;

        /// <summary>Pieces picked into order containers since the warm-up (source-container mode).</summary>
        public int Picks { get; private set; }
        /// <summary>Order lines completed since the warm-up (source-container mode).</summary>
        public int PickLines { get; private set; }
        /// <summary>Source containers presented (arrived at the stock port) since the warm-up.</summary>
        public int SourcesPresented { get; private set; }
        /// <summary>Turns before a pick since the warm-up (one per turn, whatever its steps).</summary>
        public int FaceTurns { get; private set; }

        // ── calling the source containers its lines need ──

        /// <summary>Source containers called and not presented yet at most — on their way, waiting at the entrance of the
        /// approach, in the approach cells; 0 = it calls none (what arrives at its stock port comes by itself). A call does
        /// not wait for a free place at the approach cell: the bound is this number alone, so it is the pipeline of the
        /// station (the approach cells' capacity plus the containers on the network).</summary>
        public int CallAhead { get; set; }

        /// <summary>Waiting orders whose lines are called ahead, after the open ones' (default 1: the next order). More
        /// calls containers for orders further away; they reach the bay before the ones the open orders need (the
        /// approach is first in, first out) and go back unused.</summary>
        public int CallOrdersAhead { get; set; } = 1;

        /// <summary>Calls one container (the factory's: a list call for the approach cell, <c>callFrom</c> / <c>callTo</c>):
        /// the best one <c>holds</c> accepts, ties by <c>serves</c>; returns it, or null when none can be called now.</summary>
        public Func<Func<Item, bool>, Func<Item, double>, Item> CallContainer { get; set; }

        /// <summary>The orders waiting for the station (the lines of the next <see cref="CallOrdersAhead"/> of them are
        /// called ahead, in order, after the open ones'); null = the open orders only.</summary>
        public Func<IEnumerable<Item>> WaitingOrders { get; set; }

        /// <summary>Containers called since the warm-up.</summary>
        public int Calls { get; private set; }

        private readonly HashSet<Item> called = new HashSet<Item>();
        private bool calling;

        /// <summary>Containers called and not presented yet (on their way, waiting at the entrance, in the approach cells).</summary>
        public IReadOnlyCollection<Item> CalledNotPresented => called;

        /// <summary>Calls containers for the lines no container present or called holds a SKU for — the open orders' lines
        /// first (oldest order first), then the waiting orders' — while fewer than <see cref="CallAhead"/> are called and not
        /// presented: for the first such line, the container holding its SKU the caller ranks best (a storage: by its pull
        /// score from the approach cell), ties by the other uncovered lines it holds too (with several open orders every
        /// line counts: a SKU two orders need counts twice). Read-only for the items.</summary>
        public void CallSources()
        {
            if (!SourceContainers || CallAhead <= 0 || CallContainer == null || calling) return;
            calling = true;
            try
            {
                while (called.Count < CallAhead)
                {
                    var uncovered = UncoveredSkus(out var weight);
                    if (uncovered.Count == 0) return;
                    string first = StockLabelPrefix + uncovered[0];
                    Item got = CallContainer(item => item.GetLabelOrDefault(first, 0) >= 1, item =>
                    {
                        int n = 0;
                        foreach (string sku in uncovered)
                            if (item.GetLabelOrDefault(StockLabelPrefix + sku, 0) >= 1) n += weight == null ? 1 : weight[sku];
                        return n;
                    });
                    if (got == null) return;
                    called.Add(got);
                    Calls++;
                }
            }
            finally { calling = false; }
        }

        // The SKUs of the lines still to pick (open orders, then the waiting ones), in order, that no container present or
        // called holds; with several open orders, the lines that need each (null otherwise: one per SKU).
        private List<string> UncoveredSkus(out Dictionary<string, int> weight)
        {
            var skus = new List<string>();
            var w = Wall ? new Dictionary<string, int>() : null;
            void Need(string sku)
            {
                if (skus.Contains(sku)) { if (w != null) w[sku]++; return; }
                string label = StockLabelPrefix + sku;
                foreach (Item s in presented) if (s.GetLabelOrDefault(label, 0) >= 1) return;
                foreach (Item s in called) if (s.GetLabelOrDefault(label, 0) >= 1) return;
                skus.Add(sku);
                if (w != null) w[sku] = 1;
            }
            foreach (var o in open)
                foreach (string sku in o.Lines) if (o.Remaining.TryGetValue(sku, out int left) && left > 0) Need(sku);
            var waiting = WaitingOrders?.Invoke();
            int looked = 0;   // the next CallOrdersAhead waiting orders
            if (waiting != null && CallOrdersAhead > 0)
                foreach (Item order in waiting)
                {
                    if (order == null || order == CurrentJob || IsOpen(order)) continue;
                    if (++looked > CallOrdersAhead) break;
                    var list = pickListSource.GetPickList(order);
                    if (list != null) foreach (var kv in list) if (kv.Value > 0) Need(kv.Key);
                }
            weight = w;
            return skus;
        }

        // An order held open: its lines (pick-list order), what each still asks, its put-wall cell.
        private sealed class OpenOrder
        {
            public Item Order;
            public readonly List<string> Lines = new List<string>();
            public readonly Dictionary<string, int> Remaining = new Dictionary<string, int>();
            public int Cell;
            public bool InSlot;   // complete, in the job slot (its own process, its exit)
            public int LinesLeft { get { int n = 0; foreach (var kv in Remaining) if (kv.Value > 0) n++; return n; } }
        }

        private readonly List<OpenOrder> open = new List<OpenOrder>();   // in arrival order
        private readonly List<Item> presented = new List<Item>();      // sources at the station, in arrival order
        private readonly HashSet<Item> served = new HashSet<Item>();   // sources a line was picked from
        private bool picking;
        private int pieceSeq, run;

        private bool IsOpen(Item order)
        {
            foreach (var o in open) if (o.Order == order) return true;
            return false;
        }

        /// <summary>The orders held open (source-container mode), in arrival order — the one in the job slot included until
        /// it leaves.</summary>
        public IEnumerable<Item> OpenOrderItems
        {
            get { foreach (var o in open) yield return o.Order; }
        }

        /// <summary>Orders held open now (source-container mode).</summary>
        public int OpenOrderCount => open.Count;

        /// <summary>The put-wall cell (0..<see cref="OpenOrders"/>-1: the lowest free when it entered, kept until it leaves)
        /// of an open order; -1 = not open here.</summary>
        public int PutWallCell(Item order)
        {
            foreach (var o in open) if (o.Order == order) return o.Cell;
            return -1;
        }

        private void Open(Item order, Dictionary<string, int> pickList)
        {
            int cell = 0;
            for (bool taken = true; taken; )
            {
                taken = false;
                foreach (var x in open) if (x.Cell == cell) { taken = true; cell++; break; }
            }
            var o = new OpenOrder { Order = order, Cell = cell };
            foreach (var kv in pickList)
                if (kv.Value > 0) { o.Lines.Add(kv.Key); o.Remaining[kv.Key] = kv.Value; }
            open.Add(o);
        }

        /// <param name="delayStrategy">Pick-cycle duration sampler (supports ExpressionSampler on the container).</param>
        /// <param name="pickListSource">Resolves the SKU→qty list per container; null/empty list → container passes through unpicked.</param>
        /// <param name="stockCapacity">Max items held in the stock buffer; negative = unbounded.</param>
        /// <param name="stockStrategy">Optional admission strategy for stock items.</param>
        public PickingStation(
            string name,
            SimClock simClock,
            IRandomSampler delayStrategy,
            IPickListSource pickListSource,
            int stockCapacity = -1,
            InputStrategy stockStrategy = null,
            IVElement vElement = null)
            : base(name, simClock, delayStrategy, vElement)
        {
            this.pickListSource = pickListSource ?? new StaticPickListSource(null);

            stockPort   = new SkuStockPort(name + ".Stock", simClock, stockCapacity,
                                           OnStockArrived, stockStrategy, vElement);
            returnsPort = new ReturnsPort(name + ".Returns", simClock, vElement);
        }

        /// <summary>The station's location; its stock and returns ports stand there too, so carriers deliver source
        /// containers into the stock port and take them from the returns port as at any element with a location.</summary>
        public override string Location
        {
            get => base.Location;
            set
            {
                base.Location = value;
                if (stockPort != null) stockPort.Location = value;
                if (returnsPort != null) returnsPort.Location = value;
            }
        }

        /// <summary>Stock input port — wire upstream material flows into this element.</summary>
        public SkuStockPort GetStockPort() => stockPort;

        /// <summary>Returns port — wire its output link to the returns destination.</summary>
        public ReturnsPort GetReturnsPort() => returnsPort;

        public override void Start()
        {
            base.Start();
            currentPickList = null;
            stockPort.Start();
            returnsPort.Start();
            presented.Clear(); served.Clear(); open.Clear(); called.Clear(); faceTurnOf.Clear(); presentedAt.Clear(); calling = false;
            picking = false;
            pieceSeq = 0;
            run++;
            Picks = PickLines = SourcesPresented = FaceTurns = Calls = 0;
        }

        /// <summary>Warm-up: the source-container counters restart with the other statistics.</summary>
        public override void ResetStatistics()
        {
            base.ResetStatistics();
            Picks = PickLines = SourcesPresented = FaceTurns = Calls = 0;
        }

        // ── main input (containers) ──────────────────────────────────────────

        // several open orders: a place is a put-wall cell (the order in the job slot keeps its cell until it leaves)
        public override bool CheckAvailability(Item theItem) => Wall ? open.Count < OpenOrders : base.CheckAvailability(theItem);

        public override int GetFreeCapacity() => Wall ? Math.Max(0, OpenOrders - open.Count) : base.GetFreeCapacity();

        public override bool Receive(Item theItem)
        {
            if (!Wall) return base.Receive(theItem);
            if (open.Count >= OpenOrders) return false;
            Open(theItem, pickListSource.GetPickList(theItem) ?? new Dictionary<string, int>());
            if (!picking && IsState(ElementState.IDLE) && UnderlyingState != ElementState.RECEIVING) SetState(ElementState.RECEIVING);
            ReturnSources(onlyServed: true);   // the sources served before that no open order needs (this one included)
            stockPort.NotifyUpstream();
            TryPickLine();
            CallSources();
            if (open.Count < OpenOrders) NotifyInputLater();   // the next waiting order, after this event
            return true;
        }

        protected override void OnJobArrived(Item theItem)
        {
            currentPickList = pickListSource.GetPickList(theItem) ?? new Dictionary<string, int>();
            if (SourceContainers)
            {
                open.Clear();
                Open(theItem, currentPickList);
                ReturnSources(onlyServed: true);   // the last order's sources this one does not need
            }

            // Let upstream stock flows push while we wait for the pick to fill.
            stockPort.NotifyUpstream();

            TryStartPick();
            CallSources();
        }

        // ── stock arrivals ───────────────────────────────────────────────────

        private void OnStockArrived(Item theItem)
        {
            if (SourceContainers)
            {
                presented.Add(theItem);
                called.Remove(theItem);
                faceTurnOf.Remove(theItem);   // a new visit: no turn yet
                presentedAt[theItem] = simClock.GetSimulationTime();
                SourcesPresented++;
            }
            TryStartPick();
            CallSources();
        }

        private void TryStartPick()
        {
            if (SourceContainers) { TryPickLine(); return; }
            if (!IsState(ElementState.RECEIVING) || !stockPort.Has(currentPickList))
                return;

            // Move the picked items into the container.
            Item container = CurrentJob;
            foreach (var kv in currentPickList)
                foreach (var item in stockPort.Draw(kv.Key, kv.Value))
                    container.AddItem(item);

            StartJob();
        }

        // ── source containers ────────────────────────────────────────────────

        // The next line a source present can serve: turn (if its face differs), then pick. One open order: when every line is
        // picked the order's own process starts. Several: a complete order goes into the free job slot first (its process,
        // its exit), else the rule's line. A line waiting for a source with the port full makes room.
        private void TryPickLine()
        {
            if (picking) return;
            if (!Wall)
            {
                if (!IsState(ElementState.RECEIVING) || CurrentJob == null || open.Count == 0) return;
            }
            else
            {
                if (!IsState(ElementState.IDLE)) return;   // the slot holds an order in its process or at its exit
                foreach (var o in open)
                    if (!o.InSlot && o.LinesLeft == 0)
                    {
                        o.InSlot = true;
                        LoadJob(o.Order);
                        StartJob();
                        return;
                    }
            }
            bool waiting = false;
            OpenOrder best = null; string bestSku = null; Item bestSource = null;
            foreach (var o in open)
            {
                if (o.InSlot) continue;
                foreach (string sku in o.Lines)
                {
                    if (o.Remaining[sku] <= 0) continue;
                    Item source = SourceFor(sku);
                    if (source == null) { waiting = true; continue; }
                    if (best == null || (OpenOrderRule == OpenOrderRule.NearestCompletion && o.LinesLeft < best.LinesLeft))
                    { best = o; bestSku = sku; bestSource = source; }
                    break;   // this order's first line a source serves
                }
                if (best != null && OpenOrderRule == OpenOrderRule.OldestOrder) break;
            }
            if (best != null) { StartLine(best, bestSku, bestSource); return; }
            if (!Wall && !waiting) { StartJob(); return; }
            if (waiting && stockPort.GetFreeCapacity() <= 0) ReturnSources(onlyServed: false);   // room for the source a line waits for
        }

        // The first source present holding the SKU.
        private Item SourceFor(string sku)
        {
            string label = StockLabelPrefix + sku;
            foreach (Item s in presented)
                if (s.GetLabelOrDefault(label, 0) >= 1) return s;
            return null;
        }

        private void StartLine(OpenOrder o, string sku, Item source)
        {
            picking = true;
            Item order = o.Order;
            string face = order.GetLabelText(FaceLabelPrefix + sku);
            if (string.IsNullOrEmpty(face)) face = source.GetLabelText(FaceLabelPrefix + sku);
            int steps = string.IsNullOrEmpty(face) ? 0 : TurnSteps(source.GetLabelText(FaceLabel), face);
            double turn = 0;
            if (steps > 0)
            {
                FaceTurns++;
                turn = Math.Max(0, FaceTurnBaseTime) + steps * Math.Max(0, FaceTurnTime);
                faceTurnOf[source] = new FaceTurn(source, source.GetLabelText(FaceLabel), face, steps,
                                                  simClock.GetSimulationTime(), turn);
            }
            if (!string.IsNullOrEmpty(face)) source.SetLabelValue(FaceLabel, face);   // the face it presents now (a view turns it)
            double pick = SimuLean.Expressions.Samplers.Sample(LineTime, order, this);
            SetState(ElementState.PROCESSING);
            ScheduleWork(new LineDone(this, run, o, sku, source), turn + pick);
        }

        /// <summary>A face turn of a source container at the station (read-only, for views): the face it showed and the one
        /// asked (labels as the model writes them, numbers 1..<see cref="Faces"/>), the steps between them, and when the turn
        /// started and how long it takes (model time; the line's pick follows it).</summary>
        public sealed class FaceTurn
        {
            public Item Source { get; }
            public string From { get; }
            public string To { get; }
            public int Steps { get; }
            public double Start { get; }
            public double Duration { get; }
            public double End => Start + Duration;

            public FaceTurn(Item source, string from, string to, int steps, double start, double duration)
            { Source = source; From = from; To = to; Steps = steps; Start = start; Duration = duration; }
        }

        private readonly Dictionary<Item, FaceTurn> faceTurnOf = new Dictionary<Item, FaceTurn>();
        private readonly Dictionary<Item, double> presentedAt = new Dictionary<Item, double>();

        /// <summary>When <paramref name="source"/> arrived at the stock port in its present visit (NaN: it is not here).
        /// Read-only: a view turns a container that arrives showing another face than its label to that face.</summary>
        public double PresentedAt(Item source)
            => source != null && presentedAt.TryGetValue(source, out double t) ? t : double.NaN;

        /// <summary>The last face turn of <paramref name="source"/> in its present visit (null: it has not turned since it
        /// arrived, or it is not here). Read-only: views turn the container with it.</summary>
        public FaceTurn FaceTurnOf(Item source)
            => source != null && faceTurnOf.TryGetValue(source, out var t) ? t : null;

        /// <summary>Steps between adjacent faces from <paramref name="from"/> to <paramref name="to"/> (numbers 1..Faces, the
        /// shorter way round); a face that is not a number counts one step when it differs; none from an unknown face.</summary>
        public int TurnSteps(string from, string to)
        {
            if (string.IsNullOrEmpty(to) || string.IsNullOrEmpty(from) || from == to) return 0;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (double.TryParse(from, System.Globalization.NumberStyles.Float, inv, out double a) &&
                double.TryParse(to, System.Globalization.NumberStyles.Float, inv, out double b))
            {
                int n = Math.Max(1, Faces);
                int d = (((int)Math.Round(a) - (int)Math.Round(b)) % n + n) % n;
                return Math.Min(d, n - d);
            }
            return 1;
        }

        private sealed class LineDone : IEvent
        {
            private readonly PickingStation station; private readonly int run; private readonly OpenOrder order;
            private readonly string sku; private readonly Item source;
            public LineDone(PickingStation station, int run, OpenOrder order, string sku, Item source)
            { this.station = station; this.run = run; this.order = order; this.sku = sku; this.source = source; }
            public void Execute() => station.LineDoneAt(run, order, sku, source);
        }

        private void LineDoneAt(int lineRun, OpenOrder o, string sku, Item source)
        {
            if (lineRun != run) return;   // work of an earlier run
            picking = false;
            bool completed = false;
            if (open.Contains(o) && o.Remaining.TryGetValue(sku, out int left))
            {
                Item order = o.Order;
                string label = StockLabelPrefix + sku;
                int stock = (int)Math.Floor(source.GetLabelOrDefault(label, 0));
                int k = Math.Max(0, Math.Min(left, stock));
                source.SetLabelValue(label, stock - k);
                double now = simClock.GetSimulationTime();
                for (int i = 0; i < k; i++)
                {
                    var piece = new Item(now);
                    piece.SetId(sku, ++pieceSeq, 0);
                    order.AddItem(piece);
                }
                o.Remaining[sku] = left - k;
                Picks += k;
                if (left - k == 0) PickLines++;
                served.Add(source);
                completed = o.LinesLeft == 0;
            }
            SetState(ElementState.RECEIVING);
            // several open orders: a source no open line needs goes back now — unless this line completed an order (the
            // order entering in its place may need it: checked when it enters, or when none does)
            if (Wall && !completed) ReturnSources(onlyServed: true);
            TryPickLine();
            CallSources();
        }

        // True when a line of an open order (not yet complete) still needs a SKU the source holds.
        private bool Needed(Item source)
        {
            foreach (var o in open)
            {
                if (o.InSlot) continue;
                foreach (var kv in o.Remaining)
                    if (kv.Value > 0 && source.GetLabelOrDefault(StockLabelPrefix + kv.Key, 0) >= 1) return true;
            }
            return false;
        }

        // Returns the sources no open line needs: those that served a line, or (making room) any; oldest first.
        private void ReturnSources(bool onlyServed)
        {
            bool any = false;
            for (int i = 0; i < presented.Count;)
            {
                Item s = presented[i];
                if ((onlyServed && !served.Contains(s)) || Needed(s)) { i++; continue; }
                presented.RemoveAt(i);
                served.Remove(s);
                faceTurnOf.Remove(s);
                presentedAt.Remove(s);
                stockPort.Remove(s);
                returnsPort.Dispatch(s);
                any = true;
            }
            if (any) stockPort.NotifyUpstream();   // room for the next source
        }

        /// <summary>The container left: batch-return all non-picked stock (before the slot is free); source containers stay
        /// for the next order (returned in <see cref="OnJobLeft"/> when none enters).</summary>
        protected override void OnJobLeaving()
        {
            if (ReturnLeftovers && !SourceContainers)
                foreach (var leftover in stockPort.DrainAll())
                    returnsPort.Dispatch(leftover);
            currentPickList = null;
            if (SourceContainers)
            {
                Item leaving = ActiveProcess?.GetItem();
                if (Wall) open.RemoveAll(o => o.Order == leaving);
                else open.Clear();
            }
        }

        protected override void OnJobLeft()
        {
            if (Wall)
            {
                if (open.Count > 0 && !picking && IsState(ElementState.IDLE) && UnderlyingState != ElementState.RECEIVING)
                    SetState(ElementState.RECEIVING);   // the other open orders are still here
                ReturnSources(onlyServed: true);
                stockPort.NotifyUpstream();
                TryPickLine();
                CallSources();
                return;
            }
            if (SourceContainers && CurrentJob == null) ReturnSources(onlyServed: true);   // no next order waiting
            stockPort.NotifyUpstream();
            CallSources();
        }

        public override int GetQueueLength()
            => stockPort.GetQueueLength() + (Wall ? open.Count : CurrentJob != null ? 1 : 0);

        /// <summary>Its own counters, in the source-container mode only (a station picking from stock items reports none):
        /// <c>picks</c>, <c>pick_lines</c>, <c>source_containers</c>, <c>face_turns</c>, <c>lines_per_presentation</c>.</summary>
        public void ReportMetrics(Action<string, double> set)
        {
            if (!SourceContainers) return;
            set(Results.ResultMetrics.Picks, Picks);
            set(Results.ResultMetrics.PickLines, PickLines);
            set(Results.ResultMetrics.SourceContainers, SourcesPresented);
            set(Results.ResultMetrics.FaceTurns, FaceTurns);
            set(Results.ResultMetrics.LinesPerPresentation, SourcesPresented > 0 ? (double)PickLines / SourcesPresented : 0);
        }
    }
}
