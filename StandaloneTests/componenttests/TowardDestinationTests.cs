// Destination routing (TowardDestinationStrategy): the output on the shortest route to the element an item's label names.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean;
using SimuLean.Headless;
using SimuLean.Logic;
using SimuLean.Optimization;
using SimuLean.Resources;
using SimuLean.Serialization;

static partial class Program
{
    static ElementConfig DCfg(string id, string type) => new ElementConfig(id, type, id);

    static ElementConfig DLane(string id, double length, double speed = 1)
    {
        var e = DCfg(id, "LengthLimitedQueue");
        e.Set("laneLengths", new[] { length });
        e.Set("speed", speed);
        return e;
    }

    static ElementConfig DJunction(string id, int capacity = 100)
    {
        var e = DCfg(id, "Queue");
        e.Set("capacity", capacity);
        return e;
    }

    static void Toward(ElementConfig e, bool requireRoom = false, double loadWeight = 0, int fallback = -1, string label = null)
    {
        e.Set("outputStrategy.strategyType", "TowardDestination");
        if (label != null) e.Set("outputStrategy.destinationLabel", label);
        e.Set("outputStrategy.requireRoom", requireRoom);
        e.Set("outputStrategy.loadWeight", loadWeight);
        e.Set("outputStrategy.fallbackOutput", fallback);
    }

    // a source releasing one item per time, its label 'dest' (or the label given) from the table
    static ElementConfig DArrivals(string id, double[] times, string[] dests, string label = "dest")
    {
        var src = DCfg(id, "Source");
        src.Set("mode", "Schedule");
        src.Set("arrivalsTable", new Dictionary<string, List<string>>
        {
            ["Time"] = times.Select(t => t.ToString(CultureInfo.InvariantCulture)).ToList(),
            ["Name"] = times.Select(_ => "P").ToList(),
            ["Q"] = times.Select(_ => "1").ToList(),
            [label] = dests.ToList(),
        });
        return src;
    }

    static void DConnect(SimulationConfig c, params string[] pairs)
    {
        foreach (string p in pairs)
        {
            var ab = p.Split('>');
            c.Connections.Add(new ConnectionConfig(ab[0], ab[1], "General"));
        }
    }

