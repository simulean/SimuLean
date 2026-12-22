// Standalone tests of a crane serving a storage by a work sequence (retrieve / store / relocate / pause steps per member,
// dual cycling, look-ahead, the crane starved for a vehicle and the sequence's results), of a buffer riding on a crane, of
// StorageSystem.Relocate and of the request fields item.x / destination.x. Models are built through the config and the
// engine handlers (the one build path); the quay model is the reference model quay_work_sequence.
// Run: dotnet run  (from StandaloneTests/worksequencetests)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean;
using SimuLean.Collections;
using SimuLean.Headless;
using SimuLean.Resources;
using SimuLean.Results;
using SimuLean.Serialization;
using SimuLean.Storage;
using SimuLean.Testing;
using SimuLean.Transport;

static class Program
{
    static int passed, failed;

    static void Check(bool cond, string what)
    {
        if (cond) passed++;
        else { failed++; Console.WriteLine("  FAIL: " + what); }
    }

    static void Near(double actual, double expected, string what, double tol = 1e-6)
        => Check(Math.Abs(actual - expected) <= tol, $"{what}: expected {expected}, got {actual}");

    static int Main()
    {
        Run("A crane works its sequence in order: discharges leave in order, loads go to their rows, the cover comes off and back", TestSequenceInOrder);
        Run("Dual cycling: more discharge-and-load cycles, less empty travel and a shorter turn for the same moves", TestDualCyclingBeforeAfter);
        Run("The crane waits STARVED_VEHICLE while its platform is full; the wait is not utilisation", TestStarvedOnFullPlatform);
        Run("A load comes in only when its step is due; a box that came early waits and another passes it (no deadlock)", TestLoadInSequenceOrder);
        Run("Look-ahead asks the yard for the next store loads, only as many as set; without it the loads never come", TestLookAhead);
        Run("With vehicles on a one-way apron under traffic Avoid the sequence completes with no forced deadlock resolution", TestNoForcedDeadlockResolution);
        Run("Relocate moves a stored load to another lane, its blockers re-homed first; refused cases change nothing", TestRelocate);
        Run("Relocate by the team takes the team's travel and load / unload and counts one relocation", TestRelocateTimed);
        Run("A buffer riding on a crane: its place follows the crane, and a vehicle on its way to the old place drives on", TestRidingBuffer);
        Run("Request orders read the request's load and destination (item.x, destination.x)", TestRequestFields);
        Run("Build errors name what is wrong (table, member, lane, team, ride)", TestBuildErrors);
        Run("Results: moves, dual_cycles, hatch_moves, ship_turn through RunResults; reset at the warm-up; absent without a sequence", TestResults);
        Run("Same seed, same results (the quay model with vehicles)", TestDeterminism);
        Run("A sequence retrieves the stock placed at time 0 (contentsFrom): same order, not counted as put-aways", TestSequenceOverInitialContents);
        Run("A storage fed by several elements: the crane still takes each store load from the platform riding on it", TestStoreFromRidingPlatformWithSeveralInputs);
        Run("Two quay cranes on one rail with zones each work their own steps, never passing", TestSequenceOnRailZones);
        Run("A step outside its crane's rail zone is refused naming the step and the crane (at the build, or when its load's place is known)", TestStepOutsideZoneRefused);
        Run("Approaching before start: a quay crane whose next discharge is at the other bay waits there for its platform, not where its last step ended", TestCraneApproachesTheNextBay);
        Run("Approaching before start (team): a member given a task that holds before it starts waits at the task's first place", TestMemberApproachesHeldTask);
        Run("A crane sets each load down on its riding platform at the bay it took the load from, wherever the step started", TestDropAtThePlatformOfTheLanesBay);
        Console.WriteLine($"\n{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    static void Run(string name, Action test)
    {
        Console.WriteLine("- " + name);
        try { test(); }
        catch (Exception ex) { failed++; Console.WriteLine("  EXCEPTION: " + ex); }
    }

    // ── helpers ──────────────────────────────────────────────────────────

    sealed class Run1
    {
        public HeadlessModelFactory F; public SimClock Clock;
        public readonly Dictionary<string, List<(double t, string id)>> Entries = new Dictionary<string, List<(double, string)>>();
        public StorageSystem Ship => (StorageSystem)F.GetElement("ship");
        public TaskExecutor Member(string team, string name) => F.Teams[team].Members.First(m => m.Name == name);
        public List<string> Ids(string element) => Entries[element].Select(e => e.id).ToList();
        public double At(string element, string id) => Entries[element].First(e => e.id == id).t;
    }

    static Run1 Start(SimulationConfig c, params string[] watch)
    {
        var r = new Run1 { Clock = new SimClock(c.Seed) };
        r.F = new HeadlessModelFactory(r.Clock);
        r.F.BuildModel(c);
        foreach (string w in watch)
        {
            var list = new List<(double, string)>(); r.Entries[w] = list;
            var clock = r.Clock;
            r.F.GetElement(w).ItemEntered += (e, it) => list.Add((clock.GetSimulationTime(), it.GetLabelText("id")));
        }
        r.F.StartModel();
        return r;
    }

    static Run1 RunQuay(SimulationConfig c, params string[] watch)
    {
        var r = Start(c, watch);
        r.Clock.AdvanceClock(c.MaxSimulationTime);
        return r;
    }

    static ElementConfig El(SimulationConfig c, string id) => c.Elements.First(e => e.Id == id);

    static string Lane(StorageSystem s, string lane) => string.Join(",", s.GetLane(lane).Contents.Select(r => r.Item.GetLabelText("id")));

    static ElementConfig Schedule(string id, params (double time, string box)[] rows)
    {
        var table = new Dictionary<string, List<string>>
        {
            ["Time"] = new List<string>(), ["Name"] = new List<string>(), ["Q"] = new List<string>(), ["id"] = new List<string>(),
        };
        foreach (var r in rows)
        {
            table["Time"].Add(r.time.ToString(CultureInfo.InvariantCulture));
            table["Name"].Add("box"); table["Q"].Add("1"); table["id"].Add(r.box);
        }
        var e = new ElementConfig(id, "Source", id);
        e.Set("mode", "Schedule");
        e.Set("arrivalsTable", table);
        return e;
    }

    static string BuildError(SimulationConfig c)
    {
        try { new HeadlessModelFactory(new SimClock(1)).BuildModel(c); return null; }
        catch (Exception e) when (e is FormatException || e is ArgumentException) { return e.Message; }
    }

    // ── the sequence ─────────────────────────────────────────────────────

    static void TestSequenceInOrder()
    {
        var r = RunQuay(ReferenceModels.QuayWorkSequence(dualCycle: false), "gateOut", "ship");
        Check(r.Ids("gateOut").SequenceEqual(new[] { "D5", "D1", "D6", "D2", "D3", "D4" }), "discharges leave in sequence order: " + string.Join(",", r.Ids("gateOut")));
        var ship = r.Ship;
        Check(Lane(ship, "A1") == "L1" && Lane(ship, "A2") == "L2" && Lane(ship, "B1") == "L3" && Lane(ship, "B2") == "L4",
              $"each load in its row: A1 {Lane(ship, "A1")}, A2 {Lane(ship, "A2")}, B1 {Lane(ship, "B1")}, B2 {Lane(ship, "B2")}");
        Check(Lane(ship, "HA") == "H1" && Lane(ship, "PA") == "", "the cover is back on its seat, the park is empty");
        Check(ship.SequenceMoves == 10 && ship.HatchMoves == 2, $"10 moves and 2 cover moves: {ship.SequenceMoves}, {ship.HatchMoves}");
        // the loads of bay A come in after the cover went off and the lashing pause: never before the last discharge of bay A
        Check(r.At("ship", "L1") > r.At("gateOut", "D2") - 60, "bay A's loads after its discharges");
        Check(r.At("ship", "L1") < r.At("ship", "L2") && r.At("ship", "L2") < r.At("ship", "L3") && r.At("ship", "L3") < r.At("ship", "L4"),
              "loads come in in sequence order");
        Check(!double.IsNaN(ship.SequenceEndTime) && ship.SequenceTurnTime > r.At("ship", "L4"), "the sequence ended after the last load came in: " + ship.SequenceTurnTime);
        Check(ship.PendingSteps("Q1").Count == 0, "no step left");
    }

    static void TestDualCyclingBeforeAfter()
    {
        var single = RunQuay(ReferenceModels.QuayWorkSequence(dualCycle: false));
        var dual = RunQuay(ReferenceModels.QuayWorkSequence(dualCycle: true));
        var q1 = single.Member("STS", "Q1"); var q2 = dual.Member("STS", "Q1");
        Check(dual.Ship.DualCycles > single.Ship.DualCycles, $"more dual cycles: {single.Ship.DualCycles} → {dual.Ship.DualCycles}");
        Check(q2.DistanceEmpty < q1.DistanceEmpty - 1, $"less empty travel: {q1.DistanceEmpty:F1} → {q2.DistanceEmpty:F1}");
        Check(dual.Ship.SequenceTurnTime < single.Ship.SequenceTurnTime, $"a shorter turn: {single.Ship.SequenceTurnTime:F1} → {dual.Ship.SequenceTurnTime:F1}");
        Check(dual.Ship.SequenceMoves == single.Ship.SequenceMoves, "the same moves");
        // bay B: single = D3, D4, L3, L4 (one discharge → load change), dual = D3, L3, D4, L4 (two); bay A's loads follow a
        // relocate and a pause, so they never count
        Check(single.Ship.DualCycles == 1 && dual.Ship.DualCycles == 2, $"1 and 2 dual cycles: {single.Ship.DualCycles}, {dual.Ship.DualCycles}");
    }

    static void TestStarvedOnFullPlatform()
    {
        var r = RunQuay(ReferenceModels.QuayWorkSequence(), "platOut");
        var q = r.Member("STS", "Q1");
        double starved = q.GetStateRatio(ResourceStates.STARVED_VEHICLE);
        Check(starved > 0, "the crane waited for the vehicle: " + starved);
        double busy = 0; foreach (var s in ResourceStates.Busy) busy += q.GetStateRatio(s);
        Near(q.Utilization, busy, "utilisation = the busy states");
        Check(!ResourceStates.Busy.Contains(ResourceStates.STARVED_VEHICLE), "STARVED_VEHICLE is not a busy state");
        var po = RunResults.Capture(r.F).Find(ResultScope.Element, "platOut");
        Near(po[ResultMetrics.ContentMax], 1, "the platform never held more than its one place");
        // bay A: D5 on the platform, the vehicle takes it; D1 waits on the platform for the vehicle; the crane waits with D6
        var times = r.Entries["platOut"].Select(e => e.t).ToList();
        Check(times[2] - times[1] >= 60 - 1e-6, "D6 waits for the vehicle to take D1 (60 later at least): " + string.Join(",", times));
    }

    // trucks bring the loads straight to the platform: L2 at 0, L1 at 400; no look-ahead
    static SimulationConfig WithTrucks(params (double time, string box)[] rows)
    {
        var c = ReferenceModels.QuayWorkSequence(dualCycle: false);
        c.Connections.RemoveAll(k => k.SourceId == "yard" || k.SourceId == "vehicleIn" || k.TargetId == "yard");
        c.Elements.RemoveAll(e => e.Id == "yard" || e.Id == "vehicleIn" || e.Id == "exports");
        var ship = El(c, "ship");
        ship.SettingsAs<StorageSystemSettings>().LookAhead = 0;
        ship.SettingsAs<StorageSystemSettings>().LookAheadFrom = null;
        El(c, "platIn").SettingsAs<QueueSettings>().Capacity = 4;
        c.Elements.Add(Schedule("trucks", rows));
        c.Connections.Add(new ConnectionConfig("trucks", "platIn", "General"));
        return c;
    }

    static void TestLoadInSequenceOrder()
    {
        var c = WithTrucks((0, "L2"), (0, "L3"), (0, "L4"), (400, "L1"));
        var r = RunQuay(c, "ship", "platIn");
        Check(r.At("ship", "L1") >= 400 - 1e-9 && r.At("ship", "L1") < r.At("ship", "L2"), $"L1 first, when it came (400): L1 {r.At("ship", "L1")}, L2 {r.At("ship", "L2")}");
        Near(r.At("ship", "L1"), 400, "L1 taken in the moment it arrived (its step was due, the crane waiting)");
        Check(r.Ids("ship").Where(i => i.StartsWith("L")).SequenceEqual(new[] { "L1", "L2", "L3", "L4" }), "the loads in sequence order, not arrival order");
        var q = r.Member("STS", "Q1");
        Check(q.GetStateRatio(ResourceStates.STARVED_VEHICLE) * r.Clock.GetSimulationTime() > 100, "the crane waited for L1 in STARVED_VEHICLE");
        Check(!double.IsNaN(r.Ship.SequenceEndTime), "the sequence completed (no deadlock)");
    }

    static void TestLookAhead()
    {
        // without look-ahead the yard is never asked: the sequence stops at the first load
        var c = ReferenceModels.QuayWorkSequence();
        El(c, "ship").SettingsAs<StorageSystemSettings>().LookAhead = 0;
        var none = RunQuay(c);
        Check(double.IsNaN(none.Ship.SequenceEndTime), "without look-ahead the sequence never ends");
        Check(none.Ship.PendingSteps("Q1").FirstOrDefault()?.Id == "L1", "it waits at L1: " + none.Ship.PendingSteps("Q1").FirstOrDefault());
        Check(((StorageSystem)none.F.GetElement("yard")).GetQueueLength() == 4, "the yard still holds the four loads");

        // with two: at the first step's end the yard is asked for exactly the next two (L1, L2), then for each next one
        var r = Start(ReferenceModels.QuayWorkSequence(), "vehicleIn");
        r.Clock.AdvanceClock(100);
        Check(r.Ids("vehicleIn").SequenceEqual(new[] { "L1", "L2" }), "two loads asked for ahead: " + string.Join(",", r.Ids("vehicleIn")));
        r.Clock.AdvanceClock(2000);
        Check(r.Ids("vehicleIn").SequenceEqual(new[] { "L1", "L2", "L3", "L4" }), "then each next one, in order");
        Check(!double.IsNaN(r.Ship.SequenceEndTime), "the sequence ends");

        // a load that reaches the yard only while the crane already waits for it (L1 at 600): asked for when it is stocked
        var late = ReferenceModels.QuayWorkSequence();
        late.Elements.RemoveAll(e => e.Id == "exports");
        late.Elements.Add(Schedule("exports", (0, "L2"), (0, "L3"), (0, "L4"), (600, "L1")));
        var lr = RunQuay(late, "vehicleIn", "ship");
        Near(lr.At("vehicleIn", "L1"), 600, "L1 asked for the moment it reached the yard");
        Check(!double.IsNaN(lr.Ship.SequenceEndTime), "the sequence ends although its load came late");
    }

    // The quay with vehicles: a one-way apron ring past the platforms' places (out / in per bay) and the yard; three
    // vehicles carry the discharges from the platform to the gate and the loads from the yard to the platform, under traffic
    // with Avoid (nodes reserved).
    static SimulationConfig WithVehicles(int seed)
    {
        var c = ReferenceModels.QuayWorkSequence(dualCycle: true);
        c.Seed = seed;
        c.MaxSimulationTime = 3000;
        var net = c.Network;
        net.NodeCapacity = 1;
        net.Nodes.RemoveAll(n => n.Id == "outA" || n.Id == "outB" || n.Id == "inA" || n.Id == "inB" || n.Id == "yardIo");
        void Node(string id, double x, double z) => net.Nodes.Add(NetworkNodeConfig.Of(id, x, 0, z));
        void Way(string a, string b) => net.Tracks.Add(NetworkTrackConfig.Of(a, b, -1, false, TrackType.TravelPath));
        Node("R0", 10, -10); Node("outA", 10, 0); Node("inA", 10, 5); Node("outB", 10, 20); Node("inB", 10, 25); Node("R1", 10, 35);
        Node("Y1", 40, 35); Node("yardIo", 40, 10); Node("gate", 40, 0); Node("Y0", 40, -10);
        Way("R0", "outA"); Way("outA", "inA"); Way("inA", "outB"); Way("outB", "inB"); Way("inB", "R1"); Way("R1", "Y1");
        Way("Y1", "yardIo"); Way("yardIo", "gate"); Way("gate", "Y0"); Way("Y0", "R0");
        var agv = new ResourceTeamConfig
        {
            Id = "AGV", Name = "AGV", Travel = TravelKind.Network, Speed = 2, Traffic = true, TrafficDeadlocks = TrafficDeadlocks.Avoid,
            HomeNode = "Y0",
        };
        for (int i = 1; i <= 3; i++) agv.Members.Add(new ResourceMemberConfig { Name = "agv" + i, LoadTime = 5, UnloadTime = 5 });
        c.ResourceTeams.Add(agv);
        // the platform's discharges and the yard's loads by vehicle; the gate on the ring
        c.Connections.RemoveAll(k => k.SourceId == "platOut" || k.SourceId == "vehicleOut" || k.SourceId == "yard" || k.SourceId == "vehicleIn");
        c.Elements.RemoveAll(e => e.Id == "vehicleOut" || e.Id == "vehicleIn");
        El(c, "platOut").SettingsAs<QueueSettings>().Capacity = 2;
        El(c, "platOut").Set("transportBy.team", "AGV");
        El(c, "yard").Set("transportBy.team", "AGV");
        El(c, "gateOut").Set("location", "gate");
        c.Connections.Add(new ConnectionConfig("platOut", "gateOut", "General"));
        c.Connections.Add(new ConnectionConfig("yard", "platIn", "General"));
        return c;
    }

    static void TestNoForcedDeadlockResolution()
    {
        foreach (int seed in new[] { 1, 2, 3 })
        {
            var r = RunQuay(WithVehicles(seed), "gateOut");
            var res = RunResults.Capture(r.F);
            var traffic = res.Of(ResultScope.Traffic).First();
            Near(traffic[ResultMetrics.DeadlocksResolved], 0, $"seed {seed}: no forced deadlock resolution");
            Check(!double.IsNaN(r.Ship.SequenceEndTime), $"seed {seed}: the sequence completed ({r.Ship.SequenceMoves} moves)");
            Check(r.Ids("gateOut").Count == 6, $"seed {seed}: the six discharges reached the gate");
            Check(!res.Info.Deadlocked, $"seed {seed}: the run did not deadlock");
        }
    }

    // ── relocate ─────────────────────────────────────────────────────────

    static StorageSystem Stack(SimClock clock, out Dictionary<string, Item> items)
    {
        var s = new StorageSystem("st", clock);
        s.AddLane(new StorageLane("A", new Coordinate(0, 0, 0), 3, AccessDiscipline.Lifo, SkuConstraint.Mixed));
        s.AddLane(new StorageLane("B", new Coordinate(10, 0, 0), 2, AccessDiscipline.Lifo, SkuConstraint.Mixed));
        s.AddLane(new StorageLane("C", new Coordinate(20, 0, 0), 1, AccessDiscipline.Lifo, SkuConstraint.Mixed));
        s.Start();
        items = new Dictionary<string, Item>();
        foreach (string id in new[] { "x", "y", "z" })   // A: z on top of y on top of x
        {
            var it = new Item(0); it.SetType("box"); it.SetLabelText("id", id);
            Check(s.Receive(it), "stored " + id);
            items[id] = it;
        }
        return s;
    }

    static void TestRelocate()
    {
        var clock = new SimClock(1);
        var s = Stack(clock, out var it);
        Check(Lane(s, "A") == "z,y,x", "A holds z, y, x (face first): " + Lane(s, "A"));
        // x to C: z and y re-homed first (to B: C is kept for x), then x placed in C
        Check(s.Relocate(it["x"], "C"), "x relocated");
        Check(Lane(s, "C") == "x" && Lane(s, "A") == "" && Lane(s, "B") == "y,z", $"x in C, its blockers in B: A {Lane(s, "A")}, B {Lane(s, "B")}, C {Lane(s, "C")}");
        Check(s.TotalRelocations == 3, "three relocations (two blockers and x): " + s.TotalRelocations);
        Check(s.GetQueueLength() == 3 && s.StoredItems.Count == 3, "all three still stored");
        int before = s.TotalRelocations;
        Check(!s.Relocate(it["x"], "C"), "refused: its own lane");
        Check(!s.Relocate(it["x"], "Q"), "refused: an unknown lane");
        Check(!s.Relocate(it["y"], "C"), "refused: a full lane");
        Check(!s.Relocate(new Item(0), "A"), "refused: not stored");
        Check(s.TotalRelocations == before && Lane(s, "B") == "y,z" && Lane(s, "C") == "x", "refusals changed nothing");
        // no home for its blockers: z parked in C, w on top of A (A: w, y, x); x to B needs w and y re-homed, but B is kept
        // for x, A is the lane dug and C is full: refused whole
        var s2 = Stack(new SimClock(1), out var it2);
        Check(s2.Relocate(it2["z"], "C"), "z to C");
        var w = new Item(0); w.SetLabelText("id", "w");
        Check(s2.Receive(w) && Lane(s2, "A") == "w,y,x", "w on top of A: " + Lane(s2, "A"));
        Check(!s2.Relocate(it2["x"], "B"), "refused: its blockers have no home");
        Check(Lane(s2, "A") == "w,y,x" && Lane(s2, "B") == "" && s2.GetLane("B").Reserved == 0, "nothing moved or reserved");
    }

    static void TestRelocateTimed()
    {
        // a storage at node io with lanes at n1 (10) and n2 (20), a crane at io (1 m/s, load / unload 2): relocating the
        // load of n1 to n2 takes travel io → n1 (10), load 2, n1 → n2 (10), unload 2 = 24
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 100 };
        c.Network = new NetworkConfig();
        foreach (var (id, x) in new[] { ("io", 0.0), ("n1", 10.0), ("n2", 20.0) }) c.Network.Nodes.Add(NetworkNodeConfig.Of(id, x, 0, 0));
        var t = new ResourceTeamConfig { Id = "crane", Name = "crane", Travel = TravelKind.Straight, Speed = 1, HomeNode = "io" };
        t.Members.Add(new ResourceMemberConfig { Name = "c1", LoadTime = 2, UnloadTime = 2 });
        c.ResourceTeams.Add(t);
        var st = new ElementConfig("st", "StorageSystem", "st");
        st.SettingsAs<StorageSystemSettings>().Lanes = new List<StorageLaneSettings>
        {
            StorageLaneSettings.Of("L1", 10, 0, 0, 1, AccessDiscipline.Lifo, node: "n1"),
            StorageLaneSettings.Of("L2", 20, 0, 0, 1, AccessDiscipline.Lifo, node: "n2"),
        };
        st.Set("location", "io");
        st.Set("transportBy.team", "crane");
        c.Elements.Add(st);
        c.Elements.Add(Schedule("in", (0, "a")));
        c.Connections.Add(new ConnectionConfig("in", "st", "General"));
        var r = Start(c);
        r.Clock.AdvanceClock(1);
        var s = (StorageSystem)r.F.GetElement("st");
        var a = s.StoredItems.First().Item;
        double done = double.NaN;
        Check(s.Relocate(a, "L2", moved => done = r.Clock.GetSimulationTime()), "relocation started");
        Check(s.GetLane("L1").Count == 0 && s.GetLane("L2").Count == 0 && s.GetLane("L2").Reserved == 1, "on its way: in no lane, its place reserved");
        r.Clock.AdvanceClock(100);
        Near(done, 1 + 24, "travel 10 + load 2 + travel 10 + unload 2");
        Check(s.GetLane("L2").Count == 1 && s.TotalRelocations == 1, "placed in L2, one relocation");
    }

    // ── riding buffer ────────────────────────────────────────────────────

    // A crane on a rail (points C0 at z 0, C20 at z 20) carries a buffer whose places are P0 / P20 beside it; a vehicle
    // homed at V (x 30, z 10) takes the buffer's item to a sink at V. The crane moves from C0 to C20 at once (20 at 1 m/s);
    // the item enters the buffer at 0, so the vehicle sets off for P0 (√(20² + 10²) = 22.36 at 1 m/s) — the crane is at C20
    // by 20, so at P0 the vehicle drives on to P20 (20 more) and loads there.
    static void TestRidingBuffer()
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 200 };
        c.Network = new NetworkConfig();
        foreach (var (id, x, z) in new[] { ("C0", 0.0, 0.0), ("C20", 0.0, 20.0), ("P0", 10.0, 0.0), ("P20", 10.0, 20.0), ("V", 30.0, 10.0) })
            c.Network.Nodes.Add(NetworkNodeConfig.Of(id, x, 0, z));
        var crane = new ResourceTeamConfig { Id = "rail", Name = "rail", Travel = TravelKind.Straight, Speed = 1, HomeNode = "C0" };
        crane.Members.Add(new ResourceMemberConfig { Name = "Q" });
        c.ResourceTeams.Add(crane);
        var v = new ResourceTeamConfig { Id = "veh", Name = "veh", Travel = TravelKind.Straight, Speed = 1, HomeNode = "V" };
        v.Members.Add(new ResourceMemberConfig { Name = "v1" });
        c.ResourceTeams.Add(v);
        c.Elements.Add(Schedule("in", (0, "b")));
        var buf = new ElementConfig("buf", "Queue", "buf");
        buf.Set("capacity", 2);
        buf.Set("ridesOn", "Q");
        buf.SettingsAs<QueueSettings>().RideNodes = new List<string> { "P0", "P20" };
        buf.Set("transportBy.team", "veh");
        c.Elements.Add(buf);
        var sink = new ElementConfig("out", "Sink", "out");
        sink.Set("location", "V");
        c.Elements.Add(sink);
        c.Connections.Add(new ConnectionConfig("in", "buf", "General"));
        c.Connections.Add(new ConnectionConfig("buf", "out", "General"));
        var r = Start(c, "out");
        var b = r.F.GetElement("buf");
        var q = r.Member("rail", "Q");
        Check(b.Ride != null && b.Ride.CurrentNode() == "P0", "at the start the buffer is at the crane's place P0");
        q.Execute(new TaskSequence(TaskType.Other, null, "gantry").Travel("C20"));
        r.Clock.AdvanceClock(21);
        Check(b.Ride.CurrentNode() == "P20", "the crane at C20: the buffer's place is P20");
        Check(b.DepartureNodeFor(null) == "P20" && b.ArrivalNodeFor(null) == "P20", "carriers drop and take there");
        r.Clock.AdvanceClock(200);
        var veh = r.Member("veh", "v1");
        double toP0 = Math.Sqrt(20 * 20 + 10 * 10), toP20 = 20, back = Math.Sqrt(20 * 20 + 10 * 10);
        Near(veh.DistanceEmpty, toP0 + toP20, "empty: to P0, then on to P20 where the crane is");
        Near(veh.DistanceLoaded, back, "loaded: from P20 back to V");
        Near(r.At("out", "b"), toP0 + toP20 + back, "delivered after the three legs");
    }

    // ── request fields ───────────────────────────────────────────────────

    // One carrier (load 10) takes items from a queue to a sink; three items wait at 0 with prio 1, 2, 3. The first is taken
    // at once; then the request order item.prio desc takes 3 before 2 (first come first served would take 2 first).
    static void TestRequestFields()
    {
        SimulationConfig Model(string order)
        {
            var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 100 };
            var t = new ResourceTeamConfig { Id = "carrier", Name = "carrier", RequestOrder = order };
            t.Members.Add(new ResourceMemberConfig { Name = "c1", LoadTime = 10 });
            c.ResourceTeams.Add(t);
            var table = new Dictionary<string, List<string>>
            {
                ["Time"] = new List<string> { "0", "0", "0" }, ["Name"] = new List<string> { "p", "p", "p" },
                ["Q"] = new List<string> { "1", "1", "1" }, ["id"] = new List<string> { "a", "b", "c" }, ["prio"] = new List<string> { "1", "2", "3" },
            };
            var src = new ElementConfig("in", "Source", "in"); src.Set("mode", "Schedule"); src.Set("arrivalsTable", table);
            c.Elements.Add(src);
            var q = new ElementConfig("q", "Queue", "q"); q.Set("capacity", 10); q.Set("transportBy.team", "carrier");
            c.Elements.Add(q);
            c.Elements.Add(new ElementConfig("out", "Sink", "out"));
            c.Connections.Add(new ConnectionConfig("in", "q", "General"));
            c.Connections.Add(new ConnectionConfig("q", "out", "General"));
            return c;
        }
        var fifo = RunQuay(Model(""), "out");
        Check(fifo.Ids("out").SequenceEqual(new[] { "a", "b", "c" }), "first come first served: a, b, c");
        var ordered = RunQuay(Model("|item.prio desc"), "out");
        Check(ordered.Ids("out").SequenceEqual(new[] { "a", "c", "b" }), "item.prio desc: a (at once), then c, b: " + string.Join(",", ordered.Ids("out")));

        // the fields themselves: a request for a load to a destination
        var clock = new SimClock(1);
        var dest = new ItemsQueue(5, "dest", clock);
        dest.Start();
        var full = new Item(0); dest.Receive(full);
        var load = new Item(0); load.SetLabelValue("prio", 7); load.SetLabelText("kind", "export");
        var req = new ResourceRequest(dest, TaskType.Transport, (rq, got) => { }) { Item = load, Destination = dest };
        Near(req.GetListNumber("item.prio"), 7, "item.prio");
        Check(req.GetListText("item.kind") == "export", "item.kind");
        Near(req.GetListNumber("destination.content"), 1, "destination.content");
        Check(req.GetListText("destination.name") == "dest", "destination.name");
        var bare = new ResourceRequest(dest, TaskType.Process, (rq, got) => { });
        Check(double.IsNaN(bare.GetListNumber("item.prio")) && double.IsNaN(bare.GetListNumber("destination.content")), "missing without a load / destination");
        string err = null;
        try { ListFields.Check(ListQuerySpec.Decode("|destination.content, item.prio desc"), "x", ListFields.Request, ListFields.RequestRoots, false, "team"); }
        catch (FormatException e) { err = e.Message; }
        Check(err == null, "a request order over destination.x and item.x is accepted: " + err);
        try { ListFields.Check(ListQuerySpec.Decode("|rack.count"), "x", ListFields.Request, ListFields.RequestRoots, false, "team"); err = null; }
        catch (FormatException e) { err = e.Message; }
        Check(err != null && err.Contains("item") && err.Contains("destination") && err.Contains("lane"), "another root is refused, naming the roots: " + err);
    }

    // ── build errors ─────────────────────────────────────────────────────

    static void TestBuildErrors()
    {
        var c = ReferenceModels.QuayWorkSequence(); El(c, "ship").Set("workSequence", "nope");
        string e = BuildError(c);
        Check(e != null && e.Contains("nope") && e.Contains("plan"), "an unknown table, listing the tables: " + e);

        c = ReferenceModels.QuayWorkSequence(); c.Tables[0].Columns["member"][3] = "Q9";
        e = BuildError(c);
        Check(e != null && e.Contains("Q9") && e.Contains("STS"), "an unknown member, naming the team: " + e);

        c = ReferenceModels.QuayWorkSequence(); c.Tables[0].Columns["lane"][4] = "ZZ";
        e = BuildError(c);
        Check(e != null && e.Contains("ZZ"), "an unknown lane: " + e);

        c = ReferenceModels.QuayWorkSequence(); c.Tables[0].Columns["kind"][0] = "discharge";
        e = BuildError(c);
        Check(e != null && e.Contains("discharge") && e.Contains("row 1"), "an unknown kind, naming the row: " + e);

        c = ReferenceModels.QuayWorkSequence(); El(c, "ship").Set("transportBy.team", "");
        e = BuildError(c);
        Check(e != null && e.Contains("transport"), "no transport team: " + e);

        c = ReferenceModels.QuayWorkSequence(); El(c, "platOut").Set("ridesOn", "Q7");
        e = BuildError(c);
        Check(e != null && e.Contains("Q7") && e.Contains("Q1"), "a ride on an unknown member, with a suggestion: " + e);

        c = ReferenceModels.QuayWorkSequence(); El(c, "platOut").SettingsAs<QueueSettings>().RideNodes = new List<string> { "nowhere" };
        e = BuildError(c);
        Check(e != null && e.Contains("nowhere"), "a ride node that is not a location: " + e);

        c = ReferenceModels.QuayWorkSequence(); El(c, "platOut").SettingsAs<QueueSettings>().RideNodes = null;
        e = BuildError(c);
        Check(e != null && e.Contains("rideNodes"), "a ride without places: " + e);

        c = ReferenceModels.QuayWorkSequence(); El(c, "ship").SettingsAs<StorageSystemSettings>().LookAheadFrom = new List<string> { "yrd" };
        e = BuildError(c);
        Check(e != null && e.Contains("yrd") && e.Contains("yard"), "an unknown look-ahead storage, with a suggestion: " + e);
    }

    // ── results ──────────────────────────────────────────────────────────

    static void TestResults()
    {
        var r = RunQuay(ReferenceModels.QuayWorkSequence());
        var ship = RunResults.Capture(r.F).Find(ResultScope.Element, "ship");
        Near(ship[ResultMetrics.Moves], 10, "moves");
        Near(ship[ResultMetrics.DualCycles], r.Ship.DualCycles, "dual_cycles");
        Near(ship[ResultMetrics.HatchMoves], 2, "hatch_moves");
        Near(ship[ResultMetrics.ShipTurn], r.Ship.SequenceEndTime, "ship_turn = the end of the last step (the run starts at 0)");
        var yard = RunResults.Capture(r.F).Find(ResultScope.Element, "yard");
        Check(!yard.TryGet(ResultMetrics.Moves, out _) && !yard.TryGet(ResultMetrics.ShipTurn, out _), "a storage without a work sequence reports none");
        var q = RunResults.Capture(r.F).Find(ResultScope.Resource, "Q1");
        Check(q.TryGet("state:" + ResourceStates.STARVED_VEHICLE.Name, out double sv) && sv > 0, "the crane's state:STARVED_VEHICLE in the results");

        // warm-up at 300: the counters count from there; the turn is still from the run's start
        var c = ReferenceModels.QuayWorkSequence(); c.WarmupTime = 300;
        var w = RunQuay(c);
        var ws = RunResults.Capture(w.F).Find(ResultScope.Element, "ship");
        Check(ws[ResultMetrics.Moves] < 10 && ws[ResultMetrics.Moves] > 0, "moves after the warm-up only: " + ws[ResultMetrics.Moves]);
        Near(ws[ResultMetrics.ShipTurn], r.Ship.SequenceTurnTime, "the turn is the whole call's");

        // not finished: NaN
        var shortRun = ReferenceModels.QuayWorkSequence(); shortRun.MaxSimulationTime = 100;
        var sr = RunQuay(shortRun);
        Check(double.IsNaN(RunResults.Capture(sr.F).Find(ResultScope.Element, "ship")[ResultMetrics.ShipTurn]), "ship_turn NaN before the end");
    }

    // ── with the other storage and team features ─────────────────────────

    static DataTableConfig Table(string name, params (string col, string[] values)[] cols)
    {
        var t = new DataTableConfig { Name = name, Source = DataSourceKind.Inline, Columns = new Dictionary<string, List<string>>() };
        foreach (var col in cols) t.Columns[col.col] = new List<string>(col.values);
        return t;
    }

    static void TestSequenceOverInitialContents()
    {
        var c = ReferenceModels.QuayWorkSequence(dualCycle: false);
        // the boxes on board come from a bay plan at time 0 instead of a source (D1 / D2 at the bottom of their rows)
        c.Elements.Remove(El(c, "onBoard"));
        c.Connections.RemoveAll(k => k.SourceId == "onBoard");
        c.Tables.Add(Table("bayplan", ("lane", new[] { "A1", "A1", "A2", "A2", "HA", "B1", "B2" }),
                                      ("position", new[] { "1", "2", "1", "2", "1", "1", "1" }),
                                      ("id", new[] { "D1", "D5", "D2", "D6", "H1", "D3", "D4" })));
        El(c, "ship").SettingsAs<StorageSystemSettings>().ContentsFrom = "bayplan";
        var r = RunQuay(c, "gateOut", "ship");
        var ship = r.Ship;
        Check(r.Ids("gateOut").SequenceEqual(new[] { "D5", "D1", "D6", "D2", "D3", "D4" }), "discharges in sequence order: " + string.Join(",", r.Ids("gateOut")));
        Check(ship.SequenceMoves == 10 && ship.HatchMoves == 2 && ship.PendingSteps("Q1").Count == 0,
              $"every step done: {ship.SequenceMoves} moves, {ship.HatchMoves} cover moves");
        Check(Lane(ship, "HA") == "H1" && Lane(ship, "B1") == "L3" && Lane(ship, "B2") == "L4", "the cover back, the loads in their rows");
        Check(ship.TotalPutaways == 4, $"only the four loads are put-aways, not the stock at time 0 ({ship.TotalPutaways})");
        Check(!double.IsNaN(ship.SequenceTurnTime), "the turn ended: " + ship.SequenceTurnTime);
    }

    // A storage fed by more than one element (each crane's riding platform, here a second feeder) has a fan-in of their
    // links as its input: the store loads must still be picked up at the riding platform's place, not at the storage's
    // location. The ship's location is put far outside the crane's rail zone, so a pick-up there would stop the run.
    static void TestStoreFromRidingPlatformWithSeveralInputs()
    {
        var c = ReferenceModels.QuayWorkSequence(dualCycle: false);
        c.Elements.Add(new ElementConfig("feeder", "Queue", "feeder"));
        c.Connections.Add(new ConnectionConfig("feeder", "ship", "General"));
        c.Network.Nodes.Add(NetworkNodeConfig.Of("berth", -100, 0, 0));
        El(c, "ship").Set("location", "berth");
        var sts = c.ResourceTeams[0];
        sts.Set("rail.axis", "X");
        sts.Members[0].HomeNode = "home"; sts.Members[0].ZoneFrom = -20; sts.Members[0].ZoneTo = 30;
        var r = Start(c, "gateOut");
        var q1 = r.Member("STS", "Q1");
        bool atBerth = false;
        void Sample()
        {
            atBerth |= q1.Location == "berth";
            if (r.Clock.GetSimulationTime() < c.MaxSimulationTime - 1) r.Clock.Schedule(Sample, 1);
        }
        r.Clock.Schedule(Sample, 0);
        string stop = null;
        try { r.Clock.AdvanceClock(c.MaxSimulationTime); }
        catch (InvalidOperationException e) { stop = e.Message; }
        Check(stop == null, "the run goes on: no pick-up at the storage's location outside the crane's zone (" + stop + ")");
        Check(r.Ship.SequenceMoves == 10 && Lane(r.Ship, "B1") == "L3" && Lane(r.Ship, "B2") == "L4",
              $"every step done, the loads in their rows ({r.Ship.SequenceMoves} moves)");
        Check(!atBerth, "the crane never went to the storage's location");
    }

    static void TestSequenceOnRailZones()
    {
        var c = RailQuay(new[] { "Q1", "Q1", "Q1", "Q1", "Q2", "Q2" }, new[] { "retrieve", "retrieve", "retrieve", "retrieve", "retrieve", "retrieve" },
                         new[] { "D5", "D1", "D6", "D2", "D3", "D4" }, new[] { "", "", "", "", "", "" });
        var r = Start(c, "gateOut", "platOut", "platOut2");
        var team = r.F.Teams["STS"];
        Check(team.Rail != null, "the team runs on a rail");
        double minGap = double.PositiveInfinity;
        void Sample()
        {
            var order = team.Rail.Order;
            for (int i = 1; i < order.Count; i++) minGap = Math.Min(minGap, team.Rail.Coordinate(order[i].Location) - team.Rail.Coordinate(order[i - 1].Location));
            if (r.Clock.GetSimulationTime() < 1000) r.Clock.Schedule(Sample, 1);
        }
        r.Clock.Schedule(Sample, 0);
        r.Clock.AdvanceClock(c.MaxSimulationTime);
        var ship = r.Ship;
        Check(r.Ids("platOut").SequenceEqual(new[] { "D5", "D1", "D6", "D2" }), "Q1's discharges in order on its platform: " + string.Join(",", r.Ids("platOut")));
        Check(r.Ids("platOut2").SequenceEqual(new[] { "D3", "D4" }), "Q2's discharges in order on its platform: " + string.Join(",", r.Ids("platOut2")));
        Check(ship.SequenceMoves == 6 && !double.IsNaN(ship.SequenceTurnTime), $"every step done ({ship.SequenceMoves} moves)");
        Check(minGap >= 10 - 1e-6, $"the cranes never came closer than the gap ({minGap})");
        Check(team.Rail.Order.Select(m => m.Name).SequenceEqual(new[] { "Q1", "Q2" }), "the rail order stays Q1, Q2");
        Check(team.Members.All(m => m.CurrentTask == null && m.CurrentState != ResourceStates.ZONE_WAIT), "no crane left on a task or waiting");
    }

    // Two quay cranes on one rail along z (gap 10): Q1's zone bay A (z 0), Q2's bay B (z 20), each with its own platform;
    // discharge only, the steps as given.
    static SimulationConfig RailQuay(string[] members, string[] kinds, string[] ids, string[] lanes)
    {
        var c = ReferenceModels.QuayWorkSequence(dualCycle: false);
        // discharge only: bay A by Q1, bay B by Q2, on one rail along z (gap 10), each with its own platform
        foreach (string id in new[] { "exports", "yard", "vehicleIn", "platIn" }) c.Elements.Remove(El(c, id));
        c.Connections.RemoveAll(k => k.SourceId == "exports" || k.SourceId == "yard" || k.SourceId == "vehicleIn" || k.SourceId == "platIn");
        var ss = El(c, "ship").SettingsAs<StorageSystemSettings>();
        ss.LookAhead = 0; ss.LookAheadFrom = null;
        c.Network.Nodes.Add(NetworkNodeConfig.Of("home2", 0, 0, 20));
        var sts = c.ResourceTeams[0];
        sts.Members[0].HomeNode = "home"; sts.Members[0].ZoneFrom = -5; sts.Members[0].ZoneTo = 8;
        sts.Members.Add(new ResourceMemberConfig { Name = "Q2", HomeNode = "home2", LoadTime = 2, UnloadTime = 2, ZoneFrom = 12, ZoneTo = 25 });
        sts.Set("rail.axis", "Z");
        sts.Set("rail.gap", 10);
        El(c, "platOut").SettingsAs<QueueSettings>().RideNodes = new List<string> { "outA" };
        var plat2 = new ElementConfig("platOut2", "Queue", "platOut2");
        plat2.Set("capacity", 1);
        plat2.SettingsAs<QueueSettings>().RidesOn = "Q2";
        plat2.SettingsAs<QueueSettings>().RideNodes = new List<string> { "outB" };
        c.Elements.Add(plat2);
        c.Connections.Add(new ConnectionConfig("ship", "platOut2", "General"));
        c.Connections.Add(new ConnectionConfig("platOut2", "vehicleOut", "General"));
        c.Tables.RemoveAll(t => t.Name == "plan");
        c.Tables.Add(Table("plan", ("member", members), ("kind", kinds), ("id", ids), ("lane", lanes)));
        return c;
    }

    static void TestStepOutsideZoneRefused()
    {
        // a relocate into bay B given to Q1, whose zone is bay A: refused when the model is built
        var c = RailQuay(new[] { "Q1", "Q2" }, new[] { "retrieve", "relocate" }, new[] { "D5", "D3" }, new[] { "", "B1" });
        c.Tables.Find(t => t.Name == "plan").Columns["member"][1] = "Q1";
        string err = BuildError(c);
        Check(err != null && err.Contains("Q1") && err.Contains("Relocate D3") && err.Contains("B1") && err.Contains("rail zone"),
              "the build names the step, the crane and the lane: " + err);

        // a retrieve of a bay-B load given to Q1: its lane is known only at run time, and the run stops with the same message
        c = RailQuay(new[] { "Q1", "Q1" }, new[] { "retrieve", "retrieve" }, new[] { "D5", "D3" }, new[] { "", "" });
        Check(BuildError(c) == null, "a retrieve names no lane: the build cannot tell");
        string stop = null;
        try { RunQuay(c, "gateOut"); }
        catch (InvalidOperationException e) { stop = e.Message; }
        Check(stop != null && stop.Contains("Q1") && stop.Contains("Retrieve D3") && stop.Contains("rail zone"),
              "the run stops naming the step and the crane, never a silent wait: " + stop);

        // assignByZone off: the zones do not filter, so the same list runs to the end
        c = RailQuay(new[] { "Q1", "Q1" }, new[] { "retrieve", "retrieve" }, new[] { "D5", "D3" }, new[] { "", "" });
        c.ResourceTeams[0].Set("rail.assignByZone", false);
        var r = RunQuay(c, "gateOut");
        Check(r.Ship.SequenceMoves == 2, $"without assignByZone the steps are served ({r.Ship.SequenceMoves} moves)");
    }

    static void TestDeterminism()
    {
        var a = RunResults.Capture(RunQuay(WithVehicles(7)).F).ToLongTable();
        var b = RunResults.Capture(RunQuay(WithVehicles(7)).F).ToLongTable();
        Check(a.ToCsv() == b.ToCsv(), "identical results for one seed");
    }

    // Bay A's work ends with the cover put back on its seat (HA); bay B's first step is the discharge D3 from B1. The vehicle
    // taking the discharges is slow (1000 each), so the platform is still full when D3 is due: the crane waits for it.
    static void TestCraneApproachesTheNextBay()
    {
        (Run1 run, List<(double t, string at)> waits) Quay(bool approach)
        {
            var c = ReferenceModels.QuayWorkSequence(dualCycle: false);
            c.MaxSimulationTime = 20000;
            El(c, "vehicleOut").Set("delayStrategy.constantValue", 1000.0);
            if (approach) El(c, "ship").Set("approachBeforeStart", true);
            var r = Start(c, "platOut");
            var q = r.Member("STS", "Q1");
            var waits = new List<(double, string)>();
            q.StateChanged += (e, old, s) => { if (s == ResourceStates.STARVED_VEHICLE) waits.Add((r.Clock.GetSimulationTime(), q.Location)); };
            r.Clock.AdvanceClock(c.MaxSimulationTime);
            return (r, waits);
        }
        var (off, offWaits) = Quay(false);
        var (on, onWaits) = Quay(true);
        string Where(List<(double t, string at)> w) => string.Join(" ", w.Select(x => x.at + "@" + x.t.ToString("0", CultureInfo.InvariantCulture)));
        Check(offWaits.Any(w => w.at == "HA"), "off: it waits for D3 at the cover's seat in bay A: " + Where(offWaits));
        Check(onWaits.Any(w => w.at == "B1") && !onWaits.Any(w => w.at == "HA"), "on: it waits for D3 over B1, in bay B: " + Where(onWaits));
        Check(onWaits.Any(w => w.at == "A2"), "on: in bay A it waits for D6 over its row A2, not at the platform: " + Where(onWaits));
        Check(!double.IsNaN(on.Ship.SequenceEndTime) && on.Ship.SequenceMoves == off.Ship.SequenceMoves, "on: the sequence completes, the same moves");
        Check(on.At("platOut", "D3") < off.At("platOut", "D3"), $"D3 reaches the platform sooner: {off.At("platOut", "D3"):F1} → {on.At("platOut", "D3"):F1}");
        var qOn = on.Member("STS", "Q1"); var qOff = off.Member("STS", "Q1");
        Check(qOn.GetStateRatio(ResourceStates.TRAVELING_EMPTY) > 0 && qOn.DistanceEmpty > 0,
              $"the approach is driven empty (empty distance {qOff.DistanceEmpty:F1} → {qOn.DistanceEmpty:F1}; the platform riding on the crane changes the trips)");
        Check(Ship(off).ApproachBeforeStart == false, "off by default");
    }

    static StorageSystem Ship(Run1 r) => r.Ship;

    // Every move of the quay crane from a ship lane onto its riding platform ends at the platform's place for that lane's
    // bay (the place nearest the lane by the crane's travel), and every store step starts from the place nearest its lane;
    // before, a step that began with the crane at the other bay took the place where the crane stood, so it carried the
    // box back to the bay it came from.
    static void TestDropAtThePlatformOfTheLanesBay()
    {
        var c = ReferenceModels.QuayWorkSequence(dualCycle: false);
        var r = Start(c);
        var q = r.Member("STS", "Q1");
        var ride = r.F.GetElement("platOut").Ride;
        int checkedDrops = 0, wrong = 0;
        var notes = new List<string>();
        q.TaskFinished += (ex, task) =>
        {
            string pick = null, drop = null, last = null;
            foreach (var st in task.Steps)
            {
                if (st.Kind == StepKind.Travel) last = st.Node;
                else if (st.Kind == StepKind.Load && pick == null) pick = last;
                else if (st.Kind == StepKind.Unload) drop = last;
            }
            if (pick == null || drop == null || !ride.Nodes.Contains(drop) || ride.Nodes.Contains(pick)) return;
            checkedDrops++;
            string expected = ride.NearestTo(pick);
            if (drop != expected) { wrong++; notes.Add($"{pick} → {drop} (expected {expected})"); }
        };
        r.Clock.AdvanceClock(c.MaxSimulationTime);
        Check(checkedDrops > 0, $"moves from a lane onto the platform seen ({checkedDrops})");
        Check(wrong == 0, $"each onto the platform's place at its lane's bay ({wrong} of {checkedDrops} not: {string.Join("; ", notes.Take(3))})");
        Check(!double.IsNaN(r.Ship.SequenceEndTime), "the sequence completes");
    }

    // A team member on straight travel is given a task that first holds (until released at 30), then goes to P to work:
    // with the team's approachBeforeStart it travels to P at once and waits there; without, it waits at home.
    static void TestMemberApproachesHeldTask()
    {
        foreach (bool approach in new[] { false, true })
        {
            var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 200 };
            c.Network = new NetworkConfig();
            c.Network.Nodes.Add(NetworkNodeConfig.Of("home", 0, 0, 0));
            c.Network.Nodes.Add(NetworkNodeConfig.Of("P", 20, 0, 0));
            var t = new ResourceTeamConfig { Id = "Ops", Name = "Ops", Travel = TravelKind.Straight, Speed = 1, HomeNode = "home", ApproachBeforeStart = approach };
            t.Members.Add(new ResourceMemberConfig { Name = "op" });
            c.ResourceTeams.Add(t);
            var clock = new SimClock(1);
            var f = new HeadlessModelFactory(clock);
            f.BuildModel(c);
            f.StartModel();
            var op = f.Teams["Ops"].Members[0];
            bool released = false;
            double workAt = double.NaN;
            var task = new TaskSequence(TaskType.Process, null, "held work").HoldUntil(() => released, ResourceStates.WAITING)
                .Travel("P").Process(5).Callback(() => workAt = clock.GetSimulationTime());
            op.Execute(task);
            clock.AdvanceClock(30);
            Check(op.Location == (approach ? "P" : "home") && op.CurrentState == ResourceStates.WAITING,
                  $"approach {approach}: waits at {(approach ? "P" : "home")} ({op.Location}, {op.CurrentState})");
            released = true; op.Continue();
            clock.AdvanceClock(200);
            Near(workAt, approach ? 35 : 55, $"approach {approach}: the work ends {(approach ? "5" : "25")} after the release");
        }
    }
}
