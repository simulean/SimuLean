// Standalone tests of the storage's I/O nodes, lane scores and loads delivered straight to their lane, and of the
// picking station's source-container mode (goods-to-person: n pieces per line from a container presented at the
// station, the face turn, pile-on, the source returned once no line needs it). Models are built through the config and
// the engine handlers (the one build path); expected times are hand-computed in each test's comment.
// Run: dotnet run  (from StandaloneTests/storagepickingtests)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean;
using SimuLean.Collections;
using SimuLean.Headless;
using SimuLean.Serialization;
using SimuLean.Storage;
using SimuLean.Testing;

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

    static void Times(List<double> actual, double[] expected, string what)
    {
        Check(actual.Count == expected.Length, $"{what}: {expected.Length} times expected, got {actual.Count} ({string.Join(", ", actual)})");
        for (int i = 0; i < Math.Min(actual.Count, expected.Length); i++) Near(actual[i], expected[i], $"{what} #{i + 1}");
    }

    static int Main()
    {
        Run("Score slotting picks the expected lane (distance from the arrival point, an ABC class as a score)", TestScoreSlotting);
        Run("Score slotting reads the load at a lane's face and the distance to a named node", TestScoreTopAndNamedNode);
        Run("Score policy without its expression fails the build, naming the key", TestScoreNeedsExpression);
        Run("Warm-up resets the storage's put-away, retrieval and relocation counters", TestWarmupResetsStorageCounters);
        Run("Several I/O nodes: the load's side picks where its put-away starts and where it is delivered", TestSeveralIoNodes);
        Run("Delivered to the lane: carriers drop loads at their reserved lane and collect retrieved ones there", TestDeliverToLane);
        Run("Retrieval score: the matching load nearest the requesting point is taken, not the oldest", TestRetrievalScore);
        Run("Retrieval score for pulls of the published stock: the pod nearest the puller, not the list's oldest; ties keep the list's order", TestScoredPulls);
        Run("Same seed, same results (a storage with carriers and scores)", TestDeterminismForSeed);
        Run("Source container returned after its lines; the face turn time is counted", TestSourceReturnedAfterLines);
        Run("Pile-on: a source kept for the next order already waiting, returned after it", TestPileOn);
        Run("Face turn steps take the shorter way round", TestTurnSteps);
        Run("A face turn is readable by views (faces, steps, start, duration) and forgotten when the source goes back", TestFaceTurnReadByViews);
        Run("A full stock port sends back the sources no line needs, so the waiting line gets its source", TestMakeRoom);
        Run("Several open orders: each order leaves when its last line is picked, with exactly its pieces, not in arrival order", TestOpenOrdersLeaveWhenComplete);
        Run("Several open orders: the line is picked for the oldest order, or for the one nearest completion", TestOpenOrderRule);
        Run("Several open orders need source containers; at least one", TestOpenOrdersNeedSourceContainers);
        Run("One open order is the default", TestOneOpenOrderIsTheDefault);
        Run("Results: the storage's putaways / retrievals / occupancy and the station's picks through RunResults, after the warm-up", TestResults);
        Console.WriteLine($"\n{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    static void Run(string name, Action test)
    {
        Console.WriteLine("- " + name);
        try { test(); }
        catch (Exception ex) { failed++; Console.WriteLine("  EXCEPTION: " + ex); }
    }

    // ── config helpers ───────────────────────────────────────────────────

    static SimulationConfig New(int seed, double horizon)
        => new SimulationConfig { UseFixedSeed = true, Seed = seed, MaxSimulationTime = horizon };

    static ElementConfig El(string id, string type) => new ElementConfig(id, type, id);

    static ElementConfig Add(SimulationConfig c, ElementConfig e) { c.Elements.Add(e); return e; }

    static void Connect(SimulationConfig c, string from, string to, string kind = "General")
        => c.Connections.Add(new ConnectionConfig(from, to, kind));

    // A straight network: nodes at x along a line, consecutive nodes joined by two-way travel tracks.
    static NetworkConfig Line(params (string id, double x)[] nodes)
    {
        var n = new NetworkConfig();
        for (int i = 0; i < nodes.Length; i++)
        {
            n.Nodes.Add(NetworkNodeConfig.Of(nodes[i].id, nodes[i].x, 0, 0));
            if (i > 0)
                n.Tracks.Add(NetworkTrackConfig.Of(nodes[i - 1].id, nodes[i].id, Math.Abs(nodes[i].x - nodes[i - 1].x), true,
                                                   SimuLean.Transport.TrackType.TravelPath));
        }
        return n;
    }

    // A team of vehicles on the network (load / unload 1 each), the nearest free one first.
    static void Fleet(SimulationConfig c, string id, string home, int vehicles)
    {
        var t = new ResourceTeamConfig { Id = id, Name = id, ResourceOrder = "|distance", Travel = TravelKind.Network, Speed = 1, HomeNode = home };
        for (int i = 1; i <= vehicles; i++) t.Members.Add(new ResourceMemberConfig { Name = id + "_" + i, LoadTime = 1, UnloadTime = 1 });
        c.ResourceTeams.Add(t);
    }

    // A schedule source: one item per row at its time, of type `name`, with the row's labels ("" = none).
    static ElementConfig Schedule(string id, string name, params (double time, string labels)[] rows)
    {
        var table = new Dictionary<string, List<string>> { ["Time"] = new List<string>(), ["Name"] = new List<string>(), ["Q"] = new List<string>() };
        var parsed = rows.Select(r => (r.time, labels: (r.labels ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                                                          .Select(p => p.Split('=')).ToDictionary(p => p[0], p => p[1]))).ToList();
        foreach (var r in parsed) foreach (var k in r.labels.Keys) if (k != "type" && !table.ContainsKey(k)) table[k] = new List<string>();
        foreach (var r in parsed)
        {
            table["Time"].Add(r.time.ToString(CultureInfo.InvariantCulture));
            table["Name"].Add(r.labels.TryGetValue("type", out string type) ? type : name);
            table["Q"].Add("1");
            foreach (var k in table.Keys.Where(k => k != "Time" && k != "Name" && k != "Q").ToList())
                table[k].Add(r.labels.TryGetValue(k, out string v) ? v : "");
        }
        var e = El(id, "Source");
        e.Set("mode", "Schedule");
        e.Set("arrivalsTable", table);
        return e;
    }

    static ElementConfig Storage(string id, string location, params (string lane, double x, int cap, string node)[] lanes)
    {
        var e = El(id, "StorageSystem");
        e.SettingsAs<StorageSystemSettings>().Lanes = lanes.Select(l => StorageLaneSettings.Of(l.lane, l.x, 0, 0, l.cap,
            AccessDiscipline.Direct, SkuConstraint.Mixed, l.node)).ToList();
        e.Set("locationPolicy", "FirstAvailable");
        if (location != null) e.Set("location", location);
        return e;
    }

    static (HeadlessModelFactory f, SimClock clock, Dictionary<string, List<double>> times, Dictionary<string, List<Item>> items)
        Build(SimulationConfig c, params string[] watch)
    {
        var clock = new SimClock(c.Seed);
        var f = new HeadlessModelFactory(clock);
        f.BuildModel(c);
        var times = new Dictionary<string, List<double>>();
        var items = new Dictionary<string, List<Item>>();
        foreach (string w in watch)
        {
            var list = new List<double>(); times[w] = list;
            var its = new List<Item>(); items[w] = its;
            f.GetElement(w).ItemEntered += (e, it) => { list.Add(clock.GetSimulationTime()); its.Add(it); };
        }
        f.StartModel();
        return (f, clock, times, items);
    }

    static string LabelOf(StorageLane lane, int i, string label) => lane.Count > i ? lane.Contents[i].Item.GetLabelText(label) : null;

    // ── storage ──────────────────────────────────────────────────────────

    // Network io(0) n1(10) n2(20) n3(30) n4(40); lanes declared far to near (L4 first), one load each; instant put-away.
    // Score = class A nearest the arrival point (the storage's location io), the others furthest:
    //   A@0 → L1 (10), C@1 → L4 (40), A@2 → L2 (20). FirstAvailable would have put the first load in L4.
    static void TestScoreSlotting()
    {
        var c = New(1, 100);
        c.Network = Line(("io", 0), ("n1", 10), ("n2", 20), ("n3", 30), ("n4", 40));
        var wh = Add(c, Storage("wh", "io", ("L4", 40, 1, "n4"), ("L3", 30, 1, "n3"), ("L2", 20, 1, "n2"), ("L1", 10, 1, "n1")));
        wh.Set("locationPolicy", "Score");
        wh.Set("placementScore", "item.class == 'A' ? -lane.distance : lane.distance");
        Add(c, Schedule("in", "Load", (0, "class=A"), (1, "class=C"), (2, "class=A")));
        Connect(c, "in", "wh");
        var (f, clock, _, _) = Build(c);
        clock.AdvanceClock(100);
        var s = (StorageSystem)f.GetElement("wh");
        Check(s.GetLane("L1").Count == 1 && LabelOf(s.GetLane("L1"), 0, "class") == "A", "first A nearest (L1)");
        Check(s.GetLane("L4").Count == 1 && LabelOf(s.GetLane("L4"), 0, "class") == "C", "the C load furthest (L4)");
        Check(s.GetLane("L2").Count == 1 && LabelOf(s.GetLane("L2"), 0, "class") == "A", "second A next nearest (L2)");
        Check(s.GetLane("L3").Count == 0, "L3 empty");
        Check(s.TotalPutaways == 3, $"three put-aways (got {s.TotalPutaways})");
    }

    // Lanes L1 (n1), L2 (n2) of two loads: score (top.sku == item.sku ? 100 : 0) - lane.count — A@0 → L1 (tie, first),
    // B@1 → L2 (L1 scores -1), A@2 → L1 (99). A second storage scores -lane['to:far'] (far at 60): its load goes to L2.
    static void TestScoreTopAndNamedNode()
    {
        var c = New(1, 100);
        c.Network = Line(("io", 0), ("n1", 10), ("n2", 20), ("far", 60));
        var wh = Add(c, Storage("wh", "io", ("L1", 10, 2, "n1"), ("L2", 20, 2, "n2")));
        wh.Set("locationPolicy", "Score");
        wh.Set("placementScore", "(top.sku == item.sku ? 100 : 0) - lane.count");
        Add(c, Schedule("in", "Load", (0, "sku=A"), (1, "sku=B"), (2, "sku=A")));
        Connect(c, "in", "wh");
        var near = Add(c, Storage("near", "io", ("L1", 10, 2, "n1"), ("L2", 20, 2, "n2")));
        near.Set("locationPolicy", "Score");
        near.Set("placementScore", "-lane['to:far']");
        Add(c, Schedule("in2", "Load", (0, "sku=A")));
        Connect(c, "in2", "near");
        var (f, clock, _, _) = Build(c);
        clock.AdvanceClock(100);
        var s = (StorageSystem)f.GetElement("wh");
        Check(s.GetLane("L1").Count == 2 && LabelOf(s.GetLane("L1"), 0, "sku") == "A" && LabelOf(s.GetLane("L1"), 1, "sku") == "A",
              "both A loads in L1 (the second by the load at its face)");
        Check(s.GetLane("L2").Count == 1 && LabelOf(s.GetLane("L2"), 0, "sku") == "B", "B in L2");
        var n = (StorageSystem)f.GetElement("near");
        Check(n.GetLane("L2").Count == 1, "the load nearest the named node 'far' goes to L2");
    }

    static void TestScoreNeedsExpression()
    {
        var c = New(1, 10);
        var wh = Add(c, Storage("wh", null, ("L1", 0, 1, null)));
        wh.Set("locationPolicy", "Score");
        string message = null;
        try { new HeadlessModelFactory(new SimClock(1)).BuildModel(c); } catch (FormatException e) { message = e.Message; }
        Check(message != null && message.Contains("placementScore"), "refused, naming placementScore: " + message);
        wh.Set("placementScore", "lane.nosuchroot +");
        message = null;
        try { new HeadlessModelFactory(new SimClock(1)).BuildModel(c); } catch (FormatException e) { message = e.Message; }
        Check(message != null, "a malformed score fails the build");
        wh.Set("placementScore", "out.free");
        message = null;
        try { new HeadlessModelFactory(new SimClock(1)).BuildModel(c); } catch (FormatException e) { message = e.Message; }
        Check(message != null && message.Contains("out"), "a root the storage score does not serve is refused: " + message);
    }

    // Arrivals at 0, 10, 20; warm-up 15; a programmatic retrieval at 5: after the warm-up only the put-away at 20 counts.
    static void TestWarmupResetsStorageCounters()
    {
        var c = New(1, 100);
        c.WarmupTime = 15;
        Add(c, Storage("wh", null, ("L1", 0, 5, null)));
        Add(c, Schedule("in", "Load", (0, ""), (10, ""), (20, "")));
        Connect(c, "in", "wh");
        var (f, clock, _, _) = Build(c);
        var s = (StorageSystem)f.GetElement("wh");
        clock.AdvanceClock(5);
        Check(s.RequestRetrieval(null, null), "retrieval at 5");
        Check(s.TotalRetrievals == 1 && s.TotalPutaways == 1, $"before the warm-up: 1 put-away, 1 retrieval (got {s.TotalPutaways}, {s.TotalRetrievals})");
        clock.AdvanceClock(100);
        Check(s.TotalPutaways == 1, $"one put-away after the warm-up (got {s.TotalPutaways})");
        Check(s.TotalRetrievals == 0 && s.TotalRelocations == 0, "retrievals and relocations restarted");
    }

    // Network south(0) n1(10) n2(20) north(30); forklift at south (speed 1, load / unload 1); I/O nodes south (S), north (N).
    //   A (side N) @0: south→north 30, load 31, north→n1 51, unload 52 (placed in L1).
    //   B (side S) @100: n1→south 110, load 111, south→n2 131, unload 132 (L2).
    //   Retrieval of A @200, delivered to its I/O node (north): n2→n1 210, load 211, n1→north 231, unload 232.
    static void TestSeveralIoNodes()
    {
        var c = New(1, 400);
        c.Network = Line(("south", 0), ("n1", 10), ("n2", 20), ("north", 30));
        Fleet(c, "fork", "south", 1);
        var wh = Add(c, Storage("wh", "south", ("L1", 10, 1, "n1"), ("L2", 20, 1, "n2")));
        wh.Set("transportBy.team", "fork");
        wh.Set("putAwayByTransport", true);
        wh.SettingsAs<StorageSystemSettings>().IoNodes = new List<StorageIoNodeSettings>
            { StorageIoNodeSettings.Of("south", "S"), StorageIoNodeSettings.Of("north", "N") };
        Add(c, Schedule("in", "B", (0, "type=A side=N"), (100, "side=S")));
        Connect(c, "in", "wh");
        var (f, clock, _, _) = Build(c);
        var s = (StorageSystem)f.GetElement("wh");
        Check(s.IoNodes.Count == 2 && s.IoNodeFor(null) == "south", "two I/O nodes; a load without a side uses the first");
        clock.AdvanceClock(200);
        var a = s.StoredItems.FirstOrDefault(r => r.Item.Name == "A");
        var b = s.StoredItems.FirstOrDefault(r => r.Item.Name == "B");
        Check(a != null && a.LaneId == "L1", "A in L1");
        Check(b != null && b.LaneId == "L2", "B in L2");
        if (a != null) Near(a.StoredTime, 52, "A placed (put-away from the north I/O node)");
        if (b != null) Near(b.StoredTime, 132, "B placed (put-away from the south I/O node)");
        double got = -1;
        Check(s.RequestRetrieval(ListQuery.All.Where("sku", ListOp.Equal, "A"), it => got = clock.GetSimulationTime()), "retrieval of A");
        clock.AdvanceClock(400);
        Near(got, 232, "A delivered at its own I/O node (north)");
    }

    // Network dock(0) io(5) n1(10) n2(20) n3(30); two AMRs at dock (speed 1, load / unload 1, nearest first). Loads come from
    // dock carried by the AMRs, straight to the lane with the highest x; the storage's output (a sink at dock) is carried too.
    //   #1 @0: load 1, dock→n3 31, unload 32 → L3 (without deliverToLane it would stop at io).
    //   #2 @50: the AMR at dock, load 51, L3 taken → n2 71, unload 72 → L2.
    //   Retrieval @150 (the oldest: #1 in L3) collected in its lane: the AMR at n3 loads 151, n3→dock 181, unload 182.
    static SimulationConfig DeliverToLaneModel(int seed, double horizon, ElementConfig source)
    {
        var c = New(seed, horizon);
        c.Network = Line(("dock", 0), ("io", 5), ("n1", 10), ("n2", 20), ("n3", 30));
        Fleet(c, "amr", "dock", 2);
        var src = Add(c, source);
        src.Set("location", "dock");
        src.Set("transportBy.team", "amr");
        var wh = Add(c, Storage("wh", "io", ("L1", 10, 1, "n1"), ("L2", 20, 1, "n2"), ("L3", 30, 1, "n3")));
        wh.Set("deliverToLane", true);
        wh.Set("transportBy.team", "amr");
        wh.Set("locationPolicy", "Score");
        wh.Set("placementScore", "lane.x");
        var sink = Add(c, El("out", "Sink"));
        sink.Set("location", "dock");
        Connect(c, "in", "wh");
        Connect(c, "wh", "out");
        return c;
    }

    static void TestDeliverToLane()
    {
        var c = DeliverToLaneModel(1, 400, Schedule("in", "A", (0, ""), (50, "")));
        var (f, clock, t, _) = Build(c, "out");
        var s = (StorageSystem)f.GetElement("wh");
        Check(s.DeliverToLane, "deliverToLane built");
        clock.AdvanceClock(150);
        var first = s.GetLane("L3").Count == 1 ? s.GetLane("L3").Contents[0] : null;
        var second = s.GetLane("L2").Count == 1 ? s.GetLane("L2").Contents[0] : null;
        Check(first != null && second != null, "loads in L3 and L2");
        if (first != null) Near(first.StoredTime, 32, "#1 placed when its carrier unloaded at n3");
        if (second != null) Near(second.StoredTime, 72, "#2 placed in the next lane (L3 reserved, then taken)");
        Check(s.RequestRetrieval(ListQuery.All.Where("sku", ListOp.Equal, "A"), null), "retrieval of the oldest");
        Check(s.GetLane("L3").FreeCapacity == 0, "its place is kept while it waits in the lane for its carrier");
        clock.AdvanceClock(400);
        Times(t["out"], new[] { 182.0 }, "collected in its lane, carried to the sink");
        Check(s.GetLane("L3").FreeCapacity == 1, "the lane is free once the carrier took the load");
        Check(s.TotalRetrievals == 1 && s.TotalPutaways == 2, $"two put-aways, one retrieval (got {s.TotalPutaways}, {s.TotalRetrievals})");
    }

    // Network io(0) n1(10) n2(20) n3(30); A@0 → L1, A@1 → L2, B@2 → L3 (first available). A retrieval of an A delivered at
    // n3 with retrievalScore -lane.distance takes the A of L2 (10 from n3; the older one in L1 is 20 away); the next, delivered
    // at the storage's location, takes the one left.
    static void TestRetrievalScore()
    {
        var c = New(1, 100);
        c.Network = Line(("io", 0), ("n1", 10), ("n2", 20), ("n3", 30));
        var wh = Add(c, Storage("wh", "io", ("L1", 10, 1, "n1"), ("L2", 20, 1, "n2"), ("L3", 30, 1, "n3")));
        wh.Set("retrievalScore", "-lane.distance");
        Add(c, Schedule("in", "A", (0, ""), (1, ""), (2, "type=B")));
        Connect(c, "in", "wh");
        var (f, clock, _, _) = Build(c);
        clock.AdvanceClock(10);
        var s = (StorageSystem)f.GetElement("wh");
        Item inL1 = s.GetLane("L1").Contents[0].Item, inL2 = s.GetLane("L2").Contents[0].Item;
        Item got = null;
        Check(s.RequestRetrieval(ListQuery.All.Where("sku", ListOp.Equal, "A"), it => got = it, "n3"), "retrieval delivered at n3");
        Check(got == inL2, "the A nearest n3 (L2), not the oldest");
        Check(s.RequestRetrieval(ListQuery.All.Where("sku", ListOp.Equal, "A"), it => got = it), "second retrieval");
        Check(got == inL1, "then the one left (L1)");
        Check(!s.RequestRetrieval(ListQuery.All.Where("sku", ListOp.Equal, "A"), null), "no A left");
    }

    // Network io(0) n1(10) n2(20) n3(30) st(40); three loads (prio 1, 3, 2) at 0, 1, 2 → L1, L2, L3 (first available, no
    // team: moves at once). The storage publishes to the list `stock`; a queue at st (capacity 1) also fed two blockers P
    // at 0 sends to a station (5): it is full until 5, then pulls from the full stock. The first load it pulls is returned.
    static Item ScoredPullTakes(bool scorePulls, string score, string listOrder = null, bool withScore = true)
    {
        var c = New(1, 20);
        c.Network = Line(("io", 0), ("n1", 10), ("n2", 20), ("n3", 30), ("st", 40));
        var wh = Add(c, Storage("wh", "io", ("L1", 10, 1, "n1"), ("L2", 20, 1, "n2"), ("L3", 30, 1, "n3")));
        if (withScore) wh.Set("retrievalScore", score);
        wh.Set("scorePulls", scorePulls);
        Add(c, Schedule("in", "A", (0, "prio=1"), (1, "prio=3"), (2, "prio=2")));
        Add(c, Schedule("pre", "P", (0, ""), (0, "")));
        var q = Add(c, El("q", "Queue"));
        q.Set("capacity", 1);
        q.Set("location", "st");
        var station = Add(c, El("busy", "MultiServer"));
        station.Set("capacity", 1);
        station.Set("delayStrategy.strategyType", "Constant");
        station.Set("delayStrategy.constantValue", 5.0);
        Add(c, El("sink", "Sink"));
        Connect(c, "in", "wh"); Connect(c, "pre", "q"); Connect(c, "q", "busy"); Connect(c, "busy", "sink");
        c.Lists.Add(new ListConfig { Id = "stock", Name = "stock", DefaultOrderBy = listOrder ?? "", DefaultDescending = listOrder != null });
        // the pull first: a puller wired before the storage's push still gets the score
        c.Connections.Add(new ConnectionConfig("stock", "q", "PullFromList") { Query = "" });
        Connect(c, "wh", "stock", "PushToList");
        var (f, clock, _, items) = Build(c, "q");
        clock.AdvanceClock(20);
        return items["q"].FirstOrDefault(i => i.Name == "A");
    }

    static void TestScoredPulls()
    {
        Item fifo = ScoredPullTakes(false, "-lane.distance");
        Item near = ScoredPullTakes(true, "-lane.distance");
        Item tie = ScoredPullTakes(true, "0", "prio");
        Check(fifo != null && fifo.GetLabelOrDefault("prio", 0) == 1, $"off: the list's order (the oldest, prio 1) ({fifo?.GetLabelOrDefault("prio", 0)})");
        Check(near != null && near.GetLabelOrDefault("prio", 0) == 2, $"scorePulls: the load nearest the puller (L3, prio 2) ({near?.GetLabelOrDefault("prio", 0)})");
        Check(tie != null && tie.GetLabelOrDefault("prio", 0) == 3, $"equal scores: the list's default order (prio desc → 3) ({tie?.GetLabelOrDefault("prio", 0)})");
        string message = null;
        try { ScoredPullTakes(true, null, null, false); } catch (FormatException e) { message = e.Message; }
        Check(message != null && message.Contains("retrievalScore"), "scorePulls without a retrievalScore fails the build, naming it: " + message);
    }

    static void TestDeterminismForSeed()
    {
        string RunOnce()
        {
            var src = El("in", "Source");
            src.Set("mode", "InterArrival");
            src.Set("interArrivalDistribution.strategyType", "Exponential");
            src.Set("interArrivalDistribution.exponentialRate", 1.0 / 20);
            var c = DeliverToLaneModel(77, 2000, src);
            c.Elements.Find(e => e.Id == "wh").Set("retrievalScore", "-lane.distance");
            c.Elements.Find(e => e.Id == "wh").Set("releaseAfterDwell", true);
            c.Elements.Find(e => e.Id == "wh").Set("minimumDwellTime", 60.0);
            var r = ReferenceModelRunner.Run("deliver_to_lane", c);
            return string.Join(";", r.Stats.SelectMany(kv => kv.Value.Select(m => kv.Key + "." + m.Key + "=" + m.Value.ToString("R", CultureInfo.InvariantCulture))));
        }
        string a = RunOnce(), b = RunOnce();
        Check(a == b, "two runs with seed 77 give the same statistics");
        Check(a.Contains("out.input="), "the model ran (its sink has statistics)");
    }

    // The delivered-to-lane model: two put-aways, one retrieval; occupancy = content_avg / 3 lanes. The pile-on picking
    // model with a warm-up of 12: the first order's line (1–10) is before it, the second's (16–25) after: 1 line, 1 piece,
    // no source presented after the warm-up. A station without source containers reports none of them; the storage's
    // counters are kept out of the reference baselines.
    static void TestResults()
    {
        var c = DeliverToLaneModel(1, 400, Schedule("in", "A", (0, ""), (50, "")));
        var (f, clock, _, _) = Build(c);
        var s = (StorageSystem)f.GetElement("wh");
        clock.AdvanceClock(150);
        s.RequestRetrieval(null, null);
        clock.AdvanceClock(400);
        var r = SimuLean.Results.RunResults.Capture(f);
        var wh = r.Find(SimuLean.Results.ResultScope.Element, "wh");
        Near(wh[SimuLean.Results.ResultMetrics.Putaways], 2, "putaways");
        Near(wh[SimuLean.Results.ResultMetrics.Retrievals], 1, "retrievals");
        Near(wh[SimuLean.Results.ResultMetrics.Relocations], 0, "relocations");
        Near(wh[SimuLean.Results.ResultMetrics.Occupancy], wh[SimuLean.Results.ResultMetrics.ContentAvg] / 3, "occupancy = content_avg / capacity");
        Check(wh[SimuLean.Results.ResultMetrics.Occupancy] > 0, "occupancy above 0");
        foreach (string m in SimuLean.Results.ResultMetrics.StorageCounters)
            Check(!ReferenceModelRunner.InBaseline(SimuLean.Results.ResultScope.Element, m), m + " kept out of the baselines");

        var p = PickModel(1, new[] { (0.0, "stock_A=10 face=1") }, new[] { (1.0, "pick_A=2"), (2.0, "pick_A=1") });
        p.WarmupTime = 12;
        var (pf, pclock, _, _) = Build(p);
        pclock.AdvanceClock(500);
        var ps = SimuLean.Results.RunResults.Capture(pf).Find(SimuLean.Results.ResultScope.Element, "ps");
        Near(ps[SimuLean.Results.ResultMetrics.PickLines], 1, "pick_lines after the warm-up");
        Near(ps[SimuLean.Results.ResultMetrics.Picks], 1, "picks after the warm-up");
        Near(ps[SimuLean.Results.ResultMetrics.SourceContainers], 0, "source_containers after the warm-up");
        Near(ps[SimuLean.Results.ResultMetrics.FaceTurns], 0, "face_turns");
        Near(ps[SimuLean.Results.ResultMetrics.LinesPerPresentation], 0, "lines_per_presentation is 0 with no presentation after the warm-up");

        var plain = PickModel(1, new[] { (0.0, "stock_A=10") }, new[] { (1.0, "pick_A=1") });
        plain.Elements.Find(e => e.Id == "ps").Set("sourceContainers", false);
        var (qf, qclock, _, _) = Build(plain);
        qclock.AdvanceClock(50);
        var q = SimuLean.Results.RunResults.Capture(qf).Find(SimuLean.Results.ResultScope.Element, "ps");
        Check(!q.TryGet(SimuLean.Results.ResultMetrics.Picks, out _), "a station picking stock items reports no source-container counters");
    }

    // ── picking from source containers ───────────────────────────────────

    // A picking station in source-container mode: pods (Schedule) → its stock port (capacity `stock`); orders (Schedule) → a
    // queue → the station → done; its returns → back. Turn 1 + 2 per step, 9 per line, 6 to close an order.
    static SimulationConfig PickModel(int stock, (double, string)[] pods, (double, string)[] orders)
    {
        var c = New(1, 500);
        Add(c, Schedule("pods", "Pod", pods));
        Add(c, Schedule("orders", "Order", orders));
        var q = Add(c, El("oq", "Queue"));
        q.Set("capacity", 10);
        var ps = Add(c, El("ps", "PickingStation"));
        ps.Set("sourceContainers", true);
        ps.Set("stockCapacity", stock);
        ps.Set("faceTurnTime", 2.0);
        ps.Set("faceTurnBaseTime", 1.0);
        ps.Set("lineTime.strategyType", "Constant");
        ps.Set("lineTime.constantValue", 9.0);
        ps.Set("delayStrategy.strategyType", "Constant");
        ps.Set("delayStrategy.constantValue", 6.0);
        Add(c, El("done", "Sink"));
        Add(c, El("back", "Sink"));
        Connect(c, "pods", "ps", "StockInput");
        Connect(c, "orders", "oq");
        Connect(c, "oq", "ps");
        Connect(c, "ps", "done");
        Connect(c, "ps", "back", "ReturnsOutput");
        return c;
    }

    // Pod P1 @0 (A 10, B 5, presenting face 1); order @1: 2 A from face 3, 1 B. Line A: turn 1 + 2 × 2 = 5, pick 9; line B:
    // 9 → all picked at 24; closed at 30 (leaves), and P1 goes back at 30 (no next order).
    static void TestSourceReturnedAfterLines()
    {
        var c = PickModel(1, new[] { (0.0, "stock_A=10 stock_B=5 face=1") }, new[] { (1.0, "pick_A=2 pick_B=1 face_A=3") });
        var (f, clock, t, items) = Build(c, "done", "back");
        clock.AdvanceClock(500);
        var ps = (PickingStation)f.GetElement("ps");
        Times(t["done"], new[] { 30.0 }, "the order leaves after its lines, the turn and its close");
        Times(t["back"], new[] { 30.0 }, "the source goes back once no line needs it");
        if (items["back"].Count == 1)
        {
            var pod = items["back"][0];
            Near(pod.GetLabelOrDefault("stock_A", -1), 8, "A left on the source");
            Near(pod.GetLabelOrDefault("stock_B", -1), 4, "B left on the source");
            Check(pod.GetLabelText("face") == "3", "the source presents face 3 after the turn: " + pod.GetLabelText("face"));
        }
        if (items["done"].Count == 1)
        {
            var subs = items["done"][0].GetSubItems() ?? new List<Item>();
            Check(subs.Count(p => p.Name == "A") == 2 && subs.Count(p => p.Name == "B") == 1, $"2 A and 1 B in the order container (got {subs.Count})");
        }
        Check(ps.Picks == 3 && ps.PickLines == 2 && ps.SourcesPresented == 1 && ps.FaceTurns == 1,
              $"picks 3, lines 2, sources 1, turns 1 (got {ps.Picks}, {ps.PickLines}, {ps.SourcesPresented}, {ps.FaceTurns})");
    }

    // P1 @0 (A 10); orders @1 (2 A) and @2 (1 A) in the queue. Order 1: line 1–10, closed 16; order 2 enters as it leaves and
    // the source stays: line 16–25, closed 31; P1 goes back at 31. One presentation, two lines.
    static void TestPileOn()
    {
        var c = PickModel(1, new[] { (0.0, "stock_A=10 face=1") }, new[] { (1.0, "pick_A=2"), (2.0, "pick_A=1") });
        var (f, clock, t, items) = Build(c, "done", "back");
        clock.AdvanceClock(500);
        var ps = (PickingStation)f.GetElement("ps");
        Times(t["done"], new[] { 16.0, 31 }, "both orders from one presentation");
        Times(t["back"], new[] { 31.0 }, "the source goes back after the second order");
        if (items["back"].Count == 1) Near(items["back"][0].GetLabelOrDefault("stock_A", -1), 7, "three A taken");
        Check(ps.SourcesPresented == 1 && ps.PickLines == 2 && ps.Picks == 3 && ps.FaceTurns == 0,
              $"one source, two lines, three pieces, no turn (got {ps.SourcesPresented}, {ps.PickLines}, {ps.Picks}, {ps.FaceTurns})");
    }

    // The same pod and order as TestSourceReturnedAfterLines: line A turns P1 from face 1 to 3 (2 steps, 1 + 2 × 2 = 5) from
    // t = 1; line B asks no face. Views read the turn; it is forgotten when the pod goes back.
    static void TestFaceTurnReadByViews()
    {
        var c = PickModel(1, new[] { (0.0, "stock_A=10 stock_B=5 face=1") }, new[] { (1.0, "pick_A=2 pick_B=1 face_A=3") });
        var (f, clock, t, items) = Build(c, "done", "back");
        var ps = (PickingStation)f.GetElement("ps");
        clock.AdvanceClock(0.5);
        Item pod = ps.GetStockPort().Stored.FirstOrDefault();
        Check(pod != null, "the pod is presented");
        if (pod == null) return;
        Check(ps.FaceTurnOf(pod) == null, "no turn before a line asks a face");
        Near(ps.PresentedAt(pod), 0, "presented at its arrival");
        clock.AdvanceClock(2);
        var turn = ps.FaceTurnOf(pod);
        Check(turn != null, "the turn of line A is readable while it runs");
        if (turn != null)
        {
            Check(turn.Source == pod && turn.From == "1" && turn.To == "3" && turn.Steps == 2,
                  $"from face 1 to 3, two steps (got {turn.From} → {turn.To}, {turn.Steps})");
            Near(turn.Start, 1, "the turn starts with the line");
            Near(turn.Duration, 5, "base 1 + 2 per step");
            Near(turn.End, 6, "its end");
        }
        clock.AdvanceClock(20);
        Check(ps.FaceTurnOf(pod) == turn, "line B asks no face: the last turn stays the visit's");
        clock.AdvanceClock(500);
        Check(ps.FaceTurnOf(pod) == null, "forgotten when the pod goes back");
        Check(double.IsNaN(ps.PresentedAt(pod)), "no longer presented");
        Check(ps.FaceTurnOf(null) == null, "none for no item");
    }

    static void TestTurnSteps()
    {
        var ps = new PickingStation("ps", new SimClock(1), null, null);
        Check(ps.TurnSteps("1", "3") == 2 && ps.TurnSteps("1", "4") == 1 && ps.TurnSteps("4", "1") == 1 && ps.TurnSteps("2", "2") == 0,
              "four faces: 1→3 two steps, 1→4 and 4→1 one, none to the same face");
        Check(ps.TurnSteps(null, "3") == 0 && ps.TurnSteps("N", "E") == 1, "from an unknown face none; faces by name one step");
        ps.Faces = 6;
        Check(ps.TurnSteps("1", "4") == 3 && ps.TurnSteps("1", "6") == 1, "six faces");
    }

    // Stock port of one: P1 (B only) @0 holds it, P2 (A) @0.5 waits upstream; the order @1 needs A: P1 goes back at 1 to make
    // room, P2 enters, line 1–10, closed 16; P2 back at 16.
    static void TestMakeRoom()
    {
        var c = PickModel(1, new[] { (0.0, "stock_B=5"), (0.5, "stock_A=5") }, new[] { (1.0, "pick_A=1") });
        var (f, clock, t, items) = Build(c, "done", "back");
        clock.AdvanceClock(500);
        Times(t["done"], new[] { 16.0 }, "the order is picked from the second source");
        Times(t["back"], new[] { 1.0, 16 }, "the unneeded source makes room, the used one goes back after the order");
        if (items["back"].Count == 2)
            Check(items["back"][0].GetLabelOrDefault("stock_B", 0) == 5 && items["back"][1].GetLabelOrDefault("stock_A", 0) == 4,
                  "first the B source (untouched), then the A source (one taken)");
    }

    // ── several open orders (a put wall) ─────────────────────────────────

    static SimulationConfig WallModel(int openOrders, string rule, (double, string)[] pods, (double, string)[] orders)
    {
        var c = PickModel(1, pods, orders);
        var ps = c.Elements.Find(e => e.Id == "ps");
        ps.Set("openOrders", openOrders);
        if (rule != null) ps.Set("openOrderRule", rule);
        return c;
    }

    // Stock port of one: P1 (A) @0 at the bay, P2 (B) waiting upstream. Orders @1: O1 (A, B), O2 (A), O3 (B); three open.
    // O1's A 1–10; O1's B has no source, O2's A does: 10–19; O2 complete → its close 19–25, leaves at 25, and P1 (no open
    // line needs it) goes back at 25; P2 enters: O1's B 25–34, close 34–40; O3's B 40–49, close 49–55; P2 back at 55.
    static void TestOpenOrdersLeaveWhenComplete()
    {
        var c = WallModel(3, null, new[] { (0.0, "stock_A=10"), (0.0, "stock_B=10") },
                          new[] { (1.0, "pick_A=1 pick_B=1 order_id=1"), (1.0, "pick_A=1 order_id=2"), (1.0, "pick_B=1 order_id=3") });
        var (f, clock, t, items) = Build(c, "done", "back");
        var ps = (PickingStation)f.GetElement("ps");
        clock.AdvanceClock(5);
        var open = ps.OpenOrderItems.ToList();
        Check(open.Count == 3 && Enumerable.Range(0, 3).All(i => ps.PutWallCell(open[i]) == i) && ps.GetFreeCapacity() == 0,
              $"three orders open on put-wall cells 0, 1, 2, no place free (got {open.Count})");
        clock.AdvanceClock(500);
        Times(t["done"], new[] { 25.0, 40, 55 }, "each order leaves when its last line is picked");
        Check(items["done"].Select(o => (int)o.GetLabelOrDefault("order_id", 0)).SequenceEqual(new[] { 2, 1, 3 }),
              "not in arrival order: " + string.Join(",", items["done"].Select(o => o.GetLabelOrDefault("order_id", 0))));
        Times(t["back"], new[] { 25.0, 55 }, "a source goes back once no open line needs it");
        foreach (var o in items["done"])
        {
            var subs = o.GetSubItems() ?? new List<Item>();
            foreach (var sku in new[] { "A", "B" })
                Check(subs.Count(p => p.Name == sku) == (int)o.GetLabelOrDefault("pick_" + sku, 0),
                      $"order {o.GetLabelOrDefault("order_id", 0)} holds exactly its {sku} pieces");
        }
        Check(ps.PickLines == 4 && ps.SourcesPresented == 2, $"four lines from two presentations (got {ps.PickLines}, {ps.SourcesPresented})");
        var r = SimuLean.Results.RunResults.Capture(f).Find(SimuLean.Results.ResultScope.Element, "ps");
        Near(r[SimuLean.Results.ResultMetrics.Output], 3, "three orders out through the one output link");
        Near(r[SimuLean.Results.ResultMetrics.LinesPerPresentation], 2, "lines_per_presentation: four lines from two presentations");
    }

    // P1 (A, B, C) @0; O1 (A, B, C) and O2 (B) @1, two open. O1's A 1–10 (O2 not in yet). Oldest first: O1's B 10–19, C 19–28,
    // close 28–34; O2's B 34–43, close 43–49. Nearest completion: O2 (one line left against two) 10–19, close 19–25; O1's B
    // 25–34, C 34–43, close 43–49.
    static void TestOpenOrderRule()
    {
        var pods = new[] { (0.0, "stock_A=10 stock_B=10 stock_C=10") };
        var orders = new[] { (1.0, "pick_A=1 pick_B=1 pick_C=1"), (1.0, "pick_B=1") };
        var (f1, c1, t1, _) = Build(WallModel(2, null, pods, orders), "done");
        c1.AdvanceClock(500);
        Times(t1["done"], new[] { 34.0, 49 }, "oldest order first (the default)");
        var (f2, c2, t2, _) = Build(WallModel(2, "NearestCompletion", pods, orders), "done");
        c2.AdvanceClock(500);
        Times(t2["done"], new[] { 25.0, 49 }, "nearest completion: the one-line order first");
    }

    static void TestOpenOrdersNeedSourceContainers()
    {
        var c = WallModel(4, null, new[] { (0.0, "stock_A=10") }, new[] { (1.0, "pick_A=1") });
        c.Elements.Find(e => e.Id == "ps").Set("sourceContainers", false);
        string message = null;
        try { new HeadlessModelFactory(new SimClock(1)).BuildModel(c); } catch (FormatException e) { message = e.Message; }
        Check(message != null && message.Contains("openOrders") && message.Contains("sourceContainers"),
              "several open orders without source containers fail the build, naming the keys: " + message);
        var zero = WallModel(0, null, new[] { (0.0, "stock_A=10") }, new[] { (1.0, "pick_A=1") });
        message = null;
        try { new HeadlessModelFactory(new SimClock(1)).BuildModel(zero); } catch (FormatException e) { message = e.Message; }
        Check(message != null && message.Contains("openOrders"), "openOrders 0 fails the build: " + message);
    }

    // openOrders 1 written out is the default: the pile-on model gives the same times
    static void TestOneOpenOrderIsTheDefault()
    {
        var pods = new[] { (0.0, "stock_A=10 face=1") };
        var orders = new[] { (1.0, "pick_A=2"), (2.0, "pick_A=1") };
        var (_, c1, t1, _) = Build(PickModel(1, pods, orders), "done", "back");
        c1.AdvanceClock(500);
        var (_, c2, t2, _) = Build(WallModel(1, "NearestCompletion", pods, orders), "done", "back");
        c2.AdvanceClock(500);
        Check(t1["done"].SequenceEqual(t2["done"]) && t1["back"].SequenceEqual(t2["back"]),
              "openOrders 1 (any rule) behaves as the default");
    }
}
