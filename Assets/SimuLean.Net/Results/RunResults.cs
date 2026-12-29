using System;
using System.Collections.Generic;
using SimuLean.Collections;
using SimuLean.Data;
using SimuLean.Headless;
using SimuLean.Resources;

namespace SimuLean.Results
{
    /// <summary>What a set of statistics belongs to.</summary>
    /// <summary>A model's own KPIs, evaluated when its results are captured (implemented by the expressions'
    /// <c>ModelKpis</c>): <c>set(name, value)</c> for each, in order.</summary>
    public interface IModelKpis
    {
        /// <summary>The KPI names, in order.</summary>
        IReadOnlyList<string> Names { get; }
        void Evaluate(SimContext model, Action<string, double> set);
    }

    public enum ResultScope { Model, Element, Slot, Resource, Team, List, Downtime, Traffic, Reaction }

    /// <summary>
    /// The statistic names of <see cref="RunResults"/> — the one vocabulary of the results (exports, the optimiser /
    /// Experimenter metrics, the reference baselines). Ratios are fractions (0–1), times in model time units.
    /// </summary>
    public static class ResultMetrics
    {
        public const string Input = "input", Output = "output", Content = "content", ContentAvg = "content_avg", ContentMax = "content_max";
        public const string StayAvg = "stay_avg", StayStd = "stay_std", StayMin = "stay_min", StayMax = "stay_max", StayCount = "stay_count";
        /// <summary>A queue's (<see cref="ItemsQueue"/>) 90th and 95th percentiles of the stay — its wait, zero waits
        /// included (only queues keep their stay times).</summary>
        public const string StayP90 = "stay_p90", StayP95 = "stay_p95";
        /// <summary>A sink's time in system of the items it received after the warm-up: each one's age as it entered (now −
        /// its creation time) — mean, standard deviation, minimum, maximum, 90th and 95th percentiles; 0 before the first
        /// item, as <c>stay_*</c>. Recorded by the link layer, as the tally <c>tis = age</c> on the sink would be.</summary>
        public const string TisAvg = "tis_avg", TisStd = "tis_std", TisMin = "tis_min", TisMax = "tis_max", TisP90 = "tis_p90",
                            TisP95 = "tis_p95";
        public const string Utilization = "utilization", Stops = "stops", Tasks = "tasks", Members = "members", Served = "served";
        public const string RequestWaitAvg = "request_wait_avg", RequestWaitStd = "request_wait_std", RequestsWaitingAvg = "requests_waiting_avg";
        public const string Pushed = "pushed", Pulled = "pulled", WaitAvg = "wait_avg", WaitStd = "wait_std", PendingPullsAvg = "pending_pulls_avg";
        /// <summary>A downtime's time stopped (<c>downtime_total</c>: the time its targets actually stood, each stop from
        /// when it took effect — an AfterCurrent stop once the work in hand is done) and its stop time as scheduled
        /// (<c>downtime_scheduled</c>: each stop's planned length from when it was due); equal for Immediate stops.</summary>
        public const string DowntimeTotal = "downtime_total", DowntimeScheduled = "downtime_scheduled";
        public const string Waits = "waits", WaitTotal = "wait_total", DeadlocksResolved = "deadlocks_resolved";
        /// <summary>Traffic on a network that reserves its nodes: times a vehicle drove past idle vehicles standing on a node
        /// of its route (the node went over its capacity for it).</summary>
        public const string IdlePasses = "idle_passes";
        /// <summary>Traffic on a network that reserves its nodes: entries a vehicle of a team that avoids deadlocks made
        /// without a certificate (0 = no deadlock could form among such teams; see <c>TrafficControl</c>).</summary>
        public const string UncertifiedEntries = "uncertified_entries";
        /// <summary>Traffic: the longest a vehicle waited for a track or a node, a
        /// wait under way at the end included — a floor that stops making progress shows here.</summary>
        public const string WaitMax = "wait_max";
        /// <summary>A track of the network (the <c>segments</c> table): vehicles that entered it and the time-weighted mean
        /// of the vehicles on it (its waits are <c>waits</c> / <c>wait_total</c>).</summary>
        public const string Traversals = "traversals", OccupancyAvg = "occupancy_avg";
        /// <summary>A footfall cell of a walk grid (the <c>footfall</c> table, per walker): the walks that crossed it (its
        /// mean number of walkers is <c>occupancy_avg</c>).</summary>
        public const string Passes = "passes";
        /// <summary>Preemption (only for teams some use of which has a preemption mode): a resource's tasks taken by
        /// requests of higher priority (<c>preemptions</c>) and interrupted in all (<c>interruptions</c>: also by its own
        /// Immediate stop); a team's sums; a station's interruptions of its jobs and the time its jobs' processes stood
        /// paused for them (total — a pause still open counted up to the capture, as <c>downtime_total</c> — and the total
        /// per interruption counted).</summary>
        public const string Preemptions = "preemptions", Interruptions = "interruptions",
                            InterruptedTime = "interrupted_time", InterruptedTimeAvg = "interrupted_time_avg";
        /// <summary>Repair crews (only for downtimes with a repair crew): repairs completed, crews arrived (repairs
        /// started), the mean wait for the crew over the crews arrived (stop start → crew there, its travel included; the
        /// element's WAITING_FOR_REPAIR) and the mean repair time over the repairs completed (crew there → end of the
        /// repair). Each mean's count is its weight when a downtime's targets are pooled.</summary>
        public const string Repairs = "repairs", RepairWaits = "repair_waits", RepairWaitAvg = "repair_wait_avg", RepairTimeAvg = "repair_time_avg";
        /// <summary>A station's setups (<see cref="StationSetup"/>; only for stations with a setup rule): setups completed, their
        /// sampled durations summed and the mean. The time the station spent setting up — waiting for its crew aside, stops
        /// excluded — is <c>state:SETUP</c>.</summary>
        public const string Setups = "setups", SetupTime = "setup_time", SetupTimeAvg = "setup_time_avg";
        /// <summary>Max-wait timers (only for elements with a wait limit): the timeouts of its waits, in all and per
        /// kind of wait limited (<c>timeouts:resource</c>, <c>timeouts:queue</c>, <c>timeouts:list_pull</c>), whatever the
        /// action.</summary>
        public const string Timeouts = "timeouts";
        /// <summary>The timeouts of one kind of wait: <c>timeouts:queue</c>.</summary>
        public static string TimeoutsOf(WaitKind kind) => Timeouts + ":" + WaitLimit.KindName(kind);
        /// <summary>A source's arrivals dropped while it was stopped (<see cref="SourceStopPolicy.Lose"/>; only for such
        /// sources).</summary>
        public const string LostArrivals = "lost_arrivals";
        /// <summary>Time of the last entry / exit of an element (a sink's last entry = its makespan; absent if none).</summary>
        public const string LastEntry = "last_entry", LastExit = "last_exit";
        /// <summary>A reaction's firings, and the signals its condition turned down.</summary>
        public const string Fired = "fired", NotMet = "not_met";
        /// <summary>A reaction with a Wait For Signal: firings still waiting at the end, and waits that ran out of time.</summary>
        public const string Waiting = "waiting", TimedOut = "timed_out";
        /// <summary>Separator (<see cref="IElementMetrics"/>): pieces released, containers emptied (Unpack) or
        /// copies made (Split); a line-side unpacker also the pieces held over time (the line-side stock, carriers not
        /// counted) — time-weighted mean, minimum and maximum after the warm-up.</summary>
        public const string Released = "released", CarriersEmptied = "carriers_emptied", SplitCopies = "split_copies";
        public const string PiecesAvg = "pieces_avg", PiecesMin = "pieces_min", PiecesMax = "pieces_max";
        /// <summary>Pick face / base-stock replenisher (<see cref="PickFace"/>, <see cref="BaseStockReplenisher"/>): a
        /// face's pieces taken, stock-outs (episodes without a piece) and unit loads received / ordered (its emptied loads are
        /// <c>carriers_emptied</c>); a replenisher's trucks ordered, arrived and fully unloaded, unit loads released, realised
        /// lead time (order → arrival: mean, max), unloading time (arrival → last load handed over: mean), loads consumed
        /// (observed) and consumed but not yet ordered at the end (backlog). The lead time reuses the Agenda's
        /// <c>lead_time_avg</c> / <c>lead_time_max</c>.</summary>
        public const string Pieces = "pieces", StockOuts = "stockouts";
        public const string LoadsReceived = "loads_received", LoadsOrdered = "loads_ordered", LoadsReleased = "loads_released";
        public const string TrucksOrdered = "trucks_ordered", TrucksReceived = "trucks_received", TrucksUnloaded = "trucks_unloaded";
        public const string UnloadTimeAvg = "unload_time_avg", Consumed = "consumed", Backlog = "backlog";
        /// <summary>Milk run (<see cref="SimuLean.Resources.MilkRun"/>): tours (total and <c>tours:TYPE</c>), tour time
        /// (mean, max: assignment → empties unloaded), the four stages (mean: at the depot until departure incl. waiting,
        /// outbound incl. deliveries and empties pick-up, return, unloading empties), waiting for the departure rule (mean,
        /// total), carriers delivered (total and <c>delivered:FLOW</c>), empties returned.</summary>
        public const string Tours = "tours", TourTimeAvg = "tour_time_avg", TourTimeMax = "tour_time_max";
        public const string StageDepotAvg = "stage_depot_avg", StageOutboundAvg = "stage_outbound_avg", StageReturnAvg = "stage_return_avg",
                            StageEmptiesAvg = "stage_empties_avg";
        public const string DepartureWaitAvg = "departure_wait_avg", DepartureWaitTotal = "departure_wait_total";
        public const string Delivered = "delivered", EmptiesReturned = "empties_returned";
        /// <summary>Fleet distances (a member of a spatial team, from its own counters: <c>TaskExecutor.DistanceLoaded</c>…;
        /// its team's sums): the distance travelled (<c>distance</c>), loaded and empty (walks home and
        /// to parking included), and the empty moves — moves that ended since the warm-up. Only for spatial members.</summary>
        public const string Distance = "distance", DistanceLoaded = "distance_loaded", DistanceEmpty = "distance_empty", EmptyTrips = "empty_trips";
        /// <summary>Re-routes round a closed level crossing: a member's and its team's sum (only for a team that re-routes).</summary>
        public const string Reroutes = "reroutes";
        /// <summary>A team's planner: the plans asked for, and the tasks given outside its plan (waiting for longer than the
        /// longest wait, no plan at that tick, a request that takes a busy member) — many of these, and the result is not the
        /// planner's. Only for a team with a planner.</summary>
        public const string Plans = "plans", ServedOutsidePlan = "served_outside_plan";
        /// <summary>Of the same team: tasks a plan gave to another member than the plan before; tasks of a plan that were over, or
        /// in somebody's hands, when it took effect (only a plan that takes time has them); and the mean difference between when a
        /// task given by the plan was expected to end and when it did.</summary>
        public const string PlanChanges = "plan_changes", PlanDropped = "plan_dropped", PredictionErrorAvg = "prediction_error_avg";
        /// <summary>Work with a due time (a team some use of which gives one): what ended, what ended late, and by how much, on
        /// average over all of it (0 for work on time) and at most.</summary>
        public const string DueDone = "due_done", LateDone = "late_done", TardinessAvg = "tardiness_avg", TardinessMax = "tardiness_max";
        /// <summary>Work asked for with a due time that is past and has not ended: not in the four before, which count what ended.</summary>
        public const string LateOpen = "late_open";
        /// <summary>The trips of a team with a capacity: how many ended (<c>rounds</c>), the loads in each, the most carried in it over
        /// the capacity, and the time from when it was given until its last delivery, on average.</summary>
        public const string Rounds = "rounds", RoundLoadsAvg = "round_loads_avg", RoundFillAvg = "round_fill_avg", RoundTimeAvg = "round_time_avg";
        /// <summary>Moves sent on to a riding element's new place: a member's and its team's sum (only for a team that follows
        /// riding elements).</summary>
        public const string Retargets = "retargets";
        /// <summary>Energy (a member of a team with an <c>energy</c> group, from its own <c>Battery</c>; its team's): the
        /// time-weighted mean and the lowest charge (fractions of the capacity), the charges begun and the energy used
        /// (driving, idle and busy; energy units), since the warm-up. A team: the mean of its members' <c>charge_avg</c>,
        /// the members charging at once on average (<c>charging_avg</c>: the sum of their <c>state:CHARGING</c> shares,
        /// from their state trackers) and the charges in all.</summary>
        public const string ChargeAvg = "charge_avg", ChargeMin = "charge_min", Charges = "charges", EnergyUsed = "energy_used",
                            ChargingAvg = "charging_avg";
        /// <summary>Paced line / call-off point (<see cref="IElementMetrics"/>): line indexes, empty pitches that entered
        /// the line, time the line was STARVED, line stops caused by a station (episodes) and their time, parts fitted and
        /// fitted with a mismatching match / reference label, call-off orders emitted. (<c>line_stops</c> is not
        /// <c>stops</c>: that one counts the element's own downtime stops.)</summary>
        public const string IndexCount = "index_count", EmptyPitches = "empty_pitches", StarvedTime = "starved_time";
        public const string LineStops = "line_stops", LineStopTime = "line_stop_time", Fitted = "fitted", Mismatches = "mismatches";
        public const string CallOffs = "call_offs";
        /// <summary>Paced line with station work (<c>stations[i].workTime</c>): indexes held back by unfinished work
        /// (episodes) and the time they were held.</summary>
        public const string WorkStops = "work_stops", WorkStopTime = "work_stop_time";
        /// <summary>Storage system (<see cref="SimuLean.Storage.StorageSystem"/>): blockers re-homed to reach a load (the
        /// rehandles; per move: over the element's <c>output</c>).</summary>
        public const string Relocations = "relocations";
        /// <summary>Storage system: loads placed in a lane (stored at once, put away by the team or brought to their lane),
        /// loads retrieved (at the end of their retrieval move), and the occupancy — the time-weighted content over the total
        /// lane capacity (its <c>content_avg</c> / capacity). From the warm-up.</summary>
        public const string Putaways = "putaways", Retrievals = "retrievals", Occupancy = "occupancy";
        /// <summary>A storage system's own counters besides <see cref="Relocations"/> (kept out of the reference baselines:
        /// <c>storagepickingtests</c> checks them).</summary>
        public static readonly IReadOnlyList<string> StorageCounters = new[] { Putaways, Retrievals, Occupancy };
        /// <summary>Storage system with a work sequence (only then reported): its steps done since the warm-up — retrieves and
        /// stores (<c>moves</c>; a quay crane's container moves), stores whose member came straight from a retrieve
        /// (<c>dual_cycles</c>: a discharge and a load in one crane cycle), relocates (<c>hatch_moves</c>: hatch covers) — and
        /// the time from the run's start to the end of its last step (<c>ship_turn</c>; NaN until every step is done).</summary>
        public const string Moves = "moves", DualCycles = "dual_cycles", HatchMoves = "hatch_moves", ShipTurn = "ship_turn";
        /// <summary>See <see cref="Moves"/>.</summary>
        public static readonly IReadOnlyList<string> WorkSequence = new[] { Moves, DualCycles, HatchMoves, ShipTurn };
        /// <summary>Picking station from source containers (<c>sourceContainers</c>; only then reported): pieces picked into
        /// order containers, order lines completed, source containers presented at the station and turns to a line's face; the
        /// lines completed per presentation (<c>pick_lines / source_containers</c>, 0 with none presented).</summary>
        public const string Picks = "picks", PickLines = "pick_lines", SourceContainers = "source_containers", FaceTurns = "face_turns",
                            LinesPerPresentation = "lines_per_presentation";
        /// <summary>Resequencing bank (<see cref="ResequencingBuffer"/>): items released in the planned sequence (the expected
        /// number) and out of it (late, or given up on), the share in sequence, the blocks of one group value released one
        /// after another and the items per block.</summary>
        public const string ReleasedInSequence = "released_in_sequence", OutOfSequence = "out_of_sequence",
                            SequenceAdherence = "sequence_adherence", GroupRuns = "group_runs", GroupRunAvg = "group_run_avg";
        /// <summary>A resequencing bank's items that took one lane (lanes from 0): <c>lane_entries:0</c>. Kept out of the
        /// reference baselines (counts the bank's input already pins; <c>sequencingtests</c> checks them).</summary>
        public const string LaneEntriesPrefix = "lane_entries:";
        /// <summary>See <see cref="LaneEntriesPrefix"/>.</summary>
        public static string LaneEntries(int lane) => LaneEntriesPrefix + lane.ToString(System.Globalization.CultureInfo.InvariantCulture);
        /// <summary>Sequencing station (<see cref="SequencingStation"/>): carriers completed, pieces placed
        /// (<c>pieces</c>), empty slots, stock-out waits (<c>stockouts</c>, total time), order wait (call-off → placed: mean,
        /// max), lot wait (oldest order → carrier start: mean), orders waiting (time-weighted mean).</summary>
        public const string Carriers = "carriers", Gaps = "gaps", StockOutTime = "stockout_time";
        public const string OrderWaitAvg = "order_wait_avg", OrderWaitMax = "order_wait_max", LotWaitAvg = "lot_wait_avg", OrdersWaitingAvg = "orders_waiting_avg";
        /// <summary>Erection dock (<see cref="SimuLean.Naval.ErectionDock"/>): blocks erected and their weight, both of every hull
        /// (over time, the erection curve), the hulls they make (1 = a whole one; only with a known number of blocks); and
        /// <c>starved_time</c>, a begun hull waiting for its next block.</summary>
        public const string BlocksErected = "blocks_erected", SteelErected = "steel_erected", HullsErected = "hulls_erected";
        /// <summary>Tours of one tour type: <c>tours:A</c>.</summary>
        public static string ToursOf(string tourType) => Tours + ":" + tourType;
        /// <summary>Carriers delivered by one flow: <c>delivered:F1</c>.</summary>
        public static string DeliveredBy(string flow) => Delivered + ":" + flow;

