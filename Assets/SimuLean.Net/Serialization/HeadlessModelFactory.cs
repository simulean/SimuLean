using System;
using System.Collections.Generic;
using SimuLean.Collections;
using SimuLean.Downtime;
using SimuLean.Serialization;
using SimuLean.Storage;
using SimuLean.Transport;

namespace SimuLean.Headless
{
    /// <summary>
    /// Builds a headless (no-Unity) simulation model from a <see cref="SimulationConfig"/>.
    /// All Unity visual elements are replaced with <see cref="HeadlessVElement"/> instances so
    /// the engine runs without any 3-D overhead.
    /// Element creation is delegated to registered <see cref="IElementHandler"/> implementations
    /// via <see cref="ElementHandlerRegistry"/> — no switch statement required.
    /// </summary>
    public class HeadlessModelFactory
    {
        private readonly Dictionary<string, Element> createdElements = new Dictionary<string, Element>();
        private readonly List<DowntimeGenerator> downtimeGenerators = new List<DowntimeGenerator>();
        private readonly SimClock clock;
        private readonly bool enableLogging;
        private readonly ElementHandlerRegistry registry;
        private readonly Func<ElementConfig, IVElement> viewOf;
        private double warmupTime;
        private SimulationConfig lastConfig = new SimulationConfig();
        private readonly Dictionary<string, SimuLean.Resources.ResourceDispatcher> teams = new Dictionary<string, SimuLean.Resources.ResourceDispatcher>();
        private readonly List<SimuLean.Resources.TaskExecutor> executors = new List<SimuLean.Resources.TaskExecutor>();
        private readonly List<SimuLean.Resources.ResourceTransportLink> transportLinks = new List<SimuLean.Resources.ResourceTransportLink>();
        private readonly Dictionary<string, ElementConfig> elementConfigs = new Dictionary<string, ElementConfig>();
        private readonly List<WalkLink> walkLinks = new List<WalkLink>();

        /// <summary>The links whose items walk by themselves (views draw their walks).</summary>
        public IReadOnlyList<WalkLink> WalkLinks => walkLinks;

        /// <summary>Resource teams built by the last <see cref="BuildModel"/>, by id.</summary>
        public IReadOnlyDictionary<string, SimuLean.Resources.ResourceDispatcher> Teams => teams;

        /// <summary>Every team member (all teams).</summary>
        public IReadOnlyList<SimuLean.Resources.TaskExecutor> Executors => executors;

        /// <summary>The clock the model runs on.</summary>
        public SimClock Clock => clock;

        /// <summary>The model it built last (<see cref="BuildModel"/>; read-only: the logic viewer's report of the running
        /// model, <see cref="SimuLean.Logic.ModelLogic.Live"/>).</summary>
        public SimulationConfig Config => lastConfig;

        /// <summary>The job recorder, when the run records its timeline (<see cref="SimuLean.Results.JobRecorder.Attach"/>).</summary>
        public SimuLean.Results.JobRecorder Jobs { get; internal set; }

        /// <summary>The warm-up of the last <see cref="BuildModel"/> (0 = none).</summary>
        public double WarmupTime => warmupTime;
        private readonly Dictionary<string, ListLink> lists = new Dictionary<string, ListLink>();

        /// <summary>Lists built from <see cref="SimulationConfig.Lists"/>, by id.</summary>
        public IReadOnlyDictionary<string, SimList> Lists
        {
            get { var d = new Dictionary<string, SimList>(); foreach (var kv in lists) d[kv.Key] = kv.Value.List; return d; }
        }

        /// <summary>The model's lists with their links, by list id.</summary>
        public IReadOnlyDictionary<string, ListLink> ListLinks => lists;

        private readonly Dictionary<string, List<DowntimeGenerator>> downtimesById = new Dictionary<string, List<DowntimeGenerator>>();

        /// <summary>The downtime generators of each downtime config (one per target), by config id.</summary>
        public IReadOnlyDictionary<string, List<DowntimeGenerator>> DowntimesById => downtimesById;

        private readonly Dictionary<string, SimuLean.Signals.Reaction> reactionsById = new Dictionary<string, SimuLean.Signals.Reaction>();
        /// <summary>The reactions built by the last <see cref="BuildModel"/>, by config id.</summary>
        public IReadOnlyDictionary<string, SimuLean.Signals.Reaction> ReactionsById => reactionsById;

        /// <summary>Element parameter: the network node the element stands at (<see cref="Element.Location"/>).</summary>
        public const string LocationKey = "location";

        /// <summary>Element parameter: the work points of the resources processing at it (<see cref="Element.WorkLocations"/>).</summary>
        public const string WorkNodesKey = "workNodes";

        /// <summary>The model's transport network (null when it has none).</summary>
        public SimuLean.Transport.TransportNetwork Network { get; private set; }

        /// <summary>The model's locations (network + travel matrices).</summary>
        public ModelSpace Space { get; private set; }

        public HeadlessModelFactory(SimClock clock, bool enableLogging = false)
            : this(clock, enableLogging, ElementHandlerRegistry.CreateDefault()) { }

        public HeadlessModelFactory(SimClock clock, bool enableLogging, ElementHandlerRegistry registry)
            : this(clock, enableLogging, registry, null) { }

        /// <param name="viewOf">The view of each element (the Unity scene gives its wrappers, so a scene run is the same
        /// model as a headless run); null or a null result = no view (<see cref="HeadlessVElement"/>).</param>
        public HeadlessModelFactory(SimClock clock, bool enableLogging, ElementHandlerRegistry registry,
                                    Func<ElementConfig, IVElement> viewOf)
        {
            this.clock         = clock;
            this.enableLogging = enableLogging;
            this.registry      = registry ?? ElementHandlerRegistry.CreateDefault();
            this.viewOf        = viewOf;
        }

        // =====================================================================
        //  Public API
        // =====================================================================

        /// <summary>
        /// Builds the complete model and returns a dictionary of id -> Element.
        /// </summary>
        public Dictionary<string, Element> BuildModel(SimulationConfig config)
        {
            Timing.Clear();
            // every expression parsed while building is checked once the model exists
            SimuLean.Expressions.ExpressionCheck.Begin();
            Dictionary<string, Element> built;
            List<SimuLean.Expressions.Expression> parsed;
            try { built = BuildModelCore(config); }
            finally { parsed = SimuLean.Expressions.ExpressionCheck.End(); }
            var setByReactions = new HashSet<string>(StringComparer.Ordinal);
            // the item-label writes the build sees besides the label records: a reaction's number, a source's arrivals table, a
            // storage's initial contents
            var labels = new SimuLean.Expressions.LabelWrites();
            foreach (var r in reactionsById.Values)
                foreach (var a in r.Actions)
                {
                    if (a.Kind == SimuLean.Signals.ReactionActionKind.SetElementProperty && !string.IsNullOrEmpty(a.Name)) setByReactions.Add(a.Name);
                    if (a.Kind == SimuLean.Signals.ReactionActionKind.SetItemLabel && a.Value.Expression == null && a.Value.IsSet)
                        labels.Add(a.Name, a.Value.Number, $"reaction '{r.Name}'");
                }
            foreach (var e in clock.Context.Elements)
            {
                if (e is SourceBase source)
                    foreach (var (label, value, origin) in source.TableLabelWrites()) labels.Add(label, value, origin);
                else if (e is SimuLean.Storage.StorageSystem storage)
                {
                    foreach (var (label, value, origin) in storage.TableLabelWrites()) labels.Add(label, value, origin);
                    // its lane labels take the value of whichever lane a load lands in: not known at build
                    foreach (string label in storage.LaneLabels) labels.Unknown(label);
                    // the caller's name on what it delivers for a pull or a call: known only at run
                    if (storage.PublishTo != null && !string.IsNullOrEmpty(storage.CallerLabel)) labels.Unknown(storage.CallerLabel);
                }
            }
            var problems = SimuLean.Expressions.ExpressionCheck.Problems(parsed, clock.Context, setByReactions, labels);
            if (problems.Count > 0)
                throw new FormatException("The model's expressions read names it does not have:\n- " + string.Join("\n- ", problems));
            // destination routings: their route graph built now, the destinations known at build checked
            TowardDestinationStrategy.CheckAtBuild(clock.Context, labels);
            // how KPIs are shown: each name a KPI or a metric path the model has
            KpiDisplays = SimuLean.Results.Live.KpiDisplayCheck.Build(config.KpiDisplay, this);
            // a property an admission condition reads wakes its element when written: watched from now on
            clock.Context.WatchAdmissions(clock.Context.Elements);
            Timing.Lap(StartupTiming.Checks);
            return built;
        }