    // src -> J0; J0 -> L1 (10 m) -> J1, J0 -> L2 (3 m) -> J2; J1 -> L3 (2 m) -> D, J1 -> L6 (1 m) -> E;
    // J2 -> L4 (12 m) -> D, J2 -> L5 (1 m) -> E. From J0: D is 12 m by L1, 15 by L2; E is 11 by L1, 4 by L2.
    static SimulationConfig GridModel(string[] dests, double[] times = null)
    {
        times = times ?? dests.Select((_, i) => (double)i).ToArray();
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 500 };
        c.Elements.Add(DArrivals("src", times, dests));
        foreach (string j in new[] { "J0", "J1", "J2" }) { var e = DJunction(j); Toward(e); c.Elements.Add(e); }
        c.Elements.Add(DLane("L1", 10)); c.Elements.Add(DLane("L2", 3)); c.Elements.Add(DLane("L3", 2));
        c.Elements.Add(DLane("L4", 12)); c.Elements.Add(DLane("L5", 1)); c.Elements.Add(DLane("L6", 1));
        c.Elements.Add(DCfg("D", "Sink")); c.Elements.Add(DCfg("E", "Sink"));
        DConnect(c, "src>J0", "J0>L1", "J0>L2", "L1>J1", "L2>J2", "J1>L3", "J1>L6", "J2>L4", "J2>L5", "L3>D", "L6>E", "L4>D", "L5>E");
        return c;
    }

    // which lanes each sink's items passed, in order of arrival: "D:L1,L3" per item
    static List<string> Paths(SimulationConfig c, double until = 500, Action<HeadlessModelFactory> before = null)
    {
        var model = new HeadlessModelFactory(new SimClock(1), enableLogging: false);
        model.BuildModel(c);
        var passed = new Dictionary<Item, List<string>>();
        var arrived = new List<string>();
        foreach (var e in c.Elements.Where(e => e.Type == "LengthLimitedQueue"))
            model.Find(e.Id).ItemEntered += (el, it) => { if (!passed.TryGetValue(it, out var l)) passed[it] = l = new List<string>(); l.Add(el.Name); };
        foreach (var e in c.Elements.Where(e => e.Type == "Sink" || e.Type == "MultiServer"))
            model.Find(e.Id).ItemEntered += (el, it) => arrived.Add(el.Name + ":" + string.Join(",", passed.TryGetValue(it, out var l) ? l : new List<string>()));
        before?.Invoke(model);
        model.StartModel();
        model.Clock.AdvanceClock(until);
        return arrived;
    }

    static void TestTowardDestinationGrid()
    {
        var paths = Paths(GridModel(new[] { "D", "E", "D", "E" }));
        Check(paths.Count == 4, "every item arrives: " + string.Join(" | ", paths));
        Check(paths.Count(p => p == "D:L1,L3") == 2 && paths.Count(p => p == "E:L2,L5") == 2,
              "each item at its own sink by the shortest route (D: L1 + L3 = 12 m; E: L2 + L5 = 4 m): " + string.Join(" | ", paths));

        // the distances themselves, read from the model's route graph (a lane counts its length, a junction 0)
        var model = new HeadlessModelFactory(new SimClock(1), enableLogging: false);
        model.BuildModel(GridModel(new[] { "D" }));
        var routes = DestinationRoutes.Of(model.Clock.Context);
        Element J0 = model.Find("J0"), L1 = model.Find("L1"), L2 = model.Find("L2"), D = model.Find("D"), E = model.Find("E");
        Near(routes.Distance(J0, L1, D), 12, "J0 by L1 to D");
        Near(routes.Distance(J0, L2, D), 15, "J0 by L2 to D");
        Near(routes.Distance(J0, L2, E), 4, "J0 by L2 to E");
        Near(routes.Distance(model.Find("L3"), D, D), 0, "an output that is the destination: 0");
        Check(double.IsPositiveInfinity(routes.Distance(model.Find("L5"), E, D)), "no route from E's lane to D");
        Check(!model.Clock.Context.ModelWarnings.Any(w => w.Contains("label dest") || w.Contains("Label dest")),
              "no warning: every destination known at build is reached: " + string.Join(" | ", model.Clock.Context.ModelWarnings));

        // the logic viewer's sentence for the routing site
        var c = GridModel(new[] { "D" });
        Toward(c.Elements.First(e => e.Id == "J0"), requireRoom: true, loadWeight: 2, fallback: 1);
        var routing = ModelLogic.Of(c).Find("J0").Decisions.First(d => d.Site == "routing");
        Check(routing.Sentence.Contains("toward item.dest by the shortest route") && routing.Sentence.Contains("+ 2 m per item on the output")
              && routing.Sentence.Contains("only outputs with room") && routing.Sentence.Contains("else output number 1"), "the sentence: " + routing.Sentence);
        Check(routing.Reads.Contains("item.dest"), "it reads item.dest: " + string.Join(", ", routing.Reads));
        var plain = ModelLogic.Of(GridModel(new[] { "D" })).Find("J1").Decisions.First(d => d.Site == "routing");
        Check(plain.Sentence.Contains("waits for the best output") && !plain.Sentence.Contains("else output"), "the default: " + plain.Sentence);
    }

    // src -> J0 -> R1 (5 m) -> J1; J1 -> R2 (5 m) -> J0 (the ring), J1 -> Spur (1 m, one item) -> M (20 each) -> out
    static SimulationConfig RingModel(bool requireRoom, int fallback, string[] dests)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 400 };
        c.Elements.Add(DArrivals("src", dests.Select(_ => 0.0).ToArray(), dests));
        c.Elements.Add(DJunction("J0"));
        var j1 = DJunction("J1", 1);
        Toward(j1, requireRoom, 0, fallback);
        c.Elements.Add(j1);
        c.Elements.Add(DLane("R1", 5)); c.Elements.Add(DLane("R2", 5));
        var spur = DLane("Spur", 1);
        spur.Set("maxItems", 1);
        c.Elements.Add(spur);
        var m = DCfg("M", "MultiServer");
        m.Set("capacity", 1);
        m.Set("delayStrategy", SamplerSettings.Constant(20));
        c.Elements.Add(m);
        c.Elements.Add(DCfg("out", "Sink"));
        c.Elements.Add(DCfg("X", "Sink"));   // in the model, connected to nothing
        DConnect(c, "src>J0", "J0>R1", "R1>J1", "J1>R2", "J1>Spur", "R2>J0", "Spur>M", "M>out");
        return c;
    }

    static void TestTowardDestinationRingWithFallback()
    {
        // requireRoom: while the spur is full the items go round the ring and try again; all four reach M
        var lapsR2 = 0;
        var ring = Paths(RingModel(true, 0, new[] { "M", "M", "M", "M" }), 400,
                         m => m.Find("R2").ItemEntered += (el, it) => lapsR2++);
        Check(ring.Count(p => p.StartsWith("M:")) == 4, "every item reaches M: " + string.Join(" | ", ring));
        Check(lapsR2 > 0, $"items went round the ring while the spur was full ({lapsR2} laps)");

        // waiting instead (requireRoom off): the items wait at J1 for the spur, nobody goes round
        var waits = 0;
        var wait = Paths(RingModel(false, 0, new[] { "M", "M", "M", "M" }), 400,
                         m => m.Find("R2").ItemEntered += (el, it) => waits++);
        Check(wait.Count(p => p.StartsWith("M:")) == 4 && waits == 0, $"waiting: every item reaches M without a lap ({waits} laps): " + string.Join(" | ", wait));

        // no route at all (X is connected to nothing): the fallback output, the ring, for ever — and no warning
        var model = new HeadlessModelFactory(new SimClock(1), enableLogging: false);
        model.BuildModel(RingModel(true, 0, new[] { "X" }));
        int laps = 0;
        model.Find("R2").ItemEntered += (el, it) => laps++;
        model.StartModel();
        model.Clock.AdvanceClock(100);
        Check(laps >= 5, $"an item bound nowhere recirculates by the fallback output ({laps} laps in 100)");
        Check(!model.Clock.Context.ModelWarnings.Any(w => w.Contains("dest")), "a fallback: no warning: " + string.Join(" | ", model.Clock.Context.ModelWarnings));

        // a fallback that names no output fails the build
        try
        {
            new HeadlessModelFactory(new SimClock(1), enableLogging: false).BuildModel(RingModel(true, 2, new[] { "M" }));
            Check(false, "fallbackOutput 2 of 2 outputs fails the build");
        }
        catch (FormatException e) { Check(e.Message.Contains("fallbackOutput = 2") && e.Message.Contains("J1"), "the build names it: " + e.Message); }
    }

    static void TestTowardDestinationLoadWeight()
    {
        // J -> A (5 m) -> D, J -> B (8 m) -> D; D a closed gate, so the lanes keep what they take
        SimClock clock = new SimClock(1);
        var j = new ItemsQueue(100, "J", clock);
        var a = new LengthLimitedQueue("A", clock, 5.0) { Gap = 0 };
        var b = new LengthLimitedQueue("B", clock, 8.0) { Gap = 0 };
        var d = new ItemsQueue(10, "D", clock) { Gated = true };
        GeneralLink.CreateLink(j, new List<Element> { a, b });
        GeneralLink.CreateLink(a, new List<Element> { d });
        GeneralLink.CreateLink(b, new List<Element> { d });
        foreach (var e in new Element[] { j, a, b, d }) e.Start();
        d.SetCapacity(0);
        var outputs = new List<Element> { a, b };
        Item ToD() { var it = new Item(0); it.SetLabelText("dest", "D"); return it; }

        var byDistance = new TowardDestinationStrategy("dest", 0);
        var loaded = new TowardDestinationStrategy("dest", 2);
        Check(byDistance.SelectOutput(outputs, ToD(), j, null) == 0 && loaded.SelectOutput(outputs, ToD(), j, null) == 0, "empty lanes: the shorter, A");
        a.Receive(new Item(0));   // one item on A
        Check(byDistance.SelectOutput(outputs, ToD(), j, null) == 0, "weight 0: still A (5 < 8)");
        Check(loaded.SelectOutput(outputs, ToD(), j, null) == 0, "weight 2, one item on A: 5 + 2 = 7 < 8, A");
        a.Receive(new Item(0));
        Check(a.GetQueueLength() == 2, "two items on A");
        Check(loaded.SelectOutput(outputs, ToD(), j, null) == 1, "weight 2, two items on A: 5 + 4 = 9 > 8, B");
        b.Receive(new Item(0));
        Check(loaded.SelectOutput(outputs, ToD(), j, null) == 0, "one on B too: 9 vs 10, A again");

        // ties go to the first output in connection order
        var c2 = new SimClock(1);
        var j2 = new ItemsQueue(100, "J", c2);
        var p = new LengthLimitedQueue("P", c2, 6.0) { Speed = 1 };
        var q = new LengthLimitedQueue("Q", c2, 6.0) { Speed = 1 };
        var d2 = new Sink("D", c2);
        GeneralLink.CreateLink(j2, new List<Element> { p, q });
        GeneralLink.CreateLink(p, new List<Element> { d2 });
        GeneralLink.CreateLink(q, new List<Element> { d2 });
        foreach (var e in new Element[] { j2, p, q, d2 }) e.Start();
        var it2 = new Item(0); it2.SetLabelText("dest", "D");
        Check(new TowardDestinationStrategy().SelectOutput(new List<Element> { p, q }, it2, j2, null) == 0, "equal routes: the first in connection order");
        Check(new TowardDestinationStrategy().SelectOutput(new List<Element> { q }, it2, j2, null) == 0, "a subset of the outputs (those with room): its own indexes");
    }

    static void TestTowardDestinationMissingPathWarns()
    {
        // run time: items bound for an element no output reaches wait at the router; the model is warned once
        var c = GridModel(new[] { "E", "Lost", "Lost", "D" }, new[] { 0.0, 1, 2, 3 });
        c.Elements.Add(DCfg("Lost", "Sink"));
        var model = new HeadlessModelFactory(new SimClock(1), enableLogging: false);
        model.BuildModel(c);
        model.StartModel();
        model.Clock.AdvanceClock(100);
        var warnings = model.Clock.Context.ModelWarnings;
        Check(warnings.Count(w => w.Contains("no output leads to 'Lost'")) == 1 && warnings.Any(w => w.Contains("'J0'")),
              "one warning for the destination no output reaches, naming the element: " + string.Join(" | ", warnings));
        // the router is a FIFO queue: the first 'Lost' item at its head holds the 'D' item behind it
        Check(model.Find("J0").GetQueueLength() == 3 && model.Find("E").GetStatsInputCount() == 1 && model.Find("D").GetStatsInputCount() == 0,
              $"the items wait at the router, the one before them went on: J0 {model.Find("J0").GetQueueLength()}, E {model.Find("E").GetStatsInputCount()}");

        // an item without the label: no route, so it waits and the model is warned (once)
        var clock = new SimClock(1);
        var j = new ItemsQueue(10, "J", clock);
        var sink = new Sink("S", clock);
        GeneralLink.CreateLink(j, new List<Element> { sink });
        j.Start(); sink.Start();
        var toward = new TowardDestinationStrategy();
        Check(toward.SelectOutput(new List<Element> { sink }, new Item(0), j, null) == -1, "no label: no output");
        toward.SelectOutput(new List<Element> { sink }, new Item(0), j, null);
        Check(clock.Context.ModelWarnings.Count(w => w.Contains("has no label 'dest'")) == 1, "warned once: " + string.Join(" | ", clock.Context.ModelWarnings));
        var withFallback = new TowardDestinationStrategy("dest", 0, 0);
        Check(withFallback.SelectOutput(new List<Element> { sink }, new Item(0), j, null) == 0, "with a fallback output, it goes there");

        // build time: a value known at build that names no element, and one no routing reaches
        var built = new HeadlessModelFactory(new SimClock(1), enableLogging: false);
        var c2 = GridModel(new[] { "D", "Nowhere", "Lost2" });
        c2.Elements.Add(DCfg("Lost2", "Sink"));
        built.BuildModel(c2);
        var w2 = built.Clock.Context.ModelWarnings;
        Check(w2.Any(w => w.Contains("dest = 'Nowhere'") && w.Contains("names no element")), "a destination that is no element: " + string.Join(" | ", w2));
        Check(w2.Any(w => w.Contains("dest = 'Lost2'") && w.Contains("no routing toward it")), "a destination no routing reaches: " + string.Join(" | ", w2));
        Check(!w2.Any(w => w.Contains("'D'")), "D is reached: no warning about it");

        // a value only one of several routings cannot reach is no problem (items bound there need not pass it)
        var fine = new HeadlessModelFactory(new SimClock(1), enableLogging: false);
        fine.BuildModel(GridModel(new[] { "D", "E" }));
        Check(!fine.Clock.Context.ModelWarnings.Any(w => w.Contains("Label dest")), "every value is reached: no warning");
    }

    static void TestTowardDestinationDeterministic()
    {
        string[] dests = { "D", "E", "E", "D", "E", "D", "D", "E" };
        var first = Paths(GridModel(dests, dests.Select((_, i) => i * 0.5).ToArray()));
        var second = Paths(GridModel(dests, dests.Select((_, i) => i * 0.5).ToArray()));
        Check(first.SequenceEqual(second) && first.Count == dests.Length, "the same model, the same routes in the same order: " + string.Join(" | ", first));

        // no random draws: a seeded model whose other random uses draw the same with it as with the routing it replaces
        double[] Arrivals(string strategy)
        {
            var c = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = 50 };
            var src = DCfg("src", "Source");
            src.Set("mode", "InterArrival");
            src.Set("interArrivalDistribution", SamplerSettings.Exponential(1));
            src.Set("exitLabels", new List<string> { "dest = 'D'" });
            c.Elements.Add(src);
            var j = DJunction("J");
            j.Set("outputStrategy.strategyType", strategy);
            j.Set("outputStrategy.requireRoom", true);   // with room now, as the first available: the shorter A when it has room, else B
            c.Elements.Add(j);
            c.Elements.Add(DLane("A", 2)); c.Elements.Add(DLane("B", 4));
            c.Elements.Add(DCfg("D", "Sink"));
            DConnect(c, "src>J", "J>A", "J>B", "A>D", "B>D");
            var model = new HeadlessModelFactory(new SimClock(1), enableLogging: false);
            model.BuildModel(c);
            var times = new List<double>();
            model.Find("D").ItemEntered += (el, it) => times.Add(model.Clock.GetSimulationTime());
            model.StartModel();
            model.Clock.AdvanceClock(50);
            return times.ToArray();
        }
        var byFirst = Arrivals("FirstAvailable");
        var byDest = Arrivals("TowardDestination");
        Check(byFirst.Length > 10 && byFirst.SequenceEqual(byDest), "the shorter output A in both: the same arrivals, so no draw added");
    }

    // src -> J (a Multi-Server that reserves its exit before each job) -> W -> Elsewhere, J -> Lq (one item) -> D (busy)
    static SimulationConfig ReservingModel(bool requireRoom)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 200 };
        c.Elements.Add(DArrivals("src", new[] { 0.0, 0, 0, 0 }, new[] { "D", "D", "D", "D" }));
        var j = DCfg("J", "MultiServer");
        j.Set("delayStrategy", SamplerSettings.Constant(1));
        j.Set("reserveExit", true);
        Toward(j, requireRoom);
        c.Elements.Add(j);
        c.Elements.Add(DJunction("W"));
        c.Elements.Add(DCfg("Elsewhere", "Sink"));
        var lq = DLane("Lq", 2);
        lq.Set("maxItems", 1);
        c.Elements.Add(lq);
        var d = DCfg("D", "MultiServer");
        d.Set("delayStrategy", SamplerSettings.Constant(1000));
        c.Elements.Add(d);
        DConnect(c, "src>J", "J>W", "J>Lq", "W>Elsewhere", "Lq>D");
        return c;
    }

    static void TestTowardDestinationReservedExit()
    {
        foreach (bool requireRoom in new[] { true, false })
        {
            var model = new HeadlessModelFactory(new SimClock(1), enableLogging: false);
            model.BuildModel(ReservingModel(requireRoom));
            model.StartModel();
            model.Clock.AdvanceClock(100);
            Check(model.Find("W").GetStatsInputCount() == 0,
                  $"requireRoom {requireRoom}: a reserved exit never sends an item off its route, though W is the only output with room (W got {model.Find("W").GetStatsInputCount()})");
            Check(model.Find("D").GetStatsInputCount() == 1 && model.Find("Lq").GetQueueLength() == 1,
                  $"requireRoom {requireRoom}: one item at D, one on the full lane, the others wait");
        }

        // a routing by rule: the output named over all the outputs, room or not
        var built = new HeadlessModelFactory(new SimClock(1), enableLogging: false);
        built.BuildModel(ReservingModel(true));
        built.StartModel();
        built.Clock.AdvanceClock(100);
        Element J = built.Find("J"), W = built.Find("W"), Lq = built.Find("Lq");
        var outputs = new List<Element> { W, Lq };
        var toD = new Item(0); toD.SetLabelText("dest", "D");
        var skip = new TowardDestinationStrategy();
        Check(skip is IRuleRouting && new TowardDestinationWaitStrategy() is IRuleRouting, "both variants route by rule");
        Check(skip.Route(outputs, toD, J) == 1 && skip.SelectOutput(outputs, toD, J, null) == -1,
              "route full: Route names the lane to wait for, SelectOutput gives none");
        Check(new TowardDestinationStrategy("dest", 0, 0).Route(outputs, toD, J) == 0, "route full and a fallback with room: the fallback");
    }

    static void TestTowardDestinationZeroLengthTies()
    {
        // src -> I; I -> R (a rework loop: R -> I), I -> D; no element has a length, so both routes to D are 0 m
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 100 };
        c.Elements.Add(DArrivals("src", new[] { 0.0, 1, 2 }, new[] { "D", "D", "D" }));
        var i = DJunction("I");
        Toward(i, requireRoom: true);
        c.Elements.Add(i);
        c.Elements.Add(DJunction("R"));
        c.Elements.Add(DCfg("D", "Sink"));
        DConnect(c, "src>I", "I>R", "I>D", "R>I");
        var model = new HeadlessModelFactory(new SimClock(1), enableLogging: false);
        model.BuildModel(c);
        var routes = DestinationRoutes.Of(model.Clock.Context);
        Element I = model.Find("I"), R = model.Find("R"), D = model.Find("D");
        double viaR = routes.Measure(I, R, D, out int hopsR), direct = routes.Measure(I, D, D, out int hopsD);
        Check(viaR == 0 && direct == 0 && hopsD == 1 && hopsR == 3, $"equal distances, fewer hand-overs straight to D ({hopsD} vs {hopsR} by R)");
        model.StartModel();
        model.Clock.AdvanceClock(50);
        Check(model.Find("D").GetStatsInputCount() == 3 && model.Find("R").GetStatsInputCount() == 0,
              $"every item straight to D, none round the loop (R got {model.Find("R").GetStatsInputCount()})");
    }

    static void TestTowardDestinationPortsAndMilkRuns()
    {
        // a combiner's component input is the combiner: J -> P (3 m) -> X, J -> Q (4 m) -> Asm (a component input)
        var clock = new SimClock(1);
        var main = new ItemsQueue(10, "Main", clock);
        var j = new ItemsQueue(10, "J", clock);
        var p = new LengthLimitedQueue("P", clock, 3.0);
        var q = new LengthLimitedQueue("Q", clock, 4.0);
        var x = new Sink("X", clock);
        var asm = new Combiner(new[] { 1 }, new ConstantRandomProcess(1), "Asm", clock);
        GeneralLink.CreateLink(main, new List<Element> { asm });   // the main input first
        GeneralLink.CreateLink(j, new List<Element> { p, q });
        GeneralLink.CreateLink(p, new List<Element> { x });
        GeneralLink.CreateLink(q, new List<Element> { asm });
        var routes = DestinationRoutes.Build(clock.Context);
        Near(routes.Distance(j, q, asm), 4, "to the combiner through its component input");
        Check(double.IsPositiveInfinity(routes.Distance(j, p, asm)), "not by the other lane");

        // an outbound port: what enters a separator may leave by its empties port (J2 -> S; S.empties -> E (3 m) -> Y)
        var c2 = new SimClock(1);
        var j2 = new ItemsQueue(10, "J2", c2);
        var s = new Separator("S", c2);
        var e = new LengthLimitedQueue("E", c2, 3.0);
        var y = new Sink("Y", c2);
        var parts = new Sink("Parts", c2);
        GeneralLink.CreateLink(j2, new List<Element> { s });
        GeneralLink.CreateLink(s, new List<Element> { parts });
        GeneralLink.CreateLink(s.EmptiesPort, new List<Element> { e });
        GeneralLink.CreateLink(e, new List<Element> { y });
        var r2 = DestinationRoutes.Build(c2.Context);
        Near(r2.Distance(j2, s, y), 3, "through the separator to its empties port and on");
        Near(r2.Distance(j2, s, parts), 0, "and to its main output");
        // a port that issues new items (a call-off's orders) passes nothing on: J2 -> G; G.orders -> Z
        var g = new DPortedQueue("G", c2);
        var z = new Sink("Z", c2);
        GeneralLink.CreateLink(j2, new List<Element> { s, g });
        GeneralLink.CreateLink(g.Orders, new List<Element> { z });
        var r2b = DestinationRoutes.Build(c2.Context);
        Check(double.IsPositiveInfinity(r2b.Distance(j2, g, z)), "no route through a port that issues its own items");
        Near(r2b.Distance(j2, s, y), 3, "the separator's empties still lead on");

        // a milk-run origin: its flows' destinations are its outputs (O -> A, B by the run); J3 -> O reaches B
        var c3 = new SimClock(1);
        var j3 = new ItemsQueue(10, "J3", c3);
        var o = new ItemsQueue(10, "O", c3);
        var a = new ItemsQueue(10, "A", c3);
        var b = new ItemsQueue(10, "B", c3);
        var run = new MilkRun("Run", c3);
        var stop = new MilkRunStop("S1");
        run.Stops.Add(stop);
        run.Flows.Add(new MilkRunFlow("f1", o, stop, a));
        run.Flows.Add(new MilkRunFlow("f2", o, stop, b));
        run.Flows.Add(new MilkRunFlow("f3", o, stop, a));
        run.Connect();
        GeneralLink.CreateLink(j3, new List<Element> { o });
        Check(DestinationRoutes.DestinationsOf(o).SequenceEqual(new Element[] { a, b }), "the flows' destinations, once each, in flow order");
        var r3 = DestinationRoutes.Build(c3.Context);
        Near(r3.Distance(j3, o, b), 0, "a router upstream reaches B through the milk run");
        Near(r3.Distance(o, b, b), 0, "and the origin routes to it");
    }

    // a shuttle (dynamic milk run) from qA at the depot A to dA at stop B (room for 10) and dB at stop C (room for 1, nothing
    // takes from it); qA routes toward item.dest with requireRoom; every item is bound for dB
    static SimulationConfig MilkRunModel()
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 5, MaxSimulationTime = 200 };
        c.Elements.Add(DArrivals("src", new[] { 0.0, 0, 0 }, new[] { "dB", "dB", "dB" }));
        var qA = DJunction("qA", 10);
        Toward(qA, requireRoom: true);
        c.Elements.Add(qA);
        c.Elements.Add(DJunction("dA", 10));
        c.Elements.Add(DJunction("dB", 1));
        DConnect(c, "src>qA");
        var t = new ResourceTeamConfig { Id = "rail", Name = "rail" };
        t.Members.Add(new ResourceMemberConfig { Name = "Shuttle", LoadTime = 1, UnloadTime = 1 });
        c.ResourceTeams.Add(t);
        var mr = DCfg("milk", "MilkRun");
        mr.Set("transportBy.team", "rail");
        mr.Set("tourMode", "Dynamic");
        mr.Set("capacity", 1);
        mr.Set("depotName", "A");
        mr.Set("originAccess", "Any");
        mr.Set("stops", new List<MilkRunStopSettings> { MilkRunStopSettings.Of("B", "", null), MilkRunStopSettings.Of("C", "", null) });
        mr.Set("pickups", new List<MilkRunPickupSettings> { MilkRunPickupSettings.Of("A", "qA") });
        mr.Set("flows", new List<MilkRunFlowSettings> { MilkRunFlowSettings.Of("toA", "qA", "B", "dA"), MilkRunFlowSettings.Of("toB", "qA", "C", "dB") });
        mr.Set("symmetricLegs", true);
        mr.Set("legs", new List<MilkRunLegSettings>
            { MilkRunLegSettings.Of("A", "B", SamplerSettings.Constant(10)), MilkRunLegSettings.Of("B", "C", SamplerSettings.Constant(10)), MilkRunLegSettings.Of("A", "C", SamplerSettings.Constant(20)) });
        c.Elements.Add(mr);
        return c;
    }

    static void TestTowardDestinationMilkRun()
    {
        // dB takes one item; the next ones wait at qA for room there, never loaded for dA (the only flow with room)
        var model = new HeadlessModelFactory(new SimClock(1), enableLogging: false);
        model.BuildModel(MilkRunModel());
        model.StartModel();
        model.Clock.AdvanceClock(150);
        Check(model.Find("dB").GetStatsInputCount() == 1 && model.Find("dA").GetStatsInputCount() == 0 && model.Find("qA").GetQueueLength() == 2,
              $"a milk run carries a load only toward its destination: dB {model.Find("dB").GetStatsInputCount()}, dA {model.Find("dA").GetStatsInputCount()}, waiting {model.Find("qA").GetQueueLength()}");
    }

    static void TestTowardDestinationCatalog()
    {
        var c = GridModel(new[] { "D" });
        var j0 = ModelParameterCatalog.For(c, ParameterScope.Element, "J0");
        var fallback = j0.FirstOrDefault(p => p.Key == "outputStrategy.fallbackOutput");
        Check(fallback != null && fallback.Min == -1 && fallback.Max == 1, $"a routing toward a destination: its fallback output from −1 to its last output (1): {fallback?.Min}..{fallback?.Max}");
        Check(j0.Any(p => p.Key == "outputStrategy.loadWeight") && j0.Any(p => p.Key == "outputStrategy.requireRoom"), "its load weight and room rule are offered");
        // another routing, its group written in full (as the scene extractor writes it)
        var l1 = c.Elements.First(e => e.Id == "L1");
        l1.Set("outputStrategy.strategyType", "FirstAvailable");
        l1.Set("outputStrategy.whenBestFull", "Skip");
        l1.Set("outputStrategy.loadWeight", 0.0);
        l1.Set("outputStrategy.requireRoom", false);
        l1.Set("outputStrategy.fallbackOutput", -1);
        var lane = ModelParameterCatalog.For(c, ParameterScope.Element, "L1");
        Check(!lane.Any(p => p.Key == "outputStrategy.fallbackOutput" || p.Key == "outputStrategy.loadWeight" || p.Key == "outputStrategy.requireRoom"),
              "another routing: the destination routing's keys are not offered");
        Check(lane.Any(p => p.Key == "outputStrategy.whenBestFull"), "the other routing keys as before: " + string.Join(", ", lane.Select(p => p.Key)));
        Check(ModelParameterCatalog.ForElement(c.Elements.First(e => e.Id == "J0")).Any(p => p.Key == "outputStrategy.loadWeight")
              && !ModelParameterCatalog.ForElement(c.Elements.First(e => e.Id == "L1")).Any(p => p.Key == "outputStrategy.loadWeight"),
              "the same for one element's catalog");
    }
}

// a queue with a port that issues its own items, as a call-off's order port does
sealed class DPortedQueue : ItemsQueue, IPortedElement
{
    private readonly List<KeyValuePair<string, Element>> ports;
    public DPortedQueue(string name, SimClock clock) : base(10, name, clock)
    {
        Orders = new OutboundPort(name + ".orders", clock, generates: true);
        ports = new List<KeyValuePair<string, Element>> { new KeyValuePair<string, Element>("orders", Orders) };
    }
    public OutboundPort Orders { get; }
    public IReadOnlyList<KeyValuePair<string, Element>> Ports => ports;
    public Element GetPort(string port) => port == "orders" ? Orders : null;
}