        // element types whose items only pass (they hold or count them, they do not work on them): their utilisation and
        // time per state say nothing (a sink is "processing" its whole run) — summaries and charts leave them out
        private static readonly HashSet<string> FlowOnlyTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "InterArrivalSource", "ScheduleSource", "RateTableSource", "ReleaseSource", "Sink", "ItemsQueue", "LengthLimitedQueue",
            "Delay", "Agenda", "StorageSystem",
        };

        /// <summary>True for an element type that only holds or counts its items (sources, queues, sinks, delays, agendas,
        /// storage): no utilisation or time per state to show.</summary>
        public static bool IsFlowOnly(string elementType) => elementType != null && FlowOnlyTypes.Contains(elementType);

        /// <summary>What an answer or an export says of a time unit that was not kept with the result.</summary>
        internal const string UnknownTimeUnit = "unknown";

        /// <summary>A short name of a time unit given in seconds ("s", "min", "h", "d", else "× n s"; NaN: <see cref="UnknownTimeUnit"/>).</summary>
        public static string TimeUnitName(double secondsPerUnit)
        {
            if (double.IsNaN(secondsPerUnit)) return UnknownTimeUnit;
            if (Math.Abs(secondsPerUnit - 1) < 1e-9) return "s";
            if (Math.Abs(secondsPerUnit - 60) < 1e-9) return "min";
            if (Math.Abs(secondsPerUnit - 3600) < 1e-9) return "h";
            if (Math.Abs(secondsPerUnit - 86400) < 1e-9) return "d";
            return "× " + secondsPerUnit.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " s";
        }

