using System;
using System.Collections.Generic;
using SimuLean.Collections;
using SimuLean.Statistics;

namespace SimuLean.Resources
{
    /// <summary>When a milk-run train leaves the depot (<see cref="MilkRun.Departure"/>).</summary>
    public enum MilkRunDeparture
    {
        /// <summary>As soon as the next tour is ready (<see cref="MilkRun.ReadyRule"/>).</summary>
        Ready,
        /// <summary>At the scheduled times (every interval / timetable), with whatever is ready (possibly nothing).</summary>
        Schedule,
        /// <summary>At a scheduled time, once the tour is also ready (waits for both).</summary>
        ScheduleWhenReady,
        /// <summary>When the tour is ready, or at a scheduled time at the latest.</summary>
        ReadyOrSchedule,
    }

    /// <summary>A tour is ready when <b>any</b> / <b>all</b> of its flows have a ready carrier whose destination has room.</summary>
    public enum MilkRunReadyRule { Any, All }

    /// <summary>Which tour type comes next: the pattern in turn (<c>Cyclic</c>) or the first type of the pattern, from the
    /// one after the last tour, that is ready (<c>OnDemand</c>).</summary>
    public enum MilkRunPatternMode { Cyclic, OnDemand }

    /// <summary>What a train is doing (views, inspector).</summary>
    public enum MilkRunPhase { Idle, ToDepot, WaitingDeparture, Loading, Traveling, AtStop, Returning, UnloadingEmpties }

    /// <summary>Which carriers of an origin a train may take: <c>Head</c> = the one it offers (a queue: its first; the next one
    /// after each hand-over); <c>Any</c> = every carrier waiting in it (free access: the ones of the tour's flows, in any order).</summary>
    public enum MilkRunOriginAccess { Head, Any }

    /// <summary>A stop of a milk run: where it is, and where empties are collected.</summary>
    public sealed class MilkRunStop
    {
        public MilkRunStop(string name) { Name = name ?? throw new ArgumentNullException(nameof(name)); }

        public string Name { get; }

        /// <summary>Location (network node / matrix point) for spatial trains; null = none.</summary>
        public string Location { get; set; }

        /// <summary>Elements whose items (empty carriers) the train collects here; their output link is the milk run.</summary>
        public List<Element> EmptiesOrigins { get; } = new List<Element>();

        /// <summary>Where this stop's empties go at the depot (null = the milk run's <see cref="MilkRun.EmptiesDestination"/>).</summary>
        public Element EmptiesDestination { get; set; }

        /// <summary>Which empties to collect (item, origin); null = all.</summary>
        public Func<Item, Element, bool> EmptiesFilter { get; set; }

        public override string ToString() => Name;
    }

    /// <summary>A flow of a milk run: carriers from an origin at the depot to a destination at a stop.</summary>
    public sealed class MilkRunFlow
    {
        public MilkRunFlow(string name, Element origin, MilkRunStop stop, Element destination)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Origin = origin ?? throw new ArgumentNullException(nameof(origin));
            Stop = stop ?? throw new ArgumentNullException(nameof(stop));
            Destination = destination ?? throw new ArgumentNullException(nameof(destination));
        }

        public string Name { get; }
        public Element Origin { get; }
        public MilkRunStop Stop { get; }
        public Element Destination { get; }

        /// <summary>Most carriers of this flow per tour (≤ 0 = no limit other than room and capacity).</summary>
        public int MaxPerTour { get; set; }

        /// <summary>Departure rule: the flow counts as ready only with at least this many carriers at
        /// its origin (the one it offers and the ones queued behind it) and room for as many at its destination — a full
        /// load, e.g. 2 = the train never leaves with one wagon. ≤ 1 = one ready carrier with room (the default).</summary>
        public int MinPerTour { get; set; }

        /// <summary>Departure rule: an optional flow never makes a tour ready nor holds it back
        /// (the ready rule looks at the other flows); its carriers still go when the tour leaves, if ready, with room. A tour
        /// whose flows are all optional treats them as required.</summary>
        public bool Optional { get; set; }

        /// <summary>Which items of the origin belong to this flow (item, origin); null = all.</summary>
        public Func<Item, Element, bool> Filter { get; set; }

        /// <summary>Load time at the depot / unload time at the stop per carrier; null = the milk run's default.</summary>
        public Func<Item, double> LoadTime { get; set; }
        public Func<Item, double> UnloadTime { get; set; }

