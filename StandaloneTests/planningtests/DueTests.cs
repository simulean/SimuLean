using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean;
using SimuLean.Collections;
using SimuLean.Headless;
using SimuLean.Planning;
using SimuLean.Resources;
using SimuLean.Results;
using SimuLean.Serialization;

// Due times: how late a team's work ends, whoever decides it, and what a plan said against what happened.
static partial class Program
{
    static void DueTests()
    {
        Run("Due times (by hand): what ends after its due time is counted, and by how much", TestDueByHand);
        Run("Due times of a station's jobs: at the end of the process; a missing label is no due time", TestDueProcess);
        Run("Due times: the request order |dueTime serves first what is due first, and last what has none", TestDueOrder);
        Run("Due times are told to a planner, of announced work too, and telling them changes nothing", TestDueTold);
        Run("Due times: no random functions in them", TestDueRefused);
        Run("Due before it can be done: told once at the end, with an example and how a time of the run is written; not when the team is only overloaded", TestDueImpossible);
        Run("Overdue work that has not ended is a figure of its own, in a queue, on the way or at a station; what ended stays as it was", TestOverdueOpen);
        Run("Looking at whether a due time can be kept tells nothing of a label that is set a moment later, and stops no run", TestDueLooksQuietly);
        Run("The way out told for due times that cannot be kept is the one of how they were written", TestDueHint);
        Run("A job whose people are secured before its item is judged once, when the item is in; one whose turn came too late is the team's lateness", TestDueBeforeEntry);
        Run("A place that somebody served is not told as never served, whoever did and whenever", TestServedByOthers);
        Run("A place that opens after the end of the run is told; one that opens again tomorrow is not", TestOpensAfterTheEnd);
        Run("Plans against facts: tasks given to another member, and the error of the expected ends", TestPlansAgainstFacts);
    }

    static Dictionary<string, double> TeamResults(HeadlessModelFactory f, string team)
        => RunResults.Capture(f, "due").Objects.Single(o => o.Scope == ResultScope.Team && o.Name == team).Metrics.ToDictionary(m => m.Key, m => m.Value);

    static void TestDueByHand()
    {
        var c = Example("Constant~25");
        c.Elements.Find(e => e.Id == "rack").Set("transportBy.dueTime", "now() + 100");
        c.Elements.Find(e => e.Id == "station").Set("transportBy.dueTime", "150");
        c = ConfigJson.Deserialize(ConfigJson.Serialize(c));
        // V1 from C: to A 30, load 5, to B 40, unload 5: 180, due at 200; then to D 30, 5, to C 40, 5: 260, due at 150
        var run = RunExample(c, null);
        var m = TeamResults(run.Model, "carts");
        Check(m["due_done"] == 2 && m["late_done"] == 1, $"two, one late ({m["due_done"]}, {m["late_done"]})");
        Near(m["tardiness_avg"], 55, "over the two"); Near(m["tardiness_max"], 110, "the longest");
        Check(!TeamResults(RunExample(Example("Constant~25"), null).Model, "carts").ContainsKey("due_done"), "a team without due times has none");
    }

    static void TestDueProcess()
    {
        var c = Shop(3, false);
        c.Elements.Find(e => e.Id == "stA").Set("processBy.dueTime", "now() + 1");
        c.Elements.Find(e => e.Id == "stB").Set("processBy.dueTime", "nothing");
        int ended = 0;
        var f = Build(c, out var clock, null);
        f.GetAllElements()["stA"].ItemExited += (e, i) => ended++;
        clock.AdvanceClock(4000);
        var m = TeamResults(f, "ops");
        Check(ended > 20 && m["due_done"] == ended && m["late_done"] == ended, $"every job of the station that has them ({m["due_done"]} of {ended})");
        Check(m["tardiness_avg"] >= 19 - 1e-9, $"at the end of a process of 20 ({m["tardiness_avg"]})");
    }