        /// <summary>An element's utilisation, the one definition (results and views): the mean slot utilisation of a
        /// Multi-Server, Combiner or Erection Dock, the share of its time a member of a team works for tasks, else the PROCESSING share.</summary>
        public static double UtilizationOf(Element e)
            => e is MultiServer ms ? ms.GetUtilization() : e is Combiner cb ? cb.GetUtilization() : e is ItemsQueue q ? q.GetUtilization()
             : e is SimuLean.Naval.ErectionDock dk ? dk.GetUtilization() : e is SimuLean.Resources.Resource r ? r.Utilization : e.GetStateRatio(ElementState.PROCESSING);
        /// <summary>The model: end of the statistics, makespan (the last entry into a sink), deadlock flag (0 / 1)
        /// and time, time the model became empty, end condition met (0 / 1).</summary>
        public const string EndTime = "end_time", Makespan = "makespan", Deadlocked = "deadlocked", DeadlockTime = "deadlock_time",
                            Stalled = "stalled", StallTime = "stall_time", EmptyTime = "empty_time", FinishTime = "finish_time",
                            Stopped = "stopped";
        /// <summary>The time the end condition "stop when no progress for T" ended the run (absent = it did not).</summary>
        public const string NoProgressTime = "no_progress_time";

        /// <summary>Prefix of a model KPI (<see cref="ModelKpis"/>): <c>model.kpi:oee</c>.</summary>
        public const string KpiPrefix = "kpi:";
        public static string Kpi(string name) => KpiPrefix + name;
        /// <summary>Prefix of the share of time in a state: <c>state:PROCESSING</c>.</summary>
        public const string StatePrefix = "state:";
        /// <summary>Prefix of a list field statistic: <c>field:weight:push_avg</c>.</summary>
        public const string FieldPrefix = "field:";
        /// <summary>Prefix of an item statistic of an element: <c>tally:time_in_system:p90</c>, split by a label
        /// <c>tally:time_in_system[priority]:mean</c>.</summary>
        public const string TallyPrefix = "tally:";
        /// <summary>Prefix of an element's user property read at the end of the run: <c>Rush Queue.property:late</c>.
        /// Read from the run model, not stored in the results.</summary>
        public const string PropertyPrefix = "property:";
        public static bool IsProperty(string metric) => metric != null && metric.StartsWith(PropertyPrefix, StringComparison.Ordinal);
        /// <summary>The statistics of a tally.</summary>
        public const string TallyMean = "mean", TallyStd = "std", TallyMin = "min", TallyMax = "max", TallyP50 = "p50", TallyP90 = "p90", TallyP95 = "p95",
                            TallyCount = "count";
        /// <summary>Utilisation over the time the element was on shift: the utilisation divided by the share of
        /// time not OFF_SHIFT; only for elements with a shift.</summary>
        public const string UtilizationOnShift = "utilization_onshift";
        /// <summary>An agenda's statistics: slots whose time came, booked among them, reserved ones nobody
        /// took, no-shows, booking → appointment of the patients seen (all and priority), time to the first free slot now.</summary>
        public const string SlotsOffered = "slots_offered", SlotsBooked = "slots_booked", SlotsReservedUnused = "slots_reserved_unused",
                            NoShows = "no_shows", LeadTimeAvg = "lead_time_avg", LeadTimeP90 = "lead_time_p90", LeadTimeMax = "lead_time_max",
                            LeadTimePriorityAvg = "lead_time_priority_avg", BookingHorizon = "booking_horizon",
                            Cancellations = "cancellations", Overbooked = "overbooked";

        public static string State(string state) => StatePrefix + state;
        public static string Field(string field, string statistic) => FieldPrefix + field + ":" + statistic;
        public static bool IsState(string metric) => metric != null && metric.StartsWith(StatePrefix, StringComparison.Ordinal);
        public static bool IsField(string metric) => metric != null && metric.StartsWith(FieldPrefix, StringComparison.Ordinal);
        /// <summary>Prefix of a traffic zone's statistic (the traffic object's): <c>zone:Loop1:occupancy_avg</c>.</summary>
        public const string ZonePrefix = "zone:";
        /// <summary>A traffic zone's statistics: vehicles that entered, waits at its edge, the time waited, the time-weighted
        /// mean and the most vehicles in it at once.</summary>
        public static readonly IReadOnlyList<string> ZoneStatistics = new[] { "entries", "waits", "wait_total", "occupancy_avg", "occupancy_max" };
        public static string Zone(string zone, string statistic) => ZonePrefix + zone + ":" + statistic;
        public static bool IsZone(string metric) => metric != null && metric.StartsWith(ZonePrefix, StringComparison.Ordinal);
        public static string Tally(string tally, string statistic, string split = null)
            => TallyPrefix + tally + (split != null ? "[" + split + "]" : "") + ":" + statistic;
        public static bool IsTally(string metric) => metric != null && metric.StartsWith(TallyPrefix, StringComparison.Ordinal);
        /// <summary>A tally's (or a split value's) <c>count</c>: a run where it got no value counted none (0), as a study metric reads it.</summary>
        public static bool IsTallyCount(string metric) => IsTally(metric) && metric.EndsWith(":" + TallyCount, StringComparison.Ordinal);