        /// <summary>Where the start-up of the model went (wall-clock), phase by phase: the build passes of
        /// <see cref="BuildModel"/> and <see cref="StartModel"/>'s (<see cref="StartupTiming.FactoryPhases"/>); a scene run
        /// adds its own phases. Measuring only.</summary>
        public StartupTiming Timing { get; } = new StartupTiming();

        // The build, pass by pass, in this order: each pass needs what the ones before it made.
        private Dictionary<string, Element> BuildModelCore(SimulationConfig config)
        {
            ResetBuild(config);
            SetUpCalendar(config);
            Timing.Lap(StartupTiming.Locations);
            // The model's data tables next: the snapshot every handler reads by name; a table without one is read
            // from its source now (CSV / .data / SQL) — never during the run.
            clock.Context.Data = SimuLean.Data.DataResolver.Build(config);
            Timing.Lap(StartupTiming.Tables);
            BuildLocations(config);
            Timing.Lap(StartupTiming.Locations);
            CreateElements(config);             // pass 1
            Timing.Lap(StartupTiming.Elements);
            ApplyProperties(config);            // pass 1 (properties)
            Timing.Lap(StartupTiming.Properties);
            BuildLists(config);                 // pass 1 (lists)
            Timing.Lap(StartupTiming.Lists);
            BuildResources(config);             // pass 1a
            Timing.Lap(StartupTiming.Resources);
            PrepareWiring(config);              // pass 1b
            WireConnections(config);            // pass 2
            ApplyWaitLimits(config);            // pass 2b
            WireHandlers(config);               // pass 3
            Timing.Lap(StartupTiming.Wiring);
            BuildDowntimes(config);             // pass 4
            Timing.Lap(StartupTiming.Downtimes);
            BuildReactions(config);             // pass 5
            Kpis = SimuLean.Expressions.ModelKpis.Parse(config.Kpis);   // checked with the other expressions below
            Timing.Lap(StartupTiming.Reactions);

            Log($"HeadlessModelFactory: built {createdElements.Count} elements " +
                $"and wired {config.Connections.Count} connections.");

            return createdElements;
        }

        private void ResetBuild(SimulationConfig config)
        {
            createdElements.Clear();
            downtimeGenerators.Clear();
            reactionsById.Clear();
            clock.Context.Signals.Clear();   // a model built again on this clock: the former subscriptions go
            clock.Context.ClearWarnings();
            clock.Context.ClearTeams();
            warmupTime = config.WarmupTime;
            lastConfig = config;
            clock.Context.Parameters = new ConfigParameters(config);
        }

        /// <summary>
        /// The element parameters of the config a model was built from (<see cref="IElementParameters"/>, read by
        /// <c>param()</c>): an element's configuration keys and values (<see cref="ElementConfig.Values"/> — the catalog
        /// keys <c>simulean_params</c> lists and a study varies: <c>takt.constantValue</c>, <c>capacity</c>), read once per
        /// element. A study's scenario is built from its own config, so the values follow the scenario.
        /// </summary>
        private sealed class ConfigParameters : IElementParameters
        {
            private readonly SimulationConfig config;
            private readonly Dictionary<string, Dictionary<string, object>> byElement = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);

            public ConfigParameters(SimulationConfig config) { this.config = config; }

            public string Get(string element, string key, out double number, out string text)
            {
                number = 0; text = null;
                Dictionary<string, object> keys;
                lock (byElement)
                    if (!byElement.TryGetValue(element ?? "", out keys))
                    {
                        var e = config.Elements.Find(x => x != null && x.Name == element) ?? config.Elements.Find(x => x != null && x.Id == element);
                        keys = e == null ? null : new Dictionary<string, object>(StringComparer.Ordinal);
                        if (e != null) foreach (var (path, value) in e.Values()) keys[path] = value;
                        byElement[element ?? ""] = keys;
                    }
                if (keys == null)
                {
                    // a port or an element's own part (line.seats) is in the model but has no configuration of its own
                    int dot = (element ?? "").LastIndexOf('.');
                    string owner = dot > 0 ? element.Substring(0, dot) : null;
                    if (owner != null && config.Elements.Exists(x => x != null && x.Name == owner))
                        return $"'{element}' is a part of '{owner}' (a port) with no parameters of its own: read the owner's, param('{owner}', 'key')";
                    return $"no element '{element}' in the model" + NameSuggestions.DidYouMean(element, config.Elements.ConvertAll(x => x?.Name ?? ""));
                }
                if (!keys.TryGetValue(key ?? "", out object v))
                {
                    var scalar = new List<string>();
                    foreach (var kv in keys) if (!(kv.Value is System.Collections.IList)) scalar.Add(kv.Key);
                    return $"element '{element}' has no parameter '{key}' (its parameters are the catalog keys simulean_params lists" +
                           (scalar.Count > 0 ? ": " + string.Join(", ", System.Linq.Enumerable.Take(scalar, 12)) + (scalar.Count > 12 ? ", …" : "") : ": none") + ")." +
                           NameSuggestions.DidYouMean(key, scalar);
                }
                string inactive = InactiveSamplerKey(keys, key);
                if (inactive != null)
                    return $"'{key}' of '{element}' belongs to another distribution: '{key.Substring(0, key.LastIndexOf('.'))}' is {inactive}, " +
                           "so its value is not what the run draws";
                switch (v)
                {
                    case bool b: number = b ? 1 : 0; return null;
                    case string s: text = s; return null;
                    case Enum en: text = en.ToString(); return null;
                    case System.Collections.IList list: return $"'{key}' of '{element}' is a list of {list.Count} value(s); param reads one value";
                    case IConvertible c:
                        try { number = c.ToDouble(System.Globalization.CultureInfo.InvariantCulture); return null; }
                        catch (Exception) { break; }
                }
                return $"'{key}' of '{element}' is not a number or a text";
            }

            // a distribution's field (takt.constantValue) when the distribution (takt.strategyType) is another type: that
            // type's name; null when the key is not a distribution field or is one of the active type's
            private static string InactiveSamplerKey(Dictionary<string, object> keys, string key)
            {
                int dot = key.LastIndexOf('.');
                if (dot <= 0) return null;
                string leaf = key.Substring(dot + 1);
                if (leaf == "strategyType" || !keys.TryGetValue(key.Substring(0, dot) + ".strategyType", out object type) || type == null) return null;
                string active = type.ToString();
                if (active.Length == 0) active = "Constant";   // no type given: a constant (SamplerSpec.Format)
                bool samplerField = false;
                foreach (var kv in SamplerSpec.Fields)
                    if (Array.IndexOf(kv.Value, leaf) >= 0) { samplerField = true; if (kv.Key == active) return null; }
                return samplerField ? active : null;
            }
        }

