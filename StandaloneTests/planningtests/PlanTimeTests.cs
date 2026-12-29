using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean;
using SimuLean.Collections;
using SimuLean.Downtime;
using SimuLean.Planning;
using SimuLean.Resources;
using SimuLean.Serialization;

// Plans that take time, and what else a planner may be told: planned stops, batteries, loads that wait for room; the error of
// the times announced.
static partial class Program
{
    static void PlanTimeTests()
    {
        Run("Latency (by hand): a plan takes effect later; asked while the vehicle is busy, it is there when it gets free", TestLatencyByHand);
        Run("Latency: what a member starts by the plan before is not the new plan's; told as in its hands", TestLatencyFrozen);
        Run("Latency: frozen work that did not start stays first of its member", TestLatencyFrozenNotStarted);
        Run("Latency: a task over when the plan takes effect is dropped and counted; the rest of the plan holds", TestLatencyDropped);
        Run("Latency: every task told is told as over once, also when all that is left is frozen", TestLatencyCloses);
        Run("Latency and a period: an urgent request takes a busy member at once, not at the next tick", TestLatencyUrgent);
        Run("Latency: no plan leaves its tick to the batch; a long run ends its work and leaves nothing to happen", TestLatencyRuns);
        Run("Planned stops: a timetable, a periodic stop and a shift are told; a failure is not", TestAbsences);
        Run("A stop in the middle of a sequence: the rest waits for the member or goes to another, and is done", TestStopInSequence);
        Run("Blocked loads: ready with no room where they go; told, not to be given, and asked for when there is room", TestBlockedLoads);
        Run("The error of announced times: drawn once for each work, none by default, and nobody else's numbers change", TestAnnouncementError);
        Run("Work given by the team because the plan came too late: the latency is named, and only then", TestLatencyNamed);
        Run("The settings: latency and error by the team's configuration, in its units, and refused when wrong", TestPlanTimeSettings);
    }

    static void TestLatencyNamed()
    {
        string Told(double latency, double longestWait, double speed = double.NaN)
        {
            var c = Planned(nameof(OptimalAssignment), 4, t => { t.PlanLatency = latency; t.LongestWait = longestWait; if (!double.IsNaN(speed) && t.Id == "amr") t.Speed = speed; });
            using (var f = new SimuLean.Headless.HeadlessModelFactory(new SimClock(4), enableLogging: false))
            {
                f.BuildModel(c);
                f.StartModel();
                f.Clock.AdvanceClock(2000);
                return string.Join(" | ", SimuLean.Results.RunResults.Capture(f).Info.Warnings.Select(w => w.Text).Where(t => t.Contains("by the team itself")));
            }
        }
        foreach (double wait in new[] { 60.0, 40 })
        {
            string late = Told(60, wait);
            Check(late.Contains("planLatency") && late.Contains("60 s") && late.Contains("above 120 s") && !late.Contains("Raise the longest wait if"), $"the plan takes 60 and the work waits {wait}: {late}");
        }
        string shortWait = Told(0, 1);
        Check(shortWait.Contains("Raise the longest wait") && !shortWait.Contains("planLatency"), "no latency: " + shortWait);
        shortWait = Told(0.1, 1);
        Check(shortWait.Contains("Raise the longest wait") && !shortWait.Contains("planLatency"), "a latency that is not why: " + shortWait);
        // more work than the vehicles can do: it waits whatever the plan takes
        string saturated = string.Join(" | ", Told(10, 15, 0.2).Split(new[] { " | " }, StringSplitOptions.None).Where(t => t.Contains("'amr'")));
        Check(saturated.Contains("Raise the longest wait") && !saturated.Contains("planLatency"), "too much work: " + saturated);
        Check(Told(5, 1e6) == "", "a latency the work can wait for: " + Told(5, 1e6));
    }

    static ResourceDispatcher Late(SimClock clock, IFleetPlanner planner, double latency, params TaskExecutor[] members)
    {
        var d = new ResourceDispatcher("Fleet", clock) { Assignment = AssignmentMode.Batch, BatchPeriod = 0, Planning = new FleetPlanning(planner, null, 1000, latency) };
        foreach (var r in members) { r.Start(); d.Add(r); }
        d.Start();
        return d;
    }