        public static readonly IReadOnlyList<string> Model = new[] { EndTime, Makespan, Deadlocked, DeadlockTime, Stalled, StallTime, EmptyTime, FinishTime, Stopped, NoProgressTime };
        public static readonly IReadOnlyList<string> Element = new[]
            { Input, Output, Content, ContentAvg, ContentMax, StayAvg, StayStd, StayMin, StayMax, StayCount, Utilization, Stops, LastEntry, LastExit };
        public static readonly IReadOnlyList<string> Resource = new[] { Utilization, Tasks };
        public static readonly IReadOnlyList<string> Team = new[]
            { Members, Utilization, Served, Tasks, RequestWaitAvg, RequestWaitStd, RequestsWaitingAvg };
        public static readonly IReadOnlyList<string> List = new[]
            { Pushed, Pulled, Content, ContentAvg, ContentMax, WaitAvg, WaitStd, PendingPullsAvg };
        public static readonly IReadOnlyList<string> Downtime = new[] { Stops, DowntimeTotal, DowntimeScheduled };
        public static readonly IReadOnlyList<string> Traffic = new[] { Waits, WaitTotal, DeadlocksResolved, WaitMax };
        public static readonly IReadOnlyList<string> Reaction = new[] { Fired, NotMet, Waiting, TimedOut };
        /// <summary>A queue's stay percentiles (<see cref="StayP90"/>, <see cref="StayP95"/>).</summary>
        public static readonly IReadOnlyList<string> QueueStay = new[] { StayP90, StayP95 };
        /// <summary>A sink's time in system (<see cref="TisAvg"/>…).</summary>
        public static readonly IReadOnlyList<string> TimeInSystem = new[] { TisAvg, TisStd, TisMin, TisMax, TisP90, TisP95 };
        /// <summary>Repair crews: a downtime's, per target.</summary>
        public static readonly IReadOnlyList<string> Repair = new[] { Repairs, RepairWaits, RepairWaitAvg, RepairTimeAvg };
        /// <summary>Preemption: a team's / a resource's (preemptions, interruptions) and a station's (interruptions and
        /// the time its jobs stood paused).</summary>
        public static readonly IReadOnlyList<string> Preemption = new[] { Preemptions, Interruptions, InterruptedTime, InterruptedTimeAvg };
        /// <summary>Fleet distances: a spatial member's and its team's sums.</summary>
        public static readonly IReadOnlyList<string> Fleet = new[] { Distance, DistanceLoaded, DistanceEmpty, EmptyTrips };
        /// <summary>Re-routing round closed crossings: a member's and its team's (a team with <c>rerouteAtCrossings</c>).</summary>
        public static readonly IReadOnlyList<string> Rerouting = new[] { Reroutes };
        /// <summary>Following riding elements: a member's and its team's (a team with <c>followRiders</c>).</summary>
        public static readonly IReadOnlyList<string> Following = new[] { Retargets };
        /// <summary>The planner's: a team's (a team with a <c>planner</c>).</summary>
        public static readonly IReadOnlyList<string> Planning = new[] { Plans, ServedOutsidePlan, PlanChanges, PlanDropped, PredictionErrorAvg };
        /// <summary>Work with a due time: a team's (some use of it with a <c>dueTime</c>).</summary>
        public static readonly IReadOnlyList<string> Lateness = new[] { DueDone, LateDone, TardinessAvg, TardinessMax, LateOpen };
        /// <summary>Its trips: a team's (a team with a <c>capacity</c>).</summary>
        public static readonly IReadOnlyList<string> RoundStatistics = new[] { Rounds, RoundLoadsAvg, RoundFillAvg, RoundTimeAvg };
        /// <summary>Energy: a member's (of a team with an <c>energy</c> group).</summary>
        public static readonly IReadOnlyList<string> Energy = new[] { ChargeAvg, ChargeMin, Charges, EnergyUsed };
        /// <summary>Energy: a team's.</summary>
        public static readonly IReadOnlyList<string> TeamEnergy = new[] { ChargeAvg, ChargingAvg, Charges };
        /// <summary>Setups (a station with a setup rule).</summary>
        public static readonly IReadOnlyList<string> Setup = new[] { Setups, SetupTime, SetupTimeAvg };
        /// <summary>Max-wait timeouts (an element with a wait limit): in all, and per kind.</summary>
        public static readonly IReadOnlyList<string> Timeout = new[]
            { Timeouts, TimeoutsOf(WaitKind.Resource), TimeoutsOf(WaitKind.Queue), TimeoutsOf(WaitKind.ListPull) };
        /// <summary>The statistics of a tally (<see cref="Tally"/>).</summary>
        public static readonly IReadOnlyList<string> TallyStatistics = new[] { TallyMean, TallyStd, TallyMin, TallyMax, TallyP50, TallyP90, TallyP95, TallyCount };