    static void TestDueOrder()
    {
        var clock = new SimClock(1);
        var v = Robot(clock, "V", "A", Line("A", "B"));
        var d = new ResourceDispatcher("Fleet", clock) { RequestOrder = ListQuerySpec.Decode("|dueTime").ToQuery() };
        v.Start(); d.Add(v); d.Start();
        var given = new List<string>();
        void Ask(string name, double due) { var r = Move(clock, "A", "B", x => given.Add(name)); r.DueTime = due; d.Request(r); }
        Schedule(clock, 1, () => { Ask("first", 900); Ask("none", double.NaN); Ask("500", 500); Ask("100", 100); });
        clock.AdvanceClock(500);
        Check(string.Join(",", given) == "first,100,500,none", string.Join(",", given));
    }

    static void TestDueTold()
    {
        var c = Example("Constant~25");
        c.Elements.Find(e => e.Id == "station").Set("transportBy.dueTime", "300");
        var planner = new AskAhead(s => FleetPlan.None);
        RunExample(c, planner);
        var first = planner.Seen.First(s => s.Announced.Count > 0);
        Check(first.Announced.All(t => t.Due == 300) && first.Tasks.All(t => double.IsNaN(t.Due)), "the one that has it");
        Check(planner.Seen.SelectMany(s => s.Tasks).Any(t => t.Due == 300), "when it waits, too");
        Check(PlanJson.ReadSnapshot(PlanJson.Write(first)).Announced[0].Due == 300 && !PlanJson.Write(Sample()).Contains("\"due\""), "in the message, when there is one");

        // announced, it is the one it would have if it were asked for at that moment; asked for, it stays
        c = Example("Constant~25", atA: false);
        c.Elements.Find(e => e.Id == "station").Set("transportBy.dueTime", "now() + 100");
        c.Elements.Find(e => e.Id == "station").Set("transportBy.priority", "now()");
        planner = new AskAhead(s => FleetPlan.None);
        RunExample(c, planner, also: (f, clock) => { foreach (double t in new[] { 110.0, 120 }) Schedule(clock, t, () => f.Teams.Values.First().Request(Move(clock, "A", "A", null, 0.1))); });
        var told = planner.Seen.SelectMany(s => s.Announced.Select(t => (s.Now, Task: t))).Where(x => x.Task.From == "station").ToList();
        Check(told.Count > 1 && told.All(x => x.Task.Due == x.Now + 100 && x.Task.Priority == x.Now), $"at each question ({string.Join(" ", told.Select(x => x.Now + ":" + x.Task.Due + "/" + x.Task.Priority))})");
        Check(planner.Seen.SelectMany(s => s.Tasks).Where(t => t.From == "station").All(t => t.Due == 225), "from when it is asked for, one");

        var shop = CarriedShop(3, true);
        foreach (string id in new[] { "stA", "stB", "out" }) shop.Elements.Find(e => e.Id == id).Set("transportBy.dueTime", "now() + 40");
        shop.Elements.Find(e => e.Id == "stA").Set("transportBy.priority", "uniform(1, 3)");
        string Copy(Func<IFleetPlanner> p) => Results(ConfigJson.Deserialize(ConfigJson.Serialize(shop)), p);
        string plain = Copy(null);
        Check(plain.Contains("tardiness_avg"), "counted without a planner");
        Same(plain, Copy(() => new AskAhead(s => FleetPlan.None)), "with a planner that is told of the work before, and random priorities");
    }

    // The rack of the example alone: a load to B at each time (5 s to load, 40 s on the way, 5 s to unload).
    static SimulationConfig Orders(string due, params double[] times)
    {
        var c = Example("Constant~25");
        c.Elements.RemoveAll(e => e.Id == "inD");
        c.Connections.RemoveAll(x => x.SourceId == "inD");
        string T(double v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);
        c.Elements.Find(e => e.Id == "inA").Set("arrivalsTable", new Dictionary<string, List<string>>
            { ["Time"] = times.Select(T).ToList(), ["Name"] = times.Select(t => "order").ToList(), ["Q"] = times.Select(t => "1").ToList() });
        if (due != null) c.Elements.Find(e => e.Id == "rack").Set("transportBy.dueTime", due);
        return ConfigJson.Deserialize(ConfigJson.Serialize(c));
    }