        // Calendar first: handlers and downtime tables may convert dates to sim time.
        private void SetUpCalendar(SimulationConfig config)
        {
            clock.Context.Calendar = config.CreateCalendar();
            clock.Context.Holidays.Clear();
            if (config.Holidays != null)
                foreach (var h in config.Holidays)
                {
                    if (string.IsNullOrWhiteSpace(h)) continue;
                    if (!SimCalendar.TryParseDate(h, out System.DateTime d))
                        throw new FormatException($"Model holiday '{h}' is not a date.");
                    clock.Context.Holidays.Add(d.Date);
                }
        }

        // The model's locations: its transport network and travel matrices (elements stand at them, spatial
        // teams travel between them).
        private void BuildLocations(SimulationConfig config)
        {
            Network = TransportStorageConfigCodec.BuildNetwork(config.Network);
            Space = new ModelSpace { Network = Network };
            if (Network != null)
            {
                Space.Traffic = new SimuLean.Resources.TrafficControl(Network, config.Network.SegmentCapacity, config.Network.NodeCapacity)
                    { Patience = Math.Max(0, config.Network.TrafficPatience) };
                foreach (var z in config.Network.Zones ?? new List<NetworkZoneConfig>())
                {
                    if (z == null) continue;
                    string id = z.Id?.Trim();
                    if (string.IsNullOrEmpty(id) || id.IndexOf('.') >= 0 || id.IndexOf(':') >= 0)
                        throw new FormatException($"Network: traffic zone '{z.Id}' needs an id without '.' or ':' (its results are traffic.zone:<id>:<statistic>).");
                    if (Network.GetNode(id) != null || config.Network.Tracks.Exists(t => t != null && t.From + "-" + t.To == id))
                        throw new FormatException($"Network: traffic zone '{id}' has the name of a node or a track; give it a name of its own.");
                    try { Space.Traffic.DeclareZone(id, z.Nodes, z.Capacity); }
                    catch (ArgumentException e) { throw new FormatException("Network: " + e.Message); }
                }
            }
            foreach (var mc in config.TravelMatrices)
                if (mc != null && !string.IsNullOrEmpty(mc.Id)) Space.Matrices[mc.Id] = ResourceBuild.BuildMatrix(mc);
            foreach (var gc in config.WalkGrids)
                if (gc != null && !string.IsNullOrEmpty(gc.Id)) Space.Grids[gc.Id] = ResourceBuild.BuildGrid(gc);
        }

        // Pass 1 – create every element (and place it: parameter "location" = a network node)
        private void CreateElements(SimulationConfig config)
        {
            foreach (var elementConfig in config.Elements)
            {
                var element = CreateElement(elementConfig);
                if (element == null) continue;
                createdElements[elementConfig.Id] = element;
                string location = elementConfig.Settings?.Location ?? "";
                if (!string.IsNullOrEmpty(location))
                {
                    if (!Space.IsLocation(location))
                        throw new ArgumentException($"Element '{elementConfig.Name}': location '{location}' is neither a network node nor in a travel matrix.");
                    element.Location = location;
                }
                // Work points of the resources processing here: locations too.
                foreach (string node in elementConfig.Settings?.WorkNodes ?? new List<string>())
                {
                    if (string.IsNullOrWhiteSpace(node)) continue;
                    if (!Space.IsLocation(node))
                        throw new ArgumentException($"Element '{elementConfig.Name}': work node '{node}' is neither a network node nor in a travel matrix.");
                    element.WorkLocations.Add(node);
                }
                element.SlotLabel = SlotLabelOf(elementConfig, element);
                HooksOf(elementConfig)?.Place(element, elementConfig, Space);
            }
        }

        // The item label naming each item's place among the element's work nodes (slotLabel): the Multi-Server, the Queue,
        // the Delay and the Combiner (its main item), with work nodes, not riding on a member (its place would move); null = none.
        private static string SlotLabelOf(ElementConfig ec, Element element)
        {
            var s = ec.Settings;
            string label = (s is MultiServerSettings m ? m.SlotLabel : s is QueueSettings q ? q.SlotLabel : s is DelaySettings d ? d.SlotLabel
                            : s is CombinerSettings c ? c.SlotLabel : null)?.Trim();
            if (string.IsNullOrEmpty(label)) return null;
            if (element.WorkLocations.Count == 0)
                throw new FormatException($"Element '{ec.Name}': slotLabel = '{label}' names one of its work nodes, but it has none (workNodes).");
            if (s is QueueSettings qs && !string.IsNullOrWhiteSpace(qs.RidesOn))
                throw new FormatException($"Element '{ec.Name}': slotLabel cannot be used on a queue that rides on a member (ridesOn): its places move with it.");
            return label;
        }

        // Pass 1 (properties) – each element's user properties; references between elements resolved by name
        // once every element exists (an unknown name leaves the reference null, with a warning).
        private void ApplyProperties(SimulationConfig config)
        {
            var pendingRefs = new List<(Element owner, string name, string target)>();
            foreach (var elementConfig in config.Elements)
            {
                if (!createdElements.TryGetValue(elementConfig.Id, out Element owner)) continue;
                var records = elementConfig.Settings?.Properties;
                if (records == null || records.Count == 0) continue;
                foreach (var r in PropertyRecords.Apply(records, owner.Properties, elementConfig.Name))
                    pendingRefs.Add((owner, r.name, r.target));
            }
            if (pendingRefs.Count == 0) return;
            var byName = new Dictionary<string, Element>();
            foreach (var e in createdElements.Values) if (e.Name != null && !byName.ContainsKey(e.Name)) byName[e.Name] = e;
            foreach (var (owner, name, target) in pendingRefs)
            {
                byName.TryGetValue(target ?? "", out Element referenced);
                if (referenced == null)
                    SimLog.Warning($"[HeadlessModelFactory] '{owner.Name}': property '{name}' refers to '{target}', which is not an element of the model — left null.");
                owner.Properties.SetRef(name, referenced);
            }
        }

        // Pass 1 (lists) – one SimList + ListLink per list config
        private void BuildLists(SimulationConfig config)
        {
            lists.Clear();
            foreach (var lc in config.Lists)
            {
                if (lc == null || string.IsNullOrEmpty(lc.Id)) continue;
                var list = new SimList(string.IsNullOrEmpty(lc.Name) ? lc.Id : lc.Name, clock);
                list.DefineFields(lc.Fields);
                // its order reads its fields, item.x and origin.x; a bare name may be an item label (set during the run)
                if (!string.IsNullOrWhiteSpace(lc.DefaultOrderBy))
                {
                    var order = new ListQuerySpec { orderBy = lc.DefaultOrderBy };
                    ListFields.Check(order, lc.DefaultOrderBy, null, ListFields.ListRoots, true, $"List '{list.Name}', default order");
                    list.DefineExpressionKeys(order, "default order");
                }
                list.SetDefaultOrder(lc.DefaultOrderBy, lc.DefaultDescending);
                lists[lc.Id] = new ListLink(list);
            }
        }

