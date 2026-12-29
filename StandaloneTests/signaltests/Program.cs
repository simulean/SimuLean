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
        Run("A time reaction that is off does not keep a run going; switched on during it, it fires at the times that are left", TestTimeSignalsOff);
        Run("A Stacker's open stacks released at the cut-offs (a list of times), one position by its number, or on a signal; errors; the logic report", TestStackerTimedRelease);
        Run("Team members: stopped at the start, one called back later; errors", TestTeamMembers);
        Run("Results: a reaction's firings in RunResults, studies' metrics, the warm-up", TestResults);
        Run("Stop groups: a resume ends only the stops of its group (orders vs an incident)", TestStopGroups);
        Run("Order: reactions on one signal run in build order; an action's 'only if' sees the actions before it", TestOrderAndOnlyIf);
        Run("A queue is not released by a text; one that reads as a number is the number", TestReleaseOfATextIsRefused);
        Run("Release: a reaction releases a queue released on command (orders every period; one per item that leaves, kanban); errors", TestReleaseGate);
        Run("Admission reading a property a reaction sets: the write offers the refused parts again at once; a Retry action; the old recipes still work", TestAdmissionWakeUp);
        Run("Set Item Look: the item gets its colour / scale outside its labels; results identical to the model without the action; errors", TestSetItemLook);
        Run("Set Item Look fill: the fill reads a label or a prefix's sum against a capacity (key or capacity label); results unchanged; errors", TestSetItemLookFill);
        Run("Set Item Model: the item records the model it becomes and the models shown inside it, outside its labels; results identical to the model without the action; errors", TestSetItemModel);
        Run("New signals: process started (with its duration), item ready, item blocked once per item, indexed per vehicle; signal.stay and signal.pitch", TestNewSignals);
        Run("Visual actions: identical results and event counts with or without them (headless and with a view); the cues the view gets", TestVisualActionsIdentical);
        Run("Visual actions: build errors (mixed reactions refused, what each kind needs, durations against the signal)", TestVisualBuildErrors);
        Run("Visual actions: their fields are structural, their duration never a factor; the config round-trips; the logic report marks them view only", TestVisualCatalogAndConfig);
        Run("A team's members: Loading / Unloading per item they carry (signal.stay = the load / unload time); a view-only part animation on them gets its cues with identical results; errors", TestMemberLoadSignals);
        Run("A hand-over by waiting reactions: the carrier is held in its own state, the waits are answered by message or time out, counted; reproducible", TestHandoverByWaits);
        Run("Messages: to an element only its listeners hear it, to nobody every listener; a message that answers itself stops the run naming the loop", TestMessages);
        Run("A message that comes after the wait for it ran out is told at the end, with how many and the limit; not one in time, nor one meant for nobody in particular", TestLateMessages);
        Run("Looking for late messages costs little however many waits ran out, and the answers of others are not looked at", TestLateMessagesWork);
        Run("A message taken by a later wait of the same reaction is not late", TestWaitsAgain);
        Run("A late message is told for the reaction that no longer waited, though another one used it", TestLateForOneOnly);
        Run("Looking for late messages tells nothing of the labels it reads, and stops no run", TestLateMessagesQuiet);
        Run("A reaction to ItemReady of an element that never raises it is refused, naming what it raises", TestItemReadySources);
        Run("Waits, holds and messages: build errors name what is missing; a message nobody hears or nobody sends is warned", TestWaitBuildErrors);
        Run("Photo-eyes: blocked / cleared / jammed at the crossings of the lane's own travel and accumulation", TestEyeCrossingsFromTheLanesTravel);
        Run("Photo-eyes: a stop of the lane shifts its crossings", TestEyeStopShiftsTheCrossings);
        Run("Photo-eyes: a sensor clears when the item covering it leaves the lane", TestEyeClearsWhenTheItemLeaves);
        Run("Photo-eyes: reactions filter by sensor, read signal.sensor, and eye() reads a sensor", TestEyeSignalsAndEyeFunction);
        Run("Photo-eyes: a sensor off its lane, a repeated name, an unknown sensor or a lane without sensors fail the build", TestEyeBuildErrors);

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
        // a list of times, given in any order: each fires once, in time order; one past the horizon never does
        int list = Fired("AtTimes", r => r.Set("atTimes", new[] { 42.0, 7.0, 120.0 }), 95, out double tl2);
        Check(list == 2 && tl2 == 42, $"at 42, 7 and 120 until 95: twice, the last at 42 ({list}, {tl2})");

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
        string e4 = Error(r => { r.Set("signal", "AtTimes"); });
        Check(e4 != null && e4.Contains("give the times"), $"at times without a time: {e4}");
        string e5;   // refused when written or when built
        try { e5 = Error(r => { r.Set("signal", "AtTimes"); r.Set("atTimes", new[] { 5.0, -1.0 }); }); }
        catch (Exception ex) { e5 = ex.Message; }
        Check(e5 != null && e5.Contains("-1"), $"a negative time is refused: {e5}");
    }

    /// <summary>src (every 1, from 0) → a Stacker of <paramref name="positions"/> positions, 48 per stack → sink.</summary>
    static SimulationConfig StackerModel(int positions, string rule = "FirstNotFull")
    {
        var c = Model();
        c.Elements.Add(Source("src", 1));
        var st = El("st", "Stacker");
        st.Set("positionCount", positions); st.Set("capacity", 48); st.Set("selectionRule", rule);
        c.Elements.Add(st);
        c.Elements.Add(El("sink", "Sink"));
        Connect(c, "src", "st"); Connect(c, "st", "sink");
        return c;
    }

    // how many a queue releases is a number: a text released none, without a word
    static void TestReleaseOfATextIsRefused()
    {
        (string error, int left) Released(string value)
        {
            var c = Model();
            c.Elements.Add(Source("src", 1));
            var gate = Queue("gate"); gate.Set("gated", true);
            c.Elements.Add(gate);
            c.Elements.Add(El("sink", "Sink"));
            Connect(c, "src", "gate"); Connect(c, "gate", "sink");
            var r = new ReactionConfig("go"); r.Set("signal", "AtTime"); r.Set("atTime", 9.5);
            r.AddAction("Release", target: "gate", value: value);
            c.Reactions.Add(r);
            var f = new HeadlessModelFactory(new SimClock(1), enableLogging: false);
            string error = Fails(() => { f.BuildModel(c); f.StartModel(); f.Clock.AdvanceClock(9.9); });
            return (error, (int)(f.GetElement("sink")?.GetStatsInputCount() ?? 0));
        }
        var typed = Released("'all'");
        Check(typed.error != null && typed.error.Contains("'go'") && typed.error.Contains("the text 'all'") && !typed.error.Contains("t = "), "a constant text fails the build: " + typed.error);
        var found = Released("now() > 0 ? 'all' : 1");
        Check(found.error != null && found.error.Contains("'go'") && found.error.Contains("t = 9.5") && found.error.Contains("the text 'all'") && found.left == 0, "one worked out in the run stops it: " + found.error);
        Check(Released("now() > 0 ? '3' : 1") == (null, 3), "the text '3' releases 3");
        Check(Released("0") == (null, 0) && Released("now() > 0 ? 0 : 1") == (null, 0), "0, typed or worked out, stays as it was");
    }

    static void TestStackerTimedRelease()
    {
        // without a release the stacks only leave full: nothing by 40
        var (off, _) = RunModel(StackerModel(1), 40);
        Check(off.GetElement("sink").GetStatsInputCount() == 0, "no release: the partial stack stays");

        // the cut-offs: at 10.5 and 30.5 every open stack leaves, partial (items arrive at 1, 2, …: 10 + 20 out, 10 open at 40)
        var c = StackerModel(1);
        var cut = new ReactionConfig("cutoffs");
        cut.Set("signal", "AtTimes"); cut.Set("atTimes", new[] { 30.5, 10.5 });
        cut.AddAction("Release", target: "st");
        c.Reactions.Add(cut);
        var (model, _) = RunModel(c, 40);
        var st = (Stacker)model.GetElement("st");
        var sink = (Sink)model.GetElement("sink");
        Check(sink.GetStatsInputCount() == 2 && st.PartialStacksReleased == 2, $"two partial stacks out at the cut-offs ({sink.GetStatsInputCount()}, {st.PartialStacksReleased})");
        Check(model.ReactionsById["cutoffs"].Fired == 2 && model.ReactionsById["cutoffs"].LastFired == 30.5, "fired at 10.5 and 30.5");
        int open = st.Positions[0].Count;
        double outItems = st.StatsCollector.VarOutput.Value;
        Check(outItems + open == st.ItemsStacked && outItems == 30 && open == 10,
              $"the released stacks take their items out (Link statistics): {outItems} out + {open} open = {st.ItemsStacked} stacked");

        // one position on its own: a value names it (0-based); the other stack stays open
        var p = StackerModel(2, "RoundRobin");
        var one = new ReactionConfig("one"); one.Set("signal", "AtTime"); one.Set("atTime", 9.5);
        one.AddAction("Release", target: "st", value: 1);
        p.Reactions.Add(one);
        var (pm, _) = RunModel(p, 9.9);
        var ps = (Stacker)pm.GetElement("st");
        Check(pm.GetElement("sink").GetStatsInputCount() == 1 && ps.Positions[1].Count == 0 && ps.Positions[0].Count == 5,
              $"position 1 released, position 0 still open ({ps.Positions[0].Count} / {ps.Positions[1].Count})");

        // on a signal: the stacker's own entries, an expression naming the position; an empty position is nothing to release
        var s = StackerModel(2, "RoundRobin");
        var every = new ReactionConfig("tenth", "st"); every.Set("signal", "ItemEntered"); every.Set("condition", "item.id % 10 == 0");
        every.AddAction("Release", value: "item.id % 20 == 0 ? 1 : 0");
        s.Reactions.Add(every);
        var (sm, _) = RunModel(s, 41);
        Check(((Stacker)sm.GetElement("st")).PartialStacksReleased >= 3, $"released on a signal ({((Stacker)sm.GetElement("st")).PartialStacksReleased})");

        // a text is no position (it released position 0); one that reads as a number is
        (string error, int released) Position(string value)
        {
            var m = StackerModel(2, "RoundRobin");
            var r = new ReactionConfig("named"); r.Set("signal", "AtTime"); r.Set("atTime", 9.5);
            r.AddAction("Release", target: "st", value: value);
            m.Reactions.Add(r);
            var f = new HeadlessModelFactory(new SimClock(1), enableLogging: false);
            string error = Fails(() => { f.BuildModel(m); f.StartModel(); f.Clock.AdvanceClock(9.9); });
            return (error, ((Stacker)f.GetElement("st")).PartialStacksReleased);
        }
        var word = Position("now() > 0 ? 'left' : 0");
        Check(word.error != null && word.error.Contains("'named'") && word.error.Contains("the text 'left'") && word.released == 0, $"a text releases no stack ({word.released}): {word.error}");
        Check(Position("now() > 0 ? '1' : 0") == (null, 1), "the text '1' is position 1");

        // errors: a position the stacker does not have, a fraction; the message names a Stacker as a release target
        string Build(SimulationConfig m) => Fails(() => new HeadlessModelFactory(new SimClock(1), enableLogging: false).BuildModel(m));
        var bad = StackerModel(2);
        var r2 = new ReactionConfig("r2"); r2.Set("signal", "AtTime"); r2.Set("atTime", 5.0); r2.AddAction("Release", target: "st", value: 2);
        bad.Reactions.Add(r2);
        string e1 = Build(bad);
        Check(e1 != null && e1.Contains("positions 0 to 1") && e1.Contains("r2"), "position 2 of two fails the build: " + e1);
        bad.Reactions[0].Settings.Actions[0].Value = "0.5";
        string e2 = Build(bad);
        Check(e2 != null && e2.Contains("stack position") && e2.Contains("whole number"), "position 0.5 fails the build: " + e2);
        var q = StackerModel(1);
        q.Elements.Add(Queue("plain"));
        var r3 = new ReactionConfig("r3"); r3.Set("signal", "AtTime"); r3.Set("atTime", 5.0); r3.AddAction("Release", target: "plain");
        q.Reactions.Add(r3);
        string e3 = Build(q);
        Check(e3 != null && e3.Contains("Queue released on command or a Stacker"), "a plain queue still refused: " + e3);
        // the signalling Stacker (no target) is checked as a target is
        var own = StackerModel(2);
        var r4 = new ReactionConfig("r4", "st"); r4.Set("signal", "ItemEntered"); r4.AddAction("Release", value: 5);
        own.Reactions.Add(r4);
        string e4 = Build(own);
        Check(e4 != null && e4.Contains("positions 0 to 1"), "position 5 of the signalling stacker fails the build: " + e4);
        // inside another step the stacker could be sending a stack already: a release of a Stacker is never immediate
        r4.Settings.Actions[0].Value = null;
        r4.Set("timing", "Immediate");
        string e5 = Build(own);
        Check(e5 != null && e5.Contains("next event"), "an immediate release of a Stacker fails the build: " + e5);
        // without a target, a Stacker and a queue among the sources: the value would mean a position or a count
        r4.Set("timing", "NextEvent");
        var gate = Queue("gate"); gate.Set("gated", true); own.Elements.Add(gate);
        Connect(own, "gate", "sink");
        r4.Sources.Add("gate");
        string e6 = Build(own);
        Check(e6 != null && e6.Contains("Stackers only or to Queues only"), "a release of mixed sources fails the build: " + e6);

        // the logic report says what it does: the times in time order
        var report = SimuLean.Logic.ModelLogic.Of(c);
        var sites = report.Owners.Find(o => o.Kind == "reaction" && o.Name == "cutoffs").Sites;
        Check(sites.Any(x => x.Key == "signal" && x.Value == "at 10.5, 30.5"), "the times in words: " + string.Join(" | ", sites.Select(x => x.Value)));
        Check(sites.Any(x => x.Key == "actions[0]" && x.Value == "release every open stack of st"), "the release in words: " + string.Join(" | ", sites.Select(x => x.Value)));
        var onSignal = SimuLean.Logic.ModelLogic.Of(s).Owners.Find(o => o.Kind == "reaction" && o.Name == "tenth").Sites;
        Check(onSignal.Any(x => x.Key == "actions[0]" && x.Value == "release the stack on position item.id % 20 == 0 ? 1 : 0 of st"),
              "the signalling stacker's release in words: " + string.Join(" | ", onSignal.Select(x => x.Value)));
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

    static void TestTimeSignalsOff()
    {
        // ten items of 60 at once: the station is done at 600, and the run ends when nothing is left
        (double end, double busy, int fired) Ends(Action<ReactionConfig> set, bool on, (double at, bool on)? switched = null)
        {
            var c = Model();
            c.MaxSimulationTime = 20000; c.StopWhenEmpty = true;
            var src = El("src", "Source");
            src.Set("mode", "Schedule");
            src.Set("arrivalsTable", new Dictionary<string, List<string>> { ["Time"] = new List<string> { "0" }, ["Name"] = new List<string> { "a" }, ["Q"] = new List<string> { "10" } });
            c.Elements.Add(src); c.Elements.Add(Queue("q")); c.Elements.Add(Server("m", 60)); c.Elements.Add(El("sink", "Sink"));
            Connect(c, "src", "q"); Connect(c, "q", "m"); Connect(c, "m", "sink");
            if (set != null)
            {
                var r = new ReactionConfig("late");
                set(r);
                r.Set("reactionEnabled", on);
                r.AddAction("SetElementProperty", target: "sink", name: "n", value: 1);
                c.Reactions.Add(r);
            }
            var clock = new SimClock(1);
            var model = new HeadlessModelFactory(clock, enableLogging: false);
            model.BuildModel(c);
            model.StartModel();
            if (switched is (double at, bool to)) clock.Schedule(() => model.ReactionsById["late"].Enabled = to, at);
            clock.AdvanceClock(c.MaxSimulationTime);
            return (clock.GetSimulationTime(), model.GetElement("m").GetTimeInState(ElementState.PROCESSING) / clock.GetSimulationTime(), set == null ? 0 : model.ReactionsById["late"].Fired);
        }
        void AtTime(ReactionConfig r) { r.Set("signal", "AtTime"); r.Set("atTime", 5000.0); }
        void Times(ReactionConfig r) { r.Set("signal", "AtTimes"); r.Set("atTimes", new[] { 5000.0, 42.0, 120.0 }); }
        void Every(ReactionConfig r) { r.Set("signal", "Every"); r.Set("period", 250.0); }
        var none = Ends(null, false);
        Check(none.end == 600 && Math.Abs(none.busy - 1) < 1e-9, $"without a reaction it ends at 600, busy all the time ({none})");
        foreach (var (name, set) in new (string, Action<ReactionConfig>)[] { ("AtTime", AtTime), ("AtTimes", Times), ("Every", Every) })
        {
            var off = Ends(set, false);
            Check(off == none, $"{name}, off: as without it ({off})");
            var left = Ends(set, true, (130, false));
            Check(left.end == 600 && left.fired == (name == "AtTimes" ? 2 : 0), $"{name}, switched off at 130: its times to come no longer count ({left})");
        }
        var on = Ends(AtTime, true);
        Check(on.end == 5000 && on.fired == 1, $"on, the run waits for it ({on})");
        var half = Ends(Times, false, (100, true));
        Check(half.end == 5000 && half.fired == 2, $"switched on at 100: at 120 and 5000, and the run waits for them ({half})");
        var every = Ends(Every, false, (300, true));
        Check(every.fired == 79 && every.end == 20000, $"every 250, switched on at 300: from 500 on ({every})");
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

    static void TestHandoverByWaits()
    {
        var c = SimuLean.Testing.ReferenceModels.ReactionHandover();
        var (model, clock) = RunModel(c, 2000);
        var hold = model.ReactionsById["handover_hold"];
        var clear = model.ReactionsById["handover_clearance"];
        Check(hold.Fired > 50, $"a carrier is held at every set-down ({hold.Fired})");
        Check(hold.TimedOut < hold.Fired / 2, $"most waits are answered by the clearance ({hold.TimedOut} timed out of {hold.Fired})");
        Check(hold.Waiting <= 2 && hold.Waiting >= 0, $"at most one wait per carrier at the end ({hold.Waiting})");
        Check(clear.Fired == hold.Fired, $"every announcement is heard once ({clear.Fired} for {hold.Fired})");
        var results = SimuLean.Results.RunResults.Capture(model);
        var r = results.Find(SimuLean.Results.ResultScope.Reaction, "handover_hold");
        Check(r != null && r.TryGet(SimuLean.Results.ResultMetrics.TimedOut, out double to) && to == hold.TimedOut
              && r.TryGet(SimuLean.Results.ResultMetrics.Waiting, out _), "the waits are results (waiting, timed_out)");
        var other = results.Find(SimuLean.Results.ResultScope.Reaction, "handover_clearance");
        Check(other != null && other.TryGet(SimuLean.Results.ResultMetrics.Waiting, out _), "the clearance waits too: its results have them");
        bool held = false;
        foreach (var scope in new[] { SimuLean.Results.ResultScope.Element, SimuLean.Results.ResultScope.Team })
            foreach (var o in results.Of(scope))
                foreach (var kv in o.Metrics)
                    if (kv.Key.Contains("WAITING_HANDOVER") && kv.Value > 0) held = true;
        Check(held, "the held carriers' time is in their own state (WAITING_HANDOVER)");
        // slower than the same model without the hand-over, never faster
        var without = SimuLean.Testing.ReferenceModels.ResourceTransport();
        without.Seed = c.Seed;   // the same arrivals
        var (plain, _) = RunModel(without, 2000);
        double outHeld = model.GetElement("sink").GetStatsInputCount(), outPlain = plain.GetElement("sink").GetStatsInputCount();
        Check(outHeld > 0 && outHeld <= outPlain, $"the hand-over costs throughput ({outHeld} vs {outPlain})");
        var (again, _) = RunModel(SimuLean.Testing.ReferenceModels.ReactionHandover(), 2000);
        Check(again.ReactionsById["handover_hold"].TimedOut == hold.TimedOut && again.GetElement("sink").GetStatsInputCount() == outHeld,
              "same seed, same waits and results");
        // nobody answers: every wait runs out and the carriers set their items down anyway
        var unanswered = SimuLean.Testing.ReferenceModels.ReactionHandover();
        unanswered.Reactions.RemoveAll(x => x.Id == "handover_clearance");
        var (alone, _) = RunModel(unanswered, 2000);
        var lone = alone.ReactionsById["handover_hold"];
        Check(lone.Fired > 50 && lone.TimedOut >= lone.Fired - 2 && alone.GetElement("sink").GetStatsInputCount() > 0,
              $"unanswered, every wait times out and the flow goes on ({lone.TimedOut} of {lone.Fired})");
    }

    static void TestLateMessages()
    {
        // each item at 'a' asks, and waits `limit` for the answer, which comes 3 later
        List<string> Of(double limit, string until, double warmup = 0)
        {
            var c = new SimulationConfig { Seed = 3, WarmupTime = warmup };
            c.Elements.Add(Source("src", 10.0)); c.Elements.Add(El("a", "Sink"));
            Connect(c, "src", "a");
            var ask = new ReactionConfig("ask", "a"); ask.Set("signal", "ItemEntered");
            ask.AddAction("SendMessage", message: "question", value: "item.id");
            ask.AddAction("WaitForSignal", waitSignal: "Message", message: "answer", until: until, duration: limit);
            var answer = new ReactionConfig("answer"); answer.Set("signal", "Message"); answer.Set("message", "question");
            answer.AddAction("WaitForSignal", waitSignal: "Message", message: "never", duration: 3);
            answer.AddAction("SendMessage", message: "answer", value: "signal.value");
            c.Reactions.Add(ask); c.Reactions.Add(answer);
            var (m, _) = RunModel(c, 55);
            SimuLean.Results.RunResults.Capture(m);
            return SimuLean.Results.RunResults.Capture(m).Info.Warnings.Select(w => w.Text).Where(w => w.Contains("after the wait for")).ToList();
        }
        const string Mine = "signal.value == item.id";
        var said = Of(2, Mine);
        Check(said.Count == 1 && said[0].Contains("'ask'") && said[0].Contains("'answer'") && said[0].Contains("5 message") && said[0].Contains("duration = 2"), "each answer comes too late: " + string.Join(" | ", said));
        Check(Of(2, null).Count == 1, "known by its item: " + string.Join(" | ", Of(2, null)));
        Check(Of(5, Mine).Count == 0, "in time: " + string.Join(" | ", Of(5, Mine)));
        Check(Of(0, Mine).Count == 0, "a wait without a limit");
        Check(Of(2, "signal.value > 0").Count == 0 && Of(2, "item.id > 0").Count == 0, "meant for whoever waits then: " + string.Join(" | ", Of(2, "signal.value > 0").Concat(Of(2, "item.id > 0"))));
        Check(Of(2, Mine, 25).Single().Contains("3 message"), "since the warm-up: " + Of(2, Mine, 25).Single());
    }

    // each station asks for its items, and one question in three is never answered
    static (HeadlessModelFactory model, long looks) Unanswered(string until, double horizon, int stations = 5)
    {
        var c = new SimulationConfig { Seed = 3 };
        for (int k = 0; k < stations; k++)
        {
            c.Elements.Add(Source("src" + k, 1.0)); c.Elements.Add(El("a" + k, "Sink")); Connect(c, "src" + k, "a" + k);
            var ask = new ReactionConfig("ask" + k, "a" + k); ask.Set("signal", "ItemEntered");
            ask.AddAction("SendMessage", message: "question", value: "item.id");
            ask.AddAction("WaitForSignal", waitSignal: "Message", message: "answer", until: until, duration: 0.9);
            c.Reactions.Add(ask);
        }
        var answer = new ReactionConfig("answer"); answer.Set("signal", "Message"); answer.Set("message", "question");
        answer.Set("condition", "signal.value % 3 != 0");
        answer.AddAction("WaitForSignal", waitSignal: "Message", message: "never", duration: 0.5);
        answer.AddAction("SendMessage", message: "answer", value: "signal.value");
        c.Reactions.Add(answer);
        var (m, _) = RunModel(c, horizon);
        return (m, m.ReactionsById.Values.Sum(r => r.LateLooks));
    }

    static List<string> LateNotes(HeadlessModelFactory m) => SimuLean.Results.RunResults.Capture(m).Info.Warnings.Select(w => w.Text).Where(w => w.Contains("after the wait for")).ToList();

    static void TestLateMessagesWork()
    {
        foreach (string until in new[] { "signal.value == item.id", "item.id == signal.value && signal.value > 0", null })
        {
            var (m, looks) = Unanswered(until, 600);
            Check(m.ReactionsById["ask0"].TimedOut > 100, "many waits ran out: " + m.ReactionsById["ask0"].TimedOut);
            Check(LateNotes(m).Count == 0 && looks <= 10, $"{until}: {looks} looked at, for no late message: " + string.Join(" | ", LateNotes(m)));
        }
    }

    static void TestWaitsAgain()
    {
        // the answer comes 3 later; the first wait lasts 2, and then the reaction waits `again`
        List<string> Of(double again, string until = "signal.value == item.id")
        {
            var c = new SimulationConfig { Seed = 3 };
            c.Elements.Add(Source("src", 10.0)); c.Elements.Add(El("a", "Sink")); Connect(c, "src", "a");
            var ask = new ReactionConfig("ask", "a"); ask.Set("signal", "ItemEntered");
            ask.AddAction("SendMessage", message: "question", value: "item.id");
            ask.AddAction("WaitForSignal", waitSignal: "Message", message: "answer", until: until, duration: 2);
            ask.AddAction("WaitForSignal", waitSignal: "Message", message: "answer", until: until, duration: again);
            var answer = new ReactionConfig("answer"); answer.Set("signal", "Message"); answer.Set("message", "question");
            answer.AddAction("WaitForSignal", waitSignal: "Message", message: "never", duration: 3);
            answer.AddAction("SendMessage", message: "answer", value: "signal.value");
            c.Reactions.Add(ask); c.Reactions.Add(answer);
            return LateNotes(RunModel(c, 55).model);
        }
        foreach (string until in new[] { "signal.value == item.id", null })
        {
            Check(Of(5, until).Count == 0, $"{until}: taken by the second wait: " + string.Join(" | ", Of(5, until)));
            var late = Of(0.5, until);
            Check(late.Count == 1 && late[0].Contains("5 message") && late[0].Contains("duration = 0.5"), $"{until}: later than both, told once: " + string.Join(" | ", late));
        }
    }

    static void TestLateForOneOnly()
    {
        // the first asks somebody else to wait for it when its own wait runs out: the answer is used there
        var c = new SimulationConfig { Seed = 3 };
        c.Elements.Add(Source("src", 10.0)); c.Elements.Add(El("a", "Sink")); Connect(c, "src", "a");
        var ask = new ReactionConfig("ask", "a"); ask.Set("signal", "ItemEntered");
        ask.AddAction("SendMessage", message: "question", value: "item.id");
        ask.AddAction("WaitForSignal", waitSignal: "Message", message: "answer", until: "signal.value == item.id", duration: 2);
        ask.AddAction("SendMessage", message: "again", value: "item.id");
        var second = new ReactionConfig("second"); second.Set("signal", "Message"); second.Set("message", "again");
        second.AddAction("WaitForSignal", waitSignal: "Message", message: "answer", duration: 5);
        second.AddAction("SetElementProperty", target: "a", name: "used", value: "1");
        var answer = new ReactionConfig("answer"); answer.Set("signal", "Message"); answer.Set("message", "question");
        answer.AddAction("WaitForSignal", waitSignal: "Message", message: "never", duration: 3);
        answer.AddAction("SendMessage", message: "answer", value: "signal.value");
        c.Reactions.Add(ask); c.Reactions.Add(second); c.Reactions.Add(answer);
        var m = RunModel(c, 55).model;
        var said = LateNotes(m);
        Check(m.GetAllElements()["a"].Properties.Has("used"), "the second reaction used it");
        Check(said.Count == 1 && said[0].Contains("changed nothing in this reaction") && said[0].Contains("If they were meant to"), "what is said is true there too: " + string.Join(" | ", said));
    }

    static void TestLateMessagesQuiet()
    {
        // the label is given to the first items only once their wait is over (none: it is not read while they wait)
        var c = new SimulationConfig { Seed = 3 };
        c.Elements.Add(Source("src", 10.0)); c.Elements.Add(El("a", "Sink")); Connect(c, "src", "a");
        var ask = new ReactionConfig("ask", "a"); ask.Set("signal", "ItemEntered");
        ask.AddAction("WaitForSignal", waitSignal: "Message", message: "answer", until: "signal.value == item.order && 1 / item.order > 0", duration: 2);
        var tell = new ReactionConfig("tell", "a"); tell.Set("signal", "ItemEntered");
        tell.AddAction("WaitForSignal", waitSignal: "Message", message: "never", duration: 3);
        tell.AddAction("SendMessage", message: "answer", value: "0");
        c.Reactions.Add(ask); c.Reactions.Add(tell);
        string stops = Fails(() =>
        {
            var m = RunModel(c, 55).model;
            var said = SimuLean.Results.RunResults.Capture(m).Info.Warnings;
            Check(said.Count == 0, "nothing told: " + string.Join(" | ", said.Select(w => w.Text)));
        });
        Check(stops == null, "the run goes on: " + stops);
    }

    static void TestItemReadySources()
    {
        string Refused(ElementConfig source, string next = "sink")
        {
            var c = new SimulationConfig { Seed = 3 };
            c.Elements.Add(Source("src", 10.0)); c.Elements.Add(source); c.Elements.Add(El("sink", "Sink"));
            Connect(c, "src", source.Id); Connect(c, source.Id, "sink");
            var r = new ReactionConfig("ready", source.Id); r.Set("signal", "ItemReady");
            r.AddAction("SetElementProperty", target: "sink", name: "n", value: "1");
            c.Reactions.Add(r);
            return Fails(() => RunModel(c, 55));
        }
        var lane = El("lane", "LengthLimitedQueue");
        string text = Refused(lane);
        Check(text != null && text.Contains("'ready'") && text.Contains("'lane' does not raise ItemReady") && text.Contains("ItemExited") && text.Contains("ItemEntered") && !text.Contains("Eye"), "a lane: " + text);
        text = Refused(Server("srv", 2));
        Check(text != null && text.Contains("'srv' does not raise ItemReady") && text.Contains("ProcessEnded"), "a station: " + text);
        text = Refused(El("buffer", "Queue"));
        Check(text != null && text.Contains("'buffer' does not raise ItemReady") && !text.Contains("ProcessEnded"), "a queue: " + text);
        Check(Refused(DelayEl("d", 2, 3)) == null, "a Delay raises it: " + Refused(DelayEl("d", 2, 3)));

        var waits = new SimulationConfig { Seed = 3 };
        waits.Elements.Add(Source("src", 10.0)); waits.Elements.Add(El("buffer", "Queue"));
        Connect(waits, "src", "buffer");
        var w = new ReactionConfig("w", "buffer"); w.Set("signal", "ItemEntered");
        w.AddAction("WaitForSignal", target: "buffer", waitSignal: "ItemReady", duration: 3);
        waits.Reactions.Add(w);
        text = Fails(() => RunModel(waits, 55));
        Check(text != null && text.Contains("'buffer' does not raise ItemReady"), "waited for: " + text);
    }

    static void TestMessages()
    {
        SimulationConfig Model()
        {
            var c = new SimulationConfig { Seed = 3 };
            c.Elements.Add(Source("src", 10.0));
            c.Elements.Add(El("a", "Sink"));
            c.Elements.Add(El("b", "Sink"));
            Connect(c, "src", "a");
            return c;
        }
        ReactionConfig Listener(string id, string message, params string[] sources)
        {
            var r = new ReactionConfig(id, sources);
            r.Set("signal", "Message"); r.Set("message", message);
            r.AddAction("SetElementProperty", target: "b", name: id, value: "get('b', '" + id + "') + signal.value");
            return r;
        }
        var c1 = Model();
        var send = new ReactionConfig("send", "a"); send.Set("signal", "ItemEntered");
        send.AddAction("SendMessage", target: "a", message: "hello", value: "2");
        send.AddAction("SendMessage", message: "hello", value: "1");
        c1.Reactions.Add(send);
        c1.Reactions.Add(Listener("forA", "hello", "a"));
        c1.Reactions.Add(Listener("forB", "hello", "b"));
        c1.Reactions.Add(Listener("anyone", "hello"));
        var (m1, _) = RunModel(c1, 55);
        double n = m1.GetElement("a").GetStatsInputCount();
        double P(string k) => Convert.ToDouble(m1.GetElement("b").Properties.Get(k));
        Check(n == 5 && P("forA") == 3 * n, $"sent to 'a': its listener hears both ({P("forA")} for {n} items)");
        Check(P("forB") == 1 * n, $"a listener for 'b' hears only the one to nobody ({P("forB")})");
        Check(P("anyone") == 3 * n, $"a listener for nobody in particular hears both ({P("anyone")})");
        // a message that answers itself at one time stops the run, naming the loop
        var c2 = Model();
        var start = new ReactionConfig("start"); start.Set("signal", "RunStarted"); start.AddAction("SendMessage", message: "ping");
        var echo = new ReactionConfig("echo"); echo.Set("signal", "Message"); echo.Set("message", "ping"); echo.AddAction("SendMessage", message: "ping");
        c2.Reactions.Add(start); c2.Reactions.Add(echo);
        // the actions after a wait read the signal that released it
        var c3 = Model();
        var ask = new ReactionConfig("ask", "a"); ask.Set("signal", "ItemEntered");
        ask.AddAction("SendMessage", message: "question", value: "item.id");
        ask.AddAction("WaitForSignal", waitSignal: "Message", message: "answer", until: "signal.value == item.id");
        ask.AddAction("SetElementProperty", target: "b", name: "answered", value: "get('b', 'answered') + signal.waitedValue - item.id");
        var answer = new ReactionConfig("answer"); answer.Set("signal", "Message"); answer.Set("message", "question");
        answer.AddAction("SendMessage", message: "answer", value: "signal.value");
        c3.Reactions.Add(ask); c3.Reactions.Add(answer);
        var (m3, _) = RunModel(c3, 55);
        Check(m3.ReactionsById["ask"].Waiting == 0 && Convert.ToDouble(m3.GetElement("b").Properties.Get("answered")) == 0
              && m3.ReactionsById["ask"].Fired == 5, "every question answered; after the wait signal.waitedValue is the answer's value");
        // the time given to a wait goes with it: once the answer is there, nothing is left to happen for it
        foreach (bool answered in new[] { true, false })
        {
            ask.Settings.Actions[1].Duration = 1000;
            answer.Set("reactionEnabled", answered);
            var three = El("src", "Source");
            three.Set("mode", "Schedule");
            three.Set("arrivalsTable", new Dictionary<string, List<string>>
                { ["Time"] = new List<string> { "10", "20", "30" }, ["Name"] = new List<string> { "P", "P", "P" }, ["Q"] = new List<string> { "1", "1", "1" } });
            c3.Elements[0] = three;
            c3.StopWhenEmpty = true;
            var (m4, k4) = RunModel(c3, 5000);
            var w = m4.ReactionsById["ask"];
            Check(w.Fired == 3 && w.TimedOut == (answered ? 0 : 3) && w.Waiting == 0, $"answered {answered}: {w.TimedOut} of {w.Fired} waits ran out");
            Check(k4.IsStopped && (answered ? k4.StopTime < 100 : k4.StopTime > 1000 && k4.StopTime < 1100), $"answered {answered}: the run ends at {k4.StopTime}");
        }
        string loop = Fails(() => RunModel(c2, 10));
        Check(loop != null && loop.Contains("ping") && loop.Contains("loop"), "a message loop stops the run: " + loop);
    }

    static void TestWaitBuildErrors()
    {
        SimulationConfig Model(ReactionConfig r)
        {
            var c = SimuLean.Testing.ReferenceModels.ResourceTransport();
            c.Reactions.Add(r);
            return c;
        }
        string Build(ReactionConfig r)
        {
            try { new HeadlessModelFactory(new SimClock(1), enableLogging: false).BuildModel(Model(r)); return null; }
            catch (Exception e) { return e.Message; }
        }
        var noSignal = new ReactionConfig("w", "m1"); noSignal.AddAction("WaitForSignal");
        Check(Build(noSignal)?.Contains("signal to wait for") == true, "a wait needs its signal: " + Build(noSignal));
        var noSource = new ReactionConfig("w", "m1"); noSource.AddAction("WaitForSignal", waitSignal: "ItemExited");
        Check(Build(noSource)?.Contains("element (target) or the team") == true, "a wait needs whose signal: " + Build(noSource));
        var memberOnElement = new ReactionConfig("w", "m1"); memberOnElement.AddAction("WaitForSignal", target: "m2", waitSignal: "Loading");
        Check(Build(memberOnElement)?.Contains("team's members") == true, "Loading is a member's signal: " + Build(memberOnElement));
        var noMessage = new ReactionConfig("w", "m1"); noMessage.AddAction("SendMessage");
        Check(Build(noMessage)?.Contains("message's name") == true, "a message needs a name: " + Build(noMessage));
        var badUntil = new ReactionConfig("w", "m1"); badUntil.AddAction("WaitForSignal", target: "m2", waitSignal: "ItemExited", until: "waited.id ==");
        Check(Build(badUntil)?.Contains("until") == true, "a wait's condition that does not parse is named: " + Build(badUntil));
        var listen = new ReactionConfig("l"); listen.Set("signal", "Message");
        Check(Build(listen)?.Contains("message it listens to") == true, "a message listener needs the message: " + Build(listen));
        var orphan = new ReactionConfig("o", "m1"); orphan.AddAction("SendMessage", message: "nobody");
        Check(Build(orphan) == null, "a message nobody hears still builds");
        var warnings = ReactionBuilder.MessageWarnings(new[] { orphan }).ToList();
        Check(warnings.Count == 1 && warnings[0].Contains("nobody"), "and is warned: " + string.Join(" | ", warnings));
        var immediate = new ReactionConfig("l"); immediate.Set("signal", "Message"); immediate.Set("message", "m"); immediate.Set("timing", "Immediate");
        Check(Build(immediate)?.Contains("next event") == true, "a message listener cannot be Immediate: " + Build(immediate));
        var reserved = new ReactionConfig("r", "m1"); reserved.AddAction("Resume", group: ReactionBuilder.HoldGroup);
        Check(Build(reserved)?.Contains("reserved for holds") == true, "a Resume cannot name the holds' group: " + Build(reserved));
        // a KPI on a wait statistic: only of a reaction that waits
        var plain = new ReactionConfig("plain", "m1"); plain.AddAction("SetElementProperty", target: "m1", name: "p", value: "1");
        var built = new HeadlessModelFactory(new SimClock(1), enableLogging: false);
        built.BuildModel(Model(plain));
        string kpi = SimuLean.Results.Live.KpiDisplayCheck.Problem("reaction:plain.timed_out", built);
        Check(kpi != null && kpi.Contains("Wait For Signal"), "timed_out of a reaction that never waits is refused: " + kpi);
        var waits = new HeadlessModelFactory(new SimClock(1), enableLogging: false);
        waits.BuildModel(SimuLean.Testing.ReferenceModels.ReactionHandover());
        Check(SimuLean.Results.Live.KpiDisplayCheck.Problem("reaction:handover_hold.timed_out", waits) == null, "and accepted of one that waits");
    }

    static void TestMemberLoadSignals()
    {
        // model reactions on the AGV team's members: one per load and one per unload, each with its item and the step's time
        SimulationConfig Model(Action<SimulationConfig> extra)
        {
            var c = SimuLean.Testing.ReferenceModels.TransportModel();
            extra?.Invoke(c);
            return c;
        }
        ReactionConfig OnTeam(string id, string signal, string team = "agv")
        {
            var r = new ReactionConfig(id);
            r.Set("signal", signal);
            r.Set("sourceTeam", team);
            return r;
        }
        var counted = Model(c =>
        {
            var load = OnTeam("load", "Loading"); load.Set("condition", "signal.stay == 1"); load.AddAction("SetItemLabel", name: "loaded", value: "now()");
            var unload = OnTeam("unload", "Unloading"); unload.Set("condition", "signal.stay == 1 && item.loaded >= 0");
            unload.AddAction("SetItemLabel", name: "unloaded", value: "1");
            c.Reactions.Add(load); c.Reactions.Add(unload);
        });
        var (model, _) = RunModel(counted, 2000);
        double moved = model.GetElement("q2").GetStatsInputCount();
        var lr = model.ReactionsById["load"]; var ur = model.ReactionsById["unload"];
        // a load or an unload may be under way at the end of the run (signalled when it starts)
        bool PerBox(double n) => n >= moved && n <= moved + 1;
        Check(moved > 50 && PerBox(lr.Fired) && lr.Skipped == 0, $"one Loading per box the AGV carried, its stay the load time ({lr.Fired} / {lr.Skipped} for {moved})");
        Check(PerBox(ur.Fired) && ur.Fired <= lr.Fired && ur.Skipped == 0, $"one Unloading per box, after its load ({ur.Fired} / {ur.Skipped})");
        Check(lr.Sources.Count == 1 && lr.Sources[0] is SimuLean.Resources.TaskExecutor, "it listens to the team's member");

        // view only: the deck lifts on each load, lowers on each unload; nothing changes in the model
        void Deck(SimulationConfig c)
        {
            var up = OnTeam("deck up", "Loading");
            up.AddAction("AnimatePart", part: "Deck", motion: "Translate", amount: 0.3, axis: "Y", durationMode: "Fraction", duration: 1);
            var down = OnTeam("deck down", "Unloading");
            down.AddAction("AnimatePart", part: "Deck", motion: "ToPlace", place: "Rest", durationMode: "Fraction", duration: 1);
            c.Reactions.Add(up); c.Reactions.Add(down);
        }
        var (plain, eventsPlain, _) = RunVisual(Model(null), 2000);
        var view = new CueRecorder();
        var (viewed, eventsViewed, mv) = RunVisual(Model(Deck), 2000, view);
        Check(viewed == plain && eventsViewed == eventsPlain, $"the same results and events with the deck reactions and a view ({eventsViewed} vs {eventsPlain})");
        var ups = view.Cues.Where(q => q.Reaction.Name == "deck up").ToList();
        Check(ups.Count == lr.Fired && ups.All(q => q.Signal == SignalKind.Loading && q.Stay == 1 && q.Item != null
                                                                              && q.Source is SimuLean.Resources.TaskExecutor && q.Steps[0].Duration == 1),
              $"a cue per load from the member, timed by the load ({ups.Count})");
        Check(view.Cues.Count(q => q.Reaction.Name == "deck down") == ur.Fired, "a cue per unload");

        // errors
        string Build(Action<SimulationConfig> extra) => Fails(() => new HeadlessModelFactory(new SimClock(1), enableLogging: false).BuildModel(Model(extra)));
        string e1 = Build(c => { var r = new ReactionConfig("x", "q1"); r.Set("signal", "Loading"); r.AddAction("SetItemLabel", name: "a", value: "1"); c.Reactions.Add(r); });
        Check(e1 != null && e1.Contains("signal of a team's members"), $"Loading of an element is refused: {e1}");
        string e2 = Build(c => { var r = OnTeam("x", "ItemEntered"); r.AddAction("SetItemLabel", name: "a", value: "1"); c.Reactions.Add(r); });
        Check(e2 != null && e2.Contains("Loading, Unloading, StateChanged"), $"an item entry of a member is refused: {e2}");
        string e3 = Build(c => { var r = OnTeam("x", "Loading"); r.AddAction("MoveItem", place: "Deck", duration: 1); c.Reactions.Add(r); });
        Check(e3 != null && e3.Contains("Animate Part"), $"moving the item on a member is refused: {e3}");
        string e4 = Build(c => { var r = OnTeam("x", "Loading", "nope"); r.AddAction("SetItemLabel", name: "a", value: "1"); c.Reactions.Add(r); });
        Check(e4 != null && e4.Contains("no resource team 'nope'"), $"an unknown team: {e4}");
        string e5 = Build(c => { var r = OnTeam("x", "RunStarted"); r.AddAction("SetElementProperty", target: "q1", name: "p", value: "1"); c.Reactions.Add(r); });
        Check(e5 != null && e5.Contains("listens to no element"), $"a clock signal with a team: {e5}");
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
        Check(Build(r => r.AddAction("SetItemLook"))?.Contains("give the colour, the scale, the fill label or the look variant") == true, "a look that sets nothing fails");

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

    static void TestSetItemLookFill()
    {
        // the fill is part of the look, outside the labels
        Item seen = null;
        var c = LookModel(SignalDelivery.Immediate, r => r.AddAction("SetItemLook", fillLabel: "stock_*", fillCapacity: 12));
        var clock = new SimClock(c.Seed);
        var model = new HeadlessModelFactory(clock, enableLogging: false);
        model.BuildModel(c);
        model.GetElement("sink").ItemEntered += (e, it) => seen = it;
        model.StartModel();
        clock.AdvanceClock(50);
        var fill = seen?.Look?.Fill;
        Check(fill != null && fill.IsPrefix && fill.Label == "stock_" && fill.Capacity == 12, $"the item carries the fill ({seen?.Look})");
        Check(seen != null && !seen.HasLabel("fill") && !seen.HasLabel("fillLabel"), "no label written");

        // a prefix adds up its numeric labels; a label reads alone; the capacity is the key, else the item's capacity label
        var tote = new Item(0);
        tote.Properties.SetDouble("stock_a", 6);
        Check(Math.Abs(fill.FractionOf(tote) - 0.5) < 1e-12, $"stock_a = 6 of 12 draws half full ({fill.FractionOf(tote)})");
        tote.Properties.SetDouble("stock_b", 3);
        tote.Properties.SetString("stock_note", "x");
        tote.Properties.SetDouble("other", 100);
        Check(fill.ValueOf(tote) == 9 && Math.Abs(fill.FractionOf(tote) - 0.75) < 1e-12, $"the prefix adds up its numeric labels ({fill.ValueOf(tote)})");
        tote.Properties.SetDouble("stock_a", 30);
        Check(fill.FractionOf(tote) == 1, "a value over the capacity draws full");
        tote.Properties.SetDouble("stock_a", 0); tote.Properties.SetDouble("stock_b", 0);
        Check(fill.FractionOf(tote) == 0, "picked empty draws nothing");
        Check(fill.Reads("stock_a") && fill.Reads("stock_zz") && !fill.Reads("other") && !fill.Reads("capacity"), "a prefix fill reads its labels only");
        var one = new ItemFill("units");
        var box = new Item(0);
        box.Properties.SetDouble("units", 5);
        Check(double.IsNaN(one.CapacityOf(box)) && one.FractionOf(box) == 0, "no capacity: nothing drawn");
        box.Properties.SetDouble("capacity", 20);
        Check(one.FractionOf(box) == 0.25 && one.Reads("capacity") && one.Reads("units") && !one.Reads("units2"), "the item's capacity label is the capacity");
        var c2 = new ItemFill("c*");
        Check(c2.ValueOf(box) == 0 && c2.CapacityOf(box) == 20, "a prefix matching the capacity label does not count it as content");

        // the fill survives a later colour; results unchanged
        tote.SetLook(new ItemLook(null, fill: fill));
        tote.SetLook(new ItemLook(LookColor.Names["red"]));
        Check(tote.Look.Fill == fill, "a colour keeps the fill");
        string Results(SimulationConfig cfg) { var (m, _) = RunModel(cfg, 500); return ElementResults(m); }
        string none = Results(LookModel(SignalDelivery.Immediate, null));
        Check(Results(LookModel(SignalDelivery.Immediate, r => r.AddAction("SetItemLook", fillLabel: "stock_*"))) == none, "a fill changes no result");

        // errors
        string Build(Action<ReactionConfig> edit)
            => Fails(() => new HeadlessModelFactory(new SimClock(1)).BuildModel(LookModel(SignalDelivery.NextEvent, edit)));
        Check(Build(r => r.AddAction("SetItemLook", fillLabel: "stock_*", fillCapacity: -2))?.Contains("the fill capacity -2 must be > 0") == true, "a capacity ≤ 0 fails");
        Check(Build(r => r.AddAction("SetItemLook", fillCapacity: 12))?.Contains("a fill capacity needs the fill label") == true, "a capacity without a label fails");
        Check(Build(r => r.AddAction("SetItemLook", fillLabel: "*"))?.Contains("give the fill label") == true, "a bare * fails");
        Check(Build(r => r.AddAction("SetItemLook", fillLabel: "units")) == null, "a fill alone builds");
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
        Check(!VisualAction.IsPlaceExpression("Place_Occupant_Stand_0 (1)") && VisualAction.IsPlaceExpression("pick(1, 'A')") && VisualAction.IsPlaceExpression("item.bay")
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

    // ── photo-eyes on a lane ─────────────────────────────────────────────────

    // a lane of 10 at 1 m/time with no output (items stand at the exit), PE1 at 5 and PE2 at 9.5 (jam 2); items of 1, gap 0.2
    static (LengthLimitedQueue lane, SimClock clock, List<string> log) EyeLane()
    {
        var clock = new SimClock(1);
        var lane = new LengthLimitedQueue("Lane", clock, 10) { Speed = 1 };
        lane.AddSensor("PE1", 5);
        lane.AddSensor("PE2", 9.5, jamTime: 2);
        var log = new List<string>();
        lane.SensorChanged += (l, k, item, kind) =>
            log.Add($"{clock.GetSimulationTime().ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} {l.SensorName(k)} {kind} {item.GetId()}");
        lane.Start();
        return (lane, clock, log);
    }

    static void TestEyeCrossingsFromTheLanesTravel()
    {
        // item 1 enters at 0: its front passes PE1 at 5, its back at 6, it reaches PE2 at 9.5 and stands at the exit (jam at
        // 11.5); item 2 enters at 3: PE1 from 8 to 9, then it stands behind item 1 (front at 8.8), short of PE2
        var (lane, clock, log) = EyeLane();
        var first = new Item(1); var second = new Item(2);
        lane.Receive(first);
        clock.ScheduleEvent(new ActionEvent(() => lane.Receive(second)), 3);
        clock.AdvanceClock(20);
        string want = $"5 PE1 EyeBlocked {first.GetId()}|6 PE1 EyeCleared {first.GetId()}|8 PE1 EyeBlocked {second.GetId()}|9 PE1 EyeCleared {second.GetId()}|" +
                      $"9.5 PE2 EyeBlocked {first.GetId()}|11.5 PE2 EyeJammed {first.GetId()}";
        Check(string.Join("|", log) == want, "crossings at the lane's own positions:\n    got  " + string.Join("|", log) + "\n    want " + want);
        Check(!lane.EyeBlocked(0) && lane.EyeBlocked(1) && lane.Sensors[1].Jammed && lane.Sensors[1].Blocker == first, "at the end PE1 clear, PE2 blocked and jammed by item 1");
    }

    static void TestEyeStopShiftsTheCrossings()
    {
        // the lane stopped from 2 to 4: the item's travel pauses, so its crossings of PE1 move by 2 (7 and 8)
        var (lane, clock, log) = EyeLane();
        lane.Receive(new Item(1));
        StopToken token = null;
        clock.ScheduleEvent(new ActionEvent(() => token = lane.Stop(new StopRequest(ElementState.STOPPED))), 2);
        clock.ScheduleEvent(new ActionEvent(() => lane.Resume(token)), 4);
        clock.AdvanceClock(9);
        Check(log.Count == 2 && log[0].StartsWith("7 PE1 EyeBlocked") && log[1].StartsWith("8 PE1 EyeCleared"), "PE1 at 7 and 8 after a stop of 2: " + string.Join("|", log));
    }

    static void TestEyeClearsWhenTheItemLeaves()
    {
        // with a sink after it the item leaves at the exit (10): PE2, blocked at 9.5, clears as it goes; no jam signal
        var (lane, clock, log) = EyeLane();
        var sink = new Sink("Sink", clock);
        GeneralLink.CreateLink(lane, new List<Element> { sink });
        sink.Start();
        lane.Receive(new Item(1));
        clock.AdvanceClock(20);
        Check(log.Count == 4 && log[2].StartsWith("9.5 PE2 EyeBlocked") && log[3].StartsWith("10 PE2 EyeCleared"), "PE2 from 9.5 to the exit at 10: " + string.Join("|", log));
        Check(sink.GetStatsInputCount() == 1, "the item left");
    }

    // src (one item every 4, the first at 4) → Lane (10 at 1 m/time, PE1 at 5, PE2 at 9.5) → no output
    static SimulationConfig EyeModel()
    {
        var c = Model();
        c.Elements.Add(Source("src", 4));
        var lane = El("Lane", "LengthLimitedQueue");
        lane.Set("speed", 1.0);
        lane.Set("sensors", new List<LaneSensorSettings> { LaneSensorSettings.Of("PE1", 5), LaneSensorSettings.Of("PE2", 9.5, 0, 2) });
        c.Elements.Add(lane);
        Connect(c, "src", "Lane");
        return c;
    }

    static void TestEyeSignalsAndEyeFunction()
    {
        // a reaction on PE1 only, one on every sensor reading signal.sensor, two reads of eye() while PE1 is blocked and clear
        var c = EyeModel();
        var pe1 = new ReactionConfig("pe1", "Lane");
        pe1.Set("signal", "EyeBlocked"); pe1.Set("sensor", "PE1");
        pe1.AddAction("SetElementProperty", target: "Lane", name: "lastPe1", value: "now()");
        var any = new ReactionConfig("any", "Lane");
        any.Set("signal", "EyeBlocked"); any.Set("condition", "signal.sensor == 'PE2'");
        any.AddAction("SetElementProperty", target: "Lane", name: "lastPe2", value: "now()");
        var read = new ReactionConfig("read");
        read.Set("signal", "AtTimes"); read.Set("atTimes", new[] { 9.5, 10.5 });
        read.AddAction("SetElementProperty", target: "Lane", name: "eye", value: "eye('Lane', 'PE1') * 10 + get('Lane', 'eye')");
        c.Reactions.Add(pe1); c.Reactions.Add(any); c.Reactions.Add(read);
        c.Elements.Find(e => e.Id == "Lane").Set("properties", new List<PropertySettings> { PropertySettings.Number("eye", 0), PropertySettings.Number("lastPe1", 0), PropertySettings.Number("lastPe2", 0) });
        var (model, _) = RunModel(c, 15);
        var lane = model.GetElement("Lane");
        double P(string k) => Convert.ToDouble(lane.Properties.Get(k));
        // the source's items at 4, 8, 12: PE1 blocked at 9, 13 (item 3: 17); PE2 by item 1 at 13.5
        Check(model.ReactionsById["pe1"].Fired == 2 && P("lastPe1") == 13, $"the sensor filter: PE1 blocked at 9 and 13 ({model.ReactionsById["pe1"].Fired} firings, last at {P("lastPe1")})");
        Check(model.ReactionsById["any"].Fired == 1 && model.ReactionsById["any"].Skipped == 2 && P("lastPe2") == 13.5, $"signal.sensor names the sensor (PE2 once at 13.5; {model.ReactionsById["any"].Fired} fired, {model.ReactionsById["any"].Skipped} skipped)");
        Check(P("eye") == 10, $"eye('Lane', 'PE1'): 1 at 9.5 (item 1 over it from 9 to 10), 0 at 10.5 — read as 1·10 then 0 + 10 ({P("eye")})");
    }

    static void TestEyeBuildErrors()
    {
        string Build(SimulationConfig c) => Fails(() => new HeadlessModelFactory(new SimClock(1), enableLogging: false).BuildModel(c));
        var c = EyeModel();
        c.Elements.Find(e => e.Id == "Lane").Set("sensors", new List<LaneSensorSettings> { LaneSensorSettings.Of("PE1", 11) });
        string e1 = Build(c);
        Check(e1 != null && e1.Contains("PE1") && e1.Contains("not on lane"), "a sensor past the lane's end fails: " + e1);
        c = EyeModel();
        c.Elements.Find(e => e.Id == "Lane").Set("sensors", new List<LaneSensorSettings> { LaneSensorSettings.Of("PE1", 1), LaneSensorSettings.Of("PE1", 2) });
        string e2 = Build(c);
        Check(e2 != null && e2.Contains("two sensors"), "two sensors of one name fail: " + e2);
        c = EyeModel();
        var r = new ReactionConfig("r", "Lane");
        r.Set("signal", "EyeCleared"); r.Set("sensor", "PE3");
        r.AddAction("SetElementProperty", target: "Lane", name: "x", value: 1);
        c.Reactions.Add(r);
        string e3 = Build(c);
        Check(e3 != null && e3.Contains("no sensor 'PE3'") && e3.Contains("PE1, PE2"), "an unknown sensor in a reaction names the lane's sensors: " + e3);
        c = EyeModel();
        c.Elements.Add(El("sink", "Sink"));
        r = new ReactionConfig("r", "sink");
        r.Set("signal", "EyeBlocked");
        r.AddAction("SetElementProperty", target: "Lane", name: "x", value: 1);
        c.Reactions.Add(r);
        string e4 = Build(c);
        Check(e4 != null && e4.Contains("'sink' has none"), "an eye signal of an element with no sensors fails: " + e4);
        c = EyeModel();
        r = new ReactionConfig("r", "Lane");
        r.Set("signal", "ItemEntered"); r.Set("sensor", "PE1");
        r.AddAction("SetElementProperty", target: "Lane", name: "x", value: 1);
        c.Reactions.Add(r);
        string e5 = Build(c);
        Check(e5 != null && e5.Contains("photo-eye signals"), "a sensor filter on another signal fails: " + e5);
        c = EyeModel();
        r = new ReactionConfig("r");
        r.Set("signal", "AtTime"); r.Set("atTime", 1.0);
        r.AddAction("SetElementProperty", target: "Lane", name: "x", value: "eye('Lane', 'PE9')");
        c.Reactions.Add(r);
        string e6 = Build(c);
        Check(e6 != null && e6.Contains("no sensor 'PE9'"), "eye() of an unknown sensor fails the build: " + e6);
        c = EyeModel();
        r = new ReactionConfig("r");
        r.Set("signal", "AtTime"); r.Set("atTime", 1.0);
        r.AddAction("SetElementProperty", target: "Lane", name: "x", value: "eye('src', 'PE1')");
        c.Reactions.Add(r);
        string e7 = Build(c);
        Check(e7 != null && e7.Contains("not a lane with photo-eyes"), "eye() of an element with no sensors fails the build: " + e7);
    }
}