    // All the work to the only vehicle, the newest first: what a plan would change if it could.
    static FleetPlan NewestFirst(FleetSnapshot s)
    {
        var plan = new FleetPlan();
        foreach (var t in Enumerable.Reverse(s.Tasks)) plan.Give("V", t.Id);
        return plan;
    }

    static (Ask planner, List<string> given, SimClock clock, ResourceDispatcher team, TaskExecutor v) LateLine(double latency, Func<FleetSnapshot, FleetPlan> plan)
    {
        var clock = new SimClock(1);
        var v = Robot(clock, "V", "A", Line("A", "B", "C", "D"));
        var planner = new Ask(plan);
        return (planner, new List<string>(), clock, Late(clock, planner, latency, v), v);
    }

    static ResourceRequest AskAt((Ask planner, List<string> given, SimClock clock, ResourceDispatcher team, TaskExecutor v) l, double t, string name, string a, string b)
    {
        var r = Move(l.clock, a, b, m => l.given.Add(FormattableString.Invariant($"{name}@{l.clock.GetSimulationTime()}")));
        Schedule(l.clock, t, () => l.team.Request(r));
        return r;
    }

    // Places 10 m apart, 1 m/s, 1 s to load and to unload: a move to the next place takes 12 s.
    static void TestLatencyByHand()
    {
        var l = LateLine(5, NewestFirst);
        AskAt(l, 1, "one", "A", "B"); AskAt(l, 8, "two", "B", "C");
        l.clock.AdvanceClock(300);
        Check(string.Join(",", l.given) == "one@6,two@18", $"the first after the latency, the second at once ({string.Join(",", l.given)})");
        var seen = l.planner.Seen;
        Check(seen.Count == 2 && seen[0].Now == 1 && seen[0].AppliesAt == 6 && seen[1].Now == 8 && seen[1].AppliesAt == 13, $"asked at 1 and at 8 ({string.Join(", ", seen.Select(s => s.Now + "/" + s.AppliesAt))})");
        Check(seen[0].Member("V").FreeAt == 6 && seen[0].Member("V").State == PlanMemberState.Free, "free, and nothing can start before 6");
        Check(seen[1].Member("V").FreeAt == 18 && seen[1].Member("V").FreePlace == "B", "busy until 18, at B");
        l.clock.AdvanceClock(1100);   // past the tick armed for the longest wait of the first
        Check(l.clock.PendingEventCount == 0 && l.team.Planning.ServedOutside == 0, $"nothing left to happen ({l.clock.PendingEventCount}, {l.team.Planning.ServedOutside}, {l.team.Planning.Plans})");
        Check(PlanJson.ReadSnapshot(PlanJson.Write(seen[1])).AppliesAt == 13 && !PlanJson.Write(Sample()).Contains("appliesAt"), "in the message when it is later");
    }

    static void TestLatencyFrozen()
    {
        var l = LateLine(5, s => s.Number == 1 ? new FleetPlan().Give("V", "T1", "T2") : NewestFirst(s));
        AskAt(l, 1, "one", "A", "B"); AskAt(l, 1, "two", "B", "C"); AskAt(l, 16, "three", "C", "D");
        l.clock.AdvanceClock(300);
        // at 16 it is told: free at 18, when it will take "two" (until 30, at C); the plan of 21 cannot put "three" before it
        Check(string.Join(",", l.given) == "one@6,two@18,three@30", string.Join(",", l.given));
        var s16 = l.planner.Seen.Single(s => s.Now == 16);
        Check(s16.Tasks.Single().Id == "T3" && s16.Member("V").InHand.SequenceEqual(new[] { "T1", "T2" }) && s16.Member("V").FreeAt == 30 && s16.Member("V").FreePlace == "C",
            $"told as it will be ({string.Join(" ", s16.Tasks.Select(t => t.Id))}; {string.Join(" ", s16.Member("V").InHand)}; {s16.Member("V").FreeAt} {s16.Member("V").FreePlace})");
    }

