// Standalone tests of the milk run (tugger train with tours, empties, departure rules): hand-computed tour
// times, link statistics, capacity rules, a destination that is full on arrival, a break of the member, network travel.
// Run: dotnet run  (from StandaloneTests/milkruntests)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean;
using SimuLean.Headless;
using SimuLean.Resources;
using SimuLean.Results;
using SimuLean.Serialization;
using SimuLean.Testing;

static class Program
{
    static int passed, failed;

    static void Check(bool cond, string what)
    {
        if (cond) passed++;
        else { failed++; Console.WriteLine("  FAIL: " + what); }
    }

    static void Near(double actual, double expected, string what, double tol = 1e-9)
        => Check(Math.Abs(actual - expected) <= tol, $"{what}: expected {expected.ToString(CultureInfo.InvariantCulture)}, got {actual.ToString(CultureInfo.InvariantCulture)}");

    static int Main()
    {
        Run("TaskSequence.Expand inserts steps where it is reached", TestExpand);
        Run("Basic tour: load in turn up to capacity, legs, unload per stop; waiting when nothing is ready", TestBasic);
        Run("The labels set when an item leaves and when it enters, carried by a milk run", TestLabels);
        Run("A flow rack passing its bins through is a milk run's origin: the train loads them", TestFlowRackOrigin);
        Run("A rack delivering to the lane: the train loads each bin at its location, the team only puts away", TestRackLocationsMilkRun);
        Run("The departure wait is its own state (WAITING_DEPARTURE): not busy, the member still reserved", TestDepartureWaitNotBusy);
        Run("Reference model milk_run_two_tours: hand-checked tours A, B, A, B, A, empties, stages, link statistics", TestReference);
        Run("Departure: Schedule (every 50) and All rule", TestScheduleAndAll);
        Run("A run that ends when nothing is left does not wait for a departure with nothing to carry, and does for one with something", TestScheduleWithNothingToCarry);
        Run("A train waits its longest wait only while there is something to carry, and it counts from its arrival", TestMaxWaitWithNothingToCarry);
        Run("What a milk run leaves at its origins with nothing left to do is told at the end; a run cut short, a full line and empties left are not", TestLeftUndelivered);
        Run("Pattern on demand; capacity by carrier type", TestOnDemandAndTypes);
        Run("Departure rule per flow: a full load (min per tour, queued carriers counted) and optional flows", TestMinPerTourAndOptional);
        Run("A destination full on arrival keeps the train HELD until it has room", TestFullDestination);
        Run("Two milk runs into one destination count each other's promised room", TestTwoMilkRunsShareRoom);
        Run("A break of the member pauses the tour", TestBreak);
        Run("Spatial train: network travel between the stops' locations", TestNetwork);
        Run("Config errors fail loudly", TestErrors);
        Run("Origin access Any: a carrier behind one whose destination is full goes on the tour; Head: it waits for its turn", TestOriginAccess);
        Run("A machine's state, its content and a property are values of a routing expression", TestMachineState);
        Console.WriteLine($"\n{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    static void Run(string name, Action test)
    {
        Console.WriteLine("- " + name);
        try { test(); }
        catch (Exception ex) { failed++; Console.WriteLine("  EXCEPTION: " + ex); }
    }

    // ── model helpers ───────────────────────────────────────────────────

    static ElementConfig El(string id, string type) => new ElementConfig(id, type, id);

    static ElementConfig Queue(string id, int cap) { var e = El(id, "Queue"); e.Set("capacity", cap); return e; }

    static ElementConfig Server(string id, double time)
    {
        var e = El(id, "MultiServer");
        e.Set("capacity", 1); e.Set("delayStrategy.strategyType", "Constant"); e.Set("delayStrategy.constantValue", time);
        return e;
    }

    static ElementConfig Batches(string id, string type, params (double time, int count)[] rows)
    {
        var table = new Dictionary<string, List<string>> { ["Time"] = new List<string>(), ["Name"] = new List<string>(), ["Q"] = new List<string>() };
        foreach (var r in rows)
        {
            table["Time"].Add(r.time.ToString(CultureInfo.InvariantCulture)); table["Name"].Add(type); table["Q"].Add(r.count.ToString(CultureInfo.InvariantCulture));
        }
        var e = El(id, "Source");
        e.Set("mode", "Schedule"); e.Set("arrivalsTable", table);
        return e;
    }

    /// <summary>4 A + 2 B at the depot; lineA (2) at S1, lineB (5) at S2, nothing consumed; one type, capacity 3;
    /// load 1, unload 2; legs D→S1 10, S1→S2 5, S2→D 12.</summary>
    static SimulationConfig Basic()
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = 100 };
        c.Elements.Add(Batches("srcA", "WagonA", (0, 4))); c.Elements.Add(Batches("srcB", "ToteB", (0, 2)));
        c.Elements.Add(Queue("orgA", 10)); c.Elements.Add(Queue("orgB", 10));
        c.Elements.Add(Queue("lineA", 2)); c.Elements.Add(Queue("lineB", 5));
        c.Connections.Add(new ConnectionConfig("srcA", "orgA", "General")); c.Connections.Add(new ConnectionConfig("srcB", "orgB", "General"));
        var t = new ResourceTeamConfig { Id = "tug", Name = "tug" };
        t.Members.Add(new ResourceMemberConfig { Name = "Tugger", LoadTime = 1, UnloadTime = 2 });
        c.ResourceTeams.Add(t);
        var mr = El("milk", "MilkRun");
        mr.Set("transportBy.team", "tug");
        mr.Set("capacity", 3);
        mr.Set("stops", new List<MilkRunStopSettings> { MilkRunStopSettings.Of("S1", "", null), MilkRunStopSettings.Of("S2", "", null) });
        mr.Set("flows", new List<MilkRunFlowSettings> { MilkRunFlowSettings.Of("fA", "orgA", "S1", "lineA"), MilkRunFlowSettings.Of("fB", "orgB", "S2", "lineB") });
        mr.Set("legs", new List<MilkRunLegSettings>
            { MilkRunLegSettings.Of("Depot", "S1", SamplerSettings.Constant(10)), MilkRunLegSettings.Of("S1", "S2", SamplerSettings.Constant(5)), MilkRunLegSettings.Of("S2", "Depot", SamplerSettings.Constant(12)) });
        c.Elements.Add(mr);
        return c;
    }

    sealed class Run1
    {
        public SimClock Clock; public HeadlessModelFactory Factory; public Dictionary<string, Element> El;
        public MilkRun Milk; public List<(double end, string type, double depart)> Tours = new List<(double, string, double)>();
        public TaskExecutor Member => Factory.Executors[0];
    }

    static Run1 Build(SimulationConfig c, Action<Run1> before = null)
    {
        var r = new Run1 { Clock = new SimClock(c.Seed) };
        r.Factory = new HeadlessModelFactory(r.Clock);
        r.El = r.Factory.BuildModel(c);
        r.Milk = (MilkRun)r.El["milk"];
        r.Milk.TourEnded += (m, t) => r.Tours.Add((r.Clock.GetSimulationTime(), t.TourType.Name, t.DepartTime));
        r.Factory.StartModel();
        before?.Invoke(r);
        r.Clock.AdvanceClock(c.MaxSimulationTime);
        return r;
    }

