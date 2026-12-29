using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimuLean;
using SimuLean.Headless;
using SimuLean.Planning;
using SimuLean.Resources;
using SimuLean.Serialization;
using SimuLean.Transport;

// The ways a planner chooses for the moves of its team.
static partial class Program
{
    static void WayTests()
    {
        Run("Ways: broken, forbidden, repeating and misplaced ones are refused, and any without traffic", TestWaysRefused);
        Run("Ways: written and read", TestWaysJson);
        Run("Ways (by hand): empty and loaded, each for its move; the expected end counts them", TestWaysByHand);
        Run("Ways: one that does not go where the move goes is not taken, and is counted", TestWayNotTaken);
        Run("Ways: a member that goes ahead of its work takes its way", TestWayAhead);
        Run("Ways: one through a closed crossing gives way to the way round it", TestWayGivesWay);
        Run("Ways in a terminal: the shortest, said, give the same run as not said", TestShortestWays);
        Run("Ways (by hand): two corridors, shared out, end before the shortest", TestTwoCorridors);
        Run("Changing a way: what is wrong with one is said; written and read", TestChangesRefused);
        Run("Changing a way (by hand): from the next node on; one that waits, at once", TestChangeByHand);
        Run("Changing a way: kept as it was while the first step cannot be made; forgotten off the new one", TestChangeKept);
        Run("Changing a way: with a plan that takes time, from where the vehicle is when it takes effect", TestChangeLate);
        Run("Changing a way: one through a closed crossing is not taken while it is closed", TestChangeThroughClosed);
        Run("Changing a way: one that cannot be taken hides no deadlock of the way the vehicle has", TestFailedChangeKeepsTheStep);
        Run("Changing a way: with a plan that takes time, never the way of a later trip", TestChangeOfAnotherTrip);
        Run("Changing a way: another one before the first was taken; each is counted, the same one once", TestChangedAgain);
        Run("Ways: with a plan that takes time, a vehicle that goes ahead keeps its way when the work is ready", TestAheadWayWithLatency);
        Run("Python: the example that looks for quiet ways shares two corridors out, and waits less on a floor full of vehicles", TestQuietWays);
        Run("Python: a planner that chooses ways gives the same run as in this one", TestWaysPython);
    }

    // S to E over X1 (10 + 10), over X2 (15 + 15), or back from E to S; P beside S.
    static TransportNetwork Corridors()
    {
        var net = new TransportNetwork();
        foreach (var (id, x, z) in new[] { ("P", -10, 0), ("S", 0, 0), ("X1", 10, 0), ("X2", 10, 10), ("E", 20, 0) }) net.AddNode(id, x, 0, z);
        foreach (var (a, b, l) in new[] { ("P", "S", 10), ("S", "X1", 10), ("X1", "E", 10), ("S", "X2", 15), ("X2", "E", 15) }) net.AddTrack(a, b, l, true, TrackType.TravelPath);
        net.AddTrack("P", "E", 100, false, TrackType.TravelPath);
        return net;
    }