        // Pass 1a – resource teams, then each element's resources: its own transport (a storage's moves, a milk run's
        // trains: ElementHandlerBase.ConfigureTransport), its setup, its process (ConfigureProcessUse: an assembly
        // station's tasks) and the checks of what only some types do.
        private void BuildResources(SimulationConfig config)
        {
            teams.Clear(); executors.Clear(); transportLinks.Clear(); walkLinks.Clear(); elementConfigs.Clear();
            foreach (var ec in config.Elements) if (ec != null && ec.Id != null) elementConfigs[ec.Id] = ec;
            foreach (var tc in config.ResourceTeams)
                if (tc != null && !string.IsNullOrEmpty(tc.Id))
                    teams[tc.Id] = ResourceBuild.BuildTeam(tc, clock, executors, Space);
            // a team's turnaround crew may be a team later in the list: once every team exists
            foreach (var tc in config.ResourceTeams)
                if (tc?.Turnaround != null && !string.IsNullOrEmpty(tc.Id) && teams.TryGetValue(tc.Id, out var td))
                    ResourceBuild.ApplyTurnaround(tc, td, teams, clock);
            // Members of different teams with one name: the results tell them apart by team; say so.
            var memberNames = new HashSet<string>();
            foreach (var ex in executors)
                if (!memberNames.Add(ex.Name))
                    SimLog.Warning($"[SimuLean] Several resources are named '{ex.Name}': name each member after its team " +
                                   "(the results report them as team/member).");
            foreach (var kv in elementConfigs)
            {
                createdElements.TryGetValue(kv.Key, out Element st);
                var hooks = st != null ? HooksOf(kv.Value) : null;
                if (hooks != null && !hooks.ConfigureTransport(st, kv.Value, teams, clock)) continue;
                // A station's setup before its process (its crew is a use of a team too).
                var setup = ResourceBuild.SetupOf(kv.Value, teams, st, clock);
                if (setup != null && st is ISetupStation setupStation) setupStation.Setup = setup;
                var use = ResourceBuild.ProcessUse(kv.Value, teams, st, clock);
                if (use != null && use.Release == SimuLean.Resources.ProcessRelease.AtElement)
                {
                    // where the resources come back: an element of this model, by name or id
                    string at = kv.Value.Settings.ProcessBy?.ReleaseAt ?? "";
                    use.ReleaseAt = (string.IsNullOrWhiteSpace(at) ? null : Find(at.Trim()))
                        ?? throw new FormatException($"Element '{kv.Value.Name}': its resources are released at an element, but '{at}' is not one of the model.");
                }
                hooks?.ConfigureProcessUse(st, kv.Value, teams, use);
                // only the types with the ReserveExit group (Multi-Server, Combiner, Picking Station, Delay, Storage) have the setting
                if (kv.Value.Settings?.ReserveExit == true) st.ReserveExit = true;
                if (use != null && use.AcquireBeforeEntry)
                {
                    // the Multi-Server only (the Combiner gathered its components and the Picking Station
                    // its stock between the grant and the work, and its timer ran on meanwhile)
                    if (hooks?.JobsAcquireBeforeEntry != true)
                        throw new FormatException($"Element '{kv.Value.Name}' secures its resources before the part " +
                                                  "(processBy.acquireBeforeEntry), which only the Multi-Server does: switch it off.");
                    if (use.MaxWait != null && use.MaxWait.OnTimeout == TimeoutAction.Reroute)
                        throw new FormatException($"Element '{kv.Value.Name}': processBy.onTimeout = Reroute sends a job's item " +
                                                  "elsewhere, but with processBy.acquireBeforeEntry the wait comes before the part — " +
                                                  "there is no item to send (use GiveUp or KeepWaiting).");
                }
                if (use != null && use.MaxWait != null && use.MaxWait.OnTimeout == TimeoutAction.Reroute)
                {
                    // a job that gives up sends its item to the timeout target unprocessed: the Multi-Server's
                    if (hooks?.JobsReroute != true)
                        throw new FormatException($"Element '{kv.Value.Name}': processBy.onTimeout = Reroute sends a job's item " +
                                                  "elsewhere, which only the Multi-Server does (GiveUp asks again; KeepWaiting only records).");
                    // its target is wired with the links (pass 2b)
                }
                if (use == null) continue;
                // only the types with the Process group have processBy, and each is a resource user
                ((SimuLean.Resources.IResourceUser)createdElements[kv.Key]).Resources = use;
            }
        }

        // Pass 1b – what a type sets up before the links (a combiner's input order: ElementHandlerBase.PrepareWiring).
        private void PrepareWiring(SimulationConfig config)
        {
            foreach (var elementConfig in config.Elements)
                if (createdElements.TryGetValue(elementConfig.Id, out Element el))
                    HooksOf(elementConfig)?.PrepareWiring(el, elementConfig, createdElements);
        }

        // Pass 2 – wire connections.
        // Every connection that feeds a source's OUTPUT (General / Simple to an element, StockInput to a station's
        // stock port) must share a SINGLE link per source: creating one link per connection replaces the source's
        // output each time, leaving only the last target connected (a feed into two stations'
        // stock starved the first). Lists and the picking returns port are wired on their own. A named port's output
        // (PortOutput) is grouped under "owner/port", its source being the port element.
        private void WireConnections(SimulationConfig config)
        {
            var targetsBySource = new Dictionary<string, List<Element>>();
            var portSources = new Dictionary<string, Element>();
            var returnsWired = new HashSet<string>();
            ScoringStorages(config);
            foreach (var connection in config.Connections)
            {
                string ct = ConnectionConfig.EffectiveType(connection);   // no type or "Simple" = General
                Element target;
                switch (ct)
                {
                    case "General":
                        if (!createdElements.TryGetValue(connection.TargetId, out target))
                            throw new FormatException($"Connection '{connection.SourceId}' -> '{connection.TargetId}': the target is not an element of the model.");
                        break;
                    case "StockInput":
                        target = StockPortOf(connection);
                        break;
                    case "PortInput":
                        target = PortOf(connection, connection.TargetId);
                        break;
                    case "PortOutput":
                    {
                        Element port = PortOf(connection, connection.SourceId);
                        if (!createdElements.TryGetValue(connection.TargetId, out target))
                            throw new FormatException($"Connection '{connection.SourceId}' -> '{connection.TargetId}': the target is not an element of the model.");
                        string key = connection.SourceId + "/" + (connection.Port ?? "");
                        portSources[key] = port;
                        if (!targetsBySource.TryGetValue(key, out var fromPort)) targetsBySource[key] = fromPort = new List<Element>();
                        fromPort.Add(target);
                        continue;
                    }
                    case "ReturnsOutput":
                        // one link from the station's returns port to all its returns destinations (its returnsStrategy
                        // routes among them), made at the first of them, where a single one was always made
                        if (returnsWired.Add(connection.SourceId)) WireReturns(connection.SourceId, config.Connections);
                        continue;
                    case "PushToList":
                    case "PullFromList":
                        CreateConnection(connection);
                        continue;
                    default:
                        throw new FormatException($"Connection '{connection.SourceId}' -> '{connection.TargetId}': unknown connection type '{ct}' " +
                                                  "(General, StockInput, PortInput, PortOutput, ReturnsOutput, PushToList, PullFromList).");
                }
                if (!createdElements.ContainsKey(connection.SourceId))
                    throw new FormatException($"Connection '{connection.SourceId}' -> '{connection.TargetId}': the source is not an element of the model.");
                if (!targetsBySource.TryGetValue(connection.SourceId, out var list))
                    targetsBySource[connection.SourceId] = list = new List<Element>();
                list.Add(target);
            }

            foreach (var kvp in targetsBySource)
            {
                Element source = portSources.TryGetValue(kvp.Key, out Element portSource) ? portSource : createdElements[kvp.Key];
                var targets = kvp.Value;
                var transportUse = elementConfigs.TryGetValue(kvp.Key, out var srcCfg) && HooksOf(srcCfg)?.OutputByTransport(srcCfg) != false
                    ? ResourceBuild.TransportUse(srcCfg, teams, source) : null;
                var walk = srcCfg != null ? ResourceBuild.WalkTravel(srcCfg, Space, clock.Context.Calendar.SecondsPerUnit) : null;
                if (walk != null && transportUse != null)
                    SimLog.Warning($"[HeadlessModelFactory] '{source.Name}': its items are carried by a transport team and also walk — the team carries them.");
                if (targets.Count > 0 && walk != null && transportUse == null)
                {
                    // Its items walk by themselves to the next elements (a patient: the item is a mobile entity).
                    var wl = WalkLink.Create(source, targets, walk);
                    wl.WaitAtDoor = srcCfg.Settings?.WalkBy?.WaitAtDoor == true;
                    walkLinks.Add(wl);
                    Log($"  Wired {source.Name} -> [{string.Join(", ", targets.ConvertAll(t => t.Name))}] (walking)");
                }
                else if (targets.Count > 0 && transportUse != null)
                {
                    // Its items are carried by resources to the next elements.
                    var tl = SimuLean.Resources.ResourceTransportLink.Create(source, targets, transportUse);
                    ResourceBuild.ApplyTransportTimes(tl, srcCfg, clock);
                    tl.Release = srcCfg.Settings?.TransportBy?.Release ?? SimuLean.Resources.TransportRelease.AtDelivery;
                    transportLinks.Add(tl);
                    Log($"  Wired {source.Name} -> [{string.Join(", ", targets.ConvertAll(t => t.Name))}] (transport by resources)");
                }
                else if (targets.Count > 0)
                {
                    GeneralLink.CreateLink(source, targets);
                    Log($"  Wired {source.Name} -> [{string.Join(", ", targets.ConvertAll(t => t.Name))}]");
                }
            }
        }