    static string Ends(Run1 r) => string.Join(" ", r.Tours.Select(t => t.end.ToString(CultureInfo.InvariantCulture)));

    sealed class At : IEvent { readonly Action a; public At(Action a) { this.a = a; } public void Execute() => a(); }

    // ── tests ───────────────────────────────────────────────────────────

    static void TestExpand()
    {
        var clock = new SimClock(1);
        var ex = new TaskExecutor("X", clock);
        ex.Start();
        var log = new List<string>();
        int n = 0;
        var task = new TaskSequence(TaskType.Other);
        task.Process(1)
            .Expand(t => { t.Callback(() => log.Add("a@" + clock.GetSimulationTime())).Process(2); })
            .Expand(t => { if (n++ < 2) t.Process(1).Callback(() => log.Add("loop@" + clock.GetSimulationTime())); })
            .Callback(() => log.Add("end@" + clock.GetSimulationTime()));
        ex.Execute(task);
        clock.AdvanceClock(100);
        Check(string.Join(" ", log) == "a@1 loop@4 end@4", string.Join(" ", log));
        Check(task.IsDone && ex.TasksDone == 1, "task completed");
        bool threw = false;
        try { task.Process(1); } catch (InvalidOperationException) { threw = true; }
        Check(threw, "no steps added after the start outside an expansion");
    }

