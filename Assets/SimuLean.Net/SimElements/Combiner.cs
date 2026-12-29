using System;
using System.Collections.Generic;

namespace SimuLean
{
    /// <summary>
    /// Combiner: a main item (the job) and the required number of components from each component input; when all are
    /// there they are assembled for the sampled delay. <see cref="Capacity"/> assemblies run in parallel,
    /// each an <see cref="Assembly"/> with its own main item, components, requirements and matching (a copy of
    /// the pull mode, updated by its own main item): a component goes to the first assembly (in slot order) that is
    /// gathering, has room on that input and admits it. With one assembly it is the single-job combiner it always was —
    /// an assembly waiting for its resources already gathers the components of its next job.
    /// </summary>
    public class Combiner : Element, IWorkStation, SimuLean.Resources.IResourceUser, SimuLean.Resources.IInterruptibleStation,
                            ISetupStation, ITurnHost
    {
        /// <summary>One assembly of the combiner: its job slot, main item, components per input and matching.</summary>
        public sealed class Assembly
        {
            public int Index { get; internal set; }
            /// <summary>The job slot (state, item, timing; per-slot statistics).</summary>
            public ServerProcess Process { get; internal set; }
            /// <summary>What this assembly admits (the pull mode, updated by its own main item).</summary>
            public InputStrategy Match { get; internal set; }
            internal int[] Requirements;
            internal List<Item>[] Parts;
            internal readonly List<Item> Cycle = new List<Item>();
            // the stock labels its main item gets when the process ends (StockFromComponents), and how much each adds
            internal readonly List<KeyValuePair<string, double>> Stock = new List<KeyValuePair<string, double>>();

            public ElementState State => Process.GetState();
            /// <summary>The main item (with the components attached once assembled), or null when idle.</summary>
            public Item Main => Process.GetState() != ElementState.IDLE ? Process.GetItem() : null;
            /// <summary>The components gathered on input <paramref name="input"/> (not attached yet).</summary>
            public IReadOnlyList<Item> PartsOf(int input) => Parts[input];
            /// <summary>Gathering: the main item is here (also while waiting for resources or setting up: components of its
            /// next job; and while the assembly still turns over after the previous job, for the main item that came in during
            /// its ready-ahead window).</summary>
            public bool Gathering => State == ElementState.RECEIVING
                                     || (State == ElementState.WAITING_FOR_RESOURCE || State == ElementState.SETUP) && Process.GetItem() != null;
            /// <summary>Turning over after its job left (<see cref="StationSetup.After"/>), with no main item yet.</summary>
            internal bool TurnHeld => Process.Turning && Process.GetItem() == null;
        }

        private readonly int[] requirements;      // the template of every assembly
        private readonly string name;
        private readonly IRandomSampler delay;
        private readonly CombinerInput[] inputs;
        private readonly bool batchMode;          // true = the components travel on as sub-items; false = consumed
        private readonly InputStrategy pullMode;
        private readonly bool updateRequirementsEnabled;
        private readonly List<string> updateLabels;
        private Assembly[] assemblies;
        private readonly List<Assembly> blocked = new List<Assembly>();   // finished, waiting to leave (in that order)
        private double totalServiceTime;
        private int completedJobs;

        /// <param name="requirements">Components per input.</param>
        /// <param name="delayStrategy">Assembly time.</param>
        /// <param name="batchMode">True = the components travel on as sub-items of the main item; false = consumed.</param>
        /// <param name="pullMode">What the component inputs admit (default: every item); each assembly has its own copy.</param>
        /// <param name="updateRequirements">Requirements read from the main item's labels (<paramref name="updateLabels"/>).</param>
        /// <param name="capacity">Assemblies in parallel (≥ 1).</param>
        public Combiner(
            int[] requirements,
            IRandomSampler delayStrategy,
            string name,
            SimClock simClock,
            bool batchMode = false,
            InputStrategy pullMode = null,
            bool updateRequirements = false,
            List<string> updateLabels = null,
            IVElement vElement = null,
            int capacity = 1)
            : base(name, simClock, vElement)
        {
            this.requirements = (int[])requirements.Clone();
            this.name = name;
            this.delay = delayStrategy;
            this.batchMode = batchMode;
            this.pullMode = pullMode ?? new DefaultStrategy();
            this.updateRequirementsEnabled = updateRequirements;
            this.updateLabels = updateLabels;
            Capacity = Math.Max(1, capacity);
            inputs = new CombinerInput[requirements.Length];
            for (int i = 0; i < requirements.Length; i++)
                inputs[i] = new CombinerInput(this, i, $"{name}.Input{i}", simClock, vElement);
        }

        /// <summary>Assemblies in parallel.</summary>
        public int Capacity { get; }

        /// <summary>
        /// Numeric label the assembled item gets as its load height (a palletizer's pallet with its load, so a
        /// storage with physical dimensions or a stacker's height limit can check it): the main item's own height plus the
        /// layers of components on it (<see cref="LoadHeight"/>). Not set when it cannot be known (a component without a
        /// height, or no layers per <see cref="PartsPerLayer"/> nor footprints). Null / empty = off.
        /// </summary>
        public string HeightLabel { get; set; } = SimuLean.Storage.StorageSystem.DefaultHeightLabel;

        /// <summary>Components per layer of the load (in arrival order); 0 = from the footprints (labels <c>length</c> /
        /// <c>width</c> of the main item and the components), packed as the view lays them out.</summary>
        public int PartsPerLayer { get; set; }

        /// <summary>
        /// Decanting: each component's units are added to the main item's stock label <see cref="StockLabelPrefix"/><c>&lt;SKU&gt;</c>
        /// when the assembly's process ends — a case decanted into a tote adds its pieces to the tote's stock, which a
        /// <see cref="PickingStation"/> in source-container mode then picks from. The SKU is the component's label
        /// <see cref="StockSkuLabel"/> (else its type), the units its label <see cref="StockUnitsLabel"/> (else 1; 0 or less adds
        /// nothing); a label the main item already holds is added to. Off by default. Independent of the batch mode (with it the
        /// components also travel on as sub-items).
        /// </summary>
        public bool StockFromComponents { get; set; }

        /// <summary>When an assembly's set is complete, each label of a component that the main item does not hold is
        /// copied onto it (components in input order, so the first that carries a label wins; the main item's own labels are
        /// kept). Off by default. Lets a main item take a value from what it is matched with, such as a place token.</summary>
        public bool CopyComponentLabels { get; set; }

        /// <summary>The component's label that names its SKU (default <c>sku</c>, as a pick face's loads).</summary>
        public string StockSkuLabel { get; set; } = PickFace.SkuLabel;

        /// <summary>The component's numeric label that holds its units (default <c>units</c>; absent = 1).</summary>
        public string StockUnitsLabel { get; set; } = DefaultStockUnitsLabel;

        /// <summary>The main item's stock label of SKU X is <c>&lt;prefix&gt;X</c> (default <c>stock_</c>, the picking station's).</summary>
        public string StockLabelPrefix { get; set; } = PickingStation.DefaultStockLabelPrefix;

        /// <summary>The default units label of <see cref="StockFromComponents"/>.</summary>
        public const string DefaultStockUnitsLabel = "units";

        /// <summary>Resources each assembly needs (dispatcher, requirements, release); null = none.</summary>
        public SimuLean.Resources.StationResources Resources { get; set; }

        /// <summary>The assemblies (views: one slot each).</summary>
        public IReadOnlyList<Assembly> Assemblies => assemblies;

        /// <summary>The first assembly's job slot (single-assembly views); null before <see cref="Start"/>.</summary>
        public ServerProcess ActiveProcess => assemblies?[0].Process;

        /// <summary>The item labels it writes itself.</summary>
        public override IEnumerable<string> OwnLabels
            => StockFromComponents ? new[] { HeightLabel, StockLabelPrefix + "*" } : new[] { HeightLabel };

        public override void Start()
        {
            base.Start();
            assemblies = new Assembly[Capacity];
            for (int k = 0; k < Capacity; k++)
            {
                var a = new Assembly
                {
                    Index = k, Process = new ServerProcess(this, delay, simClock, k), Match = pullMode.Copy(),
                    Requirements = (int[])requirements.Clone(), Parts = new List<Item>[inputs.Length],
                };
                for (int i = 0; i < inputs.Length; i++) a.Parts[i] = new List<Item>();
                a.Process.SetState(ElementState.IDLE);
                assemblies[k] = a;
            }
            blocked.Clear();
            awaitingExit.Clear();
            ForgetExitReservations();
            totalServiceTime = 0;
            completedJobs = 0;
            Setup?.ResetStatistics();
            foreach (var input in inputs) input.Start();
        }

        public override void ResetStatistics()
        {
            base.ResetStatistics();
            totalServiceTime = 0;
            completedJobs = 0;
            Setup?.ResetStatistics();
            if (assemblies != null) foreach (var a in assemblies) a.Process.ResetStatistics();
        }

        /// <summary>Time share processing: one assembly = the element's; several = the mean of the assemblies (as a Multi-Server).</summary>
        public double GetUtilization()
        {
            if (assemblies == null || Capacity == 1) return GetStateRatio(ElementState.PROCESSING);
            double sum = 0;
            foreach (var a in assemblies) sum += a.Process.GetStateRatio(ElementState.PROCESSING);
            return sum / assemblies.Length;
        }

        /// <summary>Mean sampled assembly time of the completed jobs.</summary>
        public double GetMeanServiceTime() => completedJobs > 0 ? totalServiceTime / completedJobs : 0.0;

        /// <summary>The main items (with their sub-items) — for views to clear.</summary>
        public IEnumerable<Item> GetItems()
        {
            if (assemblies == null) yield break;
            foreach (var a in assemblies) if (a.Main != null) yield return a.Main;
        }

        // ── ports ────────────────────────────────────────────────────────────

        public CombinerInput GetComponentInput(int i)
        {
            if (i < 0 || i >= inputs.Length) throw new ArgumentOutOfRangeException(nameof(i), "Index out of range");
            return inputs[i];
        }

        public int GetInputsCount() => inputs.Length;

        /// <summary>Its component inputs: a component entering one enters the combiner (its reactions' <c>ItemEntered</c>).</summary>
        public override IReadOnlyList<Element> EntryPorts => inputs;

        // Origins connected so far, in connection order (index 0 = main input).
        private readonly List<Element> connectedOrigins = new List<Element>();

        /// <summary>The element connected to the main input (null = none yet, or the main items come from a list).</summary>
        public Element MainOrigin => connectedOrigins.Count > 0 ? connectedOrigins[0] : null;

        /// <summary>The element wired to connection <paramref name="connectionIndex"/> (0 = main, k = component input k − 1);
        /// null = none (the input pulls from a list, or is not wired).</summary>
        public Element InputOrigin(int connectionIndex)
            => connectionIndex >= 0 && connectionIndex < connectedOrigins.Count ? connectedOrigins[connectionIndex] : null;

        /// <summary>
        /// Optional explicit connection order: element i of the list feeds connection i (0 = main input, k ≥ 1 =
        /// component input k − 1). Evaluated lazily the first time a link is wired (Unity: <c>UnityCombiner.inputOrder</c>;
        /// headless: the <c>inputOrder</c> config parameter). Origins not in the list fall back to connection order.
        /// </summary>
        public Func<IList<Element>> InputOrderProvider { get; set; }

        /// <summary>The element receiving connection <paramref name="connectionIndex"/>: 0 = this combiner (main item),
        /// k ≥ 1 = component input k − 1.</summary>
        public Element GetInputPort(int connectionIndex)
        {
            if (connectionIndex == 0) return this;
            if (connectionIndex < 1 || connectionIndex > inputs.Length)
                throw new ArgumentOutOfRangeException(nameof(connectionIndex),
                    $"Combiner '{name}' has {inputs.Length + 1} input connections (main + {inputs.Length} component inputs); " +
                    $"connection {connectionIndex} does not exist.");
            return inputs[connectionIndex - 1];
        }

        /// <summary>
        /// Connect every upstream element the normal way: the first connection (or position 0 of
        /// <see cref="InputOrderProvider"/>) becomes the main input, the next ones component inputs 0, 1, … in order. The
        /// same origin always maps to the same port.
        /// </summary>
        public override Element ResolveInputFor(Element origin)
        {
            int index = -1;
            IList<Element> order = InputOrderProvider?.Invoke();
            if (order != null) index = order.IndexOf(origin);

            if (index < 0) index = connectedOrigins.IndexOf(origin);
            if (index < 0)
            {
                index = 0;
                while ((index < connectedOrigins.Count && connectedOrigins[index] != null)
                       || (order != null && index < order.Count && order[index] != null && order[index] != origin))
                    index++;
            }

            while (connectedOrigins.Count <= index) connectedOrigins.Add(null);
            connectedOrigins[index] = origin;
            return GetInputPort(index);
        }

        // ── component inputs ─────────────────────────────────────────────────

        /// <summary>The assembly that takes <paramref name="item"/> on input <paramref name="input"/>: the first gathering
        /// one with room there whose matching admits it (<paramref name="matching"/> false = room only); null if none.</summary>
        internal Assembly TargetFor(int input, Item item, Element origin, bool matching)
        {
            if (assemblies == null) return null;
            foreach (var a in assemblies)
                if (a.Gathering && a.Parts[input].Count < a.Requirements[input]
                    && (!matching || a.Match.Admits(inputs[input], item, origin)))
                    return a;
            return null;
        }

        /// <summary>The assembly that has <paramref name="item"/> among its components or would take it now (its matching admits it
        /// and it still needs one), or null: where a carrier brings it to. Changes nothing.</summary>
        public Assembly AssemblyFor(Item item)
        {
            if (assemblies == null || item == null) return null;
            foreach (var a in assemblies)
                foreach (var parts in a.Parts) if (parts.Contains(item)) return a;
            for (int i = 0; i < inputs.Length; i++)
                if (TargetFor(i, item, InputOrigin(i + 1), true) is Assembly a) return a;
            return null;
        }

        /// <summary>Components waiting on input <paramref name="input"/> (every assembly).</summary>
        internal int Waiting(int input)
        {
            int n = 0;
            if (assemblies != null) foreach (var a in assemblies) n += a.Parts[input].Count;
            return n;
        }

        /// <summary>Room on input <paramref name="input"/>: the gathering assemblies' (or one assembly's requirement when none gathers).</summary>
        internal int Room(int input)
        {
            if (assemblies == null) return requirements[input];
            int room = 0; bool any = false;
            foreach (var a in assemblies)
                if (a.Gathering) { any = true; room += Math.Max(0, a.Requirements[input] - a.Parts[input].Count); }
            if (any) return room;
            int free = assemblies[0].Requirements[input] - assemblies[0].Parts[input].Count;   // one assembly: its own room
            return Capacity == 1 ? free : assemblies[0].Requirements[input];
        }

        /// <summary>A component arrived on <paramref name="input"/> for <paramref name="a"/>: true when it completed the set.</summary>
        internal bool ComponentReceived(Assembly a, int input, Item item)
        {
            a.Parts[input].Add(item);
            vElement.LoadItem(item);
            return TryAssemble(a);
        }

        /// <summary>Every assembly checks its set (an input asked again).</summary>
        internal void CheckAssemblies()
        {
            if (assemblies == null) return;
            foreach (var a in assemblies) TryAssemble(a);
        }

        // ── the cycle ────────────────────────────────────────────────────────

        public override bool CheckAvailability(Item theItem)
        {
            if (assemblies == null) return false;
            int idle = 0;
            foreach (var a in assemblies) if (a.State == ElementState.IDLE) idle++;
            // else an assembly turning over within its ready-ahead window, kept for the main items reserved here
            return idle > 0 || ReadyTurn() != null && IsRoomReservedFor(theItem);
        }

        // the first assembly turning over within its ready-ahead window with no main item yet, or null
        private Assembly ReadyTurn()
        {
            foreach (var a in assemblies) if (a.TurnHeld && a.Process.TurnReady) return a;
            return null;
        }

        /// <summary>A turn after the job left counts as work in hand (an AfterCurrent stop waits for it, also while its crew
        /// comes): the turn after a day's last job is done that day.</summary>
        protected override bool HasWorkInProgress
        {
            get
            {
                if (assemblies != null) foreach (var a in assemblies) if (a.Process.Turning) return true;
                return base.HasWorkInProgress;
            }
        }

        // Assemblies whose set is complete and waits for a place downstream, oldest first.
        private readonly List<Assembly> awaitingExit = new List<Assembly>();

        public override int GetFreeCapacity()
        {
            if (assemblies == null) return 0;
            int n = 0;
            foreach (var a in assemblies) if (a.State == ElementState.IDLE || a.TurnHeld && a.Process.TurnReady) n++;
            return n;
        }

        /// <summary>The components waiting in the inputs.</summary>
        public override int GetQueueLength()
        {
            int n = 0;
            for (int i = 0; i < inputs.Length; i++) n += Waiting(i);
            return n;
        }

        public override bool Receive(Item theItem)
        {
            Assembly a = null;
            foreach (var x in assemblies) if (x.State == ElementState.IDLE) { a = x; break; }
            a ??= ReadyTurn();   // still turning over: it gathers now and assembles when the turn ends
            if (a == null) return false;
            a.Process.SetItem(theItem);
            a.Process.job = null;
            if (!a.Process.Turning) SetSlot(a, ElementState.RECEIVING);
            // The main item sets what its assembly admits and needs; the inputs offer what they have and ask for more.
            a.Match.UpdateStrategy(theItem);
            UpdateRequirements(a, theItem);
            for (int i = 0; i < inputs.Length; i++) inputs[i].Unblock();
            return true;
        }

        private void UpdateRequirements(Assembly a, Item theItem)
        {
            if (!updateRequirementsEnabled || updateLabels == null) return;
            for (int i = 0; i < updateLabels.Count && i < inputs.Length; i++)
            {
                // a main item without the label needs the configured number (it kept the previous job's)
                var labelValue = theItem.GetLabelValue(updateLabels[i]);
                a.Requirements[i] = labelValue != null ? Convert.ToInt32(labelValue) : requirements[i];
            }
        }

        // All components there (and the main item gathering): attach them, then acquire the resources and process.
        private bool TryAssemble(Assembly a)
        {
            if (a.State != ElementState.RECEIVING) return false;
            for (int i = 0; i < inputs.Length; i++)
                if (a.Parts[i].Count < a.Requirements[i]) return false;

            // Attached in both modes so the views can show / dispose them when processing starts; without batchMode
            // they are detached again there (consumed).
            Item main = a.Process.GetItem();
            a.Cycle.Clear();
            for (int i = 0; i < inputs.Length; i++)
            {
                int take = a.Requirements[i];
                for (int k = 0; k < take && a.Parts[i].Count > 0; k++)
                {
                    Item c = a.Parts[i][0];
                    a.Parts[i].RemoveAt(0);
                    main.AddItem(c);
                    a.Cycle.Add(c);
                }
            }
            if (!string.IsNullOrEmpty(HeightLabel))
            {
                double h = LoadHeight(main, a.Cycle, HeightLabel, PartsPerLayer);
                if (!double.IsNaN(h)) main.SetLabelValue(HeightLabel, h);
            }
            if (CopyComponentLabels)
                foreach (Item c in a.Cycle) SequencingStation.CopyLabelsKeeping(c, main);
            a.Stock.Clear();
            if (StockFromComponents)
                foreach (Item c in a.Cycle)
                {
                    var s = StockOf(c);
                    if (s.Value > 0) a.Stock.Add(s);   // no units, nothing to add (a negative count would take stock away)
                }
            StartJob(a);
            return true;
        }

        // the stock label a component adds to and its units (read when the set is assembled: consumed components are gone at
        // the end of the process)
        private KeyValuePair<string, double> StockOf(Item component)
        {
            string sku = string.IsNullOrEmpty(StockSkuLabel) ? null : component.GetLabelText(StockSkuLabel);
            if (string.IsNullOrEmpty(sku)) sku = component.Name;
            double units = 1;
            if (!string.IsNullOrEmpty(StockUnitsLabel) && component.HasLabel(StockUnitsLabel))
            {
                double? n = component.GetLabelValue(StockUnitsLabel);
                if (n.HasValue) units = n.Value;
                else if (double.TryParse(component.GetLabelText(StockUnitsLabel), System.Globalization.NumberStyles.Float,
                                         System.Globalization.CultureInfo.InvariantCulture, out double parsed))
                    units = parsed;   // a count kept as text
            }
            return new KeyValuePair<string, double>((StockLabelPrefix ?? "") + sku, units);
        }

        // the main item gets its components' stock (decanting): added to the labels it holds
        private static void WriteStock(Assembly a, Item main)
        {
            foreach (var s in a.Stock) main.SetLabelValue(s.Key, main.GetLabelOrDefault(s.Key, 0) + s.Value);
            a.Stock.Clear();
        }

        /// <summary>
        /// Height of <paramref name="main"/> with <paramref name="parts"/> on its top: its own height (label
        /// <paramref name="heightLabel"/>, 0 when missing) plus the layers, each as high as its highest part. Layers of
        /// <paramref name="perLayer"/> parts in order, or (0) packed on the main item's footprint as the Combiner's view does:
        /// side by side across its width, a new row along its length when the row is full, a new layer when the top is full
        /// (labels <c>width</c> / <c>length</c>; also with the parts turned a quarter, the lower of the two, as the view). A
        /// walled container (label <c>loadFloor</c>: its inside floor, below its height) takes the parts inside, on its floor
        /// and in <see cref="ContainerInside"/> of its footprint: its own height, or its contents' top when they stand out of
        /// it (a tote with a carton in it is not a tote with a carton on it). NaN when unknown: a part without
        /// a height, or footprints missing.
        /// </summary>
        public static double LoadHeight(Item main, IList<Item> parts, string heightLabel, int perLayer)
        {
            string lengthLabel = SimuLean.Storage.StorageSystem.DefaultLengthLabel, widthLabel = SimuLean.Storage.StorageSystem.DefaultWidthLabel;
            double baseHeight = Math.Max(0, main.GetLabelOrDefault(heightLabel, 0));
            if (parts == null || parts.Count == 0) return main.HasLabel(heightLabel) ? baseHeight : double.NaN;
            foreach (Item p in parts) if (!(p.GetLabelOrDefault(heightLabel, 0) > 0)) return double.NaN;
            double floor = main.GetLabelOrDefault(SimuLean.Storage.StorageSystem.DefaultLoadFloorLabel, 0);
            bool inside = floor > 0 && floor < baseHeight;
            double LoadOn(double layers) => inside ? Math.Max(baseHeight, floor + layers) : baseHeight + layers;

            if (perLayer > 0)
            {
                double total = 0, layer = 0;
                for (int k = 0; k < parts.Count; k++)
                {
                    if (k > 0 && k % perLayer == 0) { total += layer; layer = 0; }
                    layer = Math.Max(layer, parts[k].GetLabelOrDefault(heightLabel, 0));
                }
                return LoadOn(total + layer);
            }

            double width = main.GetLabelOrDefault(widthLabel, 0), length = main.GetLabelOrDefault(lengthLabel, 0);
            if (!(width > 0) || !(length > 0)) return double.NaN;
            foreach (Item p in parts)
                if (!(p.GetLabelOrDefault(widthLabel, 0) > 0) || !(p.GetLabelOrDefault(lengthLabel, 0) > 0)) return double.NaN;
            if (inside) { width *= ContainerInside; length *= ContainerInside; }
            return LoadOn(Math.Min(Layers(parts, width, length, heightLabel, widthLabel, lengthLabel, false),
                                   Layers(parts, width, length, heightLabel, widthLabel, lengthLabel, true)));
        }

        /// <summary>The share of a walled container's outer footprint its inside floor offers (the library tote: 0.356 /
        /// 0.404); the Combiner's view packs inside it too.</summary>
        public const double ContainerInside = 0.86;

        // the height of the layers of parts packed on a width x length top (turned: each part a quarter turned), as the
        // view lays them out (TopPacking)
        private static double Layers(IList<Item> parts, double width, double length, string heightLabel, string widthLabel,
                                     string lengthLabel, bool turned)
        {
            var sizes = new List<(double x, double y, double z)>(parts.Count);
            foreach (Item p in parts)
            {
                double w = p.GetLabelOrDefault(widthLabel, 0), l = p.GetLabelOrDefault(lengthLabel, 0);
                if (turned) (w, l) = (l, w);
                sizes.Add((w, p.GetLabelOrDefault(heightLabel, 0), l));
            }
            return TopPacking.Height(width, length, sizes);
        }

        // The set is complete: set up (if its Setup says so), then the process resources (if any), then the process.
        private void StartJob(Assembly a)
        {
            if (!TryReserveExit(a.Process.GetItem()))
            {
                // no place downstream can be promised: the set waits (BLOCKED) until one can
                if (!awaitingExit.Contains(a)) awaitingExit.Add(a);
                SetSlot(a, ElementState.BLOCKED);
                return;
            }
            bool setup = Setup != null && Setup.Needed(a.Process, a.Process.GetItem());
            if (setup)
            {
                Setup.Begin(this, a.Process, Resources, this);
                return;
            }
            BeginProcess(a);
        }

        private void BeginProcess(Assembly a)
        {
            if (Resources != null)
            {
                SetSlot(a, ElementState.WAITING_FOR_RESOURCE);
                var p = a.Process;
                p.job = Resources.Acquire(this, p.GetItem(), () => ((IWorkStation)this).StartProcessing(p));
            }
            else ((IWorkStation)this).StartProcessing(a.Process);
        }

        /// <summary>Its setup before each assembly's process (null = none); the previous main item is tracked per assembly.</summary>
        public StationSetup Setup { get; set; }

        /// <summary>The idle assembly that takes the next main item (the first idle one) is set up for <paramref name="item"/>.</summary>
        public bool IsSetUpFor(Item item)
        {
            if (Setup == null || assemblies == null) return false;
            foreach (var a in assemblies) if (a.State == ElementState.IDLE) return Setup.Matches(a.Process, item);
            return false;
        }

        void ISetupHost.SetupState(ServerProcess slot, ElementState state) => SetSlot(assemblies[slot.Index], state);

        void ISetupHost.SetupEnded(ServerProcess slot, bool keptResources)
        {
            if (keptResources) ((IWorkStation)this).StartProcessing(slot);   // the setup's resources stay for the process
            else BeginProcess(assemblies[slot.Index]);
        }

        internal override double ExpectedWorkTime(Item item)
        {
            if (assemblies != null && item != null)
                foreach (var a in assemblies) if (a.Process.GetItem() == item) return a.Process.ExpectedLeft();
            return double.NaN;
        }

        internal override bool WorksOn(Item item)
        {
            if (assemblies != null && item != null)
                foreach (var a in assemblies) if (a.Process.GetItem() == item) return true;
            return false;
        }

        void IWorkStation.StartProcessing(ServerProcess p)
        {
            var a = assemblies[p.Index];
            SetSlot(a, ElementState.PROCESSING);
            double time = SimuLean.Expressions.Samplers.Sample(delay, p.GetItem(), this);
            p.loadTime = simClock.GetSimulationTime();
            p.lastDelay = time;
            vElement.UnloadItem(p.GetItem());
            if (!batchMode)
            {
                // Not batch mode: the components are consumed — only the main item (with what it carried in) continues.
                List<Item> subs = p.GetItem().GetSubItems();
                if (subs != null) foreach (Item c in a.Cycle) subs.Remove(c);
                foreach (Item c in a.Cycle) simClock.Context.RaiseItemLeftModel(this, c);
            }
            a.Cycle.Clear();
            var work = ScheduleWork(p, time);
            p.Work = work;
            Resources?.ProcessStarted(p, work);   // its resources may be taken while it works
            RaiseProcessStarted(p.GetItem(), time);
        }

        /// <summary>An assembly lost a resource: it waits for it, its process paused; then it processes again.</summary>
        void SimuLean.Resources.IInterruptibleStation.JobPaused(SimuLean.Resources.ResourceJob job, bool paused, bool restart)
        {
            var p = job.Slot;
            if (p == null) return;
            if (!paused)
            {
                if (p.InSetup) { if (restart) p.SetupStart = simClock.GetSimulationTime(); else p.SetupStart += job.LastPause; }
                else if (restart) p.loadTime = simClock.GetSimulationTime();
                else p.loadTime += job.LastPause;
            }
            SetSlot(assemblies[p.Index], paused ? ElementState.WAITING_FOR_RESOURCE : p.InSetup ? ElementState.SETUP : ElementState.PROCESSING);
        }

        void IWorkStation.CompleteServerProcess(ServerProcess p)
        {
            var a = assemblies[p.Index];
            totalServiceTime += p.lastDelay;
            completedJobs++;
            WriteStock(a, p.GetItem());   // the tote is full when its process ends (seen by the end's reactions and downstream)
            RaiseProcessEnded(p.GetItem());
            Resources?.ProcessEnded(p.job);   // released now, or kept (HELD) until the job leaves
            if (blocked.Count == 0 && SendOut(p.GetItem())) JobLeft(a);
            else
            {
                // Output blocked (or others wait before it): the resources stay held until Unblock() sends the job.
                SetSlot(a, ElementState.BLOCKED);
                blocked.Add(a);
                if (blocked.Count > 1 && GetOutput() is IAdvertisingLink list) list.Advertise(p.GetItem(), this);
                RaiseItemBlocked(p.GetItem());
            }
        }

        public override bool Unblock()
        {
            bool started = false;
            for (int i = 0; i < awaitingExit.Count;)
            {
                // the sets waiting for a place downstream start, oldest first, as far as places can be reserved
                var w = awaitingExit[i];
                if (!TryReserveExit(w.Process.GetItem())) { i++; continue; }
                awaitingExit.RemoveAt(i);
                started = true;
                StartJob(w);
            }
            if (blocked.Count == 0) return started;
            var a = blocked[0];
            if (!SendOut(a.Process.GetItem())) return started;
            blocked.Remove(a);
            JobLeft(a);
            OfferNext(blocked.Count > 0 ? blocked[0].Process.GetItem() : null);
            return true;
        }

        /// <summary>Hands over a specific finished job (pulled from a list), whichever assembly holds it.</summary>
        public override bool SendHeldItem(Item item)
        {
            var a = item == null ? null : blocked.Find(b => b.Process.GetItem() == item);
            if (a == null || !SendOut(item)) return false;
            blocked.Remove(a);
            JobLeft(a);
            return true;
        }

        private void JobLeft(Assembly a)
        {
            Item left = a.Process.GetItem();
            Resources?.ItemLeft(a.Process.job);
            a.Process.job = null;
            vElement.ReportState("Exit");
            if (Setup != null && Setup.After && Setup.IsActive)
            {
                // a setup after the job (a turnover): the assembly takes no main item until it ends
                a.Process.SetItem(null);
                Setup.BeginAfter(this, a.Process, left, this);
            }
            else SetSlot(a, ElementState.IDLE);
            NotifyInput();
        }

        void ITurnHost.TurnReady(ServerProcess slot)
        {
            if (!IsInputBlocked) NotifyInput();   // an upstream job waiting for room here may reserve it now
        }

        void ITurnHost.TurnEnded(ServerProcess slot)
        {
            var a = assemblies[slot.Index];
            if (a.Process.GetItem() == null)
            {
                SetSlot(a, ElementState.IDLE);
                if (!IsInputBlocked) NotifyInput();
                return;
            }
            SetSlot(a, ElementState.RECEIVING);   // the main item that came in during the ready-ahead window
            TryAssemble(a);
        }

        // The slot's state, and the element's: one assembly = its state; several = the busiest one (as a Multi-Server).
        private void SetSlot(Assembly a, ElementState state)
        {
            a.Process.SetState(state);
            if (Capacity == 1) { SetState(state); return; }
            bool processing = false, setup = false, waiting = false, isBlocked = false, receiving = false;
            foreach (var x in assemblies)
            {
                var s = x.State;
                if (s == ElementState.PROCESSING) processing = true;
                else if (s == ElementState.SETUP) setup = true;
                else if (s == ElementState.WAITING_FOR_RESOURCE) waiting = true;
                else if (s == ElementState.BLOCKED) isBlocked = true;
                else if (s == ElementState.RECEIVING) receiving = true;
            }
            SetState(processing ? ElementState.PROCESSING : setup ? ElementState.SETUP : waiting ? ElementState.WAITING_FOR_RESOURCE
                   : isBlocked ? ElementState.BLOCKED : receiving ? ElementState.RECEIVING : ElementState.IDLE);
        }

        /// <summary>The assemblies' slots account the combiner's stop state while it is effective (utilisation without
        /// stopped time).</summary>
        protected override void OnStopShown(ElementState? stop)
        {
            if (assemblies != null) foreach (var a in assemblies) a.Process.ShowStop(stop);
        }

        /// <summary>Progress views: shift the running jobs' load times by the part of the pause they spent loaded. The
        /// component inputs, stopped with the combiner, ask upstream again (the main input is the combiner's own).</summary>
        protected override void OnResumed(StopToken token)
        {
            if (ResumedWork(token) && assemblies != null)
                foreach (var a in assemblies)
                {
                    if (a.State == ElementState.PROCESSING) a.Process.loadTime += PauseShiftFor(a.Process.loadTime);
                    else if (a.State == ElementState.SETUP) a.Process.SetupStart += PauseShiftFor(a.Process.SetupStart);
                }
            if (!IsInputBlocked)
                foreach (var input in inputs) input.Unblock();
        }

    }
}