        public override string ToString() => Name;
    }

    /// <summary>A kind of tour: the flows it serves and the stops it visits, in order.</summary>
    public sealed class MilkRunTourType
    {
        public MilkRunTourType(string name) { Name = name ?? throw new ArgumentNullException(nameof(name)); }
        public string Name { get; }
        public List<MilkRunFlow> Flows { get; } = new List<MilkRunFlow>();
        public List<MilkRunStop> Stops { get; } = new List<MilkRunStop>();
        public override string ToString() => Name;
    }

    /// <summary>A carrier on (or reserved for) a train.</summary>
    public sealed class MilkRunCargo
    {
        public Item Item { get; internal set; }
        /// <summary>The flow it is delivered by; null for an empty carrier going back.</summary>
        public MilkRunFlow Flow { get; internal set; }
        /// <summary>Where it was picked up (an empty: its stop).</summary>
        public MilkRunStop CollectedAt { get; internal set; }
        public Element Origin { get; internal set; }
        public Element Destination { get; internal set; }
        public bool Loaded { get; internal set; }
        public bool Delivered { get; internal set; }
        internal MilkRunTrain Train;
        public bool IsEmpty => Flow == null;
    }

    /// <summary>One train of a milk run (one member of its team at a time).</summary>
    public sealed class MilkRunTrain
    {
        internal readonly List<MilkRunCargo> cargo = new List<MilkRunCargo>();
        internal TaskSequence Task;
        internal MilkRunTourType NextType;
        internal int NextPatternPosition;
        internal int RoundRobin;
        internal double WaitStart, DecisionTime, DepartTime, LeftLastStop, BackTime;
        internal Func<bool> HoldCondition;
        internal double WaitEnd;         // when it has waited ReadyMaxWait at the depot
        internal EventHandle WaitOver;   // that moment, while there is something it would leave with then (MilkRun.WatchWait)

        internal MilkRunTrain(int index) { Index = index; }

        public int Index { get; }
        /// <summary>The member running its tours (the last one assigned).</summary>
        public TaskExecutor Executor { get; internal set; }
        public MilkRunPhase Phase { get; internal set; }
        /// <summary>The tour type of the current tour (null before the first departure).</summary>
        public MilkRunTourType TourType { get; internal set; }
        /// <summary>The leg it is on / last made (stops; the depot is <see cref="MilkRun.Depot"/>).</summary>
        public MilkRunStop LegFrom { get; internal set; }
        public MilkRunStop LegTo { get; internal set; }
        /// <summary>The stop it is at (null while travelling).</summary>
        public MilkRunStop At { get; internal set; }
        /// <summary>Simulation time the current tour started (assignment of the member).</summary>
        public double TourStart { get; internal set; }
        /// <summary>Carriers reserved / loaded, in loading order.</summary>
        public IReadOnlyList<MilkRunCargo> Cargo => cargo;
    }

    /// <summary>
    /// A <b>milk run</b> (multi-load vehicles): a tugger train — or any vehicle carrying several
    /// carriers at once — run by a member of a resource team, that loads full carriers at a depot, delivers them along an
    /// ordered list of stops, collects empties at the stops and unloads them back at the depot.
    /// <list type="bullet">
    /// <item><b>Flows</b> (origin at the depot → destination at a stop, filter, maximum per tour), <b>tour types</b>
    /// (subsets of flows / stops) and a <b>pattern</b> (cyclic, e.g. A, B, B, or on demand).</item>
    /// <item><b>Departure</b>: when the next tour is ready (any / all of its flows have a ready carrier whose destination
    /// has room, counting the carriers already on their way), at scheduled times, or a combination; the train waits at
    /// the depot meanwhile (member state WAITING_DEPARTURE: reserved, not busy). It then takes, flow by flow in turn, as many ready carriers as fit
    /// (flow maximum, destination room, train capacity — total and per carrier type).</item>
    /// <item><b>Item movement is link-driven</b>: the milk run is the output link of every origin (flow origins and
    /// empties origins) and an input link of every destination. Origins keep their carriers (refused send → BLOCKED)
    /// until the train loads them: then they hand them over and the carriers leave (<c>OnExit</c>); at the stop the
    /// train unloads and delivers them (<c>Receive</c>, <c>OnEntry</c>), waiting HELD if the destination is full.</item>
    /// <item><b>The tour is one task</b> of the member (<see cref="TaskSequence"/> of Travel / Load / Unload steps, built
    /// as it goes with <see cref="TaskSequence.Expand"/>), so its utilisation, time per state and downtime work as for
    /// any resource.</item>
    /// </list>
    /// Travel between stops: a leg time (<see cref="SetLegTime"/>, from → to), else the member's travel model to the
    /// stop's location (spatial teams), else <see cref="DefaultLegTime"/>, else none (abstract).
    /// The milk run is an element for its identity and statistics (tours, stage times, deliveries), not part of the item
    /// flow (it receives nothing). Its state: PROCESSING while a train is on tour, WAITING_DEPARTURE while one waits.
    /// </summary>
    public sealed class MilkRun : Element, IAdvertisingLink, IElementMetrics
    {
        public static readonly ElementState WAITING_DEPARTURE = ResourceStates.WAITING_DEPARTURE;   // the member's state too

        private readonly Dictionary<Element, List<Item>> ready = new Dictionary<Element, List<Item>>();
        // carriers an origin holds behind the one it offers (advertised; counted by MinPerTour whatever the origin access)
        private readonly Dictionary<Element, List<Item>> held = new Dictionary<Element, List<Item>>();
        private readonly HashSet<Item> reserved = new HashSet<Item>();
        private readonly Dictionary<Element, int> inTransit = new Dictionary<Element, int>();
        private readonly List<MilkRunCargo> waiting = new List<MilkRunCargo>();
        private readonly List<MilkRunTrain> trains = new List<MilkRunTrain>();
        private readonly Dictionary<string, Func<double>> legTimes = new Dictionary<string, Func<double>>(StringComparer.Ordinal);
        private readonly ActionEvent checkEvent, scheduleEvent;
        private bool checkPending, scheduleDue;
        private int patternIndex, timetableIndex;
        private double timetableBase;
        private Item loadingNow;

        public MilkRun(string name, SimClock clock, IVElement vElement = null) : base(name, clock, vElement)
        {
            Depot = new MilkRunStop("Depot");
            checkEvent = new ActionEvent(() => { checkPending = false; CheckDepartures(); });
            scheduleEvent = new ActionEvent(OnScheduledDeparture);
        }

        // ── definition ───────────────────────────────────────────────────────

        /// <summary>Team and requirements of the members that run the tours (and default load / unload times).</summary>
        public StationResources Transport { get; set; }

        /// <summary>The loading area: where tours start and end, and empties are unloaded.</summary>
        public MilkRunStop Depot { get; set; }
        public List<MilkRunStop> Stops { get; } = new List<MilkRunStop>();
        public List<MilkRunFlow> Flows { get; } = new List<MilkRunFlow>();
        public List<MilkRunTourType> TourTypes { get; } = new List<MilkRunTourType>();
        /// <summary>The order of the tour types (a type may appear several times: A, B, B).</summary>
        public List<MilkRunTourType> Pattern { get; } = new List<MilkRunTourType>();
        public MilkRunPatternMode PatternMode { get; set; } = MilkRunPatternMode.Cyclic;

        /// <summary>Which carriers of an origin a train may take: the one it offers, or every one it holds (free access).</summary>
        public MilkRunOriginAccess OriginAccess { get; set; } = MilkRunOriginAccess.Head;

        public MilkRunDeparture Departure { get; set; } = MilkRunDeparture.Ready;
        public MilkRunReadyRule ReadyRule { get; set; } = MilkRunReadyRule.Any;
        /// <summary>Once the train has waited this long at the depot for the due tour type it leaves as soon as any flow is
        /// ready — of the due type, or of the next type of the pattern that has one (≤ 0 = never: it waits for the due type
        /// under <see cref="ReadyRule"/>). Keeps a train from waiting for a flow that cannot become ready, e.g. a full line side
        /// while the line is stopped by another part.</summary>
        public double ReadyMaxWait { get; set; }
        /// <summary>Scheduled departures every <see cref="DepartureInterval"/> from <see cref="FirstDeparture"/> (when no timetable).</summary>
        public double DepartureInterval { get; set; }
        public double FirstDeparture { get; set; }
        /// <summary>Departure times (absolute); repeated every <see cref="TimetableCycle"/> when it is &gt; 0.</summary>
        public List<double> Timetable { get; } = new List<double>();
        public double TimetableCycle { get; set; }

        /// <summary>Carriers a train holds at once (≤ 0 = no limit), and per carrier type (<see cref="CarrierType"/>).</summary>
        public int Capacity { get; set; }
        public Dictionary<string, int> CapacityByType { get; } = new Dictionary<string, int>(StringComparer.Ordinal);
        /// <summary>A carrier's type for <see cref="CapacityByType"/>: this item label's text, or the item type when null.</summary>
        public string TypeLabel { get; set; }

        /// <summary>Trains running tours at once (each one member at a time).</summary>
        public int Trains { get; set; } = 1;

        /// <summary>Where empties go at the depot (unless their stop has its own).</summary>
        public Element EmptiesDestination { get; set; }

        /// <summary>Per-carrier defaults: null = the member's own <see cref="TaskExecutor.LoadTime"/> / <c>UnloadTime</c>.</summary>
        public Func<Item, double> DefaultLoadTime { get; set; }
        public Func<Item, double> DefaultUnloadTime { get; set; }
        /// <summary>Load time of an empty at a stop / unload time at the depot; null = the defaults above.</summary>
        public Func<Item, double> EmptiesLoadTime { get; set; }
        public Func<Item, double> EmptiesUnloadTime { get; set; }
        /// <summary>Leg time when the leg table has none and the train is abstract; null = instant.</summary>
        public Func<double> DefaultLegTime { get; set; }
        /// <summary>A leg defined one way also serves the way back.</summary>
        public bool SymmetricLegs { get; set; }

        /// <summary>Travel time from stop <paramref name="from"/> to stop <paramref name="to"/> (the depot by its name).</summary>
        public void SetLegTime(string from, string to, Func<double> time) => legTimes[from + "\u0001" + to] = time;

        public Func<double> LegTime(string from, string to)
        {
            if (legTimes.TryGetValue(from + "\u0001" + to, out var t)) return t;
            if (SymmetricLegs && legTimes.TryGetValue(to + "\u0001" + from, out t)) return t;
            return null;
        }

        public MilkRunStop Stop(string name)
        {
            if (Depot != null && Depot.Name == name) return Depot;
            foreach (var s in Stops) if (s.Name == name) return s;
            return null;
        }

        public MilkRunTourType TourType(string name) => TourTypes.Find(t => t.Name == name);

        /// <summary>Connects the origins (output link) and destinations (input link) to this milk run. Call once the
        /// flows and stops are defined (the factory does it).</summary>
        public void Connect()
        {
            foreach (var o in Origins()) o.SetOutput(this);
            foreach (var d in Destinations()) d.SetInput(this);
        }

        public IEnumerable<Element> Origins()
        {
            var seen = new HashSet<Element>();
            foreach (var f in Flows) if (seen.Add(f.Origin)) yield return f.Origin;
            foreach (var s in Stops) foreach (var o in s.EmptiesOrigins) if (o != null && seen.Add(o)) yield return o;
        }

        public IEnumerable<Element> Destinations()
        {
            var seen = new HashSet<Element>();
            foreach (var f in Flows) if (seen.Add(f.Destination)) yield return f.Destination;
            foreach (var s in Stops)
            {
                var d = s.EmptiesDestination ?? EmptiesDestination;
                if (s.EmptiesOrigins.Count > 0 && d != null && seen.Add(d)) yield return d;
            }
        }

        // ── run state (views) ────────────────────────────────────────────────

        public IReadOnlyList<MilkRunTrain> TrainStates => trains;

        /// <summary>Carriers ready (offered, not reserved) at <paramref name="origin"/>.</summary>
        public int ReadyAt(Element origin)
        {
            if (!ready.TryGetValue(origin, out var l)) return 0;
            int n = 0;
            foreach (var it in l) if (!reserved.Contains(it)) n++;
            return n;
        }

        /// <summary>The origins of its flows with loads that no train has taken, one standing at the depot. Whose each load is, only the
        /// filters know, and they are not asked (one may draw random numbers): an origin counts when none of its flows explains them,
        /// being optional, without room for a tour, or for more than there are. Empties are not counted: at the end of a run they
        /// wait for a next tour.</summary>
        internal IReadOnlyList<(Element Origin, int Loads)> LeftAtOrigins()
        {
            var left = new List<(Element, int)>();
            if (!trains.Exists(t => t.Phase == MilkRunPhase.WaitingDeparture && t.Executor != null && !t.Executor.IsDown)) return left;
            var seen = new HashSet<Element>();
            foreach (var flow in Flows)
            {
                if (!seen.Add(flow.Origin)) continue;
                int n = CountAvailable(flow.Origin, _ => true);
                if (n > 0 && !Flows.Exists(f => f.Origin == flow.Origin && (f.Optional || n < f.MinPerTour || !HasRoom(f.Destination, Math.Max(1, f.MinPerTour)))))
                    left.Add((flow.Origin, n));
            }
            return left;
        }

        private static bool HasRoom(Element destination, int need)
        {
            int free = destination.GetFreeCapacity();
            return free < 0 || free - destination.RoomPromised >= need;
        }

        /// <summary>Carriers on their way to <paramref name="destination"/> (reserved, on a train or waiting to be delivered).</summary>
        public int InTransitTo(Element destination) => inTransit.TryGetValue(destination, out int n) ? n : 0;

        // ── statistics (RunResults reads them, ResultMetrics names) ──────────

        public int Tours { get; private set; }
        public IReadOnlyDictionary<string, int> ToursByType => toursByType;
        private readonly Dictionary<string, int> toursByType = new Dictionary<string, int>(StringComparer.Ordinal);
        /// <summary>Whole tour: from the member's assignment to the end of the empties' unloading (= the four stages).</summary>
        public StatTally TourTime { get; } = new StatTally();
        /// <summary>Stages: at the depot until departure (waiting + loading), outbound (to the last stop's end, deliveries
        /// and empties included), return to the depot, unloading the empties.</summary>
        public StatTally DepotStage { get; } = new StatTally();
        public StatTally OutboundStage { get; } = new StatTally();
        public StatTally ReturnStage { get; } = new StatTally();
        public StatTally EmptiesStage { get; } = new StatTally();
        /// <summary>Waiting at the depot for the departure rule (per tour).</summary>
        public StatTally DepartureWait { get; } = new StatTally();
        public int Delivered { get; private set; }
        public IReadOnlyDictionary<string, int> DeliveredByFlow => deliveredByFlow;
        private readonly Dictionary<string, int> deliveredByFlow = new Dictionary<string, int>(StringComparer.Ordinal);
        public int EmptiesReturned { get; private set; }

        /// <summary>Raised when a tour ends (views, logs).</summary>
        public event Action<MilkRun, MilkRunTrain> TourEnded;

        private void ClearStatistics()
        {
            Tours = 0; Delivered = 0; EmptiesReturned = 0;
            toursByType.Clear(); deliveredByFlow.Clear();
            foreach (var t in TourTypes) toursByType[t.Name] = 0;
            foreach (var f in Flows) deliveredByFlow[f.Name] = 0;
            TourTime.Reset(); DepotStage.Reset(); OutboundStage.Reset(); ReturnStage.Reset(); EmptiesStage.Reset(); DepartureWait.Reset();
        }

        /// <summary>The milk run's statistics for <see cref="SimuLean.Results.RunResults"/> (names: <see cref="SimuLean.Results.ResultMetrics"/>).</summary>
        public void ReportMetrics(Action<string, double> set)
        {
            set(SimuLean.Results.ResultMetrics.Tours, Tours);
            foreach (var t in TourTypes) set(SimuLean.Results.ResultMetrics.ToursOf(t.Name), toursByType.TryGetValue(t.Name, out int n) ? n : 0);
            set(SimuLean.Results.ResultMetrics.TourTimeAvg, TourTime.Average);
            set(SimuLean.Results.ResultMetrics.TourTimeMax, TourTime.Max);
            set(SimuLean.Results.ResultMetrics.StageDepotAvg, DepotStage.Average);
            set(SimuLean.Results.ResultMetrics.StageOutboundAvg, OutboundStage.Average);
            set(SimuLean.Results.ResultMetrics.StageReturnAvg, ReturnStage.Average);
            set(SimuLean.Results.ResultMetrics.StageEmptiesAvg, EmptiesStage.Average);
            set(SimuLean.Results.ResultMetrics.DepartureWaitAvg, DepartureWait.Average);
            set(SimuLean.Results.ResultMetrics.DepartureWaitTotal, DepartureWait.Average * DepartureWait.Count);
            set(SimuLean.Results.ResultMetrics.Delivered, Delivered);
            foreach (var f in Flows) set(SimuLean.Results.ResultMetrics.DeliveredBy(f.Name), deliveredByFlow.TryGetValue(f.Name, out int n) ? n : 0);
            set(SimuLean.Results.ResultMetrics.EmptiesReturned, EmptiesReturned);
        }

        public override void ResetStatistics()
        {
            base.ResetStatistics();
            ClearStatistics();
        }

        // ── lifecycle ────────────────────────────────────────────────────────

        public override void Start()
        {
            base.Start();
            Validate();
            foreach (var t in trains) foreach (var c in t.cargo) c.Destination?.ForgetPromise(c.Item);   // a new run
            ready.Clear(); held.Clear(); reserved.Clear(); inTransit.Clear(); waiting.Clear(); trains.Clear();
            loadingNow = null; checkPending = false; scheduleDue = false; nextDeparture = null; patternIndex = 0; timetableIndex = 0; timetableBase = 0;
            foreach (var o in Origins()) { ready[o] = new List<Item>(); held[o] = new List<Item>(); }
            ClearStatistics();
            for (int i = 0; i < Math.Max(1, Trains); i++) trains.Add(new MilkRunTrain(i));
            SetState(ElementState.IDLE);
            // The members are started after the elements: ask for them once the model is started.
            simClock.Schedule(() => { foreach (var t in trains) RequestTrain(t); }, 0);
            StartSchedule();
        }

        private void Validate()
        {
            if (Transport == null) throw new InvalidOperationException($"Milk run '{Name}' has no team (its Transport resources).");
            if (Pattern.Count == 0) throw new InvalidOperationException($"Milk run '{Name}' has no tour pattern.");
            foreach (var s in Stops)
                if (s.EmptiesOrigins.Count > 0 && (s.EmptiesDestination ?? EmptiesDestination) == null)
                    throw new InvalidOperationException($"Milk run '{Name}': stop '{s.Name}' collects empties but there is no empties destination.");
            bool scheduled = Departure != MilkRunDeparture.Ready;
            if (scheduled && Timetable.Count == 0 && !(DepartureInterval > 0))
                throw new InvalidOperationException($"Milk run '{Name}': a scheduled departure needs an interval > 0 or a timetable.");
            if (scheduled && Timetable.Count > 0 && TimetableCycle > 0)
                foreach (double t in Timetable)
                    if (t >= TimetableCycle) throw new InvalidOperationException($"Milk run '{Name}': timetable time {t} is not within the cycle {TimetableCycle}.");
        }

        // ── departures ───────────────────────────────────────────────────────

        private void StartSchedule()
        {
            if (Departure == MilkRunDeparture.Ready) return;
            if (Timetable.Count > 0)
            {
                Timetable.Sort();
                ScheduleNextTimetable();
            }
            else ScheduleDeparture(Math.Max(0, FirstDeparture - simClock.GetSimulationTime()));
        }

        private void ScheduleDeparture(double delay)
        {
            nextDeparture = simClock.ScheduleEvent(scheduleEvent, delay);
            WatchSchedule();
        }
        private EventHandle nextDeparture;

        // With ScheduleWhenReady a departure to come matters only to loads that wait at an origin: with none, a run that ends when
        // nothing is left does not wait for it. (Any load counts, also one that could not leave: asking the filters here would
        // draw the random numbers of one that has them.)
        private void WatchSchedule()
        {
            if (Departure != MilkRunDeparture.ScheduleWhenReady || nextDeparture == null) return;
            nextDeparture.SetBackground(!AnyWaits(ready) && !AnyWaits(held));
        }

        private bool AnyWaits(Dictionary<Element, List<Item>> loads)
        {
            foreach (var l in loads.Values)
                foreach (var it in l) if (!reserved.Contains(it)) return true;
            return false;
        }

        private void ScheduleNextTimetable()
        {
            if (timetableIndex >= Timetable.Count)
            {
                if (!(TimetableCycle > 0)) return;
                timetableIndex = 0;
                timetableBase += TimetableCycle;
            }
            double at = timetableBase + Timetable[timetableIndex++];
            ScheduleDeparture(Math.Max(0, at - simClock.GetSimulationTime()));
        }

        private void OnScheduledDeparture()
        {
            scheduleDue = true;
            if (Timetable.Count > 0) ScheduleNextTimetable();
            else ScheduleDeparture(DepartureInterval);
            CheckDepartures();
        }

        // Departures and deliveries are re-checked after the current event (never inside an origin's own send).
        private void ScheduleCheck()
        {
            if (checkPending) return;
            checkPending = true;
            simClock.ScheduleEvent(checkEvent, 0);
        }

        private void CheckDepartures()
        {
            foreach (var t in trains)
            {
                if (t.Phase != MilkRunPhase.WaitingDeparture || t.Executor == null || t.Executor.CurrentTask != t.Task || t.HoldCondition == null) continue;
                var step = t.Executor.CurrentStep;
                if (step == null || step.Kind != StepKind.Hold) continue;
                if (t.HoldCondition()) t.Executor.Continue();
            }
            WatchWaits();
        }

        // The end of a train's longest wait is an event only while there is something it would leave with then: armed for
        // nothing, it would keep a run that ends when nothing is left going until it comes. A load that comes later arms it (or,
        // the wait being over, leaves at once): the wait counts from the train's arrival at the depot all the same. A load that
        // a filter refuses may be accepted by then (one that reads the time), and nothing would tell of it: it counts too.
        private void WatchWait(MilkRunTrain train)
        {
            bool isReady = false;
            if (train.Phase == MilkRunPhase.WaitingDeparture && Now < train.WaitEnd - SimTime.Epsilon
                && (Departure == MilkRunDeparture.Ready || Departure == MilkRunDeparture.ReadyOrSchedule
                    || Departure == MilkRunDeparture.ScheduleWhenReady && scheduleDue))
            {
                ChooseType(MilkRunReadyRule.Any, out isReady, out _, firstReady: true);
                isReady |= FilterRefusesOne();
            }
            if (isReady == (train.WaitOver != null)) return;
            if (isReady)
                train.WaitOver = simClock.ScheduleEvent(new ActionEvent(() => { train.WaitOver = null; ScheduleCheck(); }), train.WaitEnd - Now);
            else
            {
                train.WaitOver.Cancel();
                train.WaitOver = null;
            }
        }

        // A load at an origin that no flow (or no stop, of a tour for empties alone) takes now, a filter refusing it.
        private bool FilterRefusesOne()
        {
            bool Refused(Element origin, Predicate<Item> taken)
                => ready.TryGetValue(origin, out var l) && l.Exists(it => !reserved.Contains(it) && !taken(it))
                   || held.TryGetValue(origin, out var h) && h.Exists(it => !reserved.Contains(it) && !taken(it));
            foreach (var type in Pattern)
            {
                foreach (var f in type.Flows)
                    if (f.Filter != null && f.Origin != null
                        && Refused(f.Origin, it => Pattern.Exists(p => p.Flows.Exists(x => x.Origin == f.Origin && Accepts(x, it))))) return true;
                if (type.Flows.Count > 0) continue;
                foreach (var s in type.Stops)
                    if (s.EmptiesFilter != null)
                        foreach (var o in s.EmptiesOrigins)
                            if (Refused(o, it => s.EmptiesFilter(it, o))) return true;
            }
            return false;
        }

        private void WatchWaits()
        {
            WatchSchedule();
            if (!(ReadyMaxWait > 0)) return;
            foreach (var t in trains) WatchWait(t);
        }

        private bool CanDepart(MilkRunTrain train)
        {
            var type = ChooseType(ReadyRule, out bool isReady, out int position);
            if (!isReady && ReadyMaxWait > 0
                && train.Phase == MilkRunPhase.WaitingDeparture && Now >= train.WaitEnd - SimTime.Epsilon)
                type = ChooseType(MilkRunReadyRule.Any, out isReady, out position, firstReady: true);
            train.NextType = type;
            train.NextPatternPosition = position;
            switch (Departure)
            {
                case MilkRunDeparture.Schedule: return scheduleDue;
                case MilkRunDeparture.ScheduleWhenReady: return scheduleDue && isReady;
                case MilkRunDeparture.ReadyOrSchedule: return isReady || scheduleDue;
                default: return isReady;
            }
        }

        // firstReady: the first type of the pattern (from the next one) that is ready, whatever the pattern mode.
        private MilkRunTourType ChooseType(MilkRunReadyRule rule, out bool isReady, out int position, bool firstReady = false)
        {
            int n = Pattern.Count;
            position = patternIndex % n;
            if (PatternMode == MilkRunPatternMode.OnDemand || firstReady)
                for (int k = 0; k < n; k++)
                {
                    int p = (patternIndex + k) % n;
                    if (IsReady(Pattern[p], rule)) { isReady = true; position = p; return Pattern[p]; }
                }
            isReady = PatternMode == MilkRunPatternMode.Cyclic && IsReady(Pattern[position], rule);
            return Pattern[position];
        }

        /// <summary>The tour has something to do now: any / all flows with a ready carrier and room at the destination
        /// (a tour without flows: an empty ready at one of its stops).</summary>
        public bool IsReady(MilkRunTourType type) => IsReady(type, ReadyRule);

        private bool IsReady(MilkRunTourType type, MilkRunReadyRule rule)
        {
            if (type.Flows.Count == 0)
            {
                foreach (var s in type.Stops)
                    foreach (var o in s.EmptiesOrigins)
                        if (FirstReady(o, it => FitsEmptyTrain(it) && (s.EmptiesFilter == null || s.EmptiesFilter(it, o))) != null) return true;
                return false;
            }
            bool allOptional = type.Flows.TrueForAll(x => x.Optional);
            int ok = 0;
            foreach (var f in type.Flows)
            {
                if (f.Optional && !allOptional) continue;
                bool r = FlowReady(f);
                if (r) ok++;
                else if (rule == MilkRunReadyRule.All) return false;
            }
            return ok > 0;
        }

        // A flow is ready with MinPerTour (≥ 1) carriers at its origin and room for as many at its destination.
        private bool FlowReady(MilkRunFlow f)
        {
            int need = Math.Max(1, f.MinPerTour);
            if (Room(f.Destination, need) < need) return false;
            if (need == 1) return FirstReady(f.Origin, it => Accepts(f, it) && FitsEmptyTrain(it)) != null;
            return CountAvailable(f.Origin, it => Accepts(f, it) && FitsEmptyTrain(it)) >= need;
        }

        /// <summary>Carriers at <paramref name="origin"/> not yet reserved: the one it offers and the ones it holds behind it
        /// (advertised), whatever the <see cref="OriginAccess"/>.</summary>
        private int CountAvailable(Element origin, Func<Item, bool> ok)
        {
            int n = 0;
            List<Item> l = null;
            if (origin != null && ready.TryGetValue(origin, out l))
                foreach (var it in l) if (!reserved.Contains(it) && ok(it)) n++;
            if (origin != null && held.TryGetValue(origin, out var h))
                foreach (var it in h)
                    if (!reserved.Contains(it) && (l == null || !l.Contains(it)) && ok(it)) n++;
            return n;
        }

        // Free places at a destination not promised to loads on their way — by this milk run or any other link or carrier
        // into it (counted per milk run alone, two of them, or a milk run and a transport link, over-filled it).
        private int Room(Element destination, int need = 1)
        {
            int free = destination.GetFreeCapacity();
            if (free < 0) return int.MaxValue;   // unlimited
            int left = free - destination.RoomPromised;
            if (free > 0 && left < need) destination.WaitForPromisedRoom(this);   // told when another one releases its promise
            return left;
        }

        private static bool Accepts(MilkRunFlow f, Item item) => f.Filter == null || f.Filter(item, f.Origin);

        private Item FirstReady(Element origin, Func<Item, bool> ok)
        {
            if (origin == null || !ready.TryGetValue(origin, out var l)) return null;
            foreach (var it in l) if (!reserved.Contains(it) && ok(it)) return it;
            return null;
        }

        private string TypeOf(Item item) => string.IsNullOrEmpty(TypeLabel) ? item.Name : item.GetLabelText(TypeLabel) ?? "";

        private bool FitsEmptyTrain(Item item)
        {
            if (Capacity == 0 && CapacityByType.Count == 0) return true;
            if (CapacityByType.TryGetValue(TypeOf(item), out int n) && n <= 0) return false;
            return true;
        }

        private bool Fits(MilkRunTrain train, Item item)
        {
            if (Capacity > 0 && train.cargo.Count >= Capacity) return false;
            if (CapacityByType.Count > 0 && CapacityByType.TryGetValue(TypeOf(item), out int n))
            {
                string type = TypeOf(item);
                int same = 0;
                foreach (var c in train.cargo) if (TypeOf(c.Item) == type) same++;
                return same < n;
            }
            return true;
        }

        // ── trains and tours ─────────────────────────────────────────────────

        private void RequestTrain(MilkRunTrain train)
        {
            var request = new ResourceRequest(this, TaskType.Transport, (r, got) => StartTour(train, got),
                                              new List<ResourceRequirement>(Transport.Requirements).ToArray());
            request.Location = Depot?.Location;
            Transport.Dispatcher.Request(request);
        }

        private void StartTour(MilkRunTrain train, IReadOnlyList<TaskExecutor> got)
        {
            var ex = got[0];
            train.Executor = ex;
            train.TourStart = Now;
            train.TourType = null;
            train.Phase = MilkRunPhase.ToDepot;
            train.At = null;
            var task = new TaskSequence(TaskType.Transport, this, Name + " tour");
            if (ex.Mode == ResourceMode.Spatial && Depot.Location != null && ex.Location != Depot.Location)
            {
                train.LegFrom = null; train.LegTo = Depot;
                task.Travel(Depot.Location);
            }
            task.Callback(() =>
                {
                    train.Phase = MilkRunPhase.WaitingDeparture;
                    train.At = Depot;
                    train.WaitStart = Now;
                    train.WaitEnd = Now + ReadyMaxWait;
                    WatchWaits();
                    UpdateState();
                })
                .HoldUntil(train.HoldCondition = () => CanDepart(train), ResourceStates.WAITING_DEPARTURE)
                .Expand(t => PlanTour(train, t));
            Launch(train, task, got);
        }

        // Helpers accompany the lead; when the task ends the train asks for its member again.
        private void Launch(MilkRunTrain train, TaskSequence task, IReadOnlyList<TaskExecutor> got)
        {
            var ex = got[0];
            for (int k = 1; k < got.Count; k++)
            {
                var helper = got[k];
                helper.Execute(new TaskSequence(TaskType.Transport, this, Name + " tour (helper)").Hold(ResourceStates.TRAVELING_LOADED));
                task.Completed += _ => helper.Continue();
            }
            // the crew moves with the train all along: a helper's breakdown pauses the train (no hand-over with a load on)
            if (got.Count > 1)
            {
                var helpers = new List<TaskExecutor>(got.Count - 1);
                for (int k = 1; k < got.Count; k++) helpers.Add(got[k]);
                CarrierGroup.Together(ex, helpers, task);
            }
            task.Completed += _ =>
            {
                train.Phase = MilkRunPhase.Idle;
                train.At = null;
                UpdateState();
                RequestTrain(train);
            };
            train.Task = task;
            ex.Execute(task);
        }

        private double Now => simClock.GetSimulationTime();

        private void PlanTour(MilkRunTrain train, TaskSequence t)
        {
            var type = train.NextType ?? ChooseType(ReadyRule, out _, out train.NextPatternPosition);
            patternIndex = train.NextPatternPosition + 1;
            if (Departure != MilkRunDeparture.Ready) scheduleDue = false;
            train.TourType = type;
            train.DecisionTime = Now;
            train.RoundRobin = 0;
            DepartureWait.Update(Now - train.WaitStart);
            train.Phase = MilkRunPhase.Loading;
            WatchWaits();   // it leaves: nothing is left to happen for its wait
            UpdateState();

            if (type.Flows.Count > 0) t.Expand(tt => LoadNext(train, tt));
            t.Callback(() => { train.DepartTime = Now; });
            MilkRunStop prev = Depot;
            foreach (var stop in type.Stops)
            {
                var from = prev; var to = stop;
                t.Callback(() => BeginLeg(train, from, to, MilkRunPhase.Traveling));
                Leg(t, train, from, to);
                t.Callback(() => { train.At = to; train.Phase = MilkRunPhase.AtStop; });
                t.Expand(tt => UnloadAt(train, to, tt));
                t.Expand(tt => CollectNext(train, to, tt));
                prev = stop;
            }
            var last = prev;
            t.Callback(() => { train.LeftLastStop = Now; BeginLeg(train, last, Depot, MilkRunPhase.Returning); });
            Leg(t, train, last, Depot);
            t.Callback(() => { train.BackTime = Now; train.At = Depot; train.Phase = MilkRunPhase.UnloadingEmpties; });
            t.Expand(tt => UnloadEmpties(train, tt));
            t.Callback(() => EndTour(train));
        }

        private void BeginLeg(MilkRunTrain train, MilkRunStop from, MilkRunStop to, MilkRunPhase phase)
        {
            train.LegFrom = from; train.LegTo = to; train.At = null; train.Phase = phase;
        }

        private void Leg(TaskSequence t, MilkRunTrain train, MilkRunStop from, MilkRunStop to)
        {
            bool spatial = train.Executor.Mode == ResourceMode.Spatial;
            var time = LegTime(from.Name, to.Name);
            if (time != null)
            {
                t.Travel(time, spatial ? to.Location : null);
                return;
            }
            if (spatial)
            {
                if (to.Location == null)
                    throw new InvalidOperationException($"Milk run '{Name}': stop '{to.Name}' has no location and leg {from.Name} → {to.Name} has no time.");
                t.Travel(to.Location);
                return;
            }
            if (DefaultLegTime != null) t.Travel(DefaultLegTime);
        }

        private Func<double> ItemTime(Func<Item, double> specific, Func<Item, double> fallback, Item item, TaskExecutor ex, bool load)
            => () => specific != null ? specific(item) : fallback != null ? fallback(item) : load ? ex.LoadTime : ex.UnloadTime;

        // Loading at the depot: one carrier at a time, the tour's flows in turn, while any fits.
        private void LoadNext(MilkRunTrain train, TaskSequence t)
        {
            var flows = train.TourType.Flows;
            int n = flows.Count;
            for (int k = 0; k < n; k++)
            {
                int i = (train.RoundRobin + k) % n;
                var f = flows[i];
                if (f.MaxPerTour > 0 && CountFor(train, f) >= f.MaxPerTour) continue;
                if (Room(f.Destination) <= 0) continue;
                var item = FirstReady(f.Origin, it => Accepts(f, it) && Fits(train, it));
                if (item == null) continue;
                train.RoundRobin = i + 1;
                var cargo = Reserve(train, item, f.Origin, f.Destination, f, null);
                t.Load(item, ItemTime(f.LoadTime, DefaultLoadTime, item, train.Executor, true), _ => Loaded(cargo))
                 .Expand(tt => LoadNext(train, tt));
                return;
            }
        }

        private static int CountFor(MilkRunTrain train, MilkRunFlow f)
        {
            int c = 0;
            foreach (var x in train.cargo) if (x.Flow == f) c++;
            return c;
        }

        private MilkRunCargo Reserve(MilkRunTrain train, Item item, Element origin, Element destination, MilkRunFlow flow, MilkRunStop at)
        {
            reserved.Add(item);
            (origin?.GetOutputStrategy() as IRoutingMemory)?.Forget(item);   // a per-item choice is spent: a later visit draws anew
            inTransit[destination] = InTransitTo(destination) + 1;
            destination.PromiseRoom(item);
            var c = new MilkRunCargo { Item = item, Origin = origin, Destination = destination, Flow = flow, CollectedAt = at, Train = train };
            train.cargo.Add(c);
            WatchWaits();   // it may have been all that another train waited for
            return c;
        }

        private void Loaded(MilkRunCargo c)
        {
            if (HandOver(c.Origin, c.Item)) { AfterLoaded(c); return; }
            // Loaded inside the origin's own send: hand it over after the current event, at the same time.
            simClock.Schedule(() =>
            {
                if (!HandOver(c.Origin, c.Item))
                    throw new InvalidOperationException($"'{c.Origin.Name}' did not hand item {c.Item.GetId()} over to milk run '{Name}'.");
                AfterLoaded(c);
            }, 0);
        }

        private bool HandOver(Element origin, Item item)
        {
            loadingNow = item;
            if (!origin.SendHeldItem(item) && loadingNow == item) origin.NotifyUnblock();
            bool done = loadingNow != item;
            loadingNow = null;
            return done;
        }

        private void AfterLoaded(MilkRunCargo c)
        {
            c.Loaded = true;
            reserved.Remove(c.Item);
            if (ready.TryGetValue(c.Origin, out var l)) l.Remove(c.Item);
            if (held.TryGetValue(c.Origin, out var h)) h.Remove(c.Item);
            // the origin offers its next carrier (a queue offers only its head)
            if (!c.Origin.IsOutputBlocked) c.Origin.NotifyUnblock();
        }

        // At a stop: unload and deliver this stop's carriers one by one (waiting HELD while a destination is full).
        private void UnloadAt(MilkRunTrain train, MilkRunStop stop, TaskSequence t)
        {
            foreach (var c in train.cargo.ToArray())
            {
                if (c.Flow == null || c.Flow.Stop != stop || !c.Loaded) continue;
                var cargo = c;
                t.Unload(c.Item, ItemTime(c.Flow.UnloadTime, DefaultUnloadTime, c.Item, train.Executor, false))
                 .Callback(() => TryDeliver(cargo))
                 .HoldUntil(() => cargo.Delivered);
            }
        }

        // Then collect empties while they fit.
        private void CollectNext(MilkRunTrain train, MilkRunStop stop, TaskSequence t)
        {
            foreach (var o in stop.EmptiesOrigins)
            {
                var origin = o;
                var item = FirstReady(origin, it => (stop.EmptiesFilter == null || stop.EmptiesFilter(it, origin)) && Fits(train, it));
                if (item == null) continue;
                var cargo = Reserve(train, item, origin, stop.EmptiesDestination ?? EmptiesDestination, null, stop);
                t.Load(item, ItemTime(EmptiesLoadTime, DefaultLoadTime, item, train.Executor, true), _ => Loaded(cargo))
                 .Expand(tt => CollectNext(train, stop, tt));
                return;
            }
        }

        private void UnloadEmpties(MilkRunTrain train, TaskSequence t)
        {
            foreach (var c in train.cargo.ToArray())
            {
                if (c.Flow != null) continue;
                var cargo = c;
                t.Unload(c.Item, ItemTime(EmptiesUnloadTime, DefaultUnloadTime, c.Item, train.Executor, false))
                 .Callback(() => TryDeliver(cargo))
                 .HoldUntil(() => cargo.Delivered);
            }
        }

        private void TryDeliver(MilkRunCargo c)
        {
            if (!Deliver(c)) waiting.Add(c);
        }

        private bool Deliver(MilkRunCargo c)
        {
            Element d = c.Destination;
            if (d.IsInputBlocked || !d.CheckAvailability(c.Item) || !d.ValidateInput(c.Item, c.Origin) || !ItemHandOver.Receive(null, d, c.Item))
            {
                d.PrepareForEntry(c.Item, c.Origin);   // a station may prepare
                return false;
            }
            d.StatsCollector.OnEntry(c.Item);
            inTransit[d] = InTransitTo(d) - 1;
            d.ReleaseRoom(c.Item, this);
            c.Delivered = true;
            c.Train.cargo.Remove(c);
            if (c.Flow != null)
            {
                Delivered++;
                deliveredByFlow[c.Flow.Name] = (deliveredByFlow.TryGetValue(c.Flow.Name, out int n) ? n : 0) + 1;
            }
            else EmptiesReturned++;
            ScheduleCheck();   // room promised to this carrier is free again: a waiting train may go
            return true;
        }

        private void EndTour(MilkRunTrain train)
        {
            double now = Now;
            TourTime.Update(now - train.TourStart);
            DepotStage.Update(train.DepartTime - train.TourStart);
            OutboundStage.Update(train.LeftLastStop - train.DepartTime);
            ReturnStage.Update(train.BackTime - train.LeftLastStop);
            EmptiesStage.Update(now - train.BackTime);
            Tours++;
            string name = train.TourType.Name;
            toursByType[name] = (toursByType.TryGetValue(name, out int n) ? n : 0) + 1;
            TourEnded?.Invoke(this, train);
        }

        private void UpdateState()
        {
            bool onTour = false, waits = false;
            foreach (var t in trains)
            {
                if (t.Phase == MilkRunPhase.WaitingDeparture) waits = true;
                else if (t.Phase != MilkRunPhase.Idle && t.Phase != MilkRunPhase.ToDepot) onTour = true;
            }
            SetState(onTour ? ElementState.PROCESSING : waits ? WAITING_DEPARTURE : ElementState.IDLE);
        }

        // ── ILink: origins offer carriers, destinations report room ──────────

        public bool SendItem(Item theItem, Element source)
        {
            if (theItem != null && theItem == loadingNow)
            {
                // the train loads it now: it leaves the origin
                loadingNow = null;
                ItemHandOver.Exit(source, theItem);
                source.StatsCollector.OnExit(theItem);
                return true;
            }
            Offer(theItem, source);
            return false;   // stays in the origin until a train loads it
        }

        /// <summary>An origin holds <paramref name="item"/> behind the one it offers: with <see cref="OriginAccess"/>
        /// <c>Any</c> a train may take it too (free access); with <c>Head</c> it waits for its turn.</summary>
        public void Advertise(Item item, Element origin)
        {
            if (item != null && origin != null && held.TryGetValue(origin, out var h) && !h.Contains(item)) h.Add(item);
            if (OriginAccess == MilkRunOriginAccess.Any) Offer(item, origin);
            else ScheduleCheck();   // a tour waiting for more carriers (MinPerTour) may go
        }

        private void Offer(Item theItem, Element source)
        {
            if (theItem == null || source == null || !ready.TryGetValue(source, out var l) || l.Contains(theItem)) return;
            l.Add(theItem);
            ScheduleCheck();
        }

        public bool NotifyAvailable(Element source)
        {
            for (int i = 0; i < waiting.Count; i++)
            {
                var c = waiting[i];
                if (c.Destination != source) continue;
                if (!Deliver(c)) return false;
                waiting.RemoveAt(i);
                c.Train.Executor.Continue();
                return true;
            }
            ScheduleCheck();
            return false;
        }

        // ── not part of the item flow ────────────────────────────────────────

        public override int GetQueueLength()
        {
            int n = 0;
            foreach (var t in trains) foreach (var c in t.cargo) if (c.Loaded) n++;
            return n;
        }

        internal override bool CountsCarried(Item item) => trains.Exists(t => t.cargo.Exists(c => c.Loaded && c.Item == item));

        public override int GetFreeCapacity() => 0;
        public override bool CheckAvailability(Item theItem) => false;
        public override bool Receive(Item theItem) => false;
        public override bool Unblock() => false;
    }
}