    // A carton flow rack (a storage of FIFO lanes, no transport team) that passes its bins through is the milk run's
    // origin: 6 bins at 0 into the rack (dwell `dwell`), the train (capacity 3, load 1, unload 2, legs 10 / 12) takes them
    // to a line side of 10.
    static SimulationConfig FlowRackOrigin(double dwell)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = 200 };
        c.Elements.Add(Batches("src", "Bin", (0, 6)));
        var rack = El("rack", "StorageSystem");
        rack.SettingsAs<StorageSystemSettings>().Lanes = new List<StorageLaneSettings>
        {
            StorageLaneSettings.Of("L1", 0, 0, 0, 4, SimuLean.Storage.AccessDiscipline.Fifo, SimuLean.Storage.SkuConstraint.Mixed, null),
            StorageLaneSettings.Of("L2", 1, 0, 0, 4, SimuLean.Storage.AccessDiscipline.Fifo, SimuLean.Storage.SkuConstraint.Mixed, null),
        };
        rack.Set("releaseAfterDwell", true);
        rack.Set("minimumDwellTime", dwell);
        c.Elements.Add(rack);
        c.Elements.Add(Queue("line", 10));
        c.Connections.Add(new ConnectionConfig("src", "rack", "General"));
        var t = new ResourceTeamConfig { Id = "tug", Name = "tug" };
        t.Members.Add(new ResourceMemberConfig { Name = "Tugger", LoadTime = 1, UnloadTime = 2 });
        c.ResourceTeams.Add(t);
        var mr = El("milk", "MilkRun");
        mr.Set("transportBy.team", "tug");
        mr.Set("capacity", 3);
        mr.Set("stops", new List<MilkRunStopSettings> { MilkRunStopSettings.Of("S1", "", null) });
        mr.Set("flows", new List<MilkRunFlowSettings> { MilkRunFlowSettings.Of("f", "rack", "S1", "line") });
        mr.Set("legs", new List<MilkRunLegSettings>
            { MilkRunLegSettings.Of("Depot", "S1", SamplerSettings.Constant(10)), MilkRunLegSettings.Of("S1", "Depot", SamplerSettings.Constant(12)) });
        c.Elements.Add(mr);
        return c;
    }

    static void TestFlowRackOrigin()
    {
        foreach (double dwell in new[] { 0.0, 5.0 })
        {
            var r = Build(FlowRackOrigin(dwell));
            var rack = r.El["rack"]; var line = r.El["line"];
            Check(r.Milk.Delivered == 6 && line.GetQueueLength() == 6,
                  $"dwell {dwell}: every bin reaches the line side (delivered {r.Milk.Delivered}, line {line.GetQueueLength()}, rack {rack.GetQueueLength()}, tours {r.Milk.Tours})");
            Check(rack.GetStatsOutputCount() == 6 && line.GetStatsInputCount() == 6, $"dwell {dwell}: link statistics rack out 6, line in 6 ({rack.GetStatsOutputCount()}, {line.GetStatsInputCount()})");
            Check(r.Milk.Tours == 2, $"dwell {dwell}: two full tours, not one bin per tour ({r.Milk.Tours})");
        }

        // a train that leaves only with a full load (3): it saw one bin at a time and never left
        var full = FlowRackOrigin(0);
        full.Elements.Find(e => e.Id == "milk").Set("flowReadiness", new List<MilkRunReadinessSettings> { MilkRunReadinessSettings.Of("f", 3, false) });
        var rf = Build(full);
        Check(rf.Milk.Tours == 2 && rf.Milk.Delivered == 6, $"a full-load departure rule: two tours of 3 ({rf.Milk.Tours} tours, {rf.Milk.Delivered} delivered)");

        // 12 bins into a rack of 8 places, bins moved by an operator to the outbound point: a released bin keeps its lane
        // place until the train takes it, so the rack never holds more than its places
        var team = FlowRackOrigin(0);
        team.Elements[0] = Batches("src", "Bin", (0, 12));
        team.Elements.Find(e => e.Id == "line").Set("capacity", 12);
        team.Network = new NetworkConfig();
        team.Network.Nodes.Add(NetworkNodeConfig.Of("io", 0, 0, 0)); team.Network.Nodes.Add(NetworkNodeConfig.Of("n1", 2, 0, 0)); team.Network.Nodes.Add(NetworkNodeConfig.Of("n2", 4, 0, 0));
        var op = new ResourceTeamConfig { Id = "op", Name = "op" };
        op.Members.Add(new ResourceMemberConfig { Name = "Op", LoadTime = 1, UnloadTime = 1 });
        team.ResourceTeams.Add(op);
        var rackCfg = team.Elements.Find(e => e.Id == "rack");
        var lanes = rackCfg.SettingsAs<StorageSystemSettings>().Lanes; lanes[0].Node = "n1"; lanes[1].Node = "n2";
        rackCfg.Set("location", "io"); rackCfg.Set("transportBy.team", "op");
        team.Elements.Find(e => e.Id == "milk").Set("flowReadiness", new List<MilkRunReadinessSettings> { MilkRunReadinessSettings.Of("f", 3, false) });
        team.MaxSimulationTime = 400;
        int most = 0;
        var rt = Build(team, x => x.El["rack"].ItemEntered += (e, it) => most = Math.Max(most, e.GetQueueLength()));
        Check(most <= 8, $"never more than its 8 places ({most})");
        Check(rt.Milk.Delivered == 12 && rt.Milk.Tours == 4, $"every bin by full tours ({rt.Milk.Delivered} delivered, {rt.Milk.Tours} tours)");
    }

    // shelving of 8 one-bin locations (each its own point), put away by an operator, passing its bins to a milk run with
    // deliverToLane: a released bin waits at its location, the train collects it there — the operator never carries a bin
    // back out to the rack's I/O point, so the rack holds its bins at their locations, never more than its places
    static void TestRackLocationsMilkRun()
    {
        var c = FlowRackOrigin(0);
        c.Elements[0] = Batches("src", "Bin", (0, 12));
        c.Elements.Find(e => e.Id == "line").Set("capacity", 12);
        c.Network = new NetworkConfig();
        c.Network.Nodes.Add(NetworkNodeConfig.Of("io", 0, 0, 0));
        var rackCfg = c.Elements.Find(e => e.Id == "rack");
        var lanes = new List<StorageLaneSettings>();
        for (int i = 0; i < 8; i++)
        {
            lanes.Add(StorageLaneSettings.Of("L" + i, 1 + i, 0, 0, 1, SimuLean.Storage.AccessDiscipline.Direct, SimuLean.Storage.SkuConstraint.Mixed, "n" + i));
            c.Network.Nodes.Add(NetworkNodeConfig.Of("n" + i, 1 + i, 0, 0));
        }
        rackCfg.SettingsAs<StorageSystemSettings>().Lanes = lanes;
        var op = new ResourceTeamConfig { Id = "op", Name = "op" };
        op.Members.Add(new ResourceMemberConfig { Name = "Op", LoadTime = 1, UnloadTime = 1 });
        c.ResourceTeams.Add(op);
        rackCfg.Set("location", "io"); rackCfg.Set("transportBy.team", "op");
        rackCfg.Set("putAwayByTransport", true); rackCfg.Set("deliverToLane", true);
        c.MaxSimulationTime = 400;
        int most = 0;
        var r = Build(c, x => x.El["rack"].ItemEntered += (e, it) => most = Math.Max(most, e.GetQueueLength()));
        var rack = (SimuLean.Storage.StorageSystem)r.El["rack"];
        Check(r.Milk.Delivered == 12, $"every bin reaches the line side ({r.Milk.Delivered})");
        Check(most <= 8, $"never more than its 8 locations ({most})");
        Check(rack.TotalPutaways == 12, $"the operator put every bin away ({rack.TotalPutaways})");
        Check(r.Factory.Executors.Count(x => x.Name == "Op") == 1 && r.Factory.Executors.First(x => x.Name == "Op").TasksDone == 12,
              $"the operator's tasks are the 12 put-aways only, no retrieval walks ({r.Factory.Executors.First(x => x.Name == "Op").TasksDone})");
    }

    static void TestLabels()
    {
        var c = Basic();
        c.Elements.Find(e => e.Id == "orgA").Set("exitLabels", new List<string> { "tout = now()" });
        c.Elements.Find(e => e.Id == "lineA").Set("entryLabels", new List<string> { "tarr = now()", "n = (item.n ?? 0) + 1" });
        var arrived = new List<string>();
        Build(c, r => r.El["lineA"].ItemEntered += (_, i) => arrived.Add($"{i.GetLabelOrDefault("tout")} {i.GetLabelOrDefault("tarr")} {i.GetLabelOrDefault("n")}"));
        Check(string.Join(" / ", arrived) == "0 15 1 / 2 17 1" || string.Join(" / ", arrived) == "1 15 1 / 3 17 1", "loaded, and put down: " + string.Join(" / ", arrived));
    }

    static void TestBasic()
    {
        var r = Build(Basic());
        // tour 1: load A1, B1, A2 (0–3; lineA has room for 2), D→S1 3–13, unload A1, A2 13–17, S1→S2 17–22, unload B1 22–24,
        // S2→D 24–36. Tour 2 at 36: only B2 (lineA full): load 36–37, →S1 47, →S2 52, unload 52–54, →D 66. Then nothing is ready.
        Check(Ends(r) == "36 66", "tour ends " + Ends(r));
        var m = r.Milk;
        Check(m.Tours == 2 && m.Delivered == 4 && m.DeliveredByFlow["fA"] == 2 && m.DeliveredByFlow["fB"] == 2, "deliveries");
        Near(m.TourTime.Average, 33, "tour time avg"); Near(m.TourTime.Max, 36, "tour time max");
        Near(m.DepotStage.Average, 2, "depot stage (3, 1)"); Near(m.OutboundStage.Average, (21 + 17) / 2.0, "outbound stage");
        Near(m.ReturnStage.Average, 12, "return stage"); Near(m.EmptiesStage.Average, 0, "no empties");
        Near(m.DepartureWait.Average, 0, "no waiting");
        Check(r.El["orgA"].GetStatsOutputCount() == 2 && r.El["lineA"].GetStatsInputCount() == 2, "link statistics: orgA out 2, lineA in 2");
        Check(r.El["orgA"].GetQueueLength() == 2 && r.El["orgB"].GetQueueLength() == 0, "two A left at the depot");
        // main's queue rule: items waiting for a puller (a list, or the milk run that serves the queue) are not
        // blocked — the queue holds, PROCESSING
        Check(r.El["orgA"].CurrentState == ElementState.PROCESSING, "origin holding (not BLOCKED) while its carriers wait for the train");
        Check(m.CurrentState == MilkRun.WAITING_DEPARTURE, "milk run waiting for departure at the end");
        var ex = r.Member;
        Near(ex.GetTimeInState(ResourceStates.WAITING_DEPARTURE), 34, "member WAITING_DEPARTURE at the depot 66–100");
        Near(ex.GetTimeInState(ResourceStates.WAITING), 0, "no busy WAITING");
        Near(ex.GetTimeInState(ResourceStates.LOADING), 4, "loading 4 carriers");
        Near(ex.GetTimeInState(ResourceStates.UNLOADING), 8, "unloading 4 carriers");
        Check(ex.TasksDone == 2, "one task per tour");
    }

    // the train waiting at the depot for its departure rule keeps its member (the tour
    // task) but the wait is not utilisation.
    static void TestDepartureWaitNotBusy()
    {
        var r = Build(Basic());   // tours end at 36 and 66, then nothing is ready: waits 66–100
        var ex = r.Member;
        Check(ex.CurrentState == ResourceStates.WAITING_DEPARTURE, $"member waiting for departure at the end ({ex.CurrentState.Name})");
        Check(!ResourceStates.Busy.Contains(ResourceStates.WAITING_DEPARTURE), "WAITING_DEPARTURE is not a busy state");
        Check(ex.CurrentTask != null && !ex.IsAvailable, "the member keeps its tour task: not available");
        Near(ex.Utilization, (100 - 34) / 100.0, "utilisation leaves out the departure wait");
        // another requester of the same team gets nothing while the train waits
        var team = r.Factory.Teams.Values.Single();
        bool granted = false;
        var other = new ResourceRequest(r.El["lineA"], TaskType.Transport, (q, g) => granted = true);
        team.Request(other);
        r.Clock.AdvanceClock(150);
        Check(!granted && other.State == RequestState.Pending, $"a second request stays pending ({other.State})");
        Check(ex.CurrentTask != null && ex.CurrentState == ResourceStates.WAITING_DEPARTURE, "still reserved for the train");
        // results: through RunResults / ResultMetrics
        var res = RunResults.Capture(r.Factory, "milk");
        var o = res.Find(ResultScope.Resource, ex.Name) ?? res.Objects.FirstOrDefault(x => x.Scope == ResultScope.Resource);
        Check(o != null && o.TryGet(ResultMetrics.State("WAITING_DEPARTURE"), out double w) && Math.Abs(w - 84 / 150.0) < 1e-9,
              "RunResults: state:WAITING_DEPARTURE = 84 / 150");
        Check(o != null && o.TryGet(ResultMetrics.Utilization, out double u) && Math.Abs(u - 66 / 150.0) < 1e-9, "RunResults: utilization = 66 / 150");
        Check(o != null && !o.TryGet(ResultMetrics.State("WAITING"), out _), "RunResults: no state:WAITING");
        Check(ElementState.IsKnown("WAITING_DEPARTURE"), "a known state name for studies");
    }

    static void TestReference()
    {
        var r = Build(ReferenceModels.MilkRunTwoTours());
        Check(Ends(r) == "41 77 122 186 227", "tour ends " + Ends(r));
        Check(string.Join("", r.Tours.Select(t => t.type)) == "ABABA", "types " + string.Join("", r.Tours.Select(t => t.type)));
        Check(string.Join(" ", r.Tours.Select(t => t.depart.ToString(CultureInfo.InvariantCulture))) == "4 44 80 153 188",
              "departures " + string.Join(" ", r.Tours.Select(t => t.depart.ToString(CultureInfo.InvariantCulture))));
        var m = r.Milk;
        Check(m.DeliveredByFlow["fA"] == 6 && m.DeliveredByFlow["fB"] == 9, $"delivered fA {m.DeliveredByFlow["fA"]} fB {m.DeliveredByFlow["fB"]}");
        Check(m.EmptiesReturned == 12, "empties returned " + m.EmptiesReturned);
        Check(r.El["emptyDock"].GetStatsInputCount() == 12, "empties enter the dock through the link");
        Check(r.El["mtA"].GetStatsOutputCount() == 4 && r.El["mtB"].GetStatsOutputCount() == 8, "empties leave their queues through the link");
        Near(m.DepartureWait.Average * m.DepartureWait.Count, 28, "waited 122 → 150 for the B carriers");
        // stages: depot (4, 3, 3, 31, 2), outbound (25, 19, 26, 19, 23), return 12, empties (0, 2, 4, 2, 4)
        Near(m.DepotStage.Average, 43 / 5.0, "depot stage avg");
        Near(m.OutboundStage.Average, 112 / 5.0, "outbound stage avg");
        Near(m.ReturnStage.Average, 12, "return stage avg");
        Near(m.EmptiesStage.Average, 12 / 5.0, "empties stage avg");
        Near(m.TourTime.Max, 64, "longest tour (B, with the wait)");
        Check(m.ToursByType["A"] == 3 && m.ToursByType["B"] == 2, "tours by type");
        Near(r.Member.GetTimeInState(ResourceStates.WAITING_DEPARTURE), 28 + 73, "member waits for departure 122–150 and 227–300");

        var res = RunResults.Capture(r.Factory, "milk");
        var o = res.Find(ResultScope.Element, "milk");
        Check(o != null && o.TryGet(ResultMetrics.Tours, out double tours) && tours == 5, "RunResults: tours");
        Check(o != null && o.TryGet(ResultMetrics.ToursOf("B"), out double b) && b == 2, "RunResults: tours:B");
        Check(o != null && o.TryGet(ResultMetrics.DeliveredBy("fB"), out double fb) && fb == 9, "RunResults: delivered:fB");
        Check(o != null && o.TryGet(ResultMetrics.DepartureWaitTotal, out double w) && Math.Abs(w - 28) < 1e-9, "RunResults: departure_wait_total");
    }

    static int pendingWithout;

    static void TestScheduleAndAll()
    {
        var c = Basic();
        var mr = c.Elements.Find(e => e.Id == "milk");
        mr.Set("departure", "Schedule");
        mr.Set("departureInterval", 50.0);
        mr.Set("firstDeparture", 0.0);
        c.MaxSimulationTime = 130;
        var r = Build(c);
        // 0: as the basic tour (36); 50: B2 (51 → S1 61 → S2 66, unload 66–68 → 80); 100: nothing, the train goes round (127).
        Check(Ends(r) == "36 80 127", "scheduled tour ends " + Ends(r));
        Near(r.Milk.DepartureWait.Average * r.Milk.DepartureWait.Count, 0 + 14 + 20, "waits for the timetable");

        var c2 = Basic();
        c2.Elements.Find(e => e.Id == "milk").Set("readyRule", "All");
        var r2 = Build(c2);
        Check(Ends(r2) == "36", "All: the second tour waits while lineA is full (" + Ends(r2) + ")");

        // All + ReadyMaxWait 20: back at 36, lineA is full, so All is not met; at 56 the train leaves with what is ready (the B).
        var c3 = Basic();
        var m3 = c3.Elements.Find(e => e.Id == "milk");
        m3.Set("readyRule", "All");
        m3.Set("readyMaxWait", 20.0);
        var r3 = Build(c3);
        Check(r3.Tours.Count == 2, "max wait: a second tour (" + Ends(r3) + ")");
        if (r3.Tours.Count == 2) Near(r3.Tours[1].depart, 57, "it leaves after waiting 20 (loads the B at 56–57)");

        // the end of its wait goes with it: a train that left for another reason leaves nothing pending behind
        foreach (double wait in new[] { 0.0, 400.0 })
        {
            var c4 = Basic();
            c4.Elements.Find(e => e.Id == "milk").Set("readyMaxWait", wait);
            int pending = -1;
            Build(c4, run => run.Clock.ScheduleEvent(new At(() => pending = run.Clock.PendingEventCount), 5));
            if (wait == 0) pendingWithout = pending;
            else Check(pending == pendingWithout, $"a train on its way with a wait of {wait}: {pending} events pending, {pendingWithout} without it");
        }
    }

    static void TestScheduleWithNothingToCarry()
    {
        // both lines have room for everything; the run ends when nothing is left, or at 100000
        (Run1 run, double end) Runs(Action<ElementConfig> set, params (double, int)[] a)
        {
            var c = Basic();
            c.MaxSimulationTime = 100000; c.StopWhenEmpty = true;
            c.Elements.RemoveAll(e => e.Id == "lineA" || e.Id == "lineB" || e.Id == "srcA" || e.Id == "srcB");
            c.Elements.Add(Queue("lineA", 100)); c.Elements.Add(Queue("lineB", 100));
            c.Elements.Add(Batches("srcA", "WagonA", a)); c.Elements.Add(Batches("srcB", "ToteB", (0, 1)));
            var m = c.Elements.Find(e => e.Id == "milk");
            m.Set("departure", "ScheduleWhenReady"); m.Set("departureInterval", 300.0);
            set?.Invoke(m);
            var run = Build(c);
            return (run, run.Clock.GetSimulationTime());
        }
        void EndsWithItsTour(string what, (Run1 run, double end) r, params double[] departures)
        {
            Check(r.end == r.run.Tours[r.run.Tours.Count - 1].end, $"{what}: the run ends with its last tour ({r.end}; {Ends(r.run)})");
            Check(r.run.Tours.Select(t => 300 * Math.Floor(t.depart / 300)).SequenceEqual(departures), $"{what}: departures in the slots {string.Join(" ", departures)} ({string.Join(" ", r.run.Tours.Select(t => t.depart))})");
        }
        EndsWithItsTour("one tour", Runs(null, (0, 2)), 0);
        EndsWithItsTour("what one train cannot take waits for the next departure", Runs(null, (0, 5)), 0, 300);
        EndsWithItsTour("a load that comes at 1000 leaves then, a departure being due", Runs(m => m.Set("firstDeparture", 100.0), (0, 2), (1000, 1)), 0, 900);
        EndsWithItsTour("a timetable of 0 and 5000", Runs(m => m.Set("timetable", new[] { 0.0, 5000.0 }), (0, 2)), 0);
        EndsWithItsTour("a timetable every 10000", Runs(m => { m.Set("timetable", new[] { 0.0 }); m.Set("timetableCycle", 10000.0); }, (0, 2)), 0);
        EndsWithItsTour("with a longest wait", Runs(m => m.Set("readyMaxWait", 50.0), (0, 2)), 0);
    }

    static void TestLeftUndelivered()
    {
        (Run1 run, List<string> told) End(double wait, string filter, int lineA = 100, double until = 5000, Action<SimulationConfig> also = null)
        {
            var c = Basic();
            c.MaxSimulationTime = until; c.StopWhenEmpty = true;
            c.Elements.RemoveAll(e => e.Id == "lineA" || e.Id == "lineB");
            c.Elements.Add(Queue("lineA", lineA)); c.Elements.Add(Queue("lineB", 100));
            var m = c.Elements.Find(e => e.Id == "milk");
            var a = MilkRunFlowSettings.Of("fA", "orgA", "S1", "lineA");
            a.Filter = filter;
            m.Set("flows", new List<MilkRunFlowSettings> { a, MilkRunFlowSettings.Of("fB", "orgB", "S2", "lineB") });
            m.Set("readyMaxWait", wait);
            also?.Invoke(c);
            var r = Build(c);
            RunResults.Capture(r.Factory);   // looked at twice, told once
            return (r, RunResults.Capture(r.Factory).Info.Warnings.Select(w => w.Text).Where(t => t.Contains("undelivered")).ToList());
        }
        var (run, told) = End(500, "now() > 900");
        Check(run.Milk.Delivered == 2 && run.Clock.Context.Run.EndReason == RunEndReason.Finished, $"the four of the filter stay: {run.Milk.Delivered} delivered, {run.Clock.Context.Run.EndReason}");
        Check(told.Count == 1 && told[0].Contains("'milk'") && told[0].Contains("4 load(s)") && told[0].Contains("'orgA'") && told[0].Contains("500"), "they are told: " + string.Join(" | ", told));
        Check(End(0, "now() > 900").told.Count == 1, "without a longest wait too");

        var all = End(1000, "now() > 900");
        Check(all.run.Milk.Delivered == 6 && all.told.Count == 0, $"a filter that opens within the wait: all delivered, nothing told ({all.run.Milk.Delivered}; {string.Join(" | ", all.told)})");
        Check(End(500, null).told.Count == 0, "no filter: nothing told");
        Check(End(500, "now() > 900", until: 60).told.Count == 0, "a run cut before: its loads are under way");
        var full = End(0, null, lineA: 2);
        Check(full.run.Milk.Delivered == 4 && full.told.Count == 0, $"a line side that is full has all it can take ({full.run.Milk.Delivered}; {string.Join(" | ", full.told)})");
        // one origin for two lines, one of them full: whose the loads left are, only the filters know
        var shared = End(0, null, lineA: 2, also: c =>
        {
            c.Connections.RemoveAll(x => x.SourceId == "srcB"); c.Connections.Add(new ConnectionConfig("srcB", "orgA", "General"));
            var m = c.Elements.Find(e => e.Id == "milk");
            var a = MilkRunFlowSettings.Of("fA", "orgA", "S1", "lineA"); a.Filter = "item.type == 'WagonA'";
            var b = MilkRunFlowSettings.Of("fB", "orgA", "S2", "lineB"); b.Filter = "item.type == 'ToteB'";
            m.Set("originAccess", "Any");
            m.Set("flows", new List<MilkRunFlowSettings> { a, b });
        });
        Check(shared.run.Milk.Delivered == 4 && shared.run.El["orgA"].GetQueueLength() == 2 && shared.told.Count == 0, $"what is left is for the full line ({shared.run.Milk.Delivered}; {string.Join(" | ", shared.told)})");
        // what minPerTour and optional ask for: no tour for less than a full load, none for an optional flow alone
        foreach (var (what, lineA, set, left) in new (string, int, Action<ElementConfig, MilkRunFlowSettings>, int)[]
        {
            ("room for 2 of the 4 of a second tour", 6, (m, f) => m.Set("flowReadiness", new List<MilkRunReadinessSettings> { MilkRunReadinessSettings.Of("fA", 4, false) }), 4),
            ("two left of a flow that goes by threes", 100, (m, f) => m.Set("flowReadiness", new List<MilkRunReadinessSettings> { MilkRunReadinessSettings.Of("fA", 3, false) }), 2),
            ("an optional flow", 100, (m, f) =>
            {
                f.MaxPerTour = 1;
                m.Set("flows", new List<MilkRunFlowSettings> { f, MilkRunFlowSettings.Of("fB", "orgB", "S2", "lineB") });
                m.Set("flowReadiness", new List<MilkRunReadinessSettings> { MilkRunReadinessSettings.Of("fA", 0, true) });
            }, 7),
        })
        {
            var (r, said) = End(0, null, lineA: lineA, also: c =>
            {
                var m = c.Elements.Find(e => e.Id == "milk");
                var a = MilkRunFlowSettings.Of("fA", "orgA", "S1", "lineA");
                c.Elements.RemoveAll(e => e.Id == "srcA"); c.Elements.Add(Batches("srcA", "WagonA", (0, 8)));
                m.Set("capacity", left == 2 ? 3 : 4); m.Set("originAccess", "Any");
                m.Set("flows", new List<MilkRunFlowSettings> { a });
                set(m, a);
            });
            Check(r.El["orgA"].GetQueueLength() == left && said.Count == 0, $"{what}: {r.El["orgA"].GetQueueLength()} left, nothing told ({string.Join(" | ", said)})");
        }
        // empties that wait for the next tour, at the end of a run whose loads are all delivered
        var empties = End(0, null, also: c =>
        {
            c.Elements.Add(Batches("srcE", "Empty", (1000, 2))); c.Elements.Add(Queue("empties", 10)); c.Elements.Add(Queue("back", 10));
            c.Connections.Add(new ConnectionConfig("srcE", "empties", "General"));
            var m = c.Elements.Find(e => e.Id == "milk");
            m.Set("emptiesDestination", "back");
            m.Set("stops", new List<MilkRunStopSettings> { MilkRunStopSettings.Of("S1", "", new List<string> { "empties" }), MilkRunStopSettings.Of("S2", "", null) });
        });
        Check(empties.run.El["empties"].GetQueueLength() == 2 && empties.told.Count == 0, "empties left at a stop are no delivery: " + string.Join(" | ", empties.told));
    }

    static void TestMaxWaitWithNothingToCarry()
    {
        // both lines have room for everything: once all is delivered no train can have anything to wait for
        (Run1 run, double last) Emptied(double wait, int trains = 1, Action<SimulationConfig> also = null)
        {
            var c = Basic();
            c.MaxSimulationTime = 100000;
            c.Elements.RemoveAll(e => e.Id == "lineA" || e.Id == "lineB");
            c.Elements.Add(Queue("lineA", 100)); c.Elements.Add(Queue("lineB", 100));
            for (int i = 1; i < trains; i++) c.ResourceTeams[0].Members.Add(new ResourceMemberConfig { Name = "Tugger" + i, LoadTime = 1, UnloadTime = 2 });
            var m = c.Elements.Find(e => e.Id == "milk");
            m.Set("trains", trains);
            m.Set("readyMaxWait", wait);
            also?.Invoke(c);
            double last = 0;
            var run = Build(c, r => r.Clock.Idle += () => last = r.Clock.GetSimulationTime());   // nothing is left to happen
            return (run, last);
        }
        foreach (int trains in new[] { 1, 2 })
        {
            var without = Emptied(0, trains);
            foreach (double wait in new[] { 300.0, 50000.0 })
            {
                var with = Emptied(wait, trains);
                Check(Ends(with.run) == Ends(without.run), $"{trains} train(s), wait {wait}: the same tours ({Ends(with.run)} / {Ends(without.run)})");
                Near(with.last, without.last, $"{trains} train(s), wait {wait}: the run ends with its last delivery");
            }
        }
        // one load is left behind for one of the two trains: it is waited for once, and the other train then waits for nothing
        var share = Emptied(50000, 2, c =>
        {
            c.Elements.RemoveAll(e => e.Id == "srcA" || e.Id == "srcB");
            c.Elements.Add(Batches("srcA", "WagonA", (0, 3))); c.Elements.Add(Batches("srcB", "ToteB", (0, 1)));
            c.Elements.Find(e => e.Id == "milk").Set("readyRule", "All");
        });
        Check(share.run.Tours.Count == 2 && share.run.Tours[1].depart == 50001, "All: the load left behind goes after the longest wait (" + Ends(share.run) + ")");
        Near(share.last, share.run.Tours[share.run.Tours.Count - 1].end, "and the run ends with it");

        // a load that comes while the train waits: the wait counts from its arrival at the depot, not from the load's
        double Second(double comes, double wait)
        {
            var c = Basic();
            c.MaxSimulationTime = 1000;
            c.Elements.RemoveAll(e => e.Id == "srcA" || e.Id == "srcB" || e.Id == "lineA");
            c.Elements.Add(Batches("srcA", "WagonA", (0, 1), (comes, 1))); c.Elements.Add(Batches("srcB", "ToteB", (0, 1)));
            c.Elements.Add(Queue("lineA", 100));
            var m = c.Elements.Find(e => e.Id == "milk");
            m.Set("readyRule", "All");
            m.Set("readyMaxWait", wait);
            var r = Build(c);
            return r.Tours.Count > 1 ? r.Tours[1].depart - 1 : -1;   // it loads the one it has (1)
        }
        double back = Second(500, 1) >= 0 ? Emptied(0, 1, c =>
        {
            c.Elements.RemoveAll(e => e.Id == "srcA" || e.Id == "srcB");
            c.Elements.Add(Batches("srcA", "WagonA", (0, 1))); c.Elements.Add(Batches("srcB", "ToteB", (0, 1)));
        }).run.Tours[0].end : -1;
        Near(Second(back + 10, 60), back + 60, "one that comes 10 after the train: it leaves when the train has waited 60");
        Near(Second(back + 200, 60), back + 200, "one that comes when the wait is over: it leaves at once");
        Near(Second(back + 10, 0), -1, "without a longest wait it stays");

        // a filter that reads the time takes the load later, and no event tells of it: the end of the wait finds it
        var aged = Basic();
        aged.Elements.RemoveAll(e => e.Id == "srcA");
        aged.Elements.Add(Batches("srcA", "WagonA", (0, 1)));
        aged.Elements.RemoveAll(e => e.Id == "srcB");
        aged.Connections.RemoveAll(x => x.SourceId == "srcB");
        var am = aged.Elements.Find(e => e.Id == "milk");
        var fA = MilkRunFlowSettings.Of("fA", "orgA", "S1", "lineA");
        fA.Filter = "now() > 50";
        am.Set("flows", new List<MilkRunFlowSettings> { fA });
        am.Set("readyMaxWait", 60.0);
        var ra = Build(aged);
        Check(ra.Tours.Count == 1 && ra.Tours[0].depart == 61, "a load that its filter takes only later goes at the end of the wait (" + Ends(ra) + ")");
    }

    static void TestOnDemandAndTypes()
    {
        var c = ReferenceModels.MilkRunTwoTours();
        var mr = c.Elements.Find(e => e.Id == "milk");
        mr.Set("patternMode", "OnDemand");
        mr.Set("pattern", new List<string> { "B", "A" });
        c.MaxSimulationTime = 100;
        var r = Build(c);
        Check(r.Tours.Count >= 2 && r.Tours[0].type == "B" && r.Tours[1].type == "A", "on demand: B then A (" + string.Join("", r.Tours.Select(t => t.type)) + ")");

        var c2 = Basic();
        var m2 = c2.Elements.Find(e => e.Id == "milk");
        m2.Set("capacity", 0);
        m2.Set("capacityByType", new List<MilkRunTypeCapacitySettings> { new MilkRunTypeCapacitySettings { Type = "WagonA", Capacity = 1 } });
        c2.MaxSimulationTime = 70;
        int deliveredA = -1, deliveredB = -1;
        var r2 = Build(c2, run => run.Clock.ScheduleEvent(new At(() => { deliveredA = run.Milk.DeliveredByFlow["fA"]; deliveredB = run.Milk.DeliveredByFlow["fB"]; }), 36.5));
        // tour 1: A1, B1, B2 (one wagon at most) 0–3, S1 13, unload A1 13–15, S2 20, B1 B2 20–24, back 36;
        // tour 2: A2 36–37, S1 47 unload 47–49, S2 54, back 66.
        Check(Ends(r2) == "36 66", "type capacity tours " + Ends(r2));
        Check(deliveredA == 1 && deliveredB == 2, $"first tour: 1 wagon, 2 totes ({deliveredA}, {deliveredB})");
    }

    static void TestMinPerTourAndOptional()
    {
        // A1 at 0, A2 at 20 (queued behind A1 at orgA); fA needs 2 (lineA has room for 2), fB is optional: no tour at 0 although
        // A1 and both B are ready. At 20: load A1 20–21, B1 21–22, A2 22–23 (capacity 3), S1 33, unload A1 A2 33–37, S2 42,
        // unload B1 42–44, back 56. Then fA has none and fB alone (optional) does not make the tour ready.
        SimulationConfig Model(int lineA)
        {
            var c = Basic();
            c.Elements.RemoveAll(e => e.Id == "srcA");
            c.Elements.Add(Batches("srcA", "WagonA", (0, 1), (20, 1)));
            c.Elements.Find(e => e.Id == "lineA").Set("capacity", lineA);
            c.Elements.Find(e => e.Id == "milk").Set("flowReadiness", new List<MilkRunReadinessSettings> { MilkRunReadinessSettings.Of("fA", 2, false), MilkRunReadinessSettings.Of("fB", 0, true) });
            return c;
        }
        var r = Build(Model(2));
        Check(Ends(r) == "56", "one full tour (" + Ends(r) + ")");
        if (r.Tours.Count > 0) Near(r.Tours[0].depart, 23, "it waits for the second A (20), loads three, leaves at 23");
        Check(r.Milk.DeliveredByFlow["fA"] == 2 && r.Milk.DeliveredByFlow["fB"] == 1, $"delivered fA {r.Milk.DeliveredByFlow["fA"]} fB {r.Milk.DeliveredByFlow["fB"]}");
        Near(r.Milk.DepartureWait.Average * r.Milk.DepartureWait.Count, 20, "waited 0 → 20 for a full load");

        // room for one A only: a full load (2) never fits, so no tour leaves (the optional B do not make it ready)
        var r2 = Build(Model(1));
        Check(r2.Tours.Count == 0 && r2.Milk.Delivered == 0, "no room for a full load: no tour (" + Ends(r2) + ")");
    }

    static void TestFullDestination()
    {
        var c = Basic();
        c.Elements.Find(e => e.Id == "lineA").Set("capacity", 1);
        c.Elements.Add(Server("useA", 30));
        c.Elements.Add(Batches("intruder", "Other", (5, 2)));
        c.Elements.Add(El("sink", "Sink"));
        c.Connections.Add(new ConnectionConfig("lineA", "useA", "General"));
        c.Connections.Add(new ConnectionConfig("useA", "sink", "General"));
        c.Connections.Add(new ConnectionConfig("intruder", "lineA", "General"));
        c.MaxSimulationTime = 60;
        var r = Build(c);
        // load A1 (room 1), B1, B2 0–3; S1 at 13, unload 13–15: lineA is full (the intruders: one in useA 5–35, one waiting)
        // → HELD until 35; S2 at 40, unload 40–44, back at 56.
        Check(r.Tours.Count == 1 && r.Tours[0].end == 56, "tour end " + Ends(r));
        Near(r.Member.GetTimeInState(ResourceStates.HELD), 20, "HELD 15–35 at the full destination");
        Check(r.El["lineA"].GetStatsInputCount() == 3, "lineA received the intruders and A1");
    }

    static void TestTwoMilkRunsShareRoom()
    {
        // A second milk run also delivers to lineA (room 2). Each counts the places the other promised: lineA gets two
        // carriers in all, and no train waits HELD at it (counted per milk run, each promised both places: two trains
        // brought four carriers and one waited at the full line for ever).
        var c = Basic();
        c.Elements.Add(Batches("srcC", "WagonC", (0, 2)));
        c.Elements.Add(Queue("orgC", 10));
        c.Connections.Add(new ConnectionConfig("srcC", "orgC", "General"));
        var t = new ResourceTeamConfig { Id = "tug2", Name = "tug2" };
        t.Members.Add(new ResourceMemberConfig { Name = "Tugger2", LoadTime = 1, UnloadTime = 2 });
        c.ResourceTeams.Add(t);
        var mr = El("milk2", "MilkRun");
        mr.Set("transportBy.team", "tug2");
        mr.Set("capacity", 3);
        mr.Set("stops", new List<MilkRunStopSettings> { MilkRunStopSettings.Of("S1", "", null) });
        mr.Set("flows", new List<MilkRunFlowSettings> { MilkRunFlowSettings.Of("fC", "orgC", "S1", "lineA") });
        mr.Set("legs", new List<MilkRunLegSettings> { MilkRunLegSettings.Of("Depot", "S1", SamplerSettings.Constant(10)), MilkRunLegSettings.Of("S1", "Depot", SamplerSettings.Constant(10)) });
        c.Elements.Add(mr);
        var r = Build(c);
        var lineA = r.El["lineA"];
        var second = (MilkRun)r.El["milk2"];
        Check(lineA.GetStatsInputCount() == 2 && lineA.GetQueueLength() == 2, $"lineA got two carriers in all ({lineA.GetStatsInputCount()})");
        int a = r.Milk.DeliveredByFlow.TryGetValue("fA", out int na) ? na : 0, cc = second.DeliveredByFlow.TryGetValue("fC", out int nc) ? nc : 0;
        Check(a + cc == 2, $"the two milk runs shared its two places (fA {a}, fC {cc})");
        Check(r.Factory.Executors.All(ex => ex.GetTimeInState(ResourceStates.HELD) == 0), "no train waited at the full line");
        Check(lineA.RoomPromised == 0, $"nothing promised at the end ({lineA.RoomPromised})");
    }

    static void TestBreak()
    {
        var r = Build(Basic(), run => run.Clock.ScheduleEvent(new At(() =>
        {
            var token = run.Member.Stop(new StopRequest(ElementState.BREAKDOWN));
            run.Clock.ScheduleEvent(new At(() => run.Member.Resume(token)), 10);
        }), 5));
        Check(r.Tours.Count >= 1 && r.Tours[0].end == 46, "a 10-unit breakdown mid-leg delays the tour (" + Ends(r) + ")");
        Near(r.Member.GetTimeInState(ElementState.BREAKDOWN), 10, "breakdown time");
    }

    static void TestNetwork()
    {
        var c = Basic();
        c.Network = new NetworkConfig();
        foreach (var n in new[] { ("D", 0.0, 0.0), ("P1", 10.0, 0.0), ("P2", 10.0, 5.0) })
            c.Network.Nodes.Add(NetworkNodeConfig.Of(n.Item1, n.Item2, 0, n.Item3));
        c.Network.Tracks.Add(NetworkTrackConfig.Of("D", "P1", 10, true, SimuLean.Transport.TrackType.TravelPath));
        c.Network.Tracks.Add(NetworkTrackConfig.Of("P1", "P2", 5, true, SimuLean.Transport.TrackType.TravelPath));
        c.Network.Tracks.Add(NetworkTrackConfig.Of("P2", "D", -1, true, SimuLean.Transport.TrackType.TravelPath));
        foreach (var (id, node) in new[] { ("orgA", "D"), ("orgB", "D"), ("lineA", "P1"), ("lineB", "P2") })
            c.Elements.Find(e => e.Id == id).Set("location", node);
        var t = c.ResourceTeams[0];
        t.Travel = TravelKind.Network; t.Speed = 1; t.HomeNode = "D";
        c.Elements.Find(e => e.Id == "milk").Remove("legs");
        c.MaxSimulationTime = 40;
        var r = Build(c);
        double back = Math.Sqrt(125);   // P2 → D straight (auto length)
        Check(r.Tours.Count == 1, "one tour");
        if (r.Tours.Count == 1) Near(r.Tours[0].end, 3 + 10 + 4 + 5 + 2 + back, "network tour end", 1e-6);
        Check(r.Milk.Depot.Location == "D" && r.Milk.Stop("S2").Location == "P2", "locations taken from the elements");
        Check(r.Member.Location == "D", "back at the depot");
        c.Elements.Find(e => e.Id == "orgA").Set("pickupLocation", "P2");
        Check(Build(c).Milk.Depot.Location == "P2", "the depot stands where its origin's items are taken from");
    }

    static void TestOriginAccess()
    {
        // one origin holds A, A, B; lineA has room for one A and nothing leaves it
        Run1 With(string access)
        {
            var c = Basic();
            c.Elements.RemoveAll(e => e.Id == "srcB" || e.Id == "orgB");
            c.Connections.RemoveAll(k => k.SourceId == "srcB");
            c.Elements.Find(e => e.Id == "srcA").Set("arrivalsTable", new Dictionary<string, List<string>>
                { ["Time"] = new List<string> { "0", "0", "0" }, ["Name"] = new List<string> { "A", "A", "B" }, ["Q"] = new List<string> { "1", "1", "1" } });
            c.Elements.Find(e => e.Id == "lineA").Set("capacity", 1);
            var milk = c.Elements.Find(e => e.Id == "milk");
            milk.Set("originAccess", access);
            milk.Set("flows", new List<MilkRunFlowSettings>
            {
                MilkRunFlowSettings.Of("fA", "orgA", "S1", "lineA", 0, null, null, "item.type == 'A'"),
                MilkRunFlowSettings.Of("fB", "orgA", "S2", "lineB", 0, null, null, "item.type == 'B'"),
            });
            return Build(c);
        }
        var any = With("Any");
        Check(any.Milk.DeliveredByFlow["fA"] == 1 && any.Milk.DeliveredByFlow["fB"] == 1, "Any: the B behind the second A is delivered");
        var head = With("Head");
        Check(head.Milk.DeliveredByFlow["fA"] == 1 && head.Milk.DeliveredByFlow["fB"] == 0 && head.El["orgA"].GetQueueLength() == 2,
              "Head: the second A keeps the B waiting");
    }

    static void TestErrors()
    {
        bool Fails(Action<SimulationConfig> change)
        {
            var c = Basic();
            change(c);
            try { Build(c); return false; } catch (Exception) { return true; }
        }
        var milk = (Func<SimulationConfig, ElementConfig>)(c => c.Elements.Find(e => e.Id == "milk"));
        Check(Fails(c => milk(c).Remove("transportBy.team")), "no team");
        Check(Fails(c => milk(c).Set("flows", new List<MilkRunFlowSettings> { MilkRunFlowSettings.Of("f", "nowhere", "S1", "lineA") })), "unknown origin");
        Check(Fails(c => milk(c).Set("flows", new List<MilkRunFlowSettings> { MilkRunFlowSettings.Of("f", "orgA", "S9", "lineA") })), "unknown stop");
        Check(Fails(c => milk(c).Set("pattern", new List<string> { "X" })), "unknown tour type in the pattern");
        Check(Fails(c => milk(c).Set("departure", "Schedule")), "schedule without interval");
        Check(Fails(c => milk(c).Set("stops", new List<MilkRunStopSettings> { MilkRunStopSettings.Of("S1", "", new[] { "orgA" }), MilkRunStopSettings.Of("S2", "", null) })),
              "empties without a destination");
    }

    // src → router (routing expression) → m1 | m2 (5 each); parts at 0, 1, 2
    static void TestMachineState()
    {
        string Routed(string expr, bool busyReactions)
        {
            var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 50 };
            c.Elements.Add(Batches("src", "P", (0, 1), (1, 1), (2, 1)));
            var router = Server("router", 0); router.Set("capacity", 10);
            router.Set("outputStrategy.strategyType", "Expression"); router.Set("outputStrategy.routingExpression", expr);
            c.Elements.Add(router); c.Elements.Add(Server("m1", 5)); c.Elements.Add(Server("m2", 5)); c.Elements.Add(El("sink", "Sink"));
            foreach (var (a, b) in new[] { ("src", "router"), ("router", "m1"), ("router", "m2"), ("m1", "sink"), ("m2", "sink") })
                c.Connections.Add(new ConnectionConfig(a, b, "General"));
            if (busyReactions)
                foreach (var (id, state, v) in new[] { ("busyOn", "PROCESSING", 1), ("busyOff", "IDLE", 0) })
                {
                    var r = new ReactionConfig(id, "m1");
                    r.Set("signal", "StateChanged"); r.Set("state", state); r.Set("timing", "Immediate");
                    r.AddAction("SetElementProperty", target: "m1", name: "busy", value: v);
                    c.Reactions.Add(r);
                }
            var clock = new SimClock(1);
            var f = new HeadlessModelFactory(clock);
            var el = f.BuildModel(c);
            var seen = new List<string>();
            foreach (var m in new[] { "m1", "m2" }) { string n = m; el[m].ItemEntered += (e, it) => seen.Add(n + "@" + clock.GetSimulationTime().ToString(CultureInfo.InvariantCulture)); }
            f.StartModel();
            clock.AdvanceClock(50);
            return string.Join(" ", seen);
        }
        string s1 = Routed("get('m1', 'state') == 'PROCESSING' ? 1 : 0", false);
        Check(s1 == "m1@0 m2@1 m1@5", "get('m1', 'state') reads its state: the second part goes to m2 (" + s1 + ")");
        string s2 = Routed("content('m1') < 1 ? 0 : 1", false);
        Check(s2 == "m1@0 m2@1 m1@5", "content('m1') as a busy proxy: the second part goes to m2 (" + s2 + ")");
        string s3 = Routed("get('m1', 'busy') == 1 ? 1 : 0", true);
        Check(s3 == "m1@0 m2@1 m1@5", "a property kept by reactions on StateChanged: the same (" + s3 + ")");
    }
}
