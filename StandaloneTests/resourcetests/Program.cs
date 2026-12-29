// Standalone tests of the resource core: Resource / TaskExecutor /
// TaskSequence — steps, states and statistics, holding, downtime, labels, travel modes, warm-up.
// Run: dotnet run  (from StandaloneTests/resourcetests)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean;
using SimuLean.Collections;
using SimuLean.Resources;
using SimuLean.Storage;
using SimuLean.Transport;

static class Program
{
    static int passed, failed;

    static void Check(bool cond, string what)
    {
        if (cond) passed++;
        else { failed++; Console.WriteLine("  FAIL: " + what); }
    }

    static void Near(double actual, double expected, string what, double tol = 1e-9)
        => Check(Math.Abs(actual - expected) <= tol, $"{what}: expected {expected}, got {actual}");

    static int Main()
    {
        Run("Task steps run in order; states, utilisation, usage per requester", TestSteps);
        Run("Hold keeps the executor until Continue", TestHold);
        Run("Immediate stop pauses the task; AfterCurrent finishes it first", TestDowntime);
        Run("Availability: busy / stopped executors refuse tasks; BecameAvailable", TestAvailability);
        Run("Travel: instant when abstract, timed and located when spatial; load / unload", TestTravel);
        Run("A job's crew from its data takes exactly the named members, however many the requirements ask", TestCrewPerJob);
        Run("Labels, durations read when the step starts, warm-up resets counters", TestLabelsAndWarmup);
        Run("Dispatcher: FIFO if available (requests in arrival order, longest idle resource)", TestDispatchFifo);
        Run("Dispatcher: request priority rule", TestDispatchPriority);
        Run("Dispatcher: request order by the oldest item the request works for (oldestItemTime)", TestDispatchOldestItem);
        Run("Task steps added while the task runs (Expand) go right after the expanding step", TestTaskExpand);
        Run("Dispatcher: skill query and resource order rule", TestDispatchSkillAndOrder);
        Run("Dispatcher: all-or-nothing for several resources, no head-of-line blocking", TestDispatchAllOrNothing);
        Run("Dispatcher: stopped resources wait; unused resources go back; zero-time tasks; cancel; stats", TestDispatchMisc);
        Run("Stations: shared team (ItemLeaves): operators' processing / held time match the stations", TestSharedTeamStats);
        Run("Stations: EndOfProcess releases at the end of the process; request priority from the item", TestStationRelease);
        Run("Stations: Combiner, PickingStation, AssemblyStation, Stacker with a team of one", TestAllStationsWithTeam);
        Run("Transport: an operator loads, carries and delivers; link statistics; states", TestTransportBasic);
        Run("Transport: room on the way is counted; a full destination keeps the operator HELD", TestTransportRoom);
        Run("Transport: room on the way is counted per destination over every link: no over-promise, no deadlock", TestTransportRoomOverLinks);
        Run("Transport: a preempted empty move keeps its one promise; Abort never takes a transport; promises released at delivery", TestTransportPromiseOnPreemption);
        Run("Transport and lists share the room promised at a puller (a carried load, a list transfer, carried or not)", TestListAndTransportShareRoom);
        Run("Travel: network route and times (CurrentLeg), open-ended move ended by Arrive", TestNetworkTravel);
        Run("Dispatcher: nearest resource (distance to the request's location)", TestNearestResource);
        Run("Transport: vehicles travel empty to the origin's location, then to the destination's; unplaced elements fail", TestSpatialTransport);
        Run("Storage: retrievals and relocations moved by its transport team", TestStorageMoves);
        Run("A storage lane without a node is at the storage's location — its moves by the team are timed", TestStorageLaneWithoutNode);
        Run("Travel: distance matrix (symmetric, missing pair fails); a stop mid-way freezes and shifts the leg", TestMatrixAndStops);
        Run("Stations: a spatial operator walks to the station before the process starts", TestOperatorWalks);
        Run("Stations: walkers that arrive at once (zero-length walk) start the job once", TestZeroLengthWalkStartsOnce);
        Run("Stops: an AfterCurrent stop shows on a resource only when its current task ends (held in a process)", TestAfterCurrentStopWaitsForTask);
        Run("Transport: one request per item, also when the hand-over is deferred (zero load time)", TestOneTransportRequestPerItem);
        Run("Transport: a carrier does not take an item out of a stopped origin", TestCarrierWaitsForStoppedOrigin);
        Run("Transport: a queue, a length-limited lane and a delay as origins get a carrier per held item", TestQueueOriginUsesEveryCarrier);
        Run("Storage: a retrieved item the output refuses waits in the storage; carried out by a transport team", TestStorageOutboundWaits);
        Run("Storage: every change of a lane's contents is told once, naming the lane (the stock at time 0, a put-away, a retrieval, a reset)", TestStorageLaneChangesTold);
        Run("Storage: overlapping retrievals in transport mode, reserved destinations, a lane being emptied takes no put-away", TestStorageConcurrentRetrievals);
        Run("Axes: trapezoidal axis times, simultaneous vs sequential axes", TestAxisTravel);
        Run("Straight: Euclidean distance between points at a speed", TestStraightTravel);
        Run("AS/RS: a storage moved by a crane on axes", TestAsrs);
        Run("AS/RS: put-away by the crane (inbound point, reserved place, stock when placed)", TestAsrsPutAway);
        Run("Storage: physical dimensions (size labels against the room of a position)", TestStoragePhysicalDimensions);
        Run("Storage: pass-through after a minimum dwell time (one release at a time, by the crane); a store keeps its loads", TestStorageMinimumDwell);
        Run("Stacker: cycles done by a gantry crane (pick → position)", TestGantryStacker);
        Run("Walk grid: A* around walls, no corner cutting, smoothing, unreachable, blocked locations", TestWalkGrid);
        Run("Walk grid solids: a model's triangles block the cells under it, its closed inside, not a room; floor and overhead parts block nothing; lanes to blocked points", TestWalkGridSolids);
        Run("Grid travel: path length / speed, path points on the leg, cache", TestGridTravel);
        Run("Grid travel: a path to a raised point stays on the grid's floor", TestGridPathStaysOnTheFloor);
        Run("Walk grid footfall: a walk counts when it ends, once per footfall cell, its time shared by length, per team; footfall cells of whole grid cells; reset by the warm-up", TestWalkGridFootfall);
        Run("Walk grid footfall: items walking on a grid count under their element; read through the results (table, mean occupancy, warm-up); the run's figures unchanged", TestWalkGridFootfallResults);
        Run("Move log: loaded / empty, durations without stops; external (physics) moves ended by Arrive", TestMoveLogExternal);
        Run("Calibration: least-squares fit, pair statistics, calibrated travel (pair mean vs general model), config", TestCalibration);
        Run("Traffic: follow (wait for the track), head-on deadlock resolved, capacity 2, segment times on the leg", TestTraffic);
        Run("Routes: one search per origin gives the routes of a search per pair (ties, one-way tracks, track types)", TestRoutesMatchPairSearch);
        Run("Member homes and parking: own home, parking nodes in order, the nearest free parking place after each task", TestMemberHomesAndParking);
        Run("Traffic: a segment's time is its length on the route's track types", TestTrafficSegmentOnRouteTypes);
        Run("Work points: an operator's point stays taken while it works there for another job (HoldFor)", TestWorkPointKeptForNextJob);
        Run("Walking items: route and time on the network, room counted on the way, waiting at the door, same place at once", TestItemsWalk);
        Run("Probability routing on walking and carried items: weights over every destination, choices forgotten", TestProbabilityRoutingOnLinks);
        Run("A walk to the same place (handed over at once) respects a stopped destination, also waiting at the door", TestWalkToStoppedSamePlace);
        Run("Walking items from the config: walkSpeed in m/s with the calendar's unit, a grid, statistics and labels", TestItemsWalkConfig);
        Run("Preemption: Resume keeps the remaining time, Restart repeats it; statistics", TestPreemptResumeRestart);
        Run("Preemption: interrupted_time counts a pause still open (live capture, horizon, from the warm-up)", TestPreemptOpenPauseCounted);
        Run("Preemption: equal priorities never preempt; default priority 1", TestPreemptEqualPriorityNever);
        Run("Preemption: Abort cancels a task without an item, never a station's job", TestPreemptAbort);
        Run("Preemption: all-or-nothing with several resources", TestPreemptAllOrNothing);
        Run("Preemption: a member's Immediate stop hands the job over / waits for the same member; no mode = unchanged", TestPreemptOnStop);
        Run("Preemption: an empty move is interrupted at the next node of its route", TestPreemptTravel);
        Run("Preemption: a loaded carrier is never interrupted", TestPreemptLoadedTransport);
        Run("Preemption: config keys, team on-stop policy, unknown values fail", TestPreemptBuild);
        Run("Preemption: members' statistics captured when the team's id is not its name (a scene model)", TestPreemptMemberStatsById);
        Run("Repair crews: the repair starts when the crew arrives; WAITING_FOR_REPAIR, then BREAKDOWN; statistics", TestRepairStartsOnArrival);
        Run("Repair crews: two failed machines, one mechanic — the second waits", TestRepairOneMechanicTwoMachines);
        Run("Repair crews: an AfterCurrent stop calls its crew when the job in hand ends; the repair runs then, whole", TestRepairAfterCurrentCallsCrewAfterJob);
        Run("Repair crews: priority and preemption — a repair takes the mechanic; a preemptable repair is taken; default not", TestRepairPriorityPreemption);
        Run("Repair crews: a crew of two, all-or-nothing", TestRepairCrewOfTwo);
        Run("Repair crews: MTBF calendar basis counts from the end of the repair", TestRepairMtbfBasis);
        Run("Repair crews: a team member's breakdown hands its preemptable work over and is repaired", TestRepairTeamMemberBreakdown);
        Run("Repair crews: config keys, a team as target (a generator per member), shifts refuse a crew", TestRepairBuild);
        Run("A team's shift / timetable pauses the station's job without the station holding the member (with a preemption mode)", TestTeamCalendarPausesTheJob);
        Run("A shift on Team[condition] stops only the members whose properties match; the others work on", TestShiftStopsOnlyTheMemberGroup);
        Run("On-shift utilisation of a rostered group is a model KPI over its members' statistics", TestOnShiftUtilisationKpi);
        Run("A member group that is no team, matches no member, reads an unknown or live field or overlaps another target fails the build", TestMemberGroupMisuseFails);
        Run("Turnaround: a released pool member is busy for its turnaround (SETUP) before it is free again", TestTurnaroundBeforeFreeAgain);
        Run("Turnaround: its crew comes to the member, and the member waits for it without being busy", TestTurnaroundCrewComesToTheMember);
        Run("Turnaround: a crew without a time, of the team itself or of an unknown team fails the build", TestTurnaroundMisuseFails);
        Console.WriteLine($"\n{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    static void Run(string name, Action test)
    {
        Console.WriteLine("- " + name);
        try { test(); }
        catch (Exception ex) { failed++; Console.WriteLine("  EXCEPTION: " + ex); }
    }

    sealed class At : IEvent { readonly Action a; public At(Action a) { this.a = a; } public void Execute() => a(); }
    static void Schedule(SimClock c, double t, Action a) => c.ScheduleEvent(new At(a), t - c.GetSimulationTime());

    sealed class Station : Element
    {
        public Station(SimClock c, string n) : base(n, c) { }
        public override int GetQueueLength() => 0;
        public override int GetFreeCapacity() => 0;
        public override bool CheckAvailability(Item i) => false;
        public override bool Receive(Item i) => false;
        public override bool Unblock() => false;
    }

    static void TestSteps()
    {
        var clock = new SimClock(1);
        var op = new TaskExecutor("Op1", clock);
        var st = new Station(clock, "Lathe");
        op.Start();
        var log = new List<string>();
        var task = new TaskSequence(TaskType.Process, st)
            .Setup(1).Callback(() => log.Add("setup@" + clock.GetSimulationTime().ToString(CultureInfo.InvariantCulture)))
            .Process(2).Callback(() => log.Add("done@" + clock.GetSimulationTime().ToString(CultureInfo.InvariantCulture)))
            .Delay(0.5);
        bool completed = false;
        task.Completed += t => completed = true;
        op.Execute(task);
        Check(op.CurrentTask == task && !op.IsAvailable, "busy while running");
        clock.AdvanceClock(10);
        Check(string.Join(" ", log) == "setup@1 done@3", "steps in order: " + string.Join(" ", log));
        Check(completed && op.IsAvailable && op.TasksDone == 1, "completed and free again");
        Near(task.StartTime, 0, "start time"); Near(task.EndTime, 3.5, "end time");
        Near(op.GetTimeInState(ElementState.SETUP), 1, "setup time");
        Near(op.GetTimeInState(ElementState.PROCESSING), 2, "process time");
        Near(op.GetTimeInState(ResourceStates.WAITING), 0.5, "waiting time");
        Near(op.Utilization, 3.5 / 10, "utilisation = busy states / time");
        Near(op.UsageByRequester["Lathe"], 3.5, "usage per requester");
        Check(clock.Context.Elements.Contains(op), "a resource is a model element (reports, inspector)");
    }

    static void TestHold()
    {
        var clock = new SimClock(1);
        var op = new TaskExecutor("Op1", clock);
        op.Start();
        var task = new TaskSequence(TaskType.Process).Process(1).Hold().Callback(() => { });
        op.Execute(task);
        Schedule(clock, 3, () => Check(op.Continue(), "Continue releases the hold"));
        clock.AdvanceClock(2.5);
        Check(!op.IsAvailable && op.CurrentTask == task, "held after processing");
        clock.AdvanceClock(10);
        Check(op.IsAvailable, "free after Continue");
        Near(op.GetTimeInState(ResourceStates.HELD), 2.0, "time held (1 → 3)");
        var idle = new TaskExecutor("Op2", clock);
        idle.Start();
        Check(!idle.Continue(), "Continue without a held task is refused");
    }

    static void TestDowntime()
    {
        // Immediate: the remaining work waits for the end of the stop.
        var clock = new SimClock(1);
        var op = new TaskExecutor("Op1", clock);
        op.Start();
        var task = new TaskSequence(TaskType.Process).Process(4);
        op.Execute(task);
        StopToken stop = null;
        Schedule(clock, 1, () => stop = op.Stop(new StopRequest(ElementState.BREAKDOWN)));
        Schedule(clock, 3, () => op.Resume(stop));
        clock.AdvanceClock(20);
        Near(task.EndTime, 6, "4 of work + 2 of breakdown");
        Near(op.GetTimeInState(ElementState.BREAKDOWN), 2, "breakdown accounted");

        // AfterCurrent (a break): the task ends on time, then the resource is off until the end of the stop.
        clock = new SimClock(1);
        op = new TaskExecutor("Op1", clock);
        op.Start();
        task = new TaskSequence(TaskType.Process).Process(4);
        op.Execute(task);
        Schedule(clock, 1, () => stop = op.Stop(new StopRequest(ElementState.OFF_SHIFT, StopMode.AfterCurrent)));
        Schedule(clock, 2, () => Check(!op.IsAvailable, "not available while finishing before a break"));
        Schedule(clock, 6, () => op.Resume(stop));
        int becameAvailable = 0;
        op.BecameAvailable += _ => becameAvailable++;
        clock.AdvanceClock(20);
        Near(task.EndTime, 4, "the task finishes on time");
        Check(becameAvailable == 1 && op.IsAvailable, $"available once, after the break ({becameAvailable})");
        Near(op.GetTimeInState(ElementState.OFF_SHIFT), 2, "off shift from the end of the task to the resume");
    }

    static void TestAvailability()
    {
        var clock = new SimClock(1);
        var op = new TaskExecutor("Op1", clock);
        op.Start();
        op.Execute(new TaskSequence(TaskType.Other).Process(1));
        bool threw = false;
        try { op.Execute(new TaskSequence(TaskType.Other).Process(1)); } catch (InvalidOperationException) { threw = true; }
        Check(threw, "a busy executor refuses a second task");
        clock.AdvanceClock(5);
        var stop = op.Stop(new StopRequest(ElementState.STOPPED));
        threw = false;
        try { op.Execute(new TaskSequence(TaskType.Other).Process(1)); } catch (InvalidOperationException) { threw = true; }
        Check(threw, "a stopped executor refuses tasks");
        int n = 0;
        op.BecameAvailable += _ => n++;
        op.Resume(stop);
        Check(n == 1 && op.IsAvailable, "BecameAvailable when the stop ends");
        // A Completed handler may hand the next task over at once.
        var next = new TaskSequence(TaskType.Other).Process(1);
        var first = new TaskSequence(TaskType.Other).Process(1);
        first.Completed += _ => op.Execute(next);
        op.Execute(first);
        clock.AdvanceClock(20);
        Check(next.IsDone && op.TasksDone == 3, $"chained task ran ({op.TasksDone})");
    }

    static void TestTravel()
    {
        var clock = new SimClock(1);
        var abs = new TaskExecutor("Abstract", clock);
        abs.Start();
        var item = new Item(0);
        var log = new List<string>();
        var t1 = new TaskSequence(TaskType.Transport)
            .Travel("A").Load(item, () => 0, i => log.Add("loaded@" + clock.GetSimulationTime().ToString(CultureInfo.InvariantCulture)))
            .Travel("B").Unload(item, () => 0, i => log.Add("unloaded@" + clock.GetSimulationTime().ToString(CultureInfo.InvariantCulture)));
        abs.Execute(t1);
        Check(t1.IsDone && abs.Location == null, "abstract: travel, load, unload instantly; no location");
        Check(string.Join(" ", log) == "loaded@0 unloaded@0", string.Join(" ", log));

        var agv = new TaskExecutor("AGV", clock, ResourceMode.Spatial) { HomeNode = "Home", LoadTime = 0.5, UnloadTime = 0.5 };
        agv.TravelModel = new FunctionTravel((from, to) => 2);
        agv.Start();
        Check(agv.Location == "Home", "spatial starts at home");
        log.Clear();
        var t2 = new TaskSequence(TaskType.Transport)
            .Travel("A").Load(item, onLoaded: i => log.Add("loaded@" + clock.GetSimulationTime().ToString(CultureInfo.InvariantCulture)))
            .Travel("B").Unload(item, onUnloaded: i => log.Add("unloaded@" + clock.GetSimulationTime().ToString(CultureInfo.InvariantCulture)));
        agv.Execute(t2);
        Schedule(clock, 3, () => Check(agv.Carried.Contains(item), "carries the item while travelling loaded"));
        clock.AdvanceClock(20);
        Check(string.Join(" ", log) == "loaded@2.5 unloaded@5", string.Join(" ", log));
        Check(agv.Location == "B" && agv.Carried.Count == 0, "at B, empty");
        Near(agv.GetTimeInState(ResourceStates.TRAVELING_EMPTY), 2, "travelling empty");
        Near(agv.GetTimeInState(ResourceStates.TRAVELING_LOADED), 2, "travelling loaded");
        Near(agv.GetTimeInState(ResourceStates.LOADING) + agv.GetTimeInState(ResourceStates.UNLOADING), 1, "loading + unloading");

        var lost = new TaskExecutor("NoModel", clock, ResourceMode.Spatial) { HomeNode = "Home" };
        lost.Start();
        bool threw = false;
        try { lost.Execute(new TaskSequence(TaskType.Transport).Travel("X")); } catch (InvalidOperationException) { threw = true; }
        Check(threw, "a spatial executor without a travel model fails loudly");
    }

    // ── dispatcher ───────────────────────────────────────────────────────

    static (SimClock clock, ResourceDispatcher d, TaskExecutor[] ops) Team(params string[] names)
    {
        var clock = new SimClock(1);
        var d = new ResourceDispatcher("Team", clock);
        var ops = names.Select(n => new TaskExecutor(n, clock)).ToArray();
        foreach (var o in ops) { o.Start(); d.Add(o); }
        d.Start();
        return (clock, d, ops);
    }

    // A request whose resources each process for `time`; logs "<station>:<resource>@t".
    static ResourceRequest Work(Element station, double time, List<string> log, params ResourceRequirement[] reqs)
        => new ResourceRequest(station, TaskType.Process, (r, got) =>
        {
            foreach (var ex in got)
            {
                log.Add($"{station.Name}:{ex.Name}@{ex.GetSimClock().GetSimulationTime().ToString(CultureInfo.InvariantCulture)}");
                ex.Execute(new TaskSequence(TaskType.Process, station).Process(time));
            }
        }, reqs);

    static void TestDispatchFifo()
    {
        var (clock, d, ops) = Team("Op1", "Op2");
        var log = new List<string>();
        foreach (var s in new[] { "S1", "S2", "S3", "S4" }) d.Request(Work(new Station(clock, s), 2, log));
        clock.AdvanceClock(20);
        // Op2 freed after Op1 at t=2 (same time, Op1's event first): S3 → Op1, S4 → Op2.
        Check(string.Join(" ", log) == "S1:Op1@0 S2:Op2@0 S3:Op1@2 S4:Op2@2", string.Join(" ", log));
        Check(d.Served == 4 && d.Requests.Count == 0 && d.Resources.Count == 2, "all served, both free again");
        Near(d.Requests.WaitTime.Average, 1.0, "requests waited 0, 0, 2, 2 for resources");
    }

    static void TestDispatchPriority()
    {
        var (clock, d, ops) = Team("Op1");
        d.RequestOrder = ListQuery.All.OrderBy("priority", descending: true);
        var log = new List<string>();
        d.Request(Work(new Station(clock, "First"), 1, log));                 // takes Op1 until t=1
        var prios = new[] { ("A", 1.0), ("B", 5.0), ("C", 3.0) };
        foreach (var (n, p) in prios) { var r = Work(new Station(clock, n), 1, log); r.Priority = p; d.Request(r); }
        clock.AdvanceClock(20);
        Check(string.Join(" ", log) == "First:Op1@0 B:Op1@1 C:Op1@2 A:Op1@3", string.Join(" ", log));
    }

    static void TestDispatchOldestItem()
    {
        var (clock, d, ops) = Team("Op1");
        d.RequestOrder = SimuLean.Collections.ListQuerySpec.Decode("|oldestItemTime").ToQuery();
        var log = new List<string>();
        d.Request(Work(new Station(clock, "First"), 1, log));                 // takes Op1 until t=1
        // asked in the order A, B, C; their oldest items arrived at 5, 1 and none (= the request time, 0)
        var a = Work(new Station(clock, "A"), 1, log); a.OldestItemTime = 5; d.Request(a);
        var b = Work(new Station(clock, "B"), 1, log); b.OldestItemTime = 1; d.Request(b);
        d.Request(Work(new Station(clock, "C"), 1, log));
        clock.AdvanceClock(20);
        Check(string.Join(" ", log) == "First:Op1@0 C:Op1@1 B:Op1@2 A:Op1@3", string.Join(" ", log));
    }

    static void TestTaskExpand()
    {
        var clock = new SimClock(1);
        var ex = new TaskExecutor("Op", clock);
        ex.Start();
        var trace = new List<string>();
        int loads = 3;
        // "load the next ready one, then look again": each expansion adds a 2-unit step and, while some are left, itself
        void More(TaskSequence t)
        {
            if (loads == 0) return;
            int k = loads--;
            t.Callback(() => trace.Add($"load{k}@{clock.GetSimulationTime()}")).Process(2).Expand(More);
        }
        var task = new TaskSequence(TaskType.Other).Process(1).Expand(More).Callback(() => trace.Add($"end@{clock.GetSimulationTime()}"));
        ex.Execute(task);
        clock.AdvanceClock(20);
        Check(string.Join(" ", trace) == "load3@1 load2@3 load1@5 end@7", string.Join(" ", trace));
        Check(ex.TasksDone == 1 && ex.IsAvailable, "one task, free again");
    }

    static void TestDispatchSkillAndOrder()
    {
        var (clock, d, ops) = Team("Welder", "Painter", "Painter2");
        ops[0].SetProperty("skill", "welding");
        ops[1].SetProperty("skill", "painting");
        ops[2].SetProperty("skill", "painting");
        var log = new List<string>();
        var painting = new ResourceRequirement(1, ListQuery.All.Where("skill", ListOp.Equal, "painting"), "painting");
        d.Request(Work(new Station(clock, "Paint1"), 4, log, painting));           // Painter (first free painter)
        clock.AdvanceClock(5);
        // Least used painter first: Painter worked 4, Painter2 0.
        d.ResourceOrder = ListQuery.All.OrderBy("utilization");
        d.Request(Work(new Station(clock, "Paint2"), 1, log, painting));
        clock.AdvanceClock(20);
        Check(string.Join(" ", log) == "Paint1:Painter@0 Paint2:Painter2@5", string.Join(" ", log));
        Check(d.Requests.Ordered().Count == 0 && ops[0].TasksDone == 0, "the welder was never taken");
        // Request fields for rules.
        var r = Work(new Station(clock, "X"), 1, log, painting);
        r.Priority = 7;
        Check(r.GetListNumber("priority") == 7 && r.GetListText("origin.name") == "X" && r.GetListText("skill") == "painting"
              && r.GetListText("taskType") == "Process" && r.GetListNumber("count") == 1, "request fields");
        Check(ops[1].GetListText("skill") == "painting" && ops[1].GetListNumber("tasks") == 1 && ops[1].GetListText("name") == "Painter", "resource fields");
    }

    static void TestDispatchAllOrNothing()
    {
        var (clock, d, ops) = Team("Op1", "Op2");
        var log = new List<string>();
        d.Request(Work(new Station(clock, "Busy"), 3, log));                       // Op1 until t=3
        d.Request(Work(new Station(clock, "Two"), 1, log, new ResourceRequirement(2)));   // needs both: waits
        Schedule(clock, 1, () => d.Request(Work(new Station(clock, "One"), 1, log)));     // served by Op2 at once
        clock.AdvanceClock(20);
        // Op2 free since t=2, Op1 since t=3: longest idle first.
        Check(string.Join(" ", log) == "Busy:Op1@0 One:Op2@1 Two:Op2@3 Two:Op1@3", string.Join(" ", log));
        Check(ops.All(o => o.IsAvailable), "nothing held partially");
    }

    static void TestDispatchMisc()
    {
        // Stopped resource: the request waits for the end of the stop.
        var (clock, d, ops) = Team("Op1");
        var stop = ops[0].Stop(new StopRequest(ElementState.OFF_SHIFT));
        var log = new List<string>();
        d.Request(Work(new Station(clock, "S"), 1, log));
        Schedule(clock, 2, () => ops[0].Resume(stop));
        clock.AdvanceClock(10);
        Check(string.Join(" ", log) == "S:Op1@2", "served when the stop ended: " + string.Join(" ", log));

        // A requester that gives its resource no task: the resource goes back to the list.
        (clock, d, ops) = Team("Op1");
        log.Clear();
        d.Request(new ResourceRequest(new Station(clock, "Lazy"), TaskType.Other, (r, got) => log.Add("lazy")));
        d.Request(Work(new Station(clock, "Next"), 1, log));
        clock.AdvanceClock(10);
        Check(string.Join(" ", log) == "lazy Next:Op1@0", "unused resource reused: " + string.Join(" ", log));

        // Zero-time tasks chain without recursion; cancel withdraws a pending request.
        (clock, d, ops) = Team("Op1");
        log.Clear();
        for (int i = 0; i < 500; i++) d.Request(Work(new Station(clock, "Z" + i), 0, log));
        Check(log.Count == 500 && d.Served == 500, $"500 instantaneous tasks ({log.Count})");
        d.Request(Work(new Station(clock, "Long"), 5, log));
        var cancelled = Work(new Station(clock, "Cancelled"), 1, log);
        d.Request(cancelled);
        Check(d.Cancel(cancelled) && !d.Cancel(cancelled) && cancelled.State == RequestState.Cancelled, "cancel once");
        clock.AdvanceClock(10);
        Check(!log.Any(l => l.StartsWith("Cancelled")), "a cancelled request is never served");
    }

    // ── stations ─────────────────────────────────────────────────────────

    // Runs a headless model (its resource teams built by the factory); returns every element's flow counts and
    // time per state, and the built members.
    static Dictionary<string, double> RunModel(SimuLean.Serialization.SimulationConfig cfg, out List<TaskExecutor> ops)
    {
        var clock = new SimClock(cfg.Seed);
        var factory = new SimuLean.Headless.HeadlessModelFactory(clock);
        var el = factory.BuildModel(cfg);
        factory.StartModel();
        clock.AdvanceClock(cfg.MaxSimulationTime);
        ops = factory.Executors.ToList();
        var r = new Dictionary<string, double>();
        foreach (var kv in el)
        {
            r[kv.Key + ".in"] = kv.Value.GetStatsInputCount();
            r[kv.Key + ".out"] = kv.Value.GetStatsOutputCount();
            foreach (var s in kv.Value.GetStateSnapshot()) r[kv.Key + "." + s.Key] = s.Value;
        }
        return r;
    }

    // resource_shared_team reproduces the former operator pool exactly (its baseline values were kept through
    // the migration); here: the operators' own statistics, which the pool never had.
    // processBy.crew: the members who do each job, by name (an expression over the item), instead of the requirements'
    // count and filter — the big station asks for two members, a crew may name one or two, from a label or a constant
    static void TestCrewPerJob()
    {
        SimuLean.Serialization.SimulationConfig With(string crew, string label = null)
        {
            var cfg = SimuLean.Testing.ReferenceModels.ResourceCountTwo();
            cfg.Elements.Find(e => e.Id == "big").Set("processBy.crew", crew);
            if (label != null) cfg.Elements.Find(e => e.Id == "srcBig").Set("createLabels", new List<string> { label });
            return cfg;
        }
        double UsedBy(List<TaskExecutor> ops, string member, string station)
            => ops.First(o => o.Name == member).UsageByRequester.TryGetValue(station, out double u) ? u : 0;

        var r = RunModel(With("'Op3'"), out var ops);
        Check(UsedBy(ops, "Op3", "big") > 0 && UsedBy(ops, "Op1", "big") == 0 && UsedBy(ops, "Op2", "big") == 0,
              "a crew of one named member: only Op3 works at the station that asks for two");
        Check(r["big.out"] > 0, "and its jobs are done: " + r["big.out"]);

        RunModel(With("'Op1; Op2'"), out ops);
        Check(UsedBy(ops, "Op1", "big") > 0 && UsedBy(ops, "Op2", "big") > 0 && UsedBy(ops, "Op3", "big") == 0,
              "a crew of two named members: Op1 and Op2, never Op3");

        RunModel(With("crew", "crew='Op2'"), out ops);
        Check(UsedBy(ops, "Op2", "big") > 0 && UsedBy(ops, "Op1", "big") == 0 && UsedBy(ops, "Op3", "big") == 0,
              "the crew read from the item's label");

        // an empty crew keeps the requirements: the same run as without a crew
        var plain = RunModel(SimuLean.Testing.ReferenceModels.ResourceCountTwo(), out _);
        var empty = RunModel(With("''"), out _);
        Check(plain["big.out"] == empty["big.out"] && plain["small.out"] == empty["small.out"],
              "an empty crew is the requirements' job (same flow as without one)");

        // a name that is no member is warned and left out; with none known, the job takes its requirements
        var cfg = With("'Nobody'");
        var clock = new SimClock(cfg.Seed);
        var factory = new SimuLean.Headless.HeadlessModelFactory(clock, enableLogging: false);
        factory.BuildModel(cfg);
        factory.StartModel();
        clock.AdvanceClock(200);
        Check(clock.Context.ModelWarnings.Any(w => w.Contains("Nobody") && w.Contains("no member of team")),
              "an unknown name is warned: " + string.Join(" | ", clock.Context.ModelWarnings));
        Check(factory.Executors.Any(o => o.UsageByRequester.ContainsKey("big")), "and the job is done with its requirements");
    }

    static void TestSharedTeamStats()
    {
        var r = RunModel(SimuLean.Testing.ReferenceModels.ResourceSharedTeam(), out var ops);
        Check(ops.Count == 2, "team of two built by the factory");
        double busy = ops.Sum(o => o.GetTimeInState(ElementState.PROCESSING));
        double held = ops.Sum(o => o.GetTimeInState(ResourceStates.HELD));
        double stationProc = new[] { "a", "b", "c" }.Sum(id => r.TryGetValue(id + ".PROCESSING", out var v) ? v : 0);
        Near(busy, stationProc, "operators' processing time = the stations' processing time", 1e-6);
        Check(held > 0 && ops.All(o => o.TasksDone > 0), $"operators held while stations were blocked ({held:F1})");
        // Usage counts finished tasks; the ones still running at the end are in the busy / held time only.
        double usage = ops.Sum(o => o.UsageByRequester.Values.Sum());
        Check(usage <= busy + held + 1e-6 && usage > busy + held - 10, $"usage per station ≈ processing + held ({usage:F1} vs {busy + held:F1})");
    }

    // Each other station kind with a team of one (ItemLeaves): the operator works and the station waits for it.
    static void TestAllStationsWithTeam()
    {
        var cases = new (string name, Func<SimuLean.Serialization.SimulationConfig> model, string id)[]
        {
            ("combiner", SimuLean.Testing.ReferenceModels.CombinerModel, "comb"),
            ("picking", SimuLean.Testing.ReferenceModels.PickingModel, "pick"),
            ("assembly", SimuLean.Testing.ReferenceModels.AssemblyModel, "asy"),
            ("stacker", SimuLean.Testing.ReferenceModels.StackerModel, "st"),
        };
        foreach (var (name, model, id) in cases)
        {
            var cfg = model();
            var team = new SimuLean.Serialization.ResourceTeamConfig { Id = "ops", Name = "Ops" };
            team.Members.Add(new SimuLean.Serialization.ResourceMemberConfig { Name = "Op" });
            cfg.ResourceTeams.Add(team);
            var e = cfg.Elements.Find(x => x.Id == id);
            e.Set("processBy.team", "ops");
            e.Set("processBy.release", "ItemLeaves");
            var r = RunModel(cfg, out var ops);
            Check(ops.Count == 1 && ops[0].TasksDone > 0, $"{name}: the operator worked ({ops[0].TasksDone} tasks)");
            Check(r.ContainsKey(id + ".WAITING_FOR_RESOURCE"), $"{name}: the station did wait for its operator");
            Check(r[id + ".out"] > 0, $"{name}: items flow ({r[id + ".out"]})");
        }

        // a release that is not EndOfProcess / ItemLeaves fails the build (it was ignored: EndOfProcess)
        var bad = cases[0].model();
        var crew = new SimuLean.Serialization.ResourceTeamConfig { Id = "ops", Name = "Ops" };
        crew.Members.Add(new SimuLean.Serialization.ResourceMemberConfig { Name = "Op" });
        bad.ResourceTeams.Add(crew);
        var be = bad.Elements.Find(x => x.Id == cases[0].id);
        be.Set("processBy.team", "ops");
        bool failed = false;
        try { be.Set("processBy.release", "ItemLeave"); new SimuLean.Headless.HeadlessModelFactory(new SimClock(1), enableLogging: false).BuildModel(bad); }
        catch (FormatException ex) { failed = ex.Message.Contains("ItemLeave"); }
        catch (Exception ex) { failed = ex.InnerException is FormatException fe && fe.Message.Contains("ItemLeave"); }
        Check(failed, "an unknown process release fails the build, naming it");
    }

    // ── transport ────────────────────────────────────────────────────────

    static void TestTransportBasic()
    {
        var clock = new SimClock(1);
        var d = new ResourceDispatcher("Team", clock);
        var op = new TaskExecutor("Op", clock);
        d.Add(op);
        var m = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(1) }, "M", clock);
        var sink = new Sink("Sink", clock);
        GeneralLink.CreateLink(new Station(clock, "Up"), new List<Element> { m });
        var link = ResourceTransportLink.Create(m, new[] { sink }, new StationResources(d));
        link.TravelTime = (item, dest) => 2;
        link.LoadTime = item => 0.5;              // the unload time comes from the resource
        op.UnloadTime = 0.5;
        foreach (var e in new Element[] { m, sink, op }) e.Start();
        d.Start();
        m.Receive(new Item(0));
        Schedule(clock, 1.2, () => Check(m.GetQueueLength() == 1 && link.InTransit == 1, "processed item waits in M while the operator loads"));
        Schedule(clock, 2, () => Check(m.GetStatsOutputCount() == 1 && sink.GetStatsInputCount() == 0, "left M at the end of the load (1.5), not yet delivered"));
        clock.AdvanceClock(10);
        Check(sink.GetStatsInputCount() == 1 && link.InTransit == 0, "delivered");
        Near(op.GetTimeInState(ResourceStates.LOADING), 0.5, "loading");
        Near(op.GetTimeInState(ResourceStates.TRAVELING_LOADED), 2, "travelling loaded");
        Near(op.GetTimeInState(ResourceStates.UNLOADING), 0.5, "unloading");
        Near(m.GetTimeInState(ElementState.BLOCKED), 0.5, "M blocked while waiting for the load (1 → 1.5)");
        Near(op.UsageByRequester["M"], 3, "the transport counts for the origin station");
        Check(op.IsAvailable && op.TasksDone == 1, "released at the delivery");
    }