    static TaskExecutor Driver(SimClock clock, string name, string home, TransportNetwork net, TrafficControl traffic, bool reroute = false)
    {
        var v = Robot(clock, name, home, net);
        v.TravelModel = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic) { Reroute = reroute };
        traffic.AddMember(v);
        return v;
    }

    static FleetSnapshot WaySample()
    {
        var clock = new SimClock(1);
        var net = Corridors();
        var traffic = new TrafficControl(net);
        FleetSnapshot seen = null;
        var team = Team(clock, new SeesTraffic(s => { seen ??= s; return new FleetPlan(); }), 0, 1e6, Driver(clock, "V", "P", net, traffic));
        Schedule(clock, 0, () => { team.Request(Move(clock, "S", "E")); team.Request(Move(clock, "E", "S")); });
        clock.AdvanceClock(1);
        return seen;
    }

    static void TestWaysRefused()
    {
        var s = WaySample();
        string first = s.Tasks[0].Id, second = s.Tasks[1].Id;
        string Problem(FleetPlan plan) => PlanCheck.Problem(s, plan);
        FleetPlan One(string[] empty, string[] loaded) => new FleetPlan().Give("V", first).Through(first, empty, loaded);
        void Bad(FleetPlan plan, string part) { string p = Problem(plan); Check(p != null && p.Contains(part), $"'{p}' names '{part}'"); }
        Check(Problem(One(new[] { "P", "S" }, new[] { "S", "X2", "E" })) == null, $"both ways ({Problem(One(new[] { "P", "S" }, new[] { "S", "X2", "E" }))})");
        Check(Problem(One(null, new[] { "S", "X2", "E" })) == null && Problem(One(new[] { "P", "S" }, null)) == null, "one of them");
        Bad(One(new[] { "P", "X1", "S" }, null), "no track from 'P' to 'X1'");
        Bad(One(null, new[] { "S", "P", "E", "X1", "S", "X2", "E" }), "twice");
        Bad(One(null, new[] { "S", "nowhere", "E" }), "'nowhere'");
        Bad(One(new[] { "E", "X1", "S" }, null), "starts at 'E'");
        Bad(One(null, new[] { "S", "X1" }), "ends at 'X1'");
        Bad(One(null, new string[0]), "without nodes");
        Bad(new FleetPlan().Give("V", second).Through(second, new[] { "P", "E" }, new[] { "E", "P", "S" }), "no track from 'E' to 'P'");   // one way only
        Bad(new FleetPlan().Give("V", second).Through(first, new[] { "P", "S" }), "gives to nobody");
        Check(Problem(new FleetPlan().Give("V", first, second).Through(second, new[] { "E" })) == null, "the way to a later task starts where the one before leaves it: not known yet");
        Bad(new FleetPlan().Give("V", first, second).Through(second, new[] { "E", "X1" }), "ends at 'X1'");
        s.Tasks[0].Work = 5;
        Bad(One(null, new[] { "S", "X1", "E" }), "not a transport");
        s.Traffic = null;
        Bad(One(new[] { "P", "S" }, null), "not told of the traffic");
    }

    static void TestWaysJson()
    {
        var plan = new FleetPlan { Status = PlanStatus.Feasible }.Give("V", "T1").Wait("V", "T2", 40).Give("W", "T3")
            .Through("T1", new[] { "A", "B" }, new[] { "B", "C" }).Through("T2", null, new[] { "B", "D" });
        string text = PlanJson.Write(plan, 3);
        var read = PlanJson.ReadPlan(text, 3);
        string W(IReadOnlyList<string> w) => w == null ? "-" : string.Join(",", w);
        Check(PlanJson.Write(read, 3) == text, "written again: the same text");
        Check(W(read.EmptyWay("T1")) == "A,B" && W(read.LoadedWay("T1")) == "B,C" && W(read.EmptyWay("T2")) == "-" && W(read.LoadedWay("T2")) == "B,D"
              && read.WaitUntil("T2") == 40 && W(read.EmptyWay("T3")) == "-" && W(read.LoadedWay("T3")) == "-", text);
        var e = Fails<FormatException>(() => PlanJson.ReadPlan("{\"type\":\"answer\",\"seq\":1,\"plan\":{\"V\":[{\"task\":\"T1\",\"loadedWay\":\"A\"}]}}", 1), "a way that is no list");
        if (e != null) Check(e.Message.Contains("loadedWay"), e.Message);
    }

    // One vehicle, one planner; what happens to it and its planning.
    static (TaskExecutor v, FleetPlanning planning, TrafficControl traffic, List<FleetSnapshot> asked) Ways(string home, Func<FleetSnapshot, FleetPlan> plan, double horizon,
        Action<SimClock, ResourceDispatcher, TrafficControl> then, PlannerReads reads = PlannerReads.Traffic, bool reroute = false, string otherAt = null)
    {
        var clock = new SimClock(1);
        var net = Corridors();
        var traffic = new TrafficControl(net);
        var asked = new List<FleetSnapshot>();
        var v = Driver(clock, "V", home, net, traffic, reroute);
        var members = new List<TaskExecutor> { v };
        if (otherAt != null) members.Add(Driver(clock, "W", otherAt, net, traffic));   // free: the planner is asked while V works
        var team = Team(clock, new SeesTraffic(s => { asked.Add(s); return plan(s); }, reads), 0, 1e6, members.ToArray());
        then(clock, team, traffic);
        clock.AdvanceClock(horizon);
        return (v, (FleetPlanning)team.Planning, traffic, asked);
    }

    static FleetPlan AllToV(FleetSnapshot s, Func<PlanTask, string[]> empty, Func<PlanTask, string[]> loaded)
    {
        var plan = new FleetPlan();
        if (s.Tasks.Count == 0 || s.Member("V").State != PlanMemberState.Free) return plan;
        var t = s.Tasks[0];
        return plan.Give("V", t.Id).Through(t.Id, empty(t), loaded(t));
    }

    static void TestWaysByHand()
    {
        // P → S 10, S → X2 → E 30, then E → X2 → S 30 empty and S → X1 → E 20: with 1 to load and 1 to unload, 42 and 52
        var ends = new List<double>();
        var (v, planning, _, asked) = Ways("P", s => AllToV(s, t => s.Member("V").FreePlace == "P" ? new[] { "P", "S" } : new[] { "E", "X2", "S" }, t => s.Now == 0 ? new[] { "S", "X2", "E" } : null), 200,
            (clock, team, _) =>
            {
                team.Members[0].TaskFinished += (_, _) => ends.Add(clock.GetSimulationTime());
                Schedule(clock, 0, () => team.Request(Move(clock, "S", "E")));
                Schedule(clock, 1, () => team.Request(Move(clock, "S", "E")));
            }, otherAt: "P");
        Check(string.Join(" ", ends) == "42 94", $"10 + 1 + 30 + 1, then 30 + 1 + 20 + 1 ({string.Join(" ", ends)})");
        Near(v.DistanceEmpty, 40, "10 + 30 empty");
        Near(v.DistanceLoaded, 50, "30 + 20 with the load");
        Check(planning.WaysTaken == 3 && planning.WaysNotTaken == 0, $"three ways taken ({planning.WaysTaken}, {planning.WaysNotTaken})");
        Near(planning.PredictionError, 0, "both ended when their ways said");
        var busy = asked.FirstOrDefault(s => s.Now == 1);
        Check(busy != null && Math.Abs(busy.Member("V").FreeAt - 42) < 1e-9, $"while it drives, it is expected free by its ways ({busy?.Member("V").FreeAt})");
    }

    static void TestWayNotTaken()
    {
        // it says that it starts at X1 and starts at S
        var (v, planning, _, _) = Ways("P", s => AllToV(s, t => new[] { "P", "S", "X1" }, t => null), 100, (clock, team, _) => Schedule(clock, 0, () =>
        {
            var r = Move(clock, "S", "E");
            r.Location = "X1";
            team.Request(r);
        }));
        Check(v.Location == "E" && v.TasksDone == 1 && planning.WaysTaken == 0 && planning.WaysNotTaken == 1, $"the shortest instead ({v.Location}, {planning.WaysTaken}, {planning.WaysNotTaken})");
        Near(v.DistanceEmpty, 10, "to S");
    }

    static void TestWayAhead()
    {
        // told at 0 of work at E ready at 100: it goes there by the longer way, and waits
        object work = new object();
        var (v, planning, _, _) = Ways("S", s =>
        {
            var t = s.Announced.Concat(s.Tasks).FirstOrDefault();
            return t == null || s.Member("V").State != PlanMemberState.Free ? new FleetPlan()
                 : new FleetPlan().Wait("V", t.Id, 500).Through(t.Id, s.Member("V").FreePlace == "S" ? new[] { "S", "X2", "E" } : null);
        }, 60, (clock, team, _) => Schedule(clock, 0, () =>
        {
            var r = Move(clock, "E", "S");
            team.Announce(new AnnouncedWork(r, () => 100 - clock.GetSimulationTime()));
        }), PlannerReads.Traffic | PlannerReads.Announced);
        Check(v.Location == "E" && v.KeptFor != null, $"there ahead of its work ({v.Location})");
        Near(v.DistanceEmpty, 30, "by the way it was told");
    }

    static void TestWayGivesWay()
    {
        var (v, planning, _, _) = Ways("S", s => AllToV(s, t => null, t => new[] { "S", "X2", "E" }), 200, (clock, team, traffic) =>
        {
            var x2 = traffic.DeclareCrossing("X2");
            Schedule(clock, 0, () => { traffic.Close(x2, new Barrier()); team.Request(Move(clock, "S", "E")); });
        }, reroute: true);
        Check(v.Location == "E" && v.TasksDone == 1 && v.Reroutes == 1, $"round the closed crossing ({v.Location}, {v.Reroutes})");
        Near(v.DistanceLoaded, 20, "over X1");
        Check(planning.WaysTaken == 1, "it set out on its way");
    }

    static void TestShortestWays()
    {
        const double horizon = 2 * 3600;
        FleetPlanning planning = null;
        string With(bool said)
        {
            HeadlessModelFactory f = null;
            string run = Results(Terminal(horizon), () => new SeesTraffic(s =>
            {
                var plan = new OptimalAssignment().Plan(s);
                if (!said) return plan;
                var team = f.Teams.Values.Single(d => d.Name == "AGV");
                planning = (FleetPlanning)team.Planning;
                IReadOnlyList<string> Shortest(string from, string to) => from == null || to == null || from == to ? null : team.Members[0].TravelModel.Plan(team.Members[0], from, to).Route;
                foreach (string m in plan.Members)
                    foreach (string id in plan.TasksOf(m))
                    {
                        var t = s.Task(id);
                        plan.Through(id, Shortest(s.Member(m).FreePlace, t.Pickup), Shortest(t.Pickup, t.Drop));
                    }
                return plan;
            }), team: "AGV", built: g => f = g);
            return run;
        }
        string alone = null, told = null;
        System.Threading.Tasks.Parallel.Invoke(() => alone = With(false), () => told = With(true));
        Same(alone, told, "the same run");
        Console.WriteLine($"    {planning.WaysTaken} ways taken, {planning.WaysNotTaken} not");
        Check(planning.WaysTaken > 50, $"{planning.WaysTaken} ways taken");
    }

    // Four vehicles at S carry to E at once, one at a time on a track. All over X1 (10 + 10): they enter at 1, 11, 21 and 31, the last
    // is there at 51. Shared out over X2 (15 + 15) too: over X1 at 1, 11 and 21, the last there at 41, and over X2 at 31.
    static void TestTwoCorridors()
    {
        double Last(bool shared)
        {
            var clock = new SimClock(1);
            var net = Corridors();
            var traffic = new TrafficControl(net);
            var cars = Enumerable.Range(0, 4).Select(i => Driver(clock, "V" + i, "S", net, traffic)).ToArray();
            double last = 0;
            foreach (var v in cars) v.TaskFinished += (_, _) => last = clock.GetSimulationTime();
            var team = Team(clock, new SeesTraffic(s =>
            {
                var plan = new FleetPlan();
                for (int i = 0; i < s.Tasks.Count; i++)
                {
                    plan.Give("V" + i, s.Tasks[i].Id);
                    if (shared) plan.Through(s.Tasks[i].Id, null, i == 3 ? new[] { "S", "X2", "E" } : new[] { "S", "X1", "E" });
                }
                return plan;
            }), 0, 1e6, cars);
            Schedule(clock, 0, () => { for (int i = 0; i < 4; i++) team.Request(Move(clock, "S", "E")); });
            clock.AdvanceClock(500);
            Check(cars.All(v => v.TasksDone == 1), "all there");
            return last;
        }
        Near(Last(false), 52, "all by the shortest");
        Near(Last(true), 42, "shared out");
    }

    // V sets out from P to E at 0 (10 to S, 10 + 10 over X1); at 5 a second task is asked for, W is free, and the planner is asked.
    static (TaskExecutor v, FleetPlanning planning, List<FleetSnapshot> asked, double end) Changing(Func<FleetSnapshot, FleetPlan> plan, double[] asks, string home = "P",
        Action<SimClock, TransportNetwork, TrafficControl> with = null, double latency = 0, bool reroute = false)
    {
        var asked = new List<FleetSnapshot>();
        var r = Changing(new SeesTraffic(s => { asked.Add(s); return plan(s); }), asks, home, with, latency, reroute);
        return (r.v, r.planning, asked, r.end);
    }

    static (TaskExecutor v, FleetPlanning planning, double end) Changing(IFleetPlanner planner, double[] asks, string home = "P",
        Action<SimClock, TransportNetwork, TrafficControl> with = null, double latency = 0, bool reroute = false)
    {
        var clock = new SimClock(1);
        var net = Corridors();
        net.AddNode("apart", 0, 0, 50);
        var traffic = new TrafficControl(net);
        with?.Invoke(clock, net, traffic);
        TaskExecutor v = Driver(clock, "V", home, net, traffic, reroute), w = Driver(clock, "W", "apart", net, traffic);
        var team = Team(clock, planner, 0, 1e6, v, w);
        if (latency > 0) { team.Planning = new FleetPlanning(planner, null, 1e6, latency); team.Start(); }
        double end = double.NaN;
        v.TaskFinished += (_, _) => { if (double.IsNaN(end)) end = clock.GetSimulationTime(); };
        Schedule(clock, 0, () => v.Execute(new TaskSequence(TaskType.Transport).Travel("E")));
        foreach (double t in asks) Schedule(clock, t, () => team.Request(Move(clock, "S", "E")));   // left out: W cannot get there
        try { clock.AdvanceClock(200); }
        finally { (planner as IRunEnd)?.EndRun(); }
        return (v, (FleetPlanning)team.Planning, end);
    }

    static void TestChangesRefused()
    {
        FleetSnapshot s = null;
        Changing(x => { s ??= x; return new FleetPlan(); }, new[] { 5.0 });
        void Bad(string part, string member, params string[] way) { string p = PlanCheck.Problem(s, new FleetPlan().Reroute(member, way)); Check(p != null && p.Contains(part), $"'{p}' names '{part}'"); }
        Check(PlanCheck.Problem(s, new FleetPlan().Reroute("V", new[] { "S", "X2", "E" })) == null, "from the next node");
        Bad("starts at 'P'", "V", "P", "S", "X2", "E");
        Bad("ends at 'X2'", "V", "S", "X2");
        Bad("no track from 'S' to 'E'", "V", "S", "E");
        Bad("twice", "V", "S", "X2", "S", "X1", "E");
        Bad("not on the move", "W", "apart");
        Bad("not a member", "V9", "S", "E");
        var plan = new FleetPlan().Give("W").Reroute("V", new[] { "S", "X2", "E" });
        string text = PlanJson.Write(plan, 1);
        Check(PlanJson.Write(PlanJson.ReadPlan(text, 1), 1) == text && text.Contains("\"ways\""), text);
        var e = Fails<FormatException>(() => PlanJson.ReadPlan("{\"type\":\"answer\",\"seq\":1,\"plan\":{},\"ways\":{\"V\":\"S\"}}", 1), "a way that is no list");
        if (e != null) Check(e.Message.Contains("'V'"), e.Message);
        s.Traffic = null;
        Bad("not told of the traffic", "V", "S", "X2", "E");
    }

    static void TestChangeByHand()
    {
        FleetPlan Over2(FleetSnapshot s) => s.Now == 5 ? new FleetPlan().Reroute("V", new[] { "S", "X2", "E" }) : new FleetPlan();
        var (v, planning, asked, end) = Changing(Over2, new[] { 5.0, 12 });
        Near(end, 40, "10 to S, then 15 + 15");
        Near(v.DistanceEmpty, 40, "what it drove");
        Check(planning.WaysTaken == 1 && planning.WaysNotTaken == 0, $"taken ({planning.WaysTaken}, {planning.WaysNotTaken})");
        var later = asked.Single(s => s.Now == 12);
        Check(string.Join(",", later.Traffic.Vehicle("V").Way) == "X2,E" && later.Member("V").FreeAt == 40, $"told as it is: its way, and free at {later.Member("V").FreeAt}");

        // a vehicle set out from S to X1 just before: V waits at S for the track until 10
        void Before(SimClock clock, TransportNetwork net, TrafficControl traffic)
        {
            var other = Driver(clock, "other", "S", net, traffic);
            other.Start();
            Schedule(clock, 0, () => other.Execute(new TaskSequence(TaskType.Transport).Travel("X1")));
        }
        var waits = Changing(Over2, new[] { 5.0 }, "S", Before);
        Check(waits.asked[0].Traffic.Vehicle("V").State == PlanVehicleState.Waiting, "it waits at S");
        Near(waits.end, 35, "at 5 it goes, 15 + 15");
        var stays = Changing(s => new FleetPlan(), new[] { 5.0 }, "S", Before);
        Near(stays.end, 30, "else it waits until 10, 10 + 10");
        var same = Changing(s => s.Now == 5 ? new FleetPlan().Reroute("V", new[] { "S", "X1", "E" }) : new FleetPlan(), new[] { 5.0 });
        Check(same.end == 30 && same.planning.WaysTaken + same.planning.WaysNotTaken == 0, $"the way it has: nothing changes ({same.end})");
    }

    static void TestChangeKept()
    {
        // another vehicle is on S - X2 from 9 to 24: at S, at 10, V cannot go that way, and goes on over X1
        void Busy(SimClock clock, TransportNetwork net, TrafficControl traffic)
        {
            var other = Driver(clock, "other", "S", net, traffic);
            other.Start();
            Schedule(clock, 9, () => other.Execute(new TaskSequence(TaskType.Transport).Travel("X2")));
        }
        var (v, planning, _, end) = Changing(s => s.Now == 5 ? new FleetPlan().Reroute("V", new[] { "S", "X2", "E" }) : new FleetPlan(), new[] { 5.0 }, with: Busy);
        Near(end, 30, "its own way, without a wait");
        Near(v.DistanceEmpty, 30, "and its distance");
        Check(planning.WaysTaken == 0 && planning.WaysNotTaken == 1, $"at X1 it is off it ({planning.WaysTaken}, {planning.WaysNotTaken})");
    }

    static void TestChangeLate()
    {
        FleetPlan Over2(FleetSnapshot s) => s.Now == 5 ? new FleetPlan().Reroute("V", new[] { "S", "X2", "E" }) : new FleetPlan();
        var before = Changing(Over2, new[] { 5.0 }, latency: 4);
        Check(before.end == 40 && before.planning.WaysTaken == 1, $"in force at 9, before S ({before.end})");
        var after = Changing(Over2, new[] { 5.0 }, latency: 8);
        Check(after.end == 30 && after.planning.WaysNotTaken == 1, $"in force at 13, past S: not taken ({after.end}, {after.planning.WaysNotTaken})");
    }

    static void TestChangeThroughClosed()
    {
        void Closed(SimClock clock, TransportNetwork net, TrafficControl traffic)
        {
            var x2 = traffic.DeclareCrossing("X2");
            Schedule(clock, 1, () => traffic.Close(x2, new Barrier()));
        }
        var (v, planning, _, end) = Changing(s => s.Now == 5 ? new FleetPlan().Reroute("V", new[] { "S", "X2", "E" }) : new FleetPlan(), new[] { 5.0 }, with: Closed, reroute: true);
        Check(v.Location == "E" && end == 30 && v.Reroutes == 0, $"over X1, the way it had ({v.Location}, {end}, {v.Reroutes})");
        Check(planning.WaysTaken == 0 && planning.WaysNotTaken == 1, $"not taken ({planning.WaysTaken}, {planning.WaysNotTaken})");
    }

    // W waits at A for B, past the crossing C; X works on B and then goes B - C - A - F. D, on the way W is told to take, is full.
    static void TestFailedChangeKeepsTheStep()
    {
        foreach (bool change in new[] { false, true })
        {
            var clock = new SimClock(1);
            var net = new TransportNetwork();
            foreach (var (id, x, z) in new[] { ("A", 0, 0), ("C", 10, 0), ("B", 20, 0), ("E", 30, 0), ("D", 15, 20), ("F", -10, 0), ("apart", 0, 50) }) net.AddNode(id, x, 0, z);
            foreach (var (a, b) in new[] { ("A", "C"), ("C", "B"), ("B", "E"), ("A", "F") }) net.AddTrack(a, b, 10, true, TrackType.TravelPath);
            foreach (var (a, b) in new[] { ("A", "D"), ("D", "E") }) net.AddTrack(a, b, 30, true, TrackType.TravelPath);
            var traffic = new TrafficControl(net, 1, 1);
            traffic.DeclareCrossing("C");
            TaskExecutor w = Driver(clock, "W", "A", net, traffic), free = Driver(clock, "free", "apart", net, traffic), xx = Driver(clock, "X", "B", net, traffic), full = Driver(clock, "full", "D", net, traffic);
            var team = Team(clock, new SeesTraffic(s => change && s.Now == 5 ? new FleetPlan().Reroute("W", new[] { "A", "D", "E" }) : new FleetPlan()), 0, 1e6, w, free);
            xx.Start(); full.Start(); traffic.Reset();
            Schedule(clock, 0, () => { xx.Execute(new TaskSequence(TaskType.Transport).Process(() => 10).Travel("F")); full.Execute(new TaskSequence(TaskType.Transport).Process(() => 100)); });
            Schedule(clock, 1, () => w.Execute(new TaskSequence(TaskType.Transport).Travel("E")));
            Schedule(clock, 5, () => team.Request(Move(clock, "A", "E")));
            clock.AdvanceClock(1000);
            Check(w.Location == "E" && xx.Location == "F" && traffic.DeadlocksResolved == 1, $"change {change}: both get there ({w.Location}, {xx.Location}, {traffic.DeadlocksResolved})");
        }
    }

    // Asked at 5, in force from 9, when nothing waits any more: the next question comes on V's next trip.
    static void TestChangeOfAnotherTrip()
    {
        var clock = new SimClock(1);
        var net = Corridors();
        net.AddNode("apart", 0, 0, 50);
        var traffic = new TrafficControl(net);
        TaskExecutor v = Driver(clock, "V", "P", net, traffic), w = Driver(clock, "W", "apart", net, traffic);
        var planner = new SeesTraffic(s => s.Now == 5 ? new FleetPlan().Reroute("V", new[] { "S", "X2", "E" }) : new FleetPlan());
        var team = Team(clock, planner, 0, 1e6, v, w);
        team.Planning = new FleetPlanning(planner, null, 1e6, 4);
        team.Start();
        double before = 0, last = 0;
        v.TaskFinished += (_, _) => { last = v.DistanceTravelled - before; before = v.DistanceTravelled; };
        ResourceRequest asked = null;
        Schedule(clock, 0, () => v.Execute(new TaskSequence(TaskType.Transport).Travel("E")));
        Schedule(clock, 5, () => team.Request(asked = Move(clock, "S", "E")));
        Schedule(clock, 6, () => team.Cancel(asked));
        Schedule(clock, 50, () => v.Execute(new TaskSequence(TaskType.Transport).Travel("P")));
        Schedule(clock, 104, () => v.Execute(new TaskSequence(TaskType.Transport).Travel("E")));
        Schedule(clock, 107, () => team.Request(Move(clock, "S", "E")));
        clock.AdvanceClock(400);
        var planning = (FleetPlanning)team.Planning;
        Near(last, 30, "the later trip goes its own way");
        Check(planning.WaysTaken == 0 && planning.WaysNotTaken == 1, $"not taken ({planning.WaysTaken}, {planning.WaysNotTaken})");
    }

    static void TestChangedAgain()
    {
        void Busy(SimClock clock, TransportNetwork net, TrafficControl traffic)
        {
            var other = Driver(clock, "other", "S", net, traffic);
            other.Start();
            Schedule(clock, 9, () => other.Execute(new TaskSequence(TaskType.Transport).Travel("X2")));
        }
        var same = Changing(s => s.Now < 9 ? new FleetPlan().Reroute("V", new[] { "S", "X2", "E" }) : new FleetPlan(), new[] { 5.0, 6, 7 }, with: Busy);
        Check(same.planning.WaysTaken == 0 && same.planning.WaysNotTaken == 1, $"one change, said three times ({same.planning.WaysTaken}, {same.planning.WaysNotTaken})");
        var other = Changing(s => s.Now > 6 ? new FleetPlan() : new FleetPlan().Reroute("V", s.Now == 5 ? new[] { "S", "X2", "E" } : new[] { "S", "Y", "E" }), new[] { 5.0, 6 },
            with: (clock, net, traffic) => { net.AddNode("Y", 10, 0, 20); net.AddTrack("S", "Y", 12, true, TrackType.TravelPath); net.AddTrack("Y", "E", 12, true, TrackType.TravelPath); });
        Check(other.end == 34 && other.planning.WaysTaken == 1 && other.planning.WaysNotTaken == 1, $"the last one is taken ({other.end}, {other.planning.WaysTaken}, {other.planning.WaysNotTaken})");
    }

    // Work at E, told before and asked for at 7: V goes ahead from P by S and X2 (40 instead of 30).
    static void TestAheadWayWithLatency()
    {
        foreach (double latency in new[] { 0.0, 3 })
        {
            var clock = new SimClock(1);
            var net = Corridors();
            var traffic = new TrafficControl(net);
            var v = Driver(clock, "V", "P", net, traffic);
            var way = new List<string> { "P", "S", "X2", "E" };
            var planner = new SeesTraffic(s =>
            {
                var t = s.Announced.Concat(s.Tasks).FirstOrDefault();
                if (t == null) return new FleetPlan();
                int at = way.IndexOf(s.Member("V").FreePlace);
                return new FleetPlan().Give("V", t.Id).Through(t.Id, at < 0 ? null : way.Skip(at).ToArray());
            }, PlannerReads.Traffic | PlannerReads.Announced);
            var team = Team(clock, planner, 0, 1e6, v);
            if (latency > 0) { team.Planning = new FleetPlanning(planner, null, 1e6, latency); team.Start(); }
            ResourceRequest r = null;
            Schedule(clock, 0, () => { r = Move(clock, "E", "S"); team.Announce(new AnnouncedWork(r, () => Math.Max(0, 7 - clock.GetSimulationTime()))); });
            Schedule(clock, 7, () => team.Request(r));
            clock.AdvanceClock(300);
            var planning = (FleetPlanning)team.Planning;
            Near(v.DistanceEmpty, 40, $"latency {latency}: the way chosen");
            Check(v.TasksDone == 1 && planning.WaysNotTaken == 0, $"latency {latency}: none left ({planning.WaysNotTaken})");
        }
    }

    static void TestQuietWays()
    {
        string python = Python();
        if (python == null) { Console.WriteLine("  skipped: no Python 3 on this machine"); return; }
        string root = AppContext.BaseDirectory;
        while (root != null && !File.Exists(Path.Combine(root, "Tools", "Planner", "simulean_planner.py"))) root = Path.GetDirectoryName(root);
        ExternalPlanner Quiet() => new ExternalPlanner(new PlannerProgram { Name = "quiet", Executable = python, Arguments = new List<string> { Path.Combine(root, "Tools", "Planner", "examples", "quiet_ways.py") } });
        try
        {
            double Last(IFleetPlanner planner, int count = 4, bool closed = false)
            {
                var clock = new SimClock(1);
                var net = Corridors();
                var traffic = new TrafficControl(net);
                if (closed) traffic.Close(traffic.DeclareCrossing("X1"), new Barrier());
                var cars = Enumerable.Range(0, count).Select(i => Driver(clock, "V" + i, "S", net, traffic)).ToArray();
                double last = 0;
                foreach (var v in cars) v.TaskFinished += (_, _) => last = clock.GetSimulationTime();
                var team = Team(clock, planner, 0, 1e6, cars);
                try
                {
                    Schedule(clock, 0, () => { for (int i = 0; i < count; i++) team.Request(Move(clock, "S", "E")); });
                    clock.AdvanceClock(500);
                }
                finally { team.Planning.EndRun(); }
                Check(cars.All(v => v.TasksDone == 1), "all there");
                return last;
            }
            Near(Last(new OptimalAssignment()), 52, "the same tasks by the shortest");
            Near(Last(Quiet()), 42, "shared out by the example");
            Near(Last(Quiet(), 1, true), 32, "a closed crossing on the shortest: over the other one");

            // a floor of two-way tracks, one vehicle on each, and moves at random
            (int done, double waited) Floor(IFleetPlanner planner)
            {
                var clock = new SimClock(1);
                var net = new TransportNetwork();
                for (int x = 0; x < 6; x++) for (int z = 0; z < 5; z++) net.AddNode($"N{x}{z}", 5 * x, 0, 5 * z);
                for (int x = 0; x < 6; x++) for (int z = 0; z < 5; z++)
                {
                    if (x < 5) net.AddTrack($"N{x}{z}", $"N{x + 1}{z}", 5, true, TrackType.TravelPath);
                    if (z < 4) net.AddTrack($"N{x}{z}", $"N{x}{z + 1}", 5, true, TrackType.TravelPath);
                }
                var traffic = new TrafficControl(net);
                var team = Team(clock, planner, 0, 1e6, Enumerable.Range(0, 10).Select(i => Driver(clock, "V" + i, $"N{i % 6}{i / 6}", net, traffic)).ToArray());
                var random = new Random(4);
                string Any() => $"N{random.Next(6)}{random.Next(5)}";
                for (int i = 0; i < 400; i++)
                {
                    string from = Any(), to = Any();
                    if (from != to) Schedule(clock, 3 * i, () => team.Request(Move(clock, from, to)));
                }
                try { clock.AdvanceClock(1500); }
                finally { team.Planning.EndRun(); }
                return (team.Members.Sum(m => m.TasksDone), traffic.TotalWait);
            }
            var shortest = Floor(new OptimalAssignment());
            var quiet = Floor(Quiet());
            Check(quiet.waited < 0.9 * shortest.waited && quiet.done >= shortest.done, $"it waits less ({quiet.waited:0} s against {shortest.waited:0}) and does no less ({quiet.done} against {shortest.done})");
        }
        finally { PlannerProcesses.CloseUnused(5); }
    }

    static void TestWaysPython()
    {
        string python = Python();
        if (python == null) { Console.WriteLine("  skipped: no Python 3 on this machine"); return; }
        string root = AppContext.BaseDirectory;
        while (root != null && !File.Exists(Path.Combine(root, "Tools", "Planner", "simulean_planner.py"))) root = Path.GetDirectoryName(root);
        string folder = Path.Combine(Path.GetTempPath(), "simulean-ways-" + Guid.NewGuid().ToString("N")), script = Path.Combine(folder, "ways.py");
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(script, $@"
import sys
sys.path.insert(0, r'{Path.Combine(root, "Tools", "Planner")}')
from simulean_planner import serve, Go, Plan
def ways(state):
    v = next(m for m in state.members if m.id == 'V')
    if state.now == 5: return Plan(ways={{v.id: ['S', 'X2', 'E']}})
    if not state.tasks or not v.free: return {{}}
    return {{v.id: [Go(state.tasks[0], ('P', 'S') if v.free_place == 'P' else ['E', 'X2', 'S'], ['S', 'X2', 'E'] if state.now == 0 else None)]}}
serve(ways, reads=['traffic'])
");
            var there = new ExternalPlanner(new PlannerProgram { Name = "ways", Executable = python, Arguments = new List<string> { script } });
            var clock = new SimClock(1);
            var net = Corridors();
            var v = Driver(clock, "V", "P", net, new TrafficControl(net));
            try
            {
                var team = Team(clock, there, 0, 1e6, v);
                Schedule(clock, 0, () => team.Request(Move(clock, "S", "E")));
                Schedule(clock, 1, () => team.Request(Move(clock, "S", "E")));
                clock.AdvanceClock(200);
                Check(((FleetPlanning)team.Planning).WaysTaken == 3, "three ways taken");
            }
            finally { there.EndRun(); }
            Near(v.DistanceEmpty, 40, "10 + 30 empty");
            Near(v.DistanceLoaded, 50, "30 + 20 with the load");
            var changed = Changing(there, new[] { 5.0 });
            Check(changed.end == 40, $"changed on its way ({changed.end})");
        }
        finally { PlannerProcesses.CloseUnused(5); Directory.Delete(folder, true); }
    }
}
