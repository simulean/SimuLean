// Standalone tests of signals and reactions: the signal table, delivery, each action, build errors,
// determinism and the reactions' catalog parameters.
// Run: dotnet run  (from StandaloneTests/signaltests)
using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean;
using SimuLean.Headless;
using SimuLean.Optimization;
using SimuLean.Serialization;
using SimuLean.Signals;

static class Program
{
    static int passed, failed;

    static void Check(bool cond, string what)
    {
        if (cond) passed++;
        else { failed++; Console.WriteLine("  FAIL: " + what); }
    }

    static int Main()
    {
        Run("A reaction sets an element's property: the routing that reads it changes", TestSetElementProperty);
        Run("An element's property as a study metric (Owner.property:name) — its end value; validate refuses an unknown one", TestPropertyMetric);
        Run("Stop for a time, and one reaction stops a line while another resumes it", TestStopResume);
        Run("Item labels and list pushes; a reaction sees the labels another one set", TestLabelsAndLists);
        Run("Delivery: next event (default) and immediate both fire; state filter", TestDeliveryAndStateFilter);
        Run("Determinism: same seed, same firings; the reaction's own stream leaves the element's draws alone", TestDeterminism);
        Run("Build errors name the reaction and the field", TestBuildErrors);
        Run("A failing action stops the run naming the reaction", TestRunError);
        Run("Catalog: enabled and the actions' numbers are parameters; a study varies them", TestCatalog);
        Run("No reactions: nothing subscribed", TestNoSubscribers);
        Run("Process ended: once per item a station finished, with the item", TestProcessEnded);
        Run("Process ended, immediate: the item is still inside the station (a look set then shows on it there)", TestProcessEndedImmediateSeesItemInside);
        Run("Time signals: run started, every period (from its first time), at a time", TestTimeSignals);
        Run("Team members: stopped at the start, one called back later; errors", TestTeamMembers);
        Run("Results: a reaction's firings in RunResults, studies' metrics, the warm-up", TestResults);
        Run("Stop groups: a resume ends only the stops of its group (orders vs an incident)", TestStopGroups);
        Run("Order: reactions on one signal run in build order; an action's 'only if' sees the actions before it", TestOrderAndOnlyIf);
        Run("Release: a reaction releases a queue released on command (orders every period; one per item that leaves, kanban); errors", TestReleaseGate);
        Run("Admission reading a property a reaction sets: the write offers the refused parts again at once; a Retry action; the old recipes still work", TestAdmissionWakeUp);
        Run("Set Item Look: the item gets its colour / scale outside its labels; results identical to the model without the action; errors", TestSetItemLook);
        Run("Set Item Model: the item records the model it becomes and the models shown inside it, outside its labels; results identical to the model without the action; errors", TestSetItemModel);
        Run("New signals: process started (with its duration), item ready, item blocked once per item, indexed per vehicle; signal.stay and signal.pitch", TestNewSignals);
        Run("Visual actions: identical results and event counts with or without them (headless and with a view); the cues the view gets", TestVisualActionsIdentical);
        Run("Visual actions: build errors (mixed reactions refused, what each kind needs, durations against the signal)", TestVisualBuildErrors);
        Run("Visual actions: their fields are structural, their duration never a factor; the config round-trips; the logic report marks them view only", TestVisualCatalogAndConfig);

        Console.WriteLine($"\n{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    static void Run(string name, Action test)
    {
        Console.WriteLine("- " + name);
        try { test(); }
        catch (Exception ex) { failed++; Console.WriteLine("  EXCEPTION: " + ex); }
    }

    // ── model helpers ────────────────────────────────────────────────────────

    static ElementConfig El(string id, string type) => new ElementConfig(id, type, id);

    static ElementConfig Source(string id, double gap)
    {
        var e = El(id, "Source");
        e.Set("mode", "InterArrival");
        e.Set("interArrivalDistribution.strategyType", "Constant");
        e.Set("interArrivalDistribution.constantValue", gap);
        return e;
    }

    static ElementConfig Server(string id, double time, int capacity = 1)
    {
        var e = El(id, "MultiServer");
        e.Set("capacity", capacity);
        e.Set("delayStrategy.strategyType", "Constant");
        e.Set("delayStrategy.constantValue", time);
        return e;
    }

    static ElementConfig Queue(string id, int capacity = 100)
    {
        var e = El(id, "Queue");
        e.Set("capacity", capacity);
        return e;
    }

    static SimulationConfig Model(int seed = 7, double time = 100)
        => new SimulationConfig { UseFixedSeed = true, Seed = seed, MaxSimulationTime = time };

    static void Connect(SimulationConfig c, string from, string to) => c.Connections.Add(new ConnectionConfig(from, to, "General"));

    static (HeadlessModelFactory model, SimClock clock) RunModel(SimulationConfig c, double time)
    {
        var clock = new SimClock(c.Seed);
        var model = new HeadlessModelFactory(clock, enableLogging: false);
        model.BuildModel(c);
        model.StartModel();
        clock.AdvanceClock(time);
        return (model, clock);
    }

    static string Fails(Action a)
    {
        try { a(); return null; }
        catch (Exception e) { return e.Message; }
    }

    /// <summary>src (every 1) → a | b (routing by src's property 'lane') → sink.</summary>
    static SimulationConfig SwitchModel()
    {
        var c = Model();
        var src = Source("src", 1);
        src.Set("outputStrategy.strategyType", "Expression");
        src.Set("outputStrategy.routingExpression", "element.lane");
        c.Elements.Add(src);
        c.Elements.Add(Server("a", 0.5)); c.Elements.Add(Server("b", 0.5));
        c.Elements.Add(El("sink", "Sink"));
        Connect(c, "src", "a"); Connect(c, "src", "b"); Connect(c, "a", "sink"); Connect(c, "b", "sink");
        var r = new ReactionConfig("switch", "sink");
        r.Set("signal", "ItemEntered");
        r.Set("condition", "now() >= 10");
        r.AddAction("SetElementProperty", target: "src", name: "lane", value: 1);
        c.Reactions.Add(r);
        return c;
    }

    // ── tests ────────────────────────────────────────────────────────────────

    static void TestSetElementProperty()
    {
        var (model, _) = RunModel(SwitchModel(), 30.2);
        double a = model.GetElement("a").GetStatsOutputCount(), b = model.GetElement("b").GetStatsOutputCount();
        var r = model.ReactionsById["switch"];
        Check(a >= 9 && a <= 11 && b >= 18, $"items to a until t = 10, then to b (a {a}, b {b})");
        Check(r.Fired == a + b - r.Skipped && r.Skipped >= 9, $"fired once per item after t = 10 ({r.Fired} fired, {r.Skipped} skipped)");
        Check(r.LastItem != null && r.LastSource == model.GetElement("sink") && r.LastFired >= 29, $"the last firing: {r.LastItem} at {r.LastFired}");
    }

    static void TestPropertyMetric()
    {
        // 'lane' is written by the reaction (0 at the start, 1 from t = 10): the end value is 1
        var set = new Study(SwitchModel()).Metric("lane", "src.property:lane").WithRunTime(30.2).Run();
        Check(set.Runs.Count == 1 && set.Runs[0].Error == null && set.Runs[0].Metrics["lane"] == 1, $"the property's end value ({set.Runs[0].Metrics.GetValueOrDefault("lane")}, {set.Runs[0].Error})");
        var check = new Study(SwitchModel()).Metric("lane", "src.property:lane").WithRunTime(30.2).Check();
        Check(check.Ok, "a property only a reaction writes is valid: " + string.Join(" | ", check.Errors));
        // a property given at the build, never changed: its build value
        var c = SwitchModel();
        c.Elements.Find(e => e.Id == "a").Set("properties", new List<PropertySettings> { PropertySettings.Number("late", 3) });
        set = new Study(c).Metric("late", "a.property:late").WithRunTime(5).Run();
        Check(set.Runs[0].Metrics["late"] == 3, "a build-time property reads its value");
        check = new Study(c).Metric("late", "a.property:lat").WithRunTime(5).Check();
        Check(!check.Ok && check.Errors[0].Contains("no property 'lat'") && check.Errors[0].Contains("'late'"),
              "an unknown property is an error with a did-you-mean: " + string.Join(" | ", check.Errors));
        c.Elements.Find(e => e.Id == "b").Set("properties", new List<PropertySettings> { PropertySettings.OfText("kind", "x") });
        check = new Study(c).Metric("k", "b.property:kind").WithRunTime(5).Check();
        Check(!check.Ok && check.Errors[0].Contains("not a number"), "a text property is refused: " + string.Join(" | ", check.Errors));
    }

    static void TestStopResume()
    {
        // a stop for a time: the queue reaching 3 stops the source for 5
        var c = Model();
        c.Elements.Add(Source("src", 1)); c.Elements.Add(Queue("q")); c.Elements.Add(Server("srv", 3)); c.Elements.Add(El("sink", "Sink"));
        Connect(c, "src", "q"); Connect(c, "q", "srv"); Connect(c, "srv", "sink");
        var hold = new ReactionConfig("hold", "q");
        hold.Set("condition", "element.content >= 3");
        hold.AddAction("Stop", target: "src", duration: 5);
        c.Reactions.Add(hold);
        var (model, _) = RunModel(c, 60);
        var src = model.GetElement("src");
        double stopped = src.GetTimeInState(ElementState.STOPPED);
        Check(model.ReactionsById["hold"].Fired > 0 && stopped >= 5, $"the source was stopped ({stopped} time units, {model.ReactionsById["hold"].Fired} firings)");
        Check(src.GetStatsOutputCount() < 55, $"fewer arrivals than without the reaction ({src.GetStatsOutputCount()})");

        // an AfterCurrent stop for a time starts when the job in hand ends and lasts its whole time: the first item
        // arrives at 1, its job 1..101; a stop for 20 at 30 → stopped 101..121 (it was cut: never stopped)
        foreach (double horizon in new[] { 110.0, 200.0 })
        {
            var ca = Model();
            ca.Elements.Add(Source("src", 1)); ca.Elements.Add(Server("srv", 100)); ca.Elements.Add(El("sink", "Sink"));
            Connect(ca, "src", "srv"); Connect(ca, "srv", "sink");
            var brk = At("break", 30);
            brk.AddAction("Stop", target: "srv", mode: "AfterCurrent", duration: 20);
            ca.Reactions.Add(brk);
            var (ma, _) = RunModel(ca, horizon);
            double down = ma.GetElement("srv").GetTimeInState(ElementState.STOPPED);
            Check(Math.Abs(down - (horizon < 150 ? 9 : 20)) < 1e-9, $"AfterCurrent stop for 20 at 30, job 1..101: stopped from 101 for 20 ({down} by {horizon})");
        }

        // two reactions: the queue full (≥ 4) stops the source, the queue drained (≤ 1) resumes it
        var c2 = Model();
        c2.Elements.Add(Source("src", 1)); c2.Elements.Add(Queue("q")); c2.Elements.Add(Server("srv", 3)); c2.Elements.Add(El("sink", "Sink"));
        Connect(c2, "src", "q"); Connect(c2, "q", "srv"); Connect(c2, "srv", "sink");
        var full = new ReactionConfig("full", "q");
        full.Set("condition", "element.content >= 4");
        full.AddAction("Stop", target: "src");
        var drained = new ReactionConfig("drained", "q");
        drained.Set("signal", "ItemExited");
        drained.Set("condition", "element.content <= 1");
        drained.AddAction("Resume", target: "src");
        c2.Reactions.Add(full); c2.Reactions.Add(drained);
        var (m2, _) = RunModel(c2, 200);
        var q = m2.GetElement("q");
        Check(q.GetStatsContentMax() <= 5, $"the queue stays small ({q.GetStatsContentMax()} at most)");
        Check(m2.ReactionsById["full"].Fired > 0 && m2.ReactionsById["drained"].Fired > 0 && m2.GetElement("src").GetStatsOutputCount() > 50,
              $"stopped and resumed by different reactions; the source kept going ({m2.GetElement("src").GetStatsOutputCount()} out)");
    }

    static void TestReleaseGate()
    {
        // orders: every 10 time units, release 3 of the parts waiting at the gate
        var c = Model();
        c.Elements.Add(Source("src", 1)); c.Elements.Add(El("gate", "Queue")); c.Elements.Add(Server("srv", 0.5));
        c.Elements.Add(El("sink", "Sink"));
        c.Elements.Find(e => e.Id == "gate").Set("capacity", 200);
        c.Elements.Find(e => e.Id == "gate").Set("gated", true);
        Connect(c, "src", "gate"); Connect(c, "gate", "srv"); Connect(c, "srv", "sink");
        var orders = new ReactionConfig("orders");
        orders.Set("signal", "Every"); orders.Set("period", 10.0); orders.Set("firstTime", 10.0);
        orders.AddAction("Release", target: "gate", value: 3);
        c.Reactions.Add(orders);
        var (model, _) = RunModel(c, 95);
        double done = model.GetElement("sink").GetStatsInputCount();
        Check(done == 27, $"9 orders of 3 released by t = 95 ({done} done)");
        double made = model.GetElement("src").GetStatsOutputCount();
        Check(model.GetElement("gate").GetQueueLength() == made - 27, $"the rest waits at the gate ({model.GetElement("gate").GetQueueLength()} of {made})");

        // kanban: two released at the start, then one per part that leaves the station (empty value = 1)
        var k = Model();
        k.Elements.Add(Source("src", 1)); k.Elements.Add(El("gate", "Queue")); k.Elements.Add(Server("srv", 3));
        k.Elements.Add(El("sink", "Sink"));
        k.Elements.Find(e => e.Id == "gate").Set("capacity", 200);
        k.Elements.Find(e => e.Id == "gate").Set("gated", true);
        Connect(k, "src", "gate"); Connect(k, "gate", "srv"); Connect(k, "srv", "sink");
        var start = new ReactionConfig("start"); start.Set("signal", "RunStarted");
        start.AddAction("Release", target: "gate", value: 2);
        var pull = new ReactionConfig("pull", "srv"); pull.Set("signal", "ItemExited");
        pull.AddAction("Release", target: "gate");
        k.Reactions.Add(start); k.Reactions.Add(pull);
        var (km, _) = RunModel(k, 60);
        Check(km.GetElement("srv").GetStatsContentMax() <= 2, $"never more than two parts past the gate ({km.GetElement("srv").GetStatsContentMax()})");
        Check(km.GetElement("sink").GetStatsInputCount() >= 18, $"the station keeps working ({km.GetElement("sink").GetStatsInputCount()} done)");

        // errors: a release needs a queue released on command; the number must be whole
        var bad = Model();
        bad.Elements.Add(Source("src", 1)); bad.Elements.Add(Queue("q")); bad.Elements.Add(El("sink", "Sink"));
        Connect(bad, "src", "q"); Connect(bad, "q", "sink");
        var rel = new ReactionConfig("rel", "q"); rel.AddAction("Release", target: "q"); bad.Reactions.Add(rel);
        string e1 = Fails(() => new HeadlessModelFactory(new SimClock(1), enableLogging: false).BuildModel(bad));
        Check(e1 != null && e1.Contains("released on command") && e1.Contains("rel"), "a release on a plain queue fails the build: " + e1);
        var rel2 = new ReactionConfig("rel", "q"); rel2.AddAction("Release", value: 1.5);
        bad.Reactions.Clear(); bad.Reactions.Add(rel2);
        bad.Elements[1] = El("q", "Queue"); bad.Elements[1].Set("gated", true);
        string e2 = Fails(() => new HeadlessModelFactory(new SimClock(1), enableLogging: false).BuildModel(bad));
        Check(e2 != null && e2.Contains("whole number"), "1.5 items fails the build: " + e2);
    }

    static ReactionConfig At(string id, double t)
    {
        var r = new ReactionConfig(id);
        r.Set("signal", "AtTime");
        r.Set("atTime", t);
        return r;
    }

    static void TestStopGroups()
    {
        // orders stop the station at 5 and resume it at 12; an incident stops it at 10 and is fixed at 20: the orders'
        // resume must not end the incident's stop (stopped 5 → 20), nor a resume of the default group
        var c = Model();
        c.Elements.Add(Source("src", 1)); c.Elements.Add(Queue("q")); c.Elements.Add(Server("srv", 1)); c.Elements.Add(El("sink", "Sink"));
        Connect(c, "src", "q"); Connect(c, "q", "srv"); Connect(c, "srv", "sink");
        var r = At("noOrders", 5); r.AddAction("Stop", target: "srv", group: "orders"); c.Reactions.Add(r);
        r = At("incident", 10); r.AddAction("Stop", target: "srv", group: "incident"); c.Reactions.Add(r);
        r = At("order", 12); r.AddAction("Resume", target: "srv", group: "orders"); r.AddAction("Resume", target: "srv"); c.Reactions.Add(r);
        r = At("fixed", 20); r.AddAction("Resume", target: "srv", group: "incident"); c.Reactions.Add(r);
        var (model, _) = RunModel(c, 40);
        var srv = model.GetElement("srv");
        double st = srv.GetTimeInState(ElementState.STOPPED);
        Check(Math.Abs(st - 15) < 1e-6, $"stopped from the orders' stop (5) to the incident's end (20): {st}");
        Check(model.GetElement("sink").GetStatsInputCount() > 20, $"runs again after 20 ({model.GetElement("sink").GetStatsInputCount()} out)");

        // without groups (all in the default group) the order's resume ends the incident too: stopped 5 → 12
        var c2 = Model();
        c2.Elements.Add(Source("src", 1)); c2.Elements.Add(Queue("q")); c2.Elements.Add(Server("srv", 1)); c2.Elements.Add(El("sink", "Sink"));
        Connect(c2, "src", "q"); Connect(c2, "q", "srv"); Connect(c2, "srv", "sink");
        r = At("noOrders", 5); r.AddAction("Stop", target: "srv"); c2.Reactions.Add(r);
        r = At("incident", 10); r.AddAction("Stop", target: "srv"); c2.Reactions.Add(r);
        r = At("order", 12); r.AddAction("Resume", target: "srv"); c2.Reactions.Add(r);
        var (m2, _) = RunModel(c2, 40);
        st = m2.GetElement("srv").GetTimeInState(ElementState.STOPPED);
        Check(Math.Abs(st - 7) < 1e-6, $"one group: the resume ends both stops ({st})");

        // team members: a group's resume calls back only the members that group stopped
        var c3 = SimuLean.Testing.ReferenceModels.ResourceSharedTeam();
        r = new ReactionConfig("offA"); r.Set("signal", "RunStarted");
        r.AddAction("Stop", state: "OFF_SHIFT", team: "team", count: 1, group: "a");
        r.AddAction("Stop", state: "OFF_SHIFT", team: "team", count: 1, group: "b");
        c3.Reactions.Add(r);
        r = At("backA", 1000); r.AddAction("Resume", team: "team", count: 0, group: "a"); c3.Reactions.Add(r);
        var (m3, _) = RunModel(c3, 2000);
        double off1 = m3.Executors.First(x => x.Name == "Team_1").GetTimeInState(ElementState.Of("OFF_SHIFT"));
        double off2 = m3.Executors.First(x => x.Name == "Team_2").GetTimeInState(ElementState.Of("OFF_SHIFT"));
        Check(Math.Abs(off2 - 1000) < 1e-6 && Math.Abs(off1 - 2000) < 1e-6,
              $"group b's stop takes the member still working; group a's resume calls back only its own (off {off1}, {off2})");
    }

    static void TestOrderAndOnlyIf()
    {
        // one reaction: at the run start 'left' = 3; at each end of process, decrement, then stop the station only if it
        // reached 0 (the 'only if' sees the decrement): exactly three items, then stopped
        var c = Model();
        c.Elements.Add(Source("src", 1)); c.Elements.Add(Queue("q")); c.Elements.Add(Server("srv", 1)); c.Elements.Add(El("sink", "Sink"));
        Connect(c, "src", "q"); Connect(c, "q", "srv"); Connect(c, "srv", "sink");
        var init = new ReactionConfig("init");
        init.Set("signal", "RunStarted");
        init.AddAction("SetElementProperty", target: "srv", name: "left", value: 3);
        c.Reactions.Add(init);
        var gate = new ReactionConfig("gate", "srv");
        gate.Set("signal", "ProcessEnded");
        gate.Set("timing", "Immediate");
        gate.AddAction("SetElementProperty", name: "left", value: "element.left - 1");
        gate.AddAction("Stop", mode: "AfterCurrent", condition: "element.left <= 0");
        c.Reactions.Add(gate);
        var (model, _) = RunModel(c, 30);
        Check(model.GetElement("sink").GetStatsInputCount() == 3, $"three items, then stopped ({model.GetElement("sink").GetStatsInputCount()})");
        Check(model.ReactionsById["gate"].Fired == 3, $"fired per item ({model.ReactionsById["gate"].Fired})");

        // two reactions on the same signal and delivery run in the order they were built: 'dec' then 'check'
        foreach (string delivery in new[] { "Immediate", "NextEvent" })
        {
            var c2 = Model();
            c2.Elements.Add(Source("src", 1)); c2.Elements.Add(El("sink", "Sink"));
            Connect(c2, "src", "sink");
            c2.Lists.Add(new ListConfig { Id = "log", Name = "log" });
            foreach (string id in new[] { "first", "second", "third" })
            {
                var r = new ReactionConfig(id, "sink");
                r.Set("timing", delivery);
                r.AddAction("SetElementProperty", name: "order", value: id == "first" ? "1" : id == "second" ? "element.order * 10 + 2" : "element.order * 10 + 3");
                c2.Reactions.Add(r);
            }
            var (m2, _) = RunModel(c2, 1.5);
            Check(m2.GetElement("sink").Properties.GetDouble("order") == 123, $"{delivery}: build order ({m2.GetElement("sink").Properties.GetDouble("order")})");
        }

        var bad = Model();
        bad.Elements.Add(Source("src", 1)); bad.Elements.Add(El("sink", "Sink")); Connect(bad, "src", "sink");
        var br = new ReactionConfig("broken", "sink");
        br.AddAction("SetElementProperty", name: "x", value: 1, condition: "element.x >");
        bad.Reactions.Add(br);
        string error = Fails(() => RunModel(bad, 1));
        Check(error != null && error.Contains("broken") && error.Contains("only if"), $"a bad 'only if' fails the build naming it ({error})");
    }

    static void TestLabelsAndLists()
    {
        var c = Model();
        c.Elements.Add(Source("src", 1)); c.Elements.Add(Queue("q")); c.Elements.Add(Server("srv", 0.5)); c.Elements.Add(El("sink", "Sink"));
        Connect(c, "src", "q"); Connect(c, "q", "srv"); Connect(c, "srv", "sink");
        c.Lists.Add(new ListConfig { Id = "log", Name = "log" });
        var tag = new ReactionConfig("tag", "q");
        tag.AddAction("SetItemLabel", name: "tag", value: "now() * 2");
        var log = new ReactionConfig("log", "sink");
        log.AddAction("PushToList", name: "log", value: "item.tag");
        c.Reactions.Add(tag); c.Reactions.Add(log);
        var (model, clock) = RunModel(c, 20);
        var list = clock.Context.GetList("log");
        var values = list.Entries.Select(e => Convert.ToDouble(e.Value)).ToList();
        double sunk = model.GetElement("sink").GetStatsInputCount();
        Check(values.Count == sunk && sunk >= 18, $"one value per item at the sink ({values.Count} values, {sunk} items)");
        Check(values.All(v => v > 0 && Math.Abs(v / 2 - Math.Round(v / 2)) < 1e-9), $"each value is the label set at the queue, twice its entry time ({string.Join(", ", values.Take(4))}…)");
    }

    static void TestDeliveryAndStateFilter()
    {
        int Fired(string delivery, string state = null)
        {
            var c = Model();
            c.Elements.Add(Source("src", 2)); c.Elements.Add(Server("srv", 1)); c.Elements.Add(El("sink", "Sink"));
            Connect(c, "src", "srv"); Connect(c, "srv", "sink");
            var r = new ReactionConfig("count", "srv");
            r.Set("signal", "StateChanged");
            r.Set("timing", delivery);
            if (state != null) r.Set("state", state);
            r.AddAction("SetElementProperty", name: "n", value: "element.n + 1");
            c.Reactions.Add(r);
            var (model, _) = RunModel(c, 40);
            var srv = model.GetElement("srv");
            Check(srv.Properties.TryGetDouble("n", out double n) && n == model.ReactionsById["count"].Fired,
                  $"{delivery}{(state != null ? " / " + state : "")}: the property counts the firings ({n} vs {model.ReactionsById["count"].Fired})");
            return model.ReactionsById["count"].Fired;
        }
        int next = Fired("NextEvent"), now = Fired("Immediate"), busy = Fired("NextEvent", "PROCESSING");
        Check(next == now && next >= 38, $"both deliveries see every state change ({next}, {now})");
        Check(busy >= 19 && busy <= 21, $"only the changes to PROCESSING with the filter ({busy})");
    }

    static void TestDeterminism()
    {
        SimulationConfig RandomModel(int seed)
        {
            var c = SwitchModel();
            c.Seed = seed;
            c.Reactions[0].Set("condition", "rand() < 0.5");
            c.Reactions[0].Settings = new ReactionSettings();
            c.Reactions[0].Set("condition", "rand() < 0.5");
            c.Reactions[0].AddAction("SetElementProperty", target: "src", name: "lane", value: "pick(1, 0, 1, 1)");
            c.Elements.Find(e => e.Id == "a").Set("delayStrategy.strategyType", "Exponential");
            return c;
        }
        (int, double, double) Once(int seed)
        {
            var (m, _) = RunModel(RandomModel(seed), 200);
            return (m.ReactionsById["switch"].Fired, m.GetElement("a").GetStatsOutputCount(), m.GetElement("a").GetStatsStayTimeMean());
        }
        var r1 = Once(3); var r2 = Once(3); var r3 = Once(4);
        Check(r1.Equals(r2), $"same seed, same firings and results ({r1} / {r2})");
        Check(!r1.Equals(r3), $"another seed, other draws ({r1} / {r3})");
    }

    static void TestBuildErrors()
    {
        string Error(Action<ReactionConfig> edit)
        {
            var c = SwitchModel();
            edit(c.Reactions[0]);
            return Fails(() => new HeadlessModelFactory(new SimClock(1), enableLogging: false).BuildModel(c));
        }
        string e1 = Error(r => r.Sources[0] = "nope");
        Check(e1 != null && e1.Contains("'switch'") && e1.Contains("'nope'"), $"an unknown source: {e1}");
        string e2 = Error(r => { r.Set("signal", "StateChanged"); r.AddAction("SetItemLabel", name: "x", value: 1); });
        Check(e2 != null && e2.Contains("action 2") && e2.Contains("item signal"), $"an item label on a signal without an item: {e2}");
        string e3 = Error(r => r.Set("condition", "now( >= 1"));
        Check(e3 != null && e3.Contains("condition"), $"an expression that does not parse: {e3}");
        string e4 = Error(r => r.AddAction("PushToList", name: "nope", value: 1));
        Check(e4 != null && e4.Contains("no list 'nope'"), $"an unknown list: {e4}");
        string e5 = Fails(() => SwitchModel().Reactions[0].Set("signal", "Arrived"));
        Check(e5 != null && e5.Contains("ItemEntered") && e5.Contains("switch"), $"an unknown signal fails when written, listing the signals: {e5}");
        string e7 = Fails(() => SwitchModel().Reactions[0].Set("actions[0].colour", "red"));
        Check(e7 != null && e7.Contains("colour") && e7.Contains("switch"), $"an action field the record does not have fails when written: {e7}");
        string e6 = Error(r => r.AddAction("Stop", target: "src", duration: -1));
        Check(e6 != null && e6.Contains("duration"), $"a negative stop duration: {e6}");
    }

    static void TestRunError()
    {
        var c = SwitchModel();
        // a table named at run time (a constant name is checked when the model is built)
        c.Reactions[0].Set("condition", "table(now() >= 0 ? 'nope' : 'x', 1, 'x') > 0");
        string e = Fails(() => RunModel(c, 20));
        Check(e != null && e.Contains("Reaction 'switch'") && e.Contains("'nope'"), $"the error names the reaction and the cause: {e}");
    }

    static void TestCatalog()
    {
        var c = SwitchModel();
        c.Reactions[0].AddAction("Stop", target: "a", duration: 2);
        var keys = ModelParameterCatalog.ForReaction(c.Reactions[0]).Select(p => p.Key).ToList();
        Check(keys.SequenceEqual(new[] { "reactionEnabled", "actions[0].value", "actions[1].duration" }),
              $"enabled and the actions' numbers are offered, nothing else ({string.Join(", ", keys)})");
        Check(ModelParameterCatalog.Undecided(c).Count == 0, $"nothing undecided ({string.Join(", ", ModelParameterCatalog.Undecided(c))})");

        var set = new Study(SwitchModel()).Factor("reaction:switch.reactionEnabled", "true", "false").Metric("b", "b.input").WithRunTime(30.2).Run();
        Check(set.Runs.Count == 2 && set.Runs[0].Metrics["b"] > 15 && set.Runs[1].Metrics["b"] == 0,
              $"a study switches the reaction on and off (b {set.Runs[0].Metrics["b"]} / {set.Runs[1].Metrics["b"]})");
        var lane = new Study(SwitchModel()).Factor("reaction:switch.actions[0].value", "0", "1").Metric("b", "b.input").WithRunTime(30.2).Run();
        Check(lane.Runs[0].Metrics["b"] == 0 && lane.Runs[1].Metrics["b"] > 15, $"and an action's number ({lane.Runs[0].Metrics["b"]} / {lane.Runs[1].Metrics["b"]})");
    }

    static void TestProcessEnded()
    {
        var c = Model();
        c.Elements.Add(Source("src", 2)); c.Elements.Add(Server("srv", 1)); c.Elements.Add(El("sink", "Sink"));
        Connect(c, "src", "srv"); Connect(c, "srv", "sink");
        c.Lists.Add(new ListConfig { Id = "done", Name = "done" });
        var r = new ReactionConfig("finished", "srv");
        r.Set("signal", "ProcessEnded");
        r.AddAction("SetItemLabel", name: "finished_at", value: "now()");
        var log = new ReactionConfig("log", "sink");
        log.AddAction("PushToList", name: "done", value: "item.finished_at");
        c.Reactions.Add(r); c.Reactions.Add(log);
        var (model, clock) = RunModel(c, 41);
        var srv = model.GetElement("srv");
        Check(model.ReactionsById["finished"].Fired == (int)srv.GetStatsOutputCount() && model.ReactionsById["finished"].Fired >= 19, $"once per processed item ({model.ReactionsById["finished"].Fired}, {srv.GetStatsOutputCount()} out)");
        var values = clock.Context.GetList("done").Entries.Select(e => Convert.ToDouble(e.Value)).ToList();
        Check(values.Count > 0 && values.All(v => v > 0), $"the item carried the time its process ended ({string.Join(", ", values.Take(3))}…)");
    }

    static void TestProcessEndedImmediateSeesItemInside()
    {
        var c = Model();
        c.Elements.Add(Source("src", 2)); c.Elements.Add(Server("srv", 1)); c.Elements.Add(El("sink", "Sink"));
        Connect(c, "src", "srv"); Connect(c, "srv", "sink");
        c.Lists.Add(new ListConfig { Id = "inside", Name = "inside" });
        var r = new ReactionConfig("painted", "srv");
        r.Set("signal", "ProcessEnded");
        r.Set("timing", "Immediate");
        r.AddAction("SetItemLabel", name: "inside", value: "element.content");
        var log = new ReactionConfig("log", "sink");
        log.AddAction("PushToList", name: "inside", value: "item.inside");
        c.Reactions.Add(r); c.Reactions.Add(log);
        var (_, clock) = RunModel(c, 41);
        var values = clock.Context.GetList("inside").Entries.Select(e => Convert.ToDouble(e.Value)).ToList();
        Check(values.Count >= 10 && values.All(v => v == 1), $"the station still held the item when its process ended ({string.Join(", ", values.Take(5))}…)");
    }

    static void TestTimeSignals()
    {
        int Fired(string signal, Action<ReactionConfig> set, double horizon, out double last)
        {
            var c = SwitchModel();
            var r = new ReactionConfig("tick");
            r.Set("signal", signal);
            set(r);
            r.AddAction("SetElementProperty", target: "sink", name: "n", value: "get('sink', 'n') + 1");
            c.Reactions.Add(r);
            var (model, _) = RunModel(c, horizon);
            last = model.ReactionsById["tick"].LastFired;
            model.GetElement("sink").Properties.TryGetDouble("n", out double n);
            Check(n == model.ReactionsById["tick"].Fired, $"{signal}: no element of its own, the actions name theirs ({n})");
            return model.ReactionsById["tick"].Fired;
        }
        Check(Fired("RunStarted", r => { }, 50, out double t0) == 1 && t0 == 0, $"run started: once, at 0 ({t0})");
        int every = Fired("Every", r => r.Set("period", 10.0), 95, out double tl);
        Check(every == 9 && tl == 90, $"every 10 until 95: 9 times, the last at 90 ({every}, {tl})");
        int from = Fired("Every", r => { r.Set("period", 10.0); r.Set("firstTime", 0.0); }, 95, out _);
        Check(from == 10, $"from time 0: 10 times ({from})");
        // a fire at exactly the horizon runs, as every event at that time does (documented: logic.md)
        int atEnd = Fired("Every", r => r.Set("period", 10.0), 100, out double te);
        Check(atEnd == 10 && te == 100, $"every 10 until 100: 10 times, the last at the horizon ({atEnd}, {te})");
        Check(Fired("Every", r => { r.Set("period", 10.0); r.Set("firstTime", 0.0); }, 100, out _) == 11, "from time 0 until 100: 11 times");
        Check(Fired("AtTime", r => r.Set("atTime", 42.0), 95, out double ta) == 1 && ta == 42, $"at 42: once ({ta})");

        string Error(Action<ReactionConfig> edit)
        {
            var c = SwitchModel();
            var r = new ReactionConfig("tick");
            edit(r);
            c.Reactions.Add(r);
            return Fails(() => new HeadlessModelFactory(new SimClock(1), enableLogging: false).BuildModel(c));
        }
        string e1 = Error(r => { r.Set("signal", "Every"); });
        Check(e1 != null && e1.Contains("period"), $"every without a period: {e1}");
        string e2 = Error(r => { r.Set("signal", "AtTime"); r.Set("atTime", 5.0); r.Sources.Add("src"); });
        Check(e2 != null && e2.Contains("time signal"), $"a time signal with elements: {e2}");
        string e3 = Error(r => { r.Set("signal", "RunStarted"); r.AddAction("Stop"); });
        Check(e3 != null && e3.Contains("element or team"), $"a stop of nothing on a time signal: {e3}");
    }

    static void TestTeamMembers()
    {
        // two operators; one is sent off when the run starts and called back at 1000
        var c = SimuLean.Testing.ReferenceModels.ResourceSharedTeam();
        var off = new ReactionConfig("off");
        off.Set("signal", "RunStarted");
        off.AddAction("Stop", state: "OFF_SHIFT", team: "team", count: 1);
        var back = new ReactionConfig("back");
        back.Set("signal", "AtTime");
        back.Set("atTime", 1000.0);
        back.AddAction("Resume", team: "team", count: 1);
        c.Reactions.Add(off); c.Reactions.Add(back);
        var (model, _) = RunModel(c, 2000);
        var t1 = model.Executors.First(x => x.Name == "Team_1");
        var t2 = model.Executors.First(x => x.Name == "Team_2");
        double offTime = t2.GetTimeInState(ElementState.Of("OFF_SHIFT"));
        Check(Math.Abs(offTime - 1000) < 1e-6, $"the last member was off until 1000 ({offTime})");
        Check(t1.GetTimeInState(ElementState.Of("OFF_SHIFT")) == 0, "the first one kept working");
        var (plain, _) = RunModel(SimuLean.Testing.ReferenceModels.ResourceSharedTeam(), 2000);
        double busy2 = model.Executors.First(x => x.Name == "Team_2").GetTimeInState(ElementState.PROCESSING);
        double busy2Plain = plain.Executors.First(x => x.Name == "Team_2").GetTimeInState(ElementState.PROCESSING);
        Check(busy2 < busy2Plain, $"so it worked less ({busy2:0} vs {busy2Plain:0} without the reactions)");

        var bad = SimuLean.Testing.ReferenceModels.ResourceSharedTeam();
        var r = new ReactionConfig("bad");
        r.Set("signal", "RunStarted");
        r.AddAction("Stop", team: "nope");
        bad.Reactions.Add(r);
        string e = Fails(() => new HeadlessModelFactory(new SimClock(1), enableLogging: false).BuildModel(bad));
        Check(e != null && e.Contains("no resource team 'nope'"), $"an unknown team: {e}");
    }

    static void TestResults()
    {
        var (model, _) = RunModel(SwitchModel(), 30.2);
        var o = SimuLean.Results.RunResults.Capture(model).Find(SimuLean.Results.ResultScope.Reaction, "switch");
        Check(o != null && o["fired"] == model.ReactionsById["switch"].Fired && o["not_met"] == model.ReactionsById["switch"].Skipped,
              $"fired / not_met in the results ({o?["fired"]}, {o?["not_met"]})");
        var set = new Study(SwitchModel()).Factor("reaction:switch.reactionEnabled", "true", "false").Metric("f", "reaction:switch.fired").WithRunTime(30.2).Run();
        Check(set.Runs[0].Metrics["f"] > 15 && set.Runs[1].Metrics["f"] == 0, $"a study's metric reaction:switch.fired ({set.Runs[0].Metrics["f"]}, {set.Runs[1].Metrics["f"]})");
        var w = SwitchModel();
        w.WarmupTime = 20;
        var (wm, _) = RunModel(w, 30.2);
        double warm = SimuLean.Results.RunResults.Capture(wm).Find(SimuLean.Results.ResultScope.Reaction, "switch")["fired"];
        Check(warm >= 9 && warm <= 11, $"after a warm-up at 20 only the last ten count ({warm})");
    }

    static void TestNoSubscribers()
    {
        var c = SwitchModel();
        c.Reactions.Clear();
        // the routing reads src's property 'lane': without the reaction that sets it, it is declared (or the build says so)
        c.Elements.Find(e => e.Id == "src").Set(SimuLean.Serialization.PropertyRecords.Key, new List<PropertySettings> { PropertySettings.Number("lane", 0) });
        var (model, clock) = RunModel(c, 10);
        Check(clock.Context.Signals.Count == 0 && model.ReactionsById.Count == 0, "no subscriptions, no reactions");
    }

    // ── an admission condition that reads a property a reaction sets ───
    // Writing a property (SetElementProperty) does more than store the value: it wakes the elements whose
    // admission reads the property, and their refused items are offered again at the same time.

    /// <summary>3 parts at 0 → q → st (1 slot, 1 each, admits while get('Gate', 'open') == 1) → sink; Gate holds open = 0;
    /// a reaction at 5 sets open = 1.</summary>
    static SimulationConfig GateModel(Action<SimulationConfig> edit = null)
    {
        var c = Model(1, 50);
        var src = El("src", "Source");
        src.Set("mode", "Schedule");
        src.Set("arrivalsTable", new Dictionary<string, List<string>>
            { ["Time"] = new List<string> { "0" }, ["Name"] = new List<string> { "P" }, ["Q"] = new List<string> { "3" } });
        c.Elements.Add(src);
        c.Elements.Add(Queue("q", 10));
        var st = Server("st", 1);
        st.Set("inputStrategy.strategyType", "Condition");
        st.Set("inputStrategy.condition", "get('Gate', 'open') == 1");
        c.Elements.Add(st);
        var gate = Queue("Gate", 1);
        gate.Set("properties", new List<PropertySettings> { PropertySettings.Number("open", 0) });
        c.Elements.Add(gate);
        c.Elements.Add(El("sink", "Sink"));
        Connect(c, "src", "q"); Connect(c, "q", "st"); Connect(c, "st", "sink");
        var open = At("open", 5);
        open.AddAction("SetElementProperty", target: "Gate", name: "open", value: 1);
        c.Reactions.Add(open);
        edit?.Invoke(c);
        return c;
    }

    // the times parts enter st, and q's content at the end (horizon 50)
    static (string entries, int left) GateRun(SimulationConfig c)
    {
        var clock = new SimClock(c.Seed);
        var model = new HeadlessModelFactory(clock, enableLogging: false);
        model.BuildModel(c);
        var times = new List<string>();
        model.GetElement("st").ItemEntered += (e, it) => times.Add(clock.GetSimulationTime().ToString(System.Globalization.CultureInfo.InvariantCulture));
        model.StartModel();
        clock.AdvanceClock(50);
        return (string.Join(" ", times), model.GetElement("q").GetQueueLength());
    }

    static void Poke(ReactionConfig r, string target)
    {
        r.AddAction("Stop", target: target, group: "poke");
        r.AddAction("Resume", target: target, group: "poke");
    }

    static void TestAdmissionWakeUp()
    {
        var (e, left) = GateRun(GateModel());
        Check(e == "5 6 7" && left == 0, $"open = 1 at 5 alone: the refused parts are offered again at once ({e}; {left} left in q)");
        (e, left) = GateRun(GateModel(c =>
        {
            c.Elements.Find(x => x.Id == "src").Set("arrivalsTable", new Dictionary<string, List<string>>
                { ["Time"] = new List<string> { "0", "8" }, ["Name"] = new List<string> { "P", "P" }, ["Q"] = new List<string> { "3", "1" } });
        }));
        Check(e == "5 6 7 8" && left == 0, $"and a later arrival passes as usual ({e}; {left} left)");

        // only a property a condition reads wakes: another one writes the value and offers nothing
        (e, left) = GateRun(GateModel(c => c.Reactions[0].Settings.Actions[0].Name = "other"));
        Check(e == "" && left == 3, $"a property no condition reads offers nothing ({e}; {left} left)");
        // the condition may read the property of its own element, or through a computed name (then any write wakes)
        (e, _) = GateRun(GateModel(c =>
        {
            var st = c.Elements.Find(x => x.Id == "st");
            st.Set("inputStrategy.condition", "element.open == 1");
            st.Set("properties", new List<PropertySettings> { PropertySettings.Number("open", 0) });
            c.Reactions[0].Settings.Actions[0].Target = "st";
        }));
        Check(e == "5 6 7", $"element.open of the station itself ({e})");
        (e, _) = GateRun(GateModel(c =>
        {
            var st = c.Elements.Find(x => x.Id == "st");
            st.Set("inputStrategy.condition", "get('Gate', item.which) == 1");
            c.Elements.Find(x => x.Id == "src").Set("createLabels", new List<string> { "which = 'open'" });
        }));
        Check(e == "5 6 7", $"a computed property name: every write wakes ({e})");

        // Retry: a condition that reads no property (time, content, a table) is offered again by a reaction's Retry
        (e, left) = GateRun(GateModel(c =>
        {
            c.Elements.Find(x => x.Id == "st").Set("inputStrategy.condition", "now() >= 5");
            c.Reactions[0].Settings.Actions.Clear();
            c.Reactions[0].AddAction("Retry", target: "st");
        }));
        Check(e == "5 6 7" && left == 0, $"Retry of the station at 5 ({e}; {left} left)");
        (e, left) = GateRun(GateModel(c =>
        {
            c.Elements.Find(x => x.Id == "st").Set("inputStrategy.condition", "now() >= 5");
            c.Reactions[0].Settings.Actions.Clear();
            c.Reactions[0].AddAction("SetElementProperty", target: "Gate", name: "open", value: 1);
        }));
        Check(e == "" && left == 3, $"without Retry such a condition is not evaluated again ({e}; {left} left)");
        Check(Fails(() => new HeadlessModelFactory(new SimClock(1)).BuildModel(GateModel(c => { c.Reactions[0].Settings.Actions.Clear(); c.Reactions[0].AddAction("Retry"); })))
              ?.Contains("choose the element") == true, "a Retry on a time signal needs its element");

        // the former recipes still work (now redundant)
        (e, _) = GateRun(GateModel(c => Poke(c.Reactions[0], "q")));
        Check(e == "5 6 7", $"Stop + Resume of the queue in the same reaction: the end of the stop calls Unblock ({e})");
        (e, _) = GateRun(GateModel(c => Poke(c.Reactions[0], "st")));
        Check(e == "5 6 7", $"Stop + Resume of the station: its end asks upstream again ({e})");
        (e, _) = GateRun(GateModel(c =>
        {
            c.Elements.Find(x => x.Id == "q").Set("gated", true);
            c.Reactions[0].AddAction("Release", target: "q", value: 100);
        }));
        Check(e == "5 6 7", $"a queue released on command: Release re-offers (Unblock) ({e})");
        (e, _) = GateRun(GateModel(c =>
        {
            c.Elements.Find(x => x.Id == "st").Set("inputStrategy.condition", "item.type == 'X' || get('Gate', 'open') == 1");
            var x = El("srcX", "Source");
            x.Set("mode", "Schedule");
            x.Set("arrivalsTable", new Dictionary<string, List<string>>
                { ["Time"] = new List<string> { "6" }, ["Name"] = new List<string> { "X" }, ["Q"] = new List<string> { "1" } });
            c.Elements.Add(x); Connect(c, "srcX", "st");
        }));
        Check(e == "5 6 7 8", $"another origin's part (6) does not delay the gate's ({e})");

        // max wait: the parts no longer wait for a timeout
        (e, left) = GateRun(GateModel(c =>
        {
            var q = c.Elements.Find(x => x.Id == "q"); q.Set("maxWait", 7.0); q.Set("onTimeout", "KeepWaiting");
        }));
        Check(e == "5 6 7" && left == 0, $"maxWait 7, KeepWaiting: the parts left at the gate's opening ({e}; {left} left)");
        SimulationConfig TimeoutPoke(double maxWait) => GateModel(c =>
        {
            var q = c.Elements.Find(x => x.Id == "q"); q.Set("maxWait", maxWait); q.Set("onTimeout", "KeepWaiting");
            var w = new ReactionConfig("timeout", "q"); w.Set("signal", "WaitTimedOut");
            Poke(w, "q");
            c.Reactions.Add(w);
        });
        (e, _) = GateRun(TimeoutPoke(7));
        Check(e == "5 6 7", $"maxWait 7 + a poke on WaitTimedOut: the opening moved them first ({e})");
        (e, left) = GateRun(TimeoutPoke(2));
        Check(e == "5 6 7" && left == 0, $"maxWait 2 + the same poke: the pokes before the opening do nothing, the opening does ({e}; {left} left)");
        (e, left) = GateRun(GateModel(c =>
        {
            c.Elements.Add(El("lost", "Sink")); Connect(c, "q", "lost");
            var q = c.Elements.Find(x => x.Id == "q"); q.Set("maxWait", 7.0); q.Set("onTimeout", "Reroute"); q.Set("timeoutTarget", "lost");
        }));
        Check(e == "" && left == 0, $"maxWait 7, Reroute: the parts leave for the timeout target, never re-evaluated at st ({e}; {left} left)");
    }
    // ── Set Item Look ───────────────────────────────────────

    /// <summary>A random line: src (exponential) → q → srv (exponential, 2 slots) → sink, a reaction on srv's process end
    /// with <paramref name="actions"/> (null = no reaction at all).</summary>
    static SimulationConfig LookModel(SignalDelivery timing, Action<ReactionConfig> actions)
    {
        var c = Model(11, 500);
        var src = Source("src", 1);
        src.Set("interArrivalDistribution.strategyType", "Exponential");
        src.Set("interArrivalDistribution.exponentialRate", 1.0);
        c.Elements.Add(src);
        c.Elements.Add(Queue("q"));
        var srv = Server("srv", 1.6, 2);
        srv.Set("delayStrategy.strategyType", "Exponential");
        srv.Set("delayStrategy.exponentialRate", 1 / 1.6);
        c.Elements.Add(srv);
        c.Elements.Add(El("sink", "Sink"));
        Connect(c, "src", "q"); Connect(c, "q", "srv"); Connect(c, "srv", "sink");
        if (actions != null)
        {
            var r = new ReactionConfig("look", "srv");
            r.Set("signal", "ProcessEnded");
            r.Set("timing", timing.ToString());
            actions(r);
            c.Reactions.Add(r);
        }
        return c;
    }

    // every element statistic, in a fixed order
    static string ElementResults(HeadlessModelFactory model)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var o in SimuLean.Results.RunResults.Capture(model).Of(SimuLean.Results.ResultScope.Element))
            foreach (var m in o.Metrics) sb.Append(o.Id).Append('.').Append(m.Key).Append('=').Append(m.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(';');
        return sb.ToString();
    }

    static void TestSetItemLook()
    {
        // the look is set on the item, outside its labels
        Item seen = null;
        var c = LookModel(SignalDelivery.Immediate, r =>
        {
            r.AddAction("SetItemLook", color: "#FF8000", scale: 1.5);
            r.AddAction("SetItemLook", color: "blue", condition: "now() < 0");   // only if: never — the look stays
        });
        var clock = new SimClock(c.Seed);
        var model = new HeadlessModelFactory(clock, enableLogging: false);
        model.BuildModel(c);
        model.GetElement("sink").ItemEntered += (e, it) => seen = it;
        model.StartModel();
        clock.AdvanceClock(50);
        Check(seen?.Look != null && seen.Look.Color.Value.ToString() == "#FF8000" && seen.Look.Scale == 1.5,
              $"the item that left srv carries the look ({seen?.Look})");
        Check(seen != null && !seen.HasLabel("color") && !seen.HasLabel("scale") && !seen.HasLabel("look"), "no label written");
        Check(model.ReactionsById["look"].Fired > 0, "the reaction fired");

        // a second action changes only what it sets
        var item = new Item(0);
        item.SetLook(new ItemLook(new LookColor(1, 0, 0), 2));
        item.SetLook(new ItemLook(null, double.NaN));
        item.SetLook(new ItemLook(LookColor.Names["green"]));
        Check(item.Look.Color.Value.Equals(LookColor.Names["green"]) && item.Look.Scale == 2, $"a colour keeps the scale ({item.Look})");
        Check(LookColor.TryParse("#0f0", out var g, out _) && g.ToString() == "#00FF00" && LookColor.TryParse("#11223380", out var h, out _) && h.ToString() == "#11223380",
              "#RGB and #RRGGBBAA");

        // results identical to the same model without the action (Immediate: also identical to no reaction at all — nothing scheduled)
        string Results(SimulationConfig cfg) { var (m, _) = RunModel(cfg, 500); return ElementResults(m); }
        string none = Results(LookModel(SignalDelivery.Immediate, null));
        string empty = Results(LookModel(SignalDelivery.Immediate, r => { }));
        string look = Results(LookModel(SignalDelivery.Immediate, r => r.AddAction("SetItemLook", color: "red", scale: 2)));
        Check(none.Length > 0 && look == none && look == empty, "Immediate: the same results as without the action, and as no reaction");
        string emptyNext = Results(LookModel(SignalDelivery.NextEvent, r => { }));
        string lookNext = Results(LookModel(SignalDelivery.NextEvent, r => r.AddAction("SetItemLook", color: "red", scale: 0.5)));
        Check(lookNext == emptyNext && emptyNext.Length > 0, "Next Event: the same results with and without a look action");

        // errors: no item signal, a bad colour, a bad scale, nothing to set
        string Build(Action<ReactionConfig> edit, string signal = "ProcessEnded")
            => Fails(() => new HeadlessModelFactory(new SimClock(1)).BuildModel(LookModel(SignalDelivery.NextEvent, r => { r.Set("signal", signal); edit(r); })));
        Check(Build(r => r.AddAction("SetItemLook", color: "red"), "StateChanged")?.Contains("an item look needs an item signal") == true, "an item signal is needed");
        Check(Build(r => r.AddAction("SetItemLook", color: "reddish"))?.Contains("'reddish' is not a colour") == true, "an unknown colour fails");
        Check(Build(r => r.AddAction("SetItemLook", color: "#12345"))?.Contains("not a colour") == true, "a malformed hex fails");
        Check(Build(r => r.AddAction("SetItemLook", scale: -1))?.Contains("the scale -1 must be > 0") == true, "a scale ≤ 0 fails");
        Check(Build(r => r.AddAction("SetItemLook"))?.Contains("give the colour, the scale or the look variant") == true, "a look that sets nothing fails");

        // a look variant: a text, or computed from the item (here its id's parity); it keeps the colour set before it
        Item last = null;
        var vc = LookModel(SignalDelivery.Immediate, r =>
        {
            r.AddAction("SetItemLook", color: "red");
            r.AddAction("SetItemLook", value: "id % 2 == 0 ? 'Even' : 'Odd'");
        });
        var vclock = new SimClock(vc.Seed);
        var vmodel = new HeadlessModelFactory(vclock, enableLogging: false);
        vmodel.BuildModel(vc);
        vmodel.GetElement("sink").ItemEntered += (e, it) => last = it;
        vmodel.StartModel();
        vclock.AdvanceClock(50);
        Check(last?.Look?.Variant == (last.GetId() % 2 == 0 ? "Even" : "Odd") && last.Look.Color.Value.Equals(LookColor.Names["red"]),
              $"the variant is computed from the item and the colour kept ({last?.Look})");
        var vi = new Item(0);
        vi.SetLook(new ItemLook(null, double.NaN, "Primer"));
        vi.SetLook(new ItemLook(null, 2));
        Check(vi.Look.Variant == "Primer" && vi.Look.Scale == 2, $"a scale keeps the variant ({vi.Look})");
        string variantResults = Results(LookModel(SignalDelivery.Immediate, r => r.AddAction("SetItemLook", value: "'Primer'")));
        Check(variantResults == none, "a look variant changes no result");
        Check(Build(r => r.AddAction("SetItemLook", color: "red")) == null, "a good look builds");
    }

    // ── signals for the views and visual actions ────────────────────────────

    static ElementConfig DelayEl(string id, double mean, int capacity)
    {
        var e = El(id, "Delay");
        e.Set("capacity", capacity);
        e.Set("delayStrategy.strategyType", "Exponential");
        e.Set("delayStrategy.exponentialRate", 1 / mean);
        return e;
    }

    /// <summary>src (exponential) → d (Delay, 3 places) → srv (1 slot) → q2 (1 place) → srv2 → sink: the Delay and srv
    /// block now and then. <paramref name="reactions"/> adds reactions (null = none).</summary>
    static SimulationConfig VisualModel(Action<SimulationConfig> reactions)
    {
        var c = Model(23, 400);
        var src = Source("src", 1);
        src.Set("interArrivalDistribution.strategyType", "Exponential");
        src.Set("interArrivalDistribution.exponentialRate", 1.0);
        c.Elements.Add(src);
        c.Elements.Add(DelayEl("d", 2.5, 3));
        var srv = Server("srv", 0.9);
        srv.Set("delayStrategy.strategyType", "Exponential");
        srv.Set("delayStrategy.exponentialRate", 1 / 0.9);
        c.Elements.Add(srv);
        c.Elements.Add(Queue("q2", 1));
        var srv2 = Server("srv2", 0.95);
        srv2.Set("delayStrategy.strategyType", "Exponential");
        srv2.Set("delayStrategy.exponentialRate", 1 / 0.95);
        c.Elements.Add(srv2);
        c.Elements.Add(El("sink", "Sink"));
        Connect(c, "src", "d"); Connect(c, "d", "srv"); Connect(c, "srv", "q2"); Connect(c, "q2", "srv2"); Connect(c, "srv2", "sink");
        reactions?.Invoke(c);
        return c;
    }

    /// <summary>The view-only reactions of every visual kind on every new signal (and a look).</summary>
    static void VisualReactions(SimulationConfig c)
    {
        var enter = new ReactionConfig("enter", "d");
        enter.Set("signal", "ItemEntered");
        enter.AddAction("MoveItem", place: "Path_end", via: "Path_*", durationMode: "Fraction", duration: 0.5);
        enter.AddAction("TurnItem", motion: "Flow", duration: 1, withPrevious: true);
        enter.AddAction("MoveItem", place: "id % 2 == 0 ? 'Slot_A' : 'Slot_B'", durationMode: "Rest");
        c.Reactions.Add(enter);
        var ready = new ReactionConfig("ready", "d");
        ready.Set("signal", "ItemReady");
        ready.AddAction("AnimatePart", part: "Table", amount: 90, duration: 2, returnAfter: true);
        c.Reactions.Add(ready);
        var blocked = new ReactionConfig("blocked", "d", "srv");
        blocked.Set("signal", "ItemBlocked");
        blocked.AddAction("ShowPart", part: "Lamp");
        blocked.AddAction("Effect", effect: "Blink", durationMode: "Rest");
        c.Reactions.Add(blocked);
        var started = new ReactionConfig("started", "srv");
        started.Set("signal", "ProcessStarted");
        started.Set("timing", "NextEvent");   // a view-only reaction is delivered in the step whatever its timing
        started.AddAction("AttachItem", part: "Robot");
        started.AddAction("AnimatePart", part: "Robot", motion: "Translate", amount: 0.5, axis: "X", durationMode: "Speed", duration: 1, ease: "Linear");
        started.AddAction("DetachItem");
        started.AddAction("HidePart", part: "Door", condition: "item.id % 2 == 0");
        c.Reactions.Add(started);
        var look = new ReactionConfig("look", "srv");
        look.Set("signal", "ProcessStarted");
        look.AddAction("SetItemLook", color: "red");
        c.Reactions.Add(look);
    }

    sealed class CueRecorder : IVisualCueSink
    {
        public readonly List<VisualCue> Cues = new List<VisualCue>();
        public void OnCue(VisualCue cue) => Cues.Add(cue);
    }

    static (string results, long events, HeadlessModelFactory model) RunVisual(SimulationConfig c, double time, IVisualCueSink view = null, bool attachFirst = false)
    {
        var clock = new SimClock(c.Seed);
        if (view != null && attachFirst) clock.Context.Signals.AttachViews(view);
        var model = new HeadlessModelFactory(clock, enableLogging: false);
        model.BuildModel(c);
        if (view != null && !attachFirst) clock.Context.Signals.AttachViews(view);
        model.StartModel();
        clock.AdvanceClock(time);
        return (ElementResults(model), clock.EventsExecuted, model);
    }

    static void TestNewSignals()
    {
        // model reactions on the new signals: counts, the stay at entry, the process duration
        var c = VisualModel(m =>
        {
            var enter = new ReactionConfig("stay", "d"); enter.Set("signal", "ItemEntered");
            enter.AddAction("SetItemLabel", name: "stayAtEntry", value: "signal.stay"); m.Reactions.Add(enter);
            var ready = new ReactionConfig("ready", "d"); ready.Set("signal", "ItemReady"); ready.Set("timing", "Immediate");
            ready.AddAction("SetItemLabel", name: "readyAt", value: "now()"); m.Reactions.Add(ready);
            var started = new ReactionConfig("started", "srv"); started.Set("signal", "ProcessStarted"); started.Set("timing", "Immediate");
            started.AddAction("SetItemLabel", name: "work", value: "signal.stay"); m.Reactions.Add(started);
            var blocked = new ReactionConfig("blocked", "d", "srv"); blocked.Set("signal", "ItemBlocked");
            blocked.AddAction("SetItemLabel", name: "blockedAt", value: "now()"); m.Reactions.Add(blocked);
        });
        var clock = new SimClock(c.Seed);
        var model = new HeadlessModelFactory(clock, enableLogging: false);
        model.BuildModel(c);
        var seen = new List<Item>();
        var enteredAt = new Dictionary<Item, double>();
        model.GetElement("d").ItemEntered += (e, it) => enteredAt[it] = clock.GetSimulationTime();
        model.GetElement("sink").ItemEntered += (e, it) => seen.Add(it);
        int startedRaised = 0, blockedRaised = 0;
        var blockedItems = new HashSet<Item>();
        model.GetElement("srv").ItemProcessStarted += (e, it, d) => startedRaised++;
        model.GetElement("d").ItemBlocked += (e, it) => { blockedRaised++; blockedItems.Add(it); };
        model.StartModel();
        clock.AdvanceClock(400);
        Check(seen.Count > 200, $"items went through ({seen.Count})");
        bool staysOk = seen.All(it => it.HasLabel("stayAtEntry") && it.GetLabelOrDefault("stayAtEntry") > 0
                                      && Math.Abs(it.GetLabelOrDefault("readyAt") - enteredAt[it] - it.GetLabelOrDefault("stayAtEntry")) < 1e-9);
        Check(staysOk, "signal.stay at a Delay's entry is the item's delay: it is ready entry + stay later");
        Check(seen.All(it => it.GetLabelOrDefault("work") > 0), "signal.stay at a process start is the work's duration");
        Check(model.ReactionsById["started"].Fired == startedRaised && startedRaised >= seen.Count, $"process started once per job ({startedRaised})");
        Check(model.ReactionsById["ready"].Fired >= seen.Count, "item ready once per item of the Delay");
        Check(blockedRaised > 0 && blockedRaised == blockedItems.Count, $"item blocked once per refused item ({blockedRaised} for {blockedItems.Count} items)");
        Check(model.ReactionsById["blocked"].Fired >= blockedRaised, "the reaction hears both elements' blocked items");

        // a paced line: one Indexed per vehicle on the line, with its position and the takt as its stay
        var lc = Model(5, 30);
        lc.Elements.Add(Source("src", 1));
        var line = new ElementConfig("line", "PacedLine", "line") { Settings = new PacedLineSettings { Positions = 3, Takt = SamplerSettings.Constant(2) } };
        lc.Elements.Add(line);
        lc.Elements.Add(El("sink", "Sink"));
        Connect(lc, "src", "line"); Connect(lc, "line", "sink");
        var idx = new ReactionConfig("idx", "line"); idx.Set("signal", "Indexed"); idx.Set("timing", "Immediate");
        idx.AddAction("SetItemLabel", name: "pitch", value: "signal.pitch");
        idx.AddAction("SetItemLabel", name: "takt", value: "signal.stay");
        lc.Reactions.Add(idx);
        var lineView = new CueRecorder();
        var idxCue = new ReactionConfig("idxCue", "line"); idxCue.Set("signal", "Indexed");
        idxCue.AddAction("AnimatePart", part: "Hanger", amount: 30, durationMode: "Fraction", duration: 0.5, returnAfter: true, condition: "signal.pitch == 1");
        lc.Reactions.Add(idxCue);
        var (_, _, lm) = RunVisual(lc, 30, lineView);
        var r = lm.ReactionsById["idx"];
        Check(r.Fired > 20, $"indexed once per vehicle on the line at each index ({r.Fired})");
        var pl = (PacedLine)lm.GetElement("line");
        Check(pl.IndexCount > 5 && r.Fired <= pl.IndexCount * 3, $"at most 3 per index ({r.Fired} for {pl.IndexCount} indexes)");
        Check(lineView.Cues.Count > 0 && lineView.Cues.All(q => q.Pitch == 1 && q.Stay == 2 && q.Steps[0].Duration == 1),
              "a cue at pitch 1 only (its 'only if'), with the takt as its stay: half of it is 1 s");
    }

    static void TestVisualActionsIdentical()
    {
        // headless: identical element results and event counts with and without the view-only reactions
        var (none, eventsNone, _) = RunVisual(VisualModel(null), 400);
        var (with, eventsWith, mw) = RunVisual(VisualModel(VisualReactions), 400);
        Check(none.Length > 0 && with == none, "headless: the same element results with the visual reactions");
        Check(eventsWith == eventsNone, $"headless: the same number of events ({eventsWith} vs {eventsNone})");
        Check(mw.ReactionsById["enter"].Fired == 0 && mw.ReactionsById["started"].Fired == 0, "headless: the visual-only reactions are not even hooked");
        Check(mw.ReactionsById["look"].Fired > 0, "a look reaction still records the look headless (a later visual shows it)");
        Check(mw.ReactionsById["look"].ViewOnly && mw.ReactionsById["enter"].NeedsView && !mw.ReactionsById["look"].NeedsView, "view only / needs a view");

        // with a view attached (before or after the build): still identical, and the cues arrive
        foreach (bool first in new[] { false, true })
        {
            var view = new CueRecorder();
            var (viewed, eventsViewed, mv) = RunVisual(VisualModel(VisualReactions), 400, view, first);
            string when = first ? "attached before the build" : "attached after the build";
            Check(viewed == none && eventsViewed == eventsNone, $"a view {when}: the same results and events ({eventsViewed} vs {eventsNone})");
            var enter = view.Cues.Where(q => q.Reaction.Name == "enter").ToList();
            double entered = mv.GetElement("d").GetStatsInputCount();
            Check(enter.Count == entered && enter.Count > 200, $"{when}: one cue per entry ({enter.Count} for {entered})");
            Check(enter.All(q => q.Steps.Count == 3 && q.Stay > 0 && Math.Abs(q.Steps[0].Duration - 0.5 * q.Stay) < 1e-12
                                 && q.Steps[1].Action.WithPrevious && q.Steps[1].Duration == 1 && q.Steps[1].Action.Motion == VisualMotion.Flow
                                 && q.Steps[2].Place == (q.Item.GetId() % 2 == 0 ? "Slot_A" : "Slot_B") && double.IsNaN(q.Steps[2].Duration)
                                 && q.Steps[0].Place == "Path_end" && q.Steps[0].Action.Via == "Path_*"),
                  $"{when}: a fraction of the stay in seconds, alongside the previous one, a place computed per item, the rest left to the view");
            var started = view.Cues.Where(q => q.Reaction.Name == "started").ToList();
            Check(started.Count > 200 && started.All(q => q.Signal == SignalKind.ProcessStarted && q.Stay > 0
                                                          && q.Steps.Count == (q.Item.GetId() % 2 == 0 ? 4 : 3)
                                                          && q.Steps[0].Kind == ReactionActionKind.AttachItem && q.Steps[0].Duration == 0
                                                          && double.IsNaN(q.Steps[1].Duration) && q.Steps[1].Action.Axis == VisualAxis.X),
                  $"{when}: process started: attach (instant), a translation at a speed (the view times it), an 'only if' per action");
            Check(view.Cues.Count(q => q.Reaction.Name == "blocked") > 0 && view.Cues.Any(q => q.Reaction.Name == "blocked" && q.Source.Name == "srv"),
                  $"{when}: blocked items of both elements");
            Check(view.Cues.Count(q => q.Reaction.Name == "ready") == mv.ReactionsById["ready"].Fired && mv.ReactionsById["ready"].Fired > 200,
                  $"{when}: one cue per firing");
            Check(!view.Cues.Any(q => q.Reaction.Name == "look"), $"{when}: a look sends no cue");
        }

        // a reaction disabled sends nothing; the same model run twice gives the same cues
        var v1 = new CueRecorder(); var v2 = new CueRecorder();
        RunVisual(VisualModel(VisualReactions), 100, v1); RunVisual(VisualModel(VisualReactions), 100, v2);
        Check(v1.Cues.Count == v2.Cues.Count && v1.Cues.Zip(v2.Cues, (a, b) => a.Time == b.Time && a.Reaction.Name == b.Reaction.Name).All(x => x),
              "the same seed, the same cues");
        var off = new CueRecorder();
        RunVisual(VisualModel(m => { VisualReactions(m); m.Reactions.Find(x => x.Id == "enter").Set("reactionEnabled", false); }), 100, off);
        Check(off.Cues.Count > 0 && !off.Cues.Any(q => q.Reaction.Name == "enter"), "a disabled reaction sends no cue");

        // a view-only reaction after a next-event model reaction on the same signal sees the label it wrote (build order),
        // with no event of its own
        Item painted = null;
        SimulationConfig Paint(bool look) => VisualModel(m =>
        {
            var label = new ReactionConfig("colour", "srv"); label.Set("signal", "ProcessStarted");
            label.AddAction("SetItemLabel", name: "colour", value: "'Blue'"); m.Reactions.Add(label);
            if (!look) return;
            var paint = new ReactionConfig("paint", "srv"); paint.Set("signal", "ProcessStarted");
            paint.AddAction("SetItemLook", value: "item.colour"); m.Reactions.Add(paint);
            var cue = new ReactionConfig("cue", "srv"); cue.Set("signal", "ProcessStarted");
            cue.AddAction("MoveItem", place: "item.colour", duration: 1); m.Reactions.Add(cue);
        });
        var pv = new CueRecorder();
        var pclock = new SimClock(23);
        pclock.Context.Signals.AttachViews(pv);
        var pm = new HeadlessModelFactory(pclock, enableLogging: false);
        pm.BuildModel(Paint(true));
        pm.GetElement("sink").ItemEntered += (e, it) => painted = it;
        pm.StartModel();
        pclock.AdvanceClock(100);
        Check(painted?.Look?.Variant == "Blue", $"the look read the label the model reaction before it wrote ({painted?.Look})");
        Check(pv.Cues.Count > 0 && pv.Cues.All(q => q.Steps[0].Place == "Blue"), "the cue's place read it too");
        var (_, eventsLabel, _) = RunVisual(Paint(false), 100);
        Check(pclock.EventsExecuted == eventsLabel, $"no event of their own ({pclock.EventsExecuted} vs {eventsLabel})");

        // the view detached: no cue, nothing hooked
        var gone = new CueRecorder();
        var gclock = new SimClock(23);
        var gm = new HeadlessModelFactory(gclock, enableLogging: false);
        gm.BuildModel(VisualModel(VisualReactions));
        gclock.Context.Signals.AttachViews(gone);
        int hooked = gclock.Context.Signals.Count;
        gclock.Context.Signals.DetachViews();
        gm.StartModel();
        gclock.AdvanceClock(50);
        Check(gone.Cues.Count == 0 && gclock.Context.Signals.Count < hooked, $"detached: no cue ({gone.Cues.Count}), fewer subscriptions ({gclock.Context.Signals.Count} < {hooked})");
        Check(!VisualAction.IsPlaceExpression("WorkSocket (1)") && VisualAction.IsPlaceExpression("pick(1, 'A')") && VisualAction.IsPlaceExpression("item.bay")
              && !VisualAction.IsPlaceExpression("Next.Take"), "a copied node's name stays a name; a call, a label read are expressions");
    }

    static void TestVisualBuildErrors()
    {
        string Build(Action<ReactionConfig> edit, string signal = "ItemEntered", string source = "d")
            => Fails(() => new HeadlessModelFactory(new SimClock(1)).BuildModel(VisualModel(m =>
            {
                var r = signal == "Every" ? new ReactionConfig("r") : new ReactionConfig("r", source);
                r.Set("signal", signal);
                if (signal == "Every") r.Set("period", 10);
                edit(r);
                m.Reactions.Add(r);
            })));
        string mixed = Build(r => { r.AddAction("SetItemLabel", name: "x", value: 1); r.AddAction("MoveItem", place: "Exit", duration: 1); });
        Check(mixed?.Contains("either view only or a model reaction") == true && mixed.Contains("Split it"), "a model action with a visual one is refused: " + mixed);
        string mixedLook = Build(r => { r.AddAction("SetItemLook", color: "red"); r.AddAction("Stop", target: "src", duration: 1); });
        Check(mixedLook?.Contains("either view only") == true, "a look with a stop is refused: " + mixedLook);
        Check(Build(r => { r.AddAction("SetItemLook", color: "red"); r.AddAction("MoveItem", place: "Exit", duration: 1); }) == null, "a look with a move is view only: it builds");
        Check(Build(r => r.AddAction("MoveItem", duration: 1))?.Contains("give the place") == true, "a move needs its place");
        Check(Build(r => r.AddAction("MoveItem", place: "Exit"))?.Contains("give the duration") == true, "seconds need a number");
        Check(Build(r => r.AddAction("MoveItem", place: "Exit", duration: -1))?.Contains("must be ≥ 0") == true, "a negative duration");
        Check(Build(r => r.AddAction("MoveItem", place: "Exit", durationMode: "Fraction", duration: 1.5))?.Contains("(0, 1]") == true, "a fraction above 1");
        Check(Build(r => r.AddAction("MoveItem", place: "Exit", durationMode: "Fraction", duration: 0.5), "ItemExited")?.Contains("needs a signal that knows it") == true,
              "a fraction of the stay on a signal without one");
        Check(Build(r => r.AddAction("MoveItem", place: "Exit", durationMode: "Fraction", duration: 0.5), "ItemEntered", "q2")?.Contains("does not know") == true,
              "a fraction of the stay at the entry of a Queue (it does not know its items' stay)");
        Check(Build(r => r.AddAction("MoveItem", place: "Exit", durationMode: "Speed", duration: 0))?.Contains("must be > 0") == true, "a speed of 0");
        Check(Build(r => r.AddAction("AnimatePart", part: "Lamp", duration: 1), "Every")?.Contains("clock signal") == true, "a visual action on a clock signal");
        Check(Build(r => r.AddAction("MoveItem", place: "Exit", duration: 1), "StateChanged")?.Contains("needs an item signal") == true, "a move on a state change");
        Check(Build(r => r.AddAction("AnimatePart", part: "Lamp", amount: 45, duration: 1), "StateChanged") == null, "a part animated on a state change builds");
        Check(Build(r => r.AddAction("AnimatePart", duration: 1))?.Contains("give the part") == true, "an animation needs its part");
        Check(Build(r => r.AddAction("AnimatePart", part: "Table", motion: "Translate", duration: 1))?.Contains("give the amount (metres)") == true, "a translation needs its amount");
        Check(Build(r => r.AddAction("AnimatePart", part: "Lift", motion: "Translate", place: "MySlot", duration: 1)) == null,
              "a translation to a place (along its axis) needs no amount");
        Check(Build(r => r.AddAction("AnimatePart", part: "Lift", motion: "Rotate", place: "Rest", duration: 1)) == null,
              "back to the rest pose needs no amount");
        Check(Build(r => r.AddAction("AnimatePart", part: "Lift", motion: "Rotate", duration: 1))?.Contains("give the amount (degrees)") == true,
              "a rotation needs its angle");
        Check(Build(r => r.AddAction("AnimatePart", part: "Lift", motion: "Rotate", place: "Rest", amount: 90, duration: 1))?.Contains("takes no amount") == true,
              "the rest pose takes no amount");
        Check(Build(r => r.AddAction("AnimatePart", part: "Table", motion: "Flow", duration: 1))?.Contains("Flow turns an item") == true, "a part does not turn to the flow");
        Check(Build(r => r.AddAction("MoveItem", place: "Exit", motion: "Square", duration: 1)) == null, "an item moves square to the element's axes");
        Check(Build(r => r.AddAction("MoveItem", place: "Exit", motion: "Square", via: "Path_*", duration: 1))?.Contains("no via") == true,
              "a square move makes its own corner: no via");
        Check(Build(r => r.AddAction("MoveItem", place: "Exit", motion: "Rotate", duration: 1))?.Contains("moves straight") == true,
              "an item moves, it does not rotate");
        Check(Build(r => r.AddAction("AnimatePart", part: "Table", motion: "Square", duration: 1))?.Contains("Square moves an item") == true,
              "a part does not move square");
        Check(Build(r => r.AddAction("TurnItem", motion: "Rotate", duration: 1))?.Contains("give the angle") == true, "a turn by an angle needs it");
        Check(Build(r => r.AddAction("TurnItem", motion: "Translate", duration: 1))?.Contains("Move Item") == true, "an item does not translate by a turn");
        Check(Build(r => r.AddAction("AttachItem"))?.Contains("give the part") == true, "attach needs its part");
        Check(Build(r => r.AddAction("Effect", duration: 1))?.Contains("give the effect") == true, "an effect needs its name");
        Check(Build(r => r.AddAction("Effect", effect: "Spark", durationMode: "Speed", duration: 1))?.Contains("not a speed") == true, "an effect has no speed");
        Check(Build(r => r.AddAction("MoveItem", place: "Exit", duration: 1, withPrevious: true))?.Contains("no action before it") == true, "with previous on the first action");
        Check(Build(r => r.AddAction("MoveItem", place: "item.bay ==", duration: 1))?.Contains("(place)") == true, "a place expression that does not parse");
        Check(Build(r => { r.AddAction("MoveItem", place: "Exit", durationMode: "Rest"); r.AddAction("DetachItem", withPrevious: true); }) == null, "a good chain builds");
        Check(Fails(() => VisualModel(m => { var r = new ReactionConfig("r", "d"); r.AddAction("MoveItem", place: "Exit", durationMode: "Sometimes"); })) != null,
              "an unknown duration mode fails when written");
    }

    static void TestVisualCatalogAndConfig()
    {
        // every key of the reaction settings is decided; a visual action's numbers are not factors, a stop's duration still is
        Check(ParameterSchema.Undecided(typeof(ReactionSettings)).Count == 0, "every reaction setting decided: " + string.Join(", ", ParameterSchema.Undecided(typeof(ReactionSettings))));
        var c = VisualModel(m =>
        {
            VisualReactions(m);
            var stop = new ReactionConfig("hold", "srv"); stop.Set("signal", "ItemBlocked");
            stop.AddAction("Stop", target: "src", duration: 5); m.Reactions.Add(stop);
        });
        var keys = c.Reactions.SelectMany(r => ModelParameterCatalog.ForReaction(r).Select(p => r.Id + "." + p.Key)).ToList();
        Check(!keys.Any(k => k.StartsWith("enter.actions") || k.StartsWith("ready.actions") || k.StartsWith("started.actions") || k.StartsWith("blocked.actions")),
              "no visual action's field is a parameter: " + string.Join(", ", keys));
        Check(keys.Contains("hold.actions[0].duration") && keys.Contains("enter.reactionEnabled"), "a stop's duration and enabled stay parameters: " + string.Join(", ", keys));
        Check(ModelParameterCatalog.Undecided(c).Count == 0, "no undecided key: " + string.Join(", ", ModelParameterCatalog.Undecided(c)));
        string problem;
        try { problem = new Study(c).Factor("reaction:ready.actions[0].duration", "1", "3").Validate(); }
        catch (Exception e) { problem = e.Message; }
        Check(problem != null, "a visual action's duration refused as a factor: " + problem);

        // the config round-trips (JSON) with every visual field
        string json = ConfigJson.Serialize(c);
        var back = ConfigJson.Deserialize(json);
        Check(ConfigJson.Serialize(back) == json, "the config round-trips");
        var a = back.Reactions.Find(r => r.Id == "started").Settings.Actions[1];
        Check(a.Kind == ReactionActionKind.AnimatePart && a.Part == "Robot" && a.Motion == VisualMotion.Translate && a.Amount == 0.5 && a.Axis == VisualAxis.X
              && a.DurationMode == VisualDuration.Speed && a.Duration == 1 && a.Ease == VisualEase.Linear, "the fields read back");
        var paths = c.Reactions.Find(r => r.Id == "enter").Values().Select(v => v.path).ToList();
        Check(paths.Contains("actions[0].place") && paths.Contains("actions[0].via") && paths.Contains("actions[0].durationMode") && paths.Contains("actions[1].withPrevious"),
              "settings paths: " + string.Join(", ", paths));
        var edit = c.Reactions.Find(r => r.Id == "enter");
        edit.Set("actions[2].duration", 0.8); edit.Set("actions[2].durationMode", "Fraction");
        Check(edit.Get<double?>("actions[2].duration") == 0.8 && edit.Settings.Actions[2].DurationMode == VisualDuration.Fraction, "actions[2].duration / durationMode written by path");

        // the logic report: the visual reactions view only, in words
        var report = SimuLean.Logic.ModelLogic.Of(c);
        var enter = report.Owners.Find(o => o.Kind == "reaction" && o.Name == "enter");
        var sites = enter.Sites.Where(x => x.Key.StartsWith("actions[")).ToList();
        Check(sites.Count == 3 && sites.All(x => x.ViewOnly && x.Writes.Count == 0), "every visual action view only, writing nothing");
        Check(sites[0].Value == "move item to Path_end via Path_* (0.5 of the stay)" && sites[1].Value.Contains("with previous"),
              "in words: " + string.Join(" | ", sites.Select(x => x.Value)));
        var started = report.Owners.Find(o => o.Kind == "reaction" && o.Name == "started").Sites.Where(x => x.Key.StartsWith("actions[")).Select(x => x.Value).ToList();
        Check(started[1] == "animate part Robot Translate 0.5 about X (at 1 m/s)", "an animation in words: " + started[1]);
    }

    static void TestSetItemModel()
    {
        // Replace records the model's name on the item (outside its labels); Add Inside appends a content model per firing
        Item seen = null;
        var c = LookModel(SignalDelivery.Immediate, r =>
        {
            r.AddAction("SetItemLook", color: "red");
            r.AddAction("SetItemModel", model: "ToteFull", keepScale: true);
            r.AddAction("SetItemModel", model: "CardboardCarton", modelMode: "AddInside");
            r.AddAction("SetItemModel", model: "CardboardCarton", modelMode: "AddInside", scale: 0.5);
        });
        var clock = new SimClock(c.Seed);
        var model = new HeadlessModelFactory(clock, enableLogging: false);
        model.BuildModel(c);
        model.GetElement("sink").ItemEntered += (e, it) => seen = it;
        model.StartModel();
        clock.AdvanceClock(50);
        var look = seen?.Look;
        Check(look != null && look.Model == "ToteFull" && look.KeepScale && look.Color.Value.Equals(LookColor.Names["red"]),
              $"the item carries the model and keeps its colour ({look})");
        Check(look != null && look.Contents.Count == 2 && look.Contents[0].Model == "CardboardCarton" && look.Contents[0].Fitted
              && look.Contents[1].Scale == 0.5, $"each Add Inside adds a content model, fitted or scaled ({look})");
        Check(seen != null && !seen.HasLabel("model") && !seen.HasLabel("CardboardCarton"), "no label written");

        // a later change keeps the model and adds to the contents
        var item = new Item(0);
        item.SetLook(new ItemLook(null, model: "A"));
        item.SetLook(new ItemLook(null, contents: new[] { new ItemContentModel("Box") }));
        item.SetLook(new ItemLook(null, 2, contents: new[] { new ItemContentModel("Box", 0.3) }));
        Check(item.Look.Model == "A" && item.Look.Scale == 2 && item.Look.Contents.Count == 2, $"looks add up ({item.Look})");

        // results identical to the same model without the actions (view only)
        string Results(SimulationConfig cfg) { var (m, _) = RunModel(cfg, 500); return ElementResults(m); }
        string none = Results(LookModel(SignalDelivery.Immediate, null));
        string withModel = Results(LookModel(SignalDelivery.Immediate, r =>
        {
            r.AddAction("SetItemModel", model: "ToteFull");
            r.AddAction("SetItemModel", model: "CardboardCarton", modelMode: "AddInside");
        }));
        Check(none.Length > 0 && withModel == none, "Set Item Model changes no result");
        string emptyNext = Results(LookModel(SignalDelivery.NextEvent, r => { }));
        string modelNext = Results(LookModel(SignalDelivery.NextEvent, r => r.AddAction("SetItemModel", model: "CardboardCarton", modelMode: "AddInside")));
        Check(modelNext == emptyNext && emptyNext.Length > 0, "Next Event: the same results with and without the action");

        // errors: no item signal, no model, a bad scale, an unknown mode
        string Build(Action<ReactionConfig> edit, string signal = "ProcessEnded")
            => Fails(() => new HeadlessModelFactory(new SimClock(1)).BuildModel(LookModel(SignalDelivery.NextEvent, r => { r.Set("signal", signal); edit(r); })));
        Check(Build(r => r.AddAction("SetItemModel", model: "X"), "StateChanged")?.Contains("an item model needs an item signal") == true, "an item signal is needed");
        Check(Build(r => r.AddAction("SetItemModel"))?.Contains("give the model") == true, "a model is needed");
        Check(Build(r => r.AddAction("SetItemModel", model: "X", modelMode: "AddInside", scale: -1))?.Contains("must be > 0") == true, "a scale ≤ 0 fails");
        Check(Fails(() => LookModel(SignalDelivery.NextEvent, r => r.AddAction("SetItemModel", model: "X", modelMode: "Inside"))) != null, "an unknown mode fails");
        Check(Build(r => r.AddAction("SetItemModel", model: "X", modelMode: "AddInside")) == null, "a good action builds");
    }
}