    static void TestTransportRoom()
    {
        // Three finished items, a destination queue of 1 in front of a slow server: the room promised to an item
        // on its way is not offered twice, and later items wait in M (blocked) — no operator parks a second item.
        var clock = new SimClock(1);
        var d = new ResourceDispatcher("Team", clock);
        var ops = new[] { new TaskExecutor("Op1", clock), new TaskExecutor("Op2", clock), new TaskExecutor("Op3", clock) };
        foreach (var o in ops) d.Add(o);
        var m = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(1), new ConstantRandomProcess(1), new ConstantRandomProcess(1) }, "M", clock);
        var q = new ItemsQueue(1, "Q", clock);
        var s = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(10) }, "S", clock);
        var sink = new Sink("Sink", clock);
        GeneralLink.CreateLink(new Station(clock, "Up"), new List<Element> { m });
        var link = ResourceTransportLink.Create(m, new[] { q }, new StationResources(d));
        link.TravelTime = (item, dest) => 1;
        GeneralLink.CreateLink(q, new List<Element> { s });
        GeneralLink.CreateLink(s, new List<Element> { sink });
        foreach (var e in new Element[] { m, q, s, sink }.Concat(ops)) e.Start();
        d.Start();
        for (int i = 0; i < 3; i++) m.Receive(new Item(0));
        Schedule(clock, 1.5, () => Check(link.InTransit == 1 && ops.Count(o => !o.IsAvailable) == 1, "one move for one free place"));
        clock.AdvanceClock(40);
        Check(sink.GetStatsInputCount() == 3, $"all three through ({sink.GetStatsInputCount()})");
        Check(ops.All(o => o.GetTimeInState(ResourceStates.HELD) == 0), "nobody waited at a full destination (room was checked first)");

        // Another upstream fills the destination while the operator travels: it waits HELD until there is room.
        clock = new SimClock(1);
        d = new ResourceDispatcher("Team", clock);
        var op = new TaskExecutor("Op", clock);
        d.Add(op);
        m = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(1) }, "M", clock);
        q = new ItemsQueue(1, "Q", clock);
        s = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(10) }, "S", clock);
        sink = new Sink("Sink", clock);
        var other = new ReleaseSource("Other", clock);
        GeneralLink.CreateLink(new Station(clock, "Up"), new List<Element> { m });
        link = ResourceTransportLink.Create(m, new[] { q }, new StationResources(d));
        link.TravelTime = (item, dest) => 2;
        GeneralLink.CreateLink(other, new List<Element> { q });
        GeneralLink.CreateLink(q, new List<Element> { s });
        GeneralLink.CreateLink(s, new List<Element> { sink });
        foreach (var e in new Element[] { m, q, s, sink, other, op }) e.Start();
        d.Start();
        other.Enqueue(new Item(0));                                // S busy 0 → 10, Q empty
        m.Receive(new Item(0));                                    // done at 1, carried 1 → 3
        Schedule(clock, 2, () => other.Enqueue(new Item(0)));      // fills Q at 2
        clock.AdvanceClock(40);
        Near(op.GetTimeInState(ResourceStates.HELD), 7, "held at the full destination from 3 until S takes from Q at 10");
        Check(sink.GetStatsInputCount() == 3 && op.IsAvailable, "everything delivered, operator free");
    }

    // A — B — C on a line, 10 m per track, two-way.
    static void TestTransportRoomOverLinks()
    {
        // Four origins, each with its own transport link into one queue of 1, carried by a shared team of two that also
        // works the station after the queue. Counted per link every link promised the queue's one
        // place: two operators parked their loads HELD at the full queue and the station waited for an operator forever.
        var clock = new SimClock(1);
        var d = new ResourceDispatcher("Team", clock);
        var ops = new[] { new TaskExecutor("Op1", clock), new TaskExecutor("Op2", clock) };
        foreach (var o in ops) d.Add(o);
        var q = new ItemsQueue(1, "Q", clock);
        var s = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(5) }, "S", clock) { Resources = new StationResources(d) };
        var sink = new Sink("Sink", clock);
        var origins = new List<MultiServer>();
        var links = new List<ResourceTransportLink>();
        for (int i = 0; i < 4; i++)
        {
            var m = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(1) }, "M" + i, clock);
            GeneralLink.CreateLink(new Station(clock, "Up" + i), new List<Element> { m });
            var l = ResourceTransportLink.Create(m, new[] { q }, new StationResources(d));
            l.TravelTime = (item, dest) => 1;
            origins.Add(m); links.Add(l);
        }
        GeneralLink.CreateLink(q, new List<Element> { s });
        GeneralLink.CreateLink(s, new List<Element> { sink });
        foreach (var e in new Element[] { q, s, sink }.Concat(origins).Concat(ops)) e.Start();
        d.Start();
        foreach (var m in origins) m.Receive(new Item(0));
        Schedule(clock, 1.5, () => Check(links.Sum(l => l.InTransit) == 1 && q.RoomPromised == 1,
                                         $"one load on its way for the one free place, over the four links ({links.Sum(l => l.InTransit)} on the way, {q.RoomPromised} promised)"));
        clock.AdvanceClock(100);
        Check(sink.GetStatsInputCount() == 4, $"all four through, no deadlock ({sink.GetStatsInputCount()})");
        Check(ops.All(o => o.GetTimeInState(ResourceStates.HELD) == 0), "nobody parked a load at a full queue");
        Check(q.RoomPromised == 0 && links.All(l => l.InTransit == 0), "every promise released at its delivery");

        // Walking items: two origins walking into one queue of 1 promise its place once.
        clock = new SimClock(1);
        var net = Line("A", "B", "C");
        q = new ItemsQueue(1, "Q", clock) { Location = "C" };
        var end = new Sink("End", clock) { Location = "C" };
        var s2 = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(50) }, "S", clock) { Location = "C" };
        var w = new List<WalkLink>();
        var walkers = new List<MultiServer>();
        foreach (var at in new[] { "A", "B" })
        {
            var m = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(1) }, "M" + at, clock) { Location = at };
            GeneralLink.CreateLink(new Station(clock, "Up" + at), new List<Element> { m });
            w.Add(WalkLink.Create(m, new[] { q }, new NetworkTravel(net, 1)));
            walkers.Add(m);
        }
        GeneralLink.CreateLink(q, new List<Element> { s2 });
        GeneralLink.CreateLink(s2, new List<Element> { end });
        var busy = new ReleaseSource("Busy", clock);
        GeneralLink.CreateLink(busy, new List<Element> { s2 });
        foreach (var e in new Element[] { q, s2, end, busy }.Concat(walkers)) e.Start();
        busy.Enqueue(new Item(0));                                    // S busy 0 → 50: Q keeps what enters
        foreach (var m in walkers) m.Receive(new Item(0));
        Schedule(clock, 5, () => Check(w.Sum(l => l.Walks.Count) == 1 && q.RoomPromised == 1,
                                       $"one walks to the one free place ({w.Sum(l => l.Walks.Count)} walking, {q.RoomPromised} promised)"));
        Schedule(clock, 40, () => Check(q.GetQueueLength() == 1 && w.All(l => l.Walks.Count == 0), "nobody waits at the door of a full queue"));
        clock.AdvanceClock(200);
        Check(end.GetStatsInputCount() == 3 && q.RoomPromised == 0, $"all through, promises released ({end.GetStatsInputCount()})");
    }

    static void TestTransportPromiseOnPreemption()
    {
        // A spatial operator walks empty from A to the far origin at D (30 at speed 1) to carry its load to Q (at A, room 1);
        // at 5 an urgent station at A asks for it. Resume takes the empty move: it asks again, keeping its one promise at
        // Q, so a second origin at A cannot take that place meanwhile. Abort never takes a transport. Delivered, the
        // promise is released.
        foreach (var mode in new[] { PreemptMode.Resume, PreemptMode.Abort })
        {
            var clock = new SimClock(1);
            var net = Line("A", "B", "C", "D");
            var d = new ResourceDispatcher("Ops", clock);
            var op = new TaskExecutor("Op", clock, ResourceMode.Spatial) { HomeNode = "A", TravelModel = new NetworkTravel(net, 1) };
            d.Add(op);
            var q = new ItemsQueue(1, "Q", clock) { Location = "A" };
            var s = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(1000) }, "S", clock) { Location = "A" };
            var busy = new ReleaseSource("Busy", clock);
            var sink = new Sink("Sink", clock);
            var far = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(0) }, "Far", clock) { Location = "D" };
            var near = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(0) }, "Near", clock) { Location = "A" };
            GeneralLink.CreateLink(new Station(clock, "UpFar"), new List<Element> { far });
            GeneralLink.CreateLink(new Station(clock, "UpNear"), new List<Element> { near });
            var farLink = ResourceTransportLink.Create(far, new[] { q }, new StationResources(d));
            var nearLink = ResourceTransportLink.Create(near, new[] { q }, new StationResources(d));
            GeneralLink.CreateLink(q, new List<Element> { s });
            GeneralLink.CreateLink(busy, new List<Element> { s });
            GeneralLink.CreateLink(s, new List<Element> { sink });
            var urgentSink = new Sink("UrgentSink", clock);
            var urgent = PStation(clock, "Urgent", 1, d, 5, mode, urgentSink, "A");
            foreach (var e in new Element[] { q, s, busy, sink, far, near, urgent, urgentSink, op }) e.Start();
            d.Start();
            busy.Enqueue(new Item(0));                                // S busy: Q keeps the one load it gets
            var farItem = new Item(0);
            far.Receive(farItem);                                     // promised at Q at 0
            Schedule(clock, 1, () => near.Receive(new Item(0)));      // Q's place is promised: it waits in Near
            Schedule(clock, 5, () => urgent.Receive(new Item(0)));
            Schedule(clock, 8, () => Check(q.RoomPromised == 1 && q.IsRoomPromised(farItem) && farLink.InTransit == 1 && nearLink.InTransit == 0,
                                           $"{mode}: one promise at Q, the far load's ({q.RoomPromised} promised, near {nearLink.InTransit} on the way)"));
            clock.AdvanceClock(200);
            Check(q.GetStatsInputCount() == 1 && q.RoomPromised == 0 && farLink.InTransit == 0 && nearLink.InTransit == 0,
                  $"{mode}: the far load delivered, its promise released; the near one waits for room ({q.GetStatsInputCount()} in, {q.RoomPromised} promised)");
            Check(near.GetQueueLength() == 1 && op.GetTimeInState(ResourceStates.HELD) == 0, $"{mode}: the near load never left for a full queue");
            if (mode == PreemptMode.Abort) Check(op.Preemptions == 0, "Abort never takes a transport");
            else Check(op.Preemptions == 1, $"Resume took the empty move once ({op.Preemptions})");
        }
    }

    static void TestListAndTransportShareRoom()
    {
        // A queue of 1 (in front of a busy station) is fed by a transport link from M and pulls from a list that H pushes
        // to. Both count the room promised by the other: the list does not pull into a place a carrier is bringing a
        // load to, and a transport link does not promise a place a carried list transfer holds.
        foreach (bool listCarried in new[] { false, true })
        {
            var clock = new SimClock(1);
            var d = new ResourceDispatcher("Team", clock);
            var ops = new[] { new TaskExecutor("Op1", clock), new TaskExecutor("Op2", clock) };
            foreach (var o in ops) d.Add(o);
            var p = new ItemsQueue(1, "P", clock);
            var s = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(1000) }, "S", clock);
            var busy = new ReleaseSource("Busy", clock);
            var sink = new Sink("Sink", clock);
            var m = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(listCarried ? 1 : 0) }, "M", clock);
            var h = new ItemsQueue(10, "H", clock);
            GeneralLink.CreateLink(new Station(clock, "UpM"), new List<Element> { m });
            GeneralLink.CreateLink(new Station(clock, "UpH"), new List<Element> { h });
            var link = ResourceTransportLink.Create(m, new[] { p }, new StationResources(d));
            link.TravelTime = (item, dest) => 5;
            var list = new SimList("work", clock);
            var ll = new ListLink(list);
            ll.AddOrigin(h);
            ll.AddPuller(p);
            if (listCarried) ll.SetTransport(h, new StationResources(d)).TravelTime = (item, dest) => 5;
            GeneralLink.CreateLink(p, new List<Element> { s });
            GeneralLink.CreateLink(busy, new List<Element> { s });
            GeneralLink.CreateLink(s, new List<Element> { sink });
            foreach (var e in new Element[] { p, s, busy, sink, m, h }.Concat(ops)) e.Start();
            d.Start();
            ll.Start();
            busy.Enqueue(new Item(0));                                // S busy: P keeps the one load it gets
            string tag = listCarried ? "carried list" : "list";
            if (listCarried)
            {
                h.Receive(new Item(0));                               // pulled at 0: carried to P (0 → 5), promised there
                m.Receive(new Item(0));                               // done at 1: P's place is promised, it waits in M
                Schedule(clock, 3, () => Check(p.RoomPromised == 1 && link.InTransit == 0 && m.GetQueueLength() == 1,
                                               $"{tag}: the transport link does not promise the place the list transfer holds ({p.RoomPromised} promised, {link.InTransit} on the way)"));
            }
            else
            {
                m.Receive(new Item(0));                               // done at 0: carried to P (0 → 5), promised there
                Schedule(clock, 2, () => h.Receive(new Item(0)));     // listed: P's place is promised, it is not pulled
                Schedule(clock, 3, () => Check(p.RoomPromised == 1 && p.GetQueueLength() == 0 && h.GetQueueLength() == 1,
                                               $"{tag}: P does not pull into the place promised to the carried load ({p.RoomPromised} promised, P {p.GetQueueLength()}, H {h.GetQueueLength()})"));
            }
            clock.AdvanceClock(50);
            Check(p.GetQueueLength() == 1 && p.RoomPromised == 0 && link.InTransit == 0, $"{tag}: one load in P, nothing promised any more");
            Check(ops.All(o => o.GetTimeInState(ResourceStates.HELD) == 0), $"{tag}: no carrier waited at a full P");
            Check(m.GetQueueLength() + h.GetQueueLength() == 1, $"{tag}: the other load still waits upstream (M {m.GetQueueLength()}, H {h.GetQueueLength()})");
        }
    }

    static TransportNetwork Line(params string[] ids)
    {
        var net = new TransportNetwork();
        for (int i = 0; i < ids.Length; i++)
        {
            net.AddNode(ids[i], 10 * i, 0, 0);
            if (i > 0) net.AddTrack(ids[i - 1], ids[i], 10, true, TrackType.TravelPath);
        }
        return net;
    }

    sealed class OpenEnded : ITravelModel
    {
        public double Distance(string from, string to) => 1;
        public TravelPlan Plan(TaskExecutor e, string from, string to) => new TravelPlan { Duration = double.NaN };
    }

    static void TestNetworkTravel()
    {
        var clock = new SimClock(1);
        var agv = new TaskExecutor("AGV", clock, ResourceMode.Spatial) { HomeNode = "A", TravelModel = new NetworkTravel(Line("A", "B", "C"), 2) };
        agv.Start();
        TravelLeg seen = null;
        agv.TravelStarted += (e, leg) => seen = leg;
        agv.Execute(new TaskSequence(TaskType.Transport).Travel("C"));
        Check(seen != null && string.Join(",", seen.Route) == "A,B,C", "route A,B,C");
        Near(seen.EndTime - seen.StartTime, 10, "20 m at 2 m/s");
        Check(agv.CurrentLeg == seen && agv.CurrentState == ResourceStates.TRAVELING_EMPTY, "travelling empty, leg exposed");
        clock.AdvanceClock(20);
        Check(agv.Location == "C" && agv.CurrentLeg == null && agv.IsAvailable, "at C, no leg");
        Near(agv.DistanceTo("A"), 20, "distance back to A");

        var walker = new TaskExecutor("W", clock, ResourceMode.Spatial) { HomeNode = "A", TravelModel = new OpenEnded() };
        walker.Start();
        bool done = false;
        var t = new TaskSequence(TaskType.Transport).Travel("B").Callback(() => done = true);
        walker.Execute(t);
        clock.AdvanceClock(30);
        Check(!done && walker.CurrentLeg != null && walker.CurrentLeg.IsOpenEnded, "open-ended: waits for the arrival");
        Schedule(clock, 37, () => Check(walker.Arrive(), "Arrive ends the move"));
        clock.AdvanceClock(40);
        Check(done && walker.Location == "B" && !walker.Arrive(), "arrived at B at 37, next step ran; nothing more to end");
        Near(walker.GetTimeInState(ResourceStates.TRAVELING_EMPTY), 17, "travelled 20 → 37");
    }

    static void TestNearestResource()
    {
        var clock = new SimClock(1);
        var net = Line("A", "B", "C", "D");
        var d = new ResourceDispatcher("Fleet", clock) { ResourceOrder = ListQuery.All.OrderBy("distance") };
        var far = new TaskExecutor("Far", clock, ResourceMode.Spatial) { HomeNode = "A", TravelModel = new NetworkTravel(net, 1) };
        var near = new TaskExecutor("Near", clock, ResourceMode.Spatial) { HomeNode = "C", TravelModel = new NetworkTravel(net, 1) };
        foreach (var e in new[] { far, near }) { e.Start(); d.Add(e); }
        d.Start();
        TaskExecutor got = null;
        var r = new ResourceRequest(null, TaskType.Transport, (q, g) => got = g[0]) { Location = "D" };
        d.Request(r);
        Check(got == near, $"the nearest one to D ({got?.Name})");
        Near(near.GetListNumber("distance"), 10, "distance field measured to the request");

        // Without a rule: FIFO (longest idle), whatever the distance.
        var d2 = new ResourceDispatcher("Fleet2", clock);
        var a = new TaskExecutor("First", clock, ResourceMode.Spatial) { HomeNode = "A", TravelModel = new NetworkTravel(net, 1) };
        var b = new TaskExecutor("Second", clock, ResourceMode.Spatial) { HomeNode = "D", TravelModel = new NetworkTravel(net, 1) };
        foreach (var e in new[] { a, b }) { e.Start(); d2.Add(e); }
        d2.Start();
        got = null;
        d2.Request(new ResourceRequest(null, TaskType.Transport, (q, g) => got = g[0]) { Location = "D" });
        Check(got == a, "no rule: longest idle first");
    }

    static void TestSpatialTransport()
    {
        var clock = new SimClock(1);
        var net = Line("A", "B", "C");
        var d = new ResourceDispatcher("Fleet", clock);
        var agv = new TaskExecutor("AGV", clock, ResourceMode.Spatial) { HomeNode = "C", TravelModel = new NetworkTravel(net, 1), LoadTime = 1, UnloadTime = 1 };
        d.Add(agv);
        var m = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(1) }, "M", clock) { Location = "A" };
        var q = new ItemsQueue(10, "Q", clock) { Location = "B" };
        GeneralLink.CreateLink(new Station(clock, "Up"), new List<Element> { m });
        var link = ResourceTransportLink.Create(m, new[] { q }, new StationResources(d));
        var sink = new Sink("Sink", clock);
        GeneralLink.CreateLink(q, new List<Element> { sink });
        foreach (var e in new Element[] { m, q, sink, agv }) e.Start();
        d.Start();
        m.Receive(new Item(0));
        // done at 1; AGV C → A (20) until 21, load until 22, A → B (10) until 32, unload until 33.
        Schedule(clock, 32.5, () => Check(sink.GetStatsInputCount() == 0 && agv.CurrentState == ResourceStates.UNLOADING, "unloading at B"));
        clock.AdvanceClock(40);
        Check(sink.GetStatsInputCount() == 1 && agv.Location == "B", "delivered at 33, AGV stays at B");
        Near(agv.GetTimeInState(ResourceStates.TRAVELING_EMPTY), 20, "empty C → A");
        Near(agv.GetTimeInState(ResourceStates.TRAVELING_LOADED), 10, "loaded A → B");

        // A spatial carrier between unplaced elements fails loudly.
        clock = new SimClock(1);
        d = new ResourceDispatcher("Fleet", clock);
        agv = new TaskExecutor("AGV", clock, ResourceMode.Spatial) { HomeNode = "A", TravelModel = new NetworkTravel(net, 1) };
        d.Add(agv);
        m = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(1) }, "M", clock);
        q = new ItemsQueue(10, "Q", clock);
        GeneralLink.CreateLink(new Station(clock, "Up"), new List<Element> { m });
        ResourceTransportLink.Create(m, new[] { q }, new StationResources(d));
        GeneralLink.CreateLink(q, new List<Element> { new Sink("Sink", clock) });
        foreach (var e in new Element[] { m, q, agv }) e.Start();
        d.Start();
        m.Receive(new Item(0));
        bool threw = false;
        try { clock.AdvanceClock(5); } catch (InvalidOperationException ex) { threw = ex.Message.Contains("location"); }
        Check(threw, "no location → clear error");
    }

    static void TestStorageMoves()
    {
        var clock = new SimClock(1);
        var net = Line("D", "L1", "L2");
        var d = new ResourceDispatcher("Cranes", clock);
        var crane = new TaskExecutor("Crane", clock, ResourceMode.Spatial) { HomeNode = "D", TravelModel = new NetworkTravel(net, 1), LoadTime = 1, UnloadTime = 1 };
        d.Add(crane);
        var storage = new StorageSystem("Store", clock) { Location = "D", Transport = new StationResources(d) };
        storage.AddLane(new StorageLane("lane1", new Coordinate(10, 0, 0), 2, AccessDiscipline.Lifo, SkuConstraint.Mixed, "L1"));
        storage.AddLane(new StorageLane("lane2", new Coordinate(20, 0, 0), 2, AccessDiscipline.Lifo, SkuConstraint.Mixed, "L2"));
        var sink = new Sink("Sink", clock);
        GeneralLink.CreateLink(storage, new List<Element> { sink });
        foreach (var e in new Element[] { storage, sink, crane }) e.Start();
        d.Start();
        var first = new Item(0); var second = new Item(0);
        storage.Receive(first); storage.Receive(second);           // both in lane1 (first at the back)
        double at = double.NaN;
        Check(storage.RequestRetrieval(ListQuery.All.Where(e => e.Item == first), i => at = clock.GetSimulationTime()), "retrieval accepted");
        clock.AdvanceClock(200);
        // blocker: D → L1 (10) 10, load 11, L1 → L2 (10) 21, unload 22; target: L2 → L1 32, load 33, L1 → D 43, unload 44.
        Near(at, 44, "relocation then retrieval, carried by the crane");
        Check(storage.TotalRelocations == 1 && sink.GetStatsInputCount() == 1 && crane.Location == "D", "one relocation, item out, crane at D");
    }

    static void TestStorageLaneWithoutNode()
    {
        // the crane parks at H, 10 from the rack's location D; the lane has no node: the retrieval goes H → D (10), load 1,
        // D → D, unload 1 = 12 (before B2, instantaneous)
        var clock = new SimClock(1);
        var net = Line("H", "D");
        var d = new ResourceDispatcher("Cranes", clock);
        var crane = new TaskExecutor("Crane", clock, ResourceMode.Spatial) { HomeNode = "H", TravelModel = new NetworkTravel(net, 1), LoadTime = 1, UnloadTime = 1 };
        d.Add(crane);
        var storage = new StorageSystem("Store", clock) { Location = "D", Transport = new StationResources(d) };
        storage.AddLane(new StorageLane("lane1", new Coordinate(10, 0, 0), 2, AccessDiscipline.Lifo, SkuConstraint.Mixed, null));
        var sink = new Sink("Sink", clock);
        GeneralLink.CreateLink(storage, new List<Element> { sink });
        foreach (var e in new Element[] { storage, sink, crane }) e.Start();
        d.Start();
        var item = new Item(0);
        storage.Receive(item);
        double at = double.NaN;
        Check(storage.NodeOf(storage.Lanes[0]) == "D", "the lane's node is the storage's location");
        Check(storage.RequestRetrieval(ListQuery.All.Where(e => e.Item == item), i => at = clock.GetSimulationTime()), "retrieval accepted");
        clock.AdvanceClock(100);
        Near(at, 12, "H → D 10, load 1, unload 1");
        Check(crane.Location == "D", "the crane ends at the rack");
    }

    static void TestMatrixAndStops()
    {
        var clock = new SimClock(1);
        var m = new DistanceMatrix().Set("H", "S1", 5).Set("S1", "S2", 6);
        var walker = new TaskExecutor("W", clock, ResourceMode.Spatial) { HomeNode = "H", TravelModel = new MatrixTravel(m, 0.5) };
        walker.Start();
        Near(walker.DistanceTo("S1"), 5, "H → S1");
        Near(m.Distance("S2", "S1"), 6, "symmetric: reverse pair");
        Check(double.IsPositiveInfinity(m.Distance("H", "S2")), "missing pair: unreachable");
        walker.Execute(new TaskSequence(TaskType.Transport).Travel("S1").Travel("S2"));
        var leg = walker.CurrentLeg;
        Check(leg != null && string.Join(",", leg.Route) == "H,S1", "straight route H → S1");
        Near(leg.EndTime, 10, "5 at 0.5 per time unit");
        StopToken stop = null;
        Schedule(clock, 4, () => stop = walker.Stop(new StopRequest(ElementState.STOPPED, StopMode.Immediate)));
        Schedule(clock, 7, () => { Near(leg.Fraction(clock.GetSimulationTime()), 0.4, "frozen at 40 % while stopped"); walker.Resume(stop); });
        clock.AdvanceClock(8);
        Near(leg.StartTime, 3, "start shifted by the 3-unit stop");
        Near(leg.EndTime, 13, "end shifted by the stop");
        Near(leg.Fraction(8), 0.5, "continues from where it stopped");
        clock.AdvanceClock(40);
        Check(walker.Location == "S2" && walker.IsAvailable, "S1 at 13, then S2 at 25");
        var lost = new TaskExecutor("L", clock, ResourceMode.Spatial) { HomeNode = "H", TravelModel = new MatrixTravel(m, 1) };
        lost.Start();
        bool threw = false;
        try { lost.Execute(new TaskSequence(TaskType.Transport).Travel("S2")); } catch (InvalidOperationException ex) { threw = ex.Message.Contains("matrix"); }
        Check(threw, "H → S2 is not in the matrix: fails loudly");
    }

    static void TestOperatorWalks()
    {
        var clock = new SimClock(1);
        var m = new DistanceMatrix().Set("H", "S", 4);
        var d = new ResourceDispatcher("Ops", clock);
        var op = new TaskExecutor("Op", clock, ResourceMode.Spatial) { HomeNode = "H", TravelModel = new MatrixTravel(m, 1) };
        d.Add(op);
        var s = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(2) }, "S", clock) { Location = "S" };
        s.Resources = new StationResources(d);
        var sink = new Sink("Sink", clock);
        GeneralLink.CreateLink(new Station(clock, "Up"), new List<Element> { s });
        GeneralLink.CreateLink(s, new List<Element> { sink });
        foreach (var e in new Element[] { s, sink, op }) e.Start();
        d.Start();
        s.Receive(new Item(0));
        Schedule(clock, 3, () => Check(op.CurrentState == ResourceStates.TRAVELING_EMPTY && s.CurrentState == ElementState.WAITING_FOR_RESOURCE, "walking; the station waits"));
        clock.AdvanceClock(20);
        Check(sink.GetStatsInputCount() == 1 && op.Location == "S", "processed after the walk, operator stays at S");
        Near(s.GetTimeInState(ElementState.WAITING_FOR_RESOURCE), 4, "waited for the 4-unit walk");
        Near(op.GetTimeInState(ElementState.PROCESSING), 2, "then processed 2");
        s.Receive(new Item(0));
        clock.AdvanceClock(30);
        Near(s.GetTimeInState(ElementState.WAITING_FOR_RESOURCE), 4, "already there: no walk the second time");
    }

    static void TestZeroLengthWalkStartsOnce()
    {
        // two operators whose walk to the station takes no time: the travel ends inside its own start, and the
        // process must still start once, after both have their task
        var clock = new SimClock(1);
        var m = new DistanceMatrix().Set("H", "S", 0);
        var d = new ResourceDispatcher("Ops", clock);
        var ops = new[]
        {
            new TaskExecutor("Op1", clock, ResourceMode.Spatial) { HomeNode = "H", TravelModel = new MatrixTravel(m, 1) },
            new TaskExecutor("Op2", clock, ResourceMode.Spatial) { HomeNode = "H", TravelModel = new MatrixTravel(m, 1) },
        };
        foreach (var op in ops) d.Add(op);
        var s = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(2) }, "S", clock) { Location = "S" };
        s.Resources = new StationResources(d, new ResourceRequirement(2));
        var sink = new Sink("Sink", clock);
        GeneralLink.CreateLink(new Station(clock, "Up"), new List<Element> { s });
        GeneralLink.CreateLink(s, new List<Element> { sink });
        foreach (var e in new Element[] { s, sink, ops[0], ops[1] }) e.Start();
        d.Start();
        s.Receive(new Item(0));
        clock.AdvanceClock(20);
        Check(sink.GetStatsInputCount() == 1, $"one item out ({sink.GetStatsInputCount()})");
        Near(s.GetTimeInState(ElementState.PROCESSING), 2, "processed once, for 2");
        Check(ops.All(o => o.TasksDone == 1 && o.IsAvailable), $"each operator did one task and is free ({ops[0].TasksDone}, {ops[1].TasksDone})");
    }

    static void TestAfterCurrentStopWaitsForTask()
    {
        // the operator is held by a 10-unit process from t=0; a shift end (AfterCurrent) at t=2 must show at t=10,
        // when the process (its task) ends, not at once
        var clock = new SimClock(1);
        var d = new ResourceDispatcher("Ops", clock);
        var op = new TaskExecutor("Op", clock);
        d.Add(op);
        var s = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(10) }, "S", clock);
        s.Resources = new StationResources(d);
        var sink = new Sink("Sink", clock);
        GeneralLink.CreateLink(new Station(clock, "Up"), new List<Element> { s });
        GeneralLink.CreateLink(s, new List<Element> { sink });
        foreach (var e in new Element[] { s, sink, op }) e.Start();
        d.Start();
        s.Receive(new Item(0));
        StopToken stop = null;
        Schedule(clock, 2, () => stop = op.Stop(new StopRequest(ElementState.STOPPED, StopMode.AfterCurrent)));
        Schedule(clock, 5, () => Check(op.CurrentState == ElementState.PROCESSING, $"still processing at t=5 ({op.CurrentState})"));
        Schedule(clock, 20, () => op.Resume(stop));
        clock.AdvanceClock(25);
        Near(op.GetTimeInState(ElementState.PROCESSING), 10, "processing for the whole 10-unit process");
        Near(op.GetTimeInState(ElementState.STOPPED), 10, "stopped from the end of the task (10) to the resume (20)");
        Check(sink.GetStatsInputCount() == 1, "the job finished");
    }

    static void TestOneTransportRequestPerItem()
    {
        // free abstract carriers, no load time: the item is loaded inside the server's own send and handed over just
        // after; meanwhile the server offers it again - it must not get a second carrier
        var clock = new SimClock(1);
        var d = new ResourceDispatcher("Movers", clock);
        var movers = new[] { new TaskExecutor("Mv1", clock), new TaskExecutor("Mv2", clock) };
        foreach (var mv in movers) d.Add(mv);
        var m = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(1), new ConstantRandomProcess(1) }, "M", clock);
        var q = new ItemsQueue(10, "Q", clock);
        GeneralLink.CreateLink(new Station(clock, "Up"), new List<Element> { m });
        var link = ResourceTransportLink.Create(m, new List<Element> { q }, new StationResources(d));
        link.TravelTime = (it, dest) => 2;
        foreach (var e in new Element[] { m, q, movers[0], movers[1] }) e.Start();
        d.Start();
        link.Reset();
        m.Receive(new Item(0)); m.Receive(new Item(0));
        clock.AdvanceClock(10);
        Check(q.GetStatsInputCount() == 2, $"delivered once each ({q.GetStatsInputCount()})");
        Check(d.Served == 2, $"one transport request per item ({d.Served})");
        Check(movers.Sum(x => x.TasksDone) == 2, $"one carrier worked ({movers[0].TasksDone} + {movers[1].TasksDone})");
        Check(link.InTransit == 0, $"nothing left on its way ({link.InTransit})");
    }

    static void TestQueueOriginUsesEveryCarrier()
    {
        // Five items wait in the origin, three free carriers, 10 per move: three travel at once (the origin offered only
        // its head, and the next only after a delivery: one carrier at a time). Order kept; one request per item.
        foreach (string kind in new[] { "queue", "lane", "delay" })
        {
            var clock = new SimClock(1);
            var d = new ResourceDispatcher("Trucks", clock);
            var trucks = new[] { new TaskExecutor("T1", clock), new TaskExecutor("T2", clock), new TaskExecutor("T3", clock) };
            foreach (var t in trucks) d.Add(t);
            Element origin = kind == "queue" ? new ItemsQueue(20, "Q", clock)
                           : kind == "lane" ? new LengthLimitedQueue("L", clock, 50)
                           : (Element)new Delay(new ConstantRandomProcess(0), "D", clock);
            var sink = new Sink("Sink", clock);
            var link = ResourceTransportLink.Create(origin, new[] { sink }, new StationResources(d));
            link.TravelTime = (it, dest) => 10;
            foreach (var e in new Element[] { origin, sink }.Concat(trucks)) e.Start();
            d.Start();
            link.Reset();
            var items = Enumerable.Range(0, 5).Select(i => new Item(0)).ToList();
            foreach (var it in items) origin.Receive(it);
            Schedule(clock, 11, () => Check(sink.GetStatsInputCount() == 3, $"{kind}: three carriers travelled at once ({sink.GetStatsInputCount()} delivered at t=11)"));
            clock.AdvanceClock(100);
            Check(sink.GetStatsInputCount() == 5 && origin.GetQueueLength() == 0, $"{kind}: all delivered ({sink.GetStatsInputCount()})");
            Check(d.Served == 5, $"{kind}: one transport request per item ({d.Served})");
            Check(trucks.All(t => t.TasksDone >= 1), $"{kind}: every truck worked ({string.Join(", ", trucks.Select(t => t.TasksDone))})");
            Near(sink.StatsCollector.LastEntryTime, 20, $"{kind}: the last two delivered by the second round");
        }

        // A destination with room for two: only two carriers are requested, the rest wait in the origin (FIFO).
        {
            var clock = new SimClock(1);
            var d = new ResourceDispatcher("Trucks", clock);
            var trucks = new[] { new TaskExecutor("T1", clock), new TaskExecutor("T2", clock), new TaskExecutor("T3", clock) };
            foreach (var t in trucks) d.Add(t);
            var q = new ItemsQueue(20, "Q", clock);
            var dest = new ItemsQueue(2, "Dest", clock);
            var link = ResourceTransportLink.Create(q, new[] { dest }, new StationResources(d));
            link.TravelTime = (it, to) => 10;
            foreach (var e in new Element[] { q, dest }.Concat(trucks)) e.Start();
            d.Start();
            link.Reset();
            var items = Enumerable.Range(0, 5).Select(i => new Item(0)).ToList();
            foreach (var it in items) q.Receive(it);
            clock.AdvanceClock(50);
            Check(dest.GetQueueLength() == 2 && q.GetQueueLength() == 3 && link.InTransit == 0, $"room for two: two carried, three wait (dest {dest.GetQueueLength()}, origin {q.GetQueueLength()})");
            Check(dest.GetItems().SequenceEqual(items.Take(2)), "the first two, in order");
            Check(d.Served == 2, $"two requests ({d.Served})");
        }
    }

    static void TestCarrierWaitsForStoppedOrigin()
    {
        // the carrier starts loading at t=1 (load 5); the server is stopped (output blocked) from 3 to 10: the item
        // leaves the server when the stop ends, not at 6
        var clock = new SimClock(1);
        var d = new ResourceDispatcher("Movers", clock);
        var mv = new TaskExecutor("Mv", clock) { LoadTime = 5 };
        d.Add(mv);
        var m = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(1) }, "M", clock);
        var q = new ItemsQueue(10, "Q", clock);
        GeneralLink.CreateLink(new Station(clock, "Up"), new List<Element> { m });
        var link = ResourceTransportLink.Create(m, new List<Element> { q }, new StationResources(d));
        foreach (var e in new Element[] { m, q, mv }) e.Start();
        d.Start();
        link.Reset();
        m.Receive(new Item(0));
        StopToken stop = null;
        Schedule(clock, 3, () => stop = m.Stop(new StopRequest(ElementState.STOPPED, StopMode.Immediate)));
        Schedule(clock, 8, () => Check(m.GetQueueLength() == 1 && q.GetStatsInputCount() == 0, $"still in the stopped server at t=8 (server {m.GetQueueLength()}, queue {q.GetStatsInputCount()})"));
        Schedule(clock, 10, () => m.Resume(stop));
        clock.AdvanceClock(20);
        Check(q.GetStatsInputCount() == 1 && m.GetQueueLength() == 0, $"delivered after the stop (queue {q.GetStatsInputCount()})");
        Check(mv.IsAvailable, "carrier free again");
    }

    static void TestStorageOutboundWaits()
    {
        // three instant retrievals into a 1-place queue in front of a slow server: the third is refused at first and
        // must wait in the storage (counted there), not vanish
        var clock = new SimClock(1);
        var storage = new StorageSystem("Store", clock);
        storage.AddLane(new StorageLane("lane1", new Coordinate(0, 0, 0), 5, AccessDiscipline.Direct, SkuConstraint.Mixed));
        var q = new ItemsQueue(1, "Q", clock);
        var m = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(10) }, "M", clock);
        var sink = new Sink("Sink", clock);
        GeneralLink.CreateLink(new Station(clock, "Up"), new List<Element> { storage });
        GeneralLink.CreateLink(storage, new List<Element> { q });
        GeneralLink.CreateLink(q, new List<Element> { m });
        GeneralLink.CreateLink(m, new List<Element> { sink });
        foreach (var e in new Element[] { storage, q, m, sink }) e.Start();
        for (int i = 0; i < 3; i++) storage.Receive(new Item(0));
        int retrieved = 0;
        for (int i = 0; i < 3; i++) storage.RequestRetrieval(null, it => retrieved++);
        Check(storage.GetQueueLength() == 1 && retrieved == 2, $"the refused one waits in the storage ({storage.GetQueueLength()} there, {retrieved} out)");
        clock.AdvanceClock(50);
        Check(sink.GetStatsInputCount() == 3 && retrieved == 3 && storage.GetQueueLength() == 0, $"all three out in the end ({sink.GetStatsInputCount()})");

        // carried out by a transport team: no failed hand-over
        clock = new SimClock(1);
        var d = new ResourceDispatcher("Movers", clock);
        var mv = new TaskExecutor("Mv", clock) { LoadTime = 1 };
        d.Add(mv);
        storage = new StorageSystem("Store", clock);
        storage.AddLane(new StorageLane("lane1", new Coordinate(0, 0, 0), 5, AccessDiscipline.Direct, SkuConstraint.Mixed));
        sink = new Sink("Sink", clock);
        GeneralLink.CreateLink(new Station(clock, "Up"), new List<Element> { storage });
        var link = ResourceTransportLink.Create(storage, new List<Element> { sink }, new StationResources(d));
        link.TravelTime = (it, dest) => 3;
        foreach (var e in new Element[] { storage, sink, mv }) e.Start();
        d.Start(); link.Reset();
        storage.Receive(new Item(0)); storage.Receive(new Item(0));
        storage.RequestRetrieval(null, null); storage.RequestRetrieval(null, null);
        clock.AdvanceClock(50);
        Check(sink.GetStatsInputCount() == 2 && storage.GetQueueLength() == 0, $"both carried out ({sink.GetStatsInputCount()})");
    }

    static void TestStorageLaneChangesTold()
    {
        // a view lays out only the lanes the storage names: each change of a lane's contents is told, once, with its lane
        var clock = new SimClock(1);
        var storage = new StorageSystem("Store", clock);
        foreach (var id in new[] { "a", "b", "c" })
            storage.AddLane(new StorageLane(id, new Coordinate(0, 0, 0), 3, AccessDiscipline.Direct, SkuConstraint.Mixed));
        storage.SetInitialContents(new[] { new InitialLoad { LaneId = "a" }, new InitialLoad { LaneId = "c" }, new InitialLoad { LaneId = "c" } });
        var told = new List<string>();
        storage.LaneContentsChanged += lane => told.Add(lane.LaneId);

        storage.Start();
        Check(string.Join(",", told) == "a,c,c", $"one per load of the stock at time 0, naming its lane ({string.Join(",", told)})");
        told.Clear();
        var tote = new Item(0);
        storage.Receive(tote);
        Check(told.Count == 1 && storage.GetLane(told[0]).Contents.Any(r => r.Item == tote),
              $"a put-away names its lane ({string.Join(",", told)})");
        told.Clear();
        storage.RequestRetrieval(null, null);
        Check(told.Count == 1, $"a retrieval names the lane it left ({string.Join(",", told)})");
        told.Clear();
        storage.Start();
        string all = string.Join(",", told);
        Check(told.Count > 3 && all.EndsWith("a,c,c") && told.Take(told.Count - 3).Distinct().Count() == told.Count - 3,
              $"a reset names each lane it empties once, then the stock at time 0 again ({all})");
    }

    static void TestStorageConcurrentRetrievals()
    {
        var clock = new SimClock(1);
        var net = Line("D", "L1", "L2");
        var d = new ResourceDispatcher("Cranes", clock);
        var crane = new TaskExecutor("Crane", clock, ResourceMode.Spatial) { HomeNode = "D", TravelModel = new NetworkTravel(net, 1), LoadTime = 1, UnloadTime = 1 };
        d.Add(crane);
        var storage = new StorageSystem("Store", clock) { Location = "D", Transport = new StationResources(d) };
        storage.AddLane(new StorageLane("lane1", new Coordinate(10, 0, 0), 3, AccessDiscipline.Direct, SkuConstraint.Mixed, "L1"));
        var sink = new Sink("Sink", clock);
        GeneralLink.CreateLink(storage, new List<Element> { sink });
        foreach (var e in new Element[] { storage, sink, crane }) e.Start();
        d.Start();
        var a = new Item(0); var b = new Item(0);
        storage.Receive(a); storage.Receive(b);
        var got = new List<Item>();
        // two "oldest" requests back to back: the second must not pick the item the first is already fetching
        Check(storage.RequestRetrieval(null, got.Add) && storage.RequestRetrieval(null, got.Add), "both requests accepted");
        clock.AdvanceClock(200);
        Check(got.Count == 2 && got[0] == a && got[1] == b, $"a then b, each once ({got.Count})");
        Check(storage.TotalRetrievals == 2 && sink.GetStatsInputCount() == 2, "two retrievals, two items out");

        // LIFO lane1 [y (face), x]; retrieving x relocates y to lane2 (1 place). While the crane works, a put-away
        // must neither take lane2's place (reserved for y) nor go into lane1 in front of x.
        clock = new SimClock(1);
        d = new ResourceDispatcher("Cranes", clock);
        crane = new TaskExecutor("Crane", clock, ResourceMode.Spatial) { HomeNode = "D", TravelModel = new NetworkTravel(net, 1), LoadTime = 1, UnloadTime = 1 };
        d.Add(crane);
        storage = new StorageSystem("Store", clock) { Location = "D", Transport = new StationResources(d) };
        storage.AddLane(new StorageLane("lane1", new Coordinate(10, 0, 0), 2, AccessDiscipline.Lifo, SkuConstraint.Mixed, "L1"));
        storage.AddLane(new StorageLane("lane2", new Coordinate(20, 0, 0), 1, AccessDiscipline.Lifo, SkuConstraint.Mixed, "L2"));
        sink = new Sink("Sink", clock);
        GeneralLink.CreateLink(storage, new List<Element> { sink });
        foreach (var e in new Element[] { storage, sink, crane }) e.Start();
        d.Start();
        var x = new Item(0); var y = new Item(0);
        storage.Receive(x); storage.Receive(y);
        Item out1 = null;
        Check(storage.RequestRetrieval(ListQuery.All.Where(e => e.Item == x), it => out1 = it), "retrieval of x accepted");
        bool accepted = true;
        Schedule(clock, 15, () => accepted = storage.Receive(new Item(0)));   // y is on its way to lane2
        clock.AdvanceClock(200);
        Check(!accepted, "the put-away during the retrieval is refused (lane2 reserved, lane1 being emptied)");
        Check(out1 == x && storage.TotalRelocations == 1, "x retrieved after y was relocated");
        Check(storage.GetLane("lane2").Count == 1 && storage.GetLane("lane2").Contents[0].Item == y, "y in lane2");
    }

    static TransportNetwork Points(params (string id, double x, double y)[] pts)
    {
        var net = new TransportNetwork();
        foreach (var p in pts) net.AddNode(p.id, p.x, p.y, 0);
        return net;
    }

    static void TestAxisTravel()
    {
        Near(AxisTravel.AxisTime(10, 2, 1), 7, "trapezoid: 10/2 + 2/1");
        Near(AxisTravel.AxisTime(2, 2, 1), 2 * Math.Sqrt(2), "triangle: never reaches top speed");
        Near(AxisTravel.AxisTime(-6, 3, 0), 2, "no acceleration: d / v, either direction");
        Check(double.IsPositiveInfinity(AxisTravel.AxisTime(1, 0, 0)), "an axis without speed cannot move");
        var pts = Points(("A", 0, 0), ("B", 6, 2));
        var together = new AxisTravel(pts, new[] { 2.0, 1.0, 0.0 });
        var oneByOne = new AxisTravel(pts, new[] { 2.0, 1.0, 0.0 }, sequential: true);
        Near(together.Distance("A", "B"), 3, "together: the slowest axis (x 3, y 2)");
        Near(oneByOne.Distance("A", "B"), 5, "one after the other: 3 + 2");
        var clock = new SimClock(1);
        var crane = new TaskExecutor("Crane", clock, ResourceMode.Spatial) { HomeNode = "A", TravelModel = together };
        crane.Start();
        crane.Execute(new TaskSequence(TaskType.Transport).Travel("B"));
        Near(crane.CurrentLeg.EndTime, 3, "planned 3");
        Near(crane.CurrentLeg.Distance, Math.Sqrt(40), "leg distance = straight line");
    }

    static void TestStraightTravel()
    {
        var pts = Points(("A", 0, 0), ("B", 3, 4));
        var straight = new StraightTravel(pts, 2.0);
        Near(straight.Distance("A", "B"), 5, "Euclidean distance");
        Check(double.IsPositiveInfinity(straight.Distance("A", "nowhere")), "a missing point is unreachable");
        var clock = new SimClock(1);
        var agv = new TaskExecutor("AGV", clock, ResourceMode.Spatial) { HomeNode = "A", TravelModel = straight };
        agv.Start();
        agv.Execute(new TaskSequence(TaskType.Transport).Travel("B"));
        Near(agv.CurrentLeg.EndTime, 2.5, "time = distance / speed");
        Check(agv.CurrentLeg.Route.Count == 2 && agv.CurrentLeg.Path == null, "a straight leg: from and to, no path");
        clock.AdvanceClock(10);
        Check(agv.Location == "B", "arrived");
    }

    static void TestAsrs()
    {
        var clock = new SimClock(1);
        var pts = Points(("IO", 0, 0), ("R1", 0, 2), ("R2", 6, 0));
        var d = new ResourceDispatcher("Cranes", clock);
        var crane = new TaskExecutor("SRM", clock, ResourceMode.Spatial) { HomeNode = "IO", TravelModel = new AxisTravel(pts, new[] { 2.0, 1.0, 0.0 }), LoadTime = 1, UnloadTime = 1 };
        d.Add(crane);
        var storage = new StorageSystem("ASRS", clock) { Location = "IO", Transport = new StationResources(d) };
        storage.AddLane(new StorageLane("lane1", new Coordinate(0, 2, 0), 2, AccessDiscipline.Lifo, SkuConstraint.Mixed, "R1"));
        storage.AddLane(new StorageLane("lane2", new Coordinate(6, 0, 0), 2, AccessDiscipline.Lifo, SkuConstraint.Mixed, "R2"));
        var sink = new Sink("Sink", clock);
        GeneralLink.CreateLink(storage, new List<Element> { sink });
        foreach (var e in new Element[] { storage, sink, crane }) e.Start();
        d.Start();
        var first = new Item(0); var second = new Item(0);
        storage.Receive(first); storage.Receive(second);
        double at = double.NaN;
        storage.RequestRetrieval(ListQuery.All.Where(e => e.Item == first), i => at = clock.GetSimulationTime());
        clock.AdvanceClock(100);
        // blocker: IO → R1 2, load 3, R1 → R2 max(3, 2) = 3 → 6, unload 7; target: R2 → R1 10, load 11, R1 → IO 13, unload 14.
        Near(at, 14, "relocation + retrieval with axis times");
        Check(crane.Location == "IO" && storage.TotalRelocations == 1, "crane back at the I/O point");
    }

    // Crane at IO; lane1 at R1 (2 from IO), load / unload 1. A: taken in at 0, loaded 0 → 1 (the inbound point is free
    // again), IO → R1 3, unloaded 4: placed. B, offered at 0.5, waits upstream (inbound full); taken in at 1.5:
    // R1 → IO 6, load 7, IO → R1 9, unload 10.
    static void TestAsrsPutAway()
    {
        var clock = new SimClock(1);
        var pts = Points(("IO", 0, 0), ("R1", 0, 2), ("R2", 6, 0));
        var d = new ResourceDispatcher("Cranes", clock);
        var crane = new TaskExecutor("SRM", clock, ResourceMode.Spatial) { HomeNode = "IO", TravelModel = new AxisTravel(pts, new[] { 2.0, 1.0, 0.0 }), LoadTime = 1, UnloadTime = 1 };
        d.Add(crane);
        var storage = new StorageSystem("ASRS", clock) { Location = "IO", Transport = new StationResources(d), PutAwayByTransport = true };
        var lane1 = new StorageLane("lane1", new Coordinate(0, 2, 0), 2, AccessDiscipline.Lifo, SkuConstraint.Mixed, "R1");
        storage.AddLane(lane1);
        storage.AddLane(new StorageLane("lane2", new Coordinate(6, 0, 0), 2, AccessDiscipline.Lifo, SkuConstraint.Mixed, "R2"));
        foreach (var e in new Element[] { storage, crane }) e.Start();
        d.Start();
        var a = new Item(0); var b = new Item(0);
        Check(storage.Receive(a), "A taken in");
        Check(lane1.Count == 0 && lane1.FreeCapacity == 1 && storage.GetQueueLength() == 1 && storage.PutAwaysInProgress == 1,
              "A not in its lane yet, its place reserved, counted in the storage");
        Check(!storage.RequestRetrieval(null, null), "nothing retrievable before it is placed");
        Schedule(clock, 0.5, () => Check(!storage.CheckAvailability(b) && !storage.Receive(b), "inbound point taken: B waits upstream"));
        Schedule(clock, 1.5, () => Check(storage.Receive(b), "A loaded at 1: B taken in"));
        Schedule(clock, 3.5, () => Check(lane1.Count == 0 && crane.CurrentState == ResourceStates.UNLOADING, "A being unloaded"));
        Schedule(clock, 4.5, () => Check(lane1.Count == 1 && lane1.Contents[0].Item == a && storage.PutAwaysInProgress == 1, "A placed at 4"));
        clock.AdvanceClock(9.5);
        Check(lane1.Count == 1, "B not placed before 10");
        clock.AdvanceClock(20);
        Check(lane1.Count == 2 && lane1.Contents[0].Item == b && storage.PutAwaysInProgress == 0 && storage.GetQueueLength() == 2, "B placed at the face at 10");
        Near(crane.GetTimeInState(ResourceStates.TRAVELING_LOADED), 4, "two loaded trips of 2");
        Check(storage.RequestRetrieval(null, null), "stored loads retrievable");
    }

    // Lanes with room 1.0 × 1.5 × 1.2 (across, height, along) and an open top lane; loads with size labels.
    static void TestStoragePhysicalDimensions()
    {
        var clock = new SimClock(1);
        var storage = new StorageSystem("Rack", clock) { PhysicalDimensions = true };
        var low = new StorageLane("low", new Coordinate(0, 0, 0), 1, AccessDiscipline.Direct, SkuConstraint.Mixed) { SlotWidth = 1.0, SlotHeight = 1.5, SlotLength = 1.2 };
        var top = new StorageLane("top", new Coordinate(0, 3, 0), 1, AccessDiscipline.Direct, SkuConstraint.Mixed) { SlotWidth = 1.0, SlotLength = 1.2 };
        storage.AddLane(low); storage.AddLane(top);
        storage.Start();
        Item Load(double l, double w, double h)
        {
            var it = new Item(0);
            if (l > 0) it.SetLabelValue("length", l);
            if (w > 0) it.SetLabelValue("width", w);
            if (h > 0) it.SetLabelValue("height", h);
            return it;
        }
        var tall = Load(1.2, 0.8, 1.8);
        Check(!storage.Fits(low, tall) && storage.Fits(top, tall), "1.8 m high: not under the beam, fits the open top level");
        Check(storage.Receive(tall) && top.Count == 1, "stored on the top level");
        Check(!storage.CheckAvailability(Load(1.2, 0.8, 1.8)), "another tall one: no room");
        Check(!storage.CheckAvailability(Load(1.3, 0.8, 1.0)) && !storage.CheckAvailability(Load(1.2, 1.1, 1.0)), "too long / too wide: refused");
        Check(storage.Receive(Load(1.2, 0.8, 1.5)) && low.Count == 1, "exactly the room fits");
        var plain = new StorageSystem("Plain", clock);
        plain.AddLane(new StorageLane("low", new Coordinate(0, 0, 0), 1, AccessDiscipline.Direct, SkuConstraint.Mixed) { SlotHeight = 1.5 });
        plain.Start();
        Check(plain.Receive(Load(1.2, 0.8, 1.8)), "physical dimensions off: positions only");
        var unknown = new StorageSystem("Unknown", clock) { PhysicalDimensions = true };
        unknown.AddLane(new StorageLane("low", new Coordinate(0, 0, 0), 1, AccessDiscipline.Direct, SkuConstraint.Mixed) { SlotHeight = 1.5 });
        unknown.Start();
        Check(unknown.Receive(new Item(0)), "a load without size labels is not checked");
    }

    // Pass-through: loads released to the output connection after the dwell, one at a time; a store
    // (the default) keeps them; with a crane the release is its move to the outbound point.
    static void TestStorageMinimumDwell()
    {
        var clock = new SimClock(1);
        var storage = new StorageSystem("Rack", clock) { ReleaseAfterDwell = true, MinimumDwellTime = 10 };
        for (int i = 0; i < 3; i++) storage.AddLane(new StorageLane("L" + i, new Coordinate(i, 0, 0), 1, AccessDiscipline.Direct, SkuConstraint.Mixed));
        var outQ = new ItemsQueue(1, "Out", clock);
        GeneralLink.CreateLink(new Station(clock, "Up"), new List<Element> { storage });
        GeneralLink.CreateLink(storage, new List<Element> { outQ });
        foreach (var e in new Element[] { storage, outQ }) e.Start();
        Check(storage.Receive(new Item(0)), "A stored at 0");
        Schedule(clock, 2, () => Check(storage.Receive(new Item(0)), "B stored at 2"));
        Schedule(clock, 3, () => Check(storage.Receive(new Item(0)), "C stored at 3"));
        Schedule(clock, 9.5, () => Check(outQ.GetQueueLength() == 0 && storage.GetQueueLength() == 3, "nothing released before its dwell"));
        clock.AdvanceClock(10.5);
        Check(outQ.GetQueueLength() == 1 && storage.TotalRetrievals == 1 && storage.GetQueueLength() == 2, "A released at 10");
        clock.AdvanceClock(30);
        Check(storage.TotalRetrievals == 2 && storage.GetQueueLength() == 2, "the receiver is full: B waits at the outbound point");
        Check(storage.StoredItems.Count == 1, "C, due too, stays in its lane while B waits (one release at a time)");

        var store = new StorageSystem("Store", clock) { MinimumDwellTime = 10 };
        store.AddLane(new StorageLane("L", new Coordinate(0, 0, 0), 1, AccessDiscipline.Direct, SkuConstraint.Mixed));
        var sink = new ItemsQueue(10, "Sink", clock);
        GeneralLink.CreateLink(new Station(clock, "Up2"), new List<Element> { store });
        GeneralLink.CreateLink(store, new List<Element> { sink });
        foreach (var e in new Element[] { store, sink }) e.Start();
        store.Receive(new Item(0));
        clock.AdvanceClock(100);
        Check(sink.GetQueueLength() == 0 && store.GetQueueLength() == 1, "a store (release off) keeps its loads");

        // With a crane: due at 5, the crane travels IO → R1 (2), loads (1), back (2), unloads (1): out at 11.
        var clock2 = new SimClock(1);
        var pts = Points(("IO", 0, 0), ("R1", 0, 2));
        var d = new ResourceDispatcher("Cranes", clock2);
        var crane = new TaskExecutor("SRM", clock2, ResourceMode.Spatial) { HomeNode = "IO", TravelModel = new AxisTravel(pts, new[] { 2.0, 1.0, 0.0 }), LoadTime = 1, UnloadTime = 1 };
        d.Add(crane);
        var asrs = new StorageSystem("ASRS", clock2) { Location = "IO", Transport = new StationResources(d), ReleaseAfterDwell = true, MinimumDwellTime = 5 };
        asrs.AddLane(new StorageLane("lane1", new Coordinate(0, 2, 0), 1, AccessDiscipline.Direct, SkuConstraint.Mixed, "R1"));
        var outbound = new ItemsQueue(10, "Dock", clock2);
        GeneralLink.CreateLink(new Station(clock2, "Up3"), new List<Element> { asrs });
        GeneralLink.CreateLink(asrs, new List<Element> { outbound });
        foreach (var e in new Element[] { asrs, outbound, crane }) e.Start();
        d.Start();
        asrs.Receive(new Item(0));
        Schedule(clock2, 10.5, () => Check(outbound.GetQueueLength() == 0, "still on the crane at 10.5"));
        clock2.AdvanceClock(11.5);
        Check(outbound.GetQueueLength() == 1 && asrs.GetQueueLength() == 0, "released by the crane at 11");

        // Carried out by a transport team (a carrier's link, as a scene storage with a team): released too.
        var clock3 = new SimClock(1);
        var movers = new ResourceDispatcher("Movers", clock3);
        var mv = new TaskExecutor("Mv", clock3) { LoadTime = 1 };
        movers.Add(mv);
        var carried = new StorageSystem("Carried", clock3) { ReleaseAfterDwell = true, MinimumDwellTime = 5 };
        carried.AddLane(new StorageLane("L", new Coordinate(0, 0, 0), 2, AccessDiscipline.Direct, SkuConstraint.Mixed));
        var end = new Sink("End", clock3);
        GeneralLink.CreateLink(new Station(clock3, "Up4"), new List<Element> { carried });
        var carrierLink = ResourceTransportLink.Create(carried, new List<Element> { end }, new StationResources(movers));
        carrierLink.TravelTime = (it, dest) => 3;
        foreach (var e in new Element[] { carried, end, mv }) e.Start();
        movers.Start(); carrierLink.Reset();
        carried.Receive(new Item(0)); carried.Receive(new Item(0));
        clock3.AdvanceClock(50);
        Check(end.GetStatsInputCount() == 2 && carried.GetQueueLength() == 0, $"carried out after the dwell ({end.GetStatsInputCount()})");
    }

    static void TestGantryStacker()
    {
        var clock = new SimClock(1);
        var pts = Points(("K", 0, 0), ("P0", 4, 0), ("P1", 8, 0));
        var d = new ResourceDispatcher("Gantry", clock);
        var crane = new TaskExecutor("Gantry", clock, ResourceMode.Spatial) { HomeNode = "K", TravelModel = new AxisTravel(pts, new[] { 2.0, 2.0, 1.0 }), LoadTime = 1, UnloadTime = 1 };
        d.Add(crane);
        var st = new Stacker("St", clock, 2, 10) { PickLocation = "K", Resources = new StationResources(d) };
        st.Positions[0].Location = "P0"; st.Positions[1].Location = "P1";
        var sink = new Sink("Sink", clock);
        GeneralLink.CreateLink(new Station(clock, "Up"), new List<Element> { st });
        GeneralLink.CreateLink(st, new List<Element> { sink });
        foreach (var e in new Element[] { st, sink, crane }) e.Start();
        d.Start();
        st.Receive(new Item(0));
        // crane at K: load 0 → 1 (pick point free), K → P0 2 → 3, unload → 4: placed.
        Schedule(clock, 2, () => Check(st.PickItem == null && st.CycleInProgress && crane.CurrentState == ResourceStates.TRAVELING_LOADED, "pick point free, carrying"));
        Schedule(clock, 3.5, () => Check(st.ItemsStacked == 0, "not placed yet"));
        clock.AdvanceClock(4.5);
        Check(st.ItemsStacked == 1 && crane.Location == "P0" && crane.IsAvailable, "placed at 4 at P0; crane free");
        st.Receive(new Item(0));
        clock.AdvanceClock(20);
        // second: P0 → K 2, load 1, K → P0 2, unload 1 → 4.5 + 6 = 10.5
        Check(st.ItemsStacked == 2, "second placed");
        Near(crane.GetTimeInState(ResourceStates.TRAVELING_EMPTY), 2, "travelled back empty once");
        Near(crane.GetTimeInState(ResourceStates.TRAVELING_LOADED), 4, "two loaded moves of 2");
    }

    static void TestWalkGrid()
    {
        var open = WalkGrid.FromRows(0, 0, 1, new[] { ".....", ".....", "....." });
        Check(string.Join("/", open.ToRows()) == "...../...../.....", "rows round trip");
        var straight = open.FindPath(0, 0, 4, 0);
        Check(straight.Count == 2, $"open grid: smoothed to a straight segment ({straight.Count} points)");

        //   z=3  .....
        //   z=2  ..#..
        //   z=1  ..#..
        //   z=0  ..#..        a wall at x = 2, open at the top
        var wall = WalkGrid.FromRows(0, 0, 1, new[] { "..#..", "..#..", "..#..", "....." });
        Check(!wall.LineOfSight(0, 0, 4, 0), "the wall blocks the straight line");
        var around = wall.FindPath(0, 0, 4, 0);
        Check(around != null && around.Exists(c => c.z == 3), "goes around through the top row");
        for (int i = 1; i < around.Count; i++)
            Check(wall.LineOfSight(around[i - 1].x, around[i - 1].z, around[i].x, around[i].z), $"segment {i} is free");

        var closed = WalkGrid.FromRows(0, 0, 1, new[] { "..#..", "..#..", "..#.." });
        Check(closed.FindPath(0, 0, 4, 0) == null, "a full wall: unreachable");

        var corner = WalkGrid.FromRows(0, 0, 1, new[] { ".#", "#." });
        Check(corner.FindPath(0, 0, 1, 1) == null, "no squeezing diagonally between two blocked corners");

        Check(wall.NearestWalkable(2, 1, out int fx, out int fz) && wall.IsWalkable(fx, fz) && Math.Abs(fx - 2) == 1, "a blocked cell maps to a free neighbour");
    }

    static int Blocked(WalkGrid g) { int n = 0; foreach (var r in g.ToRows()) foreach (char c in r) if (c == '#') n++; return n; }

    // The four side faces of an upright box (no top, no bottom): a model drawn by its skin.
    static void AddWalls(WalkGridSolid s, double x0, double z0, double x1, double z1, double y0, double y1)
    {
        void Quad(double ax, double az, double bx, double bz)
        {
            s.AddTriangle(ax, y0, az, bx, y0, bz, bx, y1, bz);
            s.AddTriangle(ax, y0, az, bx, y1, bz, ax, y1, az);
        }
        Quad(x0, z0, x1, z0); Quad(x1, z0, x1, z1); Quad(x1, z1, x0, z1); Quad(x0, z1, x0, z0);
    }

    static void TestWalkGridSolids()
    {
        // a 10 × 10 grid of 1 m cells from (0, 0); band 0.05 … 1.85 m
        WalkGrid Fresh() => new WalkGrid(0, 0, 1, 10, 10);

        // a closed box (skin only) from (2.2, 2.2) to (5.8, 5.8): its walls and its inside block, cells 2..5 on both axes
        var g = Fresh();
        var box = new WalkGridSolid(g, 0.05, 1.85, 0);
        AddWalls(box, 2.2, 2.2, 5.8, 5.8, 0, 2);
        int newly = box.Apply();
        Check(newly == 16, $"the box blocks its 4 × 4 cells, inside too ({newly})");
        Check(!g.IsWalkable(3, 3) && !g.IsWalkable(4, 4), "the inside of a closed model is solid");
        Check(g.IsWalkable(1, 3) && g.IsWalkable(6, 3), "the cells beside it stay free");

        // the same box with someone standing inside: a room — its walls block, its inside stays free
        g = Fresh();
        box = new WalkGridSolid(g, 0.05, 1.85, 0);
        AddWalls(box, 2.2, 2.2, 5.8, 5.8, 0, 2);
        box.Apply(new HashSet<int> { 4 * g.Width + 4 });
        Check(g.IsWalkable(3, 3) && g.IsWalkable(4, 4) && !g.IsWalkable(2, 3), "a pocket with a work place inside is a room");

        // a U open towards +z: nothing closed in, its inside stays free
        g = Fresh();
        var u = new WalkGridSolid(g, 0.05, 1.85, 0);
        u.AddTriangle(2.2, 0, 2.2, 5.8, 0, 2.2, 5.8, 2, 2.2); u.AddTriangle(2.2, 0, 2.2, 5.8, 2, 2.2, 2.2, 2, 2.2);
        u.AddTriangle(2.2, 0, 2.2, 2.2, 0, 5.8, 2.2, 2, 5.8); u.AddTriangle(2.2, 0, 2.2, 2.2, 2, 5.8, 2.2, 2, 2.2);
        u.AddTriangle(5.8, 0, 2.2, 5.8, 0, 5.8, 5.8, 2, 5.8); u.AddTriangle(5.8, 0, 2.2, 5.8, 2, 5.8, 5.8, 2, 2.2);
        u.Apply();
        Check(g.IsWalkable(3, 4) && g.IsWalkable(4, 4) && !g.IsWalkable(3, 2) && !g.IsWalkable(2, 4), "an open booth keeps its inside free");

        // a floor marking (below the band) and a roof (above it) block nothing; a sloped face only where it is in the band
        g = Fresh();
        var flat = new WalkGridSolid(g, 0.05, 1.85, 0);
        flat.AddTriangle(0, 0.01, 0, 9, 0.01, 0, 9, 0.01, 9);
        flat.AddTriangle(0, 4, 0, 9, 4, 0, 9, 4, 9);
        Check(flat.MarkedCells == 0 && flat.Apply() == 0, "floor markings and roofs are not obstacles");
        var ramp = new WalkGridSolid(g, 0.05, 1.85, 0);
        ramp.AddTriangle(0.5, 0, 0.5, 9.5, 9, 0.5, 9.5, 9, 0.6);   // rises 1 m per metre along x: in the band from x ≈ 0.55 to 2.35
        ramp.Apply();
        Check(!g.IsWalkable(1, 0) && !g.IsWalkable(2, 0) && g.IsWalkable(4, 0), "a slope blocks only where it crosses the band");

        // clearance: the cell beside a thin wall is blocked once its grown square reaches the wall
        g = Fresh();
        var wall = new WalkGridSolid(g, 0.05, 1.85, 0.3);
        wall.AddTriangle(5.0, 0, 0.5, 5.0, 0, 9.5, 5.0, 2, 9.5);   // a wall on the border of columns 4 and 5
        wall.Apply();
        Check(!g.IsWalkable(4, 5) && !g.IsWalkable(5, 5) && g.IsWalkable(3, 5) && g.IsWalkable(6, 5),
              "a wall on a cell border closes both cells; the clearance reaches no further than it should");

        // a box given by its axes (a mesh that cannot be read), turned 45°
        g = Fresh();
        var turned = new WalkGridSolid(g, 0.05, 1.85, 0);
        double a = Math.Sqrt(0.5);
        turned.AddBox(5, 1, 5, new[] { 2 * a, 0, 2 * a }, new[] { 0, 1.0, 0 }, new[] { -0.3 * a, 0, 0.3 * a });
        turned.Apply();
        Check(!g.IsWalkable(5, 5) && !g.IsWalkable(3, 3) && !g.IsWalkable(6, 6) && g.IsWalkable(3, 6) && g.IsWalkable(6, 3),
              "a turned box blocks its diagonal strip, not the square around it");

        // a lane from a blocked work point to the nearest free cell: side to side, so A* can walk it
        g = WalkGrid.FromRows(0, 0, 1, new[] { ".......", ".#####.", ".#####.", ".#####.", "......." });
        Check(g.OpenTo(3.5, 2.5), "a blocked point opens a lane");
        var path = g.FindPath(0, 0, 3, 2);
        Check(path != null, "and the point is reachable through it");
        Check(Blocked(g) == 15 - 2, $"the lane opened only the cells to the edge ({15 - Blocked(g)} opened)");
        Check(!g.OpenTo(0.5, 0.5) && !g.OpenTo(-3, 0.5), "a free point or one outside the grid opens nothing");

        // a point inside a wall one cell thick: opening it would make a doorway joining both sides — refused
        g = WalkGrid.FromRows(0, 0, 1, new[] { ".....", ".....", "#####", ".....", "....." });
        Check(!g.OpenTo(2.5, 2.5) && !g.IsWalkable(2, 2) && g.FindPath(2, 0, 2, 4) == null, "no doorway through a thin wall");

        // several places inside one body: a lane is a free cell for the next, so they are opened in the order of their cells
        string Opened(IEnumerable<(double, double)> points)
        {
            var body = WalkGrid.FromRows(0, 0, 1, new[] { ".........", ".#######.", ".#######.", ".#######.", ".#######.", ".#######.", "........." });
            body.OpenTo(points);
            return string.Join("/", body.ToRows());
        }
        var places = new List<(double, double)> { (3.5, 3.5), (4.5, 3.5), (5.5, 2.5), (2.5, 4.5), (4.5, 4.5) };
        string inOrder = Opened(places);
        var orders = new List<string>();
        for (int k = 0; k < places.Count; k++)
        {
            places.Add(places[0]); places.RemoveAt(0);
            orders.Add(Opened(places));
            orders.Add(Opened(Enumerable.Reverse(places)));
        }
        Check(orders.TrueForAll(o => o == inOrder), "the rows do not depend on the order the places are given in");

        // a closed body standing across the grid's edge is solid inside up to the edge
        g = Fresh();
        var edge = new WalkGridSolid(g, 0.05, 1.85, 0);
        AddWalls(edge, -2.8, 3.2, 2.8, 6.8, 0, 2);   // its west half lies off the grid
        edge.Apply();
        Check(!g.IsWalkable(0, 4) && !g.IsWalkable(1, 5) && g.IsWalkable(3, 5), "the edge closes a body cut by it");
    }

    static void TestGridTravel()
    {
        var grid = WalkGrid.FromRows(0, 0, 1, new[] { "..#..", "..#..", "..#..", "....." });
        var pts = new TransportNetwork();
        pts.AddNode("A", 0.5, 0, 0.5); pts.AddNode("B", 4.5, 0, 0.5); pts.AddNode("C", 4.5, 0, 3.5);
        var gt = new GridTravel(grid, pts, 2);
        double dAB = gt.Distance("A", "B");
        Check(dAB > 4 + 1e-9 && dAB < 4 + 2 * 3 + 1e-9, $"around the wall: longer than straight, shorter than the box ({dAB:F2})");
        Near(gt.Distance("A", "B"), dAB, "cached, same value");
        Near(gt.Distance("B", "C"), 3, "straight when free");

        var clock = new SimClock(1);
        var walker = new TaskExecutor("W", clock, ResourceMode.Spatial) { HomeNode = "A", TravelModel = gt };
        walker.Start();
        walker.Execute(new TaskSequence(TaskType.Transport).Travel("B"));
        var leg = walker.CurrentLeg;
        Check(leg.Path != null && leg.Path.Count >= 3, "the leg carries the path points");
        Near(leg.Path[0].X, 0.5, "starts at A"); Near(leg.Path[leg.Path.Count - 1].X, 4.5, "ends at B");
        Near(leg.EndTime, dAB / 2, "time = length / speed");
        clock.AdvanceClock(100);
        Check(walker.Location == "B", "arrived");

        var shut = new GridTravel(WalkGrid.FromRows(0, 0, 1, new[] { "..#..", "..#.." }), pts, 1);
        Check(double.IsPositiveInfinity(shut.Distance("A", "B")), "no path: infinite distance");
        bool threw = false;
        try { shut.Plan(walker, "A", "B"); } catch (InvalidOperationException ex) { threw = ex.Message.Contains("walk grid"); }
        Check(threw, "planning it fails loudly");
    }

    // a forklift on a walk grid going to a rack level's point (3 m up) drives on the floor: every point of its path is at
    // the grid's height, and the length is the floor distance
    static void TestGridPathStaysOnTheFloor()
    {
        var grid = WalkGrid.FromRows(0, 0, 1, new[] { ".....", "....." });
        var pts = new TransportNetwork();
        pts.AddNode("Dock", 0.5, 0, 0.5); pts.AddNode("Level3", 4.5, 3, 0.5);
        var gt = new GridTravel(grid, pts, 2);
        Near(gt.Distance("Dock", "Level3"), 4, "the floor distance");
        var plan = gt.Plan(null, "Dock", "Level3");
        foreach (var w in plan.Path) Near(w.Y, grid.Y, "every point on the grid's floor");
        foreach (var w in gt.Plan(null, "Level3", "Dock").Path) Near(w.Y, grid.Y, "back down: on the floor too");
    }

    static void TestWalkGridFootfall()
    {
        var grid = WalkGrid.FromRows(0, 0, 1, new[] { ".....", "....." });
        Check(grid.Footfall.Factor == 1 && grid.Footfall.Width == 5 && grid.Footfall.Depth == 2, "a 1 m grid: a footfall cell per grid cell");
        var pts = new TransportNetwork();
        pts.AddNode("A", 0.5, 0, 0.5); pts.AddNode("B", 4.5, 0, 0.5);
        var gt = new GridTravel(grid, pts, 1) { Walker = "porters" };
        var clock = new SimClock(1);
        var walker = new TaskExecutor("W", clock, ResourceMode.Spatial) { HomeNode = "A", TravelModel = gt };
        walker.Start();
        walker.Execute(new TaskSequence(TaskType.Transport).Travel("B"));
        Check(grid.Footfall.Walkers.Count == 0, "a walk under way is not counted yet");
        clock.AdvanceClock(10);
        var w = grid.Footfall.Of(WalkGridFootfall.Team, "porters");
        Check(w != null && w.Walks == 1, "counted when it ends, under its team's name");
        for (int ix = 0; ix < 5; ix++) Check(w.Passes[ix] == 1, $"cell {ix} of the row walked: once ({w.Passes[ix]})");
        for (int ix = 0; ix < 5; ix++) Check(w.Passes[5 + ix] == 0 && w.Time[5 + ix] == 0, $"cell {ix} of the other row: never");
        Near(w.Time.Sum(), 4.0, "the walk's 4 time units are in its cells");
        Near(w.Time[0], 0.5, "half a cell at each end"); Near(w.Time[2], 1.0, "a whole cell in between"); Near(w.Time[4], 0.5, "half a cell at the end");
        Check(grid.Footfall.Of(WalkGridFootfall.Team, "nobody") == null && grid.Footfall.Of(WalkGridFootfall.Items, "porters") == null,
              "nobody else has counts");

        walker.Execute(new TaskSequence(TaskType.Transport).Travel("A"));
        clock.AdvanceClock(20);
        Check(w.Passes[0] == 2 && w.Passes[4] == 2 && w.Walks == 2, "back again: two passes");

        var crossed = new Dictionary<int, double>();
        double length = grid.Footfall.CellsAlong(new[] { new WayPoint(0.5, 0, 0.5), new WayPoint(4.5, 0, 1.5), new WayPoint(9, 0, 9) }, crossed);
        Check(crossed.ContainsKey(0) && crossed.ContainsKey(9), "a diagonal crosses the cells between its ends");
        Check(crossed.Keys.All(c => c >= 0 && c < 10), "points outside the grid are left out");
        Check(crossed.Values.Sum() < length, "and so is the length walked outside it");

        grid.Footfall.ResetStatistics();
        Check(w.Walks == 0 && w.Passes.All(p => p == 0) && w.Time.All(t => t == 0), "the warm-up forgets the walks");

        // footfall cells of whole grid cells: a 0.25 m grid counts in 1 m cells by default, a partial last cell included
        var fine = WalkGrid.FromRows(10, 20, 0.25, new[] { new string('.', 18), new string('.', 18), new string('.', 18), new string('.', 18), new string('.', 18) });
        Check(fine.Footfall.Factor == 4 && fine.Footfall.Width == 5 && fine.Footfall.Depth == 2, $"4 grid cells a side ({fine.Footfall.Factor}, {fine.Footfall.Width} x {fine.Footfall.Depth})");
        Near(fine.Footfall.CellSize, 1.0, "1 m"); Near(fine.Footfall.CenterX(0), 10.5, "its centre, x"); Near(fine.Footfall.CenterZ(1), 21.5, "its centre, z");
        fine.Footfall.Record(WalkGridFootfall.Team, "t", new[] { new WayPoint(10.1, 0, 20.1), new WayPoint(12.9, 0, 20.1) }, 28);
        var t = fine.Footfall.Of(WalkGridFootfall.Team, "t");
        Check(t.Passes[0] == 1 && t.Passes[1] == 1 && t.Passes[2] == 1 && t.Passes[3] == 0, "three 1 m cells crossed, each once however many grid cells");
        Near(t.Time[1], 10.0, "a metre of the 2.8 m walk: 10 of its 28 time units", 1e-6);
        fine.UseFootfallCell(0.5);
        Check(fine.Footfall.Factor == 2 && fine.Footfall.Walkers.Count == 0, "another footfall cell: counted anew");
        fine.UseFootfallCell(0.1);
        Check(fine.Footfall.Factor == 1, "never finer than the grid");
    }

    static void TestWalkGridFootfallResults()
    {
        SimuLean.Results.RunResults RunOf(SimuLean.Serialization.SimulationConfig c, double time, out SimuLean.Headless.HeadlessModelFactory model, bool footfall = true)
        {
            model = new SimuLean.Headless.HeadlessModelFactory(new SimClock(1), enableLogging: false);
            model.BuildModel(c);
            model.StartModel();
            model.Clock.AdvanceClock(time);
            return SimuLean.Results.RunResults.Capture(model, null, false, footfall);
        }

        // a team on a grid: its walks, by grid and team, in the default 1 m cells of the 0.5 m grid
        var results = RunOf(SimuLean.Testing.ReferenceModels.ResourceWalkGrid(), 3000, out var model);
        var rows = results.Footfall;
        Check(rows.Count > 0 && rows.All(r => r.Grid == "floor" && r.Kind == WalkGridFootfall.Team && r.Walker == "ops" && r.Passes > 0),
              $"the operators' walks, by grid and team ({rows.Count} cells)");
        Check(rows.All(r => r.CellSize == 1.0 && r.X >= 0 && r.X < 10 && r.Z >= 0 && r.Z < 8), "in 1 m cells");
        Check(rows.All(r => r.OccupancyAvg > 0 && r.OccupancyAvg < 2), "each with the mean number of operators in it (two operators at most)");
        var ops = model.Space.Grids["floor"].Footfall.Of(WalkGridFootfall.Team, "ops");
        Near(rows.Sum(r => r.OccupancyAvg) * 3000, ops.Time.Sum(), "the occupancies are the time walked over the observed time", 1e-6);
        Check(results.ToFootfallTable().Rows.Count == rows.Count, "as a table");
        Check(rows.All(r => !model.Space.Grids["floor"].IsWalkable(0, 0) || r.Passes <= ops.Walks), "no cell has more passes than walks");
        Check(RunOf(SimuLean.Testing.ReferenceModels.ResourceWalkGrid(), 3000, out _, footfall: false).Footfall.Count == 0, "a capture that does not ask leaves it out");

        // the warm-up: only the walks ended after it, over the observed time
        var warm = SimuLean.Testing.ReferenceModels.ResourceWalkGrid();
        warm.WarmupTime = 1500;
        var late = RunOf(warm, 3000, out var warmModel);
        Near(warmModel.Space.Grids["floor"].Footfall.From, 1500, "counted from the warm-up");
        Check(late.Footfall.Count > 0 && late.Footfall.Sum(r => r.Passes) < rows.Sum(r => r.Passes), "fewer passes than the whole run");
        Near(late.Footfall.Sum(r => r.OccupancyAvg) * 1500, warmModel.Space.Grids["floor"].Footfall.Walkers[0].Time.Sum(), "over the 1500 observed", 1e-6);

        // a footfall cell of the grid's size, set in the config
        var fineConfig = SimuLean.Testing.ReferenceModels.ResourceWalkGrid();
        fineConfig.WalkGrids[0].FootfallCellSize = 0.5;
        var fine = RunOf(fineConfig, 3000, out _);
        Check(fine.Footfall.All(r => r.CellSize == 0.5) && fine.Footfall.Count > rows.Count, "a finer footfall cell: more rows");
        // counting changes nothing else: the same model gives the same figures whatever the footfall cell
        Check(fine.Objects.Count == results.Objects.Count
              && fine.Objects.Zip(results.Objects, (x, y) => x.Metrics.Count == y.Metrics.Count
                                                             && x.Metrics.Zip(y.Metrics, (p, q) => p.Key == q.Key && p.Value.Equals(q.Value)).All(b => b)).All(b => b),
              "every statistic of the model is the same");

        // items that walk by themselves on a grid: under the element they walk out of
        var c = new SimuLean.Serialization.SimulationConfig { UseFixedSeed = true, Seed = 1 };
        c.Network = new SimuLean.Serialization.NetworkConfig();
        c.Network.Nodes.Add(SimuLean.Serialization.NetworkNodeConfig.Of("A", 0.5, 0, 0.5));
        c.Network.Nodes.Add(SimuLean.Serialization.NetworkNodeConfig.Of("B", 5.5, 0, 0.5));
        c.WalkGrids.Add(new SimuLean.Serialization.WalkGridConfig { Id = "hall", CellSize = 1, Rows = new List<string> { "......", "......" } });
        var src = new SimuLean.Serialization.ElementConfig("door", "Source", "door");
        src.Set("mode", "InterArrival");
        src.Set("interArrivalDistribution.strategyType", "Constant");
        src.Set("interArrivalDistribution.constantValue", 10.0);
        src.Set("location", "A");
        src.Set("walkBy.speed", 1.0); src.Set("walkBy.route", "Grid"); src.Set("walkBy.grid", "hall");
        var sink = new SimuLean.Serialization.ElementConfig("done", "Sink", "done");
        sink.Set("location", "B");
        c.Elements.Add(src); c.Elements.Add(sink);
        c.Connections.Add(new SimuLean.Serialization.ConnectionConfig("door", "done", "General"));
        var walked = RunOf(c, 100, out var walkModel);
        long arrived = (long)walkModel.Find("done").GetStatsInputCount();
        Check(arrived >= 9, $"items walked ({arrived})");
        Check(walked.Footfall.Count == 6 && walked.Footfall.All(r => r.Grid == "hall" && r.Kind == WalkGridFootfall.Items && r.Walker == "door" && r.Z == 0),
              $"the six cells of their way, under the element they leave ({walked.Footfall.Count})");
        Check(walked.Footfall.All(r => r.Passes == arrived), "a pass per walk ended (one still on its way is not counted)");
        Near(walked.Footfall.Sum(r => r.OccupancyAvg), arrived * 5.0 / 100, "5 time units a walk over the 100 observed", 1e-9);
    }

    static void TestMoveLogExternal()
    {
        var clock = new SimClock(1);
        var m = new DistanceMatrix().Set("H", "A", 4).Set("A", "B", 6);
        var walker = new TaskExecutor("W", clock, ResourceMode.Spatial) { HomeNode = "H", TravelModel = new ExternalTravel(new MatrixTravel(m, 1)), RecordMoves = true };
        walker.Start();
        var item = new Item(0);
        walker.Execute(new TaskSequence(TaskType.Transport).Travel("A").Load(item, () => 0).Travel("B").Unload(item, () => 0));
        Check(walker.CurrentLeg != null && walker.CurrentLeg.IsOpenEnded && walker.CurrentLeg.Distance == 4, "open-ended move, estimate distance 4");
        Near(walker.DistanceTo("A"), 4, "distance from the estimate");
        Schedule(clock, 5, () => walker.Arrive());                                   // physics says: arrived at 5
        StopToken stop = null;
        Schedule(clock, 7, () => stop = walker.Stop(new StopRequest(ElementState.STOPPED, StopMode.Immediate)));
        Schedule(clock, 9, () => walker.Resume(stop));                               // 2 stopped mid-way
        Schedule(clock, 14, () => walker.Arrive());
        clock.AdvanceClock(20);
        Check(walker.Moves.Count == 2 && walker.Location == "B", $"two moves logged ({walker.Moves.Count})");
        Check(!walker.Moves[0].Loaded && walker.Moves[1].Loaded, "first empty, second loaded");
        Near(walker.Moves[0].Duration, 5, "first move 0 → 5");
        Near(walker.Moves[1].Duration, 7, "second 5 → 14 minus the 2 stopped");
        Near(walker.Moves[1].Distance, 6, "with its estimate distance");
    }

    static void TestCalibration()
    {
        // time = 2 + 0.5 d + 1.5 loaded, exact
        var moves = new List<MoveRecord>();
        double[] ds = { 4, 6, 10, 4, 6, 10, 8 };
        for (int i = 0; i < ds.Length; i++)
        {
            bool loaded = i % 2 == 0;
            moves.Add(new MoveRecord { From = "P" + i % 3, To = "Q", Loaded = loaded, Start = 0, End = 2 + 0.5 * ds[i] + (loaded ? 1.5 : 0), Distance = ds[i] });
        }
        var fit = TravelCalibrationFit.Fit(moves);
        Near(fit.A, 2, "A", 1e-9); Near(fit.B, 0.5, "B", 1e-9); Near(fit.C, 1.5, "C", 1e-9);
        Near(fit.R2, 1, "R² = 1 for exact data", 1e-9);
        Check(fit.Samples == 7 && fit.Pairs.Count > 0, "samples and pairs");

        // pair mean vs general model
        var m = new DistanceMatrix().Set("A", "B", 10).Set("A", "C", 20);
        var cal = new CalibratedTravel(new MatrixTravel(m, 1), 1, 0.5, 0, minSamples: 3)
            .AddPair(new CalibratedTravel.PairStat { From = "A", To = "B", Loaded = false, Mean = 9, Sd = 1, N = 5 })
            .AddPair(new CalibratedTravel.PairStat { From = "A", To = "C", Loaded = false, Mean = 50, Sd = 1, N = 2 });
        Near(cal.Time("A", "B", false, out bool p1), 9, "seen 5 times: its mean"); Check(p1, "from the pair");
        Near(cal.Time("A", "C", false, out bool p2), 11, "seen twice only: general 1 + 0.5 · 20"); Check(!p2, "from the general model");
        Near(cal.Time("A", "B", true, out _), 6, "loaded never seen: general 1 + 0.5 · 10");

        // from config, as exported from a scene
        var cfg = new SimuLean.Serialization.SimulationConfig { Seed = 1, MaxSimulationTime = 10 };
        var mx = new SimuLean.Serialization.TravelMatrixConfig { Id = "floor" };
        mx.Entries.Add(SimuLean.Serialization.TravelMatrixEntryConfig.Of("H", "S", 8));
        cfg.TravelMatrices.Add(mx);
        var team = new SimuLean.Serialization.ResourceTeamConfig
        {
            Id = "ops", Name = "ops", Travel = SimuLean.Serialization.TravelKind.Calibrated, CalibrationBase = SimuLean.Serialization.TravelKind.Matrix, Matrix = "floor", Speed = 1, HomeNode = "H",
            CalibrationFit = new[] { 1, 0.5, 0 },
        };
        team.CalibrationPairs.Add(SimuLean.Serialization.CalibrationPairSettings.Of(new CalibratedTravel.PairStat { From = "H", To = "S", Loaded = false, Mean = 3, Sd = 0.2, N = 4 }));
        team.Members.Add(new SimuLean.Serialization.ResourceMemberConfig { Name = "Op" });
        cfg.ResourceTeams.Add(team);
        var factory = new SimuLean.Headless.HeadlessModelFactory(new SimClock(1));
        factory.BuildModel(cfg);
        var op = factory.Executors.Single();
        Check(op.TravelModel is CalibratedTravel, "calibrated travel built from config");
        Near(op.TravelModel.Plan(op, "H", "S").Duration, 3, "the pair mean");
        Near(op.TravelModel.Plan(op, "S", "H").Duration, 5, "the reverse pair (matrix symmetric) by the general model: 1 + 0.5 · 8");
    }

    static (TaskExecutor v, double arrived) Vehicle(SimClock clock, TrafficNetworkTravel model, string name, string home, string to, double at, List<(string, double)> log)
    {
        var v = new TaskExecutor(name, clock, ResourceMode.Spatial) { HomeNode = home, TravelModel = model };
        v.Start();
        Schedule(clock, at, () => v.Execute(new TaskSequence(TaskType.Transport).Travel(to).Callback(() => log.Add((name, clock.GetSimulationTime())))));
        return (v, double.NaN);
    }

    // Items that walk by themselves (WalkLink): M at A sends to Q (capacity 1) at B, 10 m away, at 1 m per
    // unit; Q feeds a slow server S at B (same place: at once).
    static void TestItemsWalk()
    {
        var clock = new SimClock(1);
        var net = Line("A", "B", "C");
        var m = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(1), new ConstantRandomProcess(1), new ConstantRandomProcess(1) }, "M", clock) { Location = "A" };
        var q = new ItemsQueue(1, "Q", clock) { Location = "B" };
        var s = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(30) }, "S", clock) { Location = "B" };
        var sink = new Sink("Sink", clock) { Location = "C" };
        GeneralLink.CreateLink(new Station(clock, "Up"), new List<Element> { m });
        var walk = WalkLink.Create(m, new[] { q }, new NetworkTravel(net, 1));
        var toS = WalkLink.Create(q, new[] { s }, new NetworkTravel(net, 1));
        var toSink = WalkLink.Create(s, new[] { sink }, new NetworkTravel(net, 1));
        foreach (var e in new Element[] { m, q, s, sink }) e.Start();
        m.Receive(new Item(0));
        Schedule(clock, 6, () =>
        {
            Check(walk.Walks.Count == 1 && m.GetStatsOutputCount() == 1 && q.GetStatsInputCount() == 0, "it left M at 1 and walks");
            var leg = walk.Walks.Count == 1 ? walk.Walks[0].Leg : null;
            Check(leg != null && leg.Route.SequenceEqual(new[] { "A", "B" }) && leg.Distance == 10, "route A → B, 10 m");
            Near(leg?.Fraction(6) ?? -1, 0.5, "half way at 6 (1 → 11)");
        });
        Schedule(clock, 11.5, () => Check(walk.Walks.Count == 0 && s.GetStatsInputCount() == 1 && toS.Walks.Count == 0,
                                          "entered Q at 11 and S at once (same place)"));
        clock.AdvanceClock(60);
        Check(sink.GetStatsInputCount() == 1, "walked on to the sink (S at B → C)");

        // Room counted on the way: three items done at 1, Q holds one, S is busy — one walks, the others wait in M.
        clock = new SimClock(1);
        m = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(1), new ConstantRandomProcess(1), new ConstantRandomProcess(1) }, "M", clock) { Location = "A" };
        q = new ItemsQueue(1, "Q", clock) { Location = "B" };
        s = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(100) }, "S", clock) { Location = "B" };
        GeneralLink.CreateLink(new Station(clock, "Up"), new List<Element> { m });
        var other = new ReleaseSource("Other", clock);
        walk = WalkLink.Create(m, new[] { q }, new NetworkTravel(net, 1));
        GeneralLink.CreateLink(q, new List<Element> { s });
        GeneralLink.CreateLink(other, new List<Element> { s });
        var end = new Sink("End", clock);
        GeneralLink.CreateLink(s, new List<Element> { end });
        foreach (var e in new Element[] { m, q, s, other, end }) e.Start();
        other.Enqueue(new Item(0));                                   // S busy 0 → 100
        for (int i = 0; i < 3; i++) m.Receive(new Item(0));
        Schedule(clock, 5, () => Check(walk.Walks.Count == 1 && m.GetQueueLength() == 2, "one walks to the one free place, two wait in M"));
        Schedule(clock, 50, () => Check(q.GetQueueLength() == 1 && m.GetQueueLength() == 2 && walk.Walks.Count == 0, "Q full, the others still in M"));
        clock.AdvanceClock(102);
        Check(walk.Walks.Count == 1, "S took one at 100: the next one walks");

        // Waiting at the door: another input fills Q while the item walks; it enters when Q has room.
        clock = new SimClock(1);
        m = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(1) }, "M", clock) { Location = "A" };
        q = new ItemsQueue(1, "Q", clock) { Location = "B" };
        s = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(20) }, "S", clock) { Location = "B" };
        sink = new Sink("Sink", clock);
        other = new ReleaseSource("Other", clock);
        GeneralLink.CreateLink(new Station(clock, "Up"), new List<Element> { m });
        walk = WalkLink.Create(m, new[] { q }, new NetworkTravel(net, 1));
        GeneralLink.CreateLink(other, new List<Element> { q });
        GeneralLink.CreateLink(q, new List<Element> { s });
        GeneralLink.CreateLink(s, new List<Element> { sink });
        foreach (var e in new Element[] { m, q, s, sink, other }) e.Start();
        other.Enqueue(new Item(0));                                   // S busy 0 → 20
        m.Receive(new Item(0));                                       // walks 1 → 11
        Schedule(clock, 5, () => other.Enqueue(new Item(0)));         // fills Q at 5
        Schedule(clock, 15, () => Check(walk.Walks.Count == 1 && walk.Walks[0].Waiting, "at Q's door at 11, waiting"));
        clock.AdvanceClock(100);
        Check(walk.Walks.Count == 0 && sink.GetStatsInputCount() == 3, $"entered when Q had room; all three through ({sink.GetStatsInputCount()})");

        // A routing rule names a full destination: the item waits (never goes to the other one); waiting at the door, it
        // sets off to the named one and waits there.
        foreach (bool atDoor in new[] { false, true })
        {
            clock = new SimClock(1);
            m = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(1) }, "M", clock) { Location = "A" };
            var q1 = new ItemsQueue(1, "Q1", clock) { Location = "B" };
            var q2 = new ItemsQueue(1, "Q2", clock) { Location = "B" };
            other = new ReleaseSource("Other", clock);
            GeneralLink.CreateLink(new Station(clock, "Up"), new List<Element> { m });
            GeneralLink.CreateLink(other, new List<Element> { q1 });
            m.SetOutputStrategy(new ExpressionRoutingStrategy("route"));
            walk = WalkLink.Create(m, new[] { q1, q2 }, new NetworkTravel(net, 1));
            walk.WaitAtDoor = atDoor;
            foreach (var e in new Element[] { m, q1, q2, other }) e.Start();
            other.Enqueue(new Item(0));                               // Q1 full from 0 (nothing takes from it)
            var it = new Item(0);
            it.SetLabelValue("route", 0);                             // its rule: Q1
            m.Receive(it);
            clock.AdvanceClock(30);
            Check(q2.GetQueueLength() == 0, $"{(atDoor ? "at the door" : "room")}: not sent to Q2 because Q1 is full");
            Check(atDoor ? walk.Walks.Count == 1 && walk.Walks[0].Waiting && walk.Walks[0].To == q1 : m.GetQueueLength() == 1,
                  atDoor ? "it walked to Q1 and waits at its door" : "it waits in M");
        }
    }

    // weights 1 | 0 with the first destination full — through a walk or a carrier the item
    // must wait for its (weighted) destination, never go to the weight-0 one; every choice is forgotten once the item left.
    static void TestProbabilityRoutingOnLinks()
    {
        foreach (string kind in new[] { "walk", "carried" })
        {
            var clock = new SimClock(1);
            var net = Line("A", "B", "C");
            var m = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(1) }, "M", clock) { Location = "A" };
            var full = new ItemsQueue(1, "Full", clock) { Location = "B" };
            var free = new ItemsQueue(100, "Free", clock) { Location = "B" };
            var other = new ReleaseSource("Other", clock);
            GeneralLink.CreateLink(new Station(clock, "Up"), new List<Element> { m });
            GeneralLink.CreateLink(other, new List<Element> { full });
            var routing = new ProbabilityRoutingStrategy(new[] { 1.0, 0.0 });
            m.SetOutputStrategy(routing);
            var d = new ResourceDispatcher("Team", clock);
            var op = new TaskExecutor("Op", clock);
            d.Add(op);
            if (kind == "walk") WalkLink.Create(m, new Element[] { full, free }, new NetworkTravel(net, 1));
            else ResourceTransportLink.Create(m, new Element[] { full, free }, new StationResources(d)).TravelTime = (item, dest) => 1;
            foreach (var e in new Element[] { m, full, free, other, op }) e.Start();
            d.Start();
            other.Enqueue(new Item(0));                                  // "Full" holds one, nothing takes from it
            for (int i = 0; i < 3; i++) m.Receive(new Item(0));
            clock.AdvanceClock(50);
            Check(free.GetStatsInputCount() == 0, $"{kind}: nothing sent to the weight-0 destination ({free.GetStatsInputCount()})");

            // choices forgotten: weights 1 | 1, both with room — every item leaves, nothing remembered
            clock = new SimClock(1);
            m = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(1) }, "M", clock) { Location = "A" };
            var a = new ItemsQueue(1000, "A1", clock) { Location = "B" };
            var b = new ItemsQueue(1000, "B1", clock) { Location = "B" };
            GeneralLink.CreateLink(new Station(clock, "Up"), new List<Element> { m });
            routing = new ProbabilityRoutingStrategy(new[] { 1.0, 1.0 });
            m.SetOutputStrategy(routing);
            d = new ResourceDispatcher("Team", clock);
            for (int k = 0; k < 4; k++) d.Add(new TaskExecutor("Op" + k, clock));
            if (kind == "walk") WalkLink.Create(m, new Element[] { a, b }, new NetworkTravel(net, 1));
            else ResourceTransportLink.Create(m, new Element[] { a, b }, new StationResources(d)).TravelTime = (item, dest) => 1;
            foreach (var e in new Element[] { m, a, b }) e.Start();
            foreach (var r in d.Members) r.Start();
            d.Start();
            var feed = new ReleaseSource("Feed", clock);
            GeneralLink.CreateLink(feed, new List<Element> { m });
            feed.Start();
            for (int i = 0; i < 20; i++) feed.Enqueue(new Item(0));
            clock.AdvanceClock(500);
            Check(m.GetStatsInputCount() > 0 && a.GetStatsInputCount() + b.GetStatsInputCount() == m.GetStatsInputCount() && routing.Remembered == 0,
                  $"{kind}: every item arrived and no choice is kept ({m.GetStatsInputCount()} items, {routing.Remembered} kept)");
        }
    }

    static void TestWalkToStoppedSamePlace()
    {
        foreach (bool atDoor in new[] { false, true })
        {
            var clock = new SimClock(1);
            var net = Line("A", "B", "C");
            var m = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(1) }, "M", clock) { Location = "B" };
            var q = new ItemsQueue(10, "Q", clock) { Location = "B" };       // the same place: no walk, an immediate hand-over
            GeneralLink.CreateLink(new Station(clock, "Up"), new List<Element> { m });
            var walk = WalkLink.Create(m, new[] { q }, new NetworkTravel(net, 1));
            walk.WaitAtDoor = atDoor;
            foreach (var e in new Element[] { m, q }) e.Start();
            var token = q.Stop(new StopRequest { BlockInput = true });
            m.Receive(new Item(0));
            clock.AdvanceClock(10);
            Check(q.GetStatsInputCount() == 0, $"{(atDoor ? "at the door" : "room")}: the stopped queue took nothing ({q.GetStatsInputCount()})");
            q.Resume(token);
            clock.AdvanceClock(20);
            Check(q.GetStatsInputCount() == 1, $"{(atDoor ? "at the door" : "room")}: taken once the stop ended ({q.GetStatsInputCount()})");
        }
    }

    // The same walk built from a config: a network in metres, a time unit of 60 s and walkBy.speed 1 m/s → 60 m take 1 unit.
    static void TestItemsWalkConfig()
    {
        SimuLean.Serialization.SimulationConfig Config(string travel)
        {
            var c = new SimuLean.Serialization.SimulationConfig { UseFixedSeed = true, Seed = 1, TimeUnitSeconds = 60 };
            c.Network = new SimuLean.Serialization.NetworkConfig();
            c.Network.Nodes.Add(SimuLean.Serialization.NetworkNodeConfig.Of("A", 0, 0, 0));
            c.Network.Nodes.Add(SimuLean.Serialization.NetworkNodeConfig.Of("B", 60, 0, 0));
            c.Network.Tracks.Add(SimuLean.Serialization.NetworkTrackConfig.Of("A", "B", 60, true, TrackType.TravelPath));
            var src = new SimuLean.Serialization.ElementConfig("src", "Source", "src");
            src.Set("mode", "InterArrival");
            src.Set("interArrivalDistribution.strategyType", "Constant");
            src.Set("interArrivalDistribution.constantValue", 10.0);
            src.Set("location", "A");
            src.Set("exitLabels", new List<string> { "left = now()" });
            if (travel != null) { src.Set("walkBy.speed", 1.0); src.Set("walkBy.route", travel); }
            var sink = new SimuLean.Serialization.ElementConfig("done", "Sink", "done");
            sink.Set("location", "B");
            sink.Set("tallies", new List<string> { "walk = now() - left" });
            c.Elements.Add(src); c.Elements.Add(sink);
            c.Connections.Add(new SimuLean.Serialization.ConnectionConfig("src", "done", "General"));
            return c;
        }
        double WalkMean(SimuLean.Serialization.SimulationConfig c)
        {
            var clock = new SimClock(1);
            var model = new SimuLean.Headless.HeadlessModelFactory(clock);
            model.BuildModel(c);
            model.StartModel();
            clock.AdvanceClock(100);
            var done = model.Find("done");
            Check(done.GetStatsInputCount() >= 9, $"items through ({done.GetStatsInputCount()})");
            return done.StatsCollector.Tallies.Get("walk").Mean;
        }
        Near(WalkMean(Config("Network")), 1.0, "60 m at 1 m/s with 60 s per unit: 1 unit on foot", 1e-9);
        Near(WalkMean(Config(null)), 0.0, "without walkSpeed the hand-over is immediate (as before)", 1e-9);
        var bad = Config("Teleport");
        bool failed = false;
        try { WalkMean(bad); } catch (ArgumentException) { failed = true; }
        Check(failed, "an unknown walk travel fails the build");
    }

    static void TestWorkPointKeptForNextJob()
    {
        // Op1 serves job 1 at w1 (t 1-3, HoldFor 2), then job 2 at w1 (t 10-12). Job 1's process ends at 11 and releases
        // its work points: w1 must stay Op1's (it is still working there), so Op2, called at 11.5, goes to w2.
        var clock = new SimClock(1);
        var m = new DistanceMatrix().Set("H", "w1", 1).Set("H", "w2", 1).Set("w1", "w2", 1).Set("H", "S", 1).Set("S", "w1", 1).Set("S", "w2", 1);
        var d = new ResourceDispatcher("Ops", clock);
        var op1 = new TaskExecutor("Op1", clock, ResourceMode.Spatial) { HomeNode = "H", TravelModel = new MatrixTravel(m, 1) };
        var op2 = new TaskExecutor("Op2", clock, ResourceMode.Spatial) { HomeNode = "H", TravelModel = new MatrixTravel(m, 1) };
        d.Add(op1); d.Add(op2);
        var s = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(10), new ConstantRandomProcess(10), new ConstantRandomProcess(10) }, "S", clock) { Location = "S" };
        s.WorkLocations.Add("w1"); s.WorkLocations.Add("w2");
        s.Resources = new StationResources(d) { HoldFor = new ConstantRandomProcess(2) };
        var sink = new Sink("Sink", clock);
        GeneralLink.CreateLink(new Station(clock, "Up"), new List<Element> { s });
        GeneralLink.CreateLink(s, new List<Element> { sink });
        foreach (var e in new Element[] { s, sink, op1, op2 }) e.Start();
        d.Start();
        var away = op2.Stop(new StopRequest(ElementState.STOPPED, StopMode.Immediate));   // Op2 joins at 11.5
        s.Receive(new Item(0));
        Schedule(clock, 10, () => s.Receive(new Item(0)));
        Schedule(clock, 11.5, () => { op2.Resume(away); s.Receive(new Item(0)); });
        clock.AdvanceClock(14);
        Check(op1.Location == "w1" && op2.Location == "w2", $"Op1 at w1, Op2 at the free point w2 (Op1 {op1.Location}, Op2 {op2.Location})");
    }

    // A vehicle team on A(0) – D(25) – B(50) with two parking spurs (PA beside A, PD beside D): members without a home of
    // their own start on the parking nodes in order, then at the team's home; one with its own home starts there. With
    // Return Home every member goes after each task to the nearest free parking node, or home when all are taken (the
    // team's home for a member whose own is a parking node).
    static void TestMemberHomesAndParking()
    {
        SimuLean.Serialization.SimulationConfig Model(bool ownHome)
        {
            var c = SimuLean.Testing.ReferenceModels.ResourceAgvTraffic();
            c.Network.Nodes.Add(SimuLean.Serialization.NetworkNodeConfig.Of("PA", 0, 0, 5));
            c.Network.Nodes.Add(SimuLean.Serialization.NetworkNodeConfig.Of("PD", 25, 0, 5));
            c.Network.Tracks.Add(SimuLean.Serialization.NetworkTrackConfig.Of("A", "PA", 5, true, TrackType.TravelPath));
            c.Network.Tracks.Add(SimuLean.Serialization.NetworkTrackConfig.Of("D", "PD", 5, true, TrackType.TravelPath));
            var t = c.ResourceTeams[0];
            t.ReturnHome = true;
            t.ParkingNodes = new List<string> { "PA", "PD" };
            if (ownHome) t.Members[0].HomeNode = "B";
            return c;
        }
        (SimuLean.Headless.HeadlessModelFactory model, List<TaskExecutor> members) Build(SimuLean.Serialization.SimulationConfig c, double until)
        {
            var model = new SimuLean.Headless.HeadlessModelFactory(new SimClock(1));
            model.BuildModel(c);
            model.StartModel();
            if (until > 0) model.Clock.AdvanceClock(until);
            return (model, model.Teams["fleet"].Members.ToList());
        }
        var start = Build(Model(false), 0).members;
        Check(string.Join(" ", start.Select(m => m.Location)) == "PA PD A", "parking nodes in order, then the team's home: " + string.Join(" ", start.Select(m => m.Location)));
        Check(start[0].Parking.HolderOf("PA") == start[0] && start[0].Parking.HolderOf("PD") == start[1], "each starting member holds its parking node");
        var own = Build(Model(true), 0).members;
        Check(string.Join(" ", own.Select(m => m.Location)) == "B PA PD", "a member's own home first; the others take the parking nodes: " + string.Join(" ", own.Select(m => m.Location)));

        // every time a member becomes free (and stays free): it stands on a parking node it holds (alone), or — every node
        // taken — at home: the team's when its own home is a parking node
        var c = Model(false);
        var model = new SimuLean.Headless.HeadlessModelFactory(new SimClock(1));
        model.BuildModel(c);
        var members = model.Teams["fleet"].Members.ToList();
        int freed = 0, parkedFree = 0; var wrong = new List<string>();
        foreach (var m in members)
            m.BecameAvailable += r =>
            {
                var ex = (TaskExecutor)r;
                if (ex.CurrentTask != null) return;   // the team gave it its next task at once: it left the place
                freed++;
                bool parked = ex.Location == "PA" || ex.Location == "PD";
                if (parked) parkedFree++;
                if (parked ? ex.Parking.HolderOf(ex.Location) != ex : ex.Location != ex.Parking.Fallback(ex))
                    wrong.Add($"{ex.Name}@{ex.Location} t={model.Clock.GetSimulationTime():0.##}");
            };
        model.StartModel();
        model.Clock.AdvanceClock(3000);
        Check(model.GetElement("sink").GetStatsInputCount() > 50, $"items carried ({model.GetElement("sink").GetStatsInputCount()})");
        Check(freed > 0 && parkedFree > 0 && wrong.Count == 0,
              $"each member freed on a parking node it holds or at home ({freed} freed, {parkedFree} parked): " + string.Join(", ", wrong.Take(5)));

        // a second run of the same model: the claims of the first give way to the starting places
        model.StartModel();
        Check(members[0].Parking.HolderOf("PA") == members[0] && members[0].Parking.HolderOf("PD") == members[1]
              && members[0].Parking.NodeOf(members[2]) == null, "a new run: each member holds its starting place again");

        // a parking node that is no location fails the build, naming it
        var bad = Model(false); bad.ResourceTeams[0].ParkingNodes.Add("Nowhere");
        string err = null;
        try { Build(bad, 0); } catch (ArgumentException e) { err = e.Message; }
        Check(err != null && err.Contains("Nowhere") && err.Contains("parking"), "an unknown parking node fails the build: " + err);
    }

    // The routes read off one shortest-path tree per origin are those of a search per (from, to) pair — the O(V²) scan
    // over the sorted ids that broke ties by id ordinal, kept here as the reference — on random grids with many equal
    // lengths, one-way tracks and two track types; every pair, both with and without a type filter.
    static void TestRoutesMatchPairSearch()
    {
        var rng = new Random(5);
        int pairs = 0, mismatches = 0;
        for (int trial = 0; trial < 12; trial++)
        {
            var net = new TransportNetwork();
            int w = 4 + trial % 3, h = 3 + trial % 4;
            string N(int r, int k) => "n" + (r * w + k);   // "n10" < "n2" in ordinal order: ties exercise the id rule
            for (int r = 0; r < h; r++) for (int k = 0; k < w; k++) net.AddNode(N(r, k), k, 0, r);
            for (int r = 0; r < h; r++)
                for (int k = 0; k < w; k++)
                {
                    TrackType Type() => rng.Next(5) == 0 ? TrackType.Conveyor : TrackType.TravelPath;
                    if (k > 0 && rng.Next(6) > 0) net.AddTrack(N(r, k - 1), N(r, k), rng.Next(1, 3), rng.Next(3) > 0, Type());
                    if (r > 0 && rng.Next(6) > 0) net.AddTrack(N(r - 1, k), N(r, k), rng.Next(1, 3), rng.Next(3) > 0, Type());
                }
            var ids = net.Nodes.Select(x => x.Id).ToList();
            foreach (var types in new[] { null, new[] { TrackType.TravelPath } })
                foreach (var a in ids)
                    foreach (var b in ids)
                    {
                        pairs++;
                        var got = net.GetRoute(a, b, types);
                        var want = PairSearch(net, a, b, types);
                        bool same = got == null ? want == null
                                  : want != null && got.Distance == want.Value.dist && got.Nodes.Select(x => x.Id).SequenceEqual(want.Value.path);
                        if (!same && mismatches++ < 3)
                            Console.WriteLine($"  {a} → {b}: {(got == null ? "none" : string.Join(" ", got.Nodes.Select(x => x.Id)))} vs " +
                                              $"{(want == null ? "none" : string.Join(" ", want.Value.path))}");
                    }
        }
        Check(mismatches == 0, $"every route equals the per-pair search's ({mismatches} of {pairs} differ)");
    }

    // The per-pair search the network used before: scan for the least unsettled node, ties to the lowest id ordinal.
    static (List<string> path, double dist)? PairSearch(TransportNetwork net, string from, string to, TrackType[] types)
    {
        var ids = net.Nodes.Select(x => x.Id).OrderBy(x => x, StringComparer.Ordinal).ToList();
        var adj = ids.ToDictionary(x => x, x => new List<(string to, double len, TrackType type)>());
        foreach (var t in net.Tracks)
        {
            adj[t.FromId].Add((t.ToId, t.Length, t.Type));
            if (t.Bidirectional) adj[t.ToId].Add((t.FromId, t.Length, t.Type));
        }
        var dist = ids.ToDictionary(x => x, x => double.PositiveInfinity);
        var prev = new Dictionary<string, string>();
        var visited = new HashSet<string>();
        dist[from] = 0;
        while (true)
        {
            string current = null; double best = double.PositiveInfinity;
            foreach (var id in ids) if (!visited.Contains(id) && dist[id] < best) { best = dist[id]; current = id; }
            if (current == null) return null;
            if (current == to) break;
            visited.Add(current);
            foreach (var (nb, len, type) in adj[current])
            {
                if (visited.Contains(nb) || (types != null && !types.Contains(type))) continue;
                double c = dist[current] + len;
                if (c < dist[nb] || (c == dist[nb] && prev.ContainsKey(nb) && string.CompareOrdinal(current, prev[nb]) < 0))
                { dist[nb] = c; prev[nb] = current; }
            }
        }
        var path = new List<string>();
        for (string walk = to; ; walk = prev[walk]) { path.Add(walk); if (walk == from) break; }
        path.Reverse();
        return (path, dist[to]);
    }

    static void TestTrafficSegmentOnRouteTypes()
    {
        // a 2-long conveyor between the same nodes is not the vehicle's road: A → B takes the 10-long road
        var clock = new SimClock(1);
        var net = Line("A", "B");
        net.AddTrack("A", "B", 2, true, TrackType.Conveyor);
        var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), new TrafficControl());
        var log = new List<(string, double)>();
        Vehicle(clock, model, "V", "A", "B", 0, log);
        clock.AdvanceClock(50);
        Check(log.Count == 1 && Math.Abs(log[0].Item2 - 10) < 1e-9, $"arrives at 10 ({(log.Count > 0 ? log[0].Item2 : double.NaN)})");
    }

    static void TestTraffic()
    {
        // follow: one vehicle per track, the second waits for the first to clear A–B
        var clock = new SimClock(1);
        var net = Line("A", "B", "C");
        var traffic = new TrafficControl();
        var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic);
        var log = new List<(string, double)>();
        var v1 = Vehicle(clock, model, "V1", "A", "C", 0, log).v;
        var v2 = Vehicle(clock, model, "V2", "A", "C", 1, log).v;
        Schedule(clock, 5, () =>
        {
            Check(v1.CurrentLeg.SegmentIndex == 0 && Math.Abs(v1.CurrentLeg.SegmentEndTime - 10) < 1e-9, "V1 on A–B until 10");
            Check(v2.CurrentState == ResourceStates.TRAFFIC_WAIT && traffic.Occupancy("A", "B") == 1, "V2 waits at A (TRAFFIC_WAIT)");
        });
        clock.AdvanceClock(100);
        Check(log.Count == 2 && log[0].Item1 == "V1" && Math.Abs(log[0].Item2 - 20) < 1e-9, "V1 arrives at 20");
        Check(log[1].Item1 == "V2" && Math.Abs(log[1].Item2 - 30) < 1e-9, $"V2 follows and arrives at 30 ({log[1].Item2})");
        Near(v2.GetTimeInState(ResourceStates.TRAFFIC_WAIT), 9, "V2 waited 1 → 10");
        Check(traffic.Waits == 1 && traffic.DeadlocksResolved == 0, "one wait, no deadlock");
        Check(traffic.ActiveMoves == 0, $"finished moves are not kept ({traffic.ActiveMoves})");
        Near(traffic.TotalWait, 9, "total wait");
        Check(traffic.Occupancy("A", "B") == 0 && traffic.Occupancy("B", "C") == 0, "tracks free at the end");

        // head-on: A → C and C → A at once meet at B: deadlock, resolved by letting one through
        clock = new SimClock(1);
        traffic = new TrafficControl();
        model = new TrafficNetworkTravel(new NetworkTravel(Line("A", "B", "C"), 1), traffic);
        log = new List<(string, double)>();
        Vehicle(clock, model, "East", "A", "C", 0, log);
        Vehicle(clock, model, "West", "C", "A", 0, log);
        clock.AdvanceClock(100);
        Check(log.Count == 2 && log.TrueForAll(x => Math.Abs(x.Item2 - 20) < 1e-9), $"both arrive at 20 ({string.Join(", ", log)})");
        Check(traffic.DeadlocksResolved == 1, $"the deadlock was detected and resolved ({traffic.DeadlocksResolved})");

        // the warm-up discards the counters: the same head-on deadlock (at 10) before a warm-up at 50 is not counted
        clock = new SimClock(1);
        traffic = new TrafficControl();
        model = new TrafficNetworkTravel(new NetworkTravel(Line("A", "B", "C"), 1), traffic);
        log = new List<(string, double)>();
        Vehicle(clock, model, "East", "A", "C", 0, log);
        Vehicle(clock, model, "West", "C", "A", 0, log);
        Element.ScheduleWarmup(clock, new IWarmupStatistics[] { traffic }, 50);
        clock.AdvanceClock(100);
        Check(log.Count == 2 && traffic.DeadlocksResolved == 0 && traffic.Waits == 0 && traffic.TotalWait == 0,
            $"the warm-up resets the traffic counters (deadlocks {traffic.DeadlocksResolved}, waits {traffic.Waits})");

        // a wait under way at the warm-up counts from it: V2 waits 1 → 10 (follow case), warm-up at 4 → 6 observed
        clock = new SimClock(1);
        traffic = new TrafficControl();
        model = new TrafficNetworkTravel(new NetworkTravel(Line("A", "B", "C"), 1), traffic);
        log = new List<(string, double)>();
        Vehicle(clock, model, "V1", "A", "C", 0, log);
        Vehicle(clock, model, "V2", "A", "C", 1, log);
        Element.ScheduleWarmup(clock, new IWarmupStatistics[] { traffic }, 4);
        clock.AdvanceClock(100);
        Check(traffic.Waits == 1, $"the wait ending after the warm-up is counted ({traffic.Waits})");
        Near(traffic.TotalWait, 6, "only its part after the warm-up");

        // two vehicles per track: nobody waits
        clock = new SimClock(1);
        traffic = new TrafficControl(2);
        model = new TrafficNetworkTravel(new NetworkTravel(Line("A", "B", "C"), 1), traffic);
        log = new List<(string, double)>();
        Vehicle(clock, model, "V1", "A", "C", 0, log);
        Vehicle(clock, model, "V2", "A", "C", 1, log);
        clock.AdvanceClock(100);
        Check(log.Count == 2 && Math.Abs(log[1].Item2 - 21) < 1e-9 && traffic.Waits == 0, "capacity 2: no waiting, V2 at 21");
    }

    static void TestStationRelease()
    {
        // One operator, two single-slot stations feeding a station that is closed: with EndOfProcess the
        // operator is free as soon as the process ends, even though the station is blocked.
        var clock = new SimClock(1);
        var d = new ResourceDispatcher("Team", clock);
        var op = new TaskExecutor("Op", clock);
        d.Add(op);
        var s1 = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(1) }, "S1", clock);
        var s2 = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(1) }, "S2", clock);
        var res = new StationResources(d) { Release = ProcessRelease.EndOfProcess };
        s1.Resources = res; s2.Resources = res;
        var gate = new Station(clock, "Closed");   // never accepts: both stations block after their process
        GeneralLink.CreateLink(s1, new List<Element> { gate });
        GeneralLink.CreateLink(s2, new List<Element> { gate });
        GeneralLink.CreateLink(new Station(clock, "Up1"), new List<Element> { s1 });   // stations have an input
        GeneralLink.CreateLink(new Station(clock, "Up2"), new List<Element> { s2 });
        foreach (var e in new Element[] { s1, s2, gate, op }) e.Start();
        d.Start();
        s1.Receive(new Item(0));
        s2.Receive(new Item(0));
        clock.AdvanceClock(10);
        Check(s1.GetStateRatio(ElementState.BLOCKED) > 0 && s2.GetStateRatio(ElementState.BLOCKED) > 0, "both blocked");
        Near(op.GetTimeInState(ElementState.PROCESSING), 2, "the operator processed both jobs (0–1, 1–2)");
        Check(op.IsAvailable && op.GetTimeInState(ResourceStates.HELD) == 0, "never held: released at the end of each process");

        // Request priority from the item: with one operator busy, the higher-priority job goes first.
        clock = new SimClock(1);
        d = new ResourceDispatcher("Team", clock);
        op = new TaskExecutor("Op", clock);
        d.Add(op);
        d.RequestOrder = SimuLean.Collections.ListQuery.All.OrderBy("priority", true);
        res = new StationResources(d) { Priority = i => i.GetLabelValue("prio") ?? 0 };
        var stations = new[] { "Busy", "Low", "High" }.Select(n => new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(1) }, n, clock)).ToArray();
        var sink = new Sink("Sink", clock);
        foreach (var s in stations)
        {
            s.Resources = res;
            GeneralLink.CreateLink(s, new List<Element> { sink });
            GeneralLink.CreateLink(new Station(clock, "Up" + s.Name), new List<Element> { s });
        }
        foreach (var e in stations.Cast<Element>().Concat(new Element[] { sink, op })) e.Start();
        d.Start();
        stations[0].Receive(new Item(0));
        var low = new Item(0); low.SetLabelValue("prio", 1); stations[1].Receive(low);
        var high = new Item(0); high.SetLabelValue("prio", 9); stations[2].Receive(high);
        clock.AdvanceClock(2.5);   // Busy 0–1, then High 1–2 (priority), Low 2–3
        Check(stations[2].GetStatsOutputCount() == 1 && stations[1].GetStatsOutputCount() == 0, "the high-priority job got the operator first");
    }

    static void TestLabelsAndWarmup()
    {
        var clock = new SimClock(1);
        var op = new TaskExecutor("Op1", clock);
        op.SetProperty("skill", "welding");
        op.SetProperty("level", "3");
        op.Start();
        Check(op.GetPropertyText("skill") == "welding" && op.GetProperty("level") == 3 && op.GetProperty("skill") == null, "labels");
        double seen = double.NaN;
        var task = new TaskSequence(TaskType.Process).Delay(2).Process(() => { seen = clock.GetSimulationTime(); return 1; });
        op.Execute(task);
        clock.AdvanceClock(5);
        Near(seen, 2, "duration evaluated when its step starts");
        Element.ScheduleWarmup(clock, new Element[] { op }, 6);
        op.Execute(new TaskSequence(TaskType.Process, name: "spans the warm-up").Process(2));   // 5 → 7
        clock.AdvanceClock(10);
        Check(op.TasksDone == 1, $"tasks counted from the warm-up on ({op.TasksDone})");
        Near(op.GetTimeInState(ElementState.PROCESSING), 1, "time per state counted from the warm-up (6 → 7)");
    }

    // ── preemption ───────────────────────────────────────────────────────

    // A station of one slot with its own process time and use of the team, fed by a dummy upstream, into a sink.
    static MultiServer PStation(SimClock clock, string name, double time, ResourceDispatcher d, double priority = 1,
                                PreemptMode mode = PreemptMode.None, Sink sink = null, string location = null)
    {
        var s = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(time) }, name, clock) { Location = location };
        s.Resources = new StationResources(d) { Priority = _ => priority, Preempt = mode };
        GeneralLink.CreateLink(new Station(clock, "Up" + name), new List<Element> { s });
        GeneralLink.CreateLink(s, new List<Element> { sink ?? new Sink("Sink" + name, clock) });
        return s;
    }

    static double LastEntry(Element e) => e.StatsCollector.LastEntryTime;

    static void TestPreemptResumeRestart()
    {
        foreach (var mode in new[] { PreemptMode.Resume, PreemptMode.Restart })
        {
            var clock = new SimClock(1);
            var d = new ResourceDispatcher("Ops", clock);
            var op = new TaskExecutor("Op", clock);
            d.Add(op);
            var lowSink = new Sink("LowSink", clock); var highSink = new Sink("HighSink", clock);
            var low = PStation(clock, "Low", 10, d, 1, PreemptMode.None, lowSink);
            var high = PStation(clock, "High", 2, d, 5, mode, highSink);
            foreach (var e in new Element[] { low, high, lowSink, highSink, op }) e.Start();
            d.Start();
            low.Receive(new Item(0));
            Schedule(clock, 3, () => high.Receive(new Item(0)));
            Schedule(clock, 4, () => Check(low.CurrentState == ElementState.WAITING_FOR_RESOURCE && high.CurrentState == ElementState.PROCESSING,
                                           $"{mode}: Low waits for its operator, High processes"));
            clock.AdvanceClock(40);
            Near(LastEntry(highSink), 5, $"{mode}: High took the operator at 3 and finished at 5");
            Near(LastEntry(lowSink), mode == PreemptMode.Resume ? 12 : 15,
                 $"{mode}: Low {(mode == PreemptMode.Resume ? "resumed its remaining 7" : "started its 10 again")} at 5");
            Check(op.Preemptions == 1 && op.Interruptions == 1, $"{mode}: one preemption of the operator ({op.Preemptions}, {op.Interruptions})");
            Check(low.Resources.Interruptions == 1, $"{mode}: Low's job interrupted once");
            Near(low.Resources.InterruptedTime, 2, $"{mode}: Low's process stood paused 3 → 5");
            Near(low.GetTimeInState(ElementState.WAITING_FOR_RESOURCE), 2, $"{mode}: Low WAITING_FOR_RESOURCE while paused");
            Near(low.GetTimeInState(ElementState.PROCESSING), mode == PreemptMode.Resume ? 10 : 13, $"{mode}: Low's processing time");
            Check(op.TasksDone == 2 && op.IsAvailable, $"{mode}: two tasks completed (the interrupted one is not), free ({op.TasksDone})");
            Check(d.PreemptiveServes == 1 && d.Preemptive, $"{mode}: the team counts its preemptive serve");
        }
    }

    // interrupted_time counts every open pause up to the capture time, as downtime_total counts a running stop; a pause
    // open at the warm-up counts from the warm-up; interrupted_time_avg = interrupted_time / interruptions.
    static void TestPreemptOpenPauseCounted()
    {
        foreach (bool warmup in new[] { false, true })
        {
            var clock = new SimClock(1);
            var d = new ResourceDispatcher("Ops", clock);
            var op = new TaskExecutor("Op", clock);
            d.Add(op);
            var lowSink = new Sink("LowSink", clock); var highSink = new Sink("HighSink", clock);
            var low = PStation(clock, "Low", 10, d, 1, PreemptMode.None, lowSink);
            var high = PStation(clock, "High", 20, d, 5, PreemptMode.Resume, highSink);   // holds the operator 3 → 23
            foreach (var e in new Element[] { low, high, lowSink, highSink, op }) e.Start();
            d.Start();
            low.Receive(new Item(0));
            Schedule(clock, 3, () => high.Receive(new Item(0)));
            if (warmup) Element.ScheduleWarmup(clock, new IWarmupStatistics[] { low, high, lowSink, highSink, op, d }, 5);
            string w = warmup ? "warm-up 5: " : "";
            clock.AdvanceClock(8);   // a live capture: Low's pause (from 3) is still open
            Near(low.Resources.InterruptedTime, warmup ? 3 : 5, w + "the open pause counts up to the capture time");
            Near(low.Resources.InterruptedTimeAt(6), warmup ? 1 : 3, w + "... and up to any time asked");
            Check(low.Resources.Interruptions == 1, w + "one interruption (a pause open at the warm-up is one of the new period)");
            clock.AdvanceClock(15);  // the horizon (the clock stays at it) with the pause still open
            Near(low.Resources.InterruptedTime, warmup ? 10 : 12, w + "interrupted_time at the horizon includes the open pause");
            clock.AdvanceClock(40);  // the pause ends at 23
            Near(low.Resources.InterruptedTime, warmup ? 18 : 20, w + "the ended pause, from the warm-up");
            Near(LastEntry(lowSink), 30, w + "Low resumed its remaining 7 at 23");
        }
    }

    static void TestPreemptEqualPriorityNever()
    {
        var clock = new SimClock(1);
        var d = new ResourceDispatcher("Ops", clock);
        var op = new TaskExecutor("Op", clock);
        d.Add(op);
        var lowSink = new Sink("LowSink", clock); var highSink = new Sink("HighSink", clock);
        var low = PStation(clock, "Low", 10, d, 1, PreemptMode.None, lowSink);
        var high = PStation(clock, "High", 2, d, 1, PreemptMode.Resume, highSink);   // priority 1 = the default: equal
        foreach (var e in new Element[] { low, high, lowSink, highSink, op }) e.Start();
        d.Start();
        low.Receive(new Item(0));
        Schedule(clock, 3, () => high.Receive(new Item(0)));
        clock.AdvanceClock(40);
        Near(LastEntry(lowSink), 10, "Low not interrupted");
        Near(LastEntry(highSink), 12, "High waited for the free operator (10 → 12)");
        Check(op.Preemptions == 0 && low.Resources.Interruptions == 0, "no preemption between equal priorities");

        // a default request (no priority given) has priority 1, a task too
        Check(new ResourceRequest(null, TaskType.Other, (r, g) => { }).Priority == 1 && new TaskSequence(TaskType.Other).Priority == 1,
              "default priority 1");
    }

    static void TestPreemptAbort()
    {
        var clock = new SimClock(1);
        var d = new ResourceDispatcher("Ops", clock);
        var op = new TaskExecutor("Op", clock);
        d.Add(op);
        op.Start(); d.Start();
        bool aborted = false, walkDone = false;
        var walk = new TaskSequence(TaskType.Other, name: "Walk").Delay(10).Callback(() => walkDone = true);
        walk.Aborted += t => aborted = true;
        d.Request(new ResourceRequest(null, TaskType.Other, (r, g) => g[0].Execute(walk)));
        double urgentDone = double.NaN;
        Schedule(clock, 3, () => d.Request(new ResourceRequest(null, TaskType.Other,
            (r, g) => g[0].Execute(new TaskSequence(TaskType.Other, name: "Urgent").Process(2).Callback(() => urgentDone = clock.GetSimulationTime())))
            { Priority = 5, Preempt = PreemptMode.Abort }));
        clock.AdvanceClock(20);
        Check(aborted && !walkDone && walk.WasInterrupted, "the walk was aborted (never completed)");
        Near(urgentDone, 5, "the urgent task took the operator at 3");
        Check(op.TasksDone == 1 && op.Preemptions == 1 && op.IsAvailable, $"one task done, one aborted ({op.TasksDone})");

        // Abort never takes a station's job (it has an item): the request waits
        clock = new SimClock(1);
        d = new ResourceDispatcher("Ops", clock);
        op = new TaskExecutor("Op", clock);
        d.Add(op);
        var lowSink = new Sink("LowSink", clock);
        var low = PStation(clock, "Low", 10, d, 1, PreemptMode.None, lowSink);
        foreach (var e in new Element[] { low, lowSink, op }) e.Start();
        d.Start();
        low.Receive(new Item(0));
        double servedAt = double.NaN;
        Schedule(clock, 3, () => d.Request(new ResourceRequest(null, TaskType.Other, (r, g) => servedAt = clock.GetSimulationTime())
            { Priority = 5, Preempt = PreemptMode.Abort }));
        clock.AdvanceClock(20);
        Near(servedAt, 10, "Abort waited for the station's job to end");
        Near(LastEntry(lowSink), 10, "the station's job was not aborted");
    }

    static void TestPreemptAllOrNothing()
    {
        // two operators: one on a low job (priority 1), one on a job the request cannot take (priority 9); a request of
        // priority 5 for two operators takes nobody
        var clock = new SimClock(1);
        var d = new ResourceDispatcher("Ops", clock);
        var op1 = new TaskExecutor("Op1", clock); var op2 = new TaskExecutor("Op2", clock);
        d.Add(op1); d.Add(op2);
        var lowSink = new Sink("LowSink", clock); var topSink = new Sink("TopSink", clock); var bigSink = new Sink("BigSink", clock);
        var low = PStation(clock, "Low", 10, d, 1, PreemptMode.None, lowSink);
        var top = PStation(clock, "Top", 6, d, 9, PreemptMode.None, topSink);
        var big = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(2) }, "Big", clock);
        big.Resources = new StationResources(d, new ResourceRequirement(2)) { Priority = _ => 5, Preempt = PreemptMode.Resume };
        GeneralLink.CreateLink(new Station(clock, "UpBig"), new List<Element> { big });
        GeneralLink.CreateLink(big, new List<Element> { bigSink });
        foreach (var e in new Element[] { low, top, big, lowSink, topSink, bigSink, op1, op2 }) e.Start();
        d.Start();
        low.Receive(new Item(0));
        top.Receive(new Item(0));
        Schedule(clock, 3, () => big.Receive(new Item(0)));
        Schedule(clock, 4, () => Check(low.CurrentState == ElementState.PROCESSING && op1.Preemptions + op2.Preemptions == 0,
                                       "the whole request cannot be served: nobody preempted"));
        // at 6 Top frees its operator: the request takes it and the low job's operator (all or nothing, now possible)
        clock.AdvanceClock(40);
        Near(LastEntry(bigSink), 8, "Big took the free operator and preempted Low's at 6 (6 → 8)");
        Near(LastEntry(lowSink), 12, "Low paused 6 → 8, then resumed its remaining 4");
        Check(op1.Preemptions + op2.Preemptions == 1 && low.Resources.Interruptions == 1, "one preemption");
    }

    static void TestPreemptOnStop()
    {
        // hand over (default): a member's breakdown sends the job (with a mode) to another member at once
        var clock = new SimClock(1);
        var d = new ResourceDispatcher("Ops", clock);
        var op1 = new TaskExecutor("Op1", clock); var op2 = new TaskExecutor("Op2", clock);
        d.Add(op1); d.Add(op2);
        var sink = new Sink("SinkS", clock);
        var s = PStation(clock, "S", 10, d, 1, PreemptMode.Resume, sink);
        foreach (var e in new Element[] { s, sink, op1, op2 }) e.Start();
        d.Start();
        s.Receive(new Item(0));   // op1 (longest idle, first)
        StopToken tok = null;
        Schedule(clock, 3, () => tok = op1.Stop(new StopRequest { Mode = StopMode.Immediate }));
        Schedule(clock, 4, () => Check(op2.CurrentTask != null && op1.CurrentTask == null, "hand over: Op2 took the job"));
        Schedule(clock, 20, () => op1.Resume(tok));
        clock.AdvanceClock(40);
        Near(LastEntry(sink), 10, "no pause: Op2 went on at once");
        Check(op1.Interruptions == 1 && op1.Preemptions == 0 && s.Resources.Interruptions == 1, "an interruption by the stop, not a preemption");
        Check(op1.IsAvailable && op2.TasksDone == 1 && op1.TasksDone == 0, "Op1 free after its stop; Op2 completed the job");

        // hand over with nobody free: the job waits for the member back
        clock = new SimClock(1);
        d = new ResourceDispatcher("Ops", clock);
        op1 = new TaskExecutor("Op1", clock);
        d.Add(op1);
        sink = new Sink("SinkS", clock);
        s = PStation(clock, "S", 10, d, 1, PreemptMode.Resume, sink);
        foreach (var e in new Element[] { s, sink, op1 }) e.Start();
        d.Start();
        s.Receive(new Item(0));
        var tok1 = (StopToken)null;
        Schedule(clock, 3, () => tok1 = op1.Stop(new StopRequest { Mode = StopMode.Immediate }));
        Schedule(clock, 7, () => op1.Resume(tok1));
        clock.AdvanceClock(40);
        Near(LastEntry(sink), 14, "paused 3 → 7, then the remaining 7");
        Near(s.Resources.InterruptedTime, 4, "interrupted 4");

        // wait for the same member: the other free member is not taken
        clock = new SimClock(1);
        d = new ResourceDispatcher("Ops", clock);
        op1 = new TaskExecutor("Op1", clock) { OnStop = ResourceStopPolicy.WaitForSame };
        op2 = new TaskExecutor("Op2", clock) { OnStop = ResourceStopPolicy.WaitForSame };
        d.Add(op1); d.Add(op2);
        sink = new Sink("SinkS", clock);
        s = PStation(clock, "S", 10, d, 1, PreemptMode.Restart, sink);
        foreach (var e in new Element[] { s, sink, op1, op2 }) e.Start();
        d.Start();
        s.Receive(new Item(0));
        StopToken tok2 = null;
        Schedule(clock, 3, () => tok2 = op1.Stop(new StopRequest { Mode = StopMode.Immediate }));
        Schedule(clock, 5, () => Check(op2.IsAvailable && op1.CurrentTask != null && s.CurrentState == ElementState.WAITING_FOR_RESOURCE,
                                       "waits for Op1; Op2 stays free"));
        Schedule(clock, 7, () => op1.Resume(tok2));
        clock.AdvanceClock(40);
        Near(LastEntry(sink), 17, "Restart: the job started again (10) when Op1 came back at 7");
        Check(op1.TasksDone == 1 && op2.TasksDone == 0 && op1.Interruptions == 1, "Op1 completed it");

        // no mode: the stop does not interrupt the job (without preemption: the station keeps its time)
        clock = new SimClock(1);
        d = new ResourceDispatcher("Ops", clock);
        op1 = new TaskExecutor("Op1", clock);
        d.Add(op1);
        sink = new Sink("SinkS", clock);
        s = PStation(clock, "S", 10, d, 1, PreemptMode.None, sink);
        foreach (var e in new Element[] { s, sink, op1 }) e.Start();
        d.Start();
        s.Receive(new Item(0));
        StopToken tok3 = null;
        Schedule(clock, 3, () => tok3 = op1.Stop(new StopRequest { Mode = StopMode.Immediate }));
        Schedule(clock, 7, () => op1.Resume(tok3));
        clock.AdvanceClock(40);
        Near(LastEntry(sink), 10, "without a mode the job keeps its operator through the stop");
        Check(op1.Interruptions == 0 && !d.Preemptive, "no interruption, team not preemptive");
    }

    static void TestPreemptTravel()
    {
        // an operator walking empty to a far station (A → D, 30 at speed 1) is taken at 5 by a request at A: it goes
        // on to B (the next node, at 10), then back to A (20) for the urgent job; the far job asks again
        var clock = new SimClock(1);
        var net = Line("A", "B", "C", "D");
        var d = new ResourceDispatcher("Ops", clock);
        var op = new TaskExecutor("Op", clock, ResourceMode.Spatial) { HomeNode = "A", TravelModel = new NetworkTravel(net, 1) };
        d.Add(op);
        var farSink = new Sink("FarSink", clock); var nearSink = new Sink("NearSink", clock);
        var far = PStation(clock, "Far", 1, d, 1, PreemptMode.None, farSink, "D");
        var near = PStation(clock, "Near", 1, d, 5, PreemptMode.Resume, nearSink, "A");
        foreach (var e in new Element[] { far, near, farSink, nearSink, op }) e.Start();
        d.Start();
        far.Receive(new Item(0));
        Schedule(clock, 5, () => near.Receive(new Item(0)));
        Schedule(clock, 6, () => Check(op.CurrentLeg != null && op.CurrentLeg.To == "B" && Math.Abs(op.CurrentLeg.EndTime - 10) < 1e-9,
                                       $"goes on to the next node B, arriving at 10 ({op.CurrentLeg?.To}, {op.CurrentLeg?.EndTime})"));
        clock.AdvanceClock(100);
        Near(LastEntry(nearSink), 21, "B at 10, back to A at 20, processed 20 → 21");
        Near(LastEntry(farSink), 52, "then the far job: A → D (21 → 51), processed 51 → 52");
        Check(op.Preemptions == 1 && far.Resources.Interruptions == 1, "one preemption, during the walk");
    }

    static void TestPreemptLoadedTransport()
    {
        // an operator carrying an item (loaded travel of 10) is not taken by an urgent station request
        var clock = new SimClock(1);
        var d = new ResourceDispatcher("Ops", clock);
        var op = new TaskExecutor("Op", clock);
        d.Add(op);
        var m = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(1) }, "M", clock);
        var sink = new Sink("Sink", clock);
        GeneralLink.CreateLink(new Station(clock, "UpM"), new List<Element> { m });
        var link = ResourceTransportLink.Create(m, new[] { sink }, new StationResources(d));
        link.TravelTime = (item, dest) => 10;
        var urgentSink = new Sink("UrgentSink", clock);
        var urgent = PStation(clock, "Urgent", 1, d, 5, PreemptMode.Resume, urgentSink);
        foreach (var e in new Element[] { m, sink, urgent, urgentSink, op }) e.Start();
        d.Start();
        m.Receive(new Item(0));   // processed 0 → 1 (no resource for the process), carried 1 → 11
        Schedule(clock, 4, () => urgent.Receive(new Item(0)));
        clock.AdvanceClock(40);
        Near(LastEntry(sink), 11, "the delivery was not interrupted");
        Near(LastEntry(urgentSink), 12, "the urgent job waited for the delivery (11 → 12)");
        Check(op.Preemptions == 0, "a loaded carrier is never preempted");
    }

    static void TestPreemptBuild()
    {
        // the config keys build the modes, the team's on-stop policy; unknown values fail naming them
        var clock = new SimClock(1);
        var tc = new SimuLean.Serialization.ResourceTeamConfig { Id = "ops", JobOnMemberStop = ResourceStopPolicy.WaitForSame };
        tc.Members.Add(new SimuLean.Serialization.ResourceMemberConfig { Name = "Op" });
        var executors = new List<TaskExecutor>();
        var d = SimuLean.Serialization.ResourceBuild.BuildTeam(tc, clock, executors);
        Check(executors[0].OnStop == ResourceStopPolicy.WaitForSame, "team OnStop");
        var teams = new Dictionary<string, ResourceDispatcher> { ["ops"] = d };
        var ec = new SimuLean.Serialization.ElementConfig { Id = "s", Name = "S", Type = "MultiServer" };
        ec.Set("processBy.team", "ops");
        ec.Set("processBy.preemption", "Restart");
        ec.Set("processBy.preemptable", false);
        var use = SimuLean.Serialization.ResourceBuild.ProcessUse(ec, teams);
        Check(use.Preempt == PreemptMode.Restart && !use.Preemptable && d.Preemptive, "process mode / preemptable");
        ec.Set("transportBy.team", "ops");
        ec.Set("transportBy.preemption", "Resume");
        Check(SimuLean.Serialization.ResourceBuild.TransportUse(ec, teams).Preempt == PreemptMode.Resume, "transport mode");
        bool failedBuild = false;
        try { ec.Set("processBy.preemption", "Sometimes"); SimuLean.Serialization.ResourceBuild.ProcessUse(ec, teams); }
        catch (FormatException e) { failedBuild = e.Message.Contains("S") && e.Message.Contains("Sometimes"); }
        Check(failedBuild, "an unknown mode fails the build naming the element");
        failedBuild = false;
        try { tc.Set("jobOnMemberStop", "Never"); }
        catch (FormatException e) { failedBuild = e.Message.Contains("Never") && e.Message.Contains("ops"); }
        Check(failedBuild, "an unknown on-stop policy fails when written");
    }

    // A scene model keys its teams by an id that is not the name (SceneExtractor: name + object id); the members'
    // preemptions / interruptions must still be captured (they were missing: the lookup used the team's name).
    static void TestPreemptMemberStatsById()
    {
        var cfg = SimuLean.Testing.ReferenceModels.ResourcePreemption();
        var team = cfg.ResourceTeams.Find(t => t.Id == "ops");
        team.Id = "ops_4711"; team.Name = "ops";
        foreach (var ec in cfg.Elements)
            if (ec.TryGet("processBy.team", out var v) && (v as string) == "ops")
                ec.Set("processBy.team", "ops_4711");
        var clock = new SimClock(cfg.Seed);
        var factory = new SimuLean.Headless.HeadlessModelFactory(clock);
        factory.BuildModel(cfg);
        factory.StartModel();
        clock.AdvanceClock(cfg.MaxSimulationTime);
        var r = SimuLean.Results.RunResults.Capture(factory);
        var t = r.Find(SimuLean.Results.ResultScope.Team, "ops_4711");
        var members = r.Objects.Where(o => o.Scope == SimuLean.Results.ResultScope.Resource).ToList();
        Check(t != null && t.TryGet("preemptions", out double tp) && tp > 0, "the team's preemptions");
        Check(members.Count == 2 && members.All(o => o.TryGet("preemptions", out _) && o.TryGet("interruptions", out _)),
              "each member has its preemptions and interruptions");
        Near(members.Sum(o => o["preemptions"]), t["preemptions"], "the members' preemptions add up to the team's");
    }

    // ── repair crews ─────────────────────────────────────────────────────

    static TimetableDowntimeAlias Stops(Element target, SimClock clock, params (double start, double duration)[] intervals)
    {
        var list = new List<SimuLean.Downtime.DowntimeInterval>();
        foreach (var iv in intervals) list.Add(new SimuLean.Downtime.DowntimeInterval(iv.start, iv.duration, default(ElementState)));
        return new TimetableDowntimeAlias(target, list, clock);
    }

    // a timetable downtime (the alias keeps the test lines short)
    sealed class TimetableDowntimeAlias
    {
        public readonly SimuLean.Downtime.TimetableDowntime Gen;
        public TimetableDowntimeAlias(Element target, List<SimuLean.Downtime.DowntimeInterval> list, SimClock clock)
        { Gen = new SimuLean.Downtime.TimetableDowntime(target, list, SimuLean.Downtime.OverlapPolicy.Allow, clock); }
        public SimuLean.Downtime.DowntimeRepair Repair => Gen.Repair;
        public TimetableDowntimeAlias By(StationResources crew, bool preemptable = false)
        { Gen.Repair = new SimuLean.Downtime.DowntimeRepair(crew, preemptable); return this; }
    }

    static void TestRepairStartsOnArrival()
    {
        // a mechanic at A walks to the machine at B (10 at speed 1) when it fails at 5; the 4 of repair start at 15
        var clock = new SimClock(1);
        var net = Line("A", "B");
        var mech = new ResourceDispatcher("Mech", clock);
        var mc = new TaskExecutor("Mechanic", clock, ResourceMode.Spatial) { HomeNode = "A", TravelModel = new NetworkTravel(net, 1) };
        mech.Add(mc);
        var sink = new Sink("SinkM", clock);
        var m = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(20) }, "M", clock) { Location = "B" };
        GeneralLink.CreateLink(new Station(clock, "UpM"), new List<Element> { m });
        GeneralLink.CreateLink(m, new List<Element> { sink });
        var dt = Stops(m, clock, (5, 4)).By(new StationResources(mech));
        foreach (var e in new Element[] { m, sink, mc }) e.Start();
        mech.Start(); dt.Gen.Start();
        m.Receive(new Item(0));
        Schedule(clock, 10, () => Check(m.CurrentState == ElementState.WAITING_FOR_REPAIR && mc.CurrentState == ResourceStates.TRAVELING_EMPTY,
                                        $"10: the machine waits for the walking mechanic ({m.CurrentState}, {mc.CurrentState})"));
        Schedule(clock, 17, () => Check(m.CurrentState == ElementState.BREAKDOWN && mc.CurrentState == ElementState.PROCESSING,
                                        $"17: the mechanic repairs it, BREAKDOWN ({m.CurrentState}, {mc.CurrentState})"));
        clock.AdvanceClock(50);
        Near(LastEntry(sink), 34, "the 20 of processing paused 5 → 19 (wait 10 + repair 4)");
        Near(m.GetTimeInState(ElementState.WAITING_FOR_REPAIR), 10, "WAITING_FOR_REPAIR for the travel");
        Near(m.GetTimeInState(ElementState.BREAKDOWN), 4, "BREAKDOWN for the repair only");
        Check(m.StopCount == 1 && dt.Gen.StopCount == 1, "one stop");
        Near(dt.Gen.TotalDowntime, 14, "stop = wait + travel + repair");
        Check(dt.Repair.Repairs == 1 && dt.Repair.Active == 0, "one repair done");
        Near(dt.Repair.WaitAvg, 10, "wait for the crew");
        Near(dt.Repair.RepairTimeAvg, 4, "repair time");
        Check(mc.TasksDone == 1 && mc.Location == "B" && mc.IsAvailable, "the mechanic stays at the machine, free");
        Near(mc.UsageByRequester.TryGetValue("M", out double u) ? u : -1, 14, "the mechanic's usage by requester shows the machine");
        Near(mc.GetTimeInState(ElementState.PROCESSING), 4, "the mechanic PROCESSING during the repair");
    }

    static void TestRepairAfterCurrentCallsCrewAfterJob()
    {
        // an AfterCurrent stop due at 5 on a machine busy 0 → 20: the crew is called when the job ends (20), the 4 of
        // repair run 20 → 24 (the stop is delayed, not cut)
        var clock = new SimClock(1);
        var mech = new ResourceDispatcher("Mech", clock);
        var mc = new TaskExecutor("Mechanic", clock);
        mech.Add(mc);
        var sink = new Sink("SinkM", clock);
        var m = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(20) }, "M", clock);
        GeneralLink.CreateLink(new Station(clock, "UpM"), new List<Element> { m });
        GeneralLink.CreateLink(m, new List<Element> { sink });
        var dt = Stops(m, clock, (5, 4)).By(new StationResources(mech));
        dt.Gen.Mode = StopMode.AfterCurrent;
        foreach (var e in new Element[] { m, sink, mc }) e.Start();
        mech.Start(); dt.Gen.Start();
        m.Receive(new Item(0));
        Schedule(clock, 10, () => Check(m.CurrentState == ElementState.PROCESSING && mc.CurrentState == ElementState.IDLE,
                                        $"10: the job goes on, the mechanic not called yet ({m.CurrentState}, {mc.CurrentState})"));
        Schedule(clock, 22, () => Check(m.CurrentState == ElementState.BREAKDOWN && mc.CurrentState == ElementState.PROCESSING,
                                        $"22: repaired after the job ({m.CurrentState}, {mc.CurrentState})"));
        clock.AdvanceClock(50);
        Near(LastEntry(sink), 20, "the job finished at 20");
        Near(m.GetTimeInState(ElementState.BREAKDOWN), 4, "BREAKDOWN 20 → 24");
        Near(dt.Gen.TotalDowntime, 4, "downtime_total: the 4 stood");
        Near(dt.Gen.ScheduledDowntime, 4, "downtime_scheduled: the 4 of the stop");
        Near(dt.Repair.WaitAvg, 0, "no wait for the crew (called at 20, there at once)");
        Check(dt.Repair.Repairs == 1 && !m.IsDown, "repaired");
    }

    static void TestRepairOneMechanicTwoMachines()
    {
        var clock = new SimClock(1);
        var mech = new ResourceDispatcher("Mech", clock);
        var mc = new TaskExecutor("Mechanic", clock);
        mech.Add(mc);
        var m1 = new Station(clock, "M1"); var m2 = new Station(clock, "M2");
        var d1 = Stops(m1, clock, (1, 5)).By(new StationResources(mech));
        var d2 = Stops(m2, clock, (2, 5)).By(new StationResources(mech));
        foreach (var e in new Element[] { m1, m2, mc }) e.Start();
        mech.Start(); d1.Gen.Start(); d2.Gen.Start();
        clock.AdvanceClock(20);
        Near(m1.GetTimeInState(ElementState.WAITING_FOR_REPAIR), 0, "M1 repaired at once (1 → 6)");
        Near(m1.GetTimeInState(ElementState.BREAKDOWN), 5, "M1 repair");
        Near(m2.GetTimeInState(ElementState.WAITING_FOR_REPAIR), 4, "M2 waits for the mechanic 2 → 6");
        Near(m2.GetTimeInState(ElementState.BREAKDOWN), 5, "M2 repaired 6 → 11");
        Near(d2.Gen.TotalDowntime, 9, "M2 down 2 → 11");
        Near(d2.Repair.WaitAvg, 4, "M2's wait for the crew");
        Check(mc.TasksDone == 2 && !m1.IsDown && !m2.IsDown, "both repaired");
    }

    static void TestRepairPriorityPreemption()
    {
        // (a) a repair of priority 5 with Resume takes the mechanic (also an operator) from a station's job of priority 1
        var clock = new SimClock(1);
        var d = new ResourceDispatcher("Ops", clock);
        var op = new TaskExecutor("Op", clock);
        d.Add(op);
        var sinkS = new Sink("SinkS", clock);
        var s = PStation(clock, "S", 10, d, 1, PreemptMode.None, sinkS);
        var x = new Station(clock, "X");
        var dx = Stops(x, clock, (3, 2)).By(new StationResources(d) { Priority = _ => 5, Preempt = PreemptMode.Resume });
        foreach (var e in new Element[] { s, sinkS, x, op }) e.Start();
        d.Start(); dx.Gen.Start();
        s.Receive(new Item(0));
        clock.AdvanceClock(40);
        Near(x.GetTimeInState(ElementState.WAITING_FOR_REPAIR), 0, "(a) the repair took the operator at once");
        Near(x.GetTimeInState(ElementState.BREAKDOWN), 2, "(a) repaired 3 → 5");
        Near(LastEntry(sinkS), 12, "(a) S paused 3 → 5, then its remaining 7");
        Check(op.Preemptions == 1 && s.Resources.Interruptions == 1, "(a) one preemption of the station's job");

        // (b) a preemptable repair (priority 2) loses its mechanic to an urgent station (priority 5): it waits again, then goes on
        clock = new SimClock(1);
        d = new ResourceDispatcher("Ops", clock);
        op = new TaskExecutor("Op", clock);
        d.Add(op);
        var sinkU = new Sink("SinkU", clock);
        var u = PStation(clock, "U", 2, d, 5, PreemptMode.Resume, sinkU);
        x = new Station(clock, "X");
        dx = Stops(x, clock, (1, 6)).By(new StationResources(d) { Priority = _ => 2, Preempt = PreemptMode.Resume }, preemptable: true);
        foreach (var e in new Element[] { u, sinkU, x, op }) e.Start();
        d.Start(); dx.Gen.Start();
        Schedule(clock, 3, () => u.Receive(new Item(0)));
        Schedule(clock, 4, () => Check(x.CurrentState == ElementState.WAITING_FOR_REPAIR, $"(b) the machine waits for its crew again ({x.CurrentState})"));
        clock.AdvanceClock(40);
        Near(LastEntry(sinkU), 5, "(b) U took the mechanic at 3 (3 → 5)");
        Near(x.GetTimeInState(ElementState.BREAKDOWN), 6, "(b) the 6 of repair: 1 → 3 and 5 → 9");
        Near(x.GetTimeInState(ElementState.WAITING_FOR_REPAIR), 2, "(b) waiting for the crew 3 → 5");
        Near(dx.Gen.TotalDowntime, 8, "(b) down 1 → 9");
        Check(dx.Repair.Repairs == 1 && op.Preemptions == 1, "(b) one repair, one preemption");

        // (c) by default a repair is not preemptable: the urgent station waits for its end
        clock = new SimClock(1);
        d = new ResourceDispatcher("Ops", clock);
        op = new TaskExecutor("Op", clock);
        d.Add(op);
        sinkU = new Sink("SinkU", clock);
        u = PStation(clock, "U", 2, d, 5, PreemptMode.Resume, sinkU);
        x = new Station(clock, "X");
        dx = Stops(x, clock, (1, 6)).By(new StationResources(d) { Priority = _ => 2, Preempt = PreemptMode.Resume });
        foreach (var e in new Element[] { u, sinkU, x, op }) e.Start();
        d.Start(); dx.Gen.Start();
        Schedule(clock, 3, () => u.Receive(new Item(0)));
        clock.AdvanceClock(40);
        Near(x.GetTimeInState(ElementState.BREAKDOWN), 6, "(c) repaired 1 → 7 without a break");
        Near(LastEntry(sinkU), 9, "(c) U waited for the repair (7 → 9)");
        Check(op.Preemptions == 0 && !dx.Repair.Crew.Preemptable, "(c) not preemptable by default");
    }

    static void TestRepairCrewOfTwo()
    {
        // the repair needs both members; one is busy at a station 0 → 10: nobody is taken before (all-or-nothing)
        var clock = new SimClock(1);
        var d = new ResourceDispatcher("Mech", clock);
        var a = new TaskExecutor("A", clock); var b = new TaskExecutor("B", clock);
        d.Add(a); d.Add(b);
        var sinkS = new Sink("SinkS", clock);
        var s = PStation(clock, "S", 10, d, 1, PreemptMode.None, sinkS);
        var x = new Station(clock, "X");
        var dx = Stops(x, clock, (2, 3)).By(new StationResources(d, new ResourceRequirement(2)));
        foreach (var e in new Element[] { s, sinkS, x, a, b }) e.Start();
        d.Start(); dx.Gen.Start();
        s.Receive(new Item(0));
        Schedule(clock, 5, () => Check(b.IsAvailable && x.CurrentState == ElementState.WAITING_FOR_REPAIR, "5: B stays free, the machine waits for both"));
        clock.AdvanceClock(40);
        Near(x.GetTimeInState(ElementState.WAITING_FOR_REPAIR), 8, "waited 2 → 10");
        Near(x.GetTimeInState(ElementState.BREAKDOWN), 3, "repaired by both 10 → 13");
        Check(a.TasksDone == 2 && b.TasksDone == 1, "both worked on the repair");
    }

    static void TestRepairMtbfBasis()
    {
        // constant time to failure 10, repair 2; the mechanic is busy 0 → 15: failure at 10, repair 15 → 17, the next
        // failure 10 after the end of the repair (27), repaired at once (27 → 29)
        var clock = new SimClock(1);
        var d = new ResourceDispatcher("Mech", clock);
        var mc = new TaskExecutor("Mechanic", clock);
        d.Add(mc);
        var sinkS = new Sink("SinkS", clock);
        var s = PStation(clock, "S", 15, d, 1, PreemptMode.None, sinkS);
        var x = new Station(clock, "X");
        var gen = new SimuLean.Downtime.MtbfMttrDowntime(x, new ConstantRandomProcess(10), new ConstantRandomProcess(2), clock)
        { Repair = new SimuLean.Downtime.DowntimeRepair(new StationResources(d)) };
        var starts = new List<double>();
        gen.StopStarted += (g, t) => starts.Add(t.StartTime);
        foreach (var e in new Element[] { s, sinkS, x, mc }) e.Start();
        d.Start(); gen.Start();
        s.Receive(new Item(0));
        clock.AdvanceClock(35);
        Check(starts.Count == 2 && Math.Abs(starts[0] - 10) < 1e-9 && Math.Abs(starts[1] - 27) < 1e-9,
              $"failures at 10 and 27 ({string.Join(", ", starts)})");
        Near(x.GetTimeInState(ElementState.WAITING_FOR_REPAIR), 5, "waited 10 → 15");
        Near(x.GetTimeInState(ElementState.BREAKDOWN), 4, "repairs 15 → 17, 27 → 29");
        Check(gen.Repair.Repairs == 2, "two repairs");
        Near(gen.Repair.WaitAvg, 2.5, "mean wait (5 + 0) / 2");
    }

    static void TestRepairTeamMemberBreakdown()
    {
        // Op1 works for a station whose use can be interrupted (Resume); it breaks down at 3: its job is handed over to
        // Op2 at once, and the mechanic repairs Op1 (3 → 7)
        var clock = new SimClock(1);
        var ops = new ResourceDispatcher("Ops", clock);
        var op1 = new TaskExecutor("Op1", clock); var op2 = new TaskExecutor("Op2", clock);
        ops.Add(op1); ops.Add(op2);
        var mech = new ResourceDispatcher("Mech", clock);
        var mc = new TaskExecutor("Mechanic", clock);
        mech.Add(mc);
        var sinkS = new Sink("SinkS", clock);
        var s = PStation(clock, "S", 10, ops, 1, PreemptMode.Resume, sinkS);
        var dop = Stops(op1, clock, (3, 4)).By(new StationResources(mech));
        foreach (var e in new Element[] { s, sinkS, op1, op2, mc }) e.Start();
        ops.Start(); mech.Start(); dop.Gen.Start();
        s.Receive(new Item(0));
        Schedule(clock, 4, () => Check(op2.CurrentTask != null && op1.CurrentTask == null && op1.CurrentState == ElementState.BREAKDOWN,
                                       $"4: Op2 took the job; Op1 being repaired ({op1.CurrentState})"));
        clock.AdvanceClock(40);
        Near(LastEntry(sinkS), 10, "handed over: no pause");
        Near(op1.GetTimeInState(ElementState.BREAKDOWN), 4, "Op1 repaired 3 → 7");
        Check(op1.Interruptions == 1 && op1.IsAvailable && op2.TasksDone == 1, "Op1 interrupted once, free again; Op2 completed the job");
        Near(mc.UsageByRequester.TryGetValue("Op1", out double used) ? used : -1, 4, "the mechanic's usage shows the repaired member");
    }

    static void TestRepairBuild()
    {
        var inv = CultureInfo.InvariantCulture;
        var clock = new SimClock(7);
        var executors = new List<TaskExecutor>();
        var mechCfg = new SimuLean.Serialization.ResourceTeamConfig { Id = "mech" };
        mechCfg.Members.Add(new SimuLean.Serialization.ResourceMemberConfig { Name = "Mc" });
        var opsCfg = new SimuLean.Serialization.ResourceTeamConfig { Id = "ops" };
        opsCfg.Members.Add(new SimuLean.Serialization.ResourceMemberConfig { Name = "Op1" });
        opsCfg.Members.Add(new SimuLean.Serialization.ResourceMemberConfig { Name = "Op2" });
        var teams = new Dictionary<string, ResourceDispatcher>
        {
            ["mech"] = SimuLean.Serialization.ResourceBuild.BuildTeam(mechCfg, clock, executors),
            ["ops"] = SimuLean.Serialization.ResourceBuild.BuildTeam(opsCfg, clock, executors),
        };
        var x = new Station(clock, "X");
        var elements = new Dictionary<string, Element> { ["x"] = x };

        var cfg = new SimuLean.Serialization.DowntimeConfig("fail", "MtbfMttr", "x");
        cfg.Set("repairBy.team", "mech");
        cfg.Set("repairBy.priority", "5");
        cfg.Set("repairBy.preemption", "Resume");
        var gen = SimuLean.Serialization.DowntimeBuilder.Build(cfg, elements, clock, teams).Single();
        Check(gen.Repair != null && gen.Repair.Crew.Dispatcher == teams["mech"], "repairTeam builds the crew");
        Check(gen.Repair.Crew.Preempt == PreemptMode.Resume && !gen.Repair.Crew.Preemptable && gen.Repair.Crew.Priority(null) == 5,
              "mode, priority; not preemptable by default");
        cfg.Set("repairBy.preemptable", true);
        Check(SimuLean.Serialization.DowntimeBuilder.Build(cfg, elements, clock, teams).Single().Repair.Crew.Preemptable, "repairPreemptable");
        Check(SimuLean.Serialization.DowntimeBuilder.Build(new SimuLean.Serialization.DowntimeConfig("plain", "MtbfMttr", "x"), elements, clock, teams)
              .Single().Repair == null, "no repairTeam: no crew (as before)");

        // a team as target: one generator per member, named and drawn by the member
        var teamCfg = new SimuLean.Serialization.DowntimeConfig("opfail", "MtbfMttr", "ops");
        teamCfg.Set("timeToFailure", "ExponentialMean~10");
        teamCfg.Set("timeToRepair", "Constant~1");
        teamCfg.Set("repairBy.team", "mech");
        var gens = SimuLean.Serialization.DowntimeBuilder.Build(teamCfg, elements, clock, teams);
        Check(gens.Count == 2 && gens[0].Target.Name == "Op1" && gens[1].Target.Name == "Op2"
              && gens[0].Name == "opfail:Op1" && gens[1].Name == "opfail:Op2" && gens.All(g => g.Repair != null),
              "a generator per member, each with its crew");
        var first = new double[2];
        for (int i = 0; i < 2; i++) { int k = i; gens[i].StopStarted += (g, t) => { if (first[k] == 0) first[k] = t.StartTime; }; }
        foreach (var e in executors) e.Start();
        foreach (var t in teams.Values) t.Start();
        foreach (var g in gens) g.Start();
        clock.AdvanceClock(200);
        Check(first[0] > 0 && first[1] > 0 && Math.Abs(first[0] - first[1]) > 1e-9,
              $"independent streams: the members fail at different times ({first[0].ToString(inv)}, {first[1].ToString(inv)})");

        bool failed = false;
        var shift = new SimuLean.Serialization.DowntimeConfig("sh", "Shift", "x");
        shift.Set("shiftPattern", "Mon-Fri 06:00-14:00");
        shift.Set("repairBy.team", "mech");
        try { SimuLean.Serialization.DowntimeBuilder.Build(shift, elements, clock, teams); }
        catch (FormatException e) { failed = e.Message.Contains("sh") && e.Message.Contains("shift"); }
        Check(failed, "a shift with a repair crew fails the build");
        failed = false;
        cfg.Set("repairBy.team", "nobody");
        try { SimuLean.Serialization.DowntimeBuilder.Build(cfg, elements, clock, teams); }
        catch (ArgumentException e) { failed = e.Message.Contains("fail") && e.Message.Contains("nobody"); }
        Check(failed, "an unknown repair team fails the build naming it");
        failed = false;
        try { SimuLean.Serialization.DowntimeBuilder.Build(new SimuLean.Serialization.DowntimeConfig("y", "MtbfMttr", "ghost"), elements, clock, teams); }
        catch (FormatException e) { failed = e.Message.Contains("ghost"); }
        Check(failed, "an unknown target fails the build");
    }

    // A calendar on the crew, not on the station: a shift or a timetable whose target is the team stops each member.
    // One item at t = 0 (Monday 06:00, hours) on a station of 10 h; its one operator works Mon-Fri 06:00-14:00 (the
    // timetable: off 8 -> 24). With an Immediate stop and a preemption mode on the station's use the member's stop pauses
    // the job in hand: the station waits for its resource, the member is off (not held), the job goes on when the shift
    // starts again. Without either the member finishes the job first (the shift's default stop is AfterCurrent).
    static void TestTeamCalendarPausesTheJob()
    {
        (double done, string stationAt12, string memberAt12, SimuLean.Headless.HeadlessModelFactory model) Run(
            string kind, string mode, string preemption, ResourceStopPolicy policy)
        {
            var c = new SimuLean.Serialization.SimulationConfig
            {
                UseFixedSeed = true, Seed = 1, MaxSimulationTime = 48, StartDateTime = "2026-11-02 06:00", TimeUnitSeconds = 3600,
            };
            var src = new SimuLean.Serialization.ElementConfig("src", "Source", "src");
            src.Set("mode", "Schedule");
            src.Set("arrivalsTable", new Dictionary<string, List<string>>
            {
                ["Time"] = new List<string> { "0" }, ["Name"] = new List<string> { "part" }, ["Q"] = new List<string> { "1" },
            });
            var st = new SimuLean.Serialization.ElementConfig("st", "MultiServer", "st");
            st.Set("capacity", 1); st.Set("delayStrategy.strategyType", "Constant"); st.Set("delayStrategy.constantValue", 10.0);
            st.Set("processBy.team", "crew");
            if (preemption != null) st.Set("processBy.preemption", preemption);
            c.Elements.Add(src); c.Elements.Add(st); c.Elements.Add(new SimuLean.Serialization.ElementConfig("sink", "Sink", "sink"));
            c.Connections.Add(new SimuLean.Serialization.ConnectionConfig("src", "st", "General"));
            c.Connections.Add(new SimuLean.Serialization.ConnectionConfig("st", "sink", "General"));
            var team = new SimuLean.Serialization.ResourceTeamConfig { Id = "crew", Name = "crew", JobOnMemberStop = policy };
            team.Members.Add(new SimuLean.Serialization.ResourceMemberConfig { Name = "op" });
            c.ResourceTeams.Add(team);
            var hours = new SimuLean.Serialization.DowntimeConfig("hours", kind, "crew");
            if (kind == "Shift") hours.Set("shiftPattern", "Mon-Fri 06:00-14:00");
            else hours.Settings.Rows = new List<SimuLean.Serialization.DowntimeIntervalSettings> { SimuLean.Serialization.DowntimeIntervalSettings.Of("", 8, 16) };
            if (mode != null) hours.Set("mode", mode);
            c.Downtimes.Add(hours);

            var clock = new SimClock(1);
            var model = new SimuLean.Headless.HeadlessModelFactory(clock);
            model.BuildModel(c);
            double done = double.NaN;
            model.Find("sink").ItemEntered += (e, it) => done = clock.GetSimulationTime();
            model.StartModel();
            clock.AdvanceClock(12);
            string stationAt12 = model.Find("st").CurrentState.Name, memberAt12 = model.Executors.Single().CurrentState.Name;
            clock.AdvanceClock(48);
            return (done, stationAt12, memberAt12, model);
        }

        foreach (var (kind, policy) in new[] { ("Shift", ResourceStopPolicy.WaitForSame), ("Shift", ResourceStopPolicy.HandOver),
                                               ("Timetable", ResourceStopPolicy.WaitForSame) })
        {
            string what = $"{kind} on the team, Immediate, Resume, {policy}";
            var r = Run(kind, "Immediate", "Resume", policy);
            Near(r.done, 26, $"{what}: 8 h worked, paused 8 -> 24 (off), the remaining 2 h", 1e-4);   // a shift's dates: to 0.01 s
            Check(r.stationAt12 == ElementState.WAITING_FOR_RESOURCE.Name, $"{what}: the station waits for its resource at 12 ({r.stationAt12})");
            Check(r.memberAt12 == (kind == "Shift" ? "OFF_SHIFT" : "STOPPED"), $"{what}: the member is off at 12, not held ({r.memberAt12})");
            var op = r.model.Executors.Single();
            Near(op.GetTimeInState(ElementState.PROCESSING), 10, $"{what}: the member's working time is the job's 10 h, not the night");
            Near(r.model.Find("st").GetTimeInState(ElementState.WAITING_FOR_RESOURCE), 16, $"{what}: the station waited the 16 h off", 1e-4);
        }

        // Restart: the job starts again when the member is back (24 + 10); in an 8 h shift a 10 h job would never end
        var restart = Run("Timetable", "Immediate", "Restart", ResourceStopPolicy.WaitForSame);
        Near(restart.done, 34, "Restart: the job starts again when the member is back (24 + 10)");

        var afterCurrent = Run("Shift", null, "Resume", ResourceStopPolicy.WaitForSame);
        Near(afterCurrent.done, 10, "a shift's default stop (AfterCurrent): the member finishes the job in hand first");
        var noMode = Run("Shift", "Immediate", null, ResourceStopPolicy.WaitForSame);
        Near(noMode.done, 10, "no preemption mode on the use: the station keeps its process time while the member is off");
    }

    // A roster: one team of nurses, two on days (shift = 'day'), one on nights. Items every hour from Monday 06:00 (hours)
    // need a day nurse for 0.5 h. A Shift on nurses[shift == 'day'] (06:00-14:00 every day) stops the two day nurses from
    // 8 to 24; the night nurse is never stopped.
    static (SimuLean.Headless.HeadlessModelFactory model, SimClock clock) RosterModel(Action<SimuLean.Serialization.SimulationConfig> edit = null,
                                                                                    double run = 24)
    {
        var c = new SimuLean.Serialization.SimulationConfig
        {
            UseFixedSeed = true, Seed = 1, MaxSimulationTime = run, StartDateTime = "2026-11-02 06:00", TimeUnitSeconds = 3600,
        };
        var src = new SimuLean.Serialization.ElementConfig("src", "Source", "src");
        src.Set("mode", "Schedule");
        var times = Enumerable.Range(0, 24).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToList();
        src.Set("arrivalsTable", new Dictionary<string, List<string>>
        {
            ["Time"] = times, ["Name"] = times.Select(_ => "patient").ToList(), ["Q"] = times.Select(_ => "1").ToList(),
        });
        var st = new SimuLean.Serialization.ElementConfig("st", "MultiServer", "st");
        st.Set("capacity", 2); st.Set("delayStrategy.strategyType", "Constant"); st.Set("delayStrategy.constantValue", 0.5);
        st.Set("processBy.team", "nurses");
        st.Set("processBy.requirements", new List<SimuLean.Serialization.RequirementSettings> { SimuLean.Serialization.RequirementSettings.Of(1, "shift == 'day'", "", null) });
        c.Elements.Add(src); c.Elements.Add(st); c.Elements.Add(new SimuLean.Serialization.ElementConfig("sink", "Sink", "sink"));
        c.Connections.Add(new SimuLean.Serialization.ConnectionConfig("src", "st", "General"));
        c.Connections.Add(new SimuLean.Serialization.ConnectionConfig("st", "sink", "General"));
        var team = new SimuLean.Serialization.ResourceTeamConfig { Id = "nurses", Name = "nurses" };
        foreach (var (name, shift) in new[] { ("n1", "day"), ("n2", "day"), ("n3", "night") })
            team.Members.Add(new SimuLean.Serialization.ResourceMemberConfig { Name = name, Properties = { "shift = '" + shift + "'" } });
        c.ResourceTeams.Add(team);
        var days = new SimuLean.Serialization.DowntimeConfig("days", "Shift", "nurses[shift == 'day']");
        days.Set("shiftPattern", "Mon-Sun 06:00-14:00");
        c.Downtimes.Add(days);
        edit?.Invoke(c);
        var clock = new SimClock(1);
        var model = new SimuLean.Headless.HeadlessModelFactory(clock);
        model.BuildModel(c);
        model.StartModel();
        clock.AdvanceClock(run);
        return (model, clock);
    }

    static void TestShiftStopsOnlyTheMemberGroup()
    {
        var (model, _) = RosterModel();
        var gens = model.DowntimesById["days"];
        Check(gens.Count == 2, $"one generator per day nurse ({gens.Count})");
        Check(gens.Select(g => g.Target.Name).SequenceEqual(new[] { "n1", "n2" }), "the generators stop n1 and n2: " + string.Join(", ", gens.Select(g => g.Target.Name)));
        Check(gens.All(g => g.Name == "days:" + g.Target.Name), "each generator is named after its member, as a whole team's are");
        var byName = model.Executors.ToDictionary(e => e.Name);
        Near(byName["n1"].GetStateRatio(ElementState.OFF_SHIFT), 16.0 / 24, "n1 is off shift from 14:00 to 06:00", 1e-4);
        Near(byName["n2"].GetStateRatio(ElementState.OFF_SHIFT), 16.0 / 24, "n2 is off shift from 14:00 to 06:00", 1e-4);
        Near(byName["n3"].GetStateRatio(ElementState.OFF_SHIFT), 0, "the night nurse is never stopped by the day shift");
        // the day nurses did the 8 jobs of their shift (0..7, 0.5 h each); the jobs from 8 on wait for the next morning
        Near(byName["n1"].GetTimeInState(ElementState.PROCESSING) + byName["n2"].GetTimeInState(ElementState.PROCESSING), 4, "8 jobs of 0.5 h on shift", 1e-4);
        Check(model.Find("sink").StatsCollector.VarInput.Value == 8, $"8 patients seen by the day nurses ({model.Find("sink").StatsCollector.VarInput.Value})");

        // a second group of the same team on its own shift
        var (both, _) = RosterModel(c =>
        {
            var nights = new SimuLean.Serialization.DowntimeConfig("nights", "Shift", "nurses[shift == 'night']");
            nights.Set("shiftPattern", "Mon-Sun 22:00-06:00");
            c.Downtimes.Add(nights);
        });
        Check(both.DowntimesById["nights"].Single().Target.Name == "n3", "a second group on the same team: the night nurse");
        Near(both.Executors.Single(e => e.Name == "n3").GetStateRatio(ElementState.OFF_SHIFT), 16.0 / 24, "the night nurse is off 06:00-22:00", 1e-4);
    }

    // The KPI of a rostered group without any change to the results: a team has no on-shift utilisation, and the off-shift
    // members dilute team('T', 'utilization'); the group's own figure is its members' busy time over their time on shift.
    static void TestOnShiftUtilisationKpi()
    {
        var (model, _) = RosterModel(c => c.Kpis.Add(
            "day_onshift = (stat('n1', 'utilization') + stat('n2', 'utilization')) / (2 - stat('n1', 'state:OFF_SHIFT') - stat('n2', 'state:OFF_SHIFT'))"));
        var r = SimuLean.Results.RunResults.Capture(model, "roster");
        var m = r.Objects.First(o => o.Scope == SimuLean.Results.ResultScope.Model);
        Near(m[SimuLean.Results.ResultMetrics.Kpi("day_onshift")], 4.0 / 16, "4 h worked over 2 × 8 h on shift", 1e-4);
        var team = r.Find(SimuLean.Results.ResultScope.Team, "nurses");
        Check(team[SimuLean.Results.ResultMetrics.Utilization] < 0.1, $"the team's own utilisation is diluted by the night nurse and the nights ({team[SimuLean.Results.ResultMetrics.Utilization]})");
    }

    static void TestMemberGroupMisuseFails()
    {
        string Fails(string target, Action<SimuLean.Serialization.SimulationConfig> more = null)
        {
            try
            {
                RosterModel(c => { c.Downtimes[0].TargetIds[0] = target; more?.Invoke(c); }, run: 1);
                return null;
            }
            catch (FormatException e) { return e.Message; }
        }
        string e1 = Fails("st[shift == 'day']");
        Check(e1 != null && e1.Contains("is an element") && e1.Contains("days"), "an element's members: " + e1);
        string e2 = Fails("ghost[shift == 'day']");
        Check(e2 != null && e2.Contains("not a resource team"), "an unknown team: " + e2);
        string e3 = Fails("nurses[shift == 'evening']");
        Check(e3 != null && e3.Contains("no member") && e3.Contains("would stop nothing"), "a condition no member meets: " + e3);
        string e4 = Fails("nurses[grade == 'senior']");
        Check(e4 != null && e4.Contains("grade"), "a field no member has: " + e4);
        string e5 = Fails("nurses[]");
        Check(e5 != null && e5.Contains("no condition"), "empty brackets: " + e5);
        string e6 = Fails("nurses[shift == 'day' || shift == 'night']");
        Check(e6 != null && e6.Contains("expression"), "an expression, not conditions: " + e6);
        string e7 = Fails("nurses[shift == 'day']", c => c.Downtimes[0].TargetIds.Add("nurses"));
        Check(e7 != null && e7.Contains("target twice"), "a member reached through its group and its team: " + e7);
        string e8 = Fails("nurses[shift == 'day' | name]");
        Check(e8 != null && e8.Contains("order"), "an order: " + e8);
        string e9 = Fails("nurses[utilization < 0.5]");
        Check(e9 != null && e9.Contains("chosen once"), "a live field, read only at the build: " + e9);
        Check(Fails("nurses[name == 'n3']") == null, "a member's name chooses it");
    }

    // A pool of one bay lent to each patient for 2 h (hours). Patients at 0 and 1; after each release the bay is turned
    // round for 0.5 h, by an HCA when the pool has a crew. The HCA team may be off until a given time.
    static (SimuLean.Headless.HeadlessModelFactory model, List<double> done) BayModel(bool crew, double hcaOffUntil = 0,
                                                                                     Action<SimuLean.Serialization.SimulationConfig> edit = null)
    {
        var c = new SimuLean.Serialization.SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 8 };
        var src = new SimuLean.Serialization.ElementConfig("src", "Source", "src");
        src.Set("mode", "Schedule");
        src.Set("arrivalsTable", new Dictionary<string, List<string>>
        {
            ["Time"] = new List<string> { "0", "1" }, ["Name"] = new List<string> { "patient", "patient" }, ["Q"] = new List<string> { "1", "1" },
        });
        var st = new SimuLean.Serialization.ElementConfig("st", "MultiServer", "st");
        st.Set("capacity", 2); st.Set("delayStrategy.strategyType", "Constant"); st.Set("delayStrategy.constantValue", 2.0);
        st.Set("processBy.team", "bays");
        c.Elements.Add(src); c.Elements.Add(st); c.Elements.Add(new SimuLean.Serialization.ElementConfig("sink", "Sink", "sink"));
        c.Connections.Add(new SimuLean.Serialization.ConnectionConfig("src", "st", "General"));
        c.Connections.Add(new SimuLean.Serialization.ConnectionConfig("st", "sink", "General"));
        var bays = new SimuLean.Serialization.ResourceTeamConfig { Id = "bays", Name = "bays" };
        bays.Members.Add(new SimuLean.Serialization.ResourceMemberConfig { Name = "bay1" });
        bays.Set("turnaround.time", SimuLean.Serialization.SamplerSettings.Constant(0.5));
        if (crew) bays.Set("turnaround.team", "hcas");
        c.ResourceTeams.Add(bays);
        var hcas = new SimuLean.Serialization.ResourceTeamConfig { Id = "hcas", Name = "hcas" };
        hcas.Members.Add(new SimuLean.Serialization.ResourceMemberConfig { Name = "hca1" });
        c.ResourceTeams.Add(hcas);
        if (hcaOffUntil > 0)
        {
            var off = new SimuLean.Serialization.DowntimeConfig("off", "Timetable", "hcas");
            off.Settings.Rows = new List<SimuLean.Serialization.DowntimeIntervalSettings> { SimuLean.Serialization.DowntimeIntervalSettings.Of("", 0, hcaOffUntil) };
            c.Downtimes.Add(off);
        }
        edit?.Invoke(c);
        var clock = new SimClock(1);
        var model = new SimuLean.Headless.HeadlessModelFactory(clock);
        model.BuildModel(c);
        var done = new List<double>();
        model.Find("sink").ItemEntered += (e, it) => done.Add(clock.GetSimulationTime());
        model.StartModel();
        clock.AdvanceClock(8);
        return (model, done);
    }

    static void TestTurnaroundBeforeFreeAgain()
    {
        var (model, done) = BayModel(crew: false);
        Check(done.Count == 2, $"both patients seen ({done.Count})");
        Near(done[0], 2, "the first patient leaves the bay at 2");
        Near(done[1], 4.5, "the second gets the bay only after its turnaround (2 + 0.5), leaves at 4.5");
        var bay = model.Executors.Single(e => e.Name == "bay1");
        Near(bay.GetTimeInState(ElementState.SETUP), 1, "two turnarounds of 0.5 h show as SETUP");
        Near(bay.GetTimeInState(ElementState.PROCESSING), 4, "the patients' time is PROCESSING as before");
        Near(bay.Utilization, 5.0 / 8, "a turnaround is busy time");
        Check(bay.TasksDone == 2, $"a turnaround is not a task ({bay.TasksDone})");
        Check(bay.CurrentState == ElementState.IDLE, $"free after its last turnaround ({bay.CurrentState.Name})");

        // the bay's own stop (2.2 -> 2.7) pauses its turnaround: turned round at 3, the second patient leaves at 5
        var (_, paused) = BayModel(crew: false, edit: c =>
        {
            var off = new SimuLean.Serialization.DowntimeConfig("bayoff", "Timetable", "bays");
            off.Settings.Rows = new List<SimuLean.Serialization.DowntimeIntervalSettings> { SimuLean.Serialization.DowntimeIntervalSettings.Of("", 2.2, 0.5) };
            off.Set("mode", "Immediate");
            c.Downtimes.Add(off);
        });
        Near(paused[1], 5, "a stop pauses the turnaround (2 -> 2.2, 2.7 -> 3), the next patient waits for it");
    }

    static void TestTurnaroundCrewComesToTheMember()
    {
        var (model, done) = BayModel(crew: true);
        Near(done[1], 4.5, "a free HCA: the turnaround starts at once, the second patient leaves at 4.5");
        var hca = model.Executors.Single(e => e.Name == "hca1");
        Near(hca.GetTimeInState(ElementState.PROCESSING), 1, "the HCA works both turnarounds");
        Check(hca.UsageByRequester.ContainsKey("bay1"), "the HCA's usage names the bay it turned round");
        Check(hca.TasksDone == 2, $"each turnaround is a task of the crew ({hca.TasksDone})");

        // the HCAs are off until 3: the bay released at 2 waits for its crew (not busy), then its turnaround runs 3 -> 3.5
        var (waiting, done2) = BayModel(crew: true, hcaOffUntil: 3);
        var bay = waiting.Executors.Single(e => e.Name == "bay1");
        Near(done2[1], 5.5, "the second patient gets the bay at 3.5, leaves at 5.5");
        Near(bay.GetTimeInState(ElementState.WAITING_FOR_RESOURCE), 1, "the bay waits for its crew 2 -> 3");
        Near(bay.GetTimeInState(ElementState.SETUP), 1, "and is turned round twice");
        Near(bay.Utilization, 5.0 / 8, "the wait for the crew is not busy time");
    }

    static void TestTurnaroundMisuseFails()
    {
        string Fails(Action<SimuLean.Serialization.SimulationConfig> edit)
        {
            try { BayModel(crew: false, edit: edit); return null; }
            catch (Exception e) when (e is FormatException || e is ArgumentException) { return e.Message; }
        }
        string e1 = Fails(c => { var b = c.ResourceTeams[0]; b.Turnaround.Time = null; b.Set("turnaround.team", "hcas"); });
        Check(e1 != null && e1.Contains("turnaround.time") && e1.Contains("bays"), "a crew without a time: " + e1);
        string e2 = Fails(c => c.ResourceTeams[0].Set("turnaround.team", "bays"));
        Check(e2 != null && e2.Contains("own"), "a crew of the team itself: " + e2);
        string e3 = Fails(c => c.ResourceTeams[0].Set("turnaround.team", "ghosts"));
        Check(e3 != null && e3.Contains("ghosts"), "an unknown crew team: " + e3);
    }
}
