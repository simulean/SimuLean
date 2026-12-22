// Transfer: the conveyor junction module — pair times, the lift, the route kept from entry, one item at a time, the
// merge priority and an admission by origin, a stop pausing a leg, the headway behind it, the build from a config.
using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean;
using SimuLean.Headless;
using SimuLean.Serialization;

static partial class Program
{
    // a module whose outputs are two sinks: through (heading 0, leg 0.4) and sideways (heading 90, leg 0.28); items routed
    // by their label dir (0 through, 1 sideways)
    static (Transfer t, SimClock clock, List<(double time, Element to)> exits, Element feed) PairModule(double liftAngle = Transfer.DefaultLiftAngle,
                                                                                           double inputHeading = 0)
    {
        var clock = new SimClock(1);
        var t = new Transfer("T", clock, 1.0, null, liftAngle, new[] { 0.4 }, new[] { 0.4, 0.28 }, new[] { inputHeading }, new[] { 0.0, 90.0 });
        var through = new Sink("Through", clock);
        var side = new Sink("Side", clock);
        var feed = new ItemsQueue(10, "Feed", clock);
        GeneralLink.CreateLink(feed, new List<Element> { t });
        GeneralLink.CreateLink(t, new List<Element> { through, side });
        t.SetOutputStrategy(new ExpressionRoutingStrategy("item.dir"));
        var exits = new List<(double, Element)>();
        through.ItemEntered += (e, it) => exits.Add((clock.GetSimulationTime(), e));
        side.ItemEntered += (e, it) => exits.Add((clock.GetSimulationTime(), e));
        t.Start(); through.Start(); side.Start(); feed.Start();
        return (t, clock, exits, feed);
    }

    static Item Dir(int dir) { var it = new Item(0); it.SetLabelValue("dir", dir); return it; }

    static void TestTransferPairTimes()
    {
        var (t, clock, exits, feed) = PairModule();
        Check(t.ReceiveFrom(Dir(0), feed), "takes an item when empty");
        clock.ScheduleEvent(new ActionEvent(() => t.ReceiveFrom(Dir(1), feed)), 10);
        clock.AdvanceClock(20);
        Check(exits.Count == 2, $"both items handed over (got {exits.Count})");
        if (exits.Count < 2) return;
        Near(exits[0].time, 0.8, "through: 0.4 in + 0.4 out at 1 m/s");
        Check(exits[0].to.Name == "Through", "the first to the through output");
        Near(exits[1].time - 10, 1.5, "sideways: 0.4 in + 0.82 lift + 0.28 out");
        Check(exits[1].to.Name == "Side", "the second sideways");
    }

    static void TestTransferLiftOnlyFromTheLiftAngle()
    {
        // a 45° inlet onto the through run: no lift at the default 60°, a lift at 30°
        var (t, clock, exits, feed) = PairModule(inputHeading: 45);
        Check(!t.Lifts(0, 0) && !t.Lifts(0, 1), "below 60° nothing lifts: 45° → 0° and 45° → 90° are both 45°");
        t.ReceiveFrom(Dir(0), feed);
        clock.AdvanceClock(5);
        Check(exits.Count == 1, "handed over");
        if (exits.Count == 1) Near(exits[0].time, 0.8, "a 45° merge passes in 0.8 (no lift)");
        var low = PairModule(liftAngle: 30, inputHeading: 45);
        low.t.ReceiveFrom(Dir(0), low.feed);
        low.clock.AdvanceClock(5);
        if (low.exits.Count == 1) Near(low.exits[0].time, 0.4 + 0.82 + 0.4, "with liftAngle 30 the same pass lifts");
        else Check(false, "handed over with liftAngle 30");
        Check(t.Lifts(-1, 1) && !t.Lifts(-1, 0), "an unknown input runs at heading 0: sideways lifts, through does not");
        var wrap = new Transfer("W", new SimClock(1), 1.0, null, 60, null, null, new[] { 350.0 }, new[] { 10.0 });
        Check(!wrap.Lifts(0, 0), "the heading change is the smaller angle (350° → 10° is 20°)");
    }

