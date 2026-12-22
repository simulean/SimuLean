// Standalone tests of the storage's I/O nodes, lane scores, loads delivered straight to their lane and its stock at time 0
// from a data table (contentsFrom), and of the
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
        Run("Returns to several destinations: one link to them all, routed by the station's returnsStrategy (the first that can take it by default)", TestReturnsRoutedByTheStation);
        Run("Pile-on: a source kept for the next order already waiting, returned after it", TestPileOn);
        Run("Face turn steps take the shorter way round", TestTurnSteps);
        Run("A face turn is readable by views (faces, steps, start, duration) and forgotten when the source goes back", TestFaceTurnReadByViews);
        Run("A full stock port sends back the sources no line needs, so the waiting line gets its source", TestMakeRoom);
        Run("Several open orders: each order leaves when its last line is picked, with exactly its pieces, not in arrival order", TestOpenOrdersLeaveWhenComplete);
        Run("Several open orders: the line is picked for the oldest order, or for the one nearest completion", TestOpenOrderRule);
        Run("Several open orders need source containers; at least one", TestOpenOrdersNeedSourceContainers);
        Run("One open order is the default", TestOneOpenOrderIsTheDefault);
        Run("A replenisher observing a picking station counts each piece picked of its SKUs as a stock unit consumed and orders at its reorder point", TestPicksAreReplenisherConsumption);
        Run("Cell label: each open order goes on the cell its label names; an order whose cell is taken waits although a place is free", TestCellLabelPutsOrdersOnTheirCells);
        Run("Cell label with swaps that reserve their exit: a swap starts only when its cell is free; the output is routed by the label", TestCellLabelWithReservingSwaps);
        Run("Hold cell until: a complete order keeps its cell and counts as open until it leaves the queue downstream; the next order waits for that cell", TestCompleteOrderKeepsItsCellUntilItLeavesDownstream);
        Run("Hold cell until needs a put wall and an element its output connects to",TestHoldCellUntilNeedsAWallAndAnElement);
        Run("Line resources with a dedicated operator: the station's times, output and utilisation are those of the run without them; the operator's utilisation is the station's processing share", TestLineResourcesDedicatedOperator);
        Run("Line resources off (the default): the process resources work only the order's own process", TestLineResourcesOffByDefault);
        Run("Line resources: a line waits for an operator busy elsewhere (the station WAITING_FOR_RESOURCE meanwhile)", TestLineWaitsForItsOperator);
        Run("Line resources need source containers and process resources that come back after each line", TestLineResourcesNeedAProcessUse);
        Run("Sub-item stock: a source's pieces of a SKU count as its stock and move whole into the order, the rest from the label", TestSubItemStock);
        Run("Results: the storage's putaways / retrievals / occupancy and the station's picks through RunResults, after the warm-up", TestResults);
        Run("Storage starts with the table's items in their slots: lane, stacking order, type and labels", TestContentsInTheirSlots);
        Run("Initial content counts in the content and input statistics from time 0, not as put-aways", TestContentsCountInStatistics);
        Run("A retrieval digs through an initial stack: the load above is relocated, the target leaves through the output", TestContentsRetrievedThroughStack);
        Run("Every run starts again with the table's stock", TestContentsEveryRun);
        Run("A table that does not fit the storage fails the build naming the rows (unknown lane, position past the places, over capacity, duplicate position, mixed single-SKU lane)", TestContentsThatDoNotFit);
        Run("Malformed contents tables fail the build naming the table and the column (no lane column, a bad position, an unknown table)", TestContentsMalformedTable);
        Run("Expressions may read the labels the contents table writes", TestContentsLabelsKnownToExpressions);
        Run("A contents table's label records column gives each load its own labels (a stock per SKU in one column)", TestContentsLabelRecords);
        Run("The data-source report lists the storage as a reader of its contents table, with its lane column", TestContentsInDataSourceReport);
        Run("A study varies a storage's contents with files as levels; a level naming a model table selects it; the key is decided (File), not a catalog parameter", TestContentsVariedByFile);
        Run("A config whose contentsFrom names a file and no data table reads the file at build", TestContentsFromFileAtBuild);
        Run("Decanting: a case's units become the tote's stock label when the process ends, and a picking station picks from that tote", TestDecantedStockPicked);
        Run("Decanting adds each component's units to the stock the main item holds; SKU and units labels and the prefix are configurable; no SKU label = the type, no units label = 1, no units = nothing added", TestDecantedStockAddsByLabels);
        Run("Decanting with empty label names keeps the defaults (sku, units, stock_)", TestDecantedStockEmptyNamesKeepDefaults);
        Run("Decanting is off by default: the main item gets no stock label", TestDecantedStockOffByDefault);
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

    // ── initial contents (contentsFrom) ──────────────────────────────────

    static DataTableConfig Table(string name, params (string column, string[] cells)[] cols)
    {
        var t = new DataTableConfig { Name = name, Columns = new Dictionary<string, List<string>>() };
        foreach (var (column, cells) in cols) t.Columns[column] = new List<string>(cells);
        return t;
    }

    // A ship-like storage: two Lifo stacks of 3 (B1R1, B1R2) and a Fifo lane F of 2; the bay plan lists rows out of order
    // (the tier is the position), with labels id, weight and pod.
    static SimulationConfig ContentsModel(params string[] extraLanes)
    {
        var c = New(1, 100);
        var wh = Add(c, El("ship", "StorageSystem"));
        var lanes = new List<StorageLaneSettings>
        {
            StorageLaneSettings.Of("B1R1", 0, 0, 0, 3, AccessDiscipline.Lifo),
            StorageLaneSettings.Of("B1R2", 1, 0, 0, 3, AccessDiscipline.Lifo),
            StorageLaneSettings.Of("F", 2, 0, 0, 2, AccessDiscipline.Fifo),
        };
        wh.SettingsAs<StorageSystemSettings>().Lanes = lanes;
        wh.Set("contentsFrom", "bayplan");
        c.Tables.Add(Table("bayplan",
            ("lane", new[] { "B1R1", "B1R2", "B1R1", "F", "F" }),
            ("position", new[] { "2", "1", "1", "1", "2" }),
            ("type", new[] { "C40", "C20", "C20", "C20", "" }),
            ("id", new[] { "X2", "X3", "X1", "F1", "F2" }),
            ("weight", new[] { "12.5", "20", "8", "", "3" }),
            ("pod", new[] { "VLC", "ALG", "VLC", "VLC", "VLC" })));
        return c;
    }

    // B1R1: X1 (tier 1) stored first, X2 (tier 2) on top — the face (index 0) of a Lifo lane is X2. F (Fifo): F1 at the
    // retrieval face. Types from the type column (an empty cell: "Item"), labels from the others (weight a number, an empty
    // cell sets none); the lane, position and type columns are not labels.
    static void TestContentsInTheirSlots()
    {
        var (f, clock, _, _) = Build(ContentsModel());
        var s = (StorageSystem)f.GetElement("ship");
        var b11 = s.GetLane("B1R1");
        Check(b11.Count == 2, $"B1R1 holds 2 (got {b11.Count})");
        Check(LabelOf(b11, 0, "id") == "X2" && LabelOf(b11, 1, "id") == "X1", "tier 2 at the face of the stack, tier 1 below it");
        Check(b11.Contents[0].Item.Name == "C40" && b11.Contents[1].Item.Name == "C20", "item types from the type column");
        Near(b11.Contents[0].Item.GetLabelOrDefault("weight", -1), 12.5, "a numeric label");
        Check(b11.Contents[0].Item.GetLabelText("pod") == "VLC", "a text label");
        Check(!b11.Contents[0].Item.HasLabel("lane") && !b11.Contents[0].Item.HasLabel("position") && !b11.Contents[0].Item.HasLabel("type"),
              "the lane, position and type columns are not labels");
        var b12 = s.GetLane("B1R2");
        Check(b12.Count == 1 && LabelOf(b12, 0, "id") == "X3", "B1R2 holds X3");
        var fl = s.GetLane("F");
        Check(fl.Count == 2 && LabelOf(fl, 0, "id") == "F1" && LabelOf(fl, 1, "id") == "F2", "Fifo lane: position 1 at the retrieval face");
        Check(fl.Contents[1].Item.Name == StorageContents.DefaultType, "an empty type cell gives the default type");
        Check(!fl.Contents[0].Item.HasLabel("weight"), "an empty cell sets no label");
        Check(s.GetQueueLength() == 5 && s.StoredItems.Count == 5, "five loads stored at time 0");
        Check(clock.GetSimulationTime() == 0, "stored at the start, before any event");
        var ids = s.StoredItems.Select(r => r.Item.GetId()).ToList();
        Check(ids.Distinct().Count() == 5, "each initial load has its own id");
    }

    // Nothing comes or goes for 100: the content statistic is 5 throughout (time-weighted average 5, occupancy 5 / 8 places);
    // input counts the five loads (they enter through a link), put-aways count none (they were not put away in the run).
    static void TestContentsCountInStatistics()
    {
        var (f, clock, _, _) = Build(ContentsModel());
        var s = (StorageSystem)f.GetElement("ship");
        Check(s.GetStatsContentCurrent() == 5, $"content statistic 5 at time 0 (got {s.GetStatsContentCurrent()})");
        clock.AdvanceClock(100);
        var r = SimuLean.Results.RunResults.Capture(f).Find(SimuLean.Results.ResultScope.Element, "ship");
        Near(r[SimuLean.Results.ResultMetrics.ContentAvg], 5, "content_avg");
        Near(r[SimuLean.Results.ResultMetrics.ContentMax], 5, "content_max");
        Near(r[SimuLean.Results.ResultMetrics.Input], 5, "input");
        Near(r[SimuLean.Results.ResultMetrics.Putaways], 0, "putaways");
        Near(r[SimuLean.Results.ResultMetrics.Occupancy], 5.0 / 8, "occupancy");
    }

    // Retrieve X1 (tier 1 of B1R1, under X2) at time 10 with instantaneous moves: X2 is relocated (1 relocation), X1 leaves
    // through the output to the sink: output 1, content 4 after.
    static void TestContentsRetrievedThroughStack()
    {
        var c = ContentsModel();
        Add(c, El("out", "Sink"));
        Connect(c, "ship", "out");
        var (f, clock, _, items) = Build(c, "out");
        var s = (StorageSystem)f.GetElement("ship");
        clock.AdvanceClock(10);
        Check(s.RequestRetrieval(ListQuery.All.Where("id", ListOp.Equal, "X1"), null), "the retrieval of X1 starts");
        clock.AdvanceClock(100);
        Check(items["out"].Count == 1 && items["out"][0].GetLabelText("id") == "X1", "X1 reached the sink");
        Check(s.TotalRelocations == 1, $"X2 relocated (got {s.TotalRelocations})");
        var r = SimuLean.Results.RunResults.Capture(f).Find(SimuLean.Results.ResultScope.Element, "ship");
        Near(r[SimuLean.Results.ResultMetrics.Output], 1, "output");
        Check(s.GetStatsContentCurrent() == 4, $"content 4 after (got {s.GetStatsContentCurrent()})");
    }

    // A second start of the same model empties the lanes and stores the table again: same slots, ids from 1 again.
    static void TestContentsEveryRun()
    {
        var c = ContentsModel();
        Add(c, El("out", "Sink"));
        Connect(c, "ship", "out");
        var (f, clock, _, _) = Build(c);
        var s = (StorageSystem)f.GetElement("ship");
        s.RequestRetrieval(null, null);
        clock.AdvanceClock(50);
        var first = s.StoredItems.Select(r => r.Item.GetId()).OrderBy(i => i).ToList();
        f.StartModel();
        Check(s.StoredItems.Count == 5, $"five loads again (got {s.StoredItems.Count})");
        Check(LabelOf(s.GetLane("B1R1"), 0, "id") == "X2", "same slots");
        Check(s.StoredItems.Select(r => r.Item.GetId()).Min() == 1, "ids from 1 again");
        Check(first.Count == 4, "one load had left in the first run");
    }

    static string BuildError(SimulationConfig c)
    {
        try { new HeadlessModelFactory(new SimClock(c.Seed)).BuildModel(c); return null; }
        catch (Exception e) { return e.Message; }
    }

    // One table with every kind of misfit: each is named with its row; the build fails before anything runs.
    static void TestContentsThatDoNotFit()
    {
        var c = ContentsModel();
        c.Elements[0].SettingsAs<StorageSystemSettings>().Lanes.Add(StorageLaneSettings.Of("S", 3, 0, 0, 2, AccessDiscipline.Lifo, SkuConstraint.SingleSku));
        c.Tables[0] = Table("bayplan",
            ("lane", new[] { "B1R1", "ZZ", "B1R2", "F", "F", "F", "B1R1", "S", "S" }),
            ("position", new[] { "1", "1", "4", "1", "2", "1", "1", "1", "2" }),
            ("type", new[] { "A", "A", "A", "A", "A", "A", "A", "A", "B" }));
        string e = BuildError(c) ?? "";
        Check(e.Contains("Storage 'ship'") && e.Contains("'bayplan'"), "names the storage and the table: " + e);
        Check(e.Contains("row 2: no lane 'ZZ'"), "unknown lane, by row: " + e);
        Check(e.Contains("row 3: position 4 in lane 'B1R2', which has 3 place(s)"), "a position past the lane's places: " + e);
        Check(e.Contains("lane 'F': 3 loads, 2 place(s)"), "over capacity: " + e);
        Check(e.Contains("row 7: position 1 in lane 'B1R1' is taken"), "a position taken twice: " + e);
        Check(e.Contains("row 9: type 'B' in single-SKU lane 'S'"), "two types in a single-SKU lane: " + e);

        // physical dimensions: a 3 m high load in a lane of 2.6 m clear height
        var p = ContentsModel();
        p.Elements[0].Set("physicalDimensions", true);
        p.Elements[0].SettingsAs<StorageSystemSettings>().Lanes[0].SlotHeight = 2.6;
        p.Tables[0] = Table("bayplan", ("lane", new[] { "B1R1" }), ("height", new[] { "3" }));
        Check((BuildError(p) ?? "").Contains("row 1: the load's size labels exceed a position of lane 'B1R1'"), "a load larger than its position");

        // gaps in the positions are fine: the loads are packed in their order
        var g = ContentsModel();
        g.Tables[0] = Table("bayplan", ("lane", new[] { "B1R1", "B1R1" }), ("position", new[] { "3", "1" }), ("id", new[] { "top", "bottom" }));
        Check(BuildError(g) == null, "positions with a gap build");
    }

    static void TestContentsMalformedTable()
    {
        var c = ContentsModel();
        c.Tables[0] = Table("bayplan", ("slot", new[] { "B1R1" }));
        string e = BuildError(c) ?? "";
        Check(e.Contains("Storage 'ship'") && e.Contains("no column 'lane'"), "no lane column: " + e);

        c.Tables[0] = Table("bayplan", ("lane", new[] { "B1R1" }), ("position", new[] { "0" }));
        e = BuildError(c) ?? "";
        Check(e.Contains("row 1, column 'position': '0' is not a position"), "a position below 1: " + e);

        c.Tables[0] = Table("bayplan", ("lane", new[] { "B1R1", " " }));
        e = BuildError(c) ?? "";
        Check(e.Contains("row 2 has no lane"), "an empty lane cell: " + e);

        c.Tables[0] = Table("bayplan", ("lane", new[] { "B1R1" }));
        c.Elements[0].Set("contentsPositionColumn", "tier");
        e = BuildError(c) ?? "";
        Check(e.Contains("no column 'tier'"), "a position column named on purpose must exist: " + e);

        var u = ContentsModel();
        u.Elements[0].Set("contentsFrom", "nope");
        e = BuildError(u) ?? "";
        Check(e.Contains("no data table 'nope'") && e.Contains("bayplan"), "an unknown table names the tables there are: " + e);

        // columns named on purpose: lane from 'slot', the tier as the position, the size as the type
        var n = ContentsModel();
        n.Elements[0].Set("contentsLaneColumn", "slot");
        n.Elements[0].Set("contentsPositionColumn", "tier");
        n.Elements[0].Set("contentsTypeColumn", "size");
        n.Tables[0] = Table("bayplan", ("slot", new[] { "B1R2", "B1R2" }), ("tier", new[] { "2", "1" }), ("size", new[] { "40", "20" }));
        var (f, _, _, _) = Build(n);
        var lane = ((StorageSystem)f.GetElement("ship")).GetLane("B1R2");
        Check(lane.Count == 2 && lane.Contents[0].Item.Name == "40" && lane.Contents[1].Item.Name == "20", "named columns read");
    }

    // Totes of several SKUs, each with its own stock label, in one records column (`labels`) beside a plain label column;
    // the records column is no label itself, a blank record or value sets none, a record without a name fails the build.
    static void TestContentsLabelRecords()
    {
        var c = ContentsModel();
        c.Tables[0] = Table("bayplan",
            ("lane", new[] { "B1R1", "B1R1", "F" }),
            ("labels", new[] { "stock_S1=12; class=A", "stock_S7=3;;note=", "" }),
            ("pod", new[] { "VLC", "", "ALG" }));
        var (f, _, _, _) = Build(c);
        var s = (StorageSystem)f.GetElement("ship");
        var b11 = s.GetLane("B1R1");
        Item first = b11.Contents[1].Item, second = b11.Contents[0].Item, third = s.GetLane("F").Contents[0].Item;
        Near(first.GetLabelOrDefault("stock_S1", -1), 12, "a numeric label from a record");
        Check(first.GetLabelText("class") == "A" && first.GetLabelText("pod") == "VLC", "a text record beside a plain label column");
        Check(second.GetLabelOrDefault("stock_S7", -1) == 3 && !second.HasLabel("stock_S1") && !second.HasLabel("note"),
              "each load only its own records; a blank record or value sets none");
        Check(!third.HasLabel("stock_S1") && third.GetLabelText("pod") == "ALG", "an empty records cell sets none");
        Check(!first.HasLabel("labels"), "the records column is not a label");

        c.Tables[0] = Table("bayplan", ("lane", new[] { "B1R1" }), ("labels", new[] { "stock_S1=2; =4" }));
        string e = BuildError(c) ?? "";
        Check(e.Contains("row 1, column 'labels'") && e.Contains("'=4' is not a label record"), "a record without a name: " + e);

        var named = ContentsModel();
        named.Elements[0].Set("contentsLabelsColumn", "stock");
        named.Tables[0] = Table("bayplan", ("lane", new[] { "F" }), ("stock", new[] { "stock_S2=5" }));
        var (g, _, _, _) = Build(named);
        Near(((StorageSystem)g.GetElement("ship")).GetLane("F").Contents[0].Item.GetLabelOrDefault("stock_S2", -1), 5, "a records column named on purpose");
        named.Tables[0] = Table("bayplan", ("lane", new[] { "F" }));
        e = BuildError(named) ?? "";
        Check(e.Contains("no column 'stock'"), "a records column named on purpose must exist: " + e);
    }

    // A placement score that compares the label 'pod' (written only by the contents table) with a text: accepted.
    static void TestContentsLabelsKnownToExpressions()
    {
        var c = ContentsModel();
        c.Elements[0].Set("locationPolicy", "Score");
        c.Elements[0].Set("placementScore", "item.pod == 'VLC' ? 1 : 0");
        Check(BuildError(c) == null, "builds: " + BuildError(c));
    }

    static void TestContentsInDataSourceReport()
    {
        var c = ContentsModel();
        var info = DataSourceReport.Describe(c).FirstOrDefault(t => t.Name == "bayplan");
        Check(info != null, "the table is listed");
        var reader = info?.Readers.FirstOrDefault(r => r.Owner == "ship");
        Check(reader != null && reader.Setting == "contentsFrom", "the storage reads it through contentsFrom");
        Check(reader != null && reader.Required.SequenceEqual(new[] { "lane" }), "its required column: lane");
    }

    static string ContentsFile(string name, params string[] lanes)
    {
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "simulean-contents-tests");
        System.IO.Directory.CreateDirectory(dir);
        string f = System.IO.Path.Combine(dir, name);
        System.IO.File.WriteAllLines(f, new[] { "lane,type" }.Concat(lanes.Select(l => l + ",C20")));
        return f;
    }

    // Two files for the same ship (2 loads, 4 loads) and the model's own table (5 loads): each scenario starts with its stock.
    static void TestContentsVariedByFile()
    {
        string few = ContentsFile("few.csv", "B1R1", "F"), many = ContentsFile("many.csv", "B1R1", "B1R1", "B1R2", "F");
        try
        {
            var c = ContentsModel();
            var ship = c.Elements.Find(x => x.Name == "ship");
            Check(!SimuLean.Optimization.ModelParameterCatalog.ForElement(ship).Any(p => p.Key == "contentsFrom")
                  && !SimuLean.Optimization.ModelParameterCatalog.Undecided(c).Contains("ship.contentsFrom"),
                  "contentsFrom is declared (File): decided, not a numeric catalog parameter");
            var r = new SimuLean.Optimization.Study(c).Factor("ship.contentsFrom", few, many, "bayplan")
                .Metric("in", "ship.input").WithRunTime(10).Run();
            var got = r.Runs.Select(x => x.Metrics["in"]).ToList();
            Check(got.SequenceEqual(new[] { 2.0, 4.0, 5.0 }), $"each scenario starts with its file's stock, the model table's last (got {string.Join(", ", got)})");
            Check(c.Tables.Count == 1 && ship.Get<string>("contentsFrom") == "bayplan", "the study leaves the model as it was");
            var bad = ContentsModel();
            bad.Elements.Add(El("q", "Queue"));
            string refused = null;
            try { new SimuLean.Optimization.Study(bad).Factor("q.contentsFrom", few).Metric("in", "ship.input").WithRunTime(10).Run(); }
            catch (Exception e) { refused = e.Message; }
            Check(refused != null && refused.Contains("not a storage system"), "contentsFrom on an element that is not a storage is refused: " + refused);
        }
        finally { System.IO.File.Delete(few); System.IO.File.Delete(many); }
    }

    static void TestContentsFromFileAtBuild()
    {
        string f = ContentsFile("atbuild.csv", "B1R2", "F", "F");
        try
        {
            var c = ContentsModel();
            c.Tables.Clear();
            c.Elements[0].Set("contentsFrom", f);
            var (fac, _, _, _) = Build(c);
            Check(((StorageSystem)fac.GetElement("ship")).StoredItems.Count == 3, "three loads from the file");
        }
        finally { System.IO.File.Delete(f); }
    }

    // ── picking from source containers ───────────────────────────────────

    // A picking station in source-container mode: pods (Schedule) → its stock port (capacity `stock`); orders (Schedule) → a
    // queue → the station → done; its returns → back. Turn 1 + 2 per step, 9 per line, 6 to close an order.
    static SimulationConfig PickModel(int stock, (double, string)[] pods, (double, string)[] orders)
    {
        var c = New(1, 500);
        if (pods.Length > 0) Add(c, Schedule("pods", "Pod", pods));   // none: the containers come from elsewhere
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
        if (pods.Length > 0) Connect(c, "pods", "ps", "StockInput");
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

    // The same pod and order as TestSourceReturnedAfterLines, with a second returns destination 'back2': by default the
    // source goes to the first that can take it (back); a routing on its own content (A left: 8 → back2) decides with no
    // router element after the station.
    static void TestReturnsRoutedByTheStation()
    {
        foreach (bool routed in new[] { false, true })
        {
            var c = PickModel(1, new[] { (0.0, "stock_A=10 stock_B=5 face=1") }, new[] { (1.0, "pick_A=2 pick_B=1 face_A=3") });
            Add(c, El("back2", "Sink"));
            Connect(c, "ps", "back2", "ReturnsOutput");
            if (routed)
            {
                var ps = c.Elements.Find(e => e.Id == "ps");
                ps.Set("returnsStrategy.strategyType", "Expression");
                ps.Set("returnsStrategy.routingExpression", "item.stock_A < 9");
            }
            var (f, clock, t, items) = Build(c, "back", "back2");
            clock.AdvanceClock(500);
            Times(t[routed ? "back2" : "back"], new[] { 30.0 }, routed ? "routed by its content to back2" : "by default to the first returns destination");
            Times(t[routed ? "back" : "back2"], new double[0], "and not to the other");
        }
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

    // The same pod and order as TestSourceReturnedAfterLines (line A done at 15: 2 A; line B at 24: 1 B). A replenisher
    // observing the station (through the config) has A only: 2 pieces of 1 unit per load, no initial stock, 1 load on order
    // (position 2), reorder point 0, trucks of 1, lead time 100. Time 0: the pipeline's truck (arrives 100). 15: 2 A picked
    // → position 0 ≤ 0 → one load requested → truck ordered (arrives 115). B is another supplier's: ignored.
    static void TestPicksAreReplenisherConsumption()
    {
        var c = PickModel(1, new[] { (0.0, "stock_A=10 stock_B=5 face=1") }, new[] { (1.0, "pick_A=2 pick_B=1 face_A=3") });
        var r = Add(c, El("repl", "BaseStockReplenisher"));
        var rs = new ReplenisherSettings { TruckloadSize = 1, LeadTime = SamplerSettings.Constant(100), Observe = new List<string> { "ps" } };
        rs.Skus.Add(new ReplenisherSkuSettings { Sku = "A", PiecesPerLoad = 2, UnitsPerPiece = 1, InitialOnOrder = 1, ReorderPoint = 0 });
        r.Settings = rs;
        Add(c, El("inbound", "Sink"));
        Connect(c, "repl", "inbound");
        var (f, clock, t, items) = Build(c, "inbound");
        clock.AdvanceClock(500);
        var repl = (BaseStockReplenisher)f.GetElement("repl");
        Times(t["inbound"], new[] { 100.0, 115 }, "the pipeline's load, then the load ordered at the reorder point");
        Check(repl.TrucksOrdered == 2 && repl.Trucks[1].OrderTime == 15, $"two trucks, the second ordered when line A was picked (got {repl.TrucksOrdered})");
        Near(repl.ConsumedCount, 1, "two units consumed = one load's worth (B not counted)");
        Check(repl.PositionOf("A") == 2, $"position back to 2 (got {repl.PositionOf("A")})");
        if (items["inbound"].Count == 2)
        {
            var pieces = items["inbound"][1].GetSubItems() ?? new List<Item>();
            Check(pieces.Count == 2 && pieces.All(p => p.GetLabelOrDefault(BaseStockReplenisher.UnitsLabel, 0) == 1),
                  "the load carries its 2 pieces, each labelled units = 1");
        }
        c.Elements.Find(e => e.Id == "ps").Set("sourceContainers", false);
        string message = null;
        try { Build(c, "inbound"); } catch (FormatException ex) { message = ex.Message; }
        Check(message != null && message.Contains("'ps'") && message.Contains("sourceContainers") && message.Contains("consumption"),
              "observing a station that does not pick from source containers fails the build, naming it: " + message);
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

    // Two cells named by `side`. P1 (A) @0; orders O1 (side 1), O2 (side 0), O3 (side 1 / 0) @1, all one A. O1 enters @1 on
    // cell 1, O2 @1 on cell 0; O1's line 1–10, close 10–16, leaves at 16; O2's line 16–25, close 25–31, leaves at 31. O3 naming
    // cell 1 enters as O1 leaves (16); naming cell 0 (O2's) it waits for O2 (31) although a place is free from 16.
    static void TestCellLabelPutsOrdersOnTheirCells()
    {
        foreach (var (o3, entry) in new[] { (1, 16.0), (0, 31.0) })
        {
            var c = WallModel(2, null, new[] { (0.0, "stock_A=10") },
                              new[] { (1.0, "pick_A=1 side=1 order_id=1"), (1.0, "pick_A=1 side=0 order_id=2"), (1.0, $"pick_A=1 side={o3} order_id=3") });
            c.Elements.Find(e => e.Id == "ps").Set("cellLabel", "side");
            var (f, clock, t, items) = Build(c, "ps", "done");
            var ps = (PickingStation)f.GetElement("ps");
            clock.AdvanceClock(5);
            var open = ps.OpenOrderItems.ToList();
            Check(open.Count == 2 && ps.PutWallCell(open[0]) == 1 && ps.PutWallCell(open[1]) == 0,
                  $"O1 on cell 1, O2 on cell 0 (got {string.Join(",", open.Select(ps.PutWallCell))})");
            clock.AdvanceClock(25);
            if (o3 == 0) Check(ps.OpenOrderCount == 1 && ps.GetFreeCapacity() == 1, "a place is free while O3 waits for its cell");
            clock.AdvanceClock(500);
            Times(t["ps"], new[] { 1.0, 1, entry }, $"O3 naming cell {o3} enters when that cell frees");
            Check(t["done"].Count == 3, $"every order done ({t["done"].Count})");
        }
        // without the label the lowest free cell, as before
        var d = WallModel(2, null, new[] { (0.0, "stock_A=10") }, new[] { (1.0, "pick_A=1 side=1"), (1.0, "pick_A=1 side=1") });
        var (fd, cd, _, _) = Build(d);
        var psd = (PickingStation)fd.GetElement("ps");
        cd.AdvanceClock(5);
        Check(psd.OpenOrderItems.Select(psd.PutWallCell).SequenceEqual(new[] { 0, 1 }), "no cell label: the lowest free cell, the label ignored");
    }

    // Orders routed by `side` into a swap Delay per side (2 s, one at a time, reserveExit) in front of the station (cells by
    // `side`, two open); the station's output routed by `side` to doneA / doneB. P1 (A) @0. O3 (side 1), O1 (side 0), O2
    // (side 0) @1: O3 swaps 1–3 onto cell 1, O1 1–3 onto cell 0; O3's line 3–12, close 12–18 → doneB 18; O1's line 18–27,
    // close 27–33 → doneA 33. O2 enters swap A at 3 and waits there (its cell is O1's) without starting; at 33 its swap runs
    // 33–35, line 35–44, close 44–50 → doneA 50; P1 stays for O2 while its swap runs (an order on its way to a place reserved
    // at the station counts for the returns) and goes back at 50. Without the option its swap runs 3–5 and it waits
    // finished; enters at 33.
    static void TestCellLabelWithReservingSwaps()
    {
        foreach (bool reserve in new[] { true, false })
        {
            var c = WallModel(2, null, new[] { (0.0, "stock_A=10") },
                              new[] { (1.0, "pick_A=1 side=1 order_id=3"), (1.0, "pick_A=1 side=0 order_id=1"), (1.0, "pick_A=1 side=0 order_id=2") });
            c.Connections.RemoveAll(k => k.SourceId == "oq" || k.TargetId == "oq" || (k.SourceId == "ps" && k.TargetId == "done"));
            c.Elements.RemoveAll(e => e.Id == "oq" || e.Id == "done");
            var ps = c.Elements.Find(e => e.Id == "ps");
            ps.Set("cellLabel", "side");
            ps.Set("outputStrategy.strategyType", "Expression");
            ps.Set("outputStrategy.routingExpression", "item.side");
            var orders = c.Elements.Find(e => e.Id == "orders");
            orders.Set("outputStrategy.strategyType", "Expression");
            orders.Set("outputStrategy.routingExpression", "item.side");
            foreach (string id in new[] { "swapA", "swapB" })
            {
                var sw = Add(c, El(id, "Delay"));
                sw.Set("capacity", 1);
                sw.Set("delayStrategy.strategyType", "Constant");
                sw.Set("delayStrategy.constantValue", 2.0);
                if (reserve) sw.Set("reserveExit", true);
                Connect(c, "orders", id);
                Connect(c, id, "ps");
            }
            Add(c, El("doneA", "Sink"));
            Add(c, El("doneB", "Sink"));
            Connect(c, "ps", "doneA");
            Connect(c, "ps", "doneB");
            var (f, clock, t, items) = Build(c, "ps", "doneA", "doneB", "swapA", "back");
            var swapA = (Delay)f.GetElement("swapA");
            Check(swapA.ReserveExit == reserve, "the Delay's reserveExit is built from the key");
            clock.AdvanceClock(10);
            var station = (PickingStation)f.GetElement("ps");
            Check(station.OpenOrderItems.Select(o => (int)o.GetLabelOrDefault("order_id", 0) * 10 + station.PutWallCell(o)).OrderBy(x => x)
                         .SequenceEqual(new[] { 10, 31 }), "O1 on cell 0, O3 on cell 1");
            if (reserve)
            {
                Check(swapA.AwaitingExitCount == 1 && swapA.RunningCount == 0, "O2 waits in its swap, its delay not started");
                if (items["swapA"].Count == 2) Near(swapA.Progress(items["swapA"][1], clock.GetSimulationTime()), 0, "drawn at the swap's start");
            }
            else Check(swapA.AwaitingExitCount == 0, "without the option O2's swap ran");
            clock.AdvanceClock(500);
            Times(t["ps"], new[] { 3.0, 3, reserve ? 35.0 : 33.0 }, "O2 enters once its swap ran after its cell freed");
            Times(t["doneB"], new[] { 18.0 }, "the side-1 order leaves by the side-1 output");
            Times(t["doneA"], new[] { 33.0, reserve ? 50.0 : 48.0 }, "the side-0 orders by the side-0 output");
            Times(t["back"], new[] { reserve ? 50.0 : 48.0 }, "the source stays for O2 and goes back after it");
            if (reserve)
                Near(swapA.GetTimeInState(ElementState.BLOCKED), 30, "swap A BLOCKED 3–33 while O2 waits for its cell");
        }
    }

    // Two cells; P1 (A) @0; O1..O4 @1, one A each. The station -> queue dq -> a packer (MultiServer, 1, 25 s) -> done. O1 cell
    // 0, O2 cell 1; O1's line 1-10, close 10-16 -> dq -> packer at once (16-41): cell 0 free, O3 enters at 16. O2's line 16-25,
    // close 25-31 -> dq, where it waits for the packer until 41. With holdCellUntil dq its cell stays held (counted open, drawn
    // there) until 41: O4 enters at 41 on cell 1. Without, at 31. O3's line 31-40 (cell 0, the put target at 35).
    static void TestCompleteOrderKeepsItsCellUntilItLeavesDownstream()
    {
        foreach (bool hold in new[] { true, false })
        {
            var c = WallModel(2, null, new[] { (0.0, "stock_A=10") },
                              new[] { (1.0, "pick_A=1 order_id=1"), (1.0, "pick_A=1 order_id=2"), (1.0, "pick_A=1 order_id=3"), (1.0, "pick_A=1 order_id=4") });
            c.Connections.RemoveAll(k => k.SourceId == "ps" && k.TargetId == "done");
            Add(c, El("dq", "Queue")).Set("capacity", 10);
            var pack = Add(c, El("pack", "MultiServer"));
            pack.Set("capacity", 1);
            pack.Set("delayStrategy.strategyType", "Constant");
            pack.Set("delayStrategy.constantValue", 25.0);
            Connect(c, "ps", "dq");
            Connect(c, "dq", "pack");
            Connect(c, "pack", "done");
            if (hold) c.Elements.Find(e => e.Id == "ps").Set("holdCellUntil", "dq");
            var (f, clock, t, items) = Build(c, "ps", "dq", "done");
            var ps = (PickingStation)f.GetElement("ps");
            Check(ps.HoldCellUntil == (hold ? f.GetElement("dq") : null), "holdCellUntil is built from the key");
            clock.AdvanceClock(35);
            var o2 = items["ps"].Count > 1 ? items["ps"][1] : null;
            if (hold)
            {
                Check(ps.OpenOrderCount == 2 && ps.GetFreeCapacity() == 0, $"O2 waiting in dq still holds its cell ({ps.OpenOrderCount} open)");
                Check(ps.WaitsDownstream(o2) && ps.PutWallCell(o2) == 1, "O2 waits downstream on cell 1");
                Check(ps.CompleteOrderCells.SequenceEqual(new[] { 1 }), "cell 1 holds a complete order: " + string.Join(",", ps.CompleteOrderCells));
                Check(ps.GetQueueLength() == 2, $"the queue length counts the source and O3, not O2 in dq ({ps.GetQueueLength()})");
            }
            else Check(!ps.WaitsDownstream(o2) && ps.PutWallCell(o2) == -1, "without the key O2's cell freed as it left");
            Check(ps.PutTargetCell == 0, $"O3's line under way: cell 0 is the put target ({ps.PutTargetCell})");
            clock.AdvanceClock(500);
            Times(t["ps"], new[] { 1.0, 1, 16, hold ? 41.0 : 31.0 }, "O4 enters O2's cell once O2 leaves dq (with the key), else as it leaves the station");
            Times(t["dq"], new[] { 16.0, 31, 46, 61 }, "the complete orders leave the station into dq as before");
            Check(t["done"].Count == 4 && ps.OpenOrderCount == 0 && ps.PutTargetCell == -1, $"every order packed, no cell held ({t["done"].Count}, {ps.OpenOrderCount})");
        }
    }

    static void TestHoldCellUntilNeedsAWallAndAnElement()
    {
        foreach (var (open, target, key) in new[] { (1, "done", "openOrders"), (2, "nowhere", "nowhere"), (2, "oq", "output connects") })
        {
            var c = WallModel(open, null, new[] { (0.0, "stock_A=10") }, new[] { (1.0, "pick_A=1") });
            c.Elements.Find(e => e.Id == "ps").Set("holdCellUntil", target);
            string message = null;
            try { new HeadlessModelFactory(new SimClock(1)).BuildModel(c); } catch (FormatException e) { message = e.Message; }
            Check(message != null && message.Contains("holdCellUntil") && message.Contains(key), "the build fails naming the key: " + message);
        }
    }

    // P1 carries two A pieces (sub-items) and stock_A = 1 on its label; the order @1 asks 3 A. With sub-item stock its line
    // takes the two pieces (the same items) and one from the label: 1–10, close 16; P1 back at 16 with no A left. Without, only
    // the label counts: one A picked, the order waits for more.
    static void TestSubItemStock()
    {
        foreach (bool on in new[] { true, false })
        {
            var c = PickModel(1, new[] { (999.0, "") }, new[] { (1.0, "pick_A=3") });
            if (on) c.Elements.Find(e => e.Id == "ps").Set("subItemStock", true);
            var (f, clock, t, items) = Build(c, "done", "back");
            var ps = (PickingStation)f.GetElement("ps");
            var pod = new Item(0);
            pod.SetId("Pod", 1, 0);
            pod.SetLabelValue("stock_A", 1);
            var pieces = new List<Item>();
            for (int i = 0; i < 2; i++) { var a = new Item(0); a.SetId("A", 100 + i, 0); pod.AddItem(a); pieces.Add(a); }
            var b = new Item(0); b.SetId("B", 200, 0); pod.AddItem(b);
            Near(ps.StockOf(pod, "A"), on ? 3 : 1, "its stock of A");
            Near(ps.StockOf(pod, "B"), on ? 1 : 0, "its stock of B");
            Check(ps.GetStockPort().Receive(pod), "the pod is presented");
            clock.AdvanceClock(500);
            if (on)
            {
                Times(t["done"], new[] { 16.0 }, "the order picked from the pieces and the label");
                Times(t["back"], new[] { 16.0 }, "the source goes back");
                var subs = items["done"].Count == 1 ? items["done"][0].GetSubItems() ?? new List<Item>() : new List<Item>();
                Check(subs.Count == 3 && subs.All(p => p.Name == "A"), $"three A in the order ({subs.Count})");
                Check(pieces.All(subs.Contains), "the source's own pieces moved whole into the order");
                Check(pod.GetSubItems().Count == 1 && pod.GetSubItems()[0] == b, "the B piece stays in the source");
                Near(pod.GetLabelOrDefault("stock_A", -1), 0, "the label gave the third");
                Check(ps.Picks == 3 && ps.PickLines == 1, $"three picks, one line ({ps.Picks}, {ps.PickLines})");
            }
            else
            {
                Check(t["done"].Count == 0, "the label alone does not hold enough: the order waits");
                Check(pod.GetSubItems().Count == 3, "the pieces are not touched");
                Check(ps.Picks == 1, $"one A from the label ({ps.Picks})");
            }
        }
    }

    // ── resources per line ───────────────────────────────────────────────

    // Three pods holding A, B and C (stock port of three) and 24 orders every 15 s of one to three lines, random line times
    // (Uniform 5–12), close 6; one open order or a wall of three. With an operator team of one (processBy + lineResources)
    // every line and close finds the operator free at the station: nothing waits.
    static SimulationConfig LineModel(int openOrders, bool withOperator, bool lineResources)
    {
        var pods = Enumerable.Range(0, 3).Select(i => (0.0, "stock_A=500 stock_B=500 stock_C=500")).ToArray();
        var orders = Enumerable.Range(0, 24).Select(i => (1.0 + 15 * i,
            string.Join(" ", new[] { "A", "B", "C" }.Take(1 + i % 3).Select(sku => "pick_" + sku + "=" + (1 + i % 2))) + " order_id=" + i)).ToArray();
        var c = PickModel(3, pods, orders);
        c.MaxSimulationTime = 600;
        var ps = c.Elements.Find(e => e.Id == "ps");
        ps.Set("lineTime.strategyType", "Uniform");
        ps.Set("lineTime.uniformMin", 5.0);
        ps.Set("lineTime.uniformMax", 12.0);
        ps.Set("faceTurnTime", 0.0);
        ps.Set("faceTurnBaseTime", 0.0);
        if (openOrders > 1) ps.Set("openOrders", openOrders);
        if (withOperator)
        {
            c.ResourceTeams.Add(Pickers());
            ps.Set("processBy.team", "pickers");
        }
        if (lineResources) ps.Set("lineResources", true);
        return c;
    }

    // a team of one operator, not spatial (it stands at the station it works for)
    static ResourceTeamConfig Pickers()
    {
        var team = new ResourceTeamConfig { Id = "pickers", Name = "pickers" };
        team.Members.Add(new ResourceMemberConfig { Name = "Picker" });
        return team;
    }

    static (List<double> done, SimuLean.Results.RunResults r) RunLines(SimulationConfig c)
    {
        var (f, clock, t, _) = Build(c, "done");
        clock.AdvanceClock(c.MaxSimulationTime);
        return (t["done"], SimuLean.Results.RunResults.Capture(f));
    }

    static void TestLineResourcesDedicatedOperator()
    {
        foreach (int open in new[] { 1, 3 })
        {
            var (plainDone, plain) = RunLines(LineModel(open, false, false));
            var (lineDone, lines) = RunLines(LineModel(open, true, true));
            string m = open == 1 ? "one open order" : "a wall of three";
            Check(plainDone.Count >= 10, $"{m}: orders leave ({plainDone.Count})");
            Times(lineDone, plainDone.ToArray(), $"{m}: the orders leave at the same times");
            var a = plain.Find(SimuLean.Results.ResultScope.Element, "ps");
            var b = lines.Find(SimuLean.Results.ResultScope.Element, "ps");
            Near(b[SimuLean.Results.ResultMetrics.Output], a[SimuLean.Results.ResultMetrics.Output], $"{m}: the station's output");
            Near(b[SimuLean.Results.ResultMetrics.Utilization], a[SimuLean.Results.ResultMetrics.Utilization], $"{m}: the station's utilisation", 1e-9);
            Near(b[SimuLean.Results.ResultMetrics.PickLines], a[SimuLean.Results.ResultMetrics.PickLines], $"{m}: the lines picked");
            var picker = lines.Find(SimuLean.Results.ResultScope.Resource, "Picker");
            Check(picker != null, $"{m}: the operator is reported");
            if (picker == null) continue;
            Check(b[SimuLean.Results.ResultMetrics.Utilization] > 0.3, $"{m}: the station is busy ({b[SimuLean.Results.ResultMetrics.Utilization]:F3})");
            Near(picker[SimuLean.Results.ResultMetrics.Utilization], b[SimuLean.Results.ResultMetrics.Utilization],
                 $"{m}: the operator's utilisation is the station's processing share", 1e-9);
        }
    }

    // processBy without lineResources: the operator works the closes only (6 s per order) while the station also picks
    static void TestLineResourcesOffByDefault()
    {
        var (plainDone, plain) = RunLines(LineModel(1, false, false));
        var (opDone, op) = RunLines(LineModel(1, true, false));
        Times(opDone, plainDone.ToArray(), "the same times");
        var picker = op.Find(SimuLean.Results.ResultScope.Resource, "Picker");
        Check(picker != null, "the operator is reported");
        if (picker == null) return;
        double closes = 6.0 * opDone.Count / 600;
        Near(picker[SimuLean.Results.ResultMetrics.Utilization], closes, "the operator works the orders' closes only", 6.0 / 600 + 1e-9);
        Check(op.Find(SimuLean.Results.ResultScope.Element, "ps")[SimuLean.Results.ResultMetrics.Utilization] > picker[SimuLean.Results.ResultMetrics.Utilization] + 0.2,
              "the station's processing share includes the lines the operator does not do");
    }

    // P1 (A) @0; the order @1 picks 1 A (9 s), close 6. The station's operator is also the only member a server "busy"
    // asks for its part, arrived @0 (work 20): the line waits for it until 20 — line 20–29, close 29–35.
    static void TestLineWaitsForItsOperator()
    {
        var c = PickModel(1, new[] { (0.0, "stock_A=10") }, new[] { (1.0, "pick_A=1") });
        c.ResourceTeams.Add(Pickers());
        var ps = c.Elements.Find(e => e.Id == "ps");
        ps.Set("faceTurnTime", 0.0);
        ps.Set("faceTurnBaseTime", 0.0);
        ps.Set("processBy.team", "pickers");
        ps.Set("lineResources", true);
        Add(c, Schedule("parts", "Part", (0.0, "")));
        var busy = Add(c, El("busy", "MultiServer"));
        busy.Set("capacity", 1);
        busy.Set("delayStrategy.strategyType", "Constant");
        busy.Set("delayStrategy.constantValue", 20.0);
        busy.Set("processBy.team", "pickers");
        Add(c, El("partsOut", "Sink"));
        Connect(c, "parts", "busy");
        Connect(c, "busy", "partsOut");
        var (f, clock, t, _) = Build(c, "done");
        var station = (PickingStation)f.GetElement("ps");
        clock.AdvanceClock(10);
        Check(station.CurrentState == ElementState.WAITING_FOR_RESOURCE, $"the line waits for its operator ({station.CurrentState})");
        Check(station.PutTargetCell == -1, "no line under way while it waits");
        clock.AdvanceClock(500);
        Times(t["done"], new[] { 35.0 }, "the line starts when the operator is free (20), then its close");
        var r = SimuLean.Results.RunResults.Capture(f).Find(SimuLean.Results.ResultScope.Resource, "Picker");
        Near(r[SimuLean.Results.ResultMetrics.Utilization], (20 + 9 + 6) / 500.0, "the operator: the server's 20, the line's 9 and the close's 6", 1e-9);
    }

    static void TestLineResourcesNeedAProcessUse()
    {
        string Fails(Action<ElementConfig> edit)
        {
            var c = PickModel(1, new[] { (0.0, "stock_A=10") }, new[] { (1.0, "pick_A=1") });
            c.ResourceTeams.Add(Pickers());
            Add(c, El("rack", "Queue"));
            var ps = c.Elements.Find(e => e.Id == "ps");
            ps.Set("lineResources", true);
            ps.Set("processBy.team", "pickers");
            edit(ps);
            try { new HeadlessModelFactory(new SimClock(1)).BuildModel(c); return null; }
            catch (Exception e) when (e is FormatException || e is ArgumentException) { return e.Message; }
        }
        string m = Fails(ps => { });
        Check(m == null, "source containers and an operator team: built (" + m + ")");
        m = Fails(ps => ps.Set("processBy.team", ""));
        Check(m != null && m.Contains("'ps'") && m.Contains("lineResources") && m.Contains("processBy.team"), "no process resources: " + m);
        m = Fails(ps => ps.Set("sourceContainers", false));
        Check(m != null && m.Contains("lineResources") && m.Contains("sourceContainers"), "no source containers: " + m);
        m = Fails(ps => { ps.Set("processBy.release", "AtElement"); ps.Set("processBy.releaseAt", "rack"); });
        Check(m != null && m.Contains("lineResources") && m.Contains("AtElement"), "released at an element: " + m);
        m = Fails(ps => { ps.Set("processBy.holdFor.strategyType", "Constant"); ps.Set("processBy.holdFor.constantValue", 30.0); });
        Check(m != null && m.Contains("lineResources") && m.Contains("holdFor"), "resources with a time of their own: " + m);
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

    // ── decanting into stock (Combiner stockFromComponents) ──────────────

    // Totes (main) and cases (component, `caseLabels`) at time 0 → a combiner `dec` (1 case per tote, 5 per assembly) → `out`.
    static SimulationConfig DecantModel(bool stock, string toteLabels, params string[] caseLabels)
    {
        var c = New(1, 500);
        Add(c, Schedule("totes", "Tote", (0.0, toteLabels)));
        Add(c, Schedule("cases", "Case", caseLabels.Select(l => (0.0, l)).ToArray()));
        var d = Add(c, El("dec", "Combiner"));
        d.Set("requirements", new[] { caseLabels.Length });
        d.Set("inputOrder", new List<string> { "totes", "cases" });
        d.Set("delayStrategy.strategyType", "Constant");
        d.Set("delayStrategy.constantValue", 5.0);
        if (stock) d.Set("stockFromComponents", true);
        Add(c, El("out", "Sink"));
        Connect(c, "totes", "dec");
        Connect(c, "cases", "dec");
        Connect(c, "dec", "out");
        return c;
    }

    // Tote and case @0 (A, 12 units), decanted 0–5; the tote reaches the picking station's stock port at 5. The order
    // (5 A) waits there from 1: line 5–14, closed 20; the tote goes back at 20 with 12 − 5 = 7 A.
    static void TestDecantedStockPicked()
    {
        var c = PickModel(1, new (double, string)[0], new[] { (1.0, "pick_A=5") });
        Add(c, Schedule("totes", "Tote", (0.0, "")));
        Add(c, Schedule("cases", "Case", (0.0, "sku=A units=12")));
        var d = Add(c, El("dec", "Combiner"));
        d.Set("requirements", new[] { 1 });
        d.Set("inputOrder", new List<string> { "totes", "cases" });
        d.Set("delayStrategy.strategyType", "Constant");
        d.Set("delayStrategy.constantValue", 5.0);
        d.Set("stockFromComponents", true);
        Connect(c, "totes", "dec");
        Connect(c, "cases", "dec");
        Connect(c, "dec", "ps", "StockInput");
        var (f, clock, t, items) = Build(c, "done", "back");
        clock.AdvanceClock(500);
        var ps = (PickingStation)f.GetElement("ps");
        Times(t["done"], new[] { 20.0 }, "the order leaves after its line from the decanted tote");
        Times(t["back"], new[] { 20.0 }, "the tote goes back after the line");
        if (items["back"].Count == 1)
        {
            var tote = items["back"][0];
            Near(tote.GetLabelOrDefault("stock_A", -1), 7, "A left in the tote");
            Check((tote.GetSubItems()?.Count ?? 0) == 0, "the case was consumed (not batch mode)");
        }
        if (items["done"].Count == 1)
            Check((items["done"][0].GetSubItems() ?? new List<Item>()).Count(p => p.Name == "A") == 5, "5 A in the order container");
        Check(ps.Picks == 5 && ps.PickLines == 1 && ps.SourcesPresented == 1, $"picks 5, lines 1, sources 1 (got {ps.Picks}, {ps.PickLines}, {ps.SourcesPresented})");
    }

    // A tote holding inv_A = 3 and four cases (article A × 4, article B × 2, a C with no labels, article D × 0): inv_A 7,
    // inv_B 2, inv_C 1 and no inv_D when the process ends at 5, nothing new during it.
    static void TestDecantedStockAddsByLabels()
    {
        var c = DecantModel(true, "inv_A=3", "article=A qty=4", "article=B qty=2", "type=C", "article=D qty=0");
        var d = c.Elements.Find(e => e.Id == "dec");
        d.Set("stockSkuLabel", "article");
        d.Set("stockUnitsLabel", "qty");
        d.Set("stockLabelPrefix", "inv_");
        var (f, clock, _, items) = Build(c, "out");
        clock.AdvanceClock(2);
        var main = ((Combiner)f.GetElement("dec")).Assemblies[0].Main;
        Check(main != null, "the tote is in its process at 2");
        if (main != null)
            Check(main.GetLabelOrDefault("inv_A", -1) == 3 && !main.HasLabel("inv_B") && !main.HasLabel("inv_C"),
                  "the stock is written when the process ends, not before");
        clock.AdvanceClock(500);
        Check(items["out"].Count == 1, "one tote out, got " + items["out"].Count);
        if (items["out"].Count != 1) return;
        var tote = items["out"][0];
        Near(tote.GetLabelOrDefault("inv_A", -1), 7, "A added to the stock the tote held");
        Near(tote.GetLabelOrDefault("inv_B", -1), 2, "B from its units label");
        Near(tote.GetLabelOrDefault("inv_C", -1), 1, "a component without the labels: its type, 1 unit");
        Check(!tote.HasLabel("inv_D"), "a component with 0 units adds no stock label");
        Check(!tote.HasLabel("stock_A") && !tote.HasLabel("inv_article"), "only the configured prefix and SKU label are used");
    }

    static void TestDecantedStockEmptyNamesKeepDefaults()
    {
        var c = DecantModel(true, "", "sku=A units=12");
        var d = c.Elements.Find(e => e.Id == "dec");
        foreach (string key in new[] { "stockSkuLabel", "stockUnitsLabel", "stockLabelPrefix" }) d.Set(key, "");
        var (_, clock, _, items) = Build(c, "out");
        clock.AdvanceClock(500);
        Check(items["out"].Count == 1 && items["out"][0].GetLabelOrDefault("stock_A", -1) == 12 && !items["out"][0].HasLabel("A"),
              "empty names: stock_A = 12, no bare SKU label");
    }

    static void TestDecantedStockOffByDefault()
    {
        var (_, clock, _, items) = Build(DecantModel(false, "", "sku=A units=12"), "out");
        clock.AdvanceClock(500);
        Check(items["out"].Count == 1 && !items["out"][0].HasLabel("stock_A"), "no stock label without stockFromComponents");
    }
}
