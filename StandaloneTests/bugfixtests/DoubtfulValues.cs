// Values that look like a slip: refused when they can mean nothing, told when they hardly can, and in silence beside them.
using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean;
using SimuLean.Headless;
using SimuLean.Resources;
using SimuLean.Serialization;

static partial class Program
{
    // src → desk → out, a part every 10
    static SimulationConfig DeskModel(string time = "5", string labels = null)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 1000 };
        var src = new ElementConfig("src", "Source", "Src");
        src.Set("mode", "InterArrival");
        src.Set("interArrivalDistribution", SamplerSettings.Constant(10));
        if (labels != null) src.Set("createLabels", new List<string> { labels });
        var desk = new ElementConfig("desk", "MultiServer", "Desk");
        desk.Set("delayStrategy", SamplerSpec.Parse(time.Contains('~') ? time : "Constant~" + time));
        c.Elements.Add(src); c.Elements.Add(desk); c.Elements.Add(new ElementConfig("out", "Sink", "Out"));
        c.Connections.Add(new ConnectionConfig("src", "desk")); c.Connections.Add(new ConnectionConfig("desk", "out"));
        return c;
    }

    // what the model says from its build to `until`, and why it was refused
    static (List<string> warnings, string refused) Said(SimulationConfig c, double until = 0)
    {
        var clock = new SimClock(1);
        try
        {
            using var f = new HeadlessModelFactory(clock);
            f.BuildModel(c);
            f.StartModel();
            if (until > 0) clock.AdvanceClock(until);
            return (clock.Context.ModelWarnings.ToList(), null);
        }
        catch (FormatException e) { return (clock.Context.ModelWarnings.ToList(), e.Message); }
    }

    static void TestNegativeTimes()
    {
        foreach (string never in new[] { "-110", "Expression~-110", "Expression~2 - 5", "ExponentialMean~-3", "Normal~-5~1", "Uniform~-3~-1", "Discrete~5:0.9~-1:0.1" })
        {
            string why = Said(DeskModel(never)).refused;
            Check(why != null && why.Contains("'Desk'") && why.Contains("delayStrategy") && why.Contains("below 0"), $"{never} is refused, naming the setting: {why}");
        }
        foreach (string fine in new[] { "0", "-0", "Expression~max(0, -3)", "Normal~5~1", "Normal~10~4", "Uniform~0~4", "Triangular~0~1~2", "ExponentialMean~5" })
        {
            var (w, why) = Said(DeskModel(fine), 100);
            Check(why == null && w.Count == 0, $"{fine} is taken in silence: {why} {string.Join(" | ", w)}");
        }
        foreach (var (some, share) in new[] { ("Normal~5~5", "16 %"), ("Uniform~-1~3", "25 %"), ("DiscreteUniform~-1~2", "25 %"), ("Triangular~-1~0~1", "50 %") })
        {
            var (w, why) = Said(DeskModel(some));
            Check(why == null && w.Count == 1 && w[0].Contains(share), $"{some} is told once with its share: {why} {string.Join(" | ", w)}");
        }
        var several = DeskModel("Normal~5~5");
        several.Elements[1].Set("capacity", 4);
        Check(Said(several).warnings.Count == 1, "one setting of four servers is told once");
        // worked out in the run: at the first one, once
        var late = Said(DeskModel("Expression~50 - now()"), 200).warnings;
        Check(late.Count == 1 && late[0].Contains("t=60") && late[0].Contains("'Desk'") && late[0].Contains("max(0"), "a formula below 0 is told once, when: " + string.Join(" | ", late));
        Check(Said(DeskModel("Expression~max(0, 50 - now())"), 200).warnings.Count == 0, "said on purpose: in silence");
    }

    static List<ModelWarning> Counted(SimulationConfig c, double until)
    {
        var clock = new SimClock(1);
        using var f = new HeadlessModelFactory(clock);
        f.BuildModel(c);
        f.StartModel();
        clock.AdvanceClock(until);
        return clock.Context.CountedWarnings.ToList();
    }

    static void TestHowOftenAWarningHappens()
    {
        // the first part takes from 10 to 50 and the next one 0; from t = 60 on, one every 10 with a time below 0
        var clock = new SimClock(1);
        using (var f = new HeadlessModelFactory(clock))
        {
            f.BuildModel(DeskModel("Expression~50 - now()"));
            f.StartModel();
            clock.AdvanceClock(200);
            var w = clock.Context.CountedWarnings.Single();
            Check(w.Times == 15, "the times below 0 of the parts from t = 60 to 200: " + w.Times);
            var r = SimuLean.Results.RunResults.Capture(f);
            Check(r.Info.Warnings.Single().Times == w.Times && r.Info.Warnings[0].ToString().EndsWith($"(it happened {w.Times} times in the run)"), "the run's results say how often");
        }
        // half of the parts carry the label: only the others count, and one that is looked at many times counts once
        var some = DeskModel("Expression~item.size", "size = item.id % 2 == 0 ? 3 : 4");
        Check(Counted(some, 500).Count == 0, "a label every item has: in silence");
        var missing = DeskModel("Expression~5 + item.nosuch + item.nosuch");
        var m = Counted(missing, 200).Where(x => x.Text.Contains("'nosuch'")).ToList();
        Check(m.Count == 2 && m.All(x => x.Times == m[0].Times && x.Times >= 19 && x.Times <= 21), "a label read twice of each item: the items, not the reads: " + string.Join(", ", m.Select(x => x.Times)));
        // an item no output takes waits and is asked about again and again
        var stuck = DeskModel();
        stuck.Elements[1].Set("outputStrategy.strategyType", "Expression");
        stuck.Elements[1].Set("outputStrategy.routingExpression", "7");
        var held = Counted(stuck, 500).Where(x => x.Text.Contains("routing gives output 7")).ToList();
        Check(held.Count == 1 && held[0].Times == 1, "an item that waits for ever is one: " + string.Join(", ", held.Select(x => x.Times)));
        // what is wrong with the model as built happens to nothing in particular
        Check(Counted(DeskModel(labels: "alarm = rand() < 20"), 100).Single().Times == 0, "a warning of the build has no count");
        // by object: two sources may give their items the same number
        var both = new ModelWarning("x");
        Item a = new Item(0), b = new Item(0);
        a.SetId("Part", 1, 0); b.SetId("Part", 1, 0);
        both.CountItem(a); both.CountItem(b); both.CountItem(a); both.CountItem(null);
        Check(both.Times == 2, "two items of the same number are two");
    }

    static void TestDecidedDraws()
    {
        var w = Said(DeskModel(labels: "alarm = rand() < 20"), 100).warnings;
        Check(w.Count == 1 && w[0].Contains("'Src'") && w[0].Contains("always true") && w[0].Contains("write 0.2"), "a percentage is told once, with the share to write: " + string.Join(" | ", w));
        Check(Said(DeskModel(labels: "alarm = 20 > rand()")).warnings.Single().Contains("always true"), "the other way round");
        Check(Said(DeskModel(labels: "alarm = rand() > 5")).warnings.Single().Contains("always false"), "never");
        Check(Said(DeskModel(labels: "alarm = rand() < -0.2")).warnings.Single().Contains("always false"), "below 0");
        foreach (string fine in new[] { "rand() < 0.2", "rand() < 0", "rand() < 1", "rand() <= 1", "rand() * 100 < 20", "rand() < 0.1 * item.id", "rand() < 0.5 - item.id" })
            Check(Said(DeskModel(labels: "alarm = " + fine), 150).warnings.Count == 0, fine + ": in silence");
        // a share kept in a label is known only in the run
        var kept = DeskModel(labels: "share = 20");
        kept.Elements[1].Set("entryLabels", new List<string> { "alarm = rand() < item.share" });
        w = Said(kept, 100).warnings;
        Check(w.Count == 1 && w[0].Contains("compares rand() with 20"), "a percentage read from a label is told once: " + string.Join(" | ", w));
    }

    static void TestUnjoinedStation()
    {
        var c = DeskModel();
        c.Elements.Add(new ElementConfig("spare", "MultiServer", "Spare desk"));
        var w = Said(c).warnings;
        Check(w.Count == 1 && w[0].Contains("'Spare desk'"), "a station joined to nothing is named: " + string.Join(" | ", w));
        c.Connections.Add(new ConnectionConfig("spare", "out"));
        w = Said(c).warnings;
        Check(w.Count == 1 && w[0].Contains("'Spare desk'") && w[0].Contains("nothing brings it"), "one that leads on and nothing feeds is named: " + string.Join(" | ", w));
        var stopped = DeskModel();
        stopped.Elements.Add(new ElementConfig("spare", "MultiServer", "Spare desk"));
        var r = new ReactionConfig("watch", "spare");
        r.Set("signal", "StateChanged");
        r.Set("actions", new List<ReactionActionSettings> { new ReactionActionSettings { Kind = SimuLean.Signals.ReactionActionKind.SetElementProperty, Name = "x", Value = "1", Target = "Desk" } });
        stopped.Reactions.Add(r);
        Check(Said(stopped).warnings.Count == 0, "one a reaction listens to: in silence");
        stopped.Connections.Add(new ConnectionConfig("spare", "out"));
        Check(Said(stopped).warnings.Count == 0, "one a reaction listens to that leads on: in silence");
    }

    static void TestNoWayOut()
    {
        SimulationConfig Ends(string type, bool other)
        {
            var c = DeskModel();
            c.Elements.Add(new ElementConfig("end", type, "End"));
            if (type == "Queue") c.Elements[3].Set("capacity", 3);
            if (!other) c.Connections.RemoveAt(1);
            c.Connections.Add(new ConnectionConfig("desk", "end"));
            if (other) c.Elements[1].Set("outputStrategy.strategyType", "RoundRobin");
            return c;
        }
        foreach (string type in new[] { "Queue", "LengthLimitedQueue", "MultiServer", "Delay" })
        {
            var said = Said(Ends(type, false)).warnings;
            Check(said.Count == 1 && said[0].Contains("'End'") && said[0].Contains("no way out") && said[0].Contains("Sink"), $"{type} at the end of the only way: " + string.Join(" | ", said));
        }
        var w = Said(Ends("LengthLimitedQueue", true)).warnings;
        Check(w.Count == 1 && w[0].Contains("no way out"), "a lane with no way out, beside an exit: " + string.Join(" | ", w));
        var lone = DeskModel();
        lone.Connections.RemoveAt(1);
        w = Said(lone).warnings;
        Check(w.Count == 1 && w[0].Contains("'Desk'"), "a desk not connected to the sink: " + string.Join(" | ", w));

        // a stock beside the way out: a note, and a warning of the run once it is full
        var stock = Ends("Queue", true);
        Check(Said(stock).warnings.Count == 0 && Said(stock, 45).warnings.Count == 0, "a stock with room is in silence");
        w = Said(stock, 400).warnings;
        Check(w.Count == 1 && w[0].Contains("'End' is full since"), "one that fills up is told once: " + string.Join(" | ", w));
        var check = new SimuLean.Optimization.Study(stock) { Threads = 1, RunTime = 10 }.Check();
        Check(check.Warnings.Count == 0 && check.Info.Count(i => i.Contains("'End'") && i.Contains("no way out")) == 1, "validate notes it: " + string.Join(" | ", check.Warnings.Concat(check.Info)));

        // where those who wait too long go is a way as any other
        var lost = DeskModel();
        lost.Elements.Insert(1, new ElementConfig("line", "Queue", "Line"));
        lost.Elements.Add(new ElementConfig("gaveup", "Queue", "Gave up"));
        lost.Connections[0].TargetId = "line";
        lost.Connections.Add(new ConnectionConfig("line", "desk"));
        lost.Elements[1].Set("maxWait", "10"); lost.Elements[1].Set("onTimeout", "Reroute"); lost.Elements[1].Set("timeoutTarget", "Gave up");
        var gone = Said(lost);
        Check(gone.refused == null && gone.warnings.Count == 0, "a queue of those who gave up is a stock: " + gone.refused + string.Join(" | ", gone.warnings));

        // what a list takes, or gives
        var listed = DeskModel();
        listed.Lists.Add(new ListConfig { Id = "ready", Name = "Ready" });
        listed.Connections.RemoveAt(1);
        listed.Elements.Add(new ElementConfig("pack", "MultiServer", "Pack"));
        listed.Connections.Add(new ConnectionConfig("desk", "ready", "PushToList")); listed.Connections.Add(new ConnectionConfig("ready", "pack", "PullFromList"));
        listed.Connections.Add(new ConnectionConfig("pack", "out"));
        var by = Said(listed);
        Check(by.refused == null && by.warnings.Count == 0, "through a list: in silence — " + by.refused + string.Join(" | ", by.warnings));

        // two lists where one was meant: what goes into the first never leaves, and nothing comes from the other
        listed.Lists.Add(new ListConfig { Id = "redy", Name = "Redy" });
        listed.Connections.Find(c => c.ConnectionType == "PullFromList").SourceId = "redy";
        w = Said(listed).warnings;
        Check(w.Count == 2 && w.Exists(t => t.Contains("'Desk'") && t.Contains("the list 'Ready'") && t.Contains("nothing takes them")) && w.Exists(t => t.Contains("'Pack' takes") && t.Contains("the list 'Redy'") && t.Contains("nothing puts any")),
              "a list nobody pulls from, and one nobody fills: " + string.Join(" | ", w));
        // beside another way to an exit too: a list is no stock
        listed.Elements.Add(new ElementConfig("aside", "Queue", "Aside"));
        listed.Connections.Add(new ConnectionConfig("src", "aside"));
        listed.Connections.Add(new ConnectionConfig("aside", "ready", "PushToList"));
        listed.Connections.Add(new ConnectionConfig("src", "out"));
        w = Said(listed).warnings;
        Check(w.Exists(t => t.Contains("'Aside'") && t.Contains("the list 'Ready'")), "a queue beside another exit: " + string.Join(" | ", w));
        listed.Elements.RemoveAt(listed.Elements.Count - 1);
        listed.Connections.RemoveRange(listed.Connections.Count - 3, 3);
        listed.Connections.Add(new ConnectionConfig("ready", "pack", "PullFromList"));
        w = Said(listed).warnings;
        Check(w.Count == 1 && w[0].Contains("'Redy'"), "the first pulled from too: only the empty one: " + string.Join(" | ", w));
        var fill = new ReactionConfig("fill", "desk");
        fill.Set("signal", "ItemExited");
        fill.Set("actions", new List<ReactionActionSettings> { new ReactionActionSettings { Kind = SimuLean.Signals.ReactionActionKind.PushToList, Name = "Redy", Value = "1" } });
        listed.Reactions.Add(fill);
        w = Said(listed).warnings;
        Check(w.Count == 1 && w[0].Contains("'Pack' takes") && w[0].Contains("the list 'Redy'") && w[0].Contains("reaction") && w[0].Contains("no item"), "a reaction puts values in it, never an item: " + string.Join(" | ", w));
        listed.Connections.Add(new ConnectionConfig("desk", "redy", "PushToList"));
        by = Said(listed);
        Check(by.refused == null && by.warnings.Count == 0, "one that a station fills too: in silence — " + by.refused + string.Join(" | ", by.warnings));
        listed.Connections.RemoveAll(c => c.SourceId == "redy" || c.TargetId == "redy");
        by = Said(listed);
        Check(by.refused == null && by.warnings.Count == 0, "values that no station waits for: in silence — " + by.refused + string.Join(" | ", by.warnings));

        // the diagnosis says it too
        var clock = new SimClock(1);
        using var f = new HeadlessModelFactory(clock);
        f.BuildModel(Ends("Queue", false));
        f.StartModel();
        clock.AdvanceClock(400);
        string text = f.Monitor.WaitsFor(f.GetAllElements()["end"]);
        Check(text.Contains("no way out"), "what it waits for: " + text);
    }

    static void TestWarmupBeyondTheRun()
    {
        (List<string> warnings, string refused) Asked(double horizon, double warmup, double own = 0, double end = 1000)
        {
            var c = DeskModel();
            c.WarmupTime = own; c.MaxSimulationTime = end;
            try { new SimuLean.Optimization.StudySpec { Horizon = horizon, Warmup = warmup }.Build(c, out _, out var warnings); return (warnings, null); }
            catch (ArgumentException e) { return (new List<string>(), e.Message); }
        }
        foreach (var (horizon, warmup, own, end) in new[] { (300.0, 500.0, 0.0, 1000.0), (300, 300, 0, 1000), (-1, 1000, 0, 1000), (-1, -1, 2000, 1000), (300, 400, 100, 1000) })
        {
            string why = Asked(horizon, warmup, own, end).refused;
            Check(why != null && why.Contains("warm-up"), $"horizon {horizon}, warmup {warmup}, the model's own {own} of {end}: refused — {why}");
        }
        var cut = Asked(300, -1, 500);
        Check(cut.refused == null && cut.warnings.Count == 1 && cut.warnings[0].Contains("warm-up (500)") && cut.warnings[0].Contains("300"), "a short look at a model with a longer warm-up is told: " + cut.refused + string.Join(" | ", cut.warnings));
        foreach (var fine in new[] { Asked(300, 100), Asked(-1, 999), Asked(300, 0, 500), Asked(3000, -1, 2000), Asked(-1, -1, 500) })
            Check(fine.refused == null && fine.warnings.Count == 0, "a warm-up within the run: in silence — " + fine.refused + string.Join(" | ", fine.warnings));
        // what checks a set-up without building it says it too
        Check(new SimuLean.Optimization.Study(DeskModel()) { RunTime = 300 }.WithWarmup(300).Validate()?.Contains("warm-up") == true, "and the check of a set-up");

        // the figures say it as long as they are kept: read again without the study that made them
        (List<string> warnings, object warmup) Kept(double horizon, double warmup)
        {
            var c = DeskModel();
            c.WarmupTime = warmup; c.MaxSimulationTime = 1000;
            var study = new SimuLean.Optimization.Study(c) { Threads = 1, RunTime = horizon, Replications = 2 }.Metric("in", "Out.input");
            var set = SimuLean.Results.ResultSetJson.Deserialize(SimuLean.Results.ResultSetJson.Serialize(study.Run()));
            var told = SimuLean.Optimization.StudySpec.Answer(set, false, study.Check().Warnings);
            Check(((List<object>)told["warnings"]).Count(w => w.ToString().Contains("warm-up")) == study.Check().Warnings.Count, "what the check of the study said is not said twice");
            var read = SimuLean.Optimization.StudySpec.Answer(set, false, null, SimuLean.Optimization.StudySpec.SettingsOfRuns(set));
            return (((List<object>)read["warnings"]).Select(w => w.ToString()).Where(w => w.Contains("warm-up")).ToList(), ((Dictionary<string, object>)read["settings"])["warmup"]);
        }
        foreach (double horizon in new[] { 300.0, 500.0 })
        {
            var kept = Kept(horizon, 500);
            Check(kept.warnings.Count == 1 && kept.warnings[0].Contains("warm-up (500)") && kept.warmup.Equals(500.0), $"kept, horizon {horizon}: warm-up {kept.warmup}, {string.Join(" | ", kept.warnings)}");
        }
        var past = Kept(800, 500);
        Check(past.warnings.Count == 0 && past.warmup.Equals(500.0), $"kept, one past its warm-up: {past.warmup}, {string.Join(" | ", past.warnings)}");
        Check(Kept(300, 0) is var none && none.warnings.Count == 0 && none.warmup.Equals(0.0), "kept, a model without a warm-up");

        // a run that ends by itself before the warm-up
        List<string> Ended(int stopAt, double warmup)
        {
            var c = DeskModel();
            c.WarmupTime = warmup; c.StopAt.Add("out"); c.StopAtCount = stopAt;
            return new SimuLean.Optimization.Study(c) { Threads = 1 }.Metric("in", "Out.input").Run().Runs[0].Results.Info.Warnings.Select(x => x.Text).ToList();
        }
        var early = Ended(5, 500);
        Check(early.Count == 1 && early[0].Contains("before its warm-up"), "one that stops before its warm-up: " + string.Join(" | ", early));
        Check(Ended(5, 20).Count == 0 && Ended(5, 0).Count == 0, "and one that stops after it");
    }

    static void TestExitAfterOneThatTakesEverything()
    {
        SimulationConfig Two(string first = "Sink")
        {
            var c = DeskModel();
            c.Elements[2] = new ElementConfig("out", first, "Out");
            c.Elements.Add(new ElementConfig("again", "Sink", "Second check"));
            c.Connections.Add(new ConnectionConfig("desk", "again"));
            return c;
        }
        ReactionConfig Stops(string source, string target)
        {
            var r = new ReactionConfig("stop", source);
            r.Set("signal", "ItemEntered");
            r.Set("actions", new List<ReactionActionSettings> { new ReactionActionSettings { Kind = SimuLean.Signals.ReactionActionKind.Stop, Target = target, Duration = 5 } });
            return r;
        }
        void Quiet(string why, Action<SimulationConfig> with, string first = "Sink")
        {
            var c = Two(first);
            with(c);
            var said = Said(c);
            Check(said.refused == null && said.warnings.Count == 0, why + ": in silence — " + said.refused + string.Join(" | ", said.warnings));
        }

        var w = Said(Two()).warnings;
        Check(w.Count == 1 && w[0].Contains("'Desk'") && w[0].Contains("'Out' takes every one") && w[0].Contains("'Second check', connected after it, never gets"),
              "an exit after a sink is named: " + string.Join(" | ", w));
        var delay = Two("Delay");
        delay.Elements.Add(new ElementConfig("street", "Sink", "Street")); delay.Connections.Add(new ConnectionConfig("out", "street"));
        w = Said(delay).warnings;
        Check(w.Count == 1 && w[0].Contains("'Second check'"), "after a delay with no limit: " + string.Join(" | ", w));
        var stops = Two();
        stops.Reactions.Add(Stops("out", "Desk"));
        w = Said(stops).warnings;
        Check(w.Count == 1, "a stop of another element changes nothing: " + string.Join(" | ", w));

        Quiet("the sink connected last", c => { c.Connections.RemoveAt(1); c.Connections.Add(new ConnectionConfig("desk", "out")); c.Elements[2] = new ElementConfig("out", "Queue", "Out"); c.Connections.Reverse(1, 2); });
        Quiet("a queue may fill up", c => { }, "Queue");
        Quiet("a delay with places may too", c => { c.Elements[2].Set("capacity", 2); c.Elements.Add(new ElementConfig("street", "Sink", "Street")); c.Connections.Add(new ConnectionConfig("out", "street")); }, "Delay");
        Quiet("an admission", c => { c.Elements[2].Set("inputStrategy.strategyType", "Condition"); c.Elements[2].Set("inputStrategy.condition", "item.id % 2 == 0"); });
        Quiet("another routing", c => c.Elements[1].Set("outputStrategy.strategyType", "RoundRobin"));
        Quiet("a downtime", c =>
        {
            var d = new DowntimeConfig("night", "Periodic", "out");
            d.Set("periodicFirst", 20.0); d.Set("periodicPeriod", 100.0); d.Set("periodicDuration", 10.0);
            c.Downtimes.Add(d);
        });
        Quiet("a reaction that stops it", c => c.Reactions.Add(Stops("desk", "Out")));
        Quiet("one that stops where it is told", c => c.Reactions.Add(Stops("out", null)));
    }

    static void TestOversizedLoad()
    {
        SimulationConfig Carried(string size, int members = 1)
        {
            var c = DeskModel();
            var team = new ResourceTeamConfig { Id = "vans", Name = "Vans", Capacity = 3 };
            for (int i = 0; i < members; i++) team.Members.Add(new ResourceMemberConfig());
            c.ResourceTeams.Add(team);
            c.Elements[1].Set("transportBy.team", "vans");
            c.Elements[1].Set("transportBy.loadSize", size);
            return c;
        }
        string why = Said(Carried("4")).refused;
        Check(why != null && why.Contains("'Desk'") && why.Contains("'Vans'") && why.Contains("loadSize is 4") && why.Contains("(3)"), "a load no van carries is refused before the run: " + why);
        Check(Said(Carried("3")).refused == null && Said(Carried("item.size")).refused == null, "one that fits, or that only the run knows, is not");
    }

    static void TestAnswerAfterTheLane()
    {
        SimulationConfig Belt(double limit, bool label = true)
        {
            var c = DeskModel();
            var belt = new ElementConfig("belt", "LengthLimitedQueue", "Belt");
            belt.Set("laneLengths", new[] { 47.0 }); belt.Set("speed", 1.0);
            c.Elements.Insert(1, belt);
            c.Connections[0] = new ConnectionConfig("src", "belt"); c.Connections.Add(new ConnectionConfig("belt", "desk"));
            var r = new ReactionConfig("Await", "belt");
            r.Set("signal", "ItemEntered");
            var actions = new List<ReactionActionSettings>
            {
                new ReactionActionSettings { Kind = SimuLean.Signals.ReactionActionKind.WaitForSignal, WaitSignal = SimuLean.Signals.SignalKind.ItemExited, Target = "Desk", Duration = limit },
            };
            if (label) actions.Add(new ReactionActionSettings { Kind = SimuLean.Signals.ReactionActionKind.SetItemLabel, Name = "cleared", Value = "1" });
            r.Set("actions", actions);
            c.Reactions.Add(r);
            return c;
        }
        var w = Said(Belt(90)).warnings;
        Check(w.Count == 1 && w[0].Contains("'Belt'") && w[0].Contains("90") && w[0].Contains("47"), "a limit longer than the lane is told with both times: " + string.Join(" | ", w));
        Check(Said(Belt(45)).warnings.Count == 0, "a shorter one: in silence");
        Check(Said(Belt(90, label: false)).warnings.Count == 0, "one that writes nothing on the item: in silence");
    }

    static void TestMisspeltLabel()
    {
        List<string> Reads(string set, string read)
        {
            var c = DeskModel(labels: set);
            c.Elements[1].Set("outputStrategy.strategyType", "Expression"); c.Elements[1].Set("outputStrategy.routingExpression", read);
            return SimuLean.Logic.ModelLogic.UnsetLabelReads(c);
        }
        var w = Reads("sied = item.id % 2", "item.side");
        Check(w.Count == 1 && w[0].Contains("'side'") && w[0].Contains("'sied'") && w[0].Contains("misspelt"), "both names are said: " + string.Join(" | ", w));
        w = Reads("family = 1", "item.side");
        Check(w.Count == 1 && w[0].Contains("quotes"), "nothing like it: the advice on quotes stays: " + string.Join(" | ", w));
    }

    static void TestReferenceModelsRaiseNoDoubt()
    {
        var said = new List<string>();
        string[] mine = { "below 0", "rand() goes from", "is connected to nothing", "for each item on", "gives out more than", "takes every one" };
        foreach (var kv in SimuLean.Testing.ReferenceModels.All())
        {
            var (w, why) = Said(kv.Value);
            if (why != null) said.Add(kv.Key + ": " + why);
            said.AddRange(w.Where(x => mine.Any(x.Contains)).Select(x => kv.Key + ": " + x));
        }
        Check(said.Count == 0, "the reference models raise none of them: " + string.Join(" | ", said));
    }
}
