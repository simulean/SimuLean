using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using SimuLean;
using SimuLean.Optimization;
using SimuLean.Planning;
using SimuLean.Resources;
using SimuLean.Results;
using SimuLean.Serialization;

// Rounds that a planner makes: what it is told and may answer, what then happens, and how good those of SavingsRounds are
// beside the best there is.
static partial class Program
{
    static void PlannedTests()
    {
        Run("Planned rounds: what a planner is told and answers, written and read", TestRoundMessages);
        Run("Planned rounds: every one that cannot be made is refused, and why", TestRoundsRefused);
        Run("Planned rounds (by hand): the stops in the order it says, a load dropped before the next is picked up", TestPlannedByHand);
        Run("Planned rounds: when each load should be there, and the member free, is what then happens", TestPlannedTimes);
        Run("Planned rounds: a planner that does not read them carries one load at a time, and may not answer with one", TestPlannerWithoutRounds);
        Run("Planned rounds: a longest wait shorter than the work needs does not put an end to them", TestLongestWaitUnderLoad);
        Run("Planned rounds: a longest wait typed in the wrong unit is told, in both units; a few orders given by the team are not", TestLongestWaitTooShortIsSaid);
        Run("A planner that takes one load per trip in a team that carries several says so, with how often", TestOneLoadPerTripIsSaid);
        Run("Planned rounds: one taken away before it loads asks again, every load with its id", TestPlannedTakenAway);
        Run("Planned rounds: with a plan that takes time, without the loads that are gone meanwhile", TestPlannedLater);
        Run("SavingsRounds (by hand): together what saves driving, apart what would be late", TestSavingsByHand);
        Run("SavingsRounds: a member leaves in time for a place to open, not before", TestSavingsInTime);
        Run("Work given outside the plan is told of the time measured, not of the warm-up", TestOutsidePlanAfterWarmUp);
        Run("A plan that takes time: a member that parks meanwhile is told where it will be", TestToldWhereItParks);
        Run("SavingsRounds: near the best there is, for a few loads", TestSavingsNearBest);
        Run("SavingsRounds: with ten loads, changing two or moving a round makes no plan better; many loads in one vehicle in bounded work", TestSavingsSettled);
        Run("SavingsRounds counts the planned stops of its members", TestSavingsCountsStops);
        Run("SavingsRounds in random towns with stops: nothing lost, never overloaded, repeatable, the same through JSON", TestSavingsTowns);
        Run("SavingsRounds beside the team's own rule, on the deliveries of a town: fewer late, and less driving", TestSavingsBesideRule);
        Run("Python: rounds in the package, and the exact example is as good as trying them all", TestRoundsPython);
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    sealed class Tells : IFleetPlanner, IPlannerReads
    {
        private readonly Func<FleetSnapshot, FleetPlan> plan;
        public readonly List<FleetSnapshot> Asked = new List<FleetSnapshot>();
        public Tells(Func<FleetSnapshot, FleetPlan> plan, PlannerReads reads = PlannerReads.Rounds) { this.plan = plan; Reads = reads; }
        public PlannerReads Reads { get; }
        public void StartRun(PlannerRun run) => Asked.Clear();
        public FleetPlan Plan(FleetSnapshot s) { Asked.Add(s); return plan(s); }
    }

    // SavingsRounds asked and answering in JSON.
    sealed class InJson : IFleetPlanner, IPlannerReads
    {
        private readonly SavingsRounds inner = new SavingsRounds();
        public PlannerReads Reads => inner.Reads;
        public void StartRun(PlannerRun run) => inner.StartRun(run);
        public FleetPlan Plan(FleetSnapshot s) => PlanJson.ReadPlan(PlanJson.Write(inner.Plan(PlanJson.ReadSnapshot(PlanJson.Write(s))), s.Number), s.Number);
    }

    // The depot with a planner, asked at every even time.
    static (SimulationConfig config, Action<Trip> plan) Planned(SimulationConfig c, IFleetPlanner planner, double longestWait = 1e6, double latency = 0)
    {
        Vans(c).Assignment = AssignmentMode.Batch;
        Vans(c).BatchPeriod = 2;
        return (c, t => t.Team.Planning = new FleetPlanning(planner, null, longestWait, latency));
    }

    static void TestParksWhereItsWorkEnds()
    {
        var planner = new Tells(s => { var p = new FleetPlan(); foreach (var k in s.Tasks) p.Give("V1", k.Id); return p; });
        var (c, plan) = Planned(Depot(1, RoundRule.None, "P", (0, "A", 1), (0, "C", 1), (30, "B", 1), (150, "A", 1)), planner, latency: 100);
        Vans(c).BatchPeriod = 0; Vans(c).ParkWhenIdle = true;
        foreach (var (near, x) in new[] { ("A", 10), ("C", 40) })
        {
            c.Network.Nodes.Add(NetworkNodeConfig.Of("K" + near, x, 0, 1));
            c.Network.Tracks.Add(NetworkTrackConfig.Of(near, "K" + near, 1, true, SimuLean.Transport.TrackType.TravelPath));
        }
        Vans(c).ParkingNodes = new List<string> { "KA", "KC" };
        Make(c, plan);
        var last = planner.Asked.Last();
        Check(last.Members[0].FreePlace == "B" && last.Members[0].IdlePlace == "KA", $"at {last.Now} free in {last.Members[0].FreePlace}, parks at {last.Members[0].IdlePlace}");
    }

    static PlanStop[] Stops(string text) => text.Split(' ').Select(s => s[0] == '+' ? PlanStop.Pickup(s.Substring(1)) : PlanStop.Drop(s.Substring(1))).ToArray();

    // A question by hand: members (id, place, free at, capacity) and loads (from, to, size, due, not before), on a line of places
    // 10 apart named by their number; a load takes 1 to load and 2 to unload.
    static FleetSnapshot Question((string id, int at, double free, double capacity)[] members, params (int from, int to, double size, double due, double opens)[] loads)
    {
        var s = new FleetSnapshot { Number = 1, Now = 0, AppliesAt = 0 };
        double Line(string a, string b) => 10 * Math.Abs(int.Parse(a) - int.Parse(b));
        s.Classes.Add(new PlanClass("C1", Line, (a, b, _) => Line(a, b)) { Load = 1, Unload = 2 });
        foreach (var m in members)
            s.Members.Add(new PlanMember { Id = m.id, Class = "C1", State = m.free > 0 ? PlanMemberState.Busy : PlanMemberState.Free, FreeAt = m.free, FreePlace = m.at.ToString(), Capacity = m.capacity });
        for (int i = 0; i < loads.Length; i++)
        {
            var (from, to, size, due, opens) = loads[i];
            s.Tasks.Add(new PlanTask
            {
                Id = "T" + (i + 1), Kind = "Transport", Pickup = from.ToString(), Drop = to.ToString(), Size = size, Due = due, NotBefore = opens, Priority = 1,
                Eligible = members.Select(m => m.id).ToList(),
            });
        }
        return s;
    }

    const double None = double.NaN;

    // ── the contract ─────────────────────────────────────────────────────────

    static void TestRoundMessages()
    {
        var s = Question(new[] { ("V", 0, 0.0, 4.0), ("W", 0, 5.0, None) }, (0, 1, 2, 30, None), (0, 2, None, None, 12));
        string text = PlanJson.Write(s);
        var read = PlanJson.ReadSnapshot(text);
        Check(PlanJson.Write(read) == text, "a question written again is the same");
        Check(read.Member("V").Capacity == 4 && double.IsNaN(read.Member("W").Capacity), "the capacity");
        Check(read.Task("T1").Size == 2 && double.IsNaN(read.Task("T2").Size) && read.Task("T2").NotBefore == 12 && double.IsNaN(read.Task("T1").NotBefore), "size and not before");
        Check(!PlanJson.Write(Question(new[] { ("V", 0, 0.0, None) }, (0, 1, None, None, None))).Contains("capacity"), "what is not told is not written");

        var plan = new FleetPlan().Round("V", Stops("+T1 +T4 -T4 -T1")).Give("V", "T9").Give("W", "T2");
        string answer = PlanJson.Write(plan, 1);
        var back = PlanJson.ReadPlan(answer, 1);
        Check(PlanJson.Write(back, 1) == answer, "an answer written again is the same");
        Check(answer.Contains("{\"stops\":[{\"pickup\":\"T1\"},{\"pickup\":\"T4\"},{\"drop\":\"T4\"},{\"drop\":\"T1\"}]},\"T9\""), answer);
        Check(back.TasksOf("V").SequenceEqual(new[] { "T1", "T4", "T9" }) && back.RoundOf("T4") == back.RoundOf("T1") && back.RoundOf("T9") == null && back.Told("V") == "T1 + T4, T9", back.Told("V"));
        void Bad(string entry, string part)
        {
            var e = Fails<FormatException>(() => PlanJson.ReadPlan("{\"type\":\"answer\",\"seq\":1,\"plan\":{\"V\":[" + entry + "]}}", 1), entry);
            Check(e?.Message.Contains(part) == true, $"{entry}: '{e?.Message}' names '{part}'");
        }
        Bad("{\"stops\":[]}", "stops");
        Bad("{\"stops\":\"T1\"}", "stops");
        Bad("{\"stops\":[\"T1\"]}", "stops");
        Bad("{\"stops\":[{\"pickup\":\"T1\",\"drop\":\"T1\"}]}", "stops");
        Bad("{\"stops\":[{\"pickup\":\"T1\"}],\"way\":[]}", "does not read");
        Check(PlanJson.ReadHello("{\"type\":\"hello\",\"version\":0,\"reads\":[\"rounds\"]}").Reads == PlannerReads.Rounds, "it says it reads them");
    }

    static void TestRoundsRefused()
    {
        var s = Question(new[] { ("V", 0, 0.0, 4.0), ("W", 0, 0.0, None) }, (0, 1, 2, None, None), (0, 2, 2, None, None), (0, 3, 2, None, None), (0, 1, None, None, None), (0, 9, 1, None, None));
        s.Task("T5").Eligible.Remove("V");
        s.Announced.Add(new PlanTask { Id = "T6", Pickup = "0", Drop = "1", ReadyAt = 5, Size = 1, Eligible = { "V" } });
        string Problem(string member, string stops) => PlanCheck.Problem(s, new FleetPlan().Round(member, Stops(stops)));
        Check(Problem("V", "+T1 +T2 -T2 -T1") == null, Problem("V", "+T1 +T2 -T2 -T1"));
        Check(Problem("V", "+T1 +T2 -T1 +T3 -T2 -T3") == null, "three, two at a time");
        void Bad(string stops, string part, string member = "V") { string p = Problem(member, stops); Check(p != null && p.Contains(part), $"{stops}: '{p}' names '{part}'"); }
        Bad("+T1 +T2 +T3 -T1 -T2 -T3", "its capacity is 4");
        Bad("+T1 +T2 -T2", "never drops the task 'T1'");
        Bad("-T1 +T1", "before it picks it up");
        Bad("+T1 +T2 -T1 -T1 -T2", "drops the task 'T1' twice");
        Bad("+T1 +T1 -T1", "picks up the task 'T1' twice");
        Bad("+T1 +T4 -T1 -T4", "goes alone");
        Bad("+T1 +T6 -T1 -T6", "not ready");
        Bad("+T1 +T5 -T1 -T5", "may not do");
        Bad("+T1 +T8 -T1 -T8", "'T8'");
        Bad("+T1 +T2 -T1 -T2", "one load per trip", "W");
        Check(PlanCheck.Problem(s, new FleetPlan().Round("V", Stops("+T1 +T2 -T1 -T2")).Through("T1", null, new[] { "0", "1" })) != null, "a way of its own");
        string Of(FleetPlan plan) => PlanCheck.Problem(s, plan);
        Check(Of(new FleetPlan().Round("V", Stops("+T1 +T2 -T1 -T2")).Give("V", "T2"))?.Contains("twice") == true, "a load in a round and alone");
        Check(Of(new FleetPlan().Round("V", Stops("+T1 +T2 -T1 -T2")).Round("V", Stops("+T2 +T3 -T3 -T2")))?.Contains("twice") == true, "a load in two rounds");
        Fails<ArgumentException>(() => new FleetPlan().Round("V", new PlanStop[0]), "a round without stops");
        s = Question(new[] { ("V", 0, 0.0, 4.0) }, (0, 1, 2, None, None), (0, 2, 2, None, None));
        s.Classes[0] = new PlanClass("C1", (a, b) => a == "1" && b == "2" ? double.PositiveInfinity : 1, (a, b, _) => 1);
        Bad("+T1 +T2 -T1 -T2", "no way");
    }

    // ── a planner's rounds, carried out ──────────────────────────────────────

    static void TestPlannedByHand()
    {
        // at 0 it loads both until 2; C first: at C 42, 44; back at A 74, 76
        var (c, plan) = Planned(Depot(5, RoundRule.None, "P", (0, "A", 1), (0, "C", 1)), new Tells(s => s.Tasks.Count < 2 ? new FleetPlan() : new FleetPlan().Round("V1", Stops("+T1 +T2 -T2 -T1"))));
        var t = Make(c, plan);
        Check(t.Delivered == "C@44 A@76", t.Delivered);
        Check(t.Team.RoundsMade.Done == 1 && t.Team.RoundsMade.LoadsAverage == 2 && t.Team.RoundsMade.FillAverage == 0.4 && t.Team.RoundsMade.TimeAverage == 76, "its round is counted");
        Check(t.Team.Planning.ServedOutside == 0 && t.Team.Served == 2, "both by the plan");

        // loads of 3 in 5: two are never together. P at 1 with T1, A 11 and 13, back at P 23, 24 with T2; B 44, 46
        (c, plan) = Planned(Depot(5, RoundRule.None, "P", (0, "A", 3), (0, "B", 3)), new Tells(s => s.Tasks.Count < 2 ? new FleetPlan() : new FleetPlan().Round("V1", Stops("+T1 -T1 +T2 -T2"))));
        t = Make(c, plan);
        Check(t.Delivered == "A@13 B@46", t.Delivered);
        Check(t.Team.RoundsMade.FillAverage == 0.6, "the most on board at once, not all it carried");

        // one of another place on the way: P 1, B 21 (load 22), A 32, 34, C 64, 66
        c = Depot(5, RoundRule.None, "P", (0, "C", 1));
        AddRack(c, "back", "B", new[] { (0.0, "A", 1.0) });
        foreach (string s in Shops) Connect(c, "back", "shop" + s);
        (c, plan) = Planned(c, new Tells(s => s.Tasks.Count < 2 ? new FleetPlan() : new FleetPlan().Round("V1", Stops("+T1 +T2 -T2 -T1"))));
        t = Make(c, plan);
        Check(t.Delivered == "A@34 C@66", t.Delivered);

        // what is left out long goes with the others that wait there: at 10, free, both; loaded 12, A 22, 24, B 34, 36
        (c, plan) = Planned(Depot(5, RoundRule.SamePickUp, "P", (0, "A", 1), (0, "B", 1)), new Tells(s => new FleetPlan()), 10);
        t = Make(c, plan);
        Check(t.Delivered == "A@24 B@36" && t.Team.RoundsMade.Done == 1 && t.Team.Planning.ServedOutside == 2, $"{t.Delivered}, {t.Team.Planning.ServedOutside} outside the plan");
    }

    static void TestPlannedTimes()
    {
        // C opens at 100: there at 44, it waits; A 132, 134. Asked again meanwhile, for a new order, it says when it is free
        var c = Depot(5, RoundRule.None, "P", (1, "A", 1), (1, "C", 1), (50, "B", 1));
        Find(c, "rack").Set("transportBy.notBefore", "shop == 2 ? 100 : 0");
        Vans(c).Members.Add(new ResourceMemberConfig { Name = "V2", HomeNode = "C", LoadTime = 1, UnloadTime = 2 });
        var planner = new Tells(s => s.Task("T2") == null ? new FleetPlan() : new FleetPlan().Round("V1", Stops("+T1 +T2 -T2 -T1")));
        var (config, plan) = Planned(c, planner);
        var t = Make(config, plan);
        Check(t.Delivered.StartsWith("C@102 A@134"), t.Delivered);
        Near(t.Team.Planning.PredictionError, 0, "each when it was expected");
        var second = planner.Asked.First(s => s.Now == 50);
        Near(second.Member("V1").FreeAt, 134, "when it is free");
        Check(second.Member("V1").FreePlace == "A" && second.Member("V1").InHand.SequenceEqual(new[] { "T1", "T2" }), "where, and what it has in hand");
        Check(planner.Asked[0].Member("V1").Capacity == 5 && planner.Asked[0].Task("T1").Size == 1 && planner.Asked[0].Task("T2").NotBefore == 100, "what it is told");
        // one it has delivered is over, though its member goes on; and with a load it goes at half the speed: from 2, loaded 4, A 24, 26, C 86, 88
        var half = Depot(5, RoundRule.None, "P", (1, "A", 1), (1, "C", 1), (50, "B", 1));
        Vans(half).SpeedLoaded = 0.5;
        planner = new Tells(s => s.Task("T2") == null ? new FleetPlan() : new FleetPlan().Round("V1", Stops("+T1 +T2 -T1 -T2")));
        (config, plan) = Planned(half, planner);
        Vans(config).Members.Add(new ResourceMemberConfig { Name = "V2", HomeNode = "C", LoadTime = 1, UnloadTime = 2 });
        t = Make(config, plan);
        Check(t.Delivered.StartsWith("A@26 C@88"), t.Delivered);
        Near(t.Team.Planning.PredictionError, 0, "at the speed with a load");
        second = planner.Asked.First(s => s.Now == 50);
        Check(second.Member("V1").InHand.SequenceEqual(new[] { "T2" }) && second.Member("V1").FreeAt == 88 && second.Closed.Single().Id == "T1" && second.Closed[0].How == "done", "what is delivered is over");
        // alone, too: a trip that waits for its place to open ends when it was expected
        (config, plan) = Planned(c, new Tells(s => s.Task("T2") != null ? new FleetPlan().Give("V1", "T2") : new FleetPlan()));
        t = Make(config, plan);
        Check(t.Delivered.StartsWith("C@102"), t.Delivered);
        Near(t.Team.Planning.PredictionError, 0, "a trip alone too");
    }

    // Three vans for the orders of a town and a short longest wait: what the planner had to leave goes in rounds too, or each
    // trip with one order would make more of them wait too long, and the team would never catch up.
    static void TestLongestWaitUnderLoad()
    {
        for (int seed = 1; seed <= 3; seed++)
        {
            (double loads, int late, int outside, bool said) Of(double longestWait)
            {
                var c = Deliveries(seed);
                var v = Vans(c);
                v.Members.RemoveAt(3);
                v.Assignment = AssignmentMode.Batch; v.Planner = "SavingsRounds"; v.LongestWait = longestWait;
                var t = Make(c);
                Check(t.Team.Lateness.Done == 160, $"seed {seed}: all delivered");
                return (t.Team.RoundsMade.LoadsAverage, t.Team.Lateness.Late, t.Team.Planning.ServedOutside,
                        t.Clock.Context.ModelWarnings.Count(w => w.Contains("not by the plan of its planner")) == 1);
            }
            var calm = Of(1e6);
            var hasty = Of(1800);
            Check(!calm.said && Of(60).said, $"seed {seed}: said when the team gives most by itself");
            Check(hasty.outside > 20 && hasty.loads > 0.9 * calm.loads && calm.late < 8, $"seed {seed}: {hasty} for {calm}");
        }
    }

    static ModelWarning Outside(Trip t) => t.Clock.Context.CountedWarnings.SingleOrDefault(w => w.Text.Contains("not by the plan of its planner"));

    static void TestLongestWaitTooShortIsSaid()
    {
        Trip Of(double seconds)
        {
            // twelve orders at once in a model in minutes; the team's times are in seconds
            var c = Depot(2, RoundRule.None, "P", Enumerable.Range(0, 12).Select(i => (0.0, Shops[i % 3], 1.0)).ToArray());
            c.TimeUnitSeconds = 60;
            var v = Vans(c);
            v.Units = ResourceUnits.Physical; v.Assignment = AssignmentMode.Batch; v.Planner = "SavingsRounds"; v.LongestWait = seconds;
            return Make(c);
        }
        var hasty = Of(60);
        var said = Outside(hasty);
        Check(said != null && said.Text.Contains("60 s = 1 min") && said.Times == hasty.Team.Planning.ServedOutside && said.Times < 20, $"{said?.Text} ({said?.Times} of {hasty.Team.Planning.ServedOutside})");
        var meant = Of(3600);
        Check(Outside(meant) == null && meant.Team.Planning.ServedOutside == 0, "an hour, as it was meant: nothing");
        // orders that could not wait, now and then: what the longest wait is for
        for (int seed = 1; seed <= 3; seed++)
        {
            var c = Deliveries(seed);
            Vans(c).Assignment = AssignmentMode.Batch; Vans(c).Planner = "SavingsRounds"; Vans(c).LongestWait = 2400;
            var t = Make(c);
            int few = t.Team.Planning.ServedOutside;
            Check(few > 0 && few <= 16 && Outside(t) == null, $"seed {seed}: {few} of 160 {Outside(t)?.Text}");
        }
    }

    static void TestOneLoadPerTripIsSaid()
    {
        ModelWarning Said(double capacity, string planner, double size = 1, double every = 0)
        {
            var c = Depot(capacity, RoundRule.None, "P", Enumerable.Range(0, 6).Select(i => (every * i, Shops[i % 3], size)).ToArray());
            var v = Vans(c);
            v.Assignment = AssignmentMode.Batch; v.Planner = planner; v.LongestWait = 1e6;
            return Make(c).Clock.Context.CountedWarnings.SingleOrDefault(w => w.Text.Contains("one load per trip"));
        }
        var one = Said(4, "OptimalAssignment");
        Check(one != null && one.Text.Contains("'OptimalAssignment'") && one.Text.Contains("capacity (4)") && one.Times == 4, $"six orders at once: the first is given before the rest are there, the last has none beside it ({one?.Text}, {one?.Times})");
        Check(Said(4, "SavingsRounds") == null, "a planner that makes rounds: nothing");
        Check(Said(0, "OptimalAssignment") == null, "a team without a capacity: nothing");
        Check(Said(4, "OptimalAssignment", size: 3) == null, "loads of which two do not fit: nothing");
        Check(Said(4, "OptimalAssignment", every: 200) == null, "orders that never wait together: nothing");

        StudyCheck Checked(string planners)
        {
            var c = Depot(4, RoundRule.None, "P", (0, "A", 1), (0, "B", 1));
            var v = Vans(c);
            v.Assignment = AssignmentMode.Batch; v.Planner = "SavingsRounds"; v.LongestWait = 1e6;
            return new Study(c) { Threads = 1 }.Factor("team:vans.planner", planners.Split('|')).Check();
        }
        var compared = Checked("SavingsRounds|OptimalAssignment");
        Check(compared.Ok && compared.Info.Count(i => i.Contains("one load per trip")) == 1 && !compared.Warnings.Any(w => w.Contains("one load per trip")),
              "planners compared on purpose: a note: " + string.Join(" | ", compared.Info.Concat(compared.Warnings)));
        Check(!Checked("SavingsRounds").Info.Any(i => i.Contains("one load per trip")), "and none for one that makes rounds");
    }

    // by the plan until 1100, by the team itself after the warm-up: what is measured is the team's, however much came before
    static void TestOutsidePlanAfterWarmUp()
    {
        var orders = new List<(double, string, double)>();
        for (int i = 0; i < 60; i++) orders.Add((1 + 30 * i, "A", 1));
        foreach (bool stops in new[] { true, false })
        {
            var planner = new Tells(s => s.Tasks.Count == 0 || (stops && s.Now > 1100) ? new FleetPlan() : new FleetPlan().Give("V1", s.Tasks[0].Id));
            var (c, plan) = Planned(Depot(1, RoundRule.None, "P", orders.ToArray()), planner, 5);
            c.WarmupTime = 1100;
            var t = Make(c, plan);
            bool said = t.Clock.Context.ModelWarnings.Any(w => w.Contains("not by the plan of its planner"));
            Check(said == stops && (t.Team.Planning.ServedOutside >= 20) == stops, $"{stops}: {said}, {t.Team.Planning.ServedOutside}");
        }
    }

    static void TestSavingsInTime()
    {
        SimulationConfig With(SimulationConfig c, string opens, bool early = false, double latency = 0, double period = 0)
        {
            Find(c, "rack").Set("transportBy.notBefore", opens);
            var v = Vans(c);
            v.Assignment = AssignmentMode.Batch; v.Planner = "SavingsRounds"; v.LongestWait = 5000; v.PlanLatency = latency; v.BatchPeriod = period;
            v.PlannerParameters = new List<PropertySettings> { new PropertySettings { Name = "GoEarly", Value = early ? 1 : 0 } };
            return c;
        }
        // C opens at 500 and A sends for an order at 100: the van waits at C, or does the other first and leaves at 459 (1 to load, 40 to go)
        SimulationConfig Two() => Depot(1, RoundRule.None, "P", (0, "C", 1), (100, "A", 1));
        Says(With(Two(), "item.shop == 2 ? 500 : 0", early: true), "C@502 A@555", "at once");
        Says(With(Two(), "item.shop == 2 ? 500 : 0"), "A@113 C@502", "in time");
        Says(With(Two(), "item.shop == 2 ? 500 : 0", period: 60), "A@133 C@502", "also between two times of its period");
        Says(With(Two(), "item.shop == 2 ? 500 : 0", latency: 7), "A@120 C@502", "with plans that take time");
        // together with one that A takes now: apart when C would hold the van up for longer than another trip takes
        SimulationConfig Both() => Depot(2, RoundRule.None, "P", (1, "A", 1), (1, "C", 1), (100, "A", 1));   // seen together, at 2
        Says(With(Both(), "item.shop == 2 ? 500 : 0", period: 2), "A@15 A@123 C@502", "the van is free meanwhile");
        Says(With(Both(), "item.shop == 2 ? 60 : 0", period: 2), "A@16 C@62 A@153", "a short wait on the way is worth it");

        // the load that holds the round up stays in it when a trip of its own would be late: back from 9 at 183, and at 4 at 224
        var held = Question(new[] { ("V1", 0, 0.0, 2.0) }, (0, 9, 1, None, None), (0, 4, 1, 161, 151));
        var kept = new SavingsRounds().Plan(held);
        Check(kept.TasksOf("V1").Count == 0 && Math.Abs(kept.AskAgainAt - 109) < 1e-6, $"both later: {kept.Told("V1")}, asked again at {kept.AskAgainAt}");
        held.Tasks[1].Due = None;
        Check(new SavingsRounds().Plan(held).Told("V1") == "T1", "apart when nothing is late");
        // another member that can be there in time takes it
        held = Question(new[] { ("V1", 0, 0.0, 2.0), ("V2", 9, 0.0, 2.0) }, (0, 9, 1, None, None), (0, 4, 1, 161, 151));
        Check(new SavingsRounds().Plan(held).TasksOf("V1").Concat(new SavingsRounds().Plan(held).TasksOf("V2")).Single() == "T1", "or another member's");

        // when it could not be there in time, it goes at once: a plan that takes effect too late…
        SimulationConfig One() => Depot(1, RoundRule.None, "P", (0, "C", 1));
        Says(With(One(), "120", latency: 60), "C@122", "no time for another plan");
        Says(With(One(), "165", latency: 60), "C@167", "with time for it");
        Says(With(One(), "530", latency: 7, period: 60), "C@532", "a plan takes effect when it is due, also between two times of the period");
        // … a planned stop (it goes on until its task ends)
        SimulationConfig Stops(string opens)
        {
            var c = With(One(), opens);
            var stop = new DowntimeConfig("break", "Periodic", "vans");
            stop.Settings.PeriodicFirst = 100; stop.Settings.PeriodicPeriod = 1000; stop.Settings.PeriodicDuration = 300;
            stop.Settings.Mode = StopMode.AfterCurrent;
            c.Downtimes.Add(stop);
            return c;
        }
        Says(Stops("200"), "C@202", "before its stop");
        Says(Stops("600"), "C@602", "after it");
        // … or the drive to the parking it would go to meanwhile
        SimulationConfig Parks(string opens)
        {
            var c = With(Depot(1, RoundRule.None, "P", (0, "A", 1), (1, "C", 1)), opens);
            Vans(c).ParkingNodes = new List<string> { "C" };
            Vans(c).ParkWhenIdle = true;
            return c;
        }
        Says(Parks("item.shop == 2 ? 100 : 0"), "A@13 C@102", "too far for it");
        Says(Parks("item.shop == 2 ? 500 : 0"), "A@13 C@502", "from its parking");

        // more loads than it looks at: those that can go now first
        var many = new List<(double, string, double)>();
        for (int i = 0; i < 45; i++) many.Add((0, "C", 1));
        many.Add((0, "A", 1));
        var full = Make(With(Depot(1, RoundRule.None, "P", many.ToArray()), "item.shop == 2 ? 1000 : 0"));
        Check(full.Delivered.StartsWith("A@13 C@1002"), full.Delivered.Substring(0, 40));

        // the first drop holds the round up: the other goes alone meanwhile
        var first = Depot(2, RoundRule.None, "P", (1, "B", 1), (1, "C", 1));
        Says(With(first, "item.shop == 1 ? 200 : 0", period: 2), "C@45 B@202", "the early one later");
    }

    // Counted from when its first plan takes effect: it delivers at A at 13 and drives on to its parking, C: past B at 23, there at 43.
    // Asked again at 15.
    static void TestToldWhereItParks()
    {
        foreach (var (latency, place, at) in new[] { (5.0, "B", 23.0), (10, "C", 43), (60, "C", 75) })
        {
            var planner = new Tells(s => s.Tasks.Count == 0 ? new FleetPlan() : new FleetPlan().Give("V1", s.Tasks[0].Id));
            var (c, plan) = Planned(Depot(1, RoundRule.None, "P", (0, "A", 1), (15 + latency, "B", 1)), planner, latency: latency);
            Vans(c).BatchPeriod = 0;
            Vans(c).ParkingNodes = new List<string> { "C" };
            Vans(c).ParkWhenIdle = true;
            Make(c, plan);
            var asked = planner.Asked.Last(s => s.Tasks.Count > 0);
            var m = asked.Members[0];
            Check(m.FreePlace == place && Math.Abs(m.FreeAt - latency - at) < 1e-9 && m.IdlePlace == "C", $"{latency}: at {m.FreePlace} at {m.FreeAt}, asked at {asked.Now}");
        }
    }

    static void TestPlannerWithoutRounds()
    {
        var orders = new[] { (1.0, "A", 1.0), (1.0, "B", 1.0) };
        var blind = new Tells(s => s.Tasks.Count == 0 ? new FleetPlan() : new FleetPlan().Give("V1", s.Tasks[0].Id), PlannerReads.None);
        var (c, plan) = Planned(Depot(5, RoundRule.SamePickUp, "P", orders), blind);
        var t = Make(c, plan);
        Check(t.Delivered == "A@15 B@49" && t.Team.RoundsMade.LoadsAverage == 1, t.Delivered);
        Check(double.IsNaN(blind.Asked[0].Members[0].Capacity) && double.IsNaN(blind.Asked[0].Tasks[0].Size), "it is not told of them");
        (c, plan) = Planned(Depot(5, RoundRule.None, "P", orders), new Tells(s => new FleetPlan().Round("V1", Stops("+T1 +T2 -T1 -T2")), PlannerReads.None));
        Check(Fails<PlannerException>(() => Make(c, plan), "a round it was not told it may make")?.Message.Contains("one load per trip") == true, "said");
        // in a team without a capacity neither
        (c, plan) = Planned(Depot(0, RoundRule.None, "P", orders), new Tells(s => new FleetPlan().Round("V1", Stops("+T1 +T2 -T1 -T2"))));
        Check(Fails<PlannerException>(() => Make(c, plan), "a team without a capacity")?.Message.Contains("no capacity") == true, "said");
    }

    static void TestPlannedTakenAway()
    {
        // as with the team's own rule: on its way from C to P for both, taken at 5 by an urgent order of the rack at C
        var c = Depot(5, RoundRule.None, "C", (1, "A", 1), (1, "B", 1));
        AddRack(c, "urgent", "C", new[] { (5.0, "B", 1.0) });
        foreach (string s in Shops) Connect(c, "urgent", "shop" + s);
        Find(c, "urgent").Set("transportBy.priority", "5");
        Find(c, "urgent").Set("transportBy.preemption", "Restart");
        var planner = new Tells(s => s.Task("T1") == null || s.Members[0].State != PlanMemberState.Free ? new FleetPlan() : new FleetPlan().Round("V1", Stops("+T1 +T2 -T1 -T2")));
        var (config, plan) = Planned(c, planner);
        var t = Make(config, plan);
        Check(t.Delivered == "B@65 A@100 B@112", t.Delivered);
        Check(t.Team.RoundsMade.Done == 2 && t.Team.Served == 5, $"the two asked twice ({t.Team.Served})");
        Check(planner.Asked.Last(s => s.Tasks.Count > 0).Tasks.Select(x => x.Id).OrderBy(x => x).SequenceEqual(new[] { "T1", "T2" }), "with the ids they had");
    }

    static void TestPlannedLater()
    {
        // the plan of 2 takes effect at 12: loads until 14, A 24, 26, B 36, 38. What comes meanwhile is planned after it, at 12
        // for 22; and what comes at 29, for 40, when the second round will have begun
        var orders = new[] { (1.0, "A", 1.0), (1.0, "B", 1.0), (5.0, "C", 1.0), (5.0, "A", 1.0), (29.0, "B", 1.0) };
        FleetPlan All(FleetSnapshot s)
        {
            var plan = new FleetPlan();
            if (s.Tasks.Count > 0) plan.Round("V1", s.Tasks.Select(x => PlanStop.Pickup(x.Id)).Concat(s.Tasks.Select(x => PlanStop.Drop(x.Id))));
            return plan;
        }
        var planner = new Tells(All);
        var (c, plan) = Planned(Depot(5, RoundRule.None, "P", orders), planner, 1e6, 10);
        var t = Make(c, plan);
        // from B back at P 58, two loads 60, C 100, 102, A 132, 134; P 144, 145, B 165, 167
        Check(t.Delivered == "A@26 B@38 C@102 A@134 B@167", t.Delivered);
        PlanMember second = planner.Asked[1].Members[0], third = planner.Asked[2].Members[0];
        Check(second.InHand.SequenceEqual(new[] { "T1", "T2" }) && second.FreeAt == 38 && second.FreePlace == "B" && planner.Asked[1].Tasks.Count == 2, $"the first round is in its hands ({second.FreeAt})");
        Check(third.InHand.SequenceEqual(new[] { "T2", "T3", "T4" }) && planner.Asked[2].Closed.Single().Id == "T1" && third.FreeAt == 134 && third.FreePlace == "A" && planner.Asked[2].Tasks.Single().Id == "T5", $"the second, still to begin, counts as in them ({third.FreeAt})");
        Near(t.Team.Planning.PredictionError, 0, "when it was expected");

        // one withdrawn before its round begins: the other still goes
        (c, plan) = Planned(Depot(5, RoundRule.None, "P", orders), new Tells(All), 1e6, 10);
        ResourceRequest gone = null;
        t = Make(c, x =>
        {
            plan(x);
            x.Clock.Schedule(() => { gone = x.Team.Requests.Ordered(null).Select(e => (ResourceRequest)e.Value).First(r => r.Destination.Name == "shopA"); x.Team.Cancel(gone); }, 6);
        });
        Check(gone != null && t.Delivered.StartsWith("B@35 "), t.Delivered);   // from 12: one load 13, B 33, 35
        Check(((FleetPlanning)t.Team.Planning).Dropped == 1, $"what was gone is counted ({((FleetPlanning)t.Team.Planning).Dropped})");
    }

    // ── SavingsRounds ────────────────────────────────────────────────────────

    // Which member the plan gives what, as text.
    static string Told(FleetPlan plan) => string.Join("; ", plan.Members.Select(m => m + ": " + plan.Told(m)));

    // What a plan costs by the measure of SavingsRounds, worked out by itself.
    static double Cost(FleetSnapshot s, FleetPlan plan, double late = 10, double wait = 0.1)
    {
        double cost = 0;
        foreach (string id in plan.Members)
        {
            var m = s.Member(id);
            double time = m.FreeAt;
            int at = int.Parse(m.FreePlace);
            void Stop(string task, bool pickup)
            {
                var t = s.Task(task);
                int to = int.Parse(pickup ? t.Pickup : t.Drop);
                cost += 10 * Math.Abs(to - at);
                time += 10 * Math.Abs(to - at);
                at = to;
                if (pickup) { time += 1; return; }
                if (time < t.NotBefore) time = t.NotBefore;
                time += 2;
                cost += wait * (time - s.Now) + (time > t.Due ? late * (time - t.Due) : 0);
            }
            foreach (string task in plan.TasksOf(id))
                if (plan.RoundOf(task) is PlanRound r) { if (r.Tasks[0] == task) foreach (var stop in r.Stops) Stop(stop.Task, stop.IsPickup); }
                else { Stop(task, true); Stop(task, false); }
        }
        return cost;
    }

    // The least cost there is, by trying every order of the stops over every member.
    static double Best(FleetSnapshot s)
    {
        double best = double.PositiveInfinity;
        int n = s.Tasks.Count;
        var state = new int[n];   // 0 waits, 1 on board, 2 delivered
        void Go(int member, int at, double time, double on, double cost, int left)
        {
            if (cost >= best) return;
            if (left == 0) { best = cost; return; }
            for (int i = 0; i < n; i++)
            {
                var t = s.Tasks[i];
                if (state[i] == 2 || (state[i] == 0 && on + t.Size > s.Members[member].Capacity)) continue;
                bool pickup = state[i] == 0;
                int to = int.Parse(pickup ? t.Pickup : t.Drop);
                double drive = 10 * Math.Abs(to - at), then = time + drive, more = drive;
                if (pickup) then += 1;
                else
                {
                    if (then < t.NotBefore) then = t.NotBefore;
                    then += 2;
                    more += 0.1 * then + (then > t.Due ? 10 * (then - t.Due) : 0);
                }
                state[i]++;
                Go(member, to, then, on + (pickup ? t.Size : -t.Size), cost + more, pickup ? left : left - 1);
                state[i]--;
            }
            if (on == 0 && member + 1 < s.Members.Count) Go(member + 1, int.Parse(s.Members[member + 1].FreePlace), s.Members[member + 1].FreeAt, 0, cost, left);
        }
        Go(0, int.Parse(s.Members[0].FreePlace), s.Members[0].FreeAt, 0, 0, n);
        return best;
    }

    static void TestSavingsByHand()
    {
        FleetPlan Plan(FleetSnapshot s) { var p = new SavingsRounds { GoEarly = true }.Plan(s); Check(PlanCheck.Problem(s, p) == null, PlanCheck.Problem(s, p) ?? ""); return p; }
        var one = new[] { ("V", 0, 0.0, 10.0) };
        // two shops one way and one the other: never the three in turn
        var p = Plan(Question(one, (5, 7, 1, None, None), (5, 8, 1, None, None), (5, 4, 1, None, None)));
        Check(p.RoundOf("T1") != null && p.RoundOf("T1").Stops.Last().Task == "T2", Told(p));
        // what does not fit together goes apart
        p = Plan(Question(one, (0, 7, 6, None, None), (0, 8, 6, None, None)));
        Check(p.RoundOf("T1") == null && p.TasksOf("V").Count == 2, Told(p));
        // the far one is due: first, though it is a longer way
        var due = Question(one, (0, 2, 1, None, None), (1, 5, 1, 53, None), (0, 1, 1, None, None));
        p = new SavingsRounds { LateWeight = 100 }.Plan(due);
        var ends = EndsOf(due, p);
        Check(ends["T2"] <= 53, $"{Told(p)}: {ends["T2"]}");
        // two members: each its side
        p = Plan(Question(new[] { ("V", 5, 0.0, 10.0), ("W", 5, 0.0, 10.0) }, (5, 9, 1, None, None), (5, 1, 1, None, None), (5, 8, 1, None, None), (5, 2, 1, None, None)));
        Check(p.Members.Count == 2 && p.RoundOf("T1") == p.RoundOf("T3") && p.RoundOf("T2") == p.RoundOf("T4") && p.RoundOf("T1") != p.RoundOf("T2"), Told(p));
        // one that cannot share goes alone; nobody known to be free: no plan
        p = Plan(Question(one, (0, 7, None, None, None), (0, 8, 1, None, None)));
        Check(p.RoundOf("T1") == null && p.RoundOf("T2") == null && p.TasksOf("V").Count == 2, Told(p));
        Check(new SavingsRounds { GoEarly = true }.Plan(Question(new[] { ("V", 0, None, 10.0) }, (0, 7, 1, None, None))).Status == PlanStatus.NoPlan, "nobody known to be free");
    }

    static Dictionary<string, double> EndsOf(FleetSnapshot s, FleetPlan plan)
    {
        var ends = new Dictionary<string, double>();
        double at = 0;
        string place = "0";
        foreach (string task in plan.TasksOf("V"))
        {
            var stops = plan.RoundOf(task) is PlanRound r ? r.Tasks[0] == task ? r.Stops : Array.Empty<PlanStop>() : new[] { PlanStop.Pickup(task), PlanStop.Drop(task) };
            foreach (var stop in stops)
            {
                string to = stop.IsPickup ? s.Task(stop.Task).Pickup : s.Task(stop.Task).Drop;
                at += s.Classes[0].EmptyTime(place, to) + (stop.IsPickup ? 1 : 2);
                place = to;
                if (!stop.IsPickup) ends[stop.Task] = at;
            }
        }
        return ends;
    }

    static FleetSnapshot RandomQuestion(Random random, int loads, int members, bool oneDepot)
    {
        var who = Enumerable.Range(1, members).Select(i => ("V" + i, random.Next(12), random.Next(3) == 0 ? 10.0 * random.Next(6) : 0.0, 3.0 + random.Next(4))).ToArray();
        return Question(who, Enumerable.Range(0, loads).Select(i =>
            (oneDepot ? 5 : random.Next(12), random.Next(12), 1.0 + random.Next(3), random.Next(2) == 0 ? 40.0 + random.Next(150) : None, random.Next(4) == 0 ? 20.0 + random.Next(100) : None)).ToArray());
    }

    static void TestSavingsNearBest()
    {
        double worst = 0, sum = 0;
        int exact = 0;
        const int questions = 120;
        for (int seed = 1; seed <= questions; seed++)
        {
            var random = new Random(seed);
            var s = RandomQuestion(random, 3 + seed % 3, 1 + seed % 2, seed % 2 == 0);
            var plan = new SavingsRounds { GoEarly = true }.Plan(s);
            Check(PlanCheck.Problem(s, plan) == null && plan.Members.Sum(m => plan.TasksOf(m).Count) == s.Tasks.Count, $"seed {seed}: valid, and all of them");
            double cost = Cost(s, plan), best = Best(s), gap = cost / best - 1;
            Near(plan.Objective, cost, $"seed {seed}: it costs what it says", 1e-6);
            Check(gap > -1e-9, $"seed {seed}: never better than the best");
            worst = Math.Max(worst, gap);
            sum += gap;
            if (gap < 1e-6) exact++;
        }
        Console.WriteLine($"  the best in {exact} of {questions}; {100 * sum / questions:0.0} % above it on average, {100 * worst:0} % at most");
        Check(sum / questions < 0.01, "near the best on average");
        Check(exact > 0.9 * questions, "the best nearly always");
    }

    static void TestSavingsSettled()
    {
        for (int seed = 1; seed <= 40; seed++)
        {
            var s = RandomQuestion(new Random(seed), 10, 1 + seed % 3, seed % 2 == 0);
            var plan = new SavingsRounds { GoEarly = true }.Plan(s);
            var trips = s.Members.SelectMany(m => plan.TasksOf(m.Id).Where(t => plan.RoundOf(t) == null || plan.RoundOf(t).Tasks[0] == t)
                .Select(t => (m.Id, stops: (plan.RoundOf(t)?.Stops ?? new[] { PlanStop.Pickup(t), PlanStop.Drop(t) }).ToArray()))).ToList();
            double least = Cost(s, plan) * (1 - 1e-9);
            void Try(IEnumerable<(string member, PlanStop[] stops)> other, string what)
            {
                var p = new FleetPlan();
                foreach (var (m, stops) in other) if (stops.Length == 2) p.Give(m, stops[0].Task); else p.Round(m, stops);
                if (PlanCheck.Problem(s, p) == null && Cost(s, p) < least) Check(false, $"seed {seed}: {what}: {Cost(s, p):0.0} for {least:0.0}");
            }
            for (int i = 1; i <= 10; i++)
                for (int j = i + 1; j <= 10; j++)
                {
                    string a = "T" + i, b = "T" + j;
                    PlanStop Other(PlanStop x) { string t = x.Task == a ? b : x.Task == b ? a : x.Task; return x.IsPickup ? PlanStop.Pickup(t) : PlanStop.Drop(t); }
                    Try(trips.Select(t => (t.Id, t.stops.Select(Other).ToArray())), $"{a} and {b} changed");
                }
            for (int k = 0; k < trips.Count; k++)
                foreach (var m in s.Members)
                    for (int at = 0; at < trips.Count; at++)
                    {
                        var moved = new List<(string, PlanStop[])>(trips.Select(t => (t.Id, t.stops)));
                        moved.RemoveAt(k);
                        moved.Insert(at, (m.Id, trips[k].stops));
                        Try(moved, $"trip {k} to {m.Id}");
                    }
            Check(true, "settled");
        }
        var many = RandomQuestion(new Random(1), 100, 1, true);
        many.Members[0].Capacity = 1000;
        var w = Stopwatch.StartNew();
        var full = new SavingsRounds { MostLoads = 100, GoEarly = true }.Plan(many);
        Console.WriteLine($"  100 loads in one vehicle: {w.Elapsed.TotalSeconds:0.0} s");
        Check(PlanCheck.Problem(many, full) == null && full.TasksOf("V1").Count == 100, "a hundred loads in one vehicle");
    }

    // Two vehicles at 0, the first off from 60 to 1060: a load to 40 and one from there to 10, both due at 100.
    static void TestSavingsCountsStops()
    {
        FleetSnapshot Two(bool finishesFirst, double from, double until)
        {
            var s = Question(new[] { ("V1", 0, 0.0, 1.0), ("V2", 0, 0.0, 1.0) }, (0, 4, 1, 100, None), (4, 1, 1, 100, None));
            s.Members[0].AbsentFrom = from; s.Members[0].AbsentUntil = until; s.Members[0].FinishesFirst = finishesFirst;
            return s;
        }
        string Of(FleetSnapshot s, string v) => string.Join(",", new SavingsRounds().Plan(s).TasksOf(v).OrderBy(x => x));
        Check(Of(Two(false, 60, 1060), "V2") != "", "its work stands from 60 on: the other takes some of it");
        var plan = new SavingsRounds().Plan(Two(false, 60, 1060));
        // V1 the first load by 43, or V2 both by 76: nothing late
        Check(plan.Objective < 200, $"nothing late: {plan.Objective}");
        Check(Of(Two(true, 60, 1060), "V1") != "", "a round begun before is finished: V1 may do either");
        // busy until 70: what stops when it ends its task stops from then on, as long; what stands is behind by as much
        foreach (bool finishes in new[] { true, false })
        {
            var s = Question(new[] { ("V1", 4, 70.0, 1.0) }, (4, 1, 1, None, None));
            s.Members[0].AbsentFrom = 60; s.Members[0].AbsentUntil = 160; s.Members[0].FinishesFirst = finishes;
            Near(new SavingsRounds { WaitWeight = 1 }.Plan(s).Objective, 30 + 70 + 100 + 1 + 30 + 2, "free at 70 and a stop of 100");
        }
        // a wait for an opening runs while it is stopped
        var closed = Question(new[] { ("V1", 0, 0.0, 1.0) }, (0, 1, 1, None, 100));
        closed.Members[0].AbsentFrom = 50; closed.Members[0].AbsentUntil = 80;
        Near(new SavingsRounds { WaitWeight = 1, GoEarly = true }.Plan(closed).Objective, 10 + 100 + 2, "a stop inside a wait takes no time");
        var told = PlanJson.ReadSnapshot(PlanJson.Write(Two(true, 60, 1060)));
        Check(told.Member("V1").FinishesFirst && !told.Member("V2").FinishesFirst, "through the message");
        // in a run
        var c = Depot(1, RoundRule.None, "P", (0, "C", 1));
        AddRack(c, "atC", "C", new[] { (0.0, "A", 1.0) });
        foreach (string s in Shops) Connect(c, "atC", "shop" + s);
        foreach (var e in c.Elements) if (e.Type == "Queue" && e.Has("transportBy.team")) e.Set("transportBy.dueTime", "100");
        Vans(c).Members.Add(Second("P"));
        Vans(c).Assignment = AssignmentMode.Batch; Vans(c).Planner = nameof(SavingsRounds); Vans(c).LongestWait = 5000;
        var t = Make(c, x => new SimuLean.Downtime.TimetableDowntime(x.Team.Members[0], new[] { new SimuLean.Downtime.DowntimeInterval(60, 1000, ElementState.SCHEDULED_DOWN) }).Start());
        Check(t.Team.Lateness.Late == 0, "both on time, one of them off from 60: " + t.Delivered);
    }

    static void TestSavingsTowns()
    {
        for (int seed = 1; seed <= 12; seed++)
        {
            Trip Of(Func<IFleetPlanner> planner)
            {
                var c = RandomTown(seed, RoundRule.None);
                Vans(c).Assignment = AssignmentMode.Batch;
                Vans(c).BatchPeriod = seed % 3 == 0 ? 0 : 15;
                if (seed % 2 == 1) { Vans(c).ParkWhenIdle = true; Vans(c).ParkingNodes = new List<string> { "n2", "n6", "n7" }; }   // where nothing else is
                return RunTown(c, seed, t => t.Team.Planning = new FleetPlanning(planner(), null, 1500, seed % 4 == 0 ? 10 : 0));
            }
            var one = Of(() => new SavingsRounds());
            Check(Of(() => new SavingsRounds()).Delivered == one.Delivered, $"seed {seed}: the same twice");
            Check(Of(() => new InJson()).Delivered == one.Delivered, $"seed {seed}: the same through JSON");
            CheckTown(one, seed);
        }
    }

    // One warehouse in the middle of 10 x 10 km and fifteen shops; four vans at 36 km/h that carry 8 boxes; an order of 1 to 3
    // boxes every 3 min for eight hours, due 2 h after it comes.
    static SimulationConfig Deliveries(int seed)
    {
        var random = new Random(seed);
        var c = new SimulationConfig { UseFixedSeed = true, Seed = seed, MaxSimulationTime = 80000, Network = new NetworkConfig() };
        c.Network.Nodes.Add(NetworkNodeConfig.Of("W", 5000, 0, 5000));
        var s = El("orders", "Source");
        s.Set("mode", "Schedule");
        var table = new Dictionary<string, List<string>>();
        foreach (string k in new[] { "Time", "Name", "Q", "shop", "size" }) table[k] = new List<string>();
        double at = 0;
        for (int i = 0; i < 160; i++)
        {
            at += -180 * Math.Log(1 - random.NextDouble());
            table["Time"].Add(at.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)); table["Name"].Add("order"); table["Q"].Add("1");
            table["shop"].Add(random.Next(15).ToString()); table["size"].Add((1 + random.Next(3)).ToString());
        }
        s.Set("arrivalsTable", table);
        c.Elements.Add(s);
        var q = El("warehouse", "Queue");
        q.Set("capacity", 1000); q.Set("location", "W");
        q.Set("outputStrategy.strategyType", "Expression"); q.Set("outputStrategy.routingExpression", "item.shop");
        q.Set("transportBy.team", "vans"); q.Set("transportBy.loadSize", "size"); q.Set("transportBy.dueTime", "now() + 7200");
        c.Elements.Add(q);
        Connect(c, "orders", "warehouse");
        for (int i = 0; i < 15; i++)
        {
            c.Network.Nodes.Add(NetworkNodeConfig.Of("S" + i, 10000 * random.NextDouble(), 0, 10000 * random.NextDouble()));
            var e = El("shop" + i, "Queue");
            e.Set("capacity", 1000); e.Set("location", "S" + i);
            c.Elements.Add(e);
            Connect(c, "warehouse", "shop" + i);
        }
        var team = new ResourceTeamConfig { Id = "vans", Name = "vans", Travel = TravelKind.Straight, Speed = 10, Capacity = 8 };
        for (int i = 1; i <= 4; i++) team.Members.Add(new ResourceMemberConfig { Name = "Van " + i, HomeNode = "W", LoadTime = 60, UnloadTime = 180 });
        c.ResourceTeams.Add(team);
        return c;
    }