    static void TestTransferRouteChosenAtEntryAndKept()
    {
        // outputs A (a one-place Delay of 2, then a sink) and B (a sink), first available: the item enters at 0 and chooses
        // A (free); at 0.1 A is filled from elsewhere; at the centre (0.4) the item waits for A — never B — until A frees at
        // 2.1, then runs out (0.4) and enters A at 2.5
        var clock = new SimClock(1);
        var t = new Transfer("T", clock);
        var a = new Delay(new ConstantRandomProcess(2), "A", clock, capacity: 1);
        var b = new Sink("B", clock);
        var sink = new Sink("Sink", clock);
        GeneralLink.CreateLink(t, new List<Element> { a, b });
        GeneralLink.CreateLink(a, new List<Element> { sink });
        var entries = new List<(double, string)>();
        a.ItemEntered += (e, it) => entries.Add((clock.GetSimulationTime(), "A"));
        b.ItemEntered += (e, it) => entries.Add((clock.GetSimulationTime(), "B"));
        t.Start(); a.Start(); b.Start(); sink.Start();
        var item = new Item(0);
        t.ReceiveFrom(item, null);
        Check(t.OutputOf(item) == 0, "the route is chosen as the item enters (A, free then)");
        clock.ScheduleEvent(new ActionEvent(() => a.Receive(new Item(0))), 0.1);
        TransferPhaseAt(clock, 1.0, t, item, Transfer.TransferPhase.AtCentre, "waits at the centre for A");
        string stateAt1 = null;
        clock.ScheduleEvent(new ActionEvent(() => stateAt1 = t.CurrentState.ToString()), 1.0);
        Check(!t.CheckAvailability(new Item(0)) && !t.ReceiveFrom(new Item(0), null), "one item at a time: a second is refused");
        clock.AdvanceClock(10);
        Check(stateAt1 == ElementState.BLOCKED.ToString(), "BLOCKED while it waits in the module: " + stateAt1);
        Check(!entries.Any(x => x.Item2 == "B"), "never re-routed to B, free all along");
        Check(entries.Count == 1 && Math.Abs(entries[0].Item1 - 2.5) < 1e-9, "enters A at 2.5 (A freed at 2.1 + 0.4 out): " +
              string.Join(",", entries.Select(x => x.Item2 + "@" + x.Item1)));
        Check(t.CurrentState == ElementState.IDLE && t.GetQueueLength() == 0, "idle and empty afterwards");
    }

    static void TransferPhaseAt(SimClock clock, double time, Transfer t, Item item, Transfer.TransferPhase expected, string what)
        => clock.ScheduleEvent(new ActionEvent(() => Check(t.Phase(item) == expected, $"{what} (t = {time}: {t.Phase(item)})")), time);

    static void TestTransferStopPausesALeg()
    {
        // through in 0.8; an Immediate stop from 0.2 to 1.2 pauses the in-leg: out at 1.8
        var (t, clock, exits, feed) = PairModule();
        t.ReceiveFrom(Dir(0), feed);
        StopToken token = null;
        clock.ScheduleEvent(new ActionEvent(() => token = t.Stop(new StopRequest(ElementState.STOPPED))), 0.2);
        clock.ScheduleEvent(new ActionEvent(() => t.Resume(token)), 1.2);
        clock.AdvanceClock(5);
        Check(exits.Count == 1, "handed over after the stop");
        if (exits.Count == 1) Near(exits[0].time, 1.8, "the stop's 1.0 added to the 0.8");
    }

    // two sources A and B (constant 0.5 apart) into a Transfer (0.8 through) to a sink
    static SimulationConfig MergeModel(Action<ElementConfig> configure)
    {
        var c = new SimulationConfig { Seed = 1 };
        foreach (string n in new[] { "A", "B" })
        {
            var src = new ElementConfig(n, "Source", n);
            src.Set("mode", "InterArrival"); src.Set("interArrivalDistribution.strategyType", "Constant"); src.Set("interArrivalDistribution.constantValue", 0.5);
            c.Elements.Add(src);
        }
        var t = new ElementConfig("T", "Transfer", "T");
        configure?.Invoke(t);
        c.Elements.Add(t);
        c.Elements.Add(new ElementConfig("Sink", "Sink", "Sink"));
        c.Connections.Add(new ConnectionConfig("A", "T"));
        c.Connections.Add(new ConnectionConfig("B", "T"));
        c.Connections.Add(new ConnectionConfig("T", "Sink"));
        return c;
    }

    // the items that entered the Transfer from each source by time 40
    static (double a, double b) MergeCounts(SimulationConfig c)
    {
        var clock = new SimClock(1);
        var f = new HeadlessModelFactory(clock);
        f.BuildModel(c);
        f.StartModel();
        clock.AdvanceClock(40);
        return (f.GetElement("A").GetStatsOutputCount(), f.GetElement("B").GetStatsOutputCount());
    }

