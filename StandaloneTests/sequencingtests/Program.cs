// Standalone runtime tests for the SequencingStation (JIS sequencing / kitting into carriers): lot accumulation,
// the carrier timeline, pieces pulled on demand from a list or fed by links, gaps, stock-outs, blocked output,
// max wait, operators (carrier / piece scope) and the oldest-order dispatching rule, builder + headless factory.
// Expected times are computed by hand in the comments. Run: dotnet run  (from StandaloneTests/sequencingtests)
using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean;
using SimuLean.Collections;
using SimuLean.Resources;
using SimuLean.Results;
using SimuLean.Serialization;
using SimuLean.Stochastics.Distributions;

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
        Run("Timeline: lot, prepare, pick + place, gap, close; labels and statistics", TestTimeline);
        Run("Stock-out: waits for the piece of its reference, other pieces stay listed", TestStockOut);
        Run("Pieces fed by a link into a stock buffer, drawn by reference", TestBufferByLink);
        Run("Blocked output: the carrier waits, the operator is held until it leaves (ItemLeaves)", TestBlocked);
        Run("Max wait: starts with fewer orders, closes a partial carrier", TestMaxWait);
        Run("Oldest-order rule: |oldestItemTime vs FIFO with one shared operator", TestOldestOrderRule);
        Run("Operator per piece", TestPieceScope);
        Run("Expressions: applies, per-reference extra time", TestExpressions);
        Run("Builder round trip + headless factory (ports, list pull, served orders to a sink)", TestFactory);
        Run("Resequencing bank: restores the order, releases when full or after max wait, late items at once, colour blocks", TestResequencingBank);
        Run("Resequencing bank from a config: handler, metrics, warm-up", TestResequencingBankConfig);
        Run("Resequencing bank, colour sorting: blocks of one colour up to the max run, the longest run next, max wait forces", TestColourSorting);
        Run("Resequencing bank: a front leaves only once it has rolled down its lane (LaneTravelTime)", TestAFrontLeavesOnceItHasRolledDownItsLane);
        Run("Resequencing bank, colour sorting from a config: release rule, max run, blocks, keys decided", TestColourSortingConfig);
        Run("Colour bank with a minimum stock: a new run starts only once the bank holds it, a run goes on below it, max wait forces", TestANewRunWaitsForTheMinimumStock);
        Run("Resequencing bank spreading over empty lanes: the lane empty the longest, per-lane entries counted and reset", TestEmptyLanesSpreadToTheLaneEmptyTheLongest);
        Run("Colour bank's minimum stock and spread from a config: keys decided, lane entries in the results, not in the baselines", TestMinimumStockAndSpreadFromAConfig);
        Run("Resequencing bank served by a stacker crane: put-away and retrieval are its transports, to and from each body's place", TestResequencingBankCrane);
        Run("Resequencing bank with a busy crane: a released front waits in its place, one decision at a time; abstract carriers", TestResequencingBankCraneQueue);
        Run("Resequencing bank with a crane: a body keeps the turn in its lane it took when the crane set off", TestResequencingBankCraneTurn);
        Run("Automotive plant: the first bodies roll along the Body In conveyor to weld 1", TestAutomotiveBodiesRollAlongBodyInToWeld1);
        Run("Automotive plant: the store crane takes each body off the store turntable (turned along its aisle), not off the infeed", TestAutomotiveStoreCraneTakesBodiesOffItsTurntable);

        Console.WriteLine($"\n{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    static void Run(string name, Action test)
    {
        Console.WriteLine("- " + name);
        try { test(); }
        catch (Exception ex) { failed++; Console.WriteLine("  EXCEPTION: " + ex); }
    }

    // ── resequencing bank ────────────────────────────────────────────────

    // Bodies with a sequence number (and a colour) enter a bank at given times; a sink records the order they leave in.
    static (List<string> order, ResequencingBuffer bank, SimClock clock) Bank(int lanes, int cap, ResequencingLaneRule rule, double maxWait,
                                                                              params (double t, int seq, string colour)[] bodies)
    {
        var clock = new SimClock(1);
        var bank = new ResequencingBuffer("Bank", clock, lanes, cap) { LaneRule = rule, GroupLabel = "colour", MaxWait = maxWait };
        var sink = new Sink("Sink", clock);
        GeneralLink.CreateLink(bank, new List<Element> { sink });
        var order = new List<string>();
        bank.ItemExited += (e, it) => order.Add(it.GetLabelOrDefault("seq", 0) + "@" + clock.GetSimulationTime());
        bank.Start(); sink.Start();
        foreach (var b in bodies)
        {
            var body = new Item(0);
            body.SetLabelValue("seq", b.seq);
            if (b.colour != null) body.SetLabelText("colour", b.colour);
            clock.ScheduleEvent(new ActionEvent(() => Check(bank.Receive(body), $"body {b.seq} taken")), b.t);
        }
        clock.AdvanceClock(100);
        return (order, bank, clock);
    }

    static void TestResequencingBank()
    {
        string O(List<string> l) => string.Join(" ", l);
        // 3, 1, 2, 5, 4 at 0, 1, 2, 3, 4: each leaves as soon as it is the expected one
        var r = Bank(2, 3, ResequencingLaneRule.SequenceFit, 0, (0, 3, null), (1, 1, null), (2, 2, null), (3, 5, null), (4, 4, null));
        Check(O(r.order) == "1@1 2@2 3@2 4@4 5@4", "the planned order restored: " + O(r.order));
        Check(r.bank.ReleasedInSequence == 5 && r.bank.OutOfSequence == 0, "all in sequence");

        // number 1 never comes: the bank waits until it is full (2 lanes × 1), then gives up on it and goes on from the lowest
        r = Bank(2, 1, ResequencingLaneRule.SequenceFit, 0, (0, 3, null), (1, 2, null), (5, 4, null));
        Check(O(r.order) == "2@1 3@1 4@5", "full: gives up on 1, releases 2 then 3 in turn, then 4: " + O(r.order));
        Check(r.bank.OutOfSequence == 1 && r.bank.ReleasedInSequence == 2, $"one release out of sequence ({r.bank.OutOfSequence})");

        // with a max wait the oldest front gives up after 5 instead
        r = Bank(4, 4, ResequencingLaneRule.SequenceFit, 5, (0, 2, null), (1, 3, null));
        Check(O(r.order) == "2@5 3@5", "max wait 5: 2 leaves at 5, then 3: " + O(r.order));

        // a late body (behind the expected number) leaves at once
        r = Bank(2, 3, ResequencingLaneRule.SequenceFit, 0, (0, 1, null), (1, 2, null), (2, 1, null));
        Check(O(r.order) == "1@0 2@1 1@2", "a late body (a repaint) leaves at once: " + O(r.order));
        Check(r.bank.OutOfSequence == 1 && r.bank.Expected == 3, $"it does not move the expected number ({r.bank.Expected})");

        // colour blocks: the expected number always leaves first; given up on (full or after max wait), the bank keeps the
        // colour of the last body released. Red 2, 4 and blue 6, 8 fill two lanes of 2 (same-colour tails); full: 2 leaves
        // (the lowest). Red 10 arrives at 1 behind 4: full again, 4 leaves (red). Blue 6 has waited 1 at its front: given up
        // on, the bank keeps red — 10 — and 6, 8 are then behind the expected 11 and leave at once.
        r = Bank(2, 2, ResequencingLaneRule.SameGroupTail, 1, (0, 2, "red"), (0, 4, "red"), (0, 6, "blue"), (0, 8, "blue"), (1, 10, "red"));
        Check(O(r.order) == "2@0 4@1 10@1 6@1 8@1", "the red block is kept together: " + O(r.order));
        Check(r.bank.GroupRuns == 2, $"two colour blocks ({r.bank.GroupRuns})");

        bool threw = false;
        try { new ResequencingBuffer("Bad", new SimClock(1), 0, 3); } catch (ArgumentException) { threw = true; }
        Check(threw, "no lanes fails");
    }

    static void TestAFrontLeavesOnceItHasRolledDownItsLane()
    {
        string Exits(double travel)
        {
            var clock = new SimClock(1);
            var bank = new ResequencingBuffer("Bank", clock, 2, 4) { LaneRule = ResequencingLaneRule.SameGroupTail, ReleaseRule = ResequencingReleaseRule.GroupRuns, GroupLabel = "colour", LaneTravelTime = travel };
            var sink = new Sink("Sink", clock);
            GeneralLink.CreateLink(bank, new List<Element> { sink });
            var exits = new List<string>();
            bank.ItemExited += (e, it) => exits.Add(it.GetLabelOrDefault("seq", 0) + "@" + clock.GetSimulationTime().ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
            bank.Start(); sink.Start();
            foreach (var (t, seq) in new[] { (0.0, 1), (10.0, 2) })
            {
                var body = new Item(0);
                body.SetLabelValue("seq", seq);
                body.SetLabelText("colour", "red");
                clock.ScheduleEvent(new ActionEvent(() => bank.Receive(body)), t);
            }
            clock.AdvanceClock(200);
            return string.Join(",", exits);
        }
        Check(Exits(0) == "1@0,2@10", "no travel time: a body in an empty lane leaves at once: " + Exits(0));
        Check(Exits(42) == "1@42,2@52", "42 to roll down: each leaves 42 after it came in, the empty lane crossed in that time: " + Exits(42));
    }

    // Colour sorting: bodies (seq, colour) enter at given times a bank with the GroupRuns release and same-colour lanes; the
    // bank feeds a sink directly, or a booth of one place (process time 1) before it.
    static (List<string> order, ResequencingBuffer bank) ColourBank(int lanes, int cap, int maxRun, double maxWait, bool booth,
                                                                     params (double t, int seq, string colour)[] bodies)
        => ColourBank(lanes, cap, maxRun, maxWait, booth, 0, false, bodies);

    static (List<string> order, ResequencingBuffer bank) ColourBank(int lanes, int cap, int maxRun, double maxWait, bool booth,
                                                                     int minStock, bool spread, params (double t, int seq, string colour)[] bodies)
    {
        var clock = new SimClock(1);
        var bank = new ResequencingBuffer("Bank", clock, lanes, cap)
        {
            LaneRule = ResequencingLaneRule.SameGroupTail, ReleaseRule = ResequencingReleaseRule.GroupRuns,
            GroupLabel = "colour", MaxRun = maxRun, MaxWait = maxWait, MinStock = minStock, SpreadEmptyLanes = spread,
        };
        var sink = new Sink("Sink", clock);
        var all = new List<Element> { bank, sink };
        if (booth)
        {
            var b = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(1) }, "Booth", clock);
            GeneralLink.CreateLink(bank, new List<Element> { b });
            GeneralLink.CreateLink(b, new List<Element> { sink });
            all.Add(b);
        }
        else GeneralLink.CreateLink(bank, new List<Element> { sink });
        var order = new List<string>();
        bank.ItemExited += (e, it) => order.Add(it.GetLabelOrDefault("seq", 0) + "@" + clock.GetSimulationTime());
        foreach (var e in all) e.Start();
        foreach (var x in bodies)
        {
            var body = new Item(0);
            body.SetLabelValue("seq", x.seq);
            body.SetLabelText("colour", x.colour);
            clock.ScheduleEvent(new ActionEvent(() => Check(bank.Receive(body), $"body {x.seq} taken")), x.t);
        }
        clock.AdvanceClock(100);
        return (order, bank);
    }

    static void TestColourSorting()
    {
        string Seqs(List<string> l) => string.Join(" ", l.Select(s => s.Substring(0, s.IndexOf('@'))));
        var mix = new (double, int, string)[]
        {
            (0, 1, "red"), (0, 2, "blue"), (0, 3, "red"), (0, 4, "green"), (0, 5, "blue"), (0, 6, "red"), (0, 7, "red"), (0, 8, "blue"),
        };
        // lanes by colour (red 1 3 6 7, blue 2 5 8, green 4): the longest run first, each colour as one block
        var r = ColourBank(3, 4, 0, 0, false, mix);
        Check(Seqs(r.order) == "1 3 6 7 2 5 8 4", "blocks by colour, the longest first: " + Seqs(r.order));
        Check(r.bank.GroupRuns == 3, $"three blocks ({r.bank.GroupRuns})");
        Check(r.bank.ReleasedInSequence + r.bank.OutOfSequence == 8, "every release counted");

        // blocks of at most 2: red 1 3 (a tie on run 2 with blue: the lower number), then the other colour — blue 2 5, red
        // 6 7 — and green 4 (a tie on run 1 with blue 8: the lower number), then blue 8
        r = ColourBank(3, 4, 2, 0, false, mix);
        Check(Seqs(r.order) == "1 3 2 5 6 7 4 8", "blocks up to the max run: " + Seqs(r.order));
        Check(r.bank.GroupRuns == 5, $"five blocks ({r.bank.GroupRuns})");

        // one colour alone goes on past the max run (nothing else waits)
        r = ColourBank(2, 4, 2, 0, false, (0, 1, "red"), (0, 2, "red"), (0, 3, "red"));
        Check(Seqs(r.order) == "1 2 3" && r.bank.GroupRuns == 1, "a lone colour is not split: " + Seqs(r.order));

        // max wait 3 before a booth of 1 per body: red keeps coming, blue 4 waits at its front from 0 and leaves at 3
        var stream = new (double, int, string)[] { (0, 1, "red"), (0, 2, "red"), (0, 3, "red"), (0, 4, "blue"), (0.5, 5, "red"), (1.5, 6, "red"), (2.5, 7, "red") };
        r = ColourBank(2, 4, 0, 3, true, stream);
        Check(string.Join(" ", r.order) == "1@0 2@1 3@2 4@3 5@4 6@5 7@6", "max wait forces the oldest front: " + string.Join(" ", r.order));
        r = ColourBank(2, 4, 0, 0, true, stream);
        Check(Seqs(r.order) == "1 2 3 5 6 7 4", "no max wait: blue waits for the red run: " + Seqs(r.order));
    }

    static void TestANewRunWaitsForTheMinimumStock()
    {
        var stream = new (double, int, string)[] { (0, 1, "red"), (1, 2, "blue"), (2, 3, "blue"), (3, 4, "red"), (4, 5, "green") };
        // no minimum: the output takes each body as it comes
        var r = ColourBank(3, 4, 0, 0, false, stream);
        Check(string.Join(" ", r.order) == "1@0 2@1 3@2 4@3 5@4", "no minimum stock: each body leaves as it comes: " + string.Join(" ", r.order));
        // a stock of 3: nothing leaves before t 2; then the longest run (blue 2 3, the run going on below the stock), red 1
        // waits until red 4 and green 5 make 3 again, then red 1 4; green 5 alone stays
        r = ColourBank(3, 4, 0, 0, false, 3, false, stream);
        Check(string.Join(" ", r.order) == "2@2 3@2 1@4 4@4", "a new run waits for the minimum stock, a run goes on below it: " + string.Join(" ", r.order));
        Check(r.bank.GroupRuns == 2 && r.bank.GetQueueLength() == 1, $"two runs, the last body still in the bank ({r.bank.GroupRuns}, {r.bank.GetQueueLength()})");
        // max wait 5: green 5, at its front from 4, leaves at 9 below the stock
        r = ColourBank(3, 4, 0, 5, false, 3, false, stream);
        Check(string.Join(" ", r.order) == "2@2 3@2 1@4 4@4 5@9", "a front past its max wait leaves below the stock: " + string.Join(" ", r.order));
        // a full bank releases below its stock: one lane of two, stock 5
        r = ColourBank(1, 2, 0, 0, false, 5, false, (0, 1, "red"), (1, 2, "blue"));
        Check(string.Join(" ", r.order) == "1@1", "a full bank releases although the stock is not reached: " + string.Join(" ", r.order));
    }

    static void TestEmptyLanesSpreadToTheLaneEmptyTheLongest()
    {
        // each body leaves as it comes: every one finds the bank empty
        var stream = new (double, int, string)[] { (0, 1, "red"), (1, 2, "red"), (2, 3, "blue"), (3, 4, "white") };
        string Entries(ResequencingBuffer b) => string.Join(" ", Enumerable.Range(0, b.Lanes).Select(b.EntriesOfLane));
        var r = ColourBank(3, 4, 0, 0, false, stream);
        Check(Entries(r.bank) == "4 0 0", "the first empty lane: every body on lane 0: " + Entries(r.bank));
        r = ColourBank(3, 4, 0, 0, false, 0, true, stream);
        Check(Entries(r.bank) == "2 1 1", "spread: lanes 0, 1, 2, then 0 again (the one joined the longest ago): " + Entries(r.bank));
        var seen = new Dictionary<string, double>();
        r.bank.ReportMetrics((n, v) => seen[n] = v);
        Check(seen[ResultMetrics.LaneEntries(0)] == 2 && seen[ResultMetrics.LaneEntries(2)] == 1 && ResultMetrics.LaneEntries(1) == "lane_entries:1",
              "per-lane entries reported as lane_entries:<lane>");
        r.bank.ResetStatistics();
        Check(Entries(r.bank) == "0 0 0", "the warm-up restarts the per-lane entries");
    }

    static void TestMinimumStockAndSpreadFromAConfig()
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 3, MaxSimulationTime = 200 };
        var src = new ElementConfig("src", "Source", "src");
        src.Set("mode", "InterArrival");
        src.Set("interArrivalDistribution.strategyType", "Constant");
        src.Set("interArrivalDistribution.constantValue", 1.0);
        src.Set("exitLabels", new List<string> { "seq = id", "colour = id % 3 == 0 ? 'red' : id % 3 == 1 ? 'blue' : 'white'" });
        var bank = new ElementConfig("bank", "ResequencingBuffer", "bank");
        bank.Set("lanes", 3); bank.Set("laneCapacity", 4); bank.Set("groupLabel", "colour");
        bank.Set("laneRule", "SameGroupTail"); bank.Set("releaseRule", "GroupRuns"); bank.Set("maxRun", 4);
        bank.Set("minStock", 6); bank.Set("spreadEmptyLanes", true); bank.Set("maxWait", 50.0);
        var booth = new ElementConfig("booth", "MultiServer", "booth");
        booth.Set("capacity", 1); booth.Set("delayStrategy.strategyType", "Constant"); booth.Set("delayStrategy.constantValue", 0.8);
        c.Elements.Add(src); c.Elements.Add(bank); c.Elements.Add(booth); c.Elements.Add(new ElementConfig("sink", "Sink", "sink"));
        c.Connections.Add(new ConnectionConfig("src", "bank", "General"));
        c.Connections.Add(new ConnectionConfig("bank", "booth", "General"));
        c.Connections.Add(new ConnectionConfig("booth", "sink", "General"));
        var model = new SimuLean.Headless.HeadlessModelFactory(new SimClock(1));
        model.BuildModel(c);
        var b = (ResequencingBuffer)model.Find("bank");
        Check(b.MinStock == 6 && b.SpreadEmptyLanes, "minimum stock and spread from the config");
        model.StartModel();
        model.Clock.AdvanceClock(200);
        var res = RunResults.Capture(model).Find(ResultScope.Element, "bank");
        double entries = Enumerable.Range(0, 3).Sum(i => res[ResultMetrics.LaneEntries(i)]);
        Check(entries == res[ResultMetrics.Input], $"the lanes' entries add up to the bank's input ({entries} / {res[ResultMetrics.Input]})");
        Check(res[ResultMetrics.ContentAvg] > 4, $"the bank keeps a stock to sort from (average content {res[ResultMetrics.ContentAvg]:0.00})");
        Check(!SimuLean.Testing.ReferenceModelRunner.InBaseline(ResultScope.Element, ResultMetrics.LaneEntries(0)), "per-lane entries stay out of the baselines");
        Check(SimuLean.Optimization.ModelParameterCatalog.Undecided(c).Count == 0, "every key decided");
    }

    static void TestColourSortingConfig()
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 3, MaxSimulationTime = 100 };
        var src = new ElementConfig("src", "Source", "src");
        src.Set("mode", "InterArrival");
        src.Set("interArrivalDistribution.strategyType", "Constant");
        src.Set("interArrivalDistribution.constantValue", 1.0);
        src.Set("exitLabels", new List<string> { "seq = id", "colour = id % 3 == 0 ? 'red' : id % 3 == 1 ? 'blue' : 'white'" });
        var bank = new ElementConfig("bank", "ResequencingBuffer", "bank");
        bank.Set("lanes", 3); bank.Set("laneCapacity", 6); bank.Set("groupLabel", "colour");
        bank.Set("laneRule", "SameGroupTail"); bank.Set("releaseRule", "GroupRuns"); bank.Set("maxRun", 4);
        var booth = new ElementConfig("booth", "MultiServer", "booth");
        booth.Set("capacity", 1); booth.Set("delayStrategy.strategyType", "Constant"); booth.Set("delayStrategy.constantValue", 1.2);
        c.Elements.Add(src); c.Elements.Add(bank); c.Elements.Add(booth); c.Elements.Add(new ElementConfig("sink", "Sink", "sink"));
        c.Connections.Add(new ConnectionConfig("src", "bank", "General"));
        c.Connections.Add(new ConnectionConfig("bank", "booth", "General"));
        c.Connections.Add(new ConnectionConfig("booth", "sink", "General"));
        var model = new SimuLean.Headless.HeadlessModelFactory(new SimClock(1));
        model.BuildModel(c);
        var b = (ResequencingBuffer)model.Find("bank");
        Check(b.ReleaseRule == ResequencingReleaseRule.GroupRuns && b.MaxRun == 4, "release rule and max run from the config");
        model.StartModel();
        model.Clock.AdvanceClock(100);
        var res = RunResults.Capture(model).Find(ResultScope.Element, "bank");
        Check(res[ResultMetrics.GroupRunAvg] > 2.5 && res[ResultMetrics.GroupRunAvg] <= 4 + 1e-9,
              $"colours interleaved one by one leave in blocks of up to 4 (avg {res[ResultMetrics.GroupRunAvg]})");
        Check(SimuLean.Optimization.ModelParameterCatalog.Undecided(c).Count == 0, "every key decided");
    }

    static void TestResequencingBankConfig()
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 3, MaxSimulationTime = 200, WarmupTime = 50 };
        var src = new ElementConfig("src", "Source", "src");
        src.Set("mode", "InterArrival");
        src.Set("interArrivalDistribution.strategyType", "Constant");
        src.Set("interArrivalDistribution.constantValue", 1.0);
        src.Set("exitLabels", new List<string> { "seq = id + 1 + (id % 3 == 0 ? 2 : id % 3 == 2 ? -2 : 0)" });
        var bank = new ElementConfig("bank", "ResequencingBuffer", "bank");
        bank.Set("lanes", 3); bank.Set("laneCapacity", 4);
        c.Elements.Add(src); c.Elements.Add(bank); c.Elements.Add(new ElementConfig("sink", "Sink", "sink"));
        c.Connections.Add(new ConnectionConfig("src", "bank", "General"));
        c.Connections.Add(new ConnectionConfig("bank", "sink", "General"));
        var model = new SimuLean.Headless.HeadlessModelFactory(new SimClock(1));
        model.BuildModel(c);
        model.StartModel();
        model.Clock.AdvanceClock(200);
        var r = RunResults.Capture(model);
        var b = r.Find(ResultScope.Element, "bank");
        Check(b[ResultMetrics.ReleasedInSequence] > 100 && b[ResultMetrics.SequenceAdherence] > 0.95,
              $"shuffled by threes, restored after the warm-up ({b[ResultMetrics.ReleasedInSequence]} in sequence, adherence {b[ResultMetrics.SequenceAdherence]})");
        Check(b[ResultMetrics.ReleasedInSequence] + b[ResultMetrics.OutOfSequence] <= b[ResultMetrics.Output] + 1e-9,
              "its counters restart with the flow statistics at the warm-up");
        Check(SimuLean.Optimization.ModelParameterCatalog.Undecided(c).Count == 0, "every key decided");
    }

    // ── harness ──────────────────────────────────────────────────────────

    // A body store: bodies (seq 2, 1, 3, 4…) → an infeed lane of one body → a bank of 2 lanes × 2 places → an outfeed of
    // one body → a sink. The infeed's and the bank's outputs are carried by one crane (Straight travel at 1 m per time unit,
    // load 2 and unload 2: its forks); the bank's places are points of the model (lane 0 at x = 2, lane 1 at x = 4; place 0
    // at the floor, place 1 2 m up, 1 m to the side), the infeed at the origin, the outfeed at x = 10.
    static SimulationConfig CraneStore(string arrivals, double horizon, bool slots = true, int outfeedCapacity = 1)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 5, MaxSimulationTime = horizon };
        c.Network = new NetworkConfig();
        void Node(string id, double x, double y, double z) => c.Network.Nodes.Add(NetworkNodeConfig.Of(id, x, y, z));
        Node("in", 0, 0, 0); Node("bank", 5, 0, 0); Node("out", 10, 0, 0);
        Node("s00", 2, 0, 1); Node("s01", 2, 2, 1); Node("s10", 4, 0, 1); Node("s11", 4, 2, 1);
        var times = new List<string>(); var names = new List<string>(); var qs = new List<string>();
        foreach (var t in arrivals.Split(' ')) { times.Add(t); names.Add("Body"); qs.Add("1"); }
        var src = new ElementConfig("src", "Source", "src");
        src.Set("mode", "Schedule");
        src.Set("arrivalsTable", new Dictionary<string, List<string>> { ["Time"] = times, ["Name"] = names, ["Q"] = qs });
        src.Set("exitLabels", new List<string> { "seq = id == 1 ? 2 : id == 2 ? 1 : id" });
        var infeed = new ElementConfig("infeed", "Queue", "infeed");
        infeed.Set("capacity", 1); infeed.Set("location", "in");
        infeed.Set("transportBy.team", "crane");
        var bank = new ElementConfig("bank", "ResequencingBuffer", "bank");
        bank.Set("lanes", 2); bank.Set("laneCapacity", 2); bank.Set("location", "bank");
        if (slots) bank.Set("slotNodes", new List<string> { "s00", "s01", "s10", "s11" });
        bank.Set("transportBy.team", "crane");
        var outfeed = new ElementConfig("outfeed", "Queue", "outfeed");
        outfeed.Set("capacity", outfeedCapacity); outfeed.Set("location", "out");
        c.Elements.Add(src); c.Elements.Add(infeed); c.Elements.Add(bank); c.Elements.Add(outfeed); c.Elements.Add(new ElementConfig("sink", "Sink", "sink"));
        c.Connections.Add(new ConnectionConfig("src", "infeed", "General"));
        c.Connections.Add(new ConnectionConfig("infeed", "bank", "General"));
        c.Connections.Add(new ConnectionConfig("bank", "outfeed", "General"));
        c.Connections.Add(new ConnectionConfig("outfeed", "sink", "General"));
        var team = new ResourceTeamConfig { Id = "crane", Name = "crane", Travel = TravelKind.Straight, Speed = 1, HomeNode = "in" };
        team.Members.Add(new ResourceMemberConfig { Name = "Crane 1", LoadTime = 2, UnloadTime = 2 });
        c.ResourceTeams.Add(team);
        return c;
    }

    static SimuLean.Headless.HeadlessModelFactory BuildCrane(SimulationConfig c)
    {
        var model = new SimuLean.Headless.HeadlessModelFactory(new SimClock(c.Seed), enableLogging: false);
        model.BuildModel(c);
        return model;
    }

    static void TestAutomotiveBodiesRollAlongBodyInToWeld1()
    {
        var c = SimuLean.Testing.ReferenceModels.AutomotivePlant();
        var s = c.Elements.Find(e => e.Id == "body_in").SettingsAs<LengthLimitedQueueSettings>();
        Check(c.Elements.Find(e => e.Id == "body_in").Type == "LengthLimitedQueue" && s.Speed > 0 && s.MoveUpAtSpeed,
              "Body In is a skid conveyor with a speed that rolls its bodies up");
        Check(Math.Floor((s.LaneLengths[0] + s.Gap) / (s.DefaultItemLength + s.Gap)) == 5, "it holds five bodies a skid gap apart");
        var model = BuildCrane(c);
        var entered = new List<double>();
        double released = double.NaN;
        model.Find("body_in").ItemEntered += (e, it) => { if (double.IsNaN(released)) released = model.Clock.GetSimulationTime(); };
        model.Find("weld1").ItemEntered += (e, it) => entered.Add(model.Clock.GetSimulationTime());
        model.StartModel();
        model.Clock.AdvanceClock(400);
        double ride = s.LaneLengths[0] / s.Speed;   // the conveyor's length at its speed
        Check(entered.Count >= 3 && Math.Abs(entered[0] - released - ride) < 1e-6,
              $"the first body reaches weld 1 after its ride along the conveyor (released {released:0.0} s, at weld 1 {entered.FirstOrDefault():0.0} s, ride {ride:0.0} s)");
        Check(entered.Zip(entered.Skip(1), (a, b) => b - a).All(d => d >= 46 - 1e-6), "each body after it in turn, never in zero time: " + string.Join(", ", entered.Select(t => t.ToString("0.0"))));
    }

    static void TestAutomotiveStoreCraneTakesBodiesOffItsTurntable()
    {
        var c = SimuLean.Testing.ReferenceModels.AutomotivePlant();
        Check(c.Elements.Find(e => e.Id == "store_infeed").Settings.TransportBy == null, "the infeed lane is not carried from");
        Check(c.Elements.Find(e => e.Id == "store_turntable").Settings.TransportBy?.Team == "store_crane", "the crane carries from the store turntable");
        var model = BuildCrane(c);
        int turned = 0, stored = 0;
        model.Find("store_turntable").ItemExited += (e, it) => turned++;
        model.Find("bank").ItemEntered += (e, it) => stored++;
        model.StartModel();
        model.Clock.AdvanceClock(3 * 3600);
        Check(stored > 20 && turned - stored >= 0 && turned - stored <= 1, $"every body stored came off the turntable ({turned} off it, {stored} stored)");
    }

    static string T(double t) => t.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    static void TestResequencingBankCrane()
    {
        var c = CraneStore("0 1", 100);
        var model = BuildCrane(c);
        var crane = model.Executors[0];
        var bank = (ResequencingBuffer)model.Find("bank");
        var infeedIn = new List<string>(); var sinkIn = new List<string>(); var placed = new List<string>();
        model.Find("infeed").ItemEntered += (e, it) => infeedIn.Add(T(model.Clock.GetSimulationTime()));
        // delivered into the bank: the crane stands at the node of the place the body was given
        bank.ItemEntered += (e, it) => placed.Add(bank.LaneOf(it) + "/" + bank.PlaceOf(it) + "@" + crane.Location);
        model.Find("sink").ItemEntered += (e, it) => sinkIn.Add(it.GetLabelOrDefault("seq", 0) + "@" + T(model.Clock.GetSimulationTime()));
        model.StartModel();
        model.Clock.AdvanceClock(c.MaxSimulationTime);

        // seq 2 at 0: loaded at the infeed 0–2 (the crane is there), to lane 0 place 0 (√5), set down → in the bank at 6.236.
        // seq 1 waited at the source: the infeed holds one body, free once the crane loaded the first (2). The crane goes
        // back (√5), loads it 8.472–10.472, takes it to an empty lane (1 is below 2: no lane keeps the order), place 0 (√17),
        // sets it down → 16.595: the expected number, its carrier asked for at once. The crane is there: load → 18.595, to
        // the outfeed (√37), unload → the sink at 26.678. Seq 2, expected next, is released when the outfeed of one body has
        // room again: back to lane 0 place 0 (√65) → 34.740, load → 36.740, to the outfeed (√65), unload → 46.803.
        Check(string.Join(" ", infeedIn) == "0 2", "the infeed holds one body: the second enters when the first is loaded (" + string.Join(" ", infeedIn) + ")");
        Check(string.Join(" ", placed) == "0/0@s00 1/0@s10", "each body set down at its place's node: " + string.Join(" ", placed));
        Check(string.Join(" ", sinkIn) == "1@26.678 2@46.803", "the crane's moves are model time, in sequence: " + string.Join(" ", sinkIn));

        var r = RunResults.Capture(model);
        var team = r.Find(ResultScope.Team, "crane");
        Check(team[ResultMetrics.Tasks] == 4, $"four transports: two put-aways, two retrievals ({team[ResultMetrics.Tasks]})");
        Check(team[ResultMetrics.Utilization] > 0.4, $"its moves are its utilisation ({team[ResultMetrics.Utilization]})");
        Check(r.Find(ResultScope.Element, "infeed")[ResultMetrics.ContentMax] == 1, "never two bodies on the infeed");
        Check(bank.ReleasedInSequence == 2 && bank.OutOfSequence == 0, "the planned order restored by the crane's retrievals");

        var again = BuildCrane(CraneStore("0 1", 100));
        again.StartModel();
        again.Clock.AdvanceClock(c.MaxSimulationTime);
        Check(RunResults.Capture(again).Find(ResultScope.Team, "crane")[ResultMetrics.Utilization] == team[ResultMetrics.Utilization], "reproducible");
        Check(SimuLean.Optimization.ModelParameterCatalog.Undecided(c).Count == 0, "every key decided (slotNodes, transportBy)");
    }

    static void TestResequencingBankCraneQueue()
    {
        // seq 2, 1, 3, 4 at 0, 1, 2, 3: the crane is the bottleneck; the bank releases each expected number as it comes, its
        // carrier waiting in the crane's queue; every body leaves in sequence and the bank never holds more than its places
        var c = CraneStore("0 1 2 3", 400);
        var model = BuildCrane(c);
        var bank = (ResequencingBuffer)model.Find("bank");
        var order = new List<double>();
        model.Find("sink").ItemEntered += (e, it) => order.Add(it.GetLabelOrDefault("seq", 0));
        model.StartModel();
        model.Clock.AdvanceClock(c.MaxSimulationTime);
        Check(string.Join(" ", order) == "1 2 3 4", "in sequence: " + string.Join(" ", order));
        Check(bank.ReleasedInSequence == 4 && bank.OutOfSequence == 0, $"four in sequence ({bank.ReleasedInSequence}, {bank.OutOfSequence})");
        var r = RunResults.Capture(model);
        Check(r.Find(ResultScope.Element, "bank")[ResultMetrics.ContentMax] <= 4, "never more than its places");
        Check(r.Find(ResultScope.Element, "infeed")[ResultMetrics.ContentMax] == 1, "the infeed lane holds one body");

        // without the places' nodes the crane serves the bank's own location: the same order
        var m2 = BuildCrane(CraneStore("0 1 2 3", 400, slots: false));
        var order2 = new List<double>();
        m2.Find("sink").ItemEntered += (e, it) => order2.Add(it.GetLabelOrDefault("seq", 0));
        m2.StartModel();
        m2.Clock.AdvanceClock(400);
        Check(string.Join(" ", order2) == "1 2 3 4", "without places: in sequence too: " + string.Join(" ", order2));

        // an abstract crane (a travel of 3 per move, load 2, unload 2: 7 a move), first come first served. Put-away of 2
        // (0–7), of 1 (7–14), of 3 (asked at 9: 14–21), retrieval of 1 (released at 14: 21–28, loaded at 23). One decision
        // at a time: 2 is released once 1 has left — at 23 with an outfeed of four, at 28 (room) with an outfeed of one —,
        // after the put-away of 4 (asked at 16: 28–35): 35–42; then 3 (42–49) and 4 (49–56). At 25, 2 waits in its place
        // for the crane with the outfeed of four; with the outfeed of one nothing is released yet.
        foreach (var (cap, want) in new[] { (1, "28 42 49 56"), (4, "28 42 49 56") })
        {
            var c3 = CraneStore("0 1 2 3", 400, slots: false, outfeedCapacity: cap);
            c3.ResourceTeams[0].Travel = TravelKind.Abstract;
            foreach (var id in new[] { "infeed", "bank" }) c3.Elements.Find(e => e.Id == id).Set("transportBy.travelTime", "Constant~3");
            var m3 = BuildCrane(c3);
            var bank3 = (ResequencingBuffer)m3.Find("bank");
            var at = new List<string>();
            int waitingAt25 = -1;
            m3.Find("sink").ItemEntered += (e, it) => at.Add(T(m3.Clock.GetSimulationTime()));
            m3.StartModel();
            m3.Clock.ScheduleEvent(new ActionEvent(() =>
            {
                waitingAt25 = 0;
                for (int lane = 0; lane < bank3.Lanes; lane++)
                    foreach (var it in bank3.ItemsOnLane(lane)) if (bank3.IsLeaving(it)) waitingAt25++;
            }), 25);
            m3.Clock.AdvanceClock(400);
            Check(string.Join(" ", at) == want, $"outfeed of {cap}: one crane, its moves in turn: {string.Join(" ", at)} (expected {want})");
            Check(waitingAt25 == (cap == 1 ? 0 : 1), $"outfeed of {cap}: released fronts waiting in their places for the crane at 25: {waitingAt25}");
        }
    }

    static void TestResequencingBankCraneTurn()
    {
        // one lane of 3 places: body seq 1 comes through the infeed and its crane (set off at 0, its place and turn taken
        // then: load 0–2, 10 m to its place, set down 12–14); body seq 2 enters straight from a second source at 1 and is
        // alone in the lane. Seq 1 keeps its turn: it goes ahead of seq 2 when it comes at 14, is the expected front and
        // leaves at once, then 2 — appended behind 2, the expected 1 would never reach the front.
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 5, MaxSimulationTime = 100 };
        c.Network = new NetworkConfig();
        c.Network.Nodes.Add(NetworkNodeConfig.Of("in", 0, 0, 0));
        c.Network.Nodes.Add(NetworkNodeConfig.Of("bank", 10, 0, 2));
        for (int k = 0; k < 3; k++) c.Network.Nodes.Add(NetworkNodeConfig.Of("s" + k, 10, 2 * k, 0));
        ElementConfig Src(string id, string time, string seq)
        {
            var s = new ElementConfig(id, "Source", id);
            s.Set("mode", "Schedule");
            s.Set("arrivalsTable", new Dictionary<string, List<string>> { ["Time"] = new List<string> { time }, ["Name"] = new List<string> { "Body" }, ["Q"] = new List<string> { "1" } });
            s.Set("exitLabels", new List<string> { "seq = " + seq });
            return s;
        }
        var infeed = new ElementConfig("infeed", "Queue", "infeed");
        infeed.Set("capacity", 1); infeed.Set("location", "in"); infeed.Set("transportBy.team", "crane");
        var bank = new ElementConfig("bank", "ResequencingBuffer", "bank");
        bank.Set("lanes", 1); bank.Set("laneCapacity", 3); bank.Set("laneRule", "Shortest"); bank.Set("location", "bank");
        bank.Set("slotNodes", new List<string> { "s0", "s1", "s2" });
        c.Elements.Add(Src("src1", "0", "1")); c.Elements.Add(Src("src2", "1", "2")); c.Elements.Add(infeed); c.Elements.Add(bank);
        c.Elements.Add(new ElementConfig("sink", "Sink", "sink"));
        c.Connections.Add(new ConnectionConfig("src1", "infeed", "General"));
        c.Connections.Add(new ConnectionConfig("infeed", "bank", "General"));
        c.Connections.Add(new ConnectionConfig("src2", "bank", "General"));
        c.Connections.Add(new ConnectionConfig("bank", "sink", "General"));
        var team = new ResourceTeamConfig { Id = "crane", Name = "crane", Travel = TravelKind.Straight, Speed = 1, HomeNode = "in" };
        team.Members.Add(new ResourceMemberConfig { Name = "Crane 1", LoadTime = 2, UnloadTime = 2 });
        c.ResourceTeams.Add(team);
        var model = BuildCrane(c);
        var b = (ResequencingBuffer)model.Find("bank");
        var sinkIn = new List<string>();
        model.Find("sink").ItemEntered += (e, it) => sinkIn.Add(it.GetLabelOrDefault("seq", 0) + "@" + T(model.Clock.GetSimulationTime()));
        model.StartModel();
        model.Clock.AdvanceClock(100);
        Check(string.Join(" ", sinkIn) == "1@14 2@14", "the body carried in keeps its turn: " + string.Join(" ", sinkIn));
        Check(b.ReleasedInSequence == 2, $"both in sequence ({b.ReleasedInSequence})");
    }

    /// <summary>Emits given items at given times; keeps refused ones and offers them again (any of them on request).</summary>
    sealed class Emitter : Element
    {
        readonly List<Item> held = new List<Item>();
        public Emitter(SimClock c, string name) : base(name, c) { StatsCollector.TracksContent = false; }

        public Item At(double t, string type, params (string label, string value)[] labels)
        {
            var it = new Item(t);
            it.SetId(type, 0, 0);
            foreach (var l in labels) it.SetLabelValue(l.label, l.value);
            simClock.ScheduleEvent(new ActionEvent(() =>
            {
                held.Add(it);
                if (GetOutput() != null && GetOutput().SendItem(it, this)) held.Remove(it);
            }), t);
            return it;
        }

        public override bool SendHeldItem(Item item)
        {
            if (!held.Contains(item) || !GetOutput().SendItem(item, this)) return false;
            held.Remove(item);
            return true;
        }

        public override bool Unblock()
        {
            bool any = false;
            foreach (var it in held.ToArray())
                if (GetOutput().SendItem(it, this)) { held.Remove(it); any = true; }
            return any;
        }

        public int Held => held.Count;
        public override int GetQueueLength() => held.Count;
        public override int GetFreeCapacity() => 0;
        public override bool CheckAvailability(Item i) => false;
        public override bool Receive(Item i) => false;
    }

    /// <summary>Downstream that records what arrives and when; refuses while closed.</summary>
    sealed class Collector : Element
    {
        public readonly List<Item> Got = new List<Item>();
        public readonly List<double> At = new List<double>();
        public bool Open = true;
        public Collector(SimClock c, string name = "Collector") : base(name, c) { }
        public void OpenNow() { Open = true; GetInput().NotifyAvailable(this); }
        public override bool Receive(Item i) { if (!Open) return false; Got.Add(i); At.Add(simClock.GetSimulationTime()); return true; }
        public override bool CheckAvailability(Item i) => Open;
        public override bool Unblock() => false;
        public override int GetQueueLength() => 0;
        public override int GetFreeCapacity() => Open ? 1 : 0;
    }

    static IRandomSampler C(double v) => new ConstantRandomProcess(v);

    sealed class Rig
    {
        public SimClock Clock;
        public SequencingStation St;
        public Emitter Orders, Carriers, Pieces;
        public ItemsQueue Stock;
        public SimList List;
        public ListLink ListLink;
        public Collector Out;
        public Sink OrderSink;
        public List<Element> All = new List<Element>();

        public void Start()
        {
            foreach (var e in All) e.Start();
            ListLink?.Reset(); List?.Reset();
            ListLink?.Start();
        }
    }

    /// <summary>Carriers → station → collector; orders → port "orders" (served → a sink); pieces → queue → list → port
    /// "pieces" (on demand) unless <paramref name="piecesByLink"/>.</summary>
    static Rig Build(Action<SequencingStation> setup, bool piecesByLink = false, bool orderSink = true)
    {
        var r = new Rig { Clock = new SimClock(1) };
        r.St = new SequencingStation("Seq", r.Clock);
        setup?.Invoke(r.St);
        r.Orders = new Emitter(r.Clock, "Orders");
        r.Carriers = new Emitter(r.Clock, "Carriers");
        r.Pieces = new Emitter(r.Clock, "Pieces");
        r.Out = new Collector(r.Clock);
        GeneralLink.CreateLink(r.Carriers, new List<Element> { r.St });
        GeneralLink.CreateLink(r.St, new List<Element> { r.Out });
        GeneralLink.CreateLink(r.Orders, new List<Element> { r.St.GetPort(SequencingStation.PortOrders) });
        if (orderSink)
        {
            r.OrderSink = new Sink("OrderSink", r.Clock);
            GeneralLink.CreateLink(r.St.GetPort(SequencingStation.PortOrders), new List<Element> { r.OrderSink });
            r.All.Add(r.OrderSink);
        }
        if (piecesByLink)
            GeneralLink.CreateLink(r.Pieces, new List<Element> { r.St.GetPort(SequencingStation.PortPieces) });
        else
        {
            r.Stock = new ItemsQueue(1000, "Stock", r.Clock);
            GeneralLink.CreateLink(r.Pieces, new List<Element> { r.Stock });
            r.List = new SimList("stock", r.Clock);
            r.ListLink = new ListLink(r.List);
            r.ListLink.AddOrigin(r.Stock);
            r.ListLink.AddPuller(r.St.GetPort(SequencingStation.PortPieces));
            r.All.Add(r.Stock);
        }
        r.All.AddRange(new Element[] { r.St, r.Orders, r.Carriers, r.Pieces, r.Out });
        r.Start();
        return r;
    }

    static (string, string)[] Order(int vehicle, string reference, double callOff)
    {
        var l = new List<(string, string)> { ("vehicle", vehicle.ToString()), ("callOffTime", callOff.ToString(System.Globalization.CultureInfo.InvariantCulture)) };
        if (reference != null) l.Add(("reference", reference));
        return l.ToArray();
    }

    static Dictionary<string, double> Metrics(IElementMetrics e)
    {
        var d = new Dictionary<string, double>();
        e.ReportMetrics((k, v) => d[k] = v);
        return d;
    }

    // ── tests ────────────────────────────────────────────────────────────

    static void TestTimeline()
    {
        var r = Build(s =>
        {
            s.CarrierCapacity = 3;
            s.PrepareTime = C(5); s.PickTime = C(2); s.PlaceTime = C(1); s.GapTime = C(4); s.CloseTime = C(3);
        });
        r.Carriers.At(0, "Wagon");
        r.Pieces.At(0, "Part", ("sku", "A"));
        r.Pieces.At(0, "Part", ("sku", "B"));
        r.Orders.At(0, "Order", Order(1, "A", 0));
        r.Orders.At(10, "Order", Order(2, "B", 10));
        r.Orders.At(20, "Order", Order(3, null, 20));   // no reference: an empty slot
        r.Clock.AdvanceClock(100);

        // Lot of 3 ready at 20 → prepare 20–25 → A taken at 25 (list pull, no wait), 2 + 1 → placed 28;
        // B placed 31; gap 31–35; close 35–38.
        Check(r.Out.Got.Count == 1, "one carrier out");
        Near(r.Out.At[0], 38, "carrier leaves");
        Item w = r.Out.Got[0];
        Check(w.subItems != null && w.subItems.Count == 2, "two pieces in the carrier");
        Near(w.subItems[0].GetLabelOrDefault("slot", -1), 0, "piece A in slot 0");
        Near(w.subItems[1].GetLabelOrDefault("slot", -1), 1, "piece B in slot 1");
        Check(w.subItems[0].GetLabelText("sku") == "A" && w.subItems[1].GetLabelText("sku") == "B", "pieces in sequence");
        Near(w.subItems[1].GetLabelOrDefault("vehicle", -1), 2, "order labels copied to the piece");
        Near(w.GetLabelOrDefault("firstVehicle", -1), 1, "firstVehicle");
        Near(w.GetLabelOrDefault("lastVehicle", -1), 3, "lastVehicle");
        Near(w.GetLabelOrDefault("pieces", -1), 2, "pieces label");
        Near(w.GetLabelOrDefault("gaps", -1), 1, "gaps label");
        Near(w.GetLabelOrDefault("closeTime", -1), 38, "closeTime label");

        var m = Metrics(r.St);
        Near(m[ResultMetrics.Carriers], 1, "carriers");
        Near(m[ResultMetrics.Pieces], 2, "pieces");
        Near(m[ResultMetrics.Gaps], 1, "gaps");
        Near(m[ResultMetrics.StockOuts], 0, "no stock-out (list hand-over is immediate)");
        Near(m[ResultMetrics.OrderWaitAvg], (28 + 21 + 15) / 3.0, "order wait avg (28, 21, 15)");
        Near(m[ResultMetrics.OrderWaitMax], 28, "order wait max");
        Near(m[ResultMetrics.LotWaitAvg], 20, "lot wait (oldest order 0 → start 20)");

        // Statistics through the links: carriers, served orders, consumed pieces.
        Near(r.St.GetStatsInputCount(), 1, "station input (carriers)");
        Near(r.St.GetStatsOutputCount(), 1, "station output");
        Near(r.St.GetStatsStayTimeMean(), 38, "carrier stay");
        Element op = r.St.OrderPort, pp = r.St.PiecePort;
        Near(op.GetStatsInputCount(), 3, "order port in"); Near(op.GetStatsOutputCount(), 3, "order port out");
        Near(op.GetStatsContentCurrent(), 0, "order port empty");
        Near(op.GetStatsStayTimeMean(), (28 + 21 + 15) / 3.0, "order stay = order wait");
        Near(r.OrderSink.GetStatsInputCount(), 3, "served orders reach the sink");
        Near(pp.GetStatsInputCount(), 2, "piece port in"); Near(pp.GetStatsOutputCount(), 2, "piece port out");
        Near(pp.GetStatsContentCurrent(), 0, "piece port empty");
        Near(r.Stock.GetStatsOutputCount(), 2, "stock queue out");
        Near(r.St.GetTimeInState(SequencingStation.WAITING), 20, "WAITING for the lot 0–20");
        Near(r.St.GetTimeInState(ElementState.PROCESSING), 18, "PROCESSING 20–38");
        Near(r.St.GetTimeInState(ElementState.IDLE), 62, "IDLE after 38");
    }

    static void TestStockOut()
    {
        var r = Build(s => { s.CarrierCapacity = 1; s.PickTime = C(2); s.PlaceTime = C(1); });
        r.Carriers.At(0, "Wagon");
        r.Orders.At(0, "Order", Order(1, "C", 0));
        r.Pieces.At(30, "Part", ("sku", "D"));
        r.Pieces.At(50, "Part", ("sku", "C"));
        r.Clock.AdvanceClock(40);
        var m40 = Metrics(r.St);
        Near(m40[ResultMetrics.StockOuts], 1, "a stock-out under way counts");
        Near(m40[ResultMetrics.StockOutTime], 40, "its time so far");
        Check(r.St.CurrentState == SequencingStation.WAITING_FOR_MATERIAL, "WAITING_FOR_MATERIAL");
        r.Clock.AdvanceClock(100);
        // C arrives at 50 → 2 + 1 → placed 53, close 0 → leaves 53.
        Near(r.Out.At.Single(), 53, "carrier leaves");
        var m = Metrics(r.St);
        Near(m[ResultMetrics.StockOuts], 1, "one stock-out");
        Near(m[ResultMetrics.StockOutTime], 50, "stock-out time 0–50");
        Near(r.St.GetTimeInState(SequencingStation.WAITING_FOR_MATERIAL), 50, "WAITING_FOR_MATERIAL 50");
        Near(m[ResultMetrics.OrderWaitAvg], 53, "order wait");
        Check(r.Stock.GetQueueLength() == 1 && r.List.Count == 1, "piece D stays in stock (listed)");
    }

    static void TestBufferByLink()
    {
        var r = Build(s => { s.CarrierCapacity = 2; s.PickTime = C(1); s.PiecePort.Capacity = -1; }, piecesByLink: true, orderSink: false);
        r.Carriers.At(0, "Wagon");
        r.Pieces.At(0, "Part", ("sku", "B"));
        r.Pieces.At(0, "Part", ("sku", "A"));
        r.Pieces.At(0, "Part", ("sku", "Z"));
        r.Orders.At(0, "Order", Order(1, "A", 0));
        r.Orders.At(0, "Order", Order(2, "B", 0));
        r.Clock.AdvanceClock(10);
        Near(r.Out.At.Single(), 2, "two picks of 1");
        var w = r.Out.Got[0];
        Check(w.subItems[0].GetLabelText("sku") == "A" && w.subItems[1].GetLabelText("sku") == "B", "drawn by reference, in order sequence");
        Check(r.St.PiecePort.Count == 1, "Z stays in the buffer");
        Element op = r.St.OrderPort;
        Near(op.GetStatsOutputCount(), 2, "served orders end at the port (unwired: ConsumeLink)");
        Near(op.GetStatsContentCurrent(), 0, "order port content back to 0");
    }

    static void TestBlocked()
    {
        var r = Build(s => { s.CarrierCapacity = 1; s.CloseTime = C(4); });
        var d = new ResourceDispatcher("ops", r.Clock);
        var opr = new TaskExecutor("Op", r.Clock); opr.Start(); d.Add(opr); d.Start();
        r.St.Resources = new StationResources(d) { Release = ProcessRelease.ItemLeaves };
        r.Out.Open = false;
        r.Carriers.At(0, "Wagon");
        r.Orders.At(0, "Order", Order(1, null, 0));
        r.Clock.ScheduleEvent(new ActionEvent(() => r.Out.OpenNow()), 100);
        r.Clock.AdvanceClock(200);
        Near(r.Out.At.Single(), 100, "sent when the output opens");
        Near(r.St.GetTimeInState(ElementState.BLOCKED), 96, "BLOCKED 4–100");
        Near(opr.GetTimeInState(ResourceStates.HELD), 96, "operator HELD while blocked");
        Check(opr.IsAvailable, "operator free after the carrier left");
    }

    static void TestMaxWait()
    {
        var r = Build(s => { s.CarrierCapacity = 3; s.OldestOrderMaxWait = 15; s.WaitForFullCarrier = false; s.PickTime = C(1); });
        r.Carriers.At(0, "Wagon");
        r.Pieces.At(0, "Part", ("sku", "A"));
        r.Orders.At(0, "Order", Order(1, "A", 0));
        r.Clock.AdvanceClock(100);
        // Oldest order waited 15 at t = 15 → start, A picked 15–16, no more orders → close → leaves 16.
        Near(r.Out.At.Single(), 16, "partial carrier leaves");
        Near(r.Out.Got[0].GetLabelOrDefault("pieces", -1), 1, "one piece");
        Near(Metrics(r.St)[ResultMetrics.LotWaitAvg], 15, "lot wait = max wait");
    }

    static void TestOldestOrderRule()
    {
        double[] Run3(bool oldest)
        {
            var clock = new SimClock(1);
            var d = new ResourceDispatcher("ops", clock);
            if (oldest) d.RequestOrder = ListQuery.All.OrderBy("oldestItemTime");
            var opr = new TaskExecutor("Op", clock);
            var stations = new List<SequencingStation>();
            var outs = new List<Collector>();
            var all = new List<Element>();
            Emitter carriers = new Emitter(clock, "Carriers");
            var orderEmitters = new List<Emitter>();
            for (int i = 0; i < 3; i++)
            {
                var st = new SequencingStation("S" + (i + 1), clock) { CarrierCapacity = 1, PrepareTime = C(10) };
                st.Resources = new StationResources(d);
                var cs = new Emitter(clock, "C" + i); var os = new Emitter(clock, "O" + i); var o = new Collector(clock, "Out" + i);
                GeneralLink.CreateLink(cs, new List<Element> { st });
                GeneralLink.CreateLink(os, new List<Element> { st.GetPort(SequencingStation.PortOrders) });
                GeneralLink.CreateLink(st, new List<Element> { o });
                stations.Add(st); outs.Add(o); orderEmitters.Add(os);
                all.AddRange(new Element[] { st, cs, os, o });
                cs.At(0, "Wagon");
            }
            foreach (var e in all) e.Start();
            opr.Start(); d.Add(opr); d.Start();
            orderEmitters[0].At(0, "Order", Order(1, null, 0));
            orderEmitters[1].At(2, "Order", Order(2, null, 2));
            orderEmitters[2].At(3, "Order", Order(3, null, 0.5));   // arrives last, but called off first among the waiting
            clock.AdvanceClock(100);
            return outs.Select(o => o.At.Single()).ToArray();
        }
        var fifo = Run3(false);
        var old = Run3(true);
        // S1 holds the operator 0–10. Waiting at 10: S2 (asked at 2, oldest order 2), S3 (asked at 3, oldest 0.5).
        Check(fifo.SequenceEqual(new double[] { 10, 20, 30 }), "FIFO: S2 then S3 — " + string.Join(",", fifo));
        Check(old.SequenceEqual(new double[] { 10, 30, 20 }), "oldestItemTime: S3 then S2 — " + string.Join(",", old));
    }

    static void TestPieceScope()
    {
        var r = Build(s => { s.CarrierCapacity = 2; s.PrepareTime = C(3); s.PickTime = C(2); s.PlaceTime = C(1); s.OperatorScope = SequencingOperatorScope.Piece; });
        var d = new ResourceDispatcher("ops", r.Clock);
        var opr = new TaskExecutor("Op", r.Clock); opr.Start(); d.Add(opr); d.Start();
        r.St.Resources = new StationResources(d);
        r.Carriers.At(0, "Wagon");
        r.Pieces.At(0, "Part", ("sku", "A")); r.Pieces.At(0, "Part", ("sku", "A"));
        r.Orders.At(0, "Order", Order(1, "A", 0)); r.Orders.At(0, "Order", Order(2, "A", 0));
        r.Clock.AdvanceClock(50);
        Near(r.Out.At.Single(), 9, "3 + 2 × 3");
        Near(opr.TasksDone, 2, "one operator task per piece");
        Near(opr.GetTimeInState(ElementState.PROCESSING), 6, "operator busy only for the pieces");
    }

    static void TestExpressions()
    {
        var r = Build(s =>
        {
            s.CarrierCapacity = 3; s.PickTime = C(1);
            s.ExtraTime = new SimuLean.Expressions.ExpressionSampler("sku == 'X' ? 35 : 0");
            s.Applies = SimuLean.Expressions.Expression.Parse("item.reference != 'NONE'");
        });
        r.Carriers.At(0, "Wagon");
        r.Pieces.At(0, "Part", ("sku", "X")); r.Pieces.At(0, "Part", ("sku", "Y"));
        r.Orders.At(0, "Order", Order(1, "X", 0)); r.Orders.At(0, "Order", Order(2, "NONE", 0)); r.Orders.At(0, "Order", Order(3, "Y", 0));
        r.Clock.AdvanceClock(100);
        // X: 1 + 35; NONE: gap 0; Y: 1 → leaves 37.
        Near(r.Out.At.Single(), 37, "extra time for X only");
        Near(Metrics(r.St)[ResultMetrics.Gaps], 1, "NONE does not apply");
    }

    static void TestFactory()
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = 1000 };
        ElementConfig Sched(string id, params (double t, string name, (string, string)[] labels)[] rows)
        {
            var table = new Dictionary<string, List<string>> { ["Time"] = new List<string>(), ["Name"] = new List<string>(), ["Q"] = new List<string>() };
            foreach (var row in rows) foreach (var l in row.labels) if (!table.ContainsKey(l.Item1)) table[l.Item1] = new List<string>();
            foreach (var row in rows)
            {
                table["Time"].Add(row.t.ToString(System.Globalization.CultureInfo.InvariantCulture));
                table["Name"].Add(row.name); table["Q"].Add("1");
                foreach (var col in table.Keys.Where(k => k != "Time" && k != "Name" && k != "Q"))
                    table[col].Add(row.labels.FirstOrDefault(l => l.Item1 == col).Item2 ?? "");
            }
            var e = new ElementConfig(id, "Source", id);
            e.Set("mode", "Schedule");
            e.Set("arrivalsTable", table);
            return e;
        }
        c.Elements.Add(Sched("orders", (0, "Order", Order(1, "A", 0)), (10, "Order", Order(2, "B", 10))));
        c.Elements.Add(Sched("pieces", (0, "Part", new[] { ("sku", "A") }), (0, "Part", new[] { ("sku", "B") })));
        c.Elements.Add(Sched("wagons", (0, "Wagon", new (string, string)[0])));
        var q = new ElementConfig("stock", "Queue", "stock"); q.Set("capacity", 100); c.Elements.Add(q);
        var st = new ElementConfig("seq", SequencingStationBuilder.TypeName, "seq");
        st.Settings = new SequencingStationSettings { CarrierCapacity = 2, PickTime = SamplerSettings.Constant(2), CloseTime = SamplerSettings.Constant(1) };
        c.Elements.Add(st);
        c.Elements.Add(new ElementConfig("out", "Sink", "out"));
        c.Elements.Add(new ElementConfig("served", "Sink", "served"));
        c.Lists.Add(new ListConfig { Id = "stockList", Name = "stockList" });
        c.Connections.Add(new ConnectionConfig("wagons", "seq"));
        c.Connections.Add(new ConnectionConfig("seq", "out"));
        var pi = new ConnectionConfig("orders", "seq", "PortInput"); pi.Port = "orders"; c.Connections.Add(pi);
        var po = new ConnectionConfig("seq", "served", "PortOutput"); po.Port = "orders"; c.Connections.Add(po);
        c.Connections.Add(new ConnectionConfig("pieces", "stock"));
        c.Connections.Add(new ConnectionConfig("stock", "stockList", "PushToList"));
        var pull = new ConnectionConfig("stockList", "seq", "PullFromList"); pull.Query = ""; pull.Port = "pieces";
        c.Connections.Add(pull);

        var clock = new SimClock(7);
        var f = new SimuLean.Headless.HeadlessModelFactory(clock);
        var els = f.BuildModel(c);
        var seq = (SequencingStation)els["seq"];
        Check(seq.CarrierCapacity == 2 && seq.PickTime != null && seq.PlaceTime == null, "settings decoded");
        f.StartModel();
        clock.AdvanceClock(1000);
        // Lot of 2 at 10: A 10–12, B 12–14, close 14–15.
        Near(els["out"].GetStatsInputCount(), 1, "carrier out");
        Near(els["out"].GetStatsStayTimeMean() + 0, 0, "sink");
        Near(seq.GetStatsStayTimeMean(), 15, "carrier stay 0–15");
        Near(els["served"].GetStatsInputCount(), 2, "served orders to the sink (PortOutput)");
        Near(seq.PiecesPlaced, 2, "pieces pulled from the list (PullFromList, port pieces)");

        // Round trip of the settings.
        var e2 = new ElementConfig("x", SequencingStationBuilder.TypeName, "x");
        e2.Settings = new SequencingStationSettings
        {
            CarrierCapacity = 5, LotSize = 3, OldestOrderMaxWait = 60, OperatorScope = SequencingOperatorScope.Piece, PieceStock = -1,
            Applies = "reference != ''", GapTime = SamplerSettings.Uniform(1, 2),
        };
        var b = SequencingStationBuilder.Build(e2, new SimClock(1), null);
        Check(b.CarrierCapacity == 5 && b.LotSize == 3 && b.OldestOrderMaxWait == 60 && b.OperatorScope == SequencingOperatorScope.Piece
              && b.PiecePort.Capacity == -1 && b.Applies != null && b.GapTime != null && b.PrepareTime == null, "round trip");

        // the same settings through the factory (its max-wait pass read the key 'maxWait' of every element)
        var c2 = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 10 };
        c2.Elements.Add(e2);
        Check(((SequencingStation)new SimuLean.Headless.HeadlessModelFactory(new SimClock(1)).BuildModel(c2)["x"]).OldestOrderMaxWait == 60,
              "the factory builds a sequencing station with a max wait of the oldest order");

        var results = RunResults.Capture(f, "seq");
        var so = results.Find(ResultScope.Element, "seq");
        Check(so != null && so.TryGet(ResultMetrics.Carriers, out double carriers) && carriers == 1, "RunResults reports the station's own metrics");
    }
}