        /// <summary>The fixed statistics of a scope (states and fields come on top, by prefix).</summary>
        public static IReadOnlyList<string> Of(ResultScope scope)
        {
            switch (scope)
            {
                case ResultScope.Model: return Model;
                case ResultScope.Element: return Element;
                case ResultScope.Resource: return Resource;
                case ResultScope.Team: return Team;
                case ResultScope.List: return List;
                case ResultScope.Downtime: return Downtime;
                case ResultScope.Reaction: return Reaction;
                case ResultScope.Traffic: return Traffic;
                default: return Array.Empty<string>();
            }
        }
    }

    /// <summary>The statistics of one thing of the model (an element, a server slot, a resource, a team, a list…).</summary>
    public sealed class ResultObject
    {
        private readonly List<KeyValuePair<string, double>> metrics = new List<KeyValuePair<string, double>>();
        private readonly Dictionary<string, int> index = new Dictionary<string, int>(StringComparer.Ordinal);

        public ResultScope Scope { get; }
        /// <summary>Config id (elements, teams, lists, downtimes); the name otherwise.</summary>
        public string Id { get; }
        public string Name { get; }
        /// <summary>Engine type (elements) or kind; may be empty.</summary>
        public string Type { get; }
        /// <summary>What it belongs to: the team of a resource, the server of a slot, the target of a downtime.</summary>
        public string Group { get; }

        public ResultObject(ResultScope scope, string id, string name, string type = "", string group = "")
        {
            Scope = scope; Id = id ?? name; Name = name ?? id; Type = type ?? ""; Group = group ?? "";
        }

        /// <summary>The statistics in a fixed order (the scope's statistics, then states / fields).</summary>
        public IReadOnlyList<KeyValuePair<string, double>> Metrics => metrics;

        public bool TryGet(string metric, out double value)
        {
            if (metric != null && index.TryGetValue(metric, out int i)) { value = metrics[i].Value; return true; }
            value = 0; return false;
        }

        public double this[string metric] => TryGet(metric, out double v) ? v : throw new KeyNotFoundException($"{Scope} '{Name}' has no statistic '{metric}'.");

        public void Set(string metric, double value)
        {
            if (index.TryGetValue(metric, out int i)) metrics[i] = new KeyValuePair<string, double>(metric, value);
            else { index[metric] = metrics.Count; metrics.Add(new KeyValuePair<string, double>(metric, value)); }
        }
    }

    /// <summary>An element's raw samples (every stay time, entry time and exit time) when it recorded them
    /// (<see cref="Statistics.ElementStatsCollector.RecordSamples"/>): what the Fit tab fits.</summary>
    public sealed class ElementSamples
    {
        public List<double> StayTimes { get; }
        public List<double> EntryTimes { get; }
        public List<double> ExitTimes { get; }

        public ElementSamples(IEnumerable<double> stay, IEnumerable<double> entries, IEnumerable<double> exits)
        {
            StayTimes = new List<double>(stay); EntryTimes = new List<double>(entries); ExitTimes = new List<double>(exits);
        }
    }

    /// <summary>What the run was: model, seed, horizon, warm-up.</summary>
    public sealed class RunInfo
    {
        public string Model { get; set; } = "";
        public int Seed { get; set; }
        /// <summary>The random generator that made the run's draws (<see cref="Stochastics.Streams.DefaultRandomEngine.Algorithm"/>):
        /// the seed reproduces the run only with it. Empty in results stored before it was recorded, made with .NET's
        /// <c>System.Random</c>.</summary>
        public string Generator { get; set; } = "";
        /// <summary>Simulated time at the end of the run.</summary>
        public double EndTime { get; set; }
        /// <summary>Statistics were reset at this time (0 = no warm-up).</summary>
        public double WarmupTime { get; set; }
        /// <summary>The model's warm-up when the capture is taken before it ends (the statistics not reset yet: a live view
        /// shows "warming up" instead of their values); 0 otherwise. Presentation only: no metric reads it.</summary>
        public double WarmupPending { get; set; }
        /// <summary>True while the run has not reached its warm-up's end (<see cref="WarmupPending"/>).</summary>
        public bool WarmingUp => WarmupPending > EndTime;
        /// <summary>Seconds per model time unit (the calendar's; 1 = seconds): the unit of every time in the results. NaN = not known
        /// (a result stored before its unit was).</summary>
        public double TimeUnitSeconds { get; set; } = 1.0;
        /// <summary>Why the run ended (<see cref="RunEndReason"/>: Horizon, StopAtCount, Empty, Deadlock, Stalled, Finished, NoProgress).</summary>
        public string EndReason { get; set; } = nameof(RunEndReason.Horizon);
        /// <summary>True when the run deadlocked (<see cref="RunStatus.Deadlocked"/>); <see cref="Waiting"/> says who waited for what.</summary>
        public bool Deadlocked { get; set; }
        public List<string> Waiting { get; } = new List<string>();
        /// <summary>What the model warned about while it ran (<see cref="SimContext.ModelWarnings"/>: an unpacker given an
        /// empty carrier, a label read that the item did not have…), in order: a run outside the editor carries them back
        /// in its results, where its log is not the answer's.</summary>
        public List<RunWarning> Warnings { get; } = new List<RunWarning>();
        /// <summary>The planners that decided the work of its teams, one per team that has one: which, and what they cost.</summary>
        public List<PlannerUse> Planners { get; } = new List<PlannerUse>();
        /// <summary>Time the statistics cover (<see cref="EndTime"/> − <see cref="WarmupTime"/>).</summary>
        public double ObservedTime => Math.Max(0, EndTime - WarmupTime);
    }

    /// <summary>A warning of a run: its text, and how often it happened (<see cref="ModelWarning.Times"/>; 0 = not counted).</summary>
    public sealed class RunWarning
    {
        public string Text { get; }
        public int Times { get; }

        /// <summary>What it is about (its kind, and the team or the reaction), when it is told only at the end of the run; else
        /// empty. The same key in two runs is one cause, though the text names another vehicle or item in each.</summary>
        public string Key { get; }

        public RunWarning(string text, int times = 0, string key = "") { Text = text ?? ""; Times = times; Key = key ?? ""; }

        /// <summary>The text, and how often when it was more than once.</summary>
        public override string ToString() => Text + HowOften;

        /// <summary>What <see cref="ToString"/> adds to the text: how often, or "" when it happened once or was not counted.</summary>
        public string HowOften => Times > 1 ? $" (it happened {Times.ToString(System.Globalization.CultureInfo.InvariantCulture)} times in the run)" : "";

        /// <summary>True when an answer that lists <paramref name="told"/> already says what was <paramref name="logged"/>: the same
        /// text, or that text and how often, perhaps after the scenarios or the layout that say it (<c>Scenario 'A': …</c>).</summary>
        public static bool Says(IEnumerable<string> told, string logged)
        {
            foreach (string t in told)
            {
                if (t == null) continue;
                int often = t.LastIndexOf(" (it happened ", StringComparison.Ordinal);
                bool ofSome = t.StartsWith("Scenario", StringComparison.Ordinal) || t.StartsWith("Layout '", StringComparison.Ordinal);
                foreach (string text in often < 0 ? new[] { t } : new[] { t, t.Substring(0, often) })
                    if (text == logged || ofSome && text.EndsWith(": " + logged, StringComparison.Ordinal)) return true;
            }
            return false;
        }
    }

    /// <summary>A planner in a run: whose, which one (its own version and the hash of what it is made of, "" when not known) and the
    /// real time the run waited for its plans, which depends on the machine and is therefore no statistic.</summary>
    public sealed class PlannerUse
    {
        public string TeamId { get; }
        public string Team { get; }
        public string Planner { get; }
        public string Version { get; }
        public string SourceHash { get; }
        public double SolvingSeconds { get; }

        public PlannerUse(string teamId, string team, string planner, string version, string sourceHash, double solvingSeconds)
        {
            TeamId = teamId ?? ""; Team = team ?? ""; Planner = planner ?? ""; Version = version ?? ""; SourceHash = sourceHash ?? ""; SolvingSeconds = solvingSeconds;
        }
    }

    /// <summary>
    /// The statistics snapshot of a run: every element (and server slot), resource, team, list, downtime and
    /// the traffic of a built and run model, read once with the names of <see cref="ResultMetrics"/>. The only place the
    /// engine's statistics are read for results — the optimiser / Experimenter metrics (<c>MetricCatalog</c>), the
    /// reports and exports, the scene's headless run and the reference baselines all go through it. Engine-pure.
    /// </summary>
    public sealed class RunResults
    {
        private readonly List<ResultObject> objects = new List<ResultObject>();

        public RunInfo Info { get; } = new RunInfo();
        public IReadOnlyList<ResultObject> Objects => objects;
        /// <summary>Time series of the run, when recorded (<see cref="SeriesRecorder"/>); empty otherwise.</summary>
        public List<TimeSeries> Series { get; } = new List<TimeSeries>();
        /// <summary>The state intervals of elements and resources (the Gantt), when asked for
        /// (<see cref="Capture(HeadlessModelFactory, string, bool)"/> with <c>timeline</c>); empty otherwise.</summary>
        public List<TimelineEntry> Timeline { get; } = new List<TimelineEntry>();
        /// <summary>Where each item was and when (the job Gantt), when the run recorded its timeline with a
        /// <see cref="JobRecorder"/> attached; empty otherwise.</summary>
        public List<JobEntry> Jobs { get; } = new List<JobEntry>();
        /// <summary>The tasks of the jobs of the assembly stations (when, what each waited for, which fix the end), recorded with
        /// <see cref="Jobs"/>; empty otherwise. A table of its own, not statistics of the model's objects.</summary>
        public List<TaskEntry> Tasks { get; } = new List<TaskEntry>();
        /// <summary>The traffic of each track of the network a vehicle entered or waited for (traversals, waits, time
        /// waited, mean vehicles on it), in the order of its node ids; empty without traffic control. A table of its own,
        /// not statistics of the model's objects.</summary>
        public List<TrafficSegmentStatistics> Segments { get; } = new List<TrafficSegmentStatistics>();
        /// <summary>The walk grids' footfall: one row per grid, walker and footfall cell some walk crossed
        /// (<see cref="FootfallOf"/>), when the capture asked for it; empty without walks on a grid. A table of its own, not
        /// statistics of the model's objects.</summary>
        public List<WalkGridCellStatistics> Footfall { get; } = new List<WalkGridCellStatistics>();
        /// <summary>The raw samples of the elements that recorded them, by element name; empty otherwise.</summary>
        public Dictionary<string, ElementSamples> Samples { get; } = new Dictionary<string, ElementSamples>(StringComparer.Ordinal);
        /// <summary>What the model was doing at the capture (current states, team counts), when a live view asked for it
        /// (<see cref="Live.NowState.Capture"/>); null otherwise — never part of exports or baselines.</summary>
        public Live.NowState Now { get; set; }

        /// <summary>At most this many timeline rows per run (a longer timeline is cut at that row, with a warning).</summary>
        public const int MaxTimelineRows = 1000000;

        public IEnumerable<ResultObject> Of(ResultScope scope)
        {
            foreach (var o in objects) if (o.Scope == scope) yield return o;
        }

        /// <summary>The object of a scope by id or name (null if none).</summary>
        public ResultObject Find(ResultScope scope, string idOrName)
        {
            ResultObject byName = null;
            foreach (var o in objects)
            {
                if (o.Scope != scope) continue;
                if (o.Id == idOrName) return o;
                if (byName == null && o.Name == idOrName) byName = o;
            }
            return byName;
        }

        /// <summary>The object of a scope by id, else by name (null if none) — an error when several objects carry the name
        /// (a metric read the first of two silently).</summary>
        public ResultObject FindUnique(ResultScope scope, string idOrName)
        {
            ResultObject byName = null;
            int named = 0;
            foreach (var o in objects)
            {
                if (o.Scope != scope) continue;
                if (o.Id == idOrName) return o;
                if (o.Name == idOrName) { if (byName == null) byName = o; named++; }
            }
            if (named > 1)
                throw new ArgumentException($"{named} objects of scope {scope} are named '{idOrName}': give them different names.");
            return byName;
        }

        /// <summary>
        /// A named port's object by its path name <c>Owner.Port</c> — the owner element's name, a dot and the port's name
        /// (<see cref="IPortedElement.Ports"/>: <c>Final Assembly.seats</c>, <c>line.seats.callOff</c>, <c>face.empties</c>)
        /// — whatever the port element calls itself; null when no port has that path name. A port object's id is
        /// <c>ownerId/port</c> and its group the owner's name (<see cref="Capture"/>); its owner is found by that id, so two
        /// owners of one name keep their own ports.
        /// </summary>
        public ResultObject FindPort(string ownerDotPort)
        {
            if (string.IsNullOrEmpty(ownerDotPort) || ownerDotPort.IndexOf('.') <= 0) return null;
            foreach (var p in objects)
                if (PortOf(p, out var owner, out string port) && ownerDotPort == owner.Name + "." + port) return p;
            return null;
        }

        /// <summary>The ports of the element object <paramref name="owner"/> as path names (<c>Owner.Port</c>), in order.</summary>
        public List<string> PortNames(ResultObject owner)
        {
            var names = new List<string>();
            if (owner == null || owner.Id == null) return names;
            foreach (var p in objects)
                if (PortOf(p, out var o, out string port) && ReferenceEquals(o, owner)) names.Add(owner.Name + "." + port);
            return names;
        }

        // a port object (element scope, a group, id ownerId/port) with its owner's object, found by the id's prefix
        private bool PortOf(ResultObject p, out ResultObject owner, out string port)
        {
            owner = null; port = null;
            if (p.Scope != ResultScope.Element || string.IsNullOrEmpty(p.Group) || p.Id == null) return false;
            int slash = p.Id.LastIndexOf('/');
            if (slash <= 0 || slash == p.Id.Length - 1) return false;
            string ownerId = p.Id.Substring(0, slash);
            foreach (var o in objects)
                if (o.Scope == ResultScope.Element && o.Id == ownerId && o.Name == p.Group) { owner = o; port = p.Id.Substring(slash + 1); return true; }
            return false;
        }

        public ResultObject Add(ResultObject o) { objects.Add(o); return o; }

        /// <summary>The statistics present in a scope, in column order: the scope's statistics (<see cref="ResultMetrics.Of"/>)
        /// then the states / fields seen, sorted.</summary>
        public static List<string> Columns(IEnumerable<ResultObject> objects, ResultScope scope)
        {
            var names = new List<string>();
            foreach (var o in objects) foreach (var m in o.Metrics) names.Add(m.Key);
            return Order(names, scope);
        }

        /// <summary>Statistic names in column order (see <see cref="Columns"/>), each once.</summary>
        public static List<string> Order(IEnumerable<string> metrics, ResultScope scope)
        {
            var seen = new HashSet<string>(metrics, StringComparer.Ordinal);
            var columns = new List<string>();
            foreach (string m in ResultMetrics.Of(scope)) if (seen.Remove(m)) columns.Add(m);
            var rest = new List<string>(seen);
            rest.Sort(StringComparer.Ordinal);
            columns.AddRange(rest);
            return columns;
        }

        /// <summary>One scope as a wide table: <c>name, type, group</c> and a column per statistic (empty = not measured).</summary>
        public ResultTable ToTable(ResultScope scope)
        {
            var list = new List<ResultObject>(Of(scope));
            var columns = Columns(list, scope);
            var head = new List<string> { "name", "type", "group" };
            head.AddRange(columns);
            var table = new ResultTable(scope.ToString().ToLowerInvariant(), head.ToArray());
            foreach (var o in list)
            {
                var row = new List<object> { o.Name, o.Type, o.Group };
                foreach (string c in columns) row.Add(o.TryGet(c, out double v) ? (object)v : "");
                table.Add(row.ToArray());
            }
            return table;
        }

        /// <summary>The canonical long table: one row per statistic — <c>scope, name, type, group, metric, value</c>.</summary>
        public ResultTable ToLongTable()
        {
            var table = new ResultTable("results", "scope", "name", "type", "group", "metric", "value");
            foreach (var o in objects)
                foreach (var m in o.Metrics)
                    table.Add(o.Scope.ToString().ToLowerInvariant(), o.Name, o.Type, o.Group, m.Key, m.Value);
            return table;
        }

        /// <summary>The time series as a long table: <c>scope, name, metric, time, value</c> (time = end of the interval).</summary>
        public ResultTable ToSeriesTable()
        {
            var table = new ResultTable("series", "scope", "name", "metric", "time", "value");
            foreach (var ts in Series)
                for (int i = 0; i < ts.Times.Count; i++)
                    table.Add(ts.Scope.ToString().ToLowerInvariant(), ts.Name, ts.Metric, ts.Times[i], ts.Values[i]);
            return table;
        }

        /// <summary>The tracks' traffic as a table: <c>from, to, capacity, traversals, waits, wait_total, occupancy_avg</c>.</summary>
        public ResultTable ToSegmentsTable()
        {
            var table = new ResultTable("segments", "from", "to", "capacity", ResultMetrics.Traversals, ResultMetrics.Waits,
                                        ResultMetrics.WaitTotal, ResultMetrics.OccupancyAvg);
            foreach (var s in Segments) table.Add(s.From, s.To, s.Capacity, s.Traversals, s.Waits, s.WaitTotal, s.OccupancyAvg);
            return table;
        }

        /// <summary>
        /// The id of every resource of <paramref name="model"/> in the results, the timeline and the time series (one place):
        /// its name, or "team/member" when two members of different teams share a name (the
        /// time series used the bare name and merged them), with its team.
        /// </summary>
        public static Dictionary<TaskExecutor, (string id, string team)> ResourceIds(HeadlessModelFactory model)
        {
            var teamOf = new Dictionary<TaskExecutor, string>();
            foreach (var kv in model.Teams) foreach (var m in kv.Value.Members) teamOf[m] = kv.Value.Name ?? kv.Key;
            var nameCount = new Dictionary<string, int>();
            foreach (var ex in model.Executors) nameCount[ex.Name] = nameCount.TryGetValue(ex.Name, out int n) ? n + 1 : 1;
            var ids = new Dictionary<TaskExecutor, (string, string)>();
            foreach (var ex in model.Executors)
            {
                string team = teamOf.TryGetValue(ex, out string t) ? t : "";
                ids[ex] = (nameCount[ex.Name] > 1 ? team + "/" + ex.Name : ex.Name, team);
            }
            return ids;
        }

        /// <summary>Reads the statistics of <paramref name="model"/> at its clock's current time; with
        /// <paramref name="timeline"/> also every state interval (<see cref="Timeline"/>); with <paramref name="footfall"/>
        /// the walk grids' footfall (<see cref="Footfall"/>). Both are a run's detail, asked for by the capture that ends a
        /// run somebody looks at: a live view refreshed often and a study's plain evaluations read the statistics only.</summary>
        public static RunResults Capture(HeadlessModelFactory model, string modelName = null, bool timeline = false, bool footfall = false)
        {
            var r = CaptureStatistics(model, modelName);
            if (timeline) AddTimeline(model, r);
            if (footfall) r.Footfall.AddRange(FootfallOf(model));
            return r;
        }

        /// <summary>The statistics now and only <paramref name="part"/> of the timeline (null = none): what a live view that is refreshed often draws.</summary>
        public static RunResults Capture(HeadlessModelFactory model, string modelName, TimelinePart part)
        {
            var r = CaptureStatistics(model, modelName);
            if (part != null) AddTimeline(model, r, part);
            return r;
        }

        /// <summary>The walk grids' footfall as a table: <c>grid, kind, walker, x, z, center_x, center_z, cell_size, passes,
        /// occupancy_avg</c>.</summary>
        public ResultTable ToFootfallTable()
        {
            var table = new ResultTable("footfall", "grid", "kind", "walker", "x", "z", "center_x", "center_z", "cell_size",
                                        ResultMetrics.Passes, ResultMetrics.OccupancyAvg);
            foreach (var c in Footfall) table.Add(c.Grid, c.Kind, c.Walker, c.X, c.Z, c.CenterX, c.CenterZ, c.CellSize, c.Passes, c.OccupancyAvg);
            return table;
        }

        /// <summary>
        /// The footfall of <paramref name="model"/>'s walk grids now: per grid (in id order) and walker (in the order they
        /// first walked), every footfall cell some walk crossed since the start or the warm-up, from the grids' own counters
        /// (<see cref="WalkGrid.Footfall"/>). The one reader of them — the results and the run's footfall map both.
        /// Read-only.
        /// </summary>
        public static List<WalkGridCellStatistics> FootfallOf(HeadlessModelFactory model)
        {
            var rows = new List<WalkGridCellStatistics>();
            if (model?.Space == null || model.Space.Grids.Count == 0) return rows;
            double now = model.Clock != null ? model.Clock.GetSimulationTime() : 0;
            var ids = new List<string>(model.Space.Grids.Keys);
            ids.Sort(StringComparer.Ordinal);
            foreach (string id in ids)
            {
                var f = model.Space.Grids[id].Footfall;
                double observed = now - f.From;
                foreach (var w in f.Walkers)
                    for (int i = 0; i < w.Passes.Length; i++)
                    {
                        if (w.Passes[i] <= 0) continue;
                        int fx = i % f.Width, fz = i / f.Width;
                        rows.Add(new WalkGridCellStatistics
                        {
                            Grid = id, Kind = w.Kind, Walker = w.Name, X = fx, Z = fz, CenterX = f.CenterX(fx), CenterZ = f.CenterZ(fz),
                            CellSize = f.CellSize, Passes = w.Passes[i], OccupancyAvg = observed > 0 ? w.Time[i] / observed : 0,
                        });
                    }
            }
            return rows;
        }

        /// <summary>
        /// The state intervals of every element and resource from their state logs (the state trackers: the one source of
        /// the time per state), up to now; each log starts at the run's start or its warm-up. With <paramref name="part"/> only
        /// what it asks for: whole intervals that touch its window. Read-only.
        /// </summary>
        public static void AddTimeline(HeadlessModelFactory model, RunResults r, TimelinePart part = null)
        {
            part = part ?? TimelinePart.All;
            double now = model.Clock.GetSimulationTime();
            bool cut = false;
            void Of(ResultScope scope, string name, IReadOnlyList<StateLogEntry> log)
            {
                if (cut || log == null) return;
                // consecutive intervals in one state are merged (a state left and re-entered at the same instant)
                string state = null;
                double from = 0, to = 0;
                int first = 0, last = log.Count;   // the log is in time order: the interval going on at the window's start, found without reading those before it
                for (int hi = log.Count; first < hi;) { int mid = (first + hi) / 2; if ((mid + 1 < log.Count ? log[mid + 1].Time : now) <= part.From) first = mid + 1; else hi = mid; }
                while (last > first && log[last - 1].Time >= part.To) last--;
                for (int i = first; i <= last; i++)
                {
                    if (i < last)
                    {
                        double start = log[i].Time, end = i + 1 < log.Count ? log[i + 1].Time : now;
                        if (!(end > start)) continue;
                        string st = log[i].State.Name;
                        if (st == state && start <= to) { to = end; continue; }
                        if (state != null && !Emit()) return;
                        state = st; from = start; to = end;
                    }
                    else if (state != null) Emit();
                }

                bool Emit()
                {
                    if (r.Timeline.Count >= MaxTimelineRows) { cut = true; SimLog.Warning($"[SimuLean] Timeline cut at {MaxTimelineRows} rows."); return false; }
                    r.Timeline.Add(new TimelineEntry(scope, name, state, from, to));
                    return true;
                }
            }
            model.Jobs?.AddTo(r, part);
            if (!part.States) return;
            foreach (var kv in model.GetAllElements()) Of(ResultScope.Element, kv.Value.Name, kv.Value.GetStateLog());
            var ids = ResourceIds(model);
            foreach (var ex in model.Executors) Of(ResultScope.Resource, ids[ex].id, ex.GetStateLog());
        }

        private static RunResults CaptureStatistics(HeadlessModelFactory model, string modelName)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            var clock = model.Clock;
            double now = clock.GetSimulationTime();
            var r = new RunResults();
            r.Info.Model = modelName ?? "";
            r.Info.Seed = clock.Context.Seed;
            r.Info.Generator = Stochastics.Streams.DefaultRandomEngine.Algorithm;
            r.Info.EndTime = now;
            r.Info.TimeUnitSeconds = clock.Context.Calendar != null ? clock.Context.Calendar.SecondsPerUnit : 1.0;
            r.Info.WarmupTime = model.WarmupTime > 0 && model.WarmupTime <= now ? model.WarmupTime : 0;
            r.Info.WarmupPending = model.WarmupTime > now ? model.WarmupTime : 0;
            var run = clock.Context.Run;
            r.Info.EndReason = run.EndReason.ToString();
            r.Info.Deadlocked = run.Deadlocked;
            r.Info.Waiting.AddRange(run.Waiting);
            var warned = clock.Context.CountedWarnings;
            foreach (var w in warned) r.Info.Warnings.Add(new RunWarning(w.Text, w.Times));
            r.Info.Warnings.AddRange(RunEndNotes.Of(model, now));
            var modelObject = r.Add(new ResultObject(ResultScope.Model, "model", "model", "Model"));
            double makespan = double.NaN;

            foreach (var kv in model.GetAllElements())
            {
                Element e = kv.Value;
                var o = ElementObject(r, e, kv.Key, null);
                var sc = e.StatsCollector;
                // named ports (IPortedElement): each port element as an element object `owner/port`, group = owner
                if (e is IPortedElement ported)
                    foreach (var p in ported.Ports)
                        if (p.Value != null) ElementObject(r, p.Value, $"{kv.Key}/{p.Key}", e.Name);
                // makespan: the last entry into a terminal element — a sink, or a buffer / station without outputs that
                // holds the finished product; without a run monitor, the sinks
                bool terminal = model.Monitor != null ? model.Monitor.IsTerminal(e) && !(e is ScheduleSource || e is InterArrivalSource || e is RateTableSource) : e is Sink;
                if (terminal && sc != null && !double.IsNaN(sc.LastEntryTime)) makespan = double.IsNaN(makespan) ? sc.LastEntryTime : Math.Max(makespan, sc.LastEntryTime);
                // an element keeping items finishes its work after they arrive (an erection dock: the last erection)
                if (terminal && e is IKeepsItems keeps && !double.IsNaN(keeps.LastKeptTime))
                    makespan = double.IsNaN(makespan) ? keeps.LastKeptTime : Math.Max(makespan, keeps.LastKeptTime);
                if (e is SimuLean.Healthcare.Agenda agenda) AgendaStatistics(o, agenda);
                if (e is Combiner cb && cb.Capacity > 1 && cb.Assemblies != null)   // assemblies in parallel: one slot each
                    foreach (var asm in cb.Assemblies)
                    {
                        var so = r.Add(new ResultObject(ResultScope.Slot, $"{kv.Key}/slot{asm.Index}", $"{e.Name}/slot{asm.Index}", "Slot", e.Name));
                        States(so, asm.Process.GetStateSnapshot(), s => asm.Process.GetStateRatio(ElementState.Of(s)));
                    }
                if (e is SimuLean.Naval.ErectionDock dock && dock.Capacity > 1)   // erection fronts in parallel
                    foreach (var front in dock.Fronts)
                    {
                        var so = r.Add(new ResultObject(ResultScope.Slot, $"{kv.Key}/front{front.Index}", $"{e.Name}/front{front.Index}", "Slot", e.Name));
                        States(so, front.GetStateSnapshot(), s => front.GetStateRatio(ElementState.Of(s)));
                    }
                if (e is MultiServer ms)
                    foreach (var slot in ms.Slots)
                    {
                        string slotName = $"{e.Name}/slot{slot.Index}";
                        var so = r.Add(new ResultObject(ResultScope.Slot, $"{kv.Key}/slot{slot.Index}", slotName, "Slot", e.Name));
                        States(so, slot.GetStateSnapshot(), s => slot.GetStateRatio(ElementState.Of(s)));
                    }
            }

            // the model: end of the statistics, makespan (last entry into a terminal element), deadlock, empty, finished,
            // end condition
            modelObject.Set(ResultMetrics.EndTime, now);
            if (!double.IsNaN(makespan)) modelObject.Set(ResultMetrics.Makespan, makespan);
            modelObject.Set(ResultMetrics.Deadlocked, run.Deadlocked ? 1 : 0);
            if (run.Deadlocked) modelObject.Set(ResultMetrics.DeadlockTime, run.DeadlockTime);
            modelObject.Set(ResultMetrics.Stalled, run.Stalled ? 1 : 0);
            if (run.Stalled) modelObject.Set(ResultMetrics.StallTime, run.StallTime);
            if (!double.IsNaN(run.EmptyTime)) modelObject.Set(ResultMetrics.EmptyTime, run.EmptyTime);
            if (!double.IsNaN(run.FinishTime)) modelObject.Set(ResultMetrics.FinishTime, run.FinishTime);
            modelObject.Set(ResultMetrics.Stopped, clock.IsStopped ? 1 : 0);
            if (run.NoProgress) modelObject.Set(ResultMetrics.NoProgressTime, run.NoProgressTime);   // only when it ended the run
            // the model's own KPIs: arithmetic over the statistics above, in their order
            model.Kpis?.Evaluate(model.Clock.Context, (name, value) => modelObject.Set(ResultMetrics.Kpi(name), value));
            var kpiWarned = clock.Context.CountedWarnings;   // a KPI may warn itself
            for (int i = warned.Count; i < kpiWarned.Count; i++) r.Info.Warnings.Add(new RunWarning(kpiWarned[i].Text, kpiWarned[i].Times));

            var ids = ResourceIds(model);
            // a member's team by membership: the team's key is its id, which differs from its name in a scene model
            var dispatcherOf = new Dictionary<TaskExecutor, SimuLean.Resources.ResourceDispatcher>();
            foreach (var kv in model.Teams) foreach (var m in kv.Value.Members) dispatcherOf[m] = kv.Value;
            foreach (var ex in model.Executors)
            {
                var (id, team) = ids[ex];
                var o = r.Add(new ResultObject(ResultScope.Resource, id, ex.Name, "Resource", team));
                o.Set(ResultMetrics.Utilization, ex.Utilization);
                o.Set(ResultMetrics.Tasks, ex.TasksDone);
                if (dispatcherOf.TryGetValue(ex, out var exTeam) && exTeam.Preemptive)
                {
                    o.Set(ResultMetrics.Preemptions, ex.Preemptions);
                    o.Set(ResultMetrics.Interruptions, ex.Interruptions);
                }
                if (ex.Mode == SimuLean.Resources.ResourceMode.Spatial)
                {
                    // its own move counters (a member of an abstract team does not move)
                    o.Set(ResultMetrics.Distance, ex.DistanceTravelled);
                    o.Set(ResultMetrics.DistanceLoaded, ex.DistanceLoaded);
                    o.Set(ResultMetrics.DistanceEmpty, ex.DistanceEmpty);
                    o.Set(ResultMetrics.EmptyTrips, ex.EmptyTrips);
                }
                if (ex.ReroutesAtCrossings) o.Set(ResultMetrics.Reroutes, ex.Reroutes);
                if (ex.FollowRiders) o.Set(ResultMetrics.Retargets, ex.Retargets);
                if (ex.Battery != null)
                {
                    // its battery's own statistics (a team without energy: none)
                    o.Set(ResultMetrics.ChargeAvg, ex.Battery.AverageFraction);
                    o.Set(ResultMetrics.ChargeMin, ex.Battery.MinFraction);
                    o.Set(ResultMetrics.Charges, ex.Battery.Charges);
                    o.Set(ResultMetrics.EnergyUsed, ex.Battery.EnergyUsed);
                }
                if (ex.LimitedWaits.Count > 0)
                {
                    // a repair crew's max wait on this member's downtime: only with a limit
                    o.Set(ResultMetrics.Timeouts, ex.Timeouts);
                    foreach (var kind in ex.LimitedWaits) o.Set(ResultMetrics.TimeoutsOf(kind), ex.TimeoutsOf(kind));
                }
                States(o, ex.GetStateSnapshot(), s => ex.GetStateRatio(ElementState.Of(s)));
            }
            foreach (var kv in model.Teams)
            {
                var d = kv.Value;
                var o = r.Add(new ResultObject(ResultScope.Team, kv.Key, d.Name ?? kv.Key, "Team"));
                // through TeamMetrics, the one reader (team() reads it too)
                void Put(string metric) { if (TeamMetrics.TryRead(d, metric, now, out double v)) o.Set(metric, v); }
                foreach (string m in ResultMetrics.Team) Put(m);
                TeamStates(o, d.Members);
                Put(ResultMetrics.Preemptions); Put(ResultMetrics.Interruptions);
                foreach (string m in ResultMetrics.Fleet) Put(m);
                foreach (string m in ResultMetrics.TeamEnergy) Put(m);
                foreach (string m in ResultMetrics.Rerouting) Put(m);
                foreach (string m in ResultMetrics.Following) Put(m);
                foreach (string m in ResultMetrics.Planning) Put(m);
                foreach (string m in ResultMetrics.Lateness) Put(m);
                foreach (string m in ResultMetrics.RoundStatistics) Put(m);
                if (d.Planning is IBatchPlanning p)
                    r.Info.Planners.Add(new PlannerUse(kv.Key, d.Name ?? kv.Key, p.Name, p.Version, p.SourceHash, p.SolvingSeconds));
            }

            foreach (var kv in model.Lists)
            {
                SimList l = kv.Value;
                var o = r.Add(new ResultObject(ResultScope.List, kv.Key, l.Name ?? kv.Key, "List"));
                // through ListMetrics, the one reader (list() reads it too)
                void Put(string metric) { if (ListMetrics.TryRead(l, metric, now, out double v)) o.Set(metric, v); }
                foreach (string m in ResultMetrics.List) Put(m);
                foreach (var fs in l.FieldStatistics.Values)
                    foreach (string stat in new[] { "push_avg", "pull_avg", "pull_max" }) Put(ResultMetrics.Field(fs.Field, stat));
            }

            foreach (var kv in model.DowntimesById)
                foreach (var g in kv.Value)
                {
                    string target = g.Target?.Name ?? "";
                    string name = kv.Value.Count > 1 ? $"{g.Name ?? kv.Key}@{target}" : g.Name ?? kv.Key;
                    var o = r.Add(new ResultObject(ResultScope.Downtime, kv.Value.Count > 1 ? $"{kv.Key}@{target}" : kv.Key,
                                                   name, ((object)g).GetType().Name, target));
                    o.Set(ResultMetrics.Stops, g.StopCount);
                    o.Set(ResultMetrics.DowntimeTotal, g.TotalDowntime);
                    o.Set(ResultMetrics.DowntimeScheduled, g.ScheduledDowntime);
                    if (g.Repair != null)   // only with a repair crew: the other models' results keep their shape
                    {
                        o.Set(ResultMetrics.Repairs, g.Repair.Repairs);
                        o.Set(ResultMetrics.RepairWaits, g.Repair.CrewsArrived);
                        o.Set(ResultMetrics.RepairWaitAvg, g.Repair.WaitAvg);
                        o.Set(ResultMetrics.RepairTimeAvg, g.Repair.RepairTimeAvg);
                    }
                }

            foreach (var kv in model.ReactionsById)
            {
                var o = r.Add(new ResultObject(ResultScope.Reaction, kv.Key, kv.Value.Name, kv.Value.Signal.ToString()));
                o.Set(ResultMetrics.Fired, kv.Value.Fired);
                o.Set(ResultMetrics.NotMet, kv.Value.Skipped);
                // only where it waits: the results of every other reaction stay as they were
                if (kv.Value.Waits) { o.Set(ResultMetrics.Waiting, kv.Value.Waiting); o.Set(ResultMetrics.TimedOut, kv.Value.TimedOut); }
            }

            var traffic = model.Space?.Traffic;
            if (traffic != null)
            {
                var o = r.Add(new ResultObject(ResultScope.Traffic, "traffic", "traffic", "Traffic"));
                o.Set(ResultMetrics.Waits, traffic.Waits);
                o.Set(ResultMetrics.WaitTotal, traffic.TotalWait);
                o.Set(ResultMetrics.DeadlocksResolved, traffic.DeadlocksResolved);
                o.Set(ResultMetrics.WaitMax, traffic.LongestWait(now));
                if (traffic.ReservesNodes)   // only where nodes are held
                {
                    o.Set(ResultMetrics.IdlePasses, traffic.IdlePasses);
                    o.Set(ResultMetrics.UncertifiedEntries, traffic.UncertifiedEntries);
                }
                r.Segments.AddRange(traffic.SegmentStatistics(now));
                foreach (var z in traffic.ZoneStatistics(now))
                {
                    o.Set(ResultMetrics.Zone(z.id, "entries"), z.entries);
                    o.Set(ResultMetrics.Zone(z.id, "waits"), z.waits);
                    o.Set(ResultMetrics.Zone(z.id, "wait_total"), z.waitTotal);
                    o.Set(ResultMetrics.Zone(z.id, "occupancy_avg"), z.occupancyAvg);
                    o.Set(ResultMetrics.Zone(z.id, "occupancy_max"), z.occupancyMax);
                }
            }
            return r;
        }

        // The share of time in each state the object has been in (states never entered are left out: 0).
        // an agenda's own statistics
        // Link / state statistics of one element (or port), its tallies and its own counters (IElementMetrics).
        private static ResultObject ElementObject(RunResults r, Element e, string id, string group)
        {
            var o = r.Add(group == null ? new ResultObject(ResultScope.Element, id, e.Name, ((object)e).GetType().Name)
                                        : new ResultObject(ResultScope.Element, id, e.Name, ((object)e).GetType().Name, group));
            var sc = e.StatsCollector;
            // every value through ElementMetrics, the one reader of an element's statistics (stat() reads it too); a statistic
            // the element does not have (no setup rule, no max wait, no preemptive team…) is left out, so results keep their shape
            void Put(string metric) { if (ElementMetrics.TryRead(e, metric, out double v)) o.Set(metric, v); }
            Put(ResultMetrics.Input); Put(ResultMetrics.Output); Put(ResultMetrics.Content); Put(ResultMetrics.ContentAvg);
            Put(ResultMetrics.ContentMax); Put(ResultMetrics.StayAvg); Put(ResultMetrics.StayStd); Put(ResultMetrics.StayMin);
            Put(ResultMetrics.StayMax); Put(ResultMetrics.StayCount);
            foreach (string m in ResultMetrics.QueueStay) Put(m);      // only an element that keeps its stays (a queue)
            foreach (string m in ResultMetrics.TimeInSystem) Put(m);   // only a sink
            if (sc?.StaySamples != null) r.Samples[e.Name] = new ElementSamples(sc.StaySamples, sc.EntryTimes, sc.ExitTimes);
            Put(ResultMetrics.Utilization); Put(ResultMetrics.UtilizationOnShift); Put(ResultMetrics.Stops);
            Put(ResultMetrics.LastEntry); Put(ResultMetrics.LastExit);
            if (e is IElementMetrics own) own.ReportMetrics((name, value) => o.Set(name, value));
            Put(ResultMetrics.Interruptions); Put(ResultMetrics.InterruptedTime); Put(ResultMetrics.InterruptedTimeAvg);
            Put(ResultMetrics.Setups); Put(ResultMetrics.SetupTime); Put(ResultMetrics.SetupTimeAvg);
            Put(ResultMetrics.Timeouts);
            foreach (var kind in e.LimitedWaits) Put(ResultMetrics.TimeoutsOf(kind));
            States(o, e.GetStateSnapshot(), s => e.GetStateRatio(ElementState.Of(s)));
            if (sc?.Tallies != null) Tallies(o, sc.Tallies);
            return o;
        }

        private static void AgendaStatistics(ResultObject o, SimuLean.Healthcare.Agenda a) => AgendaMetrics.Report(a, o.Set);

        // the item statistics of an element: every tally with values, then its splits
        private static void Tallies(ResultObject o, SimuLean.Statistics.ItemTallies tallies)
        {
            foreach (var (name, split, t) in tallies.All())
            {
                if (t.Count == 0) continue;
                foreach (string stat in ResultMetrics.TallyStatistics)
                    o.Set(ResultMetrics.Tally(name, stat, split), ElementMetrics.TallyValue(t, stat));
            }
        }

        /// <summary>A team's share of time per state: the mean over its members of each member's
        /// <c>state:X</c> — so they add up to 1 like a member's, and the busy ones to the team's <c>utilization</c>.</summary>
        private static void TeamStates(ResultObject o, IReadOnlyList<TaskExecutor> members)
        {
            if (members.Count == 0) return;
            var sum = new Dictionary<string, double>();
            foreach (var m in members)
            {
                var snapshot = m.GetStateSnapshot();
                if (snapshot == null) continue;
                foreach (var st in snapshot)
                {
                    if (!(st.Value > 0)) continue;
                    sum.TryGetValue(st.Key, out double v);
                    sum[st.Key] = v + m.GetStateRatio(ElementState.Of(st.Key));
                }
            }
            var names = new List<string>(sum.Keys);
            names.Sort(StringComparer.Ordinal);
            foreach (string s in names) o.Set(ResultMetrics.State(s), sum[s] / members.Count);
        }

        private static void States(ResultObject o, Dictionary<string, double> snapshot, Func<string, double> ratio)
        {
            if (snapshot == null) return;
            var names = new List<string>();
            foreach (var st in snapshot) if (st.Value > 0) names.Add(st.Key);
            names.Sort(StringComparer.Ordinal);
            foreach (string s in names) o.Set(ResultMetrics.State(s), ratio(s));
        }
    }
}