    static void TestLatencyFrozenNotStarted()
    {
        var l = LateLine(5, s => s.Number == 1 ? new FleetPlan().Give("V", "T1", "T2") : NewestFirst(s));
        AskAt(l, 1, "one", "A", "B"); AskAt(l, 1, "two", "B", "C"); AskAt(l, 16, "three", "C", "D");
        StopToken stop = null;
        Schedule(l.clock, 17, () => stop = l.v.Stop(new StopRequest(ElementState.STOPPED)));
        Schedule(l.clock, 23, () => l.v.Resume(stop));
        l.clock.AdvanceClock(400);
        Check(string.Join(",", l.given) == "one@6,two@24,three@36", $"stopped from 17 to 23, over the time the plan takes effect, it goes on as it was told ({string.Join(",", l.given)})");
    }

    static void TestLatencyDropped()
    {
        var l = LateLine(5, s => { var p = new FleetPlan(); foreach (var t in s.Tasks) p.Give("V", t.Id); return p; });
        var gone = AskAt(l, 1, "one", "A", "B"); AskAt(l, 1, "two", "B", "C");
        Schedule(l.clock, 3, () => l.team.Cancel(gone));
        l.clock.AdvanceClock(300);
        Check(string.Join(",", l.given) == "two@6", string.Join(",", l.given));
        Check(((FleetPlanning)l.team.Planning).Dropped == 1, $"counted ({((FleetPlanning)l.team.Planning).Dropped})");
    }

    static void TestLatencyCloses()
    {
        foreach (double latency in new[] { 0.0, 5 })
        {
            var clock = new SimClock(1);
            var net = Line("A", "B", "C", "D", "E", "F");
            var planner = new Ask(s => { var p = new FleetPlan(); foreach (var t in s.Tasks) p.Give(t.Pickup == "E" ? "W" : "V", t.Id); return p; });
            var d = Late(clock, planner, latency, Robot(clock, "V", "A", net), Robot(clock, "W", "E", net));
            Schedule(clock, 1, () => { d.Request(Move(clock, "A", "C")); d.Request(Move(clock, "C", "B")); d.Request(Move(clock, "E", "F", null, 5)); });
            Schedule(clock, 200, () => d.Request(Move(clock, "A", "B")));
            Schedule(clock, 300, () => d.Request(Move(clock, "A", "B")));
            clock.AdvanceClock(600);
            var closed = planner.Seen.SelectMany(s => s.Closed).Select(c => c.Id).OrderBy(x => x);
            Check(string.Join(",", closed) == "T1,T2,T3,T4", $"latency {latency}: {string.Join(",", closed)}");
        }
    }

    static void TestLatencyUrgent()
    {
        foreach (double latency in new[] { 0.0, 1 })
        {
            var clock = new SimClock(1);
            var v = Robot(clock, "V", "A", Line("A", "B"));
            var d = new ResourceDispatcher("Fleet", clock) { Assignment = AssignmentMode.Batch, BatchPeriod = 10, Planning = new FleetPlanning(new Ask(NewestFirst), null, 1000, latency) };
            v.Start(); d.Add(v); d.Start();
            double served = double.NaN;
            Schedule(clock, 0, () => d.Request(new ResourceRequest(null, TaskType.Other, (q, got) =>
                got[0].Execute(new TaskSequence(TaskType.Process) { Priority = 1, Preemptable = true }.Work(() => 300, ElementState.PROCESSING))) { Location = "A" }));
            Schedule(clock, 32, () =>
            {
                var urgent = Move(clock, "A", "B", m => served = clock.GetSimulationTime());
                urgent.Priority = 9; urgent.Preempt = PreemptMode.Abort;
                d.Request(urgent);
            });
            clock.AdvanceClock(400);
            Near(served, 32, $"latency {latency}");
        }
    }

    static void TestLatencyRuns()
    {
        var none = LateLine(5, s => FleetPlan.None);
        AskAt(none, 1, "one", "A", "B");
        none.clock.AdvanceClock(300);
        Check(string.Join(",", none.given) == "one@6" && none.team.Planning.NoPlans == 1, $"given by the batch when the answer comes ({string.Join(",", none.given)})");
        foreach (double period in new[] { 0.0, 2 })
        {
            var run = RunGrid(new OptimalAssignment(), 9, 120, (c, d) => { }, period, latency: 4);
            Check(run.Tasks == 120, $"period {period}: all done ({run.Tasks})");
            Check(run.Plans > 20 && run.Plans < 600, $"asked with measure ({run.Plans})");
        }
    }