    static void TestSavingsBesideRule()
    {
        const int seeds = 10;
        (double late, double tardy, double km, double loads, double ends) Of(string name, Action<ResourceTeamConfig> with)
        {
            double late = 0, tardy = 0, km = 0, loads = 0, ends = 0;
            for (int seed = 1; seed <= seeds; seed++)
            {
                var c = Deliveries(seed);
                with(Vans(c));
                double end = 0;
                var t = Make(c, x => { foreach (var m in x.Team.Members) ((TaskExecutor)m).TaskFinished += (_, _) => end = x.Clock.GetSimulationTime(); });
                Check(t.Team.Lateness.Done == 160, $"{name}, seed {seed}: all delivered ({t.Team.Lateness.Done})");
                late += 100.0 * t.Team.Lateness.Late / 160 / seeds;
                tardy += t.Team.Lateness.TardinessAverage / 60 / seeds;
                km += t.Team.Members.Sum(m => ((TaskExecutor)m).DistanceTravelled) / 1000 / seeds;
                loads += t.Team.RoundsMade.LoadsAverage / seeds;
                ends += end / 3600 / seeds;
            }
            Console.WriteLine($"  {name,-34} late {late,5:0.0} %   {tardy,6:0.0} min late on average   {km,6:0} km   {loads:0.0} orders per round   the last at {ends:0.0} h");
            return (late, tardy, km, loads, ends);
        }
        var alone = Of("one order per trip", t => { });
        var rule = Of("the rule (SamePickUp)", t => t.Rounds = RoundRule.SamePickUp);
        Of("the rule, by due time", t => { t.Rounds = RoundRule.SamePickUp; t.RequestOrder = "|dueTime"; });
        Of("the rule, waiting 20 min to fill", t => { t.Rounds = RoundRule.SamePickUp; t.FillWait = 1200; });
        void Plan(ResourceTeamConfig t, double period) { t.Assignment = AssignmentMode.Batch; t.BatchPeriod = period; t.Planner = "SavingsRounds"; t.LongestWait = 20000; }
        var planned = Of("SavingsRounds, asked at every change", t => Plan(t, 0));
        Of("SavingsRounds, every 5 min", t => Plan(t, 300));
        Check(rule.late < alone.late && planned.late <= rule.late && planned.km < rule.km, "each better than the one before");
    }