    static List<string> EndWarnings(HeadlessModelFactory f, string about) => RunResults.Capture(f).Info.Warnings.Select(w => w.Text).Where(w => w.Contains(about)).ToList();

    static void TestDueImpossible()
    {
        const string Said = "before it could be done";
        var one = Enumerable.Range(1, 8).Select(i => 100.0 * i).ToArray();
        List<string> Of(SimulationConfig c, double until = 2000)
        {
            var f = Build(c, out var clock);
            clock.AdvanceClock(until);
            EndWarnings(f, Said);
            return EndWarnings(f, Said);   // read twice, told once
        }
        var said = Of(Orders("60", one));   // a duration given as a time of the run
        Check(said.Count == 1 && said[0].Contains("'carts'") && said[0].Contains("8 of its 8") && said[0].Contains("t = 60") && said[0].Contains("t = 150") && said[0].Contains("'rack'") && said[0].Contains("now() + 60"),
              "all due before they come: " + string.Join(" | ", said));
        Check(Of(Orders("now() + 49", one)).Count == 1, "a second less than it takes");
        Check(Of(Orders("now() + 50", one)).Count == 0, "just enough: " + string.Join(" | ", Of(Orders("now() + 50", one))));
        var busy = Orders("now() + 60", one.Select(t => 100.0).ToArray());
        var over = Build(busy, out var k);
        k.AdvanceClock(2000);
        Check(TeamResults(over, "carts")["late_done"] == 8 && EndWarnings(over, Said).Count == 0, "possible, and the team overloaded");
        Check(Of(Orders("now() < 250 ? 60 : now() + 500", one)).Count == 0, "two of eight");
        Check(Of(Orders("60", 100, 200)).Count == 0, "two loads are no pattern");
        var opens = Orders("now() + 200", one);
        opens.Elements.Find(e => e.Id == "rack").Set("transportBy.notBefore", "now() + 300");
        Check(Of(opens).Count == 1, "due before the place opens");
        var minutes = Orders("60", one);
        minutes.TimeUnitSeconds = 60;
        Check(Of(minutes).Single().Contains("min"), "in the model's unit: " + Of(minutes).Single());

        var jobs = Shop(3, false);
        jobs.Elements.Find(e => e.Id == "stA").Set("processBy.dueTime", "now() + 1");
        Check(Of(jobs, 4000).Count == 1, "a job shorter than its process: " + string.Join(" | ", Of(jobs, 4000)));
        jobs.Elements.Find(e => e.Id == "stA").Set("delayStrategy", "Exponential~0.05");
        jobs.Elements.Find(e => e.Id == "stA").Set("processBy.dueTime", "now() + 15");
        Check(Of(jobs, 4000).Count == 0, "shorter than its process takes on average, and many are in time");
    }

    static void TestDueLooksQuietly()
    {
        foreach (string time in new[] { "Expression~item.work", "Expression~20 / item.work * item.work" })
        {
            var c = Shop(3, false);
            var a = c.Elements.Find(e => e.Id == "stA");
            a.Set("processBy.dueTime", "now() + 500");
            a.Set("delayStrategy", time);
            var set = new ReactionConfig("set", "stA"); set.Set("signal", "ItemEntered"); set.Set("timing", "NextEvent");
            set.AddAction("SetItemLabel", name: "work", value: "20");
            c.Reactions.Add(set);
            string stops = null;
            try
            {
                var f = Build(ConfigJson.Deserialize(ConfigJson.Serialize(c)), out var clock);
                clock.AdvanceClock(4000);
                Check(TeamResults(f, "ops")["due_done"] > 20, "jobs done");
                Check(EndWarnings(f, "").Count == 0, $"{time}: nothing told: " + string.Join(" | ", RunResults.Capture(f).Info.Warnings));
            }
            catch (InvalidOperationException e) { stops = e.Message; }
            Check(stops == null, $"{time}: the run goes on: " + stops);
        }
    }