        // Pass 2b – max waits of queued items and list pulls, once the links exist
        private void ApplyWaitLimits(SimulationConfig config)
        {
            foreach (var kv in elementConfigs)
                if (createdElements.TryGetValue(kv.Key, out Element limited))
                {
                    WaitLimits(kv.Value, limited); PullsInTransit(kv.Value, limited); StockPublishing(kv.Value, limited); ContainerCalls(kv.Value, limited); HeldCells(config, kv.Value, limited);
                    ElementBuildHelpers.ApplyInputPriority(limited, kv.Value);   // its feeders are known now
                }
            // a station securing its resources before the part learns of an item from the link that could not hand it
            // over; a list it pulls from never offers one (its pull matches only what it can take now)
            foreach (var kv in elementConfigs)
            {
                if (!createdElements.TryGetValue(kv.Key, out Element pc) || !pc.PreparesForEntry) continue;
                var input = pc.GetInput();
                bool fromList = input is ListLink;
                if (input is InputFanIn fan) foreach (var link in fan.Links) fromList |= link is ListLink;
                if (fromList)
                    throw new FormatException($"Element '{kv.Value.Name}' pulls from a list and secures its resources before the part " +
                                              $"(processBy.acquireBeforeEntry): a list offers only what it can take now — switch one off.");
            }
        }

        // Pass 3 – element-specific post-build wiring (no-op for most handlers)
        private void WireHandlers(SimulationConfig config)
        {
            // the sources of each element's plain connections, in the configuration's order (each once)
            var sourcesInto = new Dictionary<string, List<Element>>();
            foreach (var c in config.Connections)
            {
                if (ConnectionConfig.EffectiveType(c) != "General" || c.TargetId == null || !createdElements.TryGetValue(c.SourceId ?? "", out var from)) continue;
                if (!sourcesInto.TryGetValue(c.TargetId, out var l)) sourcesInto[c.TargetId] = l = new List<Element>();
                if (!l.Contains(from)) l.Add(from);
            }
            foreach (var kvp in createdElements)
            {
                // by id from the map built in pass 1a (not a list search per element)
                if (elementConfigs.TryGetValue(kvp.Key, out var elementConfig) && registry.TryGetHandler(elementConfig.Type, out var handler))
                {
                    handler.Wire(kvp.Value, elementConfig, createdElements);
                    if (handler is ElementHandlerBase typed)
                        typed.WireInputs(kvp.Value, elementConfig, sourcesInto.TryGetValue(kvp.Key, out var sources) ? sources : new List<Element>());
                }
            }
        }

        // Pass 4 – downtime generators (need the finished element graph)
        private void BuildDowntimes(SimulationConfig config)
        {
            downtimesById.Clear();
            foreach (var dc in config.Downtimes)
            {
                var built = DowntimeBuilder.Build(dc, createdElements, clock, teams);
                // a disabled downtime is built (its settings checked, its statistics read 0) but never started
                if (dc?.Settings?.Enabled != false) downtimeGenerators.AddRange(built);
                if (dc?.Id != null) downtimesById[dc.Id] = built;
            }
        }

        // Pass 5 – reactions: subscribed to the finished elements' signals
        private void BuildReactions(SimulationConfig config)
        {
            foreach (var rc in config.Reactions)
            {
                if (rc == null) continue;
                var reaction = ReactionBuilder.Build(rc, createdElements, clock, teams);
                if (reactionsById.ContainsKey(reaction.Name)) throw new FormatException($"Two reactions are called '{reaction.Name}'.");
                reactionsById[reaction.Name] = reaction;
            }
            foreach (string warning in ReactionBuilder.MessageWarnings(config.Reactions)) SimLog.Warning("[SimuLean] " + warning);
        }

        // The build hooks of an element's type (null: its handler has none, or no handler).
        private ElementHandlerBase HooksOf(ElementConfig config)
            => config != null && config.Type != null && registry.TryGetHandler(config.Type, out var handler) ? handler as ElementHandlerBase : null;

        private ElementHandlerBase HooksOf(string elementId)
            => elementId != null && elementConfigs.TryGetValue(elementId, out var config) ? HooksOf(config) : null;

        // A Queue's reneging (maxWait / onTimeout / timeoutTarget) and a list puller's max wait (pullMaxWait). A key the
        // element's type does not use fails the build, as a Reroute behind a list or carriers (only plain connections can
        // send an item elsewhere) or without a target.
        private void WaitLimits(ElementConfig ec, Element element)
        {
            string owner = "Element '" + ec.Name + "'";
            if (element is SimuLean.Resources.IResourceUser user && user.Resources?.MaxWait?.OnTimeout == TimeoutAction.Reroute)
            {
                string to = ec.Settings.ProcessBy?.TimeoutTarget ?? "";
                var target = (string.IsNullOrWhiteSpace(to) ? null : Find(to.Trim()))
                    ?? throw new FormatException($"{owner}: processBy.onTimeout = Reroute needs " +
                                                 $"processBy.timeoutTarget, an element of the model ('{to}' is not).");
                element.SetTimeoutTarget(target);
            }
            // a Queue's reneging: its own settings (no other type declares them)
            if (ec.Settings is QueueSettings qs && element is ItemsQueue queue)
            {
                var action = WaitLimit.ActionOf(qs.OnTimeout ?? "", owner);
                var limit = WaitLimit.Parse(qs.MaxWait ?? "", action, owner, "maxWait");
                if (limit != null)
                {
                    if (action != TimeoutAction.KeepWaiting)
                    {
                        if (!(queue.GetOutput() is GeneralLink))
                            throw new FormatException($"{owner}: onTimeout = {action} sends a timed-out item to the timeout " +
                                                      "target, which needs plain connections as its output (not a list or carriers): use KeepWaiting.");
                        string to = qs.TimeoutTarget ?? "";
                        var target = (string.IsNullOrWhiteSpace(to) ? null : Find(to.Trim()))
                            ?? throw new FormatException($"{owner}: onTimeout = {action} needs timeoutTarget, " +
                                                         $"an element of the model ('{to}' is not) — e.g. a Sink for the items lost.");
                        queue.SetTimeoutTarget(target);
                    }
                    queue.MaxWait = limit;
                    queue.DeclareWaitLimit(WaitKind.Queue);
                }
            }
            string pull = ec.Settings?.PullMaxWait ?? "";
            var pullLimit = WaitLimit.Parse(pull, TimeoutAction.KeepWaiting, owner, "pullMaxWait");
            if (pullLimit == null) return;
            ListLink pulledFrom = null;
            var input = element.GetInput();
            if (input is ListLink l) pulledFrom = l;
            else if (input is InputFanIn fan) foreach (var link in fan.Links) if (link is ListLink fl) { pulledFrom = fl; break; }
            if (pulledFrom == null)
                throw new FormatException($"{owner}: pullMaxWait limits its wait for a list entry, but it pulls from no list.");
            pulledFrom.SetPullLimit(element, pullLimit);
            element.DeclareWaitLimit(WaitKind.ListPull);
        }