    // ── Python ───────────────────────────────────────────────────────────────

    static void TestRoundsPython()
    {
        string python = null;
        foreach (string name in new[] { "python", "python3" })
            try
            {
                using var p = Process.Start(new ProcessStartInfo(name, "-c \"import sys, scipy; print(sys.executable)\"") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false });
                string path = p.StandardOutput.ReadToEnd().Trim();
                if (p.WaitForExit(20000) && p.ExitCode == 0 && File.Exists(path)) { python = path; break; }
            }
            catch (System.ComponentModel.Win32Exception) { }
        if (python == null) { Console.WriteLine("  skipped: no Python 3 with SciPy on this machine"); return; }
        string root = AppContext.BaseDirectory;
        while (root != null && !File.Exists(Path.Combine(root, "Tools", "Planner", "simulean_planner.py"))) root = Path.GetDirectoryName(root);
        var program = new PlannerProgram { Name = "milp_rounds", Executable = python, Arguments = new List<string> { Path.Combine(root, "Tools", "Planner", "examples", "milp_rounds.py") }, StartSeconds = 60, AnswerSeconds = 120 };
        var trial = PlannerRegistry.Try(program);
        Check(trial.Problem == null && trial.Plan.Members.Sum(m => trial.Plan.TasksOf(m).Count) == 3, $"tried by itself, it plans all of the example ({trial.Problem})");
        var planner = new ExternalPlanner(program);
        planner.StartRun(new PlannerRun { });
        try
        {
            Check(planner.Reads == PlannerReads.Rounds, "it reads the rounds");
            FleetPlan last = null;
            for (int seed = 1; seed <= 8; seed++)
            {
                var s = RandomQuestion(new Random(seed), 3 + seed % 2, 1 + seed % 2, seed % 2 == 0);
                s.Last = last;   // the last plan, with its rounds, is read too
                var plan = planner.Plan(s);
                string problem = PlanCheck.Problem(s, plan);
                Check(problem == null, $"seed {seed}: {problem}");
                double best = Best(s);
                Near(Cost(s, plan), best, $"seed {seed}: the best there is", 1e-3 * best);
                Near(plan.Objective, best, $"seed {seed}: its value", 1e-3 * best);
                Check(plan.Status == PlanStatus.Optimal, $"seed {seed}: proved");
                last = plan;
            }
        }
        finally { planner.EndRun(); }

        // one that goes alone is planned as such, one without a way to its place is not
        planner.StartRun(new PlannerRun { });
        try
        {
            var s = Question(new[] { ("V", 0, 0.0, 3.0) }, (0, 5, 1, None, None), (0, 6, None, None, None), (0, 7, 1, None, None), (0, 99, 1, None, None));
            double Line(string a, string b) => b == "99" ? double.PositiveInfinity : 10 * Math.Abs(int.Parse(a) - int.Parse(b));
            s.Classes[0] = new PlanClass("C1", Line, (a, b, _) => Line(a, b)) { Load = 1, Unload = 2 };
            var plan = planner.Plan(s);
            Check(PlanCheck.Problem(s, plan) == null && plan.RoundOf("T1") != null && plan.RoundOf("T1") == plan.RoundOf("T3") && plan.RoundOf("T2") == null
                  && plan.TasksOf("V").Count == 3, $"alone, and cut off: {plan.Told("V")}");
        }
        finally { planner.EndRun(); }
    }
}