    static void TestTransferInputPriority()
    {
        var strict = MergeCounts(MergeModel(t => t.Set("inputStrategy.priority", new List<string> { "B" })));
        Check(strict.b >= 45 && strict.a <= 2, $"strict priority to B: B takes every place (A {strict.a}, B {strict.b})");
        var limited = MergeCounts(MergeModel(t => { t.Set("inputStrategy.priority", new List<string> { "B" }); t.Set("inputStrategy.priorityLimit", 1); }));
        Check(Math.Abs(limited.a - limited.b) <= 1 && limited.a >= 20, $"limit 1: they alternate (A {limited.a}, B {limited.b})");
    }

    static void TestTransferAdmissionReadsTheOrigin()
    {
        var only = MergeCounts(MergeModel(t => { t.Set("inputStrategy.strategyType", "Condition"); t.Set("inputStrategy.condition", "origin.name == 'A'"); }));
        Check(only.b == 0 && only.a >= 45, $"an admission on origin.name lets only A in (A {only.a}, B {only.b})");
    }

    static void TestTransferRouteLengthIsThePairsLegs()
    {
        // src → J (toward the label) → A (1 m) → T → D, and J → B (2 m) → D; T's input leg 0.4, its leg to D 3.0. Through T
        // the route is 1 + 0.4 + 3.0 = 4.4 m, so items for D take B (2 m) although A is the shorter lane
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 100 };
        c.Elements.Add(DArrivals("src", new[] { 0.0, 1.0, 2.0 }, new[] { "D", "D", "D" }));
        var j = DJunction("J"); Toward(j); c.Elements.Add(j);
        c.Elements.Add(DLane("A", 1)); c.Elements.Add(DLane("B", 2));
        var t = DCfg("T", "Transfer");
        t.Set("inputLegs", new[] { 0.4 });
        t.Set("outputLegs", new[] { 3.0 });
        c.Elements.Add(t);
        c.Elements.Add(DCfg("D", "Sink"));
        DConnect(c, "src>J", "J>A", "J>B", "A>T", "T>D", "B>D");
        var model = new HeadlessModelFactory(new SimClock(1), enableLogging: false);
        model.BuildModel(c);
        var routes = DestinationRoutes.Of(model.Clock.Context);
        Element J = model.Find("J"), A = model.Find("A"), B = model.Find("B"), T = model.Find("T"), D = model.Find("D");
        Near(((IRouteLength)T).RouteLength(A, D), 3.4, "through the module: input leg 0.4 + output leg 3.0");
        Near(routes.Distance(J, A, D), 4.4, "J by A through T to D");
        Near(routes.Distance(J, B, D), 2, "J by B to D");
        int byA = 0, byB = 0;
        A.ItemEntered += (e, it) => byA++;
        B.ItemEntered += (e, it) => byB++;
        model.StartModel();
        model.Clock.AdvanceClock(100);
        Check(byB == 3 && byA == 0, $"every item by the shorter route, B (A {byA}, B {byB})");
    }

    static void TestTransferFromConfig()
    {
        // defaults: a straight pass of 0.8; a lift time and legs from the config; the lift draws from its own stream
        var c = MergeModel(t =>
        {
            t.Set("outputLegs", new[] { 0.28 });
            t.Set("outputHeadings", new[] { 90.0 });
            t.Set("liftTime.strategyType", "Constant"); t.Set("liftTime.constantValue", 0.52);
        });
        c.Elements.RemoveAll(e => e.Id == "B");
        c.Connections.RemoveAll(x => x.SourceId == "B");
        var clock = new SimClock(1);
        var f = new HeadlessModelFactory(clock);
        f.BuildModel(c);
        var t = (Transfer)f.GetElement("T");
        Near(t.OutputLeg(0), 0.28, "output leg from outputLegs");
        Near(t.InputLeg(0), Transfer.DefaultLeg, "input leg absent: 0.4");
        Check(t.Lifts(0, 0), "input heading 0 → output 90: lifts");
        var stays = new List<double>();
        var entered = new Dictionary<Item, double>();
        t.ItemEntered += (e, it) => entered[it] = clock.GetSimulationTime();
        t.ItemExited += (e, it) => stays.Add(clock.GetSimulationTime() - entered[it]);
        f.StartModel();
        clock.AdvanceClock(10);
        Check(stays.Count > 3 && stays.All(s => Math.Abs(s - (0.4 + 0.52 + 0.28)) < 1e-9), "each pass 0.4 + 0.52 + 0.28 = 1.2: " + string.Join(",", stays.Take(3)));
        var bad = MergeModel(null);
        bad.Elements.Find(e => e.Id == "T").Settings = new TransferSettings { Speed = 0 };
        try { new HeadlessModelFactory(new SimClock(1)).BuildModel(bad); Check(false, "a zero speed must fail the build"); }
        catch (FormatException e) { Check(e.Message.Contains("'T'") && e.Message.Contains("speed"), "a zero speed fails naming it: " + e.Message); }
    }

    static void TestTransferInputOrderIsTheConnectionsOrder()
    {
        // connections B → Other, A → T, B → T: B's link is made first (it is B's first connection), yet A is input 0 of T
        // (its first connection into T). Legs 0.1 (input 0) and 0.7 (input 1): A's items stay 0.5, B's 1.1
        var c = new SimulationConfig { Seed = 1 };
        foreach (var (n, gap) in new[] { ("A", 10.0), ("B", 15.0) })
        {
            var src = new ElementConfig(n, "Source", n);
            src.Set("mode", "InterArrival"); src.Set("interArrivalDistribution.strategyType", "Constant"); src.Set("interArrivalDistribution.constantValue", gap);
            c.Elements.Add(src);
        }
        c.Elements.Find(e => e.Id == "B").Set("outputStrategy.strategyType", "Expression");
        c.Elements.Find(e => e.Id == "B").Set("outputStrategy.routingExpression", "1");
        var t = new ElementConfig("T", "Transfer", "T");
        t.Set("inputLegs", new[] { 0.1, 0.7 });
        c.Elements.Add(t);
        c.Elements.Add(new ElementConfig("Other", "Sink", "Other"));
        c.Elements.Add(new ElementConfig("Sink", "Sink", "Sink"));
        c.Connections.Add(new ConnectionConfig("B", "Other"));
        c.Connections.Add(new ConnectionConfig("A", "T"));
        c.Connections.Add(new ConnectionConfig("B", "T"));
        c.Connections.Add(new ConnectionConfig("T", "Sink"));
        var clock = new SimClock(1);
        var f = new HeadlessModelFactory(clock);
        f.BuildModel(c);
        var transfer = (Transfer)f.GetElement("T");
        Check(transfer.InputOrder != null && string.Join(",", transfer.InputOrder.Select(e => e.Name)) == "A,B", "inputs in connection order: " + string.Join(",", transfer.InputOrder?.Select(e => e.Name) ?? new string[0]));
        var from = new Dictionary<Item, string>();
        f.GetElement("A").ItemExited += (e, it) => from[it] = "A";
        f.GetElement("B").ItemExited += (e, it) => from[it] = "B";
        var entered = new Dictionary<Item, double>();
        var stays = new List<string>();
        transfer.ItemEntered += (e, it) => entered[it] = clock.GetSimulationTime();
        transfer.ItemExited += (e, it) => stays.Add(from[it] + "=" + (clock.GetSimulationTime() - entered[it]).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
        f.StartModel();
        clock.AdvanceClock(25);
        Check(string.Join(",", stays) == "A=0.5,B=1.1,A=0.5", "A by leg 0.1, B by leg 0.7: " + string.Join(",", stays));
    }

    static void TestTransferListedInputsSetTheInputOrder()
    {
        // A and B both feed T (connections A → T, B → T), its inputs listed B, A: B by leg 0.1 (stays 0.5), A by 0.7 (1.1)
        SimulationConfig Model(List<string> inputs)
        {
            var c = new SimulationConfig { Seed = 1 };
            foreach (var (n, gap) in new[] { ("A", 10.0), ("B", 15.0) })
            {
                var src = new ElementConfig(n, "Source", n);
                src.Set("mode", "InterArrival"); src.Set("interArrivalDistribution.strategyType", "Constant"); src.Set("interArrivalDistribution.constantValue", gap);
                c.Elements.Add(src);
            }
            var t = new ElementConfig("T", "Transfer", "T");
            t.Set("inputLegs", new[] { 0.1, 0.7 });
            t.Set("inputs", inputs);
            c.Elements.Add(t);
            c.Elements.Add(new ElementConfig("Sink", "Sink", "Sink"));
            c.Connections.Add(new ConnectionConfig("A", "T"));
            c.Connections.Add(new ConnectionConfig("B", "T"));
            c.Connections.Add(new ConnectionConfig("T", "Sink"));
            return c;
        }
        var clock = new SimClock(1);
        var f = new HeadlessModelFactory(clock);
        f.BuildModel(Model(new List<string> { "B", "A" }));
        var transfer = (Transfer)f.GetElement("T");
        Check(string.Join(",", transfer.InputOrder.Select(e => e.Name)) == "B,A", "inputs as listed: " + string.Join(",", transfer.InputOrder.Select(e => e.Name)));
        var from = new Dictionary<Item, string>();
        f.GetElement("A").ItemExited += (e, it) => from[it] = "A";
        f.GetElement("B").ItemExited += (e, it) => from[it] = "B";
        var entered = new Dictionary<Item, double>();
        var stays = new List<string>();
        transfer.ItemEntered += (e, it) => entered[it] = clock.GetSimulationTime();
        transfer.ItemExited += (e, it) => stays.Add(from[it] + "=" + (clock.GetSimulationTime() - entered[it]).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
        f.StartModel();
        clock.AdvanceClock(25);
        Check(string.Join(",", stays) == "A=1.1,B=0.5,A=1.1", "B by leg 0.1, A by leg 0.7: " + string.Join(",", stays));

        try { new HeadlessModelFactory(new SimClock(1)).BuildModel(Model(new List<string> { "B" })); Check(false, "a feeder missing from inputs must fail the build"); }
        catch (FormatException e) { Check(e.Message.Contains("'A'") && e.Message.Contains("inputs"), "a missing feeder fails naming it: " + e.Message); }
        try { new HeadlessModelFactory(new SimClock(1)).BuildModel(Model(new List<string> { "B", "Nowhere" })); Check(false, "an unknown input must fail the build"); }
        catch (FormatException e) { Check(e.Message.Contains("Nowhere"), "an unknown input fails naming it: " + e.Message); }
    }

    static void TestTransferReservesALaneByLength()
    {
        // a lane of 2.3 (gap 0.2, default length 1.0) takes three totes of 0.6 (0.6 + 0.2 + 0.6 + 0.2 + 0.6 = 2.2): behind a
        // Transfer as behind a queue, although its free capacity in default-length items is 0 after two
        int Held(bool viaTransfer)
        {
            var clock = new SimClock(1);
            var feed = new ItemsQueue(10, "Feed", clock);
            var lane = new LengthLimitedQueue("Lane", clock, 2.3);
            var t = new Transfer("T", clock);
            if (viaTransfer) { GeneralLink.CreateLink(feed, new List<Element> { t }); GeneralLink.CreateLink(t, new List<Element> { lane }); }
            else GeneralLink.CreateLink(feed, new List<Element> { lane });
            feed.Start(); t.Start(); lane.Start();
            for (int i = 0; i < 5; i++) { var tote = new Item(0); tote.SetLabelValue("length", 0.6); feed.Receive(tote); }
            clock.AdvanceClock(20);
            return lane.GetQueueLength();
        }
        int plain = Held(false), transfer = Held(true);
        Check(plain == 3 && transfer == 3, $"three totes of 0.6 on the lane (behind a queue {plain}, behind a Transfer {transfer})");
        // the room a reservation counts on: two totes there and one promised leave no room for a fourth
        var c2 = new SimClock(1);
        var l2 = new LengthLimitedQueue("L2", c2, 2.3);
        l2.Start();
        Item Tote() { var it = new Item(0); it.SetLabelValue("length", 0.6); return it; }
        l2.Receive(Tote()); l2.Receive(Tote());
        var promised = Tote();
        Check(l2.HasPlaceFor(promised), "a third tote has a place");
        l2.ReserveRoom(promised);
        Check(!l2.HasPlaceFor(Tote()) && l2.HasPlaceFor(promised), "with the third promised a fourth has none; the promised one keeps its place");
        Check(l2.RoomReservedForOthers(Tote()) && !l2.RoomReservedForOthers(promised), "the reserved place is kept from other items");
    }

    // feed (n totes of 0.6) → Transfer (one input, heading 0; one output of the given heading and leg) → lane (gap 0.15, its
    // speed and length) → a sink, connected at `open` (> 0: the lane only fills until then); `stop` stops the lane over
    // (from, to); the times the totes enter the lane
    static List<double> TransferHeadway(double outHeading, double outLeg, double laneSpeed, double laneLength, double open = 0,
                                        (double from, double to)? stop = null, int n = 5)
    {
        var clock = new SimClock(1);
        var feed = new ItemsQueue(100, "Feed", clock);
        var t = new Transfer("T", clock, 1.0, null, Transfer.DefaultLiftAngle, new[] { 0.4 }, new[] { outLeg }, new[] { 0.0 }, new[] { outHeading });
        var lane = new LengthLimitedQueue("Lane", clock, laneLength) { Gap = 0.15, DefaultItemLength = 0.6, Speed = laneSpeed, MoveUpAtSpeed = true };
        var sink = new Sink("Sink", clock);
        GeneralLink.CreateLink(feed, new List<Element> { t });
        GeneralLink.CreateLink(t, new List<Element> { lane });
        if (open <= 0) GeneralLink.CreateLink(lane, new List<Element> { sink });
        var entries = new List<double>();
        lane.ItemEntered += (e, it) => entries.Add(clock.GetSimulationTime());
        feed.Start(); t.Start(); lane.Start(); sink.Start();
        for (int i = 0; i < n; i++) feed.Receive(new Item(0));
        if (open > 0) clock.ScheduleEvent(new ActionEvent(() => { GeneralLink.CreateLink(lane, new List<Element> { sink }); lane.Unblock(); }), open);
        if (stop is (double from, double to))
        {
            StopToken token = null;
            clock.ScheduleEvent(new ActionEvent(() => token = lane.Stop(new StopRequest(ElementState.STOPPED))), from);
            clock.ScheduleEvent(new ActionEvent(() => lane.Resume(token)), to);
        }
        clock.AdvanceClock(60);
        return entries;
    }

    static void Headways(List<double> entries, double first, double headway, string what)
    {
        Check(entries.Count == 5, $"{what}: five totes on the lane (got {entries.Count})");
        if (entries.Count == 0) return;
        Near(entries[0], first, what + ": the first");
        for (int i = 1; i < entries.Count; i++) Near(entries[i] - entries[i - 1], headway, $"{what}: headway {i}");
    }

    static void TestTransferHeadwayIsItsLegsWhenTheLaneHasRoom()
    {
        // the next tote enters as the one before is handed over and runs its legs while that one clears the lane's entry
        // (0.6 + 0.15 at 1 m/s = 0.75 s): through every 0.8, sideways (with the lift) every 1.5
        Headways(TransferHeadway(0, 0.4, 1.0, 20), 0.8, 0.8, "through");
        Headways(TransferHeadway(90, 0.28, 1.0, 20), 1.5, 1.5, "sideways");
        // a slow lane (0.5 m/s: the entry clears 1.5 s after a tote enters): the tote waits at the edge for the entry
        Headways(TransferHeadway(0, 0.4, 0.5, 20), 0.8, 1.5, "through onto a slow lane");
    }

    static void TestTransferWaitsAtItsCentreForAFullLane()
    {
        // a lane of one place, its output connected at 10: the second tote waits at the centre (no place to reserve) and
        // runs its out-leg once the place frees; each next one once the tote before has crossed the lane (1.1 s)
        var e = TransferHeadway(0, 0.4, 1.0, 1.1, open: 10);
        Check(e.Count == 5, $"five totes through (got {e.Count})");
        if (e.Count < 3) return;
        Near(e[0], 0.8, "the first");
        Near(e[1], 10.4, "the second: the place frees at 10, then its out-leg 0.4");
        Near(e[2] - e[1], 1.5, "then every 1.1 + 0.4");
    }

    static void TestTransferHandOverWaitsForAStoppedLane()
    {
        // the lane stops from 1.0 to 3.0: the second tote reaches the edge at 1.6 and waits; the first tote's clearance of
        // the entry (0.75 from 0.8) is paused with 0.55 left, so the hand-over is at 3.55
        var e = TransferHeadway(0, 0.4, 1.0, 20, stop: (1.0, 3.0));
        Check(e.Count == 5, $"five totes through (got {e.Count})");
        if (e.Count < 2) return;
        Near(e[0], 0.8, "the first before the stop");
        Near(e[1], 3.55, "the second once the lane runs and its entry clears");
    }

    // feed → Transfer A → a one-tote zone (0.75 m at 1 m/s, max 1) → Transfer B → sink, both straight through (0.8);
    // the times the totes reach the sink
    static List<double> OneToteZone(bool admitWhileLeaving, double stopFrom = -1, double stopTo = -1)
    {
        var clock = new SimClock(1);
        var feed = new ItemsQueue(100, "Feed", clock);
        var a = new Transfer("A", clock);
        var zone = new LengthLimitedQueue("Zone", clock, 0.75)
        {
            Gap = 0.15, DefaultItemLength = 0.6, Speed = 1.0, MoveUpAtSpeed = true, MaxItems = 1, AdmitWhileLeaving = admitWhileLeaving,
        };
        var b = new Transfer("B", clock);
        var sink = new Sink("Sink", clock);
        GeneralLink.CreateLink(feed, new List<Element> { a });
        GeneralLink.CreateLink(a, new List<Element> { zone });
        GeneralLink.CreateLink(zone, new List<Element> { b });
        GeneralLink.CreateLink(b, new List<Element> { sink });
        var exits = new List<double>();
        sink.ItemEntered += (e, it) => exits.Add(clock.GetSimulationTime());
        int most = 0;
        zone.ItemEntered += (e, it) => most = Math.Max(most, zone.GetQueueLength());
        feed.Start(); a.Start(); zone.Start(); b.Start(); sink.Start();
        for (int i = 0; i < 6; i++) feed.Receive(new Item(0));
        if (stopFrom >= 0)
        {
            StopToken token = null;
            clock.ScheduleEvent(new ActionEvent(() => token = zone.Stop(new StopRequest(ElementState.STOPPED))), stopFrom);
            clock.ScheduleEvent(new ActionEvent(() => zone.Resume(token)), stopTo);
        }
        clock.AdvanceClock(60);
        Check(most <= 1, $"the zone never holds more than its one tote (most {most})");
        return exits;
    }

    static void TestLaneAdmitWhileLeavingBetweenTransfers()
    {
        // off: the tote in A waits at its centre until the zone's tote has gone into B, then runs its out-leg (0.4) and
        // crosses the zone (0.75): one every 1.15. On: it sets off while the zone's tote runs off and hands over as it
        // leaves: one every 0.8, the modules' own time
        var off = OneToteZone(false);
        var on = OneToteZone(true);
        Check(off.Count == 6 && on.Count == 6, $"six totes through (off {off.Count}, on {on.Count})");
        if (off.Count < 6 || on.Count < 6) return;
        Near(off[0], 2.35, "off: the first after 0.8 + 0.75 + 0.8");
        Near(on[0], 2.35, "on: the first the same");
        for (int i = 1; i < 6; i++) Near(off[i] - off[i - 1], 1.15, $"off: headway {i}");
        for (int i = 1; i < 6; i++) Near(on[i] - on[i - 1], 0.8, $"on: headway {i}");
    }

    static void TestLaneAdmitWhileLeavingWaitsForAStoppedLane()
    {
        // on, the zone stopped from 3.0 to 6.0: totes keep their order, the zone never holds two, all get through, and
        // nothing reaches the sink while the zone's tote is held
        var on = OneToteZone(true, 3.0, 6.0);
        Check(on.Count == 6, $"six totes through (got {on.Count})");
        Check(on.Zip(on.Skip(1), (x, y) => y >= x).All(ok => ok), "in order");
        Check(!on.Any(t => t > 3.8 + 1e-9 && t < 6.0 - 1e-9), "nothing out of the zone while it is stopped: " + string.Join(" ", on));
    }

    static void TestLaneAdmitWhileLeavingKeepsAReservedPlaceFromAnItemEnteringNow()
    {
        // a two-place lane (1.35 m) holding F, whose way out is the Transfer T; T reserves the lane's free place for X; Y,
        // fed straight in at 0.76, may not take that place on the credit of F leaving: F needs T, T needs X's place
        foreach (bool on in new[] { false, true })
        {
            var clock = new SimClock(1);
            var feed1 = new ItemsQueue(100, "Feed1", clock);
            var feed2 = new ItemsQueue(100, "Feed2", clock);
            var t = new Transfer("T", clock);
            var lane = new LengthLimitedQueue("L", clock, 1.35)
            {
                Gap = 0.15, DefaultItemLength = 0.6, Speed = 1.0, MoveUpAtSpeed = true, AdmitWhileLeaving = on,
            };
            var sink = new Sink("Sink", clock);
            var F = new Item(0); var X = new Item(0); var Y = new Item(0);
            var inLane = new HashSet<Item>();
            lane.ItemEntered += (e, it) => inLane.Add(it);
            GeneralLink.CreateLink(new List<Element> { t, feed2 }, new List<Element> { lane, sink });
            GeneralLink.CreateLink(new List<Element> { feed1, lane }, new List<Element> { t });
            t.SetOutputStrategy(new DelegateOutputStrategy((o, it, s) => it == X && !inLane.Contains(X) ? 0 : 1));
            feed2.SetOutputStrategy(new DelegateOutputStrategy((o, it, s) => 0));
            var done = new List<Item>();
            sink.ItemEntered += (e, it) => done.Add(it);
            feed1.Start(); feed2.Start(); t.Start(); lane.Start(); sink.Start();
            lane.Receive(F);
            feed1.Receive(X);
            clock.ScheduleEvent(new ActionEvent(() => feed2.Receive(Y)), 0.76);
            clock.AdvanceClock(60);
            Check(done.Count == 3, $"admitWhileLeaving {on}: F, X and Y all reach the sink (got {done.Count}; lane holds {lane.GetQueueLength()})");
        }
    }

    static void TestLaneAdmitWhileLeavingCreditsNoRefusedFrontItem()
    {
        // a Transfer choosing the first available output between a one-tote zone whose tote is refused (its station down
        // until 30) and a free lane: the refused tote's place is not about to free, so every tote takes the free lane
        var clock = new SimClock(1);
        var feed = new ItemsQueue(100, "Feed", clock);
        var t = new Transfer("T", clock);
        var zone = new LengthLimitedQueue("Zone", clock, 0.75)
        {
            Gap = 0.15, DefaultItemLength = 0.6, Speed = 1.0, MoveUpAtSpeed = true, MaxItems = 1, AdmitWhileLeaving = true,
        };
        var free = new LengthLimitedQueue("Free", clock, 20) { Gap = 0.15, DefaultItemLength = 0.6, Speed = 1.0, MoveUpAtSpeed = true };
        var station = new Sink("Station", clock);
        var sink = new Sink("Sink", clock);
        GeneralLink.CreateLink(feed, new List<Element> { t });
        GeneralLink.CreateLink(t, new List<Element> { zone, free });
        GeneralLink.CreateLink(zone, new List<Element> { station });
        GeneralLink.CreateLink(free, new List<Element> { sink });
        int toFree = 0;
        free.ItemEntered += (e, it) => toFree++;
        feed.Start(); t.Start(); zone.Start(); free.Start(); station.Start(); sink.Start();
        StopToken token = station.Stop(new StopRequest(ElementState.STOPPED));
        clock.ScheduleEvent(new ActionEvent(() => station.Resume(token)), 30);
        zone.Receive(new Item(0));
        clock.ScheduleEvent(new ActionEvent(() => { for (int i = 0; i < 5; i++) feed.Receive(new Item(0)); }), 1.0);
        clock.AdvanceClock(20);
        Check(toFree == 5, $"all five totes take the free lane before the station resumes (got {toFree})");
    }

    static void TestFulfilmentCentreCountsTheLapsOfATotePastAFullSourceLeg()
    {
        // the fulfilment centre with station 1's divert taking a tote only onto an empty source leg (the station calls only
        // as many as the leg holds, so the leg itself never refuses one): totes called for it go round, are counted where
        // they pass the divert (entry label laps, tally recirc split by dest) and carry their laps onto the leg
        var config = SimuLean.Testing.ReferenceModels.FulfilmentCentre().Clone();
        var divert = config.Elements.First(e => e.Id == "G1 SrcIn").Settings.OutputStrategy;
        string room = "content('SrcIn 1') < " + ((LengthLimitedQueueSettings)config.Elements.First(e => e.Id == "SrcIn 1").Settings).MaxItems;
        Check(divert.RoutingExpression.Contains(room), $"the divert takes the leg's room into account ({divert.RoutingExpression})");
        divert.RoutingExpression = divert.RoutingExpression.Replace(room, "content('SrcIn 1') < 1");
        config.MaxSimulationTime = 7200;
        var clock = new SimClock(config.Seed);
        var factory = new HeadlessModelFactory(clock, enableLogging: false);
        factory.BuildModel(config);
        factory.StartModel();
        clock.AdvanceClock(config.MaxSimulationTime);
        var results = SimuLean.Results.RunResults.Capture(factory, "fc");
        var model = results.Objects.First(o => o.Scope == SimuLean.Results.ResultScope.Model).Metrics.ToDictionary(kv => kv.Key, kv => kv.Value);
        double Metric(string element, string key)
        {
            var o = results.Objects.FirstOrDefault(x => x.Name == element);
            return o == null ? double.NaN : o.Metrics.Where(kv => kv.Key == key).Select(kv => kv.Value).DefaultIfEmpty(double.NaN).First();
        }
        double recirc = Metric("G1 OutB", "tally:recirc[SrcIn 1]:count");
        double laps = Metric("SrcIn 1", "tally:laps:max");
        Check(recirc > 0, $"totes past the full leg are counted after the divert (G1 OutB recirc[SrcIn 1] {recirc})");
        Check(laps >= 1, $"a tote reaching the leg after going round carries its laps (max {laps})");
        Check(model.TryGetValue("kpi:tote_recirc", out double share) && share > 0, $"the KPI reads them (tote_recirc {share})");
    }
}