        // A storage publishing its stock to a list while it delivers through its output connection (publishTo): registered
        // as the list's publisher; what is pulled or called leaves by its output with the caller's name (callerLabel).
        private void StockPublishing(ElementConfig ec, Element element)
        {
            if (!(element is SimuLean.Storage.StorageSystem storage) || !(ec.Settings is StorageSystemSettings s)) return;
            string label = string.IsNullOrWhiteSpace(s.CallerLabel) ? "" : s.CallerLabel.Trim();
            storage.CallerLabel = label;
            if (string.IsNullOrWhiteSpace(s.PublishTo)) return;
            string owner = $"Storage '{ec.Name}'";
            ListLink list = ListNamed(s.PublishTo.Trim())
                ?? throw new FormatException($"{owner}: publishTo '{s.PublishTo}' is not a list of the model.");
            bool pushes = storage.GetOutput() is ListLink;
            foreach (var l in lists.Values) pushes |= l.HasOrigin(storage);
            if (pushes)
                throw new FormatException($"{owner}: publishTo '{s.PublishTo}' publishes its stock while its output delivers it; it also " +
                                          "pushes to a list (PushToList). Use one: publishTo with an output connection, or the push.");
            if (storage.GetOutput() == null)
                throw new FormatException($"{owner}: publishTo '{s.PublishTo}' delivers what is pulled or called through its output, " +
                                          "but it has no output connection (or push to the list instead).");
            // the caller's name would replace a value the storage itself reads or writes on the load
            if (label.Length > 0 && (((IList<string>)SimuLean.Expressions.EntityScope.ItemBuiltIns).Contains(label) || label == storage.SequenceLabel
                                     || label == storage.LengthLabel || label == storage.WidthLabel || label == storage.HeightLabel
                                     || label == storage.IoSideLabel || ((IList<string>)storage.LaneLabels).Contains(label)))
                throw new FormatException($"{owner}: callerLabel '{label}' would overwrite the load's own '{label}' (an item built-in, " +
                                          "a size, side or sequence label, or one of its laneLabels).");
            if (storage.Release == SimuLean.Resources.TransportRelease.WhenItemLeaves)
                SimLog.Warning($"[SimuLean] {owner}: transportBy.release = WhenItemLeaves has no effect with publishTo: a called load is " +
                            "unloaded where it leaves the storage (its reserved exit or I/O node), not carried into its caller.");
            if (label.Length == 0)
                SimLog.Warning($"[SimuLean] {owner}: publishTo with an empty callerLabel — a called load carries no caller's name, so " +
                               "only a routing that needs none brings it to its caller (else the caller's place stays promised).");
            list.AddPublisher(storage);
            storage.PublishTo = list;
        }

        // a model list by its id, else by its name
        private ListLink ListNamed(string idOrName)
        {
            if (lists.TryGetValue(idOrName, out ListLink list)) return list;
            foreach (var l in lists.Values) if (l.List.Name == idOrName) return l;
            return null;
        }

        // A picking station that calls its source containers (callAhead > 0): from the list callFrom, for the element callTo
        // (its first approach cell, which then receives only what is called), ranked by the pull score of the storage
        // publishing each one from callTo (else 0), then by the lines it serves; orders waiting in waitingOrders are called
        // ahead.
        private void ContainerCalls(ElementConfig ec, Element element)
        {
            if (!(element is PickingStation station) || !(ec.Settings is PickingStationSettings s) || s.CallAhead <= 0) return;
            string owner = $"Picking Station '{ec.Name}'";
            if (!station.SourceContainers) throw new FormatException($"{owner}: callAhead calls source containers: set sourceContainers.");
            ListLink list = null;
            if (!string.IsNullOrWhiteSpace(s.CallFrom) && !lists.TryGetValue(s.CallFrom.Trim(), out list))
                foreach (var l in lists.Values) if (l.List.Name == s.CallFrom.Trim()) { list = l; break; }
            if (list == null) throw new FormatException($"{owner}: callFrom '{s.CallFrom}' is not a list of the model (the list its containers are published to).");
            Element to = string.IsNullOrWhiteSpace(s.CallTo) ? null : Find(s.CallTo.Trim());
            if (to == null) throw new FormatException($"{owner}: callTo '{s.CallTo}' is not an element of the model (the approach cell the called containers go to).");
            bool pulls = to.GetInput() == list;
            if (!pulls && to.GetInput() is InputFanIn fan) foreach (var l in fan.Links) pulls |= l == list;
            if (!pulls) throw new FormatException($"{owner}: callTo '{to.Name}' does not pull from list '{list.List.Name}': connect it (PullFromList).");
            list.SetCallOnly(to);
            if (s.CallOrdersAhead < 0) throw new FormatException($"{owner}: callOrdersAhead is {s.CallOrdersAhead}; it is at least 0 (the waiting orders whose lines are called ahead).");
            station.CallAhead = s.CallAhead;
            station.CallOrdersAhead = s.CallOrdersAhead;
            station.CallContainer = (holds, serves) => list.Call(to, e => holds(e.Item),
                e => e.Owner is SimuLean.Storage.StorageSystem st && st.RetrievalScore != null ? st.PullScore(e.Item, to) : 0,
                e => serves(e.Item), beyondRoom: true);
            list.CallerRoom += p => { if (p == to) station.CallSources(); };
            list.Listed += item => station.CallSources();   // a container back in its storage may be the one a line waits for
            if (!string.IsNullOrWhiteSpace(s.WaitingOrders))
            {
                Element waiting = Find(s.WaitingOrders.Trim())
                    ?? throw new FormatException($"{owner}: waitingOrders '{s.WaitingOrders}' is not an element of the model (where its orders wait).");
                // a queue in its own order (first waiting first), any other element by the link layer's items inside
                station.WaitingOrders = waiting is ItemsQueue wq ? (Func<IEnumerable<Item>>)(() => wq.GetItems()) : () => waiting.StatsCollector.ItemsInside;
                waiting.ItemEntered += (e, it) => station.CallSources();
            }
        }

        // A put wall whose complete orders keep their cells until they leave an element downstream (holdCellUntil): one its
        // output connects to, so every complete order enters it (else a cell would stay held for good).
        private void HeldCells(SimulationConfig config, ElementConfig ec, Element element)
        {
            if (!(element is PickingStation station) || !(ec.Settings is PickingStationSettings s) || string.IsNullOrWhiteSpace(s.HoldCellUntil)) return;
            string owner = $"Picking Station '{ec.Name}'";
            if (!station.SourceContainers || station.OpenOrders < 2)
                throw new FormatException($"{owner}: holdCellUntil keeps a put-wall cell for a complete order: it needs sourceContainers and openOrders of 2 or more.");
            Element hold = Find(s.HoldCellUntil.Trim())
                ?? throw new FormatException($"{owner}: holdCellUntil '{s.HoldCellUntil}' is not an element of the model (the element downstream complete orders wait in).");
            bool next = false;
            foreach (var c in config.Connections)
                if (c.SourceId == ec.Id && ConnectionConfig.EffectiveType(c) == "General" && createdElements.TryGetValue(c.TargetId, out var t))
                    next |= t == hold;
            if (!next)
                throw new FormatException($"{owner}: holdCellUntil '{hold.Name}' is not an element its output connects to: name the " +
                                          "element its complete orders go into next (the queue they wait in), or every cell would stay held.");
            station.HoldCellUntil = hold;
        }