    static void TestDueHint()
    {
        string Of(string due, bool atStation)
        {
            var c = atStation ? Shop(3, false) : Orders(due, Enumerable.Range(1, 8).Select(i => 100.0 * i).ToArray());
            if (atStation)
            {
                c.Elements.Find(e => e.Id == "stA").Set("processBy.dueTime", due);
                c.Connections.RemoveAll(x => x.SourceId == "inB"); c.Elements.RemoveAll(e => e.Id == "inB");   // each part takes as long to come
            }
            var f = Build(ConfigJson.Deserialize(ConfigJson.Serialize(c)), out var clock);
            clock.AdvanceClock(4000);
            var said = EndWarnings(f, "before it could be done");
            Check(said.Count == 1, $"{due}: told: " + string.Join(" | ", said));
            return said.FirstOrDefault() ?? "";
        }
        string text = Of("60", false);
        Check(text.Contains("dueTime = now() + 60") && !text.Contains("time left"), "a time allowed, written as a time of the run: " + text);
        // which of the two is what most of them are, with one of those as the example: the first are the exception
        text = Of("130", false);
        Check(text.Contains("dueTime = now() + 130") && !text.Contains("time left") && text.Contains("8 of its 8") && text.Contains("the first of 7 alike") && text.Contains("asked for at t = 200"),
              "a time of the run, the first of them before it: " + text);
        text = Of("now() < 250 ? 60 : now() + 30", false);
        Check(text.Contains("time left when it was asked for (30)") && !text.Contains("now()") && text.Contains("the first of 6 alike") && text.Contains("asked for at t = 300"), "too short a time, after two of another kind: " + text);
        text = Of("item.created + 40", true);   // 33 to come, 20 of work
        Check(text.Contains("time left") && !text.Contains("now()"), "a time of the run, too soon: " + text);
        text = Of("now() + 1", true);
        Check(text.Contains("time left when it was asked for (1)") && !text.Contains("now()"), "a time allowed, too short: " + text);
    }

    static void TestDueBeforeEntry()
    {
        const string Said = "before it could be done";
        HeadlessModelFactory Of(string due, int operators, bool label = false, string maxWait = null, double until = 4000)
        {
            var c = Shop(3, false);
            c.ResourceTeams.Find(t => t.Id == "ops").Members.RemoveRange(0, c.ResourceTeams.Find(t => t.Id == "ops").Members.Count - operators);
            if (operators < 2) c.Elements.Find(e => e.Id == "stB").Set("delayStrategy", "Constant~3000");   // the only one is busy
            var a = c.Elements.Find(e => e.Id == "stA");
            a.Set("processBy.acquireBeforeEntry", "true");
            a.Set("processBy.dueTime", due);
            if (maxWait != null) { a.Set("processBy.maxWait", maxWait); a.Set("processBy.onTimeout", "GiveUp"); }
            var f = Build(ConfigJson.Deserialize(ConfigJson.Serialize(c)), out var clock);
            clock.AdvanceClock(until);
            return f;
        }
        var tired = Of("now() + 1", 1, maxWait: "10", until: 2900);
        Check(EndWarnings(tired, Said).Count == 0, "nobody got in: no job to judge: " + string.Join(" | ", EndWarnings(tired, Said)));
        var brief = Of("now() + 1", 2);
        double done = TeamResults(brief, "ops")["due_done"];
        var said = EndWarnings(brief, Said);
        Check(said.Count == 1 && done > 10 && said[0].Contains($"{done} of its {done} "), $"{done} jobs, each once: " + string.Join(" | ", said));
        // due a while after its item came, which is time enough: the queue before the station takes it
        foreach (string before in new[] { "true", "false" })
        {
            var c = Shop(3, false);
            var a = c.Elements.Find(e => e.Id == "stA");
            a.Set("processBy.acquireBeforeEntry", before);
            a.Set("processBy.dueTime", "item.created + 150");
            a.Set("delayStrategy", "Constant~100");
            var f = Build(ConfigJson.Deserialize(ConfigJson.Serialize(c)), out var clock);
            clock.AdvanceClock(20000);
            var m = TeamResults(f, "ops");
            Check(m["late_done"] > 0.9 * m["due_done"] && EndWarnings(f, Said).Count == 0, $"before {before}: {m["late_done"]} of {m["due_done"]} late, for want of capacity: " + string.Join(" | ", EndWarnings(f, Said)));
        }
    }