    static void TestAbsences()
    {
        (AskAhead planner, SimClock clock) With(Func<TaskExecutor, SimClock, DowntimeGenerator> stops)
        {
            var clock = new SimClock(1);
            var v = Robot(clock, "V", "A", Line("A", "B"));
            var planner = new AskAhead(s => new FleetPlan(), PlannerReads.Absences);
            var g = stops(v, clock);
            var d = Team(clock, planner, 0, 1000, v);
            g.Start();
            foreach (double t in new[] { 1.0, 55, 80 }) Schedule(clock, t, () => d.Request(Move(clock, "A", "B")));
            clock.AdvanceClock(90);
            return (planner, clock);
        }
        string Told(AskAhead p) => string.Join(" ", p.Seen.Select(s => FormattableString.Invariant($"{s.Now}:{s.Member("V").AbsentFrom}-{s.Member("V").AbsentUntil}")));
        var table = With((v, c) => new TimetableDowntime(v, new[] { new DowntimeInterval(50, 20, ElementState.SCHEDULED_DOWN), new DowntimeInterval(200, 5, ElementState.SCHEDULED_DOWN) }));
        Check(Told(table.planner).StartsWith("1:50-70") && Told(table.planner).EndsWith("80:200-205"), $"a timetable: {Told(table.planner)}");
        var periodic = With((v, c) => new PeriodicDowntime(v, 100, 10, 60));
        Check(Told(periodic.planner).StartsWith("1:60-70") && Told(periodic.planner).EndsWith("80:160-170"), $"a periodic stop: {Told(periodic.planner)}");
        var failing = With((v, c) => new MtbfMttrDowntime(v, new ConstantRandomProcess(40), new ConstantRandomProcess(5)));
        Check(failing.planner.Seen.All(s => double.IsNaN(s.Member("V").AbsentFrom)), "a failure is not told");
        var s0 = table.planner.Seen[0];
        var back = PlanJson.ReadSnapshot(PlanJson.Write(s0)).Member("V");
        Check(back.AbsentFrom == 50 && back.AbsentUntil == 70, "through the message");
    }

    static void TestStopInSequence()
    {
        foreach (bool other in new[] { false, true })
        {
            var clock = new SimClock(1);
            var net = Line("A", "B", "C", "D");
            var v = Robot(clock, "V", "A", net); var w = Robot(clock, "W", "D", net);
            var planner = new Ask(s =>
            {
                var plan = new FleetPlan();
                foreach (var t in s.Tasks) plan.Give(other && s.Member("V").State == PlanMemberState.Stopped ? "W" : "V", t.Id);
                return plan;
            });
            var d = Team(clock, planner, 0, 1000, v, w);
            var given = new List<string>();
            foreach (var (a, b) in new[] { ("A", "B"), ("B", "C") })
                Schedule(clock, 1, () => d.Request(Move(clock, a, b, m => given.Add(FormattableString.Invariant($"{m.Name}@{clock.GetSimulationTime()}")))));
            new TimetableDowntime(v, new[] { new DowntimeInterval(5, 100, ElementState.OFF_SHIFT, StopMode.AfterCurrent) }).Start();
            clock.AdvanceClock(500);
            string got = string.Join(",", given);
            Check(got == (other ? "V@1,W@5" : "V@1,V@113"), $"it ends its task at 13 and stops for 100, taking no more since 5 ({got})");
        }
    }