        // A list puller's pulls under way at once (pullsInTransit; 1 = the default, nothing to set).
        private static void PullsInTransit(ElementConfig ec, Element element)
        {
            int n = ec.Settings?.PullsInTransit ?? 1;
            if (n == 1) return;
            string owner = "Element '" + ec.Name + "'";
            if (n < 1) throw new FormatException($"{owner}: pullsInTransit is {n}; it is at least 1 (the pulls under way at once).");
            // every list it pulls from (a puller fed by several lists has the limit on each)
            var pulledFrom = new List<ListLink>();
            if (element.GetInput() is ListLink one) pulledFrom.Add(one);
            else if (element.GetInput() is InputFanIn fan) foreach (var link in fan.Links) if (link is ListLink fl) pulledFrom.Add(fl);
            if (pulledFrom.Count == 0)
                throw new FormatException($"{owner}: pullsInTransit = {n} sets its pulls under way from a list, but it pulls from no list.");
            foreach (var l in pulledFrom) l.SetPullsInTransit(element, n);
        }

        /// <summary>Downtime generators built by the last <see cref="BuildModel"/> that <see cref="StartModel"/> starts (a disabled
        /// downtime's are only in <see cref="DowntimesById"/>).</summary>
        public IReadOnlyList<DowntimeGenerator> DowntimeGenerators => downtimeGenerators;

        /// <summary>
        /// Starts a built model: every element's <c>Start()</c>, then every downtime
        /// generator (generators must start after the elements they stop), then the
        /// warm-up reset when <see cref="SimulationConfig.WarmupTime"/> is set.
        /// </summary>
        /// <summary>Elements and resources keep their state logs (default: the timeline and the inspector read them). A
        /// headless run that records no timeline turns it off before <see cref="StartModel"/>: memory flat with the run.</summary>
        public bool KeepStateLogs { get; set; } = true;