    static void TestServedByOthers()
    {
        const string Said = "after the end of the run";
        List<string> Of(string opens, bool otherTeam, double warmup = 0)
        {
            var c = Orders(null, 100, 200, 300);
            c.WarmupTime = warmup;
            c.Elements.Find(e => e.Id == "rack").Set("transportBy.notBefore", opens);
            var other = El("inE", "Source"); other.Set("mode", "Schedule"); c.Elements.Add(other);
            other.Set("arrivalsTable", new Dictionary<string, List<string>> { ["Time"] = new List<string> { "50", "60", "70" }, ["Name"] = new List<string> { "e", "e", "e" }, ["Q"] = new List<string> { "1", "1", "1" } });
            var second = Store(c, "second", "A");
            second.Set("transportBy.team", otherTeam ? "others" : "carts");
            Connect(c, "inE", "second"); Connect(c, "second", "atB");
            if (otherTeam)
            {
                var t = new ResourceTeamConfig { Id = "others", Name = "others", Travel = TravelKind.Network, Speed = 1 };
                t.Members.Add(new ResourceMemberConfig { Name = "O1", HomeNode = "A" });
                c.ResourceTeams.Add(t);
            }
            var f = Build(ConfigJson.Deserialize(ConfigJson.Serialize(c)), out var clock);
            clock.AdvanceClock(2000);
            Check(f.GetAllElements()["atB"].GetQueueLength() == 3, "the second's are there: " + string.Join(", ", f.GetAllElements().Select(e => e.Key + " " + e.Value.GetQueueLength())));
            return EndWarnings(f, Said);
        }
        foreach (bool otherTeam in new[] { false, true })
        {
            Check(Of("5000", otherTeam).Count == 0, $"another team {otherTeam}: " + string.Join(" | ", Of("5000", otherTeam)));
            Check(Of("5000", otherTeam, 1500).Count == 0, "served in the warm-up");
        }
    }

    static void TestOverdueOpen()
    {
        Dictionary<string, double> At(SimulationConfig c, double until, string team = "carts")
        {
            var f = Build(ConfigJson.Deserialize(ConfigJson.Serialize(c)), out var clock);
            clock.AdvanceClock(until);
            return TeamResults(f, team);
        }
        var c = Orders("now() + 60", Enumerable.Repeat(100.0, 8).ToArray());   // due at 160; the first arrives at 180, the next 70 later each
        void Is(double until, double done, double late, double open)
        {
            var m = At(c, until);
            Check(m["due_done"] == done && m["late_done"] == late && m["late_open"] == open, $"at {until}: {m["due_done"]} done, {m["late_done"]} late, {m["late_open"]} open");
        }
        Is(150, 0, 0, 0);
        Is(170, 0, 0, 8);    // one on the cart
        Is(200, 1, 1, 7);
        Is(2000, 8, 8, 0);
        Check(!At(Orders(null, 100), 2000).ContainsKey("late_open"), "a team without due times has none");
        c.WarmupTime = 200;
        Is(260, 1, 1, 6);    // the warm-up forgets what ended, not what waits

        // a station's job under way; one that gives up its wait and asks again is one
        var shop = Shop(3, false);
        shop.Elements.Find(e => e.Id == "stA").Set("processBy.dueTime", "now() + 1");
        var ends = new List<double>();
        var f = Build(shop, out var clock);
        f.GetAllElements()["stA"].ItemProcessStarted += (e, i, d) => ends.Add(clock.GetSimulationTime());
        clock.AdvanceClock(4000);
        Check(At(shop, ends[3] + 10, "ops")["late_open"] == 1 && At(shop, 4000, "ops")["late_open"] == 0, "a job under way, and none at the end");
        foreach (string action in new[] { "GiveUp", "KeepWaiting" })
        {
            var tired = Shop(3, false);
            tired.ResourceTeams.Find(t => t.Id == "ops").Members.RemoveAt(1);
            tired.Elements.Find(e => e.Id == "stB").Set("delayStrategy", "Constant~3000");
            var a = tired.Elements.Find(e => e.Id == "stA");
            a.Set("processBy.dueTime", "now() + 1"); a.Set("processBy.maxWait", "10"); a.Set("processBy.onTimeout", action);
            Check(At(tired, 2500, "ops")["late_open"] == 1, $"{action}: {At(tired, 2500, "ops")["late_open"]}");
        }
    }