    static void TestBlockedLoads()
    {
        var c = Example("Constant~25");
        c.Elements.Find(e => e.Id == "atC").Set("capacity", 1);
        // the first load goes through to a job of 400, the second fills the queue before it, the third has no room
        c.Elements.Find(e => e.Id == "inA").Set("arrivalsTable", new Dictionary<string, List<string>> { ["Time"] = new List<string> { "300" }, ["Name"] = new List<string> { "A" }, ["Q"] = new List<string> { "1" } });
        c.Elements.Add(El("out", "Sink"));
        var hold = El("hold", "MultiServer");
        hold.Set("capacity", 1);
        hold.Set("location", "C");
        hold.Set("delayStrategy", "Constant~400");
        c.Elements.Add(hold);
        Connect(c, "atC", "hold"); Connect(c, "hold", "out");
        c.Elements.Find(e => e.Id == "inD").Set("arrivalsTable", new Dictionary<string, List<string>> { ["Time"] = new List<string> { "100", "101", "102" }, ["Name"] = new List<string> { "D", "D", "D" }, ["Q"] = new List<string> { "1", "1", "1" } });
        var planner = new AskAhead(s => { var p = new FleetPlan(); foreach (var t in s.Tasks) p.Give("V1", t.Id); return p; }, PlannerReads.Announced | PlannerReads.Blocked);
        RunExample(c, planner);
        var told = planner.Seen.SelectMany(s => s.Blocked.Select(t => (s.Now, t))).ToList();
        Check(told.Count > 0 && told.All(x => x.t.From == "station" && double.IsNaN(x.t.ReadyAt)), $"told ({told.Count})");
        string id = told[0].t.Id;
        Check(planner.Seen.SelectMany(s => s.Tasks).Any(t => t.Id == id), "asked for later, with its id");
        Check(planner.Seen.All(s => s.Announced.All(t => s.Blocked.All(b => b.Id != t.Id))), "no longer announced");
        var with = planner.Seen.First(s => s.Blocked.Count > 0);
        Check(PlanCheck.Problem(with, new FleetPlan().Give("V1", id)) != null, "not to be given");
        Check(PlanJson.ReadSnapshot(PlanJson.Write(with)).Blocked.Single().Id == id, "through the message");
    }

    static void TestAnnouncementError()
    {
        double Told(int seed, double error)
        {
            var planner = new AskAhead(s => FleetPlan.None);
            var c = Example("Constant~25", seed);
            Build(c, out var clock, f => f.Teams["carts"].Planning = new FleetPlanning(planner, null, 1000, 0, error));
            clock.AdvanceClock(124);
            var told = planner.Seen.SelectMany(s => s.Announced).Select(t => t.ReadyAt - 100).ToList();
            Check(told.Distinct().Count() == 1, "one error for one work");
            return told[0];
        }
        Check(Told(1, 0) == 25 && Told(7, 0) == 25, "none by default");
        var many = Enumerable.Range(1, 200).Select(s => Told(s, 0.2)).ToList();
        double mean = many.Average(), sd = Math.Sqrt(many.Average(x => (x - mean) * (x - mean)));
        Near(mean, 25, "right on average", 1.5); Near(sd, 5, "off by 20 % of the time to go", 1);
        Check(Told(3, 0.2) == Told(3, 0.2), "the same for a seed");
        IFleetPlanner Looks() => new AskAhead(s => FleetPlan.None);
        string With(double error)
        {
            var c = CarriedShop(3, true);
            foreach (var t in c.ResourceTeams) { t.LongestWait = 1e6; t.AnnouncementError = error; }
            return Results(c, Looks);
        }
        Same(With(0), With(0.5), "the model's own numbers");
    }

    static void TestPlanTimeSettings()
    {
        FleetPlanning Made(Action<ResourceTeamConfig> set)
        {
            var c = CarriedShop(3, false);
            var amr = c.ResourceTeams[0];
            amr.Planner = "OptimalAssignment"; amr.LongestWait = 600; amr.PlanLatency = 6; amr.AnnouncementError = 0.1;
            set(amr);
            c = ConfigJson.Deserialize(ConfigJson.Serialize(c));
            FleetPlanning made = null;
            Build(c, out _, f => made = (FleetPlanning)f.Teams["amr"].Planning);
            return made;
        }
        var p = Made(t => { });
        Check(p.Latency == 6 && p.AnnouncementError == 0.1, "read, through JSON too");
        Check(Fails<ArgumentException>(() => Made(t => t.PlanLatency = -1), "a latency below 0")?.Message.Contains("planLatency") == true, "named");
        Check(Fails<ArgumentException>(() => Made(t => t.AnnouncementError = -1), "an error below 0")?.Message.Contains("announcementError") == true, "named");
    }
}