        public void StartModel()
        {
            Timing.Restart();
            foreach (var element in createdElements.Values) element.KeepStateLog = KeepStateLogs;
            foreach (var ex in executors) ex.KeepStateLog = KeepStateLogs;
            foreach (var link in lists.Values) { link.Reset(); link.List.Reset(); }
            foreach (var tl in transportLinks) tl.Reset();
            foreach (var wl in walkLinks) wl.Reset();
            Space?.Traffic?.Reset();
            Timing.Lap(StartupTiming.StartLists);
            foreach (var element in createdElements.Values)
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                element.Start();
                Timing.AddElementStart(element.GetType().Name,
                    (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
            }
            Timing.Lap(StartupTiming.StartElements);
            foreach (var ex in executors) ex.Start();        // resources after the elements,
            foreach (var d in teams.Values) d.Start();       // then their dispatchers list them as free
            Timing.Lap(StartupTiming.StartResources);
            foreach (var link in lists.Values)
                link.Start();                       // first pulls, after the elements are started
            Timing.Lap(StartupTiming.StartLists);
            foreach (var generator in downtimeGenerators)
                generator.Start();
            foreach (var reaction in reactionsById.Values) reaction.Reset();
            foreach (var reaction in reactionsById.Values) reaction.Start();   // time signals: their first tick
            Timing.Lap(StartupTiming.StartDowntimes);
            // elements, resources, generators and teams: every statistic covers the same period
            var warmup = new List<IWarmupStatistics>(createdElements.Values);
            warmup.AddRange(executors);
            warmup.AddRange(downtimeGenerators);
            warmup.AddRange(teams.Values);
            warmup.AddRange(reactionsById.Values);
            if (Space?.Traffic != null) warmup.Add(Space.Traffic);   // its waits and deadlocks, from the same moment
            if (Space != null)
                foreach (var g in Space.Grids.Values)   // the walks of this run, from the same moment
                {
                    g.Footfall.Clock = clock.GetSimulationTime;
                    g.Footfall.ResetStatistics();
                    warmup.Add(g.Footfall);
                }
            Monitor = new RunMonitor(clock, createdElements, lastConfig, downtimeGenerators, teams.Values);   // end condition, empty / deadlock
            warmup.Add(Monitor);   // the end condition's count starts with the observed period
            Element.ScheduleWarmup(clock, warmup, warmupTime);
            Timing.Lap(StartupTiming.StartMonitor);
        }

        /// <summary>The model's own KPIs (null: none), evaluated when its results are captured.</summary>
        public SimuLean.Results.IModelKpis Kpis { get; private set; }

        /// <summary>How the model's KPIs are shown (<see cref="SimulationConfig.KpiDisplay"/>; null: none given).</summary>
        public IReadOnlyList<SimuLean.Results.Live.KpiDisplay> KpiDisplays { get; private set; }

        /// <summary>The run control of the started model (end condition, model empty, deadlock).</summary>
        public RunMonitor Monitor { get; private set; }

        /// <summary>Returns the element with the given ID, or null.</summary>
        public Element GetElement(string id) =>
            createdElements.TryGetValue(id, out var e) ? e : null;

        /// <summary>
        /// The element with the display name <paramref name="name"/> (the ids of a scene's elements are
        /// <c>Type_Name_instanceId</c>), or the one with that id; null when there is none. Two elements of that name fail.
        /// </summary>
        public Element Find(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (createdElements.TryGetValue(name, out var byId)) return byId;
            Element found = null;
            foreach (var kv in createdElements)
            {
                if (kv.Value.Name != name) continue;
                if (found != null)
                    throw new InvalidOperationException($"Several elements are named '{name}' ({string.Join(", ", System.Linq.Enumerable.Select(System.Linq.Enumerable.Where(createdElements, x => x.Value.Name == name), x => x.Key))}): use the id.");
                found = kv.Value;
            }
            return found;
        }

        /// <summary>A named port (<see cref="IPortedElement"/>) by its path name <c>Owner.Port</c> — the owner's name, a
        /// dot and the port's name (<c>line.seats</c>, <c>face.empties</c>) —, or null; as the results name it
        /// (<see cref="SimuLean.Results.RunResults.FindPort"/>).</summary>
        public Element FindPort(string ownerDotPort)
        {
            if (string.IsNullOrEmpty(ownerDotPort) || ownerDotPort.IndexOf('.') <= 0) return null;
            foreach (var kv in createdElements)
            {
                if (!(kv.Value is IPortedElement ported)) continue;
                foreach (var p in ported.Ports)
                    if (p.Value != null && ownerDotPort == kv.Value.Name + "." + p.Key) return p.Value;
            }
            return null;
        }

        /// <summary>Returns a read-only view of all created elements.</summary>
        public IReadOnlyDictionary<string, Element> GetAllElements() => createdElements;

        // =====================================================================
        //  Element factory dispatch
        // =====================================================================

        private Element CreateElement(ElementConfig config)
        {
            IVElement vElement = viewOf?.Invoke(config) ?? new HeadlessVElement(enableLogging);

            if (registry.TryGetHandler(config.Type, out var handler))
            {
                Element built = handler.Build(config, clock, vElement);
                // Input / output strategies are common to every element: applied here for all
                // types (handlers that already did it set the same strategy), so a config that
                // carries them never silently falls back to the defaults headless.
                if (built != null)
                {
                    ElementBuildHelpers.ApplyOutputStrategy(built, config);
                    ElementBuildHelpers.ApplyLabelAssignments(built, config);
                    ElementBuildHelpers.ApplyTallies(built, config);
                    if ((handler as ElementHandlerBase)?.AppliesInputStrategy != false) ElementBuildHelpers.ApplyInputStrategy(built, config);
                }
                return built;
            }

            throw new FormatException($"Element '{config.Name}': unknown element type '{config.Type}'.");
        }

        // =====================================================================
        //  Connection wiring
        // =====================================================================

        // A picking station's returns port → every returns destination of the station, in connection order, by one link
        // (carried by the station's own transport, transportBy, when it has one: a source container goes back on a carrier,
        // the one kept under it if any — transportBy.release).
        private void WireReturns(string sourceId, List<ConnectionConfig> connections)
        {
            if (!createdElements.TryGetValue(sourceId, out Element source))
                throw new FormatException($"ReturnsOutput source '{sourceId}' is not an element of the model.");
            Element returns = HooksOf(sourceId)?.ReturnsPort(source);
            if (returns == null) throw new FormatException($"ReturnsOutput source '{sourceId}' is not a picking station.");
            var targets = new List<Element>();
            foreach (var c in connections)
            {
                if (c.SourceId != sourceId || ConnectionConfig.EffectiveType(c) != "ReturnsOutput") continue;
                if (!createdElements.TryGetValue(c.TargetId, out Element target))
                    throw new FormatException($"Connection '{c.SourceId}' -> '{c.TargetId}': the target is not an element of the model.");
                if (!targets.Contains(target)) targets.Add(target);
            }
            var use = elementConfigs.TryGetValue(sourceId, out var stationCfg) ? ResourceBuild.TransportUse(stationCfg, teams, source) : null;
            if (use != null)
            {
                var tl = SimuLean.Resources.ResourceTransportLink.Create(returns, targets, use);
                ResourceBuild.ApplyTransportTimes(tl, stationCfg, clock);
                tl.Release = stationCfg.Settings?.TransportBy?.Release ?? SimuLean.Resources.TransportRelease.AtDelivery;
                transportLinks.Add(tl);
            }
            else GeneralLink.CreateLink(returns, targets);
            Log($"  Wired {source.Name}.ReturnsPort -> [{string.Join(", ", targets.ConvertAll(t => t.Name))}]{(use != null ? " (transport by resources)" : "")}");
        }

        private void CreateConnection(ConnectionConfig connection)
        {
            if (connection.ConnectionType == "PushToList" || connection.ConnectionType == "PullFromList")
            {
                bool push = connection.ConnectionType == "PushToList";
                string elementId = push ? connection.SourceId : connection.TargetId;
                string listId = push ? connection.TargetId : connection.SourceId;
                if (!createdElements.TryGetValue(elementId, out Element el) || !lists.TryGetValue(listId, out ListLink link))
                {
                    throw new FormatException($"{connection.ConnectionType}: element '{elementId}' or list '{listId}' is not in the model.");
                }
                if (push)
                {
                    link.AddOrigin(el);
                    // Its items are carried by its transport resources to the pullers. Not a
                    // storage's: its own retrieval already carries the item to the puller.
                    var use = elementConfigs.TryGetValue(elementId, out var holderCfg) && HooksOf(holderCfg)?.ListPushesByTransport != false
                        ? ResourceBuild.TransportUse(holderCfg, teams, el) : null;
                    if (use != null) ResourceBuild.ApplyTransportTimes(link.SetTransport(el, use), holderCfg, clock);
                }
                else
                {
                    // A combiner input (its Input: 0 = main, k = component input k-1) may pull too, and a named port
                    // of an IPortedElement.
                    Element puller = el;
                    if (!string.IsNullOrEmpty(connection.Port))
                        puller = PortOf(connection, elementId);
                    else if (connection.Input is int port && port >= 0 && HooksOf(elementId)?.InputPort(el, port) is Element inputPort)
                        puller = inputPort;
                    string queryText = connection.Query ?? "";
                    var query = ListQuerySpec.Decode(queryText);
                    ListFields.Check(query, queryText, null, ListFields.ListRoots, true, $"'{el.Name}' pulling from list '{listId}'");
                    link.List.DefineExpressionKeys(query, $"query of '{el.Name}'");
                    link.AddPuller(puller, ScoredPull(listId, link.List, puller, query.ToQuery()));
                }
                Log($"  Wired {(push ? el.Name + " -> list " + listId : "list " + listId + " -> " + el.Name)}");
                return;
            }

            throw new FormatException($"Connection '{connection.SourceId}' -> '{connection.TargetId}': '{connection.ConnectionType}' is wired with the source's output link.");
        }

        // Lists a storage that scores its pulls (scorePulls) publishes to, from the configs: known before any connection is
        // wired, so a pull wired before the storage's push still gets its score.
        private readonly HashSet<string> scoredLists = new HashSet<string>(StringComparer.Ordinal);
        private int scoredPulls;

        private void ScoringStorages(SimulationConfig config)
        {
            scoredLists.Clear();
            scoredPulls = 0;
            foreach (var c in config.Connections)
                if (c != null && c.ConnectionType == "PushToList" && elementConfigs.TryGetValue(c.SourceId ?? "", out var ec)
                    && ec.Type == "StorageSystem" && ec.SettingsAs<StorageSystemSettings>().ScorePulls)
                    scoredLists.Add(c.TargetId);
            // a storage publishing to a list by publishTo: the list its id names, else the one its name names (as ListNamed)
            foreach (var ec in elementConfigs.Values)
                if (ec.Type == "StorageSystem" && ec.SettingsAs<StorageSystemSettings>() is StorageSystemSettings s && s.ScorePulls
                    && !string.IsNullOrWhiteSpace(s.PublishTo))
                {
                    string to = s.PublishTo.Trim();
                    var named = config.Lists?.Find(l => l != null && l.Id == to) ?? config.Lists?.Find(l => l != null && l.Name == to);
                    if (named != null) scoredLists.Add(named.Id);
                }
        }

        // A pull from a list a scoring storage publishes to: its first order key is the storage's score of each load for this
        // puller (the highest first; 0 for an entry of another origin), then the puller's own order, else the list's default
        // order — so ties keep the order the pull had without it.
        private ListQuery ScoredPull(string listId, SimList list, Element puller, ListQuery query)
        {
            if (!scoredLists.Contains(listId)) return query;
            string field = "pullScore:" + puller.Name + "#" + (++scoredPulls);   // one key per puller (names may repeat)
            list.DefineField(field, e => e.Owner is SimuLean.Storage.StorageSystem s && s.ScorePulls ? s.PullScore(e.Item, puller) : 0);
            var scored = ListQuery.All.OrderBy(field, true).Then(query);
            if (!query.HasOrder && list.DefaultOrderKeys is var keys && keys != null)
                foreach (var k in keys) scored = scored.OrderBy(k.Key, k.Value);
            return scored;
        }

        // A named port of an IPortedElement (the connection's Port): PortInput's target, PortOutput's source.
        private Element PortOf(ConnectionConfig connection, string ownerId)
        {
            if (!createdElements.TryGetValue(ownerId, out Element owner))
                throw new FormatException($"Connection '{connection.SourceId}' -> '{connection.TargetId}': '{ownerId}' is not an element of the model.");
            string portName = connection.Port ?? "";
            return (owner as IPortedElement)?.GetPort(portName)
                   ?? throw new FormatException($"{connection.ConnectionType}: '{owner.Name}' has no port '{portName}'.");
        }

        // Picking / Assembly station material feed: the station's SKU stock port (a destination of the feed's output).
        private Element StockPortOf(ConnectionConfig connection)
        {
            if (!createdElements.TryGetValue(connection.TargetId, out Element target))
                throw new FormatException($"Connection '{connection.SourceId}' -> '{connection.TargetId}': the target is not an element of the model.");
            SkuStockPort port = HooksOf(connection.TargetId)?.StockPort(target);
            if (port == null)
                throw new FormatException($"StockInput target '{connection.TargetId}' is not a picking or assembly station.");
            return port;
        }

        // =====================================================================
        //  Logging
        // =====================================================================

        private void Log(string message)
        {
            if (enableLogging)
                SimLog.Info(message);
        }
    }
}