    static void TestOpensAfterTheEnd()
    {
        const string Said = "after the end of the run";
        List<string> Of(string opens, params double[] times)
        {
            var c = Orders(null, times);
            c.Elements.Find(e => e.Id == "rack").Set("transportBy.notBefore", opens);
            var f = Build(ConfigJson.Deserialize(ConfigJson.Serialize(c)), out var clock);
            Check(EndWarnings(f, Said).Count == 0, "nothing before the run");
            clock.AdvanceClock(2000);
            return EndWarnings(f, Said);
        }
        var said = Of("5000", 100, 200, 300);
        Check(said.Count == 1 && said[0].Contains("'atB'") && said[0].Contains("t = 5000") && said[0].Contains("t = 2000") && said[0].Contains("'rack'") && said[0].Contains("transportBy.notBefore"), "it opens later: " + string.Join(" | ", said));
        Check(Of("1000", 100, 200).Count == 0, "it opens in the run");
        Check(Of("now() < 1000 ? 0 : 5000", 100, 1500).Count == 0, "it was served before, and opens again after the end");
        Check(Of("2100", 100, 1990).Count == 1 && Of("0", 100, 1990).Count == 0, "work that has not ended for want of time is something else");
    }

    static void TestDueRefused()
    {
        var c = Example("Constant~25");
        c.Elements.Find(e => e.Id == "station").Set("transportBy.dueTime", "now() + uniform(1, 3)");
        Check(Fails<Exception>(() => Build(c, out _), "a random due time") != null, "refused");
    }

    static void TestPlansAgainstFacts()
    {
        var clock = new SimClock(1);
        var net = Line("A", "B", "C");
        var v = Robot(clock, "V", "A", net); var w = Robot(clock, "W", "C", net);
        // the second task first to V, which is busy, then to W
        var planner = new Ask(s => { var p = new FleetPlan(); foreach (var t in s.Tasks) p.Give(t.Id == "T1" || s.Number <= 2 ? "V" : "W", t.Id); return p; });
        var d = Team(clock, planner, 0, 1000, v, w);
        Schedule(clock, 1, () => d.Request(Move(clock, "A", "B")));
        Schedule(clock, 2, () => d.Request(Move(clock, "B", "C")));
        Schedule(clock, 4, () => d.Request(Move(clock, "B", "C")));
        clock.AdvanceClock(200);
        Check(d.Planning.Changed == 1, $"one task changed its member ({d.Planning.Changed})");

        double Error(SimulationConfig c)
        {
            var f = Build(c, out var k, g => { foreach (var t in g.Teams.Values) t.Planning = new FleetPlanning(new OptimalAssignment(), null, 1e6); });
            k.AdvanceClock(c.MaxSimulationTime);
            return TeamResults(f, c.ResourceTeams[0].Name)["prediction_error_avg"];
        }
        Near(Error(Example("Constant~25")), 0, "fixed times end when expected", 1e-6);
        // the carrier stays with its load in the station: no unloading there
        var stays = Example("Constant~25");
        stays.Elements.RemoveAll(e => e.Id == "inD" || e.Id == "atB");
        stays.Connections.RemoveAll(x => x.SourceId == "inD" || x.TargetId == "atB");
        Connect(stays, "rack", "station");
        stays.Elements.Find(e => e.Id == "rack").Set("transportBy.release", "WhenItemLeaves");
        Near(Error(stays), 0, "a delivery without unloading", 1e-6);
        double random = Error(CarriedShop(3, true));
        Check(random > 0.5 && random < 60, $"random ones do not ({random})");
    }
}
