// Standalone tests of a carrier that stays with its load (transportBy.release = WhenItemLeaves): one request and one task
// per visit through a chain of queue cells and a station instead of one per leg; the carrier unavailable, HELD, while its
// load is in a place, released at the right event; a three-place approach queue advancing with the carriers under their
// loads (traffic, node reservation); no forced deadlock resolution at U-loop stations with Avoid; containers a station
// works on (combiner, separator: contents out, the empty container on its own carrier or left at the empties port); the
// defaults (the reference baselines guard the rest); the same seed the same run; the key in the catalog.
// Run: dotnet run  (from StandaloneTests/carriertests)
using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean;
using SimuLean.Headless;
using SimuLean.Optimization;
using SimuLean.Resources;
using SimuLean.Results;
using SimuLean.Serialization;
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

    static void Near(double actual, double expected, string what, double tol = 1e-9)
        => Check(Math.Abs(actual - expected) <= tol, $"{what}: expected {expected}, got {actual}");

    static int Main()
    {
        Run("One request and one task per visit instead of one per leg; the carrier that brings the item takes it on", TestOneRequestPerVisit);
        Run("The carrier is HELD and unavailable while its load is in a place, and released when the load reaches an element that does not carry it on", TestHeldAndReleased);
        Run("A three-place approach queue advances with the carriers under their loads (traffic, node reservation)", TestApproachQueue);
        Run("U-loop stations on a one-way grid: no forced deadlock resolution with Avoid", TestGridNoForcedResolution);
        Run("Containers a station works on: a combiner's container keeps its carrier, its parts' carriers are released at the delivery", TestCombinerContainer);
        Run("A separator: the contents leave with new carriers, the empty container on its own carrier, or left at the empties port", TestSeparatorContainer);
        Run("A separator's slot nodes: each container keeps the place it arrived at, its pieces collected at that place's node", TestSeparatorSlotNodes);
        Run("A slot label: the item's own work node is where it is worked on and where its carrier collects it", TestSlotLabelPlacesItemAtItsNode);
        Run("A slot label: refused without work nodes or on a riding queue; structural in the catalog", TestSlotLabelBuildChecks);
        Run("Never kept where it could wait for itself, where the next move needs other carriers, or where items gather", TestNotKept);
        Run("A pull of a storage's published stock keeps the storage's carrier under the pod: one request per visit storage → queue cells → station → storage", TestStorageRetrievalKeepsCarrier);
        Run("A picking station's stock and returns ports are carried ends: the pod's carrier stays under it at the bay and takes it back", TestPickingStationPortsCarriedByTheKeptCarrier);
        Run("Goods-to-person end to end: stations call the pods their lines need; one carrier per visit, HELD at the bay, pods back to lanes, stations busy, no forced resolution", TestGoodsToPersonEndToEnd);
        Run("Goods-to-person with a put wall of eight open orders: more lines per presentation, stations busy with 9 s lines, one carrier per visit, no forced resolution", TestGoodsToPersonPutWall);
        Run("Defaults: AtDelivery written out, and WhenItemLeaves where nothing carries on, change nothing", TestDefaults);
        Run("The same seed gives the same run; another seed another", TestDeterminism);
        Run("Settings: transportBy.release is a parameter of an element with a transport, written by path", TestSettings);
        Run("The AMR warehouse reference model: complete orders from pods holding their SKUs, one request per pod visit, robots held at the bays, no forced resolution or uncertified entry, deterministic", TestAmrWarehouseReferenceModel);
        Run("Advancing the clock in slices gives the same event sequence as one call (the AMR warehouse)", TestAmrClockSlices);
        Console.WriteLine($"\n{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    static void Run(string name, Action test)
    {
        Console.WriteLine("- " + name);
        try { test(); }
        catch (Exception ex) { failed++; Console.WriteLine("  EXCEPTION: " + ex); }
    }

    // ── harness ──────────────────────────────────────────────────────────

    sealed class At : IEvent { readonly Action a; public At(Action a) { this.a = a; } public void Execute() => a(); }
    static void Schedule(SimClock c, double t, Action a) => c.ScheduleEvent(new At(a), t - c.GetSimulationTime());

    static ElementConfig El(string id, string type) => new ElementConfig(id, type, id);
    static void Connect(SimulationConfig c, string a, string b) => c.Connections.Add(new ConnectionConfig(a, b, "General"));

    static ElementConfig ScheduleSource(string id, int rows, double gap, string name, double start = 0)
    {
        var table = new Dictionary<string, List<string>> { ["Time"] = new List<string>(), ["Name"] = new List<string>(), ["Q"] = new List<string>() };
        for (int i = 0; i < rows; i++)
        {
            table["Time"].Add((start + i * gap).ToString(System.Globalization.CultureInfo.InvariantCulture));
            table["Name"].Add(name);
            table["Q"].Add("1");
        }
        var e = El(id, "Source");
        e.Set("mode", "Schedule");
        e.Set("arrivalsTable", table);
        return e;
    }

    static ElementConfig Queue(string id, int capacity, string location = null)
    {
        var e = El(id, "Queue");
        e.Set("capacity", capacity);
        if (location != null) e.Set("location", location);
        return e;
    }

    static ElementConfig Server(string id, double time, string location = null)
    {
        var e = El(id, "MultiServer");
        e.Set("capacity", 1);
        e.Set("delayStrategy.strategyType", "Constant");
        e.Set("delayStrategy.constantValue", time);
        if (location != null) e.Set("location", location);
        return e;
    }

    // Carried by the team: abstract moves of travel 2, load 1, unload 1; on the network only the load / unload times.
    static void Carry(ElementConfig e, string release, bool abstractTimes = true)
    {
        e.Set("transportBy.team", "fleet");
        if (release != null) e.Set("transportBy.release", release);
        if (abstractTimes) e.Set("transportBy.travelTime", "Constant~2");
        e.Set("transportBy.loadTime", "Constant~1");
        e.Set("transportBy.unloadTime", "Constant~1");
    }

    static ResourceTeamConfig AbstractTeam(int members)
    {
        var t = new ResourceTeamConfig { Id = "fleet", Name = "fleet" };
        for (int i = 1; i <= members; i++) t.Members.Add(new ResourceMemberConfig { Name = "m" + i });
        return t;
    }

    static HeadlessModelFactory Build(SimulationConfig c, out SimClock clock)
    {
        clock = new SimClock(c.Seed);
        var f = new HeadlessModelFactory(clock, enableLogging: false);
        f.BuildModel(c);
        f.StartModel();
        return f;
    }

    static RunResults RunModel(SimulationConfig c, out HeadlessModelFactory f)
    {
        f = Build(c, out var clock);
        clock.AdvanceClock(c.MaxSimulationTime);
        return RunResults.Capture(f, "carrier");
    }

    static string Long(RunResults r)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var o in r.Objects)
            foreach (var m in o.Metrics) sb.Append(o.Scope).Append('|').Append(o.Id).Append('|').Append(m.Key).Append('=').Append(m.Value.ToString("R")).Append('\n');
        foreach (var s in r.Segments)
            sb.Append(s.From).Append('>').Append(s.To).Append(' ').Append(s.Traversals).Append(' ').Append(s.Waits).Append(' ').Append(s.WaitTotal.ToString("R")).Append('\n');
        return sb.ToString();
    }

    static double Input(RunResults r, string element) => r.Find(ResultScope.Element, element)[ResultMetrics.Input];

    // An abstract chain: a cell → two queue cells → a station (10) → a sink. The cell and the queue cells carry with
    // `release`; the station carries with its own `stationRelease` (null = the default).
    static SimulationConfig Chain(string release, int items, double gap, int members, double horizon = 5000, string stationRelease = null)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = horizon };
        c.Elements.Add(ScheduleSource("src", items, gap, "Pod"));
        var cell = Queue("cell", 1000); var q1 = Queue("q1", 1); var q2 = Queue("q2", 1); var st = Server("st", 10);
        Carry(cell, release); Carry(q1, release); Carry(q2, release); Carry(st, stationRelease);
        c.Elements.Add(cell); c.Elements.Add(q1); c.Elements.Add(q2); c.Elements.Add(st); c.Elements.Add(El("sink", "Sink"));
        Connect(c, "src", "cell"); Connect(c, "cell", "q1"); Connect(c, "q1", "q2"); Connect(c, "q2", "st"); Connect(c, "st", "sink");
        c.ResourceTeams.Add(AbstractTeam(members));
        return c;
    }

    // ── tests ────────────────────────────────────────────────────────────

    static void TestOneRequestPerVisit()
    {
        foreach (string release in new[] { "AtDelivery", "WhenItemLeaves" })
        {
            bool keep = release == "WhenItemLeaves";
            var f = Build(Chain(release, 20, 15, 3), out var clock);
            var team = f.Teams["fleet"];
            int loads = 0, unloads = 0;
            foreach (var m in f.Executors)
                m.TaskFinished += (ex, task) =>
                {
                    foreach (var s in task.Steps) { if (s.Kind == StepKind.Load) loads++; if (s.Kind == StepKind.Unload) unloads++; }
                };
            // who holds each item as it enters each place of the chain
            var carriers = new Dictionary<Item, List<string>>();
            foreach (string place in new[] { "q1", "q2", "st" })
                f.GetElement(place).ItemEntered += (e, item) =>
                {
                    if (!carriers.TryGetValue(item, out var l)) carriers[item] = l = new List<string>();
                    l.Add(team.Holds.Of(item)?.Carrier.Name);
                };
            clock.AdvanceClock(5000);
            var r = RunResults.Capture(f, "chain");
            Check(Input(r, "sink") == 20, $"{release}: all 20 delivered ({Input(r, "sink")})");
            int tasks = f.Executors.Sum(m => m.TasksDone);
            Check(team.Served == (keep ? 20 : 80), $"{release}: {(keep ? "one request per visit" : "one request per leg")} ({team.Served})");
            Check(tasks == (keep ? 20 : 80), $"{release}: {(keep ? "one task" : "four tasks")} per visit ({tasks})");
            Check(loads == (keep ? 20 : 80) && unloads == loads, $"{release}: one load and one unload {(keep ? "per visit" : "per leg")} ({loads}, {unloads})");
            if (keep)
                Check(carriers.Count == 20 && carriers.Values.All(l => l.Count == 3 && l[0] != null && l.All(n => n == l[0])),
                      "the carrier that brings the item to the first queue cell is the one under it at the second and at the station");
            else
                Check(carriers.Values.All(l => l.All(n => n == null)), "AtDelivery: no carrier is kept with an item");
            Check(team.Holds.Count == 0 && f.Executors.All(m => m.IsAvailable && m.Carried.Count == 0), $"{release}: every member free at the end");
        }
    }

    static void TestHeldAndReleased()
    {
        // one item, one member: cell → q1 (3) → q2 (5) → station (7, process 10) → sink: travel 2 + unload 1 = 20
        var f = Build(Chain("WhenItemLeaves", 1, 1, 1, 40), out var clock);
        var team = f.Teams["fleet"];
        var m = f.Executors[0];
        var st = f.GetElement("st");
        double atSink = double.NaN;
        f.GetElement("sink").ItemEntered += (e, i) => atSink = clock.GetSimulationTime();
        var starts = new List<double>(); var ends = new List<double>();
        team.Holds.Started += h => starts.Add(clock.GetSimulationTime());
        team.Holds.Ended += h => ends.Add(clock.GetSimulationTime());
        bool heldAtStation = false, freeAfter = false;
        Schedule(clock, 10, () =>
        {
            var h = team.Holds.HeldBy(m);
            heldAtStation = h != null && h.At == st && m.CurrentState == ResourceStates.HELD && !m.IsAvailable
                            && m.Carried.Count == 1 && m.Carried[0] == h.Item && team.Holds.Of(h.Item) == h && h.Places == 3 && h.Since == 7;
        });
        Schedule(clock, 20.5, () => freeAfter = m.IsAvailable && team.Holds.Count == 0 && m.Carried.Count == 0 && m.TasksDone == 1);
        clock.AdvanceClock(40);
        Near(atSink, 20, "kept: at the sink at 20 (no second load, no request between the places)");
        Check(heldAtStation, "at 10: HELD under its load at the station, unavailable, the item on board and in the hold registry");
        Check(starts.SequenceEqual(new[] { 3.0 }) && ends.SequenceEqual(new[] { 20.0 }),
              $"the hold starts at the first delivery (3) and ends with the delivery to an element that does not carry it on (20): {string.Join(",", starts)} / {string.Join(",", ends)}");
        Check(freeAfter, "after the delivery to the sink: free, one task done");
        var r = RunResults.Capture(f, "held");
        Near(r.Find(ResultScope.Resource, "m1")[ResultMetrics.State("HELD")], 10.0 / 40, "the member's HELD share: the 10 at the station", 1e-9);
        Check(r.Find(ResultScope.Team, "fleet")[ResultMetrics.State("HELD")] > 0, "the team's shares show HELD apart from travel");

        // the default carries the same item in four tasks: unload, a new request and a load at every place
        var d = Build(Chain(null, 1, 1, 1, 40), out var dclock);
        double dSink = double.NaN;
        d.GetElement("sink").ItemEntered += (e, i) => dSink = dclock.GetSimulationTime();
        dclock.AdvanceClock(40);
        Near(dSink, 26, "AtDelivery: at the sink at 26");
        Check(d.Teams["fleet"].Holds.Count == 0 && d.Executors[0].TasksDone == 4, "AtDelivery: four tasks, no hold");
    }

    // ── the U-loop on a network ─────────────────────────────────────────

    // A one-way ring L0 → … → L4 → N4 → … → N0 → L0; two cells (spurs off N1, N2) send pods to a station loop off L1
    // (Q1, Q2, the bay: three places), which comes back at L2 (E1, E2, E3); the station returns each pod to a return cell
    // (a spur off N3). Parking spurs off the ring.
    static SimulationConfig Loop(string release, TrafficDeadlocks mode, int items, double gap, int members = 4, int seed = 3, double horizon = 3000)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = seed, MaxSimulationTime = horizon };
        c.Network = new NetworkConfig { NodeCapacity = 1 };
        void Node(string id, double x, double z) => c.Network.Nodes.Add(NetworkNodeConfig.Of(id, x, 0, z));
        void Way(string from, string to) => c.Network.Tracks.Add(NetworkTrackConfig.Of(from, to, -1, false, TrackType.TravelPath));
        void Spur(string id, string at, double x, double z) { Node(id, x, z); c.Network.Tracks.Add(NetworkTrackConfig.Of(id, at, -1, true, TrackType.TravelPath)); }
        for (int i = 0; i <= 4; i++) { Node("L" + i, 2 * i, 0); Node("N" + i, 2 * i, 4); }
        for (int i = 0; i < 4; i++) { Way("L" + i, "L" + (i + 1)); Way("N" + (i + 1), "N" + i); }
        Way("L4", "N4"); Way("N0", "L0");
        Spur("C1", "N1", 2, 6); Spur("C2", "N2", 4, 6); Spur("R", "N3", 6, 6);
        Spur("P0", "N0", 0, 6); Spur("P4", "N4", 8, 6); Spur("P5", "L0", -2, 0); Spur("P6", "L4", 10, 0);
        Node("Q1", 2, -2); Node("Q2", 2, -4); Node("BAY", 2, -6); Node("E1", 4, -6); Node("E2", 4, -4); Node("E3", 4, -2);
        Way("L1", "Q1"); Way("Q1", "Q2"); Way("Q2", "BAY"); Way("BAY", "E1"); Way("E1", "E2"); Way("E2", "E3"); Way("E3", "L2");

        c.Elements.Add(ScheduleSource("srcA", (items + 1) / 2, gap, "Pod"));
        c.Elements.Add(ScheduleSource("srcB", items / 2, gap, "Pod", gap / 2));
        var c1 = Queue("c1", 100, "C1"); var c2 = Queue("c2", 100, "C2");
        var q1 = Queue("q1", 1, "Q1"); var q2 = Queue("q2", 1, "Q2"); var st = Server("st", 90, "BAY");
        Carry(c1, release, false); Carry(c2, release, false); Carry(q1, release, false); Carry(q2, release, false); Carry(st, null, false);
        foreach (var e in new[] { c1, c2, q1, q2, st }) c.Elements.Add(e);
        c.Elements.Add(Queue("ret", 1000, "R")); c.Elements.Add(El("sink", "Sink"));
        Connect(c, "srcA", "c1"); Connect(c, "srcB", "c2"); Connect(c, "c1", "q1"); Connect(c, "c2", "q1");
        Connect(c, "q1", "q2"); Connect(c, "q2", "st"); Connect(c, "st", "ret"); Connect(c, "ret", "sink");
        var t = new ResourceTeamConfig
        {
            Id = "fleet", Name = "fleet", Travel = TravelKind.Network, Speed = 1, Traffic = true, TrafficDeadlocks = mode,
            TurnTime = 1.5, ReturnHome = true, ParkingNodes = new List<string> { "P0", "P4", "P5", "P6" },
        };
        for (int i = 1; i <= members; i++) t.Members.Add(new ResourceMemberConfig { Name = "amr" + i });
        c.ResourceTeams.Add(t);
        return c;
    }

    static void TestApproachQueue()
    {
        var cfg = Loop("WhenItemLeaves", TrafficDeadlocks.Avoid, 12, 4);
        var f = Build(cfg, out var clock);
        var team = f.Teams["fleet"];
        var loop = new HashSet<Element> { f.GetElement("q1"), f.GetElement("q2"), f.GetElement("st") };
        int maxHeldInLoop = 0, misplaced = 0, samples = 0;
        string firstMisplaced = null;
        bool waitedForNext = false;
        for (double t = 0.25; t < cfg.MaxSimulationTime; t += 0.25)
            Schedule(clock, t, () =>
            {
                int inLoop = 0;
                foreach (var h in team.Holds.All)
                {
                    if (h.At == null) continue;
                    samples++;
                    bool ok = h.Carrier.Location == h.At.Location && h.Carrier.CurrentState == ResourceStates.HELD;
                    if (!ok) { misplaced++; firstMisplaced ??= $"{h} at {clock.GetSimulationTime()}: {h.Carrier.Location} {h.Carrier.CurrentState}"; }
                    if (loop.Contains(h.At)) inLoop++;
                }
                maxHeldInLoop = Math.Max(maxHeldInLoop, inLoop);
                // a carrier moving its load on to the next place waits at its node for that place's node to be left
                foreach (var m in f.Executors)
                    if (m.CurrentState == ResourceStates.TRAFFIC_WAIT && team.Holds.HeldBy(m) is CarrierHold h && h.At == null
                        && (m.Location == "Q1" || m.Location == "Q2")) waitedForNext = true;
            });
        var intoQueue = new List<int>(); var intoStation = new List<int>();
        f.GetElement("q1").ItemEntered += (e, i) => intoQueue.Add(i.GetId() * 10 + (i.Name == "Pod" ? 0 : 1));
        f.GetElement("st").ItemEntered += (e, i) => intoStation.Add(i.GetId() * 10 + (i.Name == "Pod" ? 0 : 1));
        clock.AdvanceClock(cfg.MaxSimulationTime);
        var r = RunResults.Capture(f, "loop");
        Check(Input(r, "sink") == 12, $"all 12 pods back and out ({Input(r, "sink")})");
        Check(maxHeldInLoop == 3, $"the two queue cells and the bay each hold a pod with its carrier under it at once ({maxHeldInLoop})");
        Check(samples > 0 && misplaced == 0, $"a kept carrier always stands, HELD, on the node of the element its load is in ({misplaced} of {samples}; {firstMisplaced})");
        Check(waitedForNext, "a carrier moving its load to the next place waits on its own node until the carrier ahead has left");
        Check(team.Served == 12, $"one request per pod: the queue cells and the station carry on with the same carrier ({team.Served})");
        Check(r.Find(ResultScope.Traffic, "traffic")[ResultMetrics.DeadlocksResolved] == 0, "no forced resolution");
        Check(intoStation.Count == 12 && intoStation.SequenceEqual(intoQueue), "the pods reach the bay in the order they entered the queue");
        Check(team.Holds.Count == 0 && f.Executors.All(m => m.CurrentTask == null), "every member free and parked at the end");

        // the same pods with the carriers released at every delivery: a request, and an empty trip, per place
        var d = RunModel(Loop(null, TrafficDeadlocks.Avoid, 12, 4), out var df);
        int keptEmpty = f.Executors.Sum(m => m.EmptyTrips), defaultEmpty = df.Executors.Sum(m => m.EmptyTrips);
        Check(df.Teams["fleet"].Served == 48 && Input(d, "sink") == 12, $"AtDelivery: four requests per pod ({df.Teams["fleet"].Served})");
        Console.WriteLine($"  empty moves for 12 pods: {keptEmpty} kept, {defaultEmpty} released at every place; requests 12 against 48");
        Check(keptEmpty <= 2 * 12 && keptEmpty < defaultEmpty,
              $"kept: at most two empty moves per pod (to the cell, to parking), fewer than released at every place ({keptEmpty} against {defaultEmpty})");
    }

    // The one-way grid of traffictests with U-loop stations whose queue cells and bay are elements: each cell's pods go
    // to a station through its two queue cells, then back to a return cell (a spur off the north row).
    static SimulationConfig Grid(string release, TrafficDeadlocks mode, int seed, double horizon = 3600, double meanGap = 25,
                                 int cols = 6, int rows = 4, int fleet = 8)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = seed, MaxSimulationTime = horizon };
        c.Network = new NetworkConfig { NodeCapacity = 1 };
        string A(int r, int k) => "a" + r + "_" + k;
        void Node(string id, double x, double z) => c.Network.Nodes.Add(NetworkNodeConfig.Of(id, x, 0, z));
        void Way(string from, string to) => c.Network.Tracks.Add(NetworkTrackConfig.Of(from, to, -1, false, TrackType.TravelPath));
        void Spur(string id, string at, double x, double z) { Node(id, x, z); c.Network.Tracks.Add(NetworkTrackConfig.Of(id, at, -1, true, TrackType.TravelPath)); }
        for (int r = 0; r < rows; r++) for (int k = 0; k < cols; k++) Node(A(r, k), 2 * k, 2 * r);
        for (int r = 0; r < rows; r++)
            for (int k = 0; k + 1 < cols; k++) { if (r % 2 == 0) Way(A(r, k), A(r, k + 1)); else Way(A(r, k + 1), A(r, k)); }
        for (int k = 0; k < cols; k++)
            for (int r = 0; r + 1 < rows; r++) { if (k % 2 == 0) Way(A(r + 1, k), A(r, k)); else Way(A(r, k), A(r + 1, k)); }
        var cells = new List<string>();
        for (int r = 1; r <= rows - 2; r++)
            for (int k = 1; k <= cols - 2; k++) { string id = "cell" + r + "_" + k; Spur(id, A(r, k), 2 * k + 0.7, 2 * r + 0.7); cells.Add(id); }
        var stations = new List<string>();
        void Loop(string st, int k)
        {
            double x = 2 * k;
            Node(st + "_q1", x, -2); Node(st + "_q2", x, -4); Node(st, x, -6);
            Node(st + "_e1", x + 2, -6); Node(st + "_e2", x + 2, -4); Node(st + "_e3", x + 2, -2);
            Way(A(0, k), st + "_q1"); Way(st + "_q1", st + "_q2"); Way(st + "_q2", st);
            Way(st, st + "_e1"); Way(st + "_e1", st + "_e2"); Way(st + "_e2", st + "_e3"); Way(st + "_e3", A(0, k + 1));
        }
        for (int k = 1; k + 1 < cols; k += 2) { string st = "st" + (char)('A' + stations.Count); Loop(st, k); stations.Add(st); }
        var parking = new List<string>();
        void Park(string at, double x, double z) { string id = "park" + parking.Count; Spur(id, at, x, z); parking.Add(id); }
        for (int k = 0; k < cols; k++) Park(A(rows - 1, k), 2 * k, 2 * rows - 1);
        for (int r = 1; r <= rows - 2; r++) Park(A(r, 0), -1, 2 * r);
        for (int r = 1; r <= rows - 2 && parking.Count < fleet; r++) Park(A(r, cols - 1), 2 * cols - 1, 2 * r);

        c.Elements.Add(El("sink", "Sink"));
        foreach (string st in stations)
        {
            var q1 = Queue(st + "Q1", 1, st + "_q1"); var q2 = Queue(st + "Q2", 1, st + "_q2"); var bay = Server(st + "Bay", 8, st);
            Carry(q1, release, false); Carry(q2, release, false); Carry(bay, null, false);
            // the return cell: a spur off the north row, near the station's column
            string retNode = "ret" + st; Spur(retNode, A(rows - 1, stations.IndexOf(st) * 2 + 1), 2 * (stations.IndexOf(st) * 2 + 1) + 0.7, 2 * rows - 0.3);
            var ret = Queue(st + "Ret", 100000, retNode);
            foreach (var e in new[] { q1, q2, bay, ret }) c.Elements.Add(e);
            Connect(c, st + "Q1", st + "Q2"); Connect(c, st + "Q2", st + "Bay"); Connect(c, st + "Bay", st + "Ret"); Connect(c, st + "Ret", "sink");
        }
        for (int i = 0; i < cells.Count; i++)
        {
            var src = El("src" + i, "Source");
            src.Set("mode", "InterArrival");
            src.Set("interArrivalDistribution.strategyType", "Exponential");
            src.Set("interArrivalDistribution.exponentialRate", 1.0 / meanGap);
            c.Elements.Add(src);
            var o = Queue("o" + i, 1, cells[i]); Carry(o, release, false);
            c.Elements.Add(o);
            Connect(c, "src" + i, "o" + i); Connect(c, "o" + i, stations[i % stations.Count] + "Q1");
        }
        var t = new ResourceTeamConfig
        {
            Id = "fleet", Name = "fleet", ResourceOrder = "|distance", Travel = TravelKind.Network, Speed = 1, Traffic = true,
            TrafficDeadlocks = mode, ReturnHome = true, ParkingNodes = parking,
        };
        for (int i = 1; i <= fleet; i++) t.Members.Add(new ResourceMemberConfig { Name = "amr" + i, LoadTime = 2, UnloadTime = 2 });
        c.ResourceTeams.Add(t);
        return c;
    }

    static void TestGridNoForcedResolution()
    {
        foreach (int seed in new[] { 3, 11, 29 })
        {
            var r = RunModel(Grid("WhenItemLeaves", TrafficDeadlocks.Avoid, seed), out var f);
            double forced = r.Find(ResultScope.Traffic, "traffic")[ResultMetrics.DeadlocksResolved];
            double delivered = Input(r, "sink");
            Console.WriteLine($"  seed {seed}: {delivered} delivered, {forced} forced resolutions, {f.Teams["fleet"].Served} requests");
            Check(forced == 0, $"seed {seed}: no forced resolution ({forced})");
            Check(!r.Info.Deadlocked && r.Find(ResultScope.Model, "model")[ResultMetrics.Stalled] == 0, $"seed {seed}: the run neither deadlocks nor stalls");
            Check(delivered > 300, $"seed {seed}: the two stations keep working ({delivered} delivered)");
            double requests = f.Teams["fleet"].Served, fromCells = Enumerable.Range(0, 8).Sum(i => Input(r, "o" + i) - r.Find(ResultScope.Element, "o" + i)[ResultMetrics.Content]);
            Check(requests <= fromCells + 8, $"seed {seed}: one request per pod that left its cell ({requests} for {fromCells})");
            Check(r.Find(ResultScope.Team, "fleet")[ResultMetrics.State("HELD")] > 0, $"seed {seed}: time under the loads in the queue cells is HELD");
        }
    }

    // ── containers ──────────────────────────────────────────────────────

    // Five containers and ten parts, each to its queue; the combiner (batch: the parts travel in the container) takes the
    // container on its main input and two parts on its port, works 3, and its transport takes the container to a sink.
    static SimulationConfig CombinerModel(string release)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 5, MaxSimulationTime = 2000 };
        c.Elements.Add(ScheduleSource("srcC", 5, 30, "Tote"));
        c.Elements.Add(ScheduleSource("srcP", 10, 15, "Part"));
        var cq = Queue("cq", 100); var pq = Queue("pq", 100);
        Carry(cq, release); Carry(pq, release);
        var comb = El("comb", "Combiner");
        comb.Set("requirements", new[] { 2 });
        comb.Set("batchMode", true);
        comb.Set("delayStrategy.strategyType", "Constant");
        comb.Set("delayStrategy.constantValue", 3.0);
        comb.Set("inputOrder", new List<string> { "cq", "pq" });
        Carry(comb, null);
        foreach (var e in new[] { cq, pq, comb }) c.Elements.Add(e);
        c.Elements.Add(El("sink", "Sink"));
        Connect(c, "srcC", "cq"); Connect(c, "srcP", "pq"); Connect(c, "cq", "comb"); Connect(c, "pq", "comb"); Connect(c, "comb", "sink");
        c.ResourceTeams.Add(AbstractTeam(3));
        return c;
    }

    static void TestCombinerContainer()
    {
        foreach (string release in new[] { "AtDelivery", "WhenItemLeaves" })
        {
            bool keep = release == "WhenItemLeaves";
            var f = Build(CombinerModel(release), out var clock);
            var team = f.Teams["fleet"];
            var comb = f.GetElement("comb");
            var heldTypes = new List<string>();
            int heldAtCombiner = 0;
            team.Holds.Started += h => heldTypes.Add(h.Item.Name);
            for (double t = 0.5; t < 300; t += 0.5)
                Schedule(clock, t, () => { foreach (var h in team.Holds.All) if (h.At == comb && h.Carrier.CurrentState == ResourceStates.HELD) heldAtCombiner++; });
            clock.AdvanceClock(2000);
            var r = RunResults.Capture(f, "comb");
            Check(Input(r, "sink") == 5, $"{release}: the five containers out ({Input(r, "sink")})");
            Check(team.Served == (keep ? 15 : 20), $"{release}: {(keep ? "the container carried on by its own carrier: 5 + 10 requests" : "5 + 10 + 5 requests")} ({team.Served})");
            if (keep)
            {
                Check(heldTypes.Count == 5 && heldTypes.All(n => n == "Tote"), $"only the containers keep their carriers; the parts' are released at the delivery to the port ({string.Join(",", heldTypes)})");
                Check(heldAtCombiner > 0, "the container's carrier waits, HELD, while the combiner works on it");
            }
            Check(team.Holds.Count == 0 && f.Executors.All(m => m.IsAvailable && m.Carried.Count == 0), $"{release}: every member free at the end");
        }
    }

    // Containers made by a combiner (batch, two parts each, no transport) wait in a queue whose transport brings them to a
    // separator (unpack, 5); the separator's transport takes the contents and the empty container on to a sink — or the
    // empty container leaves through the empties port to its own sink.
    static SimulationConfig SeparatorModel(string release, bool empties)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 5, MaxSimulationTime = 2000 };
        c.Elements.Add(ScheduleSource("srcC", 5, 30, "Tote"));
        c.Elements.Add(ScheduleSource("srcP", 10, 15, "Part"));
        var comb = El("comb", "Combiner");
        comb.Set("requirements", new[] { 2 });
        comb.Set("batchMode", true);
        comb.Set("delayStrategy.strategyType", "Constant");
        comb.Set("delayStrategy.constantValue", 1.0);
        comb.Set("inputOrder", new List<string> { "srcC", "srcP" });
        var q = Queue("q", 100); Carry(q, release);
        var sep = El("sep", "Separator");
        sep.Set("processTime.strategyType", "Constant");
        sep.Set("processTime.constantValue", 5.0);
        Carry(sep, null);
        foreach (var e in new[] { comb, q, sep }) c.Elements.Add(e);
        c.Elements.Add(El("sink", "Sink"));
        Connect(c, "srcC", "comb"); Connect(c, "srcP", "comb"); Connect(c, "comb", "q"); Connect(c, "q", "sep"); Connect(c, "sep", "sink");
        if (empties)
        {
            c.Elements.Add(El("emptySink", "Sink"));
            var cc = new ConnectionConfig("sep", "emptySink", "PortOutput") { Port = Separator.PortEmpties };
            c.Connections.Add(cc);
        }
        c.ResourceTeams.Add(AbstractTeam(3));
        return c;
    }

    static void TestSeparatorContainer()
    {
        foreach (string release in new[] { "AtDelivery", "WhenItemLeaves" })
        {
            bool keep = release == "WhenItemLeaves";
            var f = Build(SeparatorModel(release, false), out var clock);
            var team = f.Teams["fleet"];
            var sep = f.GetElement("sep");
            var carriedOn = new List<string>();
            team.Holds.Ended += h => carriedOn.Add(h.Item.Name + "@" + clock.GetSimulationTime());
            clock.AdvanceClock(2000);
            var r = RunResults.Capture(f, "sep");
            double outOfSeparator = r.Find(ResultScope.Element, "sep")[ResultMetrics.Output];
            Check(outOfSeparator == 15, $"{release}: ten pieces and five containers leave the separator ({outOfSeparator})");
            Check(team.Served == (keep ? 15 : 20), $"{release}: {(keep ? "the contents with new carriers, the empty container on its own: 5 + 10" : "5 + 10 + 5")} requests ({team.Served})");
            if (keep) Check(carriedOn.Count == 5 && carriedOn.All(s => s.StartsWith("Tote@")), $"each container's hold ends when its carrier delivers it past the separator ({string.Join(",", carriedOn)})");
            Check(team.Holds.Count == 0 && f.Executors.All(m => m.IsAvailable && m.Carried.Count == 0), $"{release}: every member free at the end");
        }

        // the empties port wired with a plain connection: the empty container leaves the separator into the port (still
        // there: the hold follows it) and then by the port's own link — its carrier is released then, taken off on the spot
        var g = Build(SeparatorModel("WhenItemLeaves", true), out var gclock);
        var gteam = g.Teams["fleet"];
        var portOf = new List<string>();
        double emptiesOut = double.NaN;
        var emptyPort = ((IPortedElement)g.GetElement("sep")).GetPort(Separator.PortEmpties);
        emptyPort.ItemExited += (e, i) => emptiesOut = gclock.GetSimulationTime();
        gteam.Holds.Ended += h => portOf.Add(h.Item.Name + "@" + gclock.GetSimulationTime());
        int unloadZero = 0;
        foreach (var m in g.Executors)
            m.TaskFinished += (ex, task) => { var last = task.Steps[task.Steps.Count - 1]; if (last.Kind == StepKind.Unload && last.Duration() == 0) unloadZero++; };
        gclock.AdvanceClock(2000);
        var gr = RunResults.Capture(g, "empties");
        Check(Input(gr, "emptySink") == 5 && Input(gr, "sink") == 10, $"the containers by the empties port, the pieces by the output ({Input(gr, "emptySink")}, {Input(gr, "sink")})");
        Check(gteam.Served == 15, $"the empty containers need no carrier: 5 + 10 requests ({gteam.Served})");
        Check(portOf.Count == 5 && portOf.All(s => s.StartsWith("Tote@")) && portOf.Last() == "Tote@" + emptiesOut,
              $"each container's carrier is released when the container leaves the empties port ({string.Join(",", portOf)}; last out {emptiesOut})");
        Check(unloadZero == 5, $"the load is taken off on the spot (no unload time) ({unloadZero})");
        Check(gteam.Holds.Count == 0 && g.Executors.All(m => m.IsAvailable && m.Carried.Count == 0), "every member free at the end");
    }

    // Two-place transfer lane, side by side: containers (one part each, made by a combiner) reach a separator of capacity 2
    // through a delay at 0, 10 and 60 s; the separator unpacks each in 50 s and a crane (straight travel on points) collects
    // each part. A keeps place 0 and B place 1; when A has left, C takes place 0 while B still holds 1. Each part is
    // collected at its container's place node; without slot nodes, at the separator's location.
    static void TestSeparatorSlotNodes()
    {
        foreach (bool slots in new[] { true, false })
        {
            var c = new SimulationConfig { UseFixedSeed = true, Seed = 5, MaxSimulationTime = 2000, Network = new NetworkConfig() };
            foreach (var (id, x) in new[] { ("lane", 0.0), ("s0", 0.0), ("s1", 4.5), ("yard", 50.0) })
                c.Network.Nodes.Add(NetworkNodeConfig.Of(id, x, 0, 0));
            var times = new List<string> { "0", "10", "60" };
            foreach (var (id, name) in new[] { ("srcT", "Truck"), ("srcB", "Box") })
            {
                var src = El(id, "Source");
                src.Set("mode", "Schedule");
                src.Set("arrivalsTable", new Dictionary<string, List<string>> { ["Time"] = times, ["Name"] = new List<string> { name, name, name }, ["Q"] = new List<string> { "1", "1", "1" } });
                c.Elements.Add(src);
            }
            var load = El("load", "Combiner");
            load.Set("requirements", new[] { 1 });
            load.Set("batchMode", true);
            load.Set("inputOrder", new List<string> { "srcT", "srcB" });
            var sep = El("sep", "Separator");
            sep.Set("capacity", 2);
            sep.Set("processTime.strategyType", "Constant");
            sep.Set("processTime.constantValue", 50.0);
            sep.Set("location", "lane");
            if (slots) sep.Set("slotNodes", new List<string> { "s0", "s1" });
            sep.Set("transportBy.team", "crane");
            var yard = Queue("yardQ", 100, "yard");
            foreach (var e in new[] { load, sep, yard }) c.Elements.Add(e);
            c.Elements.Add(El("empties", "Sink"));
            Connect(c, "srcT", "load"); Connect(c, "srcB", "load"); Connect(c, "load", "sep"); Connect(c, "sep", "yardQ");
            c.Connections.Add(new ConnectionConfig("sep", "empties", "PortOutput") { Port = Separator.PortEmpties });
            var team = new ResourceTeamConfig { Id = "crane", Name = "crane", Travel = TravelKind.Straight, Speed = 1, HomeNode = "yard" };
            team.Members.Add(new ResourceMemberConfig { Name = "Crane", LoadTime = 2, UnloadTime = 2 });
            c.ResourceTeams.Add(team);
            Check(SimuLean.Optimization.ModelParameterCatalog.Undecided(c).Count == 0, "every key decided (slotNodes)");

            var f = Build(c, out var clock);
            var separator = (Separator)f.GetElement("sep");
            var slotOf = new Dictionary<string, int>();
            int k = 0;
            separator.ItemArrived += (s2, it) => slotOf["T" + (++k)] = separator.SlotOf(it);
            var picks = new List<string>();
            foreach (var m in f.Executors)
                m.TaskFinished += (ex, task) =>
                {
                    string from = null;
                    foreach (var st in task.Steps) { if (st.Kind == StepKind.Load) break; if (st.Kind == StepKind.Travel) from = st.Node; }
                    picks.Add(from);
                };
            clock.AdvanceClock(2000);
            string label = slots ? "slot nodes" : "no slot nodes";
            Check(slotOf.Count == 3 && slotOf["T1"] == 0 && slotOf["T2"] == 1 && slotOf["T3"] == 0,
                  $"{label}: A place 0, B place 1, C place 0 once A has left ({string.Join(", ", slotOf.Select(p => p.Key + "=" + p.Value))})");
            var expected = slots ? new[] { "s0", "s1", "s0" } : new[] { "lane", "lane", "lane" };
            Check(picks.SequenceEqual(expected), $"{label}: each part collected at {string.Join(", ", expected)} ({string.Join(", ", picks)})");
        }
    }

    // A treatment area at node 'area' with two bays b1 and b2 (work nodes). Three patients arrive labelled bay = b2, b1 and
    // zz (no such bay); a nurse (walking) treats each where it lies and a porter collects it. With slotLabel = bay the
    // nurses work and the porters pick up at b2 and b1, the third at the area's node; without it, at the work points / area.
    static SimulationConfig BayModel(bool slotLabel)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 3, MaxSimulationTime = 1000, Network = new NetworkConfig() };
        foreach (var (id, x) in new[] { ("area", 0.0), ("b1", 10.0), ("b2", 20.0), ("yard", 50.0) })
            c.Network.Nodes.Add(NetworkNodeConfig.Of(id, x, 0, 0));
        var src = El("src", "Source");
        src.Set("mode", "Schedule");
        src.Set("arrivalsTable", new Dictionary<string, List<string>>
        {
            ["Time"] = new List<string> { "0", "1", "2" }, ["Name"] = new List<string> { "P", "P", "P" },
            ["Q"] = new List<string> { "1", "1", "1" }, ["bay"] = new List<string> { "b2", "b1", "zz" },
        });
        var care = Server("care", 30, "area");
        care.Set("capacity", 3);
        care.Set("workNodes", new List<string> { "b1", "b2" });
        if (slotLabel) care.Set("slotLabel", "bay");
        care.Set("processBy.team", "nurses");
        care.Set("transportBy.team", "porters");
        c.Elements.Add(src); c.Elements.Add(care); c.Elements.Add(Queue("out", 10, "yard"));
        Connect(c, "src", "care"); Connect(c, "care", "out");
        foreach (var (id, home, prefix) in new[] { ("nurses", "area", "N"), ("porters", "yard", "P") })
        {
            var team = new ResourceTeamConfig { Id = id, Name = id, Travel = TravelKind.Straight, Speed = 1, HomeNode = home };
            for (int i = 1; i <= 3; i++) team.Members.Add(new ResourceMemberConfig { Name = prefix + i });
            c.ResourceTeams.Add(team);
        }
        return c;
    }

    static void TestSlotLabelPlacesItemAtItsNode()
    {
        foreach (bool slotLabel in new[] { true, false })
        {
            var c = BayModel(slotLabel);
            Check(SimuLean.Optimization.ModelParameterCatalog.Undecided(c).Count == 0, "every key decided (slotLabel)");
            var f = Build(c, out var clock);
            var care = f.GetElement("care");
            // when a patient's treatment starts, is a nurse standing at its bay?
            var nurseAtBay = new Dictionary<string, bool>();
            care.ItemProcessStarted += (e, it, d) =>
            {
                string bay = it.GetLabelText("bay");
                nurseAtBay[bay] = f.Executors.Any(m => m.Name.StartsWith("N") && m.Location == bay);
            };
            var picked = new Dictionary<string, string>();
            foreach (var m in f.Executors)
                m.TaskFinished += (ex, task) =>
                {
                    string at = null;
                    foreach (var st in task.Steps)
                    {
                        if (st.Kind == StepKind.Travel) at = st.Node;
                        else if (st.Kind == StepKind.Load) { picked[st.Item?.GetLabelText("bay") ?? "?"] = at; break; }
                    }
                };
            clock.AdvanceClock(1000);
            string label = slotLabel ? "slot label" : "no slot label";
            Check(f.GetElement("out").GetStatsInputCount() == 3, $"{label}: all three treated and carried ({f.GetElement("out").GetStatsInputCount()})");
            if (slotLabel)
            {
                Check(picked.TryGetValue("b2", out var p2) && p2 == "b2" && picked.TryGetValue("b1", out var p1) && p1 == "b1",
                      $"{label}: each patient collected at its bay ({string.Join(", ", picked.Select(p => p.Key + "@" + p.Value))})");
                Check(picked.TryGetValue("zz", out var pz) && pz == "area", $"{label}: a bay that is no work node falls back to the location ({pz})");
                Check(nurseAtBay.TryGetValue("b2", out var n2) && n2 && nurseAtBay.TryGetValue("b1", out var n1) && n1,
                      $"{label}: a nurse stands at each patient's bay when its treatment starts ({string.Join(", ", nurseAtBay.Select(p => p.Key + "=" + p.Value))})");
                Check(care.SlotNodeOf(new Item(0)) == null, "an item without the label has no slot node");
            }
            else
            {
                Check(nurseAtBay.TryGetValue("b2", out var n2) && !n2, "no slot label: the first patient's nurse takes the first free work point b1, not its bay b2");
                Check(picked.Values.All(n => n == "area"), $"{label}: every patient collected at the area's node ({string.Join(", ", picked.Values)})");
            }
        }
    }

    static void TestSlotLabelBuildChecks()
    {
        string Error(SimulationConfig c) { try { Build(c, out _); return null; } catch (Exception e) { return e.Message; } }
        var noNodes = BayModel(true);
        noNodes.Elements.Find(e => e.Id == "care").Set("workNodes", new List<string>());
        string err = Error(noNodes);
        Check(err != null && err.Contains("slotLabel") && err.Contains("workNodes"), $"slotLabel without work nodes refused ({err})");

        Build(BayModel(true), out var warned);
        var said = warned.Context.ModelWarnings.Where(w => w.Contains("bay = 'zz'")).ToList();
        Check(said.Count == 1 && said[0].Contains("'care'") && said[0].Contains("b1, b2"), $"a place no element has is told when the model is built ({string.Join(" | ", warned.Context.ModelWarnings)})");
        warned.AdvanceClock(1000);
        Check(warned.Context.ModelWarnings.Count(w => w.Contains("'zz'")) == 1, "and once only, the run included");
        var twoWards = BayModel(true);
        var ward = Server("ward", 30, "yard");
        ward.Set("workNodes", new List<string> { "yard" });
        ward.Set("slotLabel", "bay");
        twoWards.Elements.Add(ward);

        var table = twoWards.Elements.Find(e => e.Id == "src").SettingsAs<SourceSettings>().ArrivalsTable;
        table["bay"][2] = "yard";
        Build(twoWards, out var known);
        Check(!known.Context.ModelWarnings.Any(w => w.Contains("bay =")), "a place of another element that reads the label is no mistake");

        var match = BayModel(false);
        var m = El("match", "Combiner");
        m.Set("requirements", new[] { 1 });
        m.Set("slotLabel", "bay");
        match.Elements.Add(m);
        err = Error(match);
        Check(err != null && err.Contains("'match'") && err.Contains("workNodes"), $"slotLabel of a combiner without work nodes refused ({err})");
        m.Set("workNodes", new List<string> { "b1", "b2" });
        var built = Build(match, out _).Find("match");
        var patient = new Item(0);
        patient.SetLabelValue("bay", "b2");
        Check(built.SlotNodeOf(patient) == "b2", "a combiner's main item has its place at the work node its label names");

        var riding = BayModel(false);
        var q = Queue("wait", 5, "area");
        q.Set("workNodes", new List<string> { "b1" });
        q.Set("slotLabel", "bay");
        q.Set("ridesOn", "N1");
        riding.Elements.Add(q);
        err = Error(riding);
        Check(err != null && err.Contains("slotLabel") && err.Contains("ridesOn"), $"slotLabel on a riding queue refused ({err})");

        var delay = BayModel(false);
        var d = El("dl", "Delay");
        d.Set("slotLabel", "bay");
        delay.Elements.Add(d);
        err = Error(delay);
        Check(err != null && err.Contains("slotLabel"), $"a Delay with slotLabel and no work nodes refused ({err})");

        string problem = new SimuLean.Optimization.Study(BayModel(true)).Factor("care.slotLabel", "x").Validate();
        Check(problem != null && problem.Contains("is structural"), $"slotLabel is structural in a study ({problem})");
        Check(Fails(() => BayModel(true).Elements.Find(e => e.Id == "out").Set("slotLabel", "bay")) == false, "a Queue has the key");
        Check(Fails(() => new ElementConfig("s", "Sink", "s").Set("slotLabel", "bay")), "a Sink has no slotLabel");
    }

    static bool Fails(Action a) { try { a(); return false; } catch (Exception) { return true; } }

    // ── where a carrier is not kept ─────────────────────────────────────

    static void TestNotKept()
    {
        // the station's process uses the team: with one member, a member kept under the load would wait for itself
        var c = Chain("WhenItemLeaves", 5, 30, 1, 2000);
        c.Elements.Find(e => e.Id == "st").Set("processBy.team", "fleet");
        var r = RunModel(c, out var f);
        var team = f.Teams["fleet"];
        Check(!ResourceTransportLink.CarriesOnWith(f.GetElement("st"), team), "a station whose process takes the team does not keep its carriers");
        Check(Input(r, "sink") == 5 && !r.Info.Deadlocked, $"one member carries and processes all five ({Input(r, "sink")})");

        // the next move needs two carriers, or a member of a kind: released at the delivery
        foreach (var (count, query) in new[] { (2, ""), (1, "name == m2") })
        {
            var g = Chain("WhenItemLeaves", 3, 30, 3, 2000);
            g.Elements.Find(e => e.Id == "q2").Set("transportBy.requirements", new List<RequirementSettings> { RequirementSettings.Of(count, query) });
            var gr = RunModel(g, out var gf);
            Check(!ResourceTransportLink.CarriesOnWith(gf.GetElement("q2"), gf.Teams["fleet"]), $"requirement {count}#{query}: q2 does not carry on with any one member");
            Check(ResourceTransportLink.CarriesOnWith(gf.GetElement("q1"), gf.Teams["fleet"]), $"requirement {count}#{query}: q1 still does");
            Check(Input(gr, "sink") == 3 && gf.Teams["fleet"].Holds.Count == 0, $"requirement {count}#{query}: all delivered, nothing held at the end");
        }

        // a stacker gathers its items into a stack: a carrier under each would wait for the stack (never kept)
        var s = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 10 };
        s.Elements.Add(Queue("q", 10)); s.Elements.Add(El("stk", "Stacker")); s.Elements.Add(El("sink", "Sink"));
        Carry(s.Elements[0], "WhenItemLeaves"); Carry(s.Elements[1], null);
        Connect(s, "q", "stk"); Connect(s, "stk", "sink");
        s.ResourceTeams.Add(AbstractTeam(1));
        var sf = Build(s, out _);
        Check(!ResourceTransportLink.CarriesOnWith(sf.GetElement("stk"), sf.Teams["fleet"]), "a stacker does not keep the carriers of its items");
    }

    // ── a storage's own retrieval ───────────────────────────────────────

    // A line dock(0) — n1(10) — n2(20) — c1(30) — c2(40) — bay(50); a storage of two single-pod cells (lanes at n1, n2,
    // delivered to the lane) publishes its pods to the list `stock`; the queue cell q1 (c1) pulls them, q1 → q2 (c2) → the
    // station (bay, 5) → back to the storage, all carried by two AMRs. `storageRelease` is the storage's transportBy.release.
    static SimulationConfig StoragePods(string storageRelease, double horizon = 600)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 11, MaxSimulationTime = horizon };
        c.Network = new NetworkConfig();
        var xs = new[] { ("dock", 0.0), ("n1", 10.0), ("n2", 20.0), ("c1", 30.0), ("c2", 40.0), ("bay", 50.0) };
        for (int i = 0; i < xs.Length; i++)
        {
            c.Network.Nodes.Add(NetworkNodeConfig.Of(xs[i].Item1, xs[i].Item2, 0, 0));
            if (i > 0) c.Network.Tracks.Add(NetworkTrackConfig.Of(xs[i - 1].Item1, xs[i].Item1, 10, true, TrackType.TravelPath));
        }
        c.Elements.Add(ScheduleSource("in", 2, 0, "Pod"));
        var wh = El("wh", "StorageSystem");
        wh.SettingsAs<SimuLean.Serialization.StorageSystemSettings>().Lanes = new List<SimuLean.Serialization.StorageLaneSettings>
        {
            SimuLean.Serialization.StorageLaneSettings.Of("L1", 10, 0, 0, 1, SimuLean.Storage.AccessDiscipline.Direct, SimuLean.Storage.SkuConstraint.Mixed, "n1"),
            SimuLean.Serialization.StorageLaneSettings.Of("L2", 20, 0, 0, 1, SimuLean.Storage.AccessDiscipline.Direct, SimuLean.Storage.SkuConstraint.Mixed, "n2"),
        };
        wh.Set("location", "dock");
        wh.Set("deliverToLane", true);
        Carry(wh, storageRelease, false);
        var q1 = Queue("q1", 1, "c1"); var q2 = Queue("q2", 1, "c2"); var st = Server("st", 5, "bay");
        Carry(q1, "WhenItemLeaves", false); Carry(q2, "WhenItemLeaves", false); Carry(st, null, false);
        foreach (var e in new[] { wh, q1, q2, st }) c.Elements.Add(e);
        Connect(c, "in", "wh"); Connect(c, "q1", "q2"); Connect(c, "q2", "st"); Connect(c, "st", "wh");
        c.Lists.Add(new ListConfig { Id = "stock", Name = "stock" });
        c.Connections.Add(new ConnectionConfig("wh", "stock", "PushToList"));
        var pull = new ConnectionConfig("stock", "q1", "PullFromList") { Query = "" };
        c.Connections.Add(pull);
        var t = new ResourceTeamConfig { Id = "fleet", Name = "fleet", Travel = TravelKind.Network, Speed = 1, HomeNode = "dock" };
        for (int i = 1; i <= 2; i++) t.Members.Add(new ResourceMemberConfig { Name = "amr" + i });
        c.ResourceTeams.Add(t);
        return c;
    }

    static void TestStorageRetrievalKeepsCarrier()
    {
        foreach (string release in new[] { "AtDelivery", "WhenItemLeaves" })
        {
            bool keep = release == "WhenItemLeaves";
            var f = Build(StoragePods(release), out var clock);
            var team = f.Teams["fleet"];
            var storage = (SimuLean.Storage.StorageSystem)f.GetElement("wh");
            Check(storage.Release == (keep ? TransportRelease.WhenItemLeaves : TransportRelease.AtDelivery), $"{release}: the storage's release is built");
            // who holds each pod as it enters each place of a visit (null: no carrier kept with it)
            var visits = new List<List<string>>();
            var open = new Dictionary<Item, List<string>>();
            foreach (string place in new[] { "q1", "q2", "st" })
                f.GetElement(place).ItemEntered += (e, item) =>
                {
                    if (place == "q1") { open[item] = new List<string>(); visits.Add(open[item]); }
                    if (open.TryGetValue(item, out var l)) l.Add(team.Holds.Of(item)?.Carrier.Name);
                };
            int returns = 0;
            string returnedBy = "";
            storage.ItemEntered += (e, item) =>
            {
                if (!open.TryGetValue(item, out var l)) return;   // the initial stock
                returns++;
                // back in its cell: brought by the carrier that took it from the storage (its hold ends with this delivery)
                if (team.Holds.Of(item)?.Carrier.Name != l[0]) returnedBy += $" {item.GetId()}:{team.Holds.Of(item)?.Carrier.Name}≠{l[0]}";
                open.Remove(item);
            };
            clock.AdvanceClock(600);
            int started = visits.Count;
            Console.WriteLine($"  {release}: {started} visits, {returns} returns, {team.Served} requests");
            Check(returns >= 6, $"{release}: the pods go round (returns {returns}, visits {started})");
            if (keep)
            {
                Check(visits.All(l => l[0] != null && l.All(n => n == l[0])),
                      "the carrier that retrieves the pod is the one under it at both queue cells and at the station");
                Check(returnedBy.Length == 0, "the return to the storage is carried by the held member:" + returnedBy);
                Check(team.Served <= started + 2 && team.Served >= returns,
                      $"one request per visit (requests {team.Served}, visits {started}, returns {returns})");
            }
            else
            {
                Check(visits.All(l => l[0] == null), "AtDelivery: the storage's carrier is released at the first queue cell");
                Check(team.Served >= 2 * returns, $"AtDelivery: a second request from the first queue cell ({team.Served} for {returns} returns)");
            }
        }
        // the storage's release does nothing without a puller that carries on with its team: a pull by a station
        var c = StoragePods("WhenItemLeaves");
        c.Connections.RemoveAll(x => x.SourceId == "stock" || x.SourceId == "q1");
        c.Connections.Add(new ConnectionConfig("stock", "st", "PullFromList") { Query = "" });
        c.Elements.Find(e => e.Id == "st").Set("processBy.team", "fleet");
        var sf = Build(c, out var sclock);
        sclock.AdvanceClock(300);
        Check(sf.Teams["fleet"].Holds.Count == 0 || sf.Teams["fleet"].Holds.All.All(h => h.At != sf.GetElement("st")),
              "a puller whose process takes the team never keeps the storage's carrier");
        Check(Input(RunResults.Capture(sf, "pull"), "st") > 0, "the station still gets its pods");
    }

    // The pods of StoragePods presented at a goods-to-person picking station (source containers) instead of a server: q2
    // feeds the station's stock port at `bay`; the station's own transport carries the pods back through its returns port
    // to the storage, and its order containers to a sink at `out` (60). Orders (one line of A) every 40.
    static SimulationConfig PodsToPickingStation()
    {
        var c = StoragePods("WhenItemLeaves", 800);
        c.Network.Nodes.Add(NetworkNodeConfig.Of("out", 60, 0, 0));
        c.Network.Tracks.Add(NetworkTrackConfig.Of("bay", "out", 10, true, TrackType.TravelPath));
        c.Elements.RemoveAll(e => e.Id == "st" || e.Id == "in");
        c.Connections.RemoveAll(x => x.SourceId == "q2" || x.SourceId == "st" || x.SourceId == "in");
        var pods = new Dictionary<string, List<string>> { ["Time"] = new List<string> { "0", "0" }, ["Name"] = new List<string> { "Pod", "Pod" },
                                                          ["Q"] = new List<string> { "1", "1" }, ["stock_A"] = new List<string> { "100", "100" } };
        var src = El("in", "Source"); src.Set("mode", "Schedule"); src.Set("arrivalsTable", pods);
        c.Elements.Add(src);
        c.Connections.Add(new ConnectionConfig("in", "wh", "General"));
        var orders = new Dictionary<string, List<string>> { ["Time"] = new List<string>(), ["Name"] = new List<string>(), ["Q"] = new List<string>(),
                                                            ["pick_A"] = new List<string>() };
        for (int i = 0; i < 15; i++) { orders["Time"].Add((40 * i).ToString()); orders["Name"].Add("Order"); orders["Q"].Add("1"); orders["pick_A"].Add("1"); }
        var os = El("orders", "Source"); os.Set("mode", "Schedule"); os.Set("arrivalsTable", orders);
        c.Elements.Add(os);
        c.Elements.Add(Queue("oq", 100));
        var ps = El("ps", "PickingStation");
        ps.Set("sourceContainers", true);
        ps.Set("useContainerLabels", true);
        ps.Set("labelPrefix", "pick_");
        ps.Set("stockCapacity", 1);
        ps.Set("lineTime.strategyType", "Constant");
        ps.Set("lineTime.constantValue", 5.0);
        ps.Set("delayStrategy.strategyType", "Constant");
        ps.Set("delayStrategy.constantValue", 1.0);
        ps.Set("location", "bay");
        Carry(ps, null, false);
        ps.Set("transportOrders", false);   // the order containers leave on a conveyor, not on a robot
        c.Elements.Add(ps);
        var done = El("done", "Sink"); done.Set("location", "out"); c.Elements.Add(done);
        Connect(c, "orders", "oq"); Connect(c, "oq", "ps"); Connect(c, "ps", "done");
        c.Connections.Add(new ConnectionConfig("q2", "ps", "StockInput"));
        c.Connections.Add(new ConnectionConfig("ps", "wh", "ReturnsOutput"));
        return c;
    }

    static void TestPickingStationPortsCarriedByTheKeptCarrier()
    {
        var f = Build(PodsToPickingStation(), out var clock);
        var team = f.Teams["fleet"];
        var station = (PickingStation)f.GetElement("ps");
        var stock = station.GetStockPort();
        Check(stock.Location == "bay" && station.GetReturnsPort().Location == "bay", "the stock and returns ports stand at the station's location");
        Check(ResourceTransportLink.CarriesOnWith(stock, team), "the stock port carries its source containers on (by the returns port's transport)");
        int podTasks = 0;
        foreach (var m in f.Executors)
            m.TaskFinished += (ex, task) => { if (task.Steps.Any(s => s.Kind == StepKind.Load && s.Item?.Name == "Pod")) podTasks++; };
        var visits = new Dictionary<Item, string>();   // a pod's carrier at the first queue cell
        int visitCount = 0, returned = 0, sameCarrier = 0, heldAtBay = 0;
        f.GetElement("q1").ItemEntered += (e, item) => { visits[item] = team.Holds.Of(item)?.Carrier.Name; visitCount++; };
        f.GetElement("wh").ItemEntered += (e, item) =>
        {
            if (!visits.TryGetValue(item, out string first)) return;
            returned++;
            if (first != null && team.Holds.Of(item)?.Carrier.Name == first) sameCarrier++;
            visits.Remove(item);
        };
        for (double t = 0.5; t < 800; t += 0.5)
            Schedule(clock, t, () => { foreach (var h in team.Holds.All) if (h.At == stock && h.Carrier.CurrentState == ResourceStates.HELD) heldAtBay++; });
        clock.AdvanceClock(800);
        var r = RunResults.Capture(f, "pick");
        Console.WriteLine($"  {visitCount} visits, {returned} returns ({sameCarrier} by the same carrier), {podTasks} pod tasks, lines {station.PickLines}");
        Check(station.PickLines >= 10, $"the orders' lines are picked ({station.PickLines})");
        Check(returned >= 5 && sameCarrier == returned, $"each pod goes back to the storage on the carrier that took it out ({sameCarrier} of {returned})");
        Check(heldAtBay > 0, "the carrier waits HELD under its pod at the bay while it is picked");
        Check(podTasks <= visitCount && podTasks >= returned, $"one task per pod visit, storage → cells → bay → storage ({podTasks} for {visitCount} visits)");
        Check(team.Holds.Count <= 2, "no hold left behind");
    }

    // A one-way grid of 8 × 6 nodes 2 m apart (as Grid) with 24 single-pod cells (spurs off its inner rows, the lanes of a
    // storage delivered to the lane), 20 pods holding 4 of 30 SKUs each; two U-loop stations, each with two approach cells
    // (q1, q2) and a bay, a Picking Station in source-container mode that calls the pods its lines need (callAhead) for q1
    // and sends them back to a lane chosen when the carrier sets off; a queue of orders of 1–4 lines in front of each
    // station (saturating: all there at 0); 12 AMRs (each pod visit keeps its robot ~70 s: storage → cells → bay → lane, so 8
    // could not feed two stations of 10 s lines), traffic Avoid with node reservation; the order containers leave on a
    // plain link (transportOrders off). callAhead 4 against two approach cells: up to two pods wait on the network before q1.
    static SimulationConfig GoodsToPerson(int seed, double horizon = 3600, int callAhead = 4, double lineTime = 10, int fleet = 12, int openOrders = 0)
    {
        const int cols = 8, rows = 6;
        var c = new SimulationConfig { UseFixedSeed = true, Seed = seed, MaxSimulationTime = horizon, WarmupTime = 600 };
        c.Network = new NetworkConfig { NodeCapacity = 1 };
        string A(int r, int k) => "a" + r + "_" + k;
        void Node(string id, double x, double z) => c.Network.Nodes.Add(NetworkNodeConfig.Of(id, x, 0, z));
        void Way(string from, string to) => c.Network.Tracks.Add(NetworkTrackConfig.Of(from, to, -1, false, TrackType.TravelPath));
        void Spur(string id, string at, double x, double z) { Node(id, x, z); c.Network.Tracks.Add(NetworkTrackConfig.Of(id, at, -1, true, TrackType.TravelPath)); }
        for (int r = 0; r < rows; r++) for (int k = 0; k < cols; k++) Node(A(r, k), 2 * k, 2 * r);
        for (int r = 0; r < rows; r++)
            for (int k = 0; k + 1 < cols; k++) { if (r % 2 == 0) Way(A(r, k), A(r, k + 1)); else Way(A(r, k + 1), A(r, k)); }
        for (int k = 0; k < cols; k++)
            for (int r = 0; r + 1 < rows; r++) { if (k % 2 == 0) Way(A(r + 1, k), A(r, k)); else Way(A(r, k), A(r + 1, k)); }
        var lanes = new List<SimuLean.Serialization.StorageLaneSettings>();
        for (int r = 1; r <= rows - 2; r++)
            for (int k = 1; k <= cols - 2; k++)
            {
                string id = "cell" + r + "_" + k;
                Spur(id, A(r, k), 2 * k + 0.7, 2 * r + 0.7);
                lanes.Add(SimuLean.Serialization.StorageLaneSettings.Of(id, 2 * k + 0.7, 0, 2 * r + 0.7, 1,
                    SimuLean.Storage.AccessDiscipline.Direct, SimuLean.Storage.SkuConstraint.Mixed, id));
            }
        var parking = new List<string>();
        void Park(string at, double x, double z) { string id = "park" + parking.Count; Spur(id, at, x, z); parking.Add(id); }
        for (int k = 0; k < cols; k++) Park(A(rows - 1, k), 2 * k, 2 * rows - 1);

        // the storage: 20 pods (4 SKUs each, every SKU in at least two pods), placed at once
        var pods = new Dictionary<string, List<string>> { ["Time"] = new List<string>(), ["Name"] = new List<string>(), ["Q"] = new List<string>() };
        for (int s = 0; s < 30; s++) pods["stock_S" + s] = new List<string>();
        for (int p = 0; p < 20; p++)
        {
            pods["Time"].Add("0"); pods["Name"].Add("Pod"); pods["Q"].Add("1");
            var held = new HashSet<int> { (3 * p) % 30, (3 * p + 1) % 30, (3 * p + 17) % 30, (3 * p + 23) % 30 };
            for (int s = 0; s < 30; s++) pods["stock_S" + s].Add(held.Contains(s) ? "100000" : "");
        }
        var podSrc = El("pods", "Source"); podSrc.Set("mode", "Schedule"); podSrc.Set("arrivalsTable", pods);
        c.Elements.Add(podSrc);
        var wh = El("wh", "StorageSystem");
        wh.SettingsAs<SimuLean.Serialization.StorageSystemSettings>().Lanes = lanes;
        wh.Set("location", A(0, 0));
        wh.Set("deliverToLane", true);
        wh.Set("locationPolicy", "Score");
        wh.Set("placementScore", "-lane.distance");
        wh.Set("retrievalScore", "-lane.distance");
        Carry(wh, "WhenItemLeaves", false);
        c.Elements.Add(wh);
        Connect(c, "pods", "wh");
        c.Lists.Add(new ListConfig { Id = "stock", Name = "stock" });
        c.Connections.Add(new ConnectionConfig("wh", "stock", "PushToList"));

        // two U-loop stations off the south row
        var rnd = new Random(seed);
        int[] loops = { 1, 5 };
        foreach (int k in loops)
        {
            string st = "st" + k;
            double x = 2 * k;
            Node(st + "_q1", x, -2); Node(st + "_q2", x, -4); Node(st, x, -6);
            Node(st + "_e1", x + 2, -6); Node(st + "_e2", x + 2, -4); Node(st + "_e3", x + 2, -2);
            Way(A(0, k), st + "_q1"); Way(st + "_q1", st + "_q2"); Way(st + "_q2", st);
            Way(st, st + "_e1"); Way(st + "_e1", st + "_e2"); Way(st + "_e2", st + "_e3"); Way(st + "_e3", A(0, k + 1));
            var q1 = Queue(st + "Q1", 1, st + "_q1"); var q2 = Queue(st + "Q2", 1, st + "_q2");
            Carry(q1, "WhenItemLeaves", false); Carry(q2, "WhenItemLeaves", false);
            var ps = El(st, "PickingStation");
            ps.Set("sourceContainers", true);
            ps.Set("useContainerLabels", true);
            ps.Set("labelPrefix", "pick_");
            ps.Set("stockCapacity", 1);
            ps.Set("faceTurnTime", 2.0);
            ps.Set("faceTurnBaseTime", 1.0);
            ps.Set("lineTime.strategyType", "Constant");
            ps.Set("lineTime.constantValue", lineTime);
            ps.Set("delayStrategy.strategyType", "Constant");
            ps.Set("delayStrategy.constantValue", 2.0);
            ps.Set("location", st);
            ps.Set("transportOrders", false);
            ps.Set("callAhead", callAhead);
            ps.Set("callFrom", "stock");
            ps.Set("callTo", st + "Q1");
            ps.Set("waitingOrders", st + "Orders");
            if (openOrders > 0) ps.Set("openOrders", openOrders);   // 0 = the key not written (its default)
            Carry(ps, null, false);
            // orders of 1–4 lines of distinct SKUs, all waiting at 0
            var orders = new Dictionary<string, List<string>> { ["Time"] = new List<string>(), ["Name"] = new List<string>(), ["Q"] = new List<string>() };
            for (int s = 0; s < 30; s++) orders["pick_S" + s] = new List<string>();
            for (int o = 0; o < 600; o++)
            {
                orders["Time"].Add("0"); orders["Name"].Add("Order"); orders["Q"].Add("1");
                var lines = new HashSet<int>();
                int n = 1 + rnd.Next(4);
                while (lines.Count < n) lines.Add(rnd.Next(30));
                for (int s = 0; s < 30; s++) orders["pick_S" + s].Add(lines.Contains(s) ? "1" : "");
            }
            var os = El(st + "OrderSrc", "Source"); os.Set("mode", "Schedule"); os.Set("arrivalsTable", orders);
            foreach (var e in new[] { q1, q2, ps, os, Queue(st + "Orders", 100000), El(st + "Done", "Sink") }) c.Elements.Add(e);
            c.Connections.Add(new ConnectionConfig("stock", st + "Q1", "PullFromList") { Query = "" });
            Connect(c, st + "Q1", st + "Q2");
            c.Connections.Add(new ConnectionConfig(st + "Q2", st, "StockInput"));
            Connect(c, st + "OrderSrc", st + "Orders"); Connect(c, st + "Orders", st); Connect(c, st, st + "Done");
            c.Connections.Add(new ConnectionConfig(st, "wh", "ReturnsOutput"));
        }
        var t = new ResourceTeamConfig
        {
            Id = "fleet", Name = "fleet", ResourceOrder = "|distance", Travel = TravelKind.Network, Speed = 1.5, Traffic = true,
            TrafficDeadlocks = TrafficDeadlocks.Avoid, ReturnHome = true, ParkingNodes = parking,
        };
        for (int i = 1; i <= fleet; i++) t.Members.Add(new ResourceMemberConfig { Name = "amr" + i, LoadTime = 1, UnloadTime = 1 });
        c.ResourceTeams.Add(t);
        return c;
    }

    static void TestGoodsToPersonEndToEnd() => GoodsToPersonEndToEnd(() => GoodsToPerson(3));

    // A put wall of eight open orders per station, 9 s lines: each pod presentation serves the lines of every open order
    static void TestGoodsToPersonPutWall()
    {
        double wall = GoodsToPersonEndToEnd(() => GoodsToPerson(3, lineTime: 9, openOrders: 8));
        var one = RunModel(GoodsToPerson(3, lineTime: 9), out var f1);
        double single = (double)Sum(f1, s => s.PickLines) / Math.Max(1, Sum(f1, s => s.SourcesPresented));
        Console.WriteLine($"  one open order, 9 s lines: utilisation {one.Find(ResultScope.Element, "st1")[ResultMetrics.Utilization]:F3} / " +
                          $"{one.Find(ResultScope.Element, "st5")[ResultMetrics.Utilization]:F3}, lines per presentation {single:F2}");
        Check(wall > 1.5 * single, $"a put wall serves more lines per presentation ({wall:F2} against {single:F2} with one open order)");
        Check(Long(RunModel(GoodsToPerson(3, openOrders: 1), out _)) == Long(RunModel(GoodsToPerson(3), out _)),
              "openOrders 1 written out is the default");
    }

    static int Sum(HeadlessModelFactory f, Func<PickingStation, int> of)
        => of((PickingStation)f.GetElement("st1")) + of((PickingStation)f.GetElement("st5"));

    // the lines per presentation of the run
    static double GoodsToPersonEndToEnd(Func<SimulationConfig> model)
    {
        var cfg = model();
        var f = Build(cfg, out var clock);
        var team = f.Teams["fleet"];
        var stations = new[] { (PickingStation)f.GetElement("st1"), (PickingStation)f.GetElement("st5") };
        // every line from a container holding its SKU: each piece picked is checked against the pods at the bay
        int wrongPieces = 0, ordersDone = 0, linesShort = 0;
        foreach (var st in stations)
        {
            var station = st;
            f.GetElement(st.Name + "Done").ItemEntered += (e, order) =>
            {
                ordersDone++;
                foreach (var name in order.Properties.Names)
                {
                    if (!name.StartsWith("pick_")) continue;
                    string sku = name.Substring(5);
                    int want = (int)order.GetLabelOrDefault(name, 0), got = order.subItems?.Count(p => p.Name == sku) ?? 0;
                    if (got != want) linesShort++;
                }
            };
        }
        int visits = 0, returned = 0, sameCarrier = 0, notHolding = 0;
        var firstCarrier = new Dictionary<Item, string>();
        foreach (var st in stations)
        {
            var station = st;
            f.GetElement(st.Name + "Q1").ItemEntered += (e, pod) => { if (clock.GetSimulationTime() >= cfg.WarmupTime) visits++; firstCarrier[pod] = team.Holds.Of(pod)?.Carrier.Name; };
            station.GetStockPort().ItemEntered += (e, pod) =>
            {
                // the pod presented holds a SKU of a line of the orders at the bay or of the next waiting ones
                bool useful = false;
                var waiting = new List<Item>(station.StatsCollector.ItemsInside);
                waiting.AddRange(((ItemsQueue)f.GetElement(station.Name + "Orders")).GetItems().Take(3));
                foreach (var o in waiting)
                    foreach (var name in o.Properties.Names)
                        if (name.StartsWith("pick_") && pod.GetLabelOrDefault("stock_" + name.Substring(5), 0) >= 1) useful = true;
                if (!useful) notHolding++;
            };
        }
        f.GetElement("wh").ItemEntered += (e, pod) =>
        {
            if (!firstCarrier.TryGetValue(pod, out string first)) return;   // the initial stock
            returned++;
            if (first != null && team.Holds.Of(pod)?.Carrier.Name == first) sameCarrier++;
            firstCarrier.Remove(pod);
        };
        int heldAtBay = 0, beyondChain = 0, overCalled = 0;
        var ports = new HashSet<Element>(stations.Select(s => (Element)s.GetStockPort()));
        for (double t = 1; t < cfg.MaxSimulationTime; t += 1)
            Schedule(clock, t, () =>
            {
                foreach (var h in team.Holds.All) if (h.At != null && ports.Contains(h.At) && h.Carrier.CurrentState == ResourceStates.HELD) heldAtBay++;
                foreach (var s in stations)
                {
                    int called = s.CalledNotPresented.Count;
                    if (called > s.CallAhead) overCalled++;
                    // more on their way than the two approach cells hold: the call did not wait for a free place
                    if (called > 2) beyondChain++;
                }
            });
        clock.AdvanceClock(cfg.MaxSimulationTime);
        var r = RunResults.Capture(f, "g2p");
        double forced = r.Find(ResultScope.Traffic, "traffic")[ResultMetrics.DeadlocksResolved];
        double u1 = r.Find(ResultScope.Element, "st1")[ResultMetrics.Utilization], u5 = r.Find(ResultScope.Element, "st5")[ResultMetrics.Utilization];
        int lines = stations.Sum(s => s.PickLines), calls = stations.Sum(s => s.Calls);
        Console.WriteLine($"  {ordersDone} orders, {lines} lines, {calls} calls, {visits} visits, {returned} returns ({sameCarrier} same carrier), " +
                          $"{team.Served} requests, utilisation {u1:F3} / {u5:F3}, forced {forced}, held-at-bay samples {heldAtBay}, " +
                          $"lines per presentation {(double)lines / Math.Max(1, stations.Sum(s => s.SourcesPresented)):F2}");
        Check(ordersDone > 100 && linesShort == 0, $"every order leaves with each of its lines picked ({ordersDone} orders, {linesShort} short)");
        // a pod called for the next order may find its line already picked from another pod present that holds the SKU too
        int presented = stations.Sum(s => s.SourcesPresented);
        Check(notHolding <= presented / 100, $"the pods presented hold a SKU of a line at or before the bay ({notHolding} of {presented} do not)");
        Check(team.Served == calls && Math.Abs(team.Served - visits) <= 4, $"one transport request per pod visit, after the warm-up ({team.Served} requests, {calls} calls, {visits} visits)");
        Check(heldAtBay > 0, "carriers wait HELD under their pods at the bay");
        Check(overCalled == 0 && beyondChain > 0, $"callAhead bounds the pods called and not presented, beyond the approach cells' places ({beyondChain} samples beyond, {overCalled} over)");
        Check(returned > 50 && sameCarrier == returned, $"pods go back to a lane on the carrier that took them out ({sameCarrier} of {returned})");
        Check(u1 > 0.85 && u5 > 0.85, $"both stations busy over 85 % under saturating demand ({u1:F3}, {u5:F3})");
        Check(forced == 0, $"no forced deadlock resolution ({forced})");
        Check(!r.Info.Deadlocked && r.Find(ResultScope.Model, "model")[ResultMetrics.Stalled] == 0, "the run neither deadlocks nor stalls");
        Check(Long(r) == Long(RunModel(model(), out _)), "the same seed gives the same run");
        return (double)lines / Math.Max(1, presented);
    }

    // ── defaults, determinism, settings ─────────────────────────────────

    static void TestDefaults()
    {
        string implicitDefault = Long(RunModel(Chain(null, 30, 7, 2, 600), out _));
        string written = Long(RunModel(Chain("AtDelivery", 30, 7, 2, 600), out _));
        Check(implicitDefault == written, "AtDelivery written out is the default");
        // WhenItemLeaves on the station only: its next element (a sink) does not carry on, so it is released at the delivery
        string stationOnly = Long(RunModel(Chain(null, 30, 7, 2, 600, "WhenItemLeaves"), out var f));
        Check(implicitDefault == stationOnly && f.Teams["fleet"].Holds.Count == 0, "WhenItemLeaves where nothing carries on changes nothing");
        // the network loop by default against the same model with the key written out
        string loopDefault = Long(RunModel(Loop(null, TrafficDeadlocks.Avoid, 10, 6), out _));
        string loopWritten = Long(RunModel(Loop("AtDelivery", TrafficDeadlocks.Avoid, 10, 6), out _));
        Check(loopDefault == loopWritten, "the same on the network with traffic");
    }

    static void TestDeterminism()
    {
        string a = Long(RunModel(Grid("WhenItemLeaves", TrafficDeadlocks.Avoid, 5, 1500), out _));
        string b = Long(RunModel(Grid("WhenItemLeaves", TrafficDeadlocks.Avoid, 5, 1500), out _));
        string other = Long(RunModel(Grid("WhenItemLeaves", TrafficDeadlocks.Avoid, 6, 1500), out _));
        Check(a == b, "the same seed gives the same statistics, track by track");
        Check(a != other, "another seed gives another run");
    }

    static void TestSettings()
    {
        var model = Chain("WhenItemLeaves", 5, 10, 2);
        var q1 = model.Elements.Find(e => e.Id == "q1");
        var offered = ModelParameterCatalog.ForElement(q1);
        Check(offered.Any(p => (p.ConfigKey ?? p.Key) == "transportBy.release"), "an element with a transport offers transportBy.release");
        var plain = Chain(null, 5, 10, 2).Elements.Find(e => e.Id == "q1");
        Check(ModelParameterCatalog.ForElement(plain).Any(p => (p.ConfigKey ?? p.Key) == "transportBy.release"),
              "also when it is not written (the default): a study can switch it");
        Check(ModelParameterCatalog.Undecided(model).Count == 0, "every key of the model is decided: " + string.Join("; ", ModelParameterCatalog.Undecided(model)));
        Check(q1.Settings.TransportBy.Release == TransportRelease.WhenItemLeaves, "written by path");
        bool refused = false;
        try { q1.Set("transportBy.release", "Never"); } catch (Exception) { refused = true; }
        Check(refused, "an unknown release fails when written");
        var f = Build(model, out _);
        var link = f.GetElement("q1").GetOutput() as ResourceTransportLink;
        var stLink = f.GetElement("st").GetOutput() as ResourceTransportLink;
        Check(link != null && link.Release == TransportRelease.WhenItemLeaves && stLink != null && stLink.Release == TransportRelease.AtDelivery,
              "the built links carry it");
        Check(ResourceTransportLink.CarriesOnWith(f.GetElement("q2"), f.Teams["fleet"]) && !ResourceTransportLink.CarriesOnWith(f.GetElement("sink"), f.Teams["fleet"]),
              "a queue cell carries its items on with the team; a sink does not");
    }

    // ── the AMR warehouse reference model ───────────────────────────────

    // The certified Avoid admits no entry that could close a cycle: no forced deadlock resolution and no uncertified entry
    // (0 at the gate's horizon and over the 8-hour shift, seeds 1–3). The longest traffic wait was 8–15 s there.
    const double AmrMaxForcedResolutions = 0;
    const double AmrMaxUncertifiedEntries = 0;
    const double AmrMaxTrafficWait = 60;

    // The goods-to-person loop of the showcase at its scale (ReferenceModels.AmrWarehouse, the gate's horizon): what the
    // baseline's numbers cannot say on their own.
    static void TestAmrWarehouseReferenceModel()
    {
        var cfg = ReferenceModels.AmrWarehouse(ReferenceModels.AmrWarehouseGateHorizon);
        var f = Build(cfg, out var clock);
        var team = f.Teams["Fleet"];
        var stations = Enumerable.Range(1, 6).Select(k => (PickingStation)f.GetElement("Pick " + k)).ToList();
        bool warm() => clock.GetSimulationTime() >= cfg.WarmupTime;
        int visits = 0, presented = 0, unused = 0, orders = 0, linesShort = 0, linesPicked = 0;
        var stockAtBay = new Dictionary<Item, double>();
        var reachedCells = new HashSet<Item>();   // pods past the first approach cell, not yet presented (in a cell or between)
        double StockOf(Item pod) => "ABCDEFGH".Sum(s => Math.Max(0, pod.GetLabelOrDefault("stock_" + s, -1)));
        foreach (var st in stations)
        {
            var station = st;
            f.GetElement(st.Name + " Approach 2").ItemEntered += (e, pod) => { if (warm()) visits++; reachedCells.Add(pod); };
            // a visit is used when the station takes at least one piece from the pod: its stock when presented against
            // its stock when it leaves for the exit cell
            station.GetStockPort().ItemEntered += (e, pod) => { reachedCells.Remove(pod); if (warm()) { presented++; stockAtBay[pod] = StockOf(pod); } };
            f.GetElement(st.Name + " Exit").ItemEntered += (e, pod) =>
            {
                if (!stockAtBay.TryGetValue(pod, out double before)) return;   // presented before the warm-up
                stockAtBay.Remove(pod);
                if (StockOf(pod) >= before) unused++;
            };
        }
        for (int d = 1; d <= 4; d++)
            f.GetElement("Outbound Dock " + d).ItemEntered += (e, order) =>
            {
                orders++;
                foreach (var name in order.Properties.Names)
                {
                    if (!name.StartsWith("pick_") || order.GetLabelOrDefault(name, 0) < 1) continue;
                    string sku = name.Substring(5);
                    int got = order.subItems?.Count(p => p.Name == sku) ?? 0;
                    if (got >= 1) linesPicked++; else linesShort++;
                }
            };
        int heldAtBay = 0;
        var ports = new HashSet<Element>(stations.Select(s => (Element)s.GetStockPort()));
        for (double t = cfg.WarmupTime + 1; t < cfg.MaxSimulationTime; t += 5)
            Schedule(clock, t, () =>
            {
                foreach (var h in team.Holds.All) if (h.At != null && ports.Contains(h.At) && h.Carrier.CurrentState == ResourceStates.HELD) heldAtBay++;
            });
        // the requests waiting for a robot, the pods called and not presented, and those of them not yet in an approach
        // cell: at the warm-up (after its reset) and at the end
        int Waiting() => team.Requests.Count;
        int Called() => stations.Sum(s => s.CalledNotPresented.Count);
        int InCells() => reachedCells.Count;
        int waitingW = 0, calledW = 0, cellsW = 0, forcedBeforeWarmup = -1, uncertifiedBeforeWarmup = -1;
        var control = f.Space.Traffic;
        // the warm-up's reset clears the traffic counters: read the start (robots leaving parking and chargers) before it
        Schedule(clock, cfg.WarmupTime - 1e-6, () => { forcedBeforeWarmup = control.DeadlocksResolved; uncertifiedBeforeWarmup = control.UncertifiedEntries; });
        Schedule(clock, cfg.WarmupTime, () => { waitingW = Waiting(); calledW = Called(); cellsW = InCells(); });
        clock.AdvanceClock(cfg.MaxSimulationTime);
        var r = RunResults.Capture(f, "amr");
        // calls and requests restart at the warm-up, as the visits and presentations counted here
        int calls = stations.Sum(s => s.Calls);
        int served = team.Served;
        double forced = r.Find(ResultScope.Traffic, "traffic")[ResultMetrics.DeadlocksResolved];
        var fleet = r.Find(ResultScope.Team, "Fleet");
        var kpi = r.Find(ResultScope.Model, "model");
        Console.WriteLine($"  {orders} orders, {linesPicked} lines picked, {linesShort} short; {calls} calls, {served} requests ({waitingW} waiting at the warm-up, " +
                          $"{Waiting()} at the end), {visits} visits, {presented} presentations ({calledW} called and not presented at the warm-up, {Called()} at the end; " +
                          $"{cellsW} / {InCells()} in the cells), {unused} unused; held-at-bay samples {heldAtBay}; forced resolutions {forced}; " +
                          $"lines/h {kpi[ResultMetrics.Kpi("lines_per_hour")]:F0}, utilisation {kpi[ResultMetrics.Kpi("pick_utilization")]:F3}, " +
                          $"HELD {fleet[ResultMetrics.State("HELD")]:F3}, CHARGING {fleet[ResultMetrics.State("CHARGING")]:F3}");
        Check(orders > 300 && linesShort == 0, $"every order leaves its station with each of its lines picked ({orders} orders, {linesShort} lines short)");
        // one robot per pod visit, exactly: every fleet request is a station's call (the replenishment detour and the way
        // back are driven by the robot held under the pod), so the requests served are the calls plus the change in the
        // requests still waiting for a robot; each call is presented once (the change in the pods called and not
        // presented) and reaches the first approach cell once (the change in those not yet in a cell)
        Check(served == calls + waitingW - Waiting(), $"one fleet request per call: {served} requests = {calls} calls + {waitingW} - {Waiting()} waiting");
        Check(presented == calls + calledW - Called(), $"each call presents one pod: {presented} = {calls} + {calledW} - {Called()}");
        Check(visits == calls + (calledW - cellsW) - (Called() - InCells()),
              $"each call is one visit of the approach cells: {visits} = {calls} + {calledW - cellsW} - {Called() - InCells()}");
        Check(f.GetElement("Replen 1").GetStatsInputCount() + f.GetElement("Replen 2").GetStatsInputCount() > 0, "pods take the replenishment detour (the path exercised)");
        // a pod called for a line another pod present has served meanwhile is not used (the engine's end-to-end test allows the same 1 %)
        Check(unused <= presented / 100, $"the pods presented are used: a piece taken from each ({unused} of {presented} not)");
        Check(heldAtBay > 0 && fleet[ResultMetrics.State("HELD")] > 0.05, $"robots wait HELD under their pods at the bays ({heldAtBay} samples, HELD share {fleet[ResultMetrics.State("HELD")]:F3})");
        Check(fleet[ResultMetrics.State("CHARGING")] > 0 && fleet[ResultMetrics.Charges] > 0, "robots charge at the chargers");
        var traffic = r.Find(ResultScope.Traffic, "traffic");
        double uncertified = traffic[ResultMetrics.UncertifiedEntries], waitMax = traffic[ResultMetrics.WaitMax];
        Check(cfg.ResourceTeams.Find(t => t.Name == "Fleet").TrafficDeadlocks == TrafficDeadlocks.Avoid && traffic[ResultMetrics.Waits] > 0,
              "the fleet avoids deadlocks under traffic control, and waits for traffic (the counters below are not vacuous)");
        Check(forced <= AmrMaxForcedResolutions && forcedBeforeWarmup <= AmrMaxForcedResolutions,
              $"forced deadlock resolutions: {forced}, {forcedBeforeWarmup} before the warm-up (at most {AmrMaxForcedResolutions})");
        Check(uncertified <= AmrMaxUncertifiedEntries && uncertifiedBeforeWarmup <= AmrMaxUncertifiedEntries,
              $"uncertified traffic entries: {uncertified}, {uncertifiedBeforeWarmup} before the warm-up (at most {AmrMaxUncertifiedEntries})");
        Check(waitMax > 0 && waitMax < AmrMaxTrafficWait, $"no robot waits long for traffic: longest wait {waitMax:F1} s (under {AmrMaxTrafficWait} s)");
        // lines per presentation: each station's lines over its pod presentations after the warm-up, and the model's KPI
        // the mean of the six (the scene card's definition); the put wall picks several lines from each pod
        var per = stations.Select(s => r.Find(ResultScope.Element, s.Name)[ResultMetrics.LinesPerPresentation]).ToList();
        Check(stations.All(s => Math.Abs(r.Find(ResultScope.Element, s.Name)[ResultMetrics.LinesPerPresentation] - (double)s.PickLines / s.SourcesPresented) < 1e-12),
              "a station's lines_per_presentation is its pick lines over its pods presented");
        double perPresentation = kpi[ResultMetrics.Kpi("lines_per_presentation")];
        Check(Math.Abs(perPresentation - per.Average()) < 1e-9, $"the KPI lines_per_presentation is the stations' mean ({perPresentation:F3} = {per.Average():F3})");
        Check(per.All(v => v > 2), $"the put wall picks several lines per pod presentation at every station ({string.Join(" / ", per.Select(v => v.ToString("F2")))})");
        Check(!r.Info.Deadlocked && kpi[ResultMetrics.Stalled] == 0, "the run neither deadlocks nor stalls");
        Check(Long(r) == Long(RunModel(ReferenceModels.AmrWarehouse(ReferenceModels.AmrWarehouseGateHorizon), out _)), "the same seed gives the same run");
        var other = ReferenceModels.AmrWarehouse(ReferenceModels.AmrWarehouseGateHorizon);
        other.Seed = 2;
        Check(Long(r) != Long(RunModel(other, out _)), "another seed another");
    }

    // A Play run advances the clock frame by frame, a headless run in one call: both must run the same events in the same
    // order (events meant to be simultaneous may differ by ~1e-7 s, so a slice boundary between them would split them).
    static void TestAmrClockSlices()
    {
        var cfg = ReferenceModels.AmrWarehouse(ReferenceModels.AmrWarehouseGateHorizon);
        string Digest(HeadlessModelFactory f, SimClock clock)
        {
            var sb = new System.Text.StringBuilder(Long(RunResults.Capture(f, "amr")));
            foreach (var x in f.Executors) sb.Append(x.Name).Append(' ').Append(x.CurrentState).Append('\n');
            sb.Append("served ").Append(f.Teams["Fleet"].Served).Append(" events ").Append(clock.EventsExecuted)
              .Append(" t ").Append(clock.GetSimulationTime().ToString("R"));
            return sb.ToString();
        }
        var one = Build(cfg, out var c1);
        c1.AdvanceClock(cfg.MaxSimulationTime);
        string whole = Digest(one, c1);

        var sliced = Build(ReferenceModels.AmrWarehouse(ReferenceModels.AmrWarehouseGateHorizon), out var c2);
        int slices = 0;
        void To(double t) { c2.AdvanceClock(Math.Min(t, cfg.MaxSimulationTime)); slices++; }
        double now = 0;
        for (int i = 0; i < 200; i++) To(now += 0.37);                 // irregular small steps
        To(now = 900);                                                 // a long one, to the warm-up
        for (int i = 0; i < 60 * 120; i++) To(now += 1.0 / 60);        // two minutes of 60 fps frames
        for (double step = 7.3; now < cfg.MaxSimulationTime; step = step * 1.7 % 500 + 0.13) To(now += step);
        To(cfg.MaxSimulationTime);
        string parts = Digest(sliced, c2);
        Console.WriteLine($"  {slices} slices against one call");
        Check(parts == whole, "advancing the clock in slices (0.37 s steps, the warm-up, 1/60 s frames, irregular steps) gives the run of one call: " +
                              "the same statistics, member states and counters");

        // Driven the way Play drives it (UnitySimClock.Update / AdvancePaced / AdvanceTo): the scene's series interval
        // (300 s) makes every advance go through the series recorder; frames of uneven length; real time × 1, a pause,
        // × 20; the paced mode's slices of max(1, speed × 0.004) cut off by the frame budget (the lag dropped); and the
        // maximum speed's 900 s slices to the end.
        var played = Build(ReferenceModels.AmrWarehouse(ReferenceModels.AmrWarehouseGateHorizon), out var c3);
        var recorder = new SeriesRecorder(played, 300);
        double max = cfg.MaxSimulationTime;
        int frames = 0;
        void AdvanceTo(double t) { recorder.RunTo(Math.Min(t, max), final: false); }
        var jitter = new[] { 1.0 / 60, 1.0 / 58, 1.0 / 75, 1.0 / 30, 1.0 / 61 };
        double wall = 0, pastTime = 0, scale = 1;
        for (int i = 0; i < 1200; i++)                                 // real time: target = (Time.time − PastTime + deltaTime) × scale
        {
            double dt = jitter[i % jitter.Length];
            AdvanceTo((wall - pastTime + dt) * scale); wall += dt; frames++;
        }
        double pausedAt = c3.GetSimulationTime();
        for (int i = 0; i < 90; i++) wall += 1.0 / 60;                 // paused: frames pass, no advance
        scale = 20; pastTime = wall - pausedAt / scale;                // resumed faster: TimeScale keeps the time reached
        for (int i = 0; i < 1500; i++)
        {
            double dt = jitter[(i * 3) % jitter.Length];
            AdvanceTo((wall - pastTime + dt) * scale); wall += dt; frames++;
        }
        double paceSim = c3.GetSimulationTime(), paceWall = wall;      // paced mode (60×): slices, three per frame's budget
        scale = 60;
        while (c3.GetSimulationTime() < 3000)
        {
            wall += 1.0 / 50;
            double target = Math.Min(max, paceSim + (wall - paceWall) * scale), t = c3.GetSimulationTime();
            double slice = Math.Max(1.0, scale * 0.004);
            for (int s = 0; s < 3 && t < target; s++) { AdvanceTo(Math.Min(target, t + slice)); t = c3.GetSimulationTime(); }
            if (t < target - 1e-6) { paceWall = wall; paceSim = t; }
            frames++;
        }
        while (c3.GetSimulationTime() < max) { AdvanceTo(c3.GetSimulationTime() + 900); frames++; }   // maximum speed
        string playDriven = Digest(played, c3);
        Console.WriteLine($"  {frames} frames driven as Play drives them");
        Check(playDriven == whole, "a run driven as Play drives it (frames through the series recorder, a pause, speed changes, paced slices, " +
                                   "maximum speed) equals the headless run of one call");
    }
}
