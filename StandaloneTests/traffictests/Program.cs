// Standalone tests of traffic on the network beyond the track-only case of resourcetests: a track's own capacity, node
// reservation (a vehicle holds its node; idle ones are driven past), deadlock avoidance against resolution (a spur,
// rings at full demand, rings sharing a node, a station loop with held vehicles, a dead end fed by a convoy, one-way
// grids with spurs under load and saturated, a two-way floor outside the guarantee), the loaded speed, the turn time at nodes, the tracks'
// statistics and their results table, the settings in the catalog. The defaults are today's traffic: the reference
// baselines and resourcetests guard that.
// Run: dotnet run  (from StandaloneTests/traffictests)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimuLean;
using SimuLean.Headless;
using SimuLean.Optimization;
using SimuLean.Resources;
using SimuLean.Results;
using SimuLean.Serialization;
using SimuLean.Transport;

static class Program
{
    static int passed, failed;

    static void Check(bool cond, string what)
    {
        if (cond) passed++;
        else { failed++; Console.WriteLine("  FAIL: " + what); }
    }

    static void Near(double actual, double expected, string what, double tol = 1e-9)
        => Check(Math.Abs(actual - expected) <= tol, $"{what}: expected {expected}, got {actual}");

    static int Main()
    {
        Run("A track's own capacity goes before the network's", TestTrackCapacity);
        Run("Node reservation: a working vehicle holds its node, an idle one is driven past, a follower takes the node as it is left", TestNodesHeld);
        Run("Members stand on their home nodes from the start, however many share one", TestStartOnHomeNodes);
        Run("A spur: the vehicle going in and the one coming out — resolved by force, or avoided by waiting before the junction", TestSpurSwap);
        Run("A full one-way ring: resolved by force, or avoided by holding the last vehicle back", TestRing);
        Run("A corridor with no passing place: Resolve forces the swap, Avoid drives past the vehicle kept at its end; both count it", TestCorridorStillResolved);
        Run("A station loop of three places: the fourth vehicle waits on the lane, service in arrival order, no deadlock", TestStationLoop);
        Run("A one-way grid with spurs under load: Avoid needs no forced resolution where Resolve does", TestGridAvoidsWhereResolveForces);
        Run("One-way rings of 3 to 8 nodes, a vehicle for every node, each going half way round: nobody forced, all arrive", TestRingsAtFullDemand);
        Run("Two rings sharing a node, the vehicles of each bound for the other: nobody forced, all arrive", TestRingsSharingANode);
        Run("A U-loop station with vehicles held at the bay and its two approach cells: the others pass on the highway, the next one waits its turn", TestHeldInALoop);
        Run("A vehicle given a task where it stood idle is still driven past until it moves: no forced resolution at a spur or from the start places", TestWokenVehicleIsStillPassed);
        Run("A vehicle whose task holds it idle (it waits for what a vehicle behind it has) is driven past: the floor does not jam", TestHeldIdleIsDrivenPast);
        Run("A vehicle held back for one standing with no end in sight goes in when its patience runs out, counted; the longest wait is reported", TestPatienceWithAStander);
        Run("A dead-end station fed by a convoy: one in at a time, the others wait clear of its way out", TestConvoyToADeadEnd);
        Run("The one-way grid with spurs on 30 seeds: no forced resolution, no uncertified entry, the throughput of Resolve", TestGridOnManySeeds);
        Run("A 22 × 14 floor with station loops and 36 vehicles over two hours on 5 seeds: no forced resolution", TestLargeFloor);
        Run("A saturated floor (36 vehicles on 12 × 8): a forced resolution only after an uncertified entry, and few of them", TestSaturatedFloor);
        Run("A floor of two-way tracks is outside the guarantee: reported, and every deadlock counted", TestTwoWayFloorIsOutside);
        Run("The same seed gives the same run; another seed another", TestDeterminism);
        Run("Speed when loaded: network (with and without traffic), matrix and straight travel; physical units", TestSpeedLoaded);
        Run("Turn time: 90° and 180° at a node, none straight on; the node is held while turning", TestTurnTime);
        Run("Track statistics: traversals, waits, time waited, mean occupancy; restarted by the warm-up", TestSegmentStatistics);
        Run("Results: the segments table, idle_passes only where nodes are reserved, JSON and store round trip", TestResults);
        Run("Traffic counts are study metrics and KPI display paths (traffic.deadlocks_resolved with a target of 0)", TestTrafficMetricPaths);
        Run("Settings: the team's traffic keys are parameters of a network team; defaults written out change nothing", TestSettings);
        Run("The network's capacities are study factors (network scope): nodeCapacity, a node's, a track's; coordinates are structural", TestNetworkFactors);
        Console.WriteLine($"\n{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    static void Run(string name, Action test)
    {
        Console.WriteLine("- " + name);
        try { test(); }
        catch (Exception ex) { failed++; Console.WriteLine("  EXCEPTION: " + ex); }
    }

    // ── harness ──────────────────────────────────────────────────────────

    sealed class At : IEvent { readonly Action a; public At(Action a) { this.a = a; } public void Execute() => a(); }
    static void Schedule(SimClock c, double t, Action a) => c.ScheduleEvent(new At(a), t - c.GetSimulationTime());

    static TransportNetwork Line(params string[] ids)
    {
        var net = new TransportNetwork();
        for (int i = 0; i < ids.Length; i++)
        {
            net.AddNode(ids[i], 10 * i, 0, 0);
            if (i > 0) net.AddTrack(ids[i - 1], ids[i], 10, true, TrackType.TravelPath);
        }
        return net;
    }

    static TaskExecutor Car(SimClock clock, TrafficNetworkTravel model, string name, string home)
    {
        var v = new TaskExecutor(name, clock, ResourceMode.Spatial) { HomeNode = home, TravelModel = model };
        model.Traffic.AddMember(v);
        return v;
    }

    // as a model's start does: the traffic first, then the members
    static void Start(TrafficControl traffic, params TaskExecutor[] cars)
    {
        traffic.Reset();
        foreach (var c in cars) c.Start();
    }

    static TaskSequence Go(SimClock clock, string name, List<(string, double)> log, params string[] to)
    {
        var t = new TaskSequence(TaskType.Transport);
        foreach (string node in to)
        {
            string n = node;
            t.Travel(n).Callback(() => log.Add((name + "@" + n, clock.GetSimulationTime())));
        }
        return t;
    }

    static double TimeOf(List<(string, double)> log, string what)
    {
        foreach (var e in log) if (e.Item1 == what) return e.Item2;
        return double.NaN;
    }

    // ── tests ────────────────────────────────────────────────────────────

    static void TestTrackCapacity()
    {
        var clock = new SimClock(1);
        var net = new TransportNetwork();
        net.AddNode("A", 0, 0, 0); net.AddNode("B", 10, 0, 0); net.AddNode("C", 20, 0, 0);
        net.AddTrack("A", "B", 10).Capacity = 2;   // a wide stretch
        net.AddTrack("B", "C", 10);
        var traffic = new TrafficControl(net);
        var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic);
        var log = new List<(string, double)>();
        var v1 = Car(clock, model, "V1", "A"); var v2 = Car(clock, model, "V2", "A");
        Start(traffic, v1, v2);
        Schedule(clock, 0, () => v1.Execute(Go(clock, "V1", log, "C")));
        Schedule(clock, 1, () => v2.Execute(Go(clock, "V2", log, "C")));
        Schedule(clock, 2, () => Check(traffic.Occupancy("A", "B") == 2 && v2.CurrentState == ResourceStates.TRAVELING_EMPTY,
                                       $"both on the wide track at once ({traffic.Occupancy("A", "B")})"));
        Schedule(clock, 12, () => Check(v2.CurrentState == ResourceStates.TRAFFIC_WAIT && traffic.Occupancy("B", "C") == 1,
                                        "the second waits at B for the single track"));
        clock.AdvanceClock(100);
        Near(TimeOf(log, "V1@C"), 20, "V1 arrives");
        Near(TimeOf(log, "V2@C"), 30, "V2 arrives after waiting 11 → 20");
        Check(traffic.Waits == 1 && traffic.DeadlocksResolved == 0, $"one wait ({traffic.Waits})");
        Near(traffic.TotalWait, 9, "time waited");
        Check(!traffic.ReservesNodes && traffic.NodeOccupancy("B") == 0, "nodes are not reserved by default");
    }

    static void TestNodesHeld()
    {
        // V1 works at B for 15: V2 (A → D) waits at A, then drives past it once it is idle
        {
            var clock = new SimClock(1);
            var net = Line("A", "B", "C", "D");
            var traffic = new TrafficControl(net, 1, 1);
            var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic);
            var log = new List<(string, double)>();
            var v1 = Car(clock, model, "V1", "B"); var v2 = Car(clock, model, "V2", "A");
            Start(traffic, v1, v2);
            Check(traffic.ReservesNodes && traffic.NodeOccupancy("A") == 1 && traffic.NodeOccupancy("B") == 1, "each stands on its home node from the start");
            Schedule(clock, 0, () => v1.Execute(new TaskSequence(TaskType.Process).Process(15)));
            Schedule(clock, 0, () => v2.Execute(Go(clock, "V2", log, "D")));
            Schedule(clock, 1, () => Check(v2.CurrentState == ResourceStates.TRAFFIC_WAIT && traffic.NodeOccupancy("B") == 1 && traffic.Occupancy("A", "B") == 0,
                                           "V2 waits at A: the node B is taken by a vehicle at work"));
            Schedule(clock, 20, () => Check(traffic.NodeOccupancy("B") == 2 && traffic.NodeOccupancy("A") == 0 && traffic.Occupancy("A", "B") == 1,
                                            $"on its way it holds the track and the node ahead, not the node it left (B {traffic.NodeOccupancy("B")}, A {traffic.NodeOccupancy("A")})"));
            Schedule(clock, 26, () => Check(traffic.NodeOccupancy("B") == 1 && traffic.Occupancy("A", "B") == 0 && traffic.Occupancy("B", "C") == 1 && traffic.NodeOccupancy("C") == 1,
                                            "arrived at B it left the track; driving off it left B"));
            clock.AdvanceClock(100);
            Near(TimeOf(log, "V2@D"), 45, "V2 arrives (15 + 30)");
            Check(traffic.Waits == 1 && traffic.IdlePasses == 1 && traffic.DeadlocksResolved == 0,
                  $"one wait, one idle vehicle passed, no deadlock (waits {traffic.Waits}, passes {traffic.IdlePasses}, deadlocks {traffic.DeadlocksResolved})");
            Near(traffic.TotalWait, 15, "time waited");
            Check(traffic.NodeOccupancy("D") == 1 && traffic.NodeOccupancy("B") == 1 && traffic.NodeOccupancy("C") == 0, "at the end each holds the node it stands on");
        }
        // V1 idle at B from the start: V2 does not wait
        {
            var clock = new SimClock(1);
            var net = Line("A", "B", "C", "D");
            var traffic = new TrafficControl(net, 1, 1);
            var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic);
            var log = new List<(string, double)>();
            var v1 = Car(clock, model, "V1", "B"); var v2 = Car(clock, model, "V2", "A");
            Start(traffic, v1, v2);
            Schedule(clock, 0, () => v2.Execute(Go(clock, "V2", log, "D")));
            clock.AdvanceClock(100);
            Near(TimeOf(log, "V2@D"), 30, "past an idle vehicle without waiting");
            Check(traffic.Waits == 0 && traffic.IdlePasses == 1, $"counted as an idle pass ({traffic.IdlePasses})");
        }
        // V1 leaves B at 5 for D: V2 follows it node by node, and finds it idle at D
        {
            var clock = new SimClock(1);
            var net = Line("A", "B", "C", "D");
            var traffic = new TrafficControl(net, 1, 1);
            var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic);
            var log = new List<(string, double)>();
            var v1 = Car(clock, model, "V1", "B"); var v2 = Car(clock, model, "V2", "A");
            Start(traffic, v1, v2);
            Schedule(clock, 0, () => v1.Execute(new TaskSequence(TaskType.Transport).Delay(5).Travel("D").Callback(() => log.Add(("V1@D", clock.GetSimulationTime())))));
            Schedule(clock, 0, () => v2.Execute(Go(clock, "V2", log, "D")));
            clock.AdvanceClock(100);
            Near(TimeOf(log, "V1@D"), 25, "the leader arrives");
            Near(TimeOf(log, "V2@D"), 35, "the follower one track behind");
            Check(traffic.Waits == 1 && traffic.DeadlocksResolved == 0, $"only the wait for the node at the start ({traffic.Waits})");
            Near(traffic.TotalWait, 5, "time waited");
        }
        // An idle vehicle and a working one share B (the worker drove past the idle one). A third waits for B; when the
        // worker leaves, only the idle one is left on the node and the third drives past it.
        {
            var clock = new SimClock(1);
            var net = Line("A", "B", "C", "D");
            var traffic = new TrafficControl(net, 1, 1);
            var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic);
            var log = new List<(string, double)>();
            var idle = Car(clock, model, "Idle", "B"); var worker = Car(clock, model, "Worker", "A"); var third = Car(clock, model, "Third", "A");
            Start(traffic, idle, worker, third);
            Schedule(clock, 0, () => worker.Execute(new TaskSequence(TaskType.Process).Travel("B").Process(20).Travel("D")));
            Schedule(clock, 5, () => third.Execute(Go(clock, "Third", log, "C")));
            Schedule(clock, 20, () => Check(third.CurrentState == ResourceStates.TRAFFIC_WAIT && traffic.NodeOccupancy("B") == 2, "the third waits while a vehicle works on B"));
            clock.AdvanceClock(200);
            Near(TimeOf(log, "Third@C"), 50, "it goes when the worker leaves B (30), past the idle vehicle");
            Check(traffic.IdlePasses == 2 && traffic.DeadlocksResolved == 0, $"two idle passes ({traffic.IdlePasses})");
        }
    }

    static void TestStartOnHomeNodes()
    {
        var clock = new SimClock(1);
        var net = Line("A", "B", "C");
        var traffic = new TrafficControl(net, 1, 1);
        var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic);
        var log = new List<(string, double)>();
        var cars = new[] { Car(clock, model, "V1", "A"), Car(clock, model, "V2", "A"), Car(clock, model, "V3", "A") };
        Start(traffic, cars);
        Check(traffic.NodeOccupancy("A") == 3, $"three members stacked on one node of capacity 1 ({traffic.NodeOccupancy("A")})");
        for (int i = 0; i < 3; i++) { var v = cars[i]; string n = v.Name; Schedule(clock, 0, () => v.Execute(Go(clock, n, log, "C"))); }
        clock.AdvanceClock(200);
        // they leave one by one: each needs the track and the node ahead
        Near(TimeOf(log, "V1@C"), 20, "the first");
        Check(log.Count == 3 && traffic.NodeOccupancy("A") == 0 && traffic.NodeOccupancy("C") == 3, $"all arrive ({log.Count}) and stand at C");
        Check(traffic.DeadlocksResolved == 0, "leaving a shared home is no deadlock");
        // a second run starts from the homes again
        Start(traffic, cars);
        Check(traffic.NodeOccupancy("A") == 3 && traffic.NodeOccupancy("C") == 0 && traffic.Waits == 0, "a new run puts them back on their home node");

        // a node's own capacity on a network that reserves none: only that node is held
        var net2 = Line("A", "B", "C");
        net2.GetNode("B").Capacity = 1;
        var t2 = new TrafficControl(net2);
        var m2 = new TrafficNetworkTravel(new NetworkTravel(net2, 1), t2);
        var w1 = Car(clock, m2, "W1", "A"); var w2 = Car(clock, m2, "W2", "B");
        Start(t2, w1, w2);
        Check(t2.ReservesNodes && t2.NodeOccupancy("B") == 1 && t2.NodeOccupancy("A") == 0, "a node with a capacity of its own is reserved; the others are not");
    }

    // P → A → Q one-way, the spur S two-way off A. V1 works in S until 12 and leaves for Q; V2 comes from P for S.
    static (TrafficControl traffic, List<(string, double)> log, TaskExecutor v2) SpurSwap(TrafficDeadlocks mode)
    {
        var clock = new SimClock(1);
        var net = new TransportNetwork();
        net.AddNode("P", 0, 0, 0); net.AddNode("A", 10, 0, 0); net.AddNode("Q", 20, 0, 0); net.AddNode("S", 10, 0, 10);
        net.AddTrack("P", "A", 10, false); net.AddTrack("A", "Q", 10, false); net.AddTrack("A", "S", 10, true);
        var traffic = new TrafficControl(net, 1, 1);
        var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic) { Deadlocks = mode };
        var log = new List<(string, double)>();
        var v1 = Car(clock, model, "V1", "S"); var v2 = Car(clock, model, "V2", "P");
        Start(traffic, v1, v2);
        Schedule(clock, 0, () => v1.Execute(new TaskSequence(TaskType.Transport).Process(12).Travel("Q").Callback(() => log.Add(("V1@Q", clock.GetSimulationTime())))));
        Schedule(clock, 0, () => v2.Execute(Go(clock, "V2", log, "S")));
        if (mode == TrafficDeadlocks.Avoid)
            Schedule(clock, 5, () => Check(v2.CurrentState == ResourceStates.TRAFFIC_WAIT && v2.Location == "P" && traffic.HeldBack == 1 && traffic.NodeOccupancy("A") == 0,
                                           "held back at P although the junction is free"));
        clock.AdvanceClock(200);
        return (traffic, log, v2);
    }

    static void TestSpurSwap()
    {
        var (resolve, rlog, _) = SpurSwap(TrafficDeadlocks.Resolve);
        Check(resolve.DeadlocksResolved == 1, $"driving on, the two block each other at the junction: one forced resolution ({resolve.DeadlocksResolved})");
        Near(TimeOf(rlog, "V1@Q"), 32, "Resolve: V1 out");
        Near(TimeOf(rlog, "V2@S"), 32, "Resolve: V2 in once V1 is off the spur's track (22)");

        var (avoid, alog, v2) = SpurSwap(TrafficDeadlocks.Avoid);
        Check(avoid.DeadlocksResolved == 0 && avoid.IdlePasses == 0, $"Avoid: no forced resolution ({avoid.DeadlocksResolved})");
        Near(TimeOf(alog, "V1@Q"), 32, "Avoid: V1 out at the same time");
        Near(TimeOf(alog, "V2@S"), 42, "Avoid: V2 waits at P until V1 has passed the junction (22), then 20 to the spur");
        Check(avoid.Waits == 1 && avoid.HeldBack == 0 && v2.Location == "S", "one wait; nobody held back at the end");
        Near(avoid.TotalWait, 22, "Avoid: time waited");
    }

    // N0 → N1 → N2 → N3 → N0 one-way, a two-way spur S_i off each; vehicle i goes from S_i two nodes round to S_(i+2).
    static (TrafficControl traffic, List<TaskExecutor> cars) Ring(TrafficDeadlocks mode)
    {
        var clock = new SimClock(1);
        var net = new TransportNetwork();
        double[] x = { 0, 10, 10, 0 }, z = { 0, 0, 10, 10 }, sx = { -5, 15, 15, -5 }, sz = { -5, -5, 15, 15 };
        for (int i = 0; i < 4; i++) { net.AddNode("N" + i, x[i], 0, z[i]); net.AddNode("S" + i, sx[i], 0, sz[i]); }
        for (int i = 0; i < 4; i++) { net.AddTrack("N" + i, "N" + (i + 1) % 4, 10, false); net.AddTrack("S" + i, "N" + i, 5, true); }
        var traffic = new TrafficControl(net, 1, 1);
        var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic) { Deadlocks = mode };
        var log = new List<(string, double)>();
        var cars = new List<TaskExecutor>();
        for (int i = 0; i < 4; i++) cars.Add(Car(clock, model, "V" + i, "S" + i));
        Start(traffic, cars.ToArray());
        for (int i = 0; i < 4; i++) { var v = cars[i]; string to = "S" + (i + 2) % 4; Schedule(clock, 0, () => v.Execute(Go(clock, v.Name, log, to))); }
        clock.AdvanceClock(500);
        return (traffic, cars);
    }

    static void TestRing()
    {
        var (resolve, rcars) = Ring(TrafficDeadlocks.Resolve);
        Check(resolve.DeadlocksResolved >= 1, $"four vehicles fill the ring, each waiting for the next node: forced ({resolve.DeadlocksResolved})");
        Check(Enumerable.Range(0, 4).All(i => rcars[i].Location == "S" + (i + 2) % 4 && rcars[i].CurrentTask == null), "Resolve: all arrive");

        var (avoid, acars) = Ring(TrafficDeadlocks.Avoid);
        Check(avoid.DeadlocksResolved == 0 && avoid.UncertifiedEntries == 0, $"Avoid: the last vehicle is held back in its spur, no forced resolution ({avoid.DeadlocksResolved}), every entry certified");
        Check(Enumerable.Range(0, 4).All(i => acars[i].Location == "S" + (i + 2) % 4 && acars[i].CurrentTask == null),
              "Avoid: all arrive (" + string.Join(", ", acars.Select(c => c.Name + "@" + c.Location)) + ")");
        Check(avoid.HeldBack == 0 && avoid.ActiveMoves == 0 && avoid.Waits >= 1, "nobody held back at the end; the waiting was counted");
    }

    static void TestCorridorStillResolved()
    {
        // X – A – B – C – Y two-way, one vehicle from each end to the other: they meet in the middle, both on their way, and must swap
        foreach (var mode in new[] { TrafficDeadlocks.Resolve, TrafficDeadlocks.Avoid })
        {
            var clock = new SimClock(1);
            var net = Line("X", "A", "B", "C", "Y");
            var traffic = new TrafficControl(net, 1, 1);
            var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic) { Deadlocks = mode };
            var log = new List<(string, double)>();
            var east = Car(clock, model, "East", "X"); var west = Car(clock, model, "West", "Y");
            Start(traffic, east, west);
            Schedule(clock, 0, () => east.Execute(Go(clock, "East", log, "Y")));
            Schedule(clock, 0, () => west.Execute(Go(clock, "West", log, "X")));
            clock.AdvanceClock(500);
            Check(log.Count == 2 && east.Location == "Y" && west.Location == "X", $"{mode}: both get through ({string.Join(", ", log)})");
            // Resolve drives both in and forces the swap; Avoid keeps the second at its end, where the first drives past it
            // (it has not moved since it stood idle): either way the swap is counted
            Check((mode == TrafficDeadlocks.Resolve ? traffic.DeadlocksResolved >= 1 : traffic.DeadlocksResolved + traffic.IdlePasses >= 1) && traffic.HeldBack == 0,
                  $"{mode}: the swap is counted (forced {traffic.DeadlocksResolved}, driven past {traffic.IdlePasses})");
        }
    }

    // A feeder F5 → … → F1 → L0 → L1 → L2 → L3 → T1 → … → T5, all one-way; the station loop leaves the lane at L1
    // (Q1, Q2, the bay: three places) and comes back at L2 (E1, E2, E3). Five vehicles, 10 at the bay each.
    static void TestStationLoop()
    {
        foreach (var mode in new[] { TrafficDeadlocks.Resolve, TrafficDeadlocks.Avoid })
        {
            var clock = new SimClock(1);
            var net = new TransportNetwork();
            void Node(string id, double px, double pz) => net.AddNode(id, px, 0, pz);
            void Way(string a, string b) => net.AddTrack(a, b, -1, false);
            for (int i = 5; i >= 1; i--) Node("F" + i, -2 * i, 0);
            for (int i = 0; i <= 3; i++) Node("L" + i, 2 * i, 0);
            for (int i = 1; i <= 5; i++) Node("T" + i, 6 + 2 * i, 0);
            Node("Q1", 2, -2); Node("Q2", 2, -4); Node("BAY", 2, -6); Node("E1", 4, -6); Node("E2", 4, -4); Node("E3", 4, -2);
            for (int i = 5; i > 1; i--) Way("F" + i, "F" + (i - 1));
            Way("F1", "L0"); Way("L0", "L1"); Way("L1", "L2"); Way("L2", "L3"); Way("L3", "T1");
            for (int i = 1; i < 5; i++) Way("T" + i, "T" + (i + 1));
            Way("L1", "Q1"); Way("Q1", "Q2"); Way("Q2", "BAY"); Way("BAY", "E1"); Way("E1", "E2"); Way("E2", "E3"); Way("E3", "L2");
            var traffic = new TrafficControl(net, 1, 1);
            var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic) { Deadlocks = mode };
            var served = new List<string>();
            var cars = new List<TaskExecutor>();
            for (int i = 1; i <= 5; i++) cars.Add(Car(clock, model, "V" + i, "F" + i));
            Start(traffic, cars.ToArray());
            for (int i = 1; i <= 5; i++)
            {
                var v = cars[i - 1]; string park = "T" + (6 - i);
                Schedule(clock, 0, () => v.Execute(new TaskSequence(TaskType.Process).Travel("BAY").Process(10).Callback(() => served.Add(v.Name)).Travel(park)));
            }
            int maxInLoop = 0; bool fourthOnLane = false;
            string[] places = { "Q1", "Q2", "BAY" };
            for (double t = 0.5; t < 120; t += 0.5)
                Schedule(clock, t, () =>
                {
                    int inLoop = places.Sum(p => traffic.NodeOccupancy(p));
                    maxInLoop = Math.Max(maxInLoop, inLoop);
                    if (inLoop == 3 && traffic.NodeOccupancy("L1") == 1 && cars[3].CurrentState == ResourceStates.TRAFFIC_WAIT) fourthOnLane = true;
                });
            clock.AdvanceClock(300);
            Check(maxInLoop == 3, $"{mode}: at most three vehicles in the loop's three places ({maxInLoop})");
            Check(fourthOnLane, $"{mode}: the fourth waits on the lane at the loop's entry");
            Check(served.SequenceEqual(new[] { "V1", "V2", "V3", "V4", "V5" }), $"{mode}: served in arrival order ({string.Join(",", served)})");
            Check(cars.Select((c, i) => c.Location == "T" + (5 - i)).All(b => b) && cars.All(c => c.CurrentTask == null), $"{mode}: all leave by the exit side and park");
            Check(traffic.DeadlocksResolved == 0 && traffic.IdlePasses == 0 && traffic.HeldBack == 0, $"{mode}: no forced resolution ({traffic.DeadlocksResolved})");
        }
    }

    // ── a one-way grid with spurs, as a model ───────────────────────────

    static ElementConfig El(string id, string type) => new ElementConfig(id, type, id);
    static void Connect(SimulationConfig c, string a, string b) => c.Connections.Add(new ConnectionConfig(a, b, "General"));

    // 6 × 4 aisle nodes 2 apart; rows one-way east / west in turn, columns south / north in turn (the outer ring is a
    // circuit). Eight storage cells are two-way spurs off the inner rows, each with one load waiting at a time; two
    // stations are one-way loops off the south row (two queue places and the bay, then the way back to the row); eight
    // parking places are spurs off the north row and the west column. Each cell sends its loads to a station.
    // (A larger grid has a cell off every inner aisle node, a station loop at every other column and as many parking
    // places as vehicles.)
    static SimulationConfig Grid(int nodeCapacity, TrafficDeadlocks? mode, int seed, double horizon = 3600, double meanGap = 25,
                                 int cols = 6, int rows = 4, int fleet = 8)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = seed, MaxSimulationTime = horizon };
        c.Network = new NetworkConfig { NodeCapacity = nodeCapacity };
        string A(int r, int k) => "a" + r + "_" + k;
        void Node(string id, double x, double z) => c.Network.Nodes.Add(NetworkNodeConfig.Of(id, x, 0, z));
        void Way(string from, string to) => c.Network.Tracks.Add(NetworkTrackConfig.Of(from, to, -1, false, TrackType.TravelPath));
        void Spur(string id, string at, double x, double z) { Node(id, x, z); c.Network.Tracks.Add(NetworkTrackConfig.Of(id, at, -1, true, TrackType.TravelPath)); }
        for (int r = 0; r < rows; r++) for (int k = 0; k < cols; k++) Node(A(r, k), 2 * k, 2 * r);
        for (int r = 0; r < rows; r++)
            for (int k = 0; k + 1 < cols; k++) { if (r % 2 == 0) Way(A(r, k), A(r, k + 1)); else Way(A(r, k + 1), A(r, k)); }
        for (int k = 0; k < cols; k++)
            for (int r = 0; r + 1 < rows; r++) { if (k % 2 == 0) Way(A(r + 1, k), A(r, k)); else Way(A(r, k), A(r + 1, k)); }
        var cells = new List<string>();
        for (int r = 1; r <= rows - 2; r++)
            for (int k = 1; k <= cols - 2; k++) { string id = "cell" + r + "_" + k; Spur(id, A(r, k), 2 * k + 0.7, 2 * r + 0.7); cells.Add(id); }
        void Loop(string st, int k)
        {
            double x = 2 * k;
            Node(st + "_q1", x, -2); Node(st + "_q2", x, -4); Node(st, x, -6);
            Node(st + "_e1", x + 2, -6); Node(st + "_e2", x + 2, -4); Node(st + "_e3", x + 2, -2);
            Way(A(0, k), st + "_q1"); Way(st + "_q1", st + "_q2"); Way(st + "_q2", st);
            Way(st, st + "_e1"); Way(st + "_e1", st + "_e2"); Way(st + "_e2", st + "_e3"); Way(st + "_e3", A(0, k + 1));
        }
        var stations = new List<string>();
        for (int k = 1; k + 1 < cols; k += 2) { string st = "st" + (char)('A' + stations.Count); Loop(st, k); stations.Add(st); }
        var parking = new List<string>();
        void Park(string at, double x, double z) { string id = "park" + parking.Count; Spur(id, at, x, z); parking.Add(id); }
        for (int k = 0; k < cols; k++) Park(A(rows - 1, k), 2 * k, 2 * rows - 1);
        for (int r = 1; r <= rows - 2; r++) Park(A(r, 0), -1, 2 * r);
        for (int r = 1; r <= rows - 2 && parking.Count < fleet; r++) Park(A(r, cols - 1), 2 * cols - 1, 2 * r);

        c.Elements.Add(El("sink", "Sink"));
        foreach (string st in stations)
        {
            var q = El(st, "Queue"); q.Set("capacity", 100000); q.Set("location", st);
            c.Elements.Add(q); Connect(c, st, "sink");
        }
        for (int i = 0; i < cells.Count; i++)
        {
            var src = El("src" + i, "Source");
            src.Set("mode", "InterArrival");
            src.Set("interArrivalDistribution.strategyType", "Exponential");
            src.Set("interArrivalDistribution.exponentialRate", 1.0 / meanGap);
            c.Elements.Add(src);
            var o = El("o" + i, "Queue"); o.Set("capacity", 1); o.Set("location", cells[i]); o.Set("transportBy.team", "fleet");
            c.Elements.Add(o);
            Connect(c, "src" + i, "o" + i); Connect(c, "o" + i, stations[i % stations.Count]);
        }
        var t = new ResourceTeamConfig
        {
            Id = "fleet", Name = "fleet", ResourceOrder = "|distance", Travel = TravelKind.Network, Speed = 1, Traffic = true,
            ReturnHome = true, ParkingNodes = parking,
        };
        if (mode != null) t.TrafficDeadlocks = mode.Value;
        for (int i = 1; i <= fleet; i++) t.Members.Add(new ResourceMemberConfig { Name = "amr" + i, LoadTime = 2, UnloadTime = 2 });
        c.ResourceTeams.Add(t);
        return c;
    }

    static RunResults RunModel(SimulationConfig c, double warmup = 0) => RunModel(c, out _, warmup);

    static RunResults RunModel(SimulationConfig c, out TrafficControl traffic, double warmup = 0)
    {
        var clock = c.UseFixedSeed ? new SimClock(c.Seed) : new SimClock();
        var factory = new HeadlessModelFactory(clock, enableLogging: false);
        c.WarmupTime = warmup;
        factory.BuildModel(c);
        factory.StartModel();
        clock.AdvanceClock(c.MaxSimulationTime);
        traffic = factory.Space.Traffic;
        return RunResults.Capture(factory, "grid");
    }

    // A floor of two-way tracks, 20 × 12 nodes 1.5 apart: v vehicles from one home node, v / 2 origins over the floor
    // sending to 6 stations on its west edge.
    static SimulationConfig OpenFloor(int v, TrafficDeadlocks mode, double horizon = 3600)
    {
        const int cols = 20, rows = 12;
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 17, MaxSimulationTime = horizon };
        c.Network = new NetworkConfig { NodeCapacity = 1 };
        string N(int r, int k) => "g" + r + "_" + k;
        for (int r = 0; r < rows; r++)
            for (int k = 0; k < cols; k++)
            {
                c.Network.Nodes.Add(NetworkNodeConfig.Of(N(r, k), k * 1.5, 0, r * 1.5));
                if (k > 0) c.Network.Tracks.Add(NetworkTrackConfig.Of(N(r, k - 1), N(r, k), 1.5, true, TrackType.TravelPath));
                if (r > 0) c.Network.Tracks.Add(NetworkTrackConfig.Of(N(r - 1, k), N(r, k), 1.5, true, TrackType.TravelPath));
            }
        c.Elements.Add(El("sink", "Sink"));
        for (int i = 0; i < 6; i++)
        {
            var st = El("st" + i, "Queue"); st.Set("capacity", 100000); st.Set("location", N(1 + 2 * i, 0));
            c.Elements.Add(st); Connect(c, "st" + i, "sink");
        }
        for (int i = 0; i < Math.Max(1, v / 2); i++)
        {
            var src = El("src" + i, "Source");
            src.Set("mode", "InterArrival");
            src.Set("interArrivalDistribution.strategyType", "Exponential");
            src.Set("interArrivalDistribution.exponentialRate", 1.0 / 30);
            c.Elements.Add(src);
            var o = El("o" + i, "Queue"); o.Set("capacity", 100000); o.Set("location", N((i * 5) % rows, 4 + (i * 7) % (cols - 4))); o.Set("transportBy.team", "fleet");
            c.Elements.Add(o);
            Connect(c, "src" + i, "o" + i); Connect(c, "o" + i, "st" + (i % 6));
        }
        var t = new ResourceTeamConfig { Id = "fleet", Name = "fleet", ResourceOrder = "|distance", Travel = TravelKind.Network, Speed = 1.5, HomeNode = N(0, 0), Traffic = true, TrafficDeadlocks = mode };
        for (int i = 1; i <= v; i++) t.Members.Add(new ResourceMemberConfig { Name = "amr" + i, LoadTime = 2, UnloadTime = 2 });
        c.ResourceTeams.Add(t);
        return c;
    }

    static double Traffic(RunResults r, string metric) => r.Find(ResultScope.Traffic, "traffic")[metric];
    static double Delivered(RunResults r) => r.Find(ResultScope.Element, "sink")[ResultMetrics.Input];

    static void TestGridAvoidsWhereResolveForces()
    {
        foreach (int seed in new[] { 3, 11, 29 })
        {
            var resolve = RunModel(Grid(1, TrafficDeadlocks.Resolve, seed));
            var avoid = RunModel(Grid(1, TrafficDeadlocks.Avoid, seed));
            double forced = Traffic(resolve, ResultMetrics.DeadlocksResolved);
            Check(forced > 0, $"seed {seed}: Resolve forces its way through deadlocks at the cells ({forced})");
            Check(Traffic(avoid, ResultMetrics.DeadlocksResolved) == 0, $"seed {seed}: Avoid needs none ({Traffic(avoid, ResultMetrics.DeadlocksResolved)})");
            Check(Traffic(avoid, ResultMetrics.IdlePasses) == 0, $"seed {seed}: parked vehicles are off the routes: none driven past ({Traffic(avoid, ResultMetrics.IdlePasses)})");
            double dr = Delivered(resolve), da = Delivered(avoid);
            Check(da > 500 && da >= 0.9 * dr, $"seed {seed}: the fleet keeps delivering under Avoid ({da} against {dr} forced through)");
            Check(!avoid.Info.Deadlocked && avoid.Find(ResultScope.Model, "model")[ResultMetrics.Stalled] == 0, $"seed {seed}: the run neither deadlocks nor stalls");
        }

        // a floor of 22 × 14 aisle nodes with 36 vehicles, every cell with a load waiting
        var large = RunModel(Grid(1, TrafficDeadlocks.Avoid, 1, 3600, 25, 22, 14, 36));
        var largeResolve = RunModel(Grid(1, TrafficDeadlocks.Resolve, 1, 3600, 25, 22, 14, 36));
        Check(Traffic(large, ResultMetrics.DeadlocksResolved) == 0 && Traffic(largeResolve, ResultMetrics.DeadlocksResolved) > 0,
              $"36 vehicles on 22 × 14: none under Avoid ({Traffic(large, ResultMetrics.DeadlocksResolved)}), some forced under Resolve ({Traffic(largeResolve, ResultMetrics.DeadlocksResolved)})");
        Check(Delivered(large) >= 0.95 * Delivered(largeResolve), $"at the same throughput ({Delivered(large)} against {Delivered(largeResolve)})");

    }

    // A one-way ring of n nodes with a two-way spur off each; vehicle i goes from its spur half way round to another's
    // — and back, when asked.
    static (TrafficControl traffic, bool arrived) RingOf(int n, TrafficDeadlocks mode, bool andBack)
    {
        var clock = new SimClock(1);
        var net = new TransportNetwork();
        for (int i = 0; i < n; i++)
        {
            double a = 2 * Math.PI * i / n;
            net.AddNode("N" + i, 10 * Math.Cos(a), 0, 10 * Math.Sin(a)); net.AddNode("S" + i, 14 * Math.Cos(a), 0, 14 * Math.Sin(a));
        }
        for (int i = 0; i < n; i++) { net.AddTrack("N" + i, "N" + (i + 1) % n, 5, false); net.AddTrack("S" + i, "N" + i, 4, true); }
        var traffic = new TrafficControl(net, 1, 1);
        var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic) { Deadlocks = mode };
        var log = new List<(string, double)>();
        var cars = new List<TaskExecutor>();
        for (int i = 0; i < n; i++) cars.Add(Car(clock, model, "V" + i, "S" + i));
        Start(traffic, cars.ToArray());
        int half = Math.Max(2, n / 2);
        // the ring is asked for by every vehicle at once
        for (int i = 0; i < n; i++)
        {
            var v = cars[i]; string to = "S" + (i + half) % n, back = "S" + i;
            Schedule(clock, 0, () => v.Execute(andBack ? Go(clock, v.Name, log, to, back) : Go(clock, v.Name, log, to)));
        }
        clock.AdvanceClock(2000);
        bool arrived = Enumerable.Range(0, n).All(i => cars[i].Location == "S" + (andBack ? i : (i + half) % n) && cars[i].CurrentTask == null);
        return (traffic, arrived && traffic.HeldBack == 0);
    }

    static void TestRingsAtFullDemand()
    {
        for (int n = 3; n <= 8; n++)
        {
            var (resolve, there) = RingOf(n, TrafficDeadlocks.Resolve, false);
            Check(resolve.DeadlocksResolved >= 1 && there, $"ring of {n}: Resolve fills it and forces its way ({resolve.DeadlocksResolved})");
            var (avoid, all) = RingOf(n, TrafficDeadlocks.Avoid, false);
            Check(avoid.DeadlocksResolved == 0 && avoid.UncertifiedEntries == 0 && all,
                  $"ring of {n}: Avoid forces nothing ({avoid.DeadlocksResolved}), certifies every entry ({avoid.UncertifiedEntries}), all arrive ({all})");
            // and back: each sets off again as it arrives, the others not knowing where to
            var (twice, back) = RingOf(n, TrafficDeadlocks.Avoid, true);
            if (n > 3)
                Check(twice.DeadlocksResolved == 0 && twice.UncertifiedEntries == 0 && back, $"ring of {n}, there and back: nothing forced ({twice.DeadlocksResolved}), all back ({back})");
            else
                // Three vehicles on three nodes, each bound for a spur another still stands in: where a standing vehicle
                // goes next is not known in advance, and here no order is left once it is — counted, never hidden.
                Check(back && (twice.DeadlocksResolved == 0 || twice.UncertifiedEntries > 0),
                      $"ring of 3, there and back: all back; a forced resolution ({twice.DeadlocksResolved}) only after an uncertified entry ({twice.UncertifiedEntries})");
        }
    }

    // X is on both rings: X → A1 → A2 → X and X → B1 → B2 → X, a spur off each of the four other nodes. The vehicles of
    // ring A go to the spurs of ring B and back, those of B to A's: every route crosses X.
    static void TestRingsSharingANode()
    {

        foreach (var mode in new[] { TrafficDeadlocks.Resolve, TrafficDeadlocks.Avoid })
        {
            var clock = new SimClock(1);
            var net = new TransportNetwork();
            net.AddNode("X", 0, 0, 0);
            net.AddNode("A1", -5, 0, 5); net.AddNode("A2", -5, 0, -5); net.AddNode("B1", 5, 0, -5); net.AddNode("B2", 5, 0, 5);
            net.AddTrack("X", "A1", 5, false); net.AddTrack("A1", "A2", 5, false); net.AddTrack("A2", "X", 5, false);
            net.AddTrack("X", "B1", 5, false); net.AddTrack("B1", "B2", 5, false); net.AddTrack("B2", "X", 5, false);
            string[] ring = { "A1", "A2", "B1", "B2" };
            foreach (string r in ring) { net.AddNode("S" + r, r[0] == 'A' ? -9 : 9, 0, r[1] == '1' ? 5 : -5); net.AddTrack("S" + r, r, 3, true); }
            var traffic = new TrafficControl(net, 1, 1);
            var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic) { Deadlocks = mode };
            var log = new List<(string, double)>();
            var cars = new List<TaskExecutor>();
            string[] to = { "SB2", "SB1", "SA2", "SA1" };
            for (int i = 0; i < 4; i++) cars.Add(Car(clock, model, "V" + i, "S" + ring[i]));
            Start(traffic, cars.ToArray());
            for (int i = 0; i < 4; i++) { var v = cars[i]; string there = to[i], back = "S" + ring[i]; Schedule(clock, 0, () => v.Execute(Go(clock, v.Name, log, there, back, there, back))); }
            clock.AdvanceClock(3000);
            bool home = Enumerable.Range(0, 4).All(i => cars[i].Location == "S" + ring[i] && cars[i].CurrentTask == null);
            Check(home && log.Count == 16, $"{mode}: every vehicle makes its four trips ({log.Count} of 16)");
            if (mode == TrafficDeadlocks.Avoid)
                Check(traffic.DeadlocksResolved == 0 && traffic.UncertifiedEntries == 0, $"Avoid: nothing forced ({traffic.DeadlocksResolved}), every entry certified ({traffic.UncertifiedEntries})");
        }
    }

    // A one-way highway H0 → … → H9 → H0. The station's U loop leaves it at H3 (two approach cells, the bay) and comes
    // back at H4. Three vehicles are held at the bay and the approach cells for 40 each; a fourth comes for the bay
    // while they stand; four more drive laps of the highway past the station meanwhile.
    static void TestHeldInALoop()
    {

        var clock = new SimClock(1);
        var net = new TransportNetwork();
        for (int i = 0; i < 10; i++) { double a = 2 * Math.PI * i / 10; net.AddNode("H" + i, 16 * Math.Cos(a), 0, 16 * Math.Sin(a)); }
        for (int i = 0; i < 10; i++) net.AddTrack("H" + i, "H" + (i + 1) % 10, 4, false);
        net.AddNode("Q1", 30, 0, 0); net.AddNode("Q2", 34, 0, 0); net.AddNode("BAY", 38, 0, 0); net.AddNode("E1", 38, 0, 4);
        net.AddTrack("H3", "Q1", 4, false); net.AddTrack("Q1", "Q2", 4, false); net.AddTrack("Q2", "BAY", 4, false);
        net.AddTrack("BAY", "E1", 4, false); net.AddTrack("E1", "H4", 4, false);
        for (int i = 0; i < 8; i++) { net.AddNode("P" + i, 0, 0, 3 * i); net.AddTrack("P" + i, "H" + (i < 4 ? 0 : 6), 4, true); }
        var traffic = new TrafficControl(net, 1, 1);
        var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic) { Deadlocks = TrafficDeadlocks.Avoid };
        var log = new List<(string, double)>();
        var cars = new List<TaskExecutor>();
        for (int i = 0; i < 8; i++) cars.Add(Car(clock, model, "V" + i, "P" + i));
        Start(traffic, cars.ToArray());
        // the station's: to the bay, held there 40 (the two behind it stand on the approach cells), then home
        var served = new List<string>();
        for (int i = 0; i < 4; i++)
        {
            var v = cars[i]; string park = "P" + i; double at = i < 3 ? 0 : 30;
            Schedule(clock, at, () => v.Execute(new TaskSequence(TaskType.Process).Travel("BAY").Process(40).Callback(() => served.Add(v.Name)).Travel(park)));
        }
        // the others: three laps of the highway each, past the station's entry and exit
        for (int i = 4; i < 8; i++) { var v = cars[i]; string park = "P" + i; Schedule(clock, 5, () => v.Execute(Go(clock, v.Name, log, "H5", "H2", "H5", "H2", "H5", "H2", park))); }
        bool allThreeHeld = false, fourthOffTheLoop = false; int passedWhileHeld = 0, passedBefore = -1;
        for (double t = 1; t < 400; t += 1)
            Schedule(clock, t, () =>
            {
                bool held = traffic.NodeOccupancy("BAY") == 1 && traffic.NodeOccupancy("Q1") == 1 && traffic.NodeOccupancy("Q2") == 1;
                if (!held) return;
                allThreeHeld = true;
                int passes = log.Count(e => e.Item1.EndsWith("@H5") || e.Item1.EndsWith("@H2"));
                if (passedBefore < 0) passedBefore = passes;
                passedWhileHeld = passes - passedBefore;
                if (cars[3].CurrentTask != null && served.Count == 0 && cars[3].Location != "Q1" && cars[3].Location != "Q2") fourthOffTheLoop = true;
            });
        clock.AdvanceClock(1500);
        Check(allThreeHeld, "the bay and both approach cells are held at once");
        Check(passedWhileHeld >= 4, $"the highway keeps flowing past the loop while they stand ({passedWhileHeld} half laps ended meanwhile)");
        Check(fourthOffTheLoop, "the fourth vehicle for the bay waits outside the full loop");
        Check(served.Count == 4 && served.Take(3).SequenceEqual(new[] { "V0", "V1", "V2" }), $"all four are served, the first three in arrival order ({string.Join(",", served)})");
        Check(cars.Select((c, i) => c.Location == "P" + i && c.CurrentTask == null).All(b => b), "every vehicle ends at home (" + string.Join(", ", cars.Select(c => c.Name + "@" + c.Location)) + ")");
        Check(traffic.DeadlocksResolved == 0 && traffic.UncertifiedEntries == 0 && traffic.HeldBack == 0,
              $"nothing forced ({traffic.DeadlocksResolved}), every entry certified ({traffic.UncertifiedEntries})");
    }

    // P → A → B → Q one-way. V1 stands on B, its task holding it idle until V2 has been to B — as a robot waits, where
    // its task ended, for the charger a robot behind it has claimed. V2 comes from P for B.
    static (TrafficControl traffic, TaskExecutor v1, TaskExecutor v2, SimClock clock) HeldOnTheWay(ElementState holding, double patience)
    {
        var clock = new SimClock(1);
        var net = new TransportNetwork();
        net.AddNode("P", 0, 0, 0); net.AddNode("A", 10, 0, 0); net.AddNode("B", 20, 0, 0); net.AddNode("Q", 30, 0, 0);
        net.AddTrack("P", "A", 10, false); net.AddTrack("A", "B", 10, false); net.AddTrack("B", "Q", 10, false);
        var traffic = new TrafficControl(net, 1, 1) { Patience = patience };
        var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic) { Deadlocks = TrafficDeadlocks.Avoid };
        var v1 = Car(clock, model, "V1", "B"); var v2 = Car(clock, model, "V2", "P");
        Start(traffic, v1, v2);
        bool there = false;
        Schedule(clock, 0, () => v1.Execute(new TaskSequence(TaskType.Other).HoldUntil(() => there, holding).Travel("Q")));
        Schedule(clock, 1, () => v2.Execute(new TaskSequence(TaskType.Transport).Travel("B").Callback(() => { there = true; v1.Continue(); })));
        return (traffic, v1, v2, clock);
    }

    static void TestHeldIdleIsDrivenPast()
    {
        var (traffic, v1, v2, clock) = HeldOnTheWay(ElementState.IDLE, 600);
        clock.AdvanceClock(5000);
        Check(v2.Location == "B" && v1.Location == "Q" && v1.CurrentTask == null, $"V2 reaches B past V1, which then goes on (V1 {v1.Location}, V2 {v2.Location})");
        Check(traffic.DeadlocksResolved == 0 && traffic.UncertifiedEntries == 0 && traffic.IdlePasses == 1 && traffic.HeldBack == 0,
              $"driven past as an idle vehicle: nothing forced ({traffic.DeadlocksResolved}), nothing uncertified ({traffic.UncertifiedEntries}), one pass ({traffic.IdlePasses})");
        Check(traffic.LongestWait(clock.GetSimulationTime()) < 60, $"nobody waits long ({traffic.LongestWait(clock.GetSimulationTime())})");
    }

    static void TestPatienceWithAStander()
    {
        // the same, V1 held under a load (not idle): V2 stands behind it; its patience ends the wait, counted
        var (traffic, v1, v2, clock) = HeldOnTheWay(ResourceStates.HELD, 100);
        clock.AdvanceClock(90);
        Check(traffic.NodeOccupancy("A") == 1 && v2.CurrentState == ResourceStates.TRAFFIC_WAIT && traffic.DeadlocksResolved == 0, $"V2 waits behind the held vehicle ");
        clock.AdvanceClock(5000);
        Check(v2.Location == "B" && v1.Location == "Q", $"once its patience is over it is let through and both end their tasks (V1 {v1.Location}, V2 {v2.Location})");
        Check(traffic.DeadlocksResolved + traffic.UncertifiedEntries >= 1, $"counted: forced {traffic.DeadlocksResolved}, uncertified {traffic.UncertifiedEntries}");
        double longest = traffic.LongestWait(clock.GetSimulationTime());
        Check(longest >= 100 && longest < 130, $"the longest wait is reported ({longest})");

        // without patience the wait lasts — and is still reported
        var (forever, w1, w2, c2) = HeldOnTheWay(ResourceStates.HELD, 0);
        c2.AdvanceClock(5000);
        Check(forever.NodeOccupancy("A") == 1 && forever.DeadlocksResolved == 0 && forever.UncertifiedEntries == 0, $"patience 0: V2 waits for good");
        Check(forever.LongestWait(c2.GetSimulationTime()) > 4900, $"and the wait under way is reported ({forever.LongestWait(c2.GetSimulationTime())})");
    }

    static void TestWokenVehicleIsStillPassed()
    {
        // P → A → Q one-way, the spur S off A. V1 stands idle in S; V2 is on its way into S when V1 gets a task out.
        {
            var clock = new SimClock(1);
            var net = new TransportNetwork();
            net.AddNode("P", 0, 0, 0); net.AddNode("A", 10, 0, 0); net.AddNode("Q", 20, 0, 0); net.AddNode("S", 10, 0, 10);
            net.AddTrack("P", "A", 10, false); net.AddTrack("A", "Q", 10, false); net.AddTrack("A", "S", 10, true);
            var traffic = new TrafficControl(net, 1, 1);
            var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic) { Deadlocks = TrafficDeadlocks.Avoid };
            var log = new List<(string, double)>();
            var v1 = Car(clock, model, "V1", "S"); var v2 = Car(clock, model, "V2", "P");
            Start(traffic, v1, v2);
            Schedule(clock, 0, () => v2.Execute(Go(clock, "V2", log, "S")));
            Schedule(clock, 5, () => v1.Execute(Go(clock, "V1", log, "Q")));
            clock.AdvanceClock(200);
            Check(v1.Location == "Q" && v2.Location == "S", $"both arrive (V1 {v1.Location}, V2 {v2.Location})");
            Check(traffic.DeadlocksResolved == 0 && traffic.UncertifiedEntries == 0 && traffic.IdlePasses == 1,
                  $"V2 drives past V1, which has not moved yet: nothing forced ({traffic.DeadlocksResolved}), one pass ({traffic.IdlePasses})");
        }
        // A ring N0 → N1 → N2 → N0 with the spur S0 off N0: one vehicle starts on N0 bound for S0, the other in S0 bound
        // for N1 — the start places are a swap already.
        {
            var clock = new SimClock(1);
            var net = new TransportNetwork();
            net.AddNode("N0", 0, 0, 0); net.AddNode("N1", 10, 0, 0); net.AddNode("N2", 5, 0, 8); net.AddNode("S0", -8, 0, 0);
            net.AddTrack("N0", "N1", 10, false); net.AddTrack("N1", "N2", 10, false); net.AddTrack("N2", "N0", 10, false); net.AddTrack("S0", "N0", 8, true);
            var traffic = new TrafficControl(net, 1, 1);
            var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic) { Deadlocks = TrafficDeadlocks.Avoid };
            var v0 = Car(clock, model, "V0", "N0"); var v1 = Car(clock, model, "V1", "S0");
            Start(traffic, v0, v1);
            Schedule(clock, 0, () => v0.Execute(new TaskSequence(TaskType.Process).Process(3).Travel("S0")));
            Schedule(clock, 0, () => v1.Execute(new TaskSequence(TaskType.Process).Process(1).Travel("N1")));
            clock.AdvanceClock(200);
            Check(v0.Location == "S0" && v1.Location == "N1", $"both arrive (V0 {v0.Location}, V1 {v1.Location})");
            Check(traffic.DeadlocksResolved == 0 && traffic.UncertifiedEntries == 0, $"nothing forced ({traffic.DeadlocksResolved}), nothing uncertified ({traffic.UncertifiedEntries})");
        }
    }

    // A one-way ring R0 → … → R7 → R0 with a dead-end station S off R3 and a parking spur off each of five other nodes.
    // Five vehicles set off together for S, 10 of work each, and go home.
    static void TestConvoyToADeadEnd()
    {
        foreach (var mode in new[] { TrafficDeadlocks.Resolve, TrafficDeadlocks.Avoid })
        {
            var clock = new SimClock(1);
            var net = new TransportNetwork();
            for (int i = 0; i < 8; i++) { double a = 2 * Math.PI * i / 8; net.AddNode("R" + i, 10 * Math.Cos(a), 0, 10 * Math.Sin(a)); }
            for (int i = 0; i < 8; i++) net.AddTrack("R" + i, "R" + (i + 1) % 8, 5, false);
            net.AddNode("S", 20, 0, 20); net.AddTrack("S", "R3", 5, true);
            int[] at = { 4, 5, 6, 7, 0 };
            for (int i = 0; i < 5; i++) { net.AddNode("P" + i, 0, 0, i); net.AddTrack("P" + i, "R" + at[i], 5, true); }
            var traffic = new TrafficControl(net, 1, 1);
            var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic) { Deadlocks = mode };
            var served = new List<string>();
            var cars = new List<TaskExecutor>();
            for (int i = 0; i < 5; i++) cars.Add(Car(clock, model, "V" + i, "P" + i));
            Start(traffic, cars.ToArray());
            for (int i = 0; i < 5; i++)
            {
                var v = cars[i]; string park = "P" + i;
                Schedule(clock, 0, () => v.Execute(new TaskSequence(TaskType.Process).Travel("S").Process(10).Callback(() => served.Add(v.Name)).Travel(park)));
            }
            clock.AdvanceClock(2000);
            bool home = cars.Select((c, i) => c.Location == "P" + i && c.CurrentTask == null).All(b => b);
            Check(served.Count == 5 && home, $"{mode}: all five are served and go home ({served.Count})");
            if (mode == TrafficDeadlocks.Avoid)
                Check(traffic.DeadlocksResolved == 0 && traffic.UncertifiedEntries == 0, $"Avoid: nothing forced at the dead end ({traffic.DeadlocksResolved}), every entry certified ({traffic.UncertifiedEntries})");
            else
                Check(traffic.DeadlocksResolved >= 1, $"Resolve: the swap at the dead end is forced ({traffic.DeadlocksResolved})");
        }
    }

    static void TestGridOnManySeeds()
    {
        double forced = 0, uncertified = 0, least = double.MaxValue, delivered = 0, deliveredResolve = 0;
        for (int seed = 1; seed <= 30; seed++)
        {
            var avoid = RunModel(Grid(1, TrafficDeadlocks.Avoid, seed, 1800), out var traffic);
            var resolve = RunModel(Grid(1, TrafficDeadlocks.Resolve, seed, 1800));
            forced += traffic.DeadlocksResolved; uncertified += traffic.UncertifiedEntries;
            delivered += Delivered(avoid); deliveredResolve += Delivered(resolve);
            least = Math.Min(least, Delivered(avoid) / Delivered(resolve));
            Check(!avoid.Info.Deadlocked && avoid.Find(ResultScope.Model, "model")[ResultMetrics.Stalled] == 0, $"seed {seed}: the run neither deadlocks nor stalls");
        }
        Console.WriteLine($"  grid 6 x 4, 8 vehicles, 30 seeds: forced {forced}, uncertified {uncertified}, delivered / Resolve {delivered / deliveredResolve:F3} (least {least:F3})");
        Check(forced == 0 && uncertified == 0, $"no forced resolution ({forced}) and no uncertified entry ({uncertified}) on any seed");
        Check(delivered >= 0.97 * deliveredResolve && least >= 0.93, $"the throughput of Resolve: {delivered / deliveredResolve:F3} overall, {least:F3} at worst");
    }

    static void TestLargeFloor()
    {
        double forced = 0, uncertified = 0;
        for (int seed = 1; seed <= 5; seed++)
        {
            RunModel(Grid(1, TrafficDeadlocks.Avoid, seed, 7200, 25, 22, 14, 36), out var traffic);
            forced += traffic.DeadlocksResolved; uncertified += traffic.UncertifiedEntries;
            Check(traffic.DeadlocksResolved == 0, $"seed {seed}: no forced resolution in two hours ({traffic.DeadlocksResolved}; uncertified entries {traffic.UncertifiedEntries})");
        }
        var resolve = RunModel(Grid(1, TrafficDeadlocks.Resolve, 1, 7200, 25, 22, 14, 36), out var forcedThrough);
        var same = RunModel(Grid(1, TrafficDeadlocks.Avoid, 1, 7200, 25, 22, 14, 36));
        Console.WriteLine($"  floor 22 x 14, 36 vehicles, 5 seeds x 2 h: forced {forced}, uncertified {uncertified}; seed 1 delivered / Resolve {Delivered(same) / Delivered(resolve):F3} (Resolve forced {forcedThrough.DeadlocksResolved})");
        Check(uncertified <= 100, $"entries without a certificate are rare: {uncertified} in ten hours of 36 vehicles");
        Check(Delivered(same) >= 0.97 * Delivered(resolve) && forcedThrough.DeadlocksResolved > 0, $"at the throughput of Resolve ({Delivered(same)} against {Delivered(resolve)}), which forces {forcedThrough.DeadlocksResolved}");
    }

    // Every cell has a load waiting and more than a third of the aisle nodes are taken: the traffic cannot always be
    // scheduled to rest, entries are then made uncertified, and a deadlock can follow — counted.
    static void TestSaturatedFloor()
    {
        var avoid = RunModel(Grid(1, TrafficDeadlocks.Avoid, 1, 3600, 25, 12, 8, 36), out var traffic);
        var resolve = RunModel(Grid(1, TrafficDeadlocks.Resolve, 1, 3600, 25, 12, 8, 36), out var forcedThrough);
        Console.WriteLine($"  floor 12 x 8, 36 vehicles: forced {traffic.DeadlocksResolved} (Resolve {forcedThrough.DeadlocksResolved}), uncertified {traffic.UncertifiedEntries}, delivered / Resolve {Delivered(avoid) / Delivered(resolve):F3}");
        Check(traffic.DeadlocksResolved == 0 || traffic.UncertifiedEntries > 0, "a forced resolution only after an uncertified entry");
        Check(traffic.DeadlocksResolved <= 0.05 * forcedThrough.DeadlocksResolved, $"a small fraction of what Resolve forces ({traffic.DeadlocksResolved} against {forcedThrough.DeadlocksResolved})");
        Check(Delivered(avoid) >= 0.95 * Delivered(resolve), $"no less delivered ({Delivered(avoid)} against {Delivered(resolve)})");
        Check(!avoid.Info.Deadlocked && avoid.Find(ResultScope.Model, "model")[ResultMetrics.Stalled] == 0, "the run never hangs");
    }

    static void TestTwoWayFloorIsOutside()
    {
        var avoid = RunModel(OpenFloor(20, TrafficDeadlocks.Avoid, 1200), out var traffic);
        var resolve = RunModel(OpenFloor(20, TrafficDeadlocks.Resolve, 1200), out var forcedThrough);
        Console.WriteLine($"  two-way floor 20 x 12, 20 vehicles: forced {traffic.DeadlocksResolved} (Resolve {forcedThrough.DeadlocksResolved}), uncertified {traffic.UncertifiedEntries}, delivered / Resolve {Delivered(avoid) / Delivered(resolve):F3}");
        Check(traffic.NodesOutsideAvoidance().Count > 0, "its junctions are reported as outside what the avoidance covers");
        Check(traffic.DeadlocksResolved > 0 && traffic.UncertifiedEntries > 0, $"vehicles meet head-on: resolved and counted ({traffic.DeadlocksResolved}), after uncertified entries ({traffic.UncertifiedEntries})");
        Check(Delivered(avoid) >= 0.9 * Delivered(resolve) && !avoid.Info.Deadlocked, $"the run does not hang and delivers as with Resolve ({Delivered(avoid)} against {Delivered(resolve)})");
        // the one-way grid with spurs and loops is inside
        RunModel(Grid(1, TrafficDeadlocks.Avoid, 1, 60), out var grid);
        Check(grid.NodesOutsideAvoidance().Count == 0, $"the one-way grid with spurs and station loops is inside ({string.Join(",", grid.NodesOutsideAvoidance().Take(5))})");
    }

    static string Long(RunResults r)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var o in r.Objects)
            foreach (var m in o.Metrics) sb.Append(o.Scope).Append('|').Append(o.Id).Append('|').Append(m.Key).Append('=').Append(m.Value.ToString("R")).Append('\n');
        foreach (var s in r.Segments)
            sb.Append(s.From).Append('>').Append(s.To).Append(' ').Append(s.Capacity).Append(' ').Append(s.Traversals).Append(' ').Append(s.Waits).Append(' ')
              .Append(s.WaitTotal.ToString("R")).Append(' ').Append(s.OccupancyAvg.ToString("R")).Append('\n');
        return sb.ToString();
    }

    static void TestDeterminism()
    {
        foreach (var mode in new[] { TrafficDeadlocks.Resolve, TrafficDeadlocks.Avoid })
        {
            string a = Long(RunModel(Grid(1, mode, 5, 1500))), b = Long(RunModel(Grid(1, mode, 5, 1500))), other = Long(RunModel(Grid(1, mode, 6, 1500)));
            Check(a == b, $"{mode}: the same seed gives the same statistics, track by track");
            Check(a != other, $"{mode}: another seed gives another run");
        }
    }

    static void TestSpeedLoaded()
    {
        // empty at 2, loaded at 1 over 10: out in 5, back in 10
        double BackAt(Func<SimClock, TransportNetwork, ITravelModel> build)
        {
            var clock = new SimClock(1);
            var net = Line("A", "B");
            var v = new TaskExecutor("V", clock, ResourceMode.Spatial) { HomeNode = "A", TravelModel = build(clock, net) };
            v.Start();
            var item = new Item(0);
            double atB = double.NaN, back = double.NaN;
            Schedule(clock, 0, () => v.Execute(new TaskSequence(TaskType.Transport).Travel("B").Callback(() => atB = clock.GetSimulationTime())
                .Load(item, () => 0).Travel("A").Unload(item, () => 0).Callback(() => back = clock.GetSimulationTime())));
            clock.AdvanceClock(100);
            Near(atB, 5, "empty at the team's speed");
            return back;
        }
        Near(BackAt((c, net) => new NetworkTravel(net, 2) { SpeedLoaded = 1 }), 15, "network travel: loaded at the loaded speed");
        Near(BackAt((c, net) => new TrafficNetworkTravel(new NetworkTravel(net, 2) { SpeedLoaded = 1 }, new TrafficControl(net))), 15, "under traffic control");
        Near(BackAt((c, net) => new StraightTravel(net, 2) { SpeedLoaded = 1 }), 15, "straight travel");
        Near(BackAt((c, net) => new MatrixTravel(new DistanceMatrix().Set("A", "B", 10), 2) { SpeedLoaded = 1 }), 15, "matrix travel");
        Near(BackAt((c, net) => new NetworkTravel(net, 2)), 10, "not set: the team's speed both ways");

        // physical units: speeds per second, the turn time in seconds, converted to the model's unit (here a minute)
        var tc = new ResourceTeamConfig { Id = "t", Travel = TravelKind.Network, Units = ResourceUnits.Physical, Speed = 2, SpeedLoaded = 1.5, TurnTime = 3 };
        var inModel = ResourceBuild.InModelUnits(tc, 60);
        Near(inModel.Speed, 120, "speed per minute"); Near(inModel.SpeedLoaded, 90, "loaded speed per minute"); Near(inModel.TurnTime, 0.05, "turn time in minutes");
    }

    static void TestTurnTime()
    {
        var clock = new SimClock(1);
        var net = new TransportNetwork();
        net.AddNode("A", 0, 0, 0); net.AddNode("B", 10, 0, 0); net.AddNode("C", 10, 0, 10); net.AddNode("E", 20, 0, 0);
        net.AddTrack("A", "B", 10); net.AddTrack("B", "C", 10); net.AddTrack("B", "E", 10);
        var traffic = new TrafficControl(net, 1, 1);
        var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic) { TurnTime = 2 };
        var log = new List<(string, double)>();
        var v = Car(clock, model, "V", "A");
        Start(traffic, v);
        Schedule(clock, 0, () => v.Execute(Go(clock, "V", log, "C", "B", "E", "A")));
        Schedule(clock, 11, () =>
        {
            var leg = v.CurrentLeg;
            Check(leg != null && leg.SegmentIndex == 1 && leg.SegmentTurnTime == 2 && leg.SegmentStartTime == 12 && leg.SegmentEndTime == 22,
                  $"turning at B: the leg says when the track starts (turn {leg?.SegmentTurnTime}, start {leg?.SegmentStartTime})");
            Check(traffic.NodeOccupancy("B") == 1 && traffic.NodeOccupancy("C") == 1 && traffic.Occupancy("B", "C") == 1 && v.CurrentState == ResourceStates.TRAVELING_EMPTY,
                  "while it turns it stands on its node, the way ahead reserved");
        });
        Schedule(clock, 13, () => Check(traffic.NodeOccupancy("B") == 0, "turned, it left the node"));
        clock.AdvanceClock(200);
        Near(TimeOf(log, "V@C"), 22, "A → B straight off (no heading yet), 90° at B (2), B → C");
        Near(TimeOf(log, "V@B"), 36, "back from C: about-face 180° (4) + 10");
        Near(TimeOf(log, "V@E"), 48, "from B to E: 90° (2) + 10");
        Near(TimeOf(log, "V@A"), 72, "back to A: about-face (4), then straight through B: 20");
        Check(traffic.Waits == 0, "turning is not waiting");

        // no turn time: the same route in the travel time alone
        var clock2 = new SimClock(1);
        var t2 = new TrafficControl(net, 1, 1);
        var m2 = new TrafficNetworkTravel(new NetworkTravel(net, 1), t2);
        var log2 = new List<(string, double)>();
        var w = Car(clock2, m2, "W", "A");
        Start(t2, w);
        Schedule(clock2, 0, () => w.Execute(Go(clock2, "W", log2, "C", "B", "E", "A")));
        clock2.AdvanceClock(200);
        Near(TimeOf(log2, "W@A"), 60, "turns take no time by default");
    }

    static void TestSegmentStatistics()
    {
        // tracks only: V1 A → C at 0, V2 behind it at 1 (waits at A until 10)
        TrafficControl Follow(double warmup, out SimClock clock)
        {
            clock = new SimClock(1);
            var net = Line("A", "B", "C");
            var traffic = new TrafficControl(net);
            var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic);
            var log = new List<(string, double)>();
            var v1 = Car(clock, model, "V1", "A"); var v2 = Car(clock, model, "V2", "A");
            Start(traffic, v1, v2);
            var c = clock;
            Schedule(clock, 0, () => v1.Execute(Go(c, "V1", log, "C")));
            Schedule(clock, 1, () => v2.Execute(Go(c, "V2", log, "C")));
            if (warmup > 0) Element.ScheduleWarmup(clock, new IWarmupStatistics[] { traffic }, warmup);
            clock.AdvanceClock(100);
            return traffic;
        }
        var stats = Follow(0, out _).SegmentStatistics(100);
        Check(stats.Count == 2 && stats[0].From == "A" && stats[0].To == "B" && stats[1].From == "B" && stats[1].To == "C", "one row per track used, by node ids");
        Check(stats[0].Traversals == 2 && stats[0].Waits == 1 && stats[1].Traversals == 2 && stats[1].Waits == 0 && stats[0].Capacity == 1, "traversals and waits per track");
        Near(stats[0].WaitTotal, 9, "the wait for A–B");
        Near(stats[0].OccupancyAvg, 0.2, "A–B held 0 → 20 of 100 (a vehicle keeps its track until it enters the next)");
        Near(stats[1].OccupancyAvg, 0.2, "B–C held 10 → 30");

        var warm = Follow(15, out _).SegmentStatistics(100);
        Check(warm.Count == 2 && warm[0].Traversals == 0 && warm[0].Waits == 0 && warm[1].Traversals == 1, "after a warm-up at 15: only what happened since");
        Near(warm[0].OccupancyAvg, 5.0 / 85, "A–B held 15 → 20 of the 85 observed");
        Near(warm[1].OccupancyAvg, 15.0 / 85, "B–C held 15 → 30");

        // nodes reserved: a track is held only while a vehicle is on it
        var clock3 = new SimClock(1);
        var net3 = Line("A", "B", "C");
        var t3 = new TrafficControl(net3, 1, 1);
        var m3 = new TrafficNetworkTravel(new NetworkTravel(net3, 1), t3);
        var v = Car(clock3, m3, "V", "A");
        Start(t3, v);
        Schedule(clock3, 0, () => v.Execute(new TaskSequence(TaskType.Transport).Travel("B").Delay(30).Travel("C")));
        clock3.AdvanceClock(100);
        var s3 = t3.SegmentStatistics(100);
        Near(s3[0].OccupancyAvg, 0.1, "A–B: the 10 of the drive, not the 30 standing at B");
    }

    static void TestTrafficMetricPaths()
    {
        var cfg = Grid(1, TrafficDeadlocks.Resolve, 3, 1200);
        var clock = new SimClock(cfg.Seed);
        var f = new HeadlessModelFactory(clock, enableLogging: false);
        f.BuildModel(cfg);
        f.StartModel();
        clock.AdvanceClock(cfg.MaxSimulationTime);
        var r = RunResults.Capture(f, "grid");
        double forced = r.Find(ResultScope.Traffic, "traffic")[ResultMetrics.DeadlocksResolved];

        // a study / optimiser metric
        var m = Study.MetricOf("forced", "traffic.deadlocks_resolved");
        Check(m.Scope == MetricScope.Traffic && m.Statistic == ResultMetrics.DeadlocksResolved, "traffic.<statistic> is a traffic metric");
        Check(MetricCatalog.Read(m, r) == forced, $"read from the run's results ({MetricCatalog.Read(m, r)} = {forced})");
        Check(MetricCatalog.Problem(m, r) == null, "a known statistic of the traffic: no problem");
        string typo = MetricCatalog.Problem(Study.MetricOf("x", "traffic.deadlock_resolved"), r);
        Check(typo != null && typo.Contains(ResultMetrics.DeadlocksResolved), "a misspelt one names the statistics: " + typo);
        foreach (string s in MetricCatalog.TrafficStatistics)
            Check(MetricCatalog.Problem(Study.MetricOf("s", "traffic." + s), r) == null, $"traffic.{s} is readable");

        // a KPI display record: a tile with a target of 0, lower is better
        var d = SimuLean.Results.Live.KpiDisplay.Parse("traffic.deadlocks_resolved: label=\"Forced deadlock resolutions\" target=0 better=lower");
        Check(SimuLean.Results.Live.KpiDisplayCheck.Problem(d.Name, f) == null, "the display path resolves in a model with traffic control");
        Check(SimuLean.Results.Live.MetricPath.TryParse(d.Name, null, out var p) && p.Scope == ResultScope.Traffic && p.Read(r) == forced,
              "the tile reads the run's value");
        Check(p.ToString() == "traffic.deadlocks_resolved", "and names it back as written: " + p);
        Check(d.StatusOf(forced) == (forced == 0 ? SimuLean.Results.Live.KpiStatus.Good : SimuLean.Results.Live.KpiStatus.Bad), "on target only at 0");
        Check(SimuLean.Results.Live.MetricPath.TryParse("traffic.idle_passes", null, out var ip) && ip.Read(r) >= 0, "idle_passes read");
        Check(SimuLean.Results.Live.MetricPath.TryParse("traffic.uncertified_entries", null, out var ue) && ue.Read(r) >= 0, "uncertified_entries read");

        // without traffic control: refused, naming why
        var plain = new SimulationConfig { UseFixedSeed = true, Seed = 3, MaxSimulationTime = 100 };
        var psrc = new ElementConfig("src", "Source", "src");
        psrc.Set("mode", "InterArrival");
        plain.Elements.Add(psrc);
        plain.Elements.Add(new ElementConfig("sink", "Sink", "sink"));
        plain.Connections.Add(new ConnectionConfig("src", "sink", "General"));
        var pc = new SimClock(3);
        var pf = new HeadlessModelFactory(pc, enableLogging: false);
        pf.BuildModel(plain);
        string none = SimuLean.Results.Live.KpiDisplayCheck.Problem("traffic.waits", pf);
        Check(none != null && none.Contains("traffic control"), "a model without traffic control: " + none);
        pf.StartModel();
        pc.AdvanceClock(100);
        string noneMetric = MetricCatalog.Problem(m, RunResults.Capture(pf, "plain"));
        Check(noneMetric != null && noneMetric.Contains("traffic control"), "the study metric too: " + noneMetric);
    }

    static void TestResults()    {
        var reserved = RunModel(Grid(1, TrafficDeadlocks.Avoid, 3, 1200));
        var o = reserved.Find(ResultScope.Traffic, "traffic");
        Check(o.TryGet(ResultMetrics.IdlePasses, out _) && o.TryGet(ResultMetrics.UncertifiedEntries, out _) && o.TryGet(ResultMetrics.WaitMax, out _) && o.Metrics.Count == 6, "nodes reserved: waits, wait_total, deadlocks_resolved, idle_passes, uncertified_entries and wait_max");
        Check(reserved.Segments.Count > 20 && reserved.Segments.All(s => s.Traversals > 0 || s.Waits > 0 || s.OccupancyAvg > 0), $"a row per track used ({reserved.Segments.Count})");
        Check(reserved.Segments.Sum(s => s.Waits) == (int)o[ResultMetrics.Waits] && Math.Abs(reserved.Segments.Sum(s => s.WaitTotal) - o[ResultMetrics.WaitTotal]) < 1e-6,
              "the tracks' waits add up to the traffic's");
        Check(reserved.Segments.All(s => s.OccupancyAvg >= 0 && s.OccupancyAvg <= s.Capacity + 1e-9), "a track's mean occupancy is within its capacity when nothing is forced");
        var table = reserved.ToSegmentsTable();
        Check(table.Name == "segments" && table.RowCount == reserved.Segments.Count
              && table.Columns.SequenceEqual(new[] { "from", "to", "capacity", "traversals", "waits", "wait_total", "occupancy_avg" }), "the segments table");
        // the traffic and the tracks are not statistics of the model's objects: the long table has no row per track
        Check(reserved.ToLongTable().RowCount == reserved.Objects.Sum(x => x.Metrics.Count), "tracks are a table of their own");

        var plain = RunModel(Grid(0, null, 3, 1200));
        var po = plain.Find(ResultScope.Traffic, "traffic");
        Check(!po.TryGet(ResultMetrics.IdlePasses, out _) && po.Metrics.Count == 3, "nodes not reserved: the traffic keeps its three statistics");

        // a result set: its table, JSON and the store give the rows back
        var set = new ResultSet { Name = "traffic", Model = "grid" };
        set.Runs.Add(new ResultRun { Scenario = "base", Replication = 1, Seed = 3, Results = reserved });
        var st = set.SegmentsTable();
        Check(st.RowCount == reserved.Segments.Count && set.Tables().Any(t => t.Name == "segments"), "the set's segments table, among its tables");
        var back = ResultSetJson.Deserialize(ResultSetJson.Serialize(set));
        Check(Long(back.Runs[0].Results) == Long(reserved), "JSON round trip keeps the statistics and the tracks");
        var empty = new ResultSet { Name = "none" };
        empty.Runs.Add(new ResultRun { Scenario = "base", Replication = 1, Results = new RunResults() });
        Check(!ResultSetJson.Serialize(empty).Contains("\"segments\"") && !empty.Tables().Any(t => t.Name == "segments"), "a run without traffic has no segments");

        string dir = Path.Combine(Path.GetTempPath(), "simulean_traffictests_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new SimuLean.Data.ProjectDatabase(Path.Combine(dir, "project.db"));
            var store = new ResultStore(db);
            var loaded = store.Load(store.Save(set));
            var a = reserved.Segments; var b = loaded.Runs[0].Results.Segments;
            Check(a.Count == b.Count && Enumerable.Range(0, a.Count).All(i => a[i].From == b[i].From && a[i].To == b[i].To && a[i].Capacity == b[i].Capacity
                  && a[i].Traversals == b[i].Traversals && a[i].Waits == b[i].Waits && a[i].WaitTotal == b[i].WaitTotal && a[i].OccupancyAvg == b[i].OccupancyAvg),
                  "the results store gives the tracks back");
            db.Dispose();
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    static void TestSettings()
    {
        var model = Grid(1, null, 3, 600);
        var team = model.ResourceTeams[0];
        var offered = ModelParameterCatalog.ForTeam(team);
        ParameterInfo Find(IReadOnlyList<ParameterInfo> list, string key) => list.FirstOrDefault(p => (p.ConfigKey ?? p.Key) == key);
        Check(Find(offered, "speedLoaded") != null && Find(offered, "turnTime") != null && Find(offered, "trafficDeadlocks") != null,
              "a network team offers its loaded speed, turn time and deadlock mode");
        Check(ModelParameterCatalog.Undecided(model).Count == 0, "every key of the model is decided: " + string.Join("; ", ModelParameterCatalog.Undecided(model)));
        team.Set("trafficDeadlocks", "Avoid"); team.Set("speedLoaded", 0.8); team.Set("turnTime", 1.5);
        Check(team.TrafficDeadlocks == TrafficDeadlocks.Avoid && team.SpeedLoaded == 0.8 && team.TurnTime == 1.5, "written by path");
        bool refused = false;
        try { team.Set("trafficDeadlocks", "Ignore"); } catch (Exception) { refused = true; }
        Check(refused, "an unknown deadlock mode fails when written");
        var matrixTeam = new ResourceTeamConfig { Id = "m", Travel = TravelKind.Matrix };
        var mo = ModelParameterCatalog.ForTeam(matrixTeam);
        Check(Find(mo, "speedLoaded") != null && Find(mo, "turnTime") == null && Find(mo, "trafficDeadlocks") == null,
              "a matrix team offers the loaded speed, not the traffic keys");

        // the built model carries them
        var clock = new SimClock(1);
        var factory = new HeadlessModelFactory(clock, enableLogging: false);
        factory.BuildModel(model);
        var travel = factory.Executors[0].TravelModel as TrafficNetworkTravel;
        Check(travel != null && travel.Deadlocks == TrafficDeadlocks.Avoid && travel.TurnTime == 1.5 && travel.Network.SpeedLoaded == 0.8
              && factory.Space.Traffic.NodeCapacity == 1, "the built team travels with them");

        // the defaults written out are the defaults: the same run as with nothing set
        var implicitDefaults = Grid(0, null, 7, 1500);
        var written = Grid(0, TrafficDeadlocks.Resolve, 7, 1500);
        written.ResourceTeams[0].SpeedLoaded = 0; written.ResourceTeams[0].TurnTime = 0;
        foreach (var n in written.Network.Nodes) n.Capacity = 0;
        foreach (var tr in written.Network.Tracks) tr.Capacity = 0;
        Check(Long(RunModel(implicitDefaults)) == Long(RunModel(written)), "defaults written out change nothing");
        // and a track capacity equal to the network's is the network's
        var same = Grid(0, null, 7, 1500);
        foreach (var tr in same.Network.Tracks) tr.Capacity = 1;
        Check(Long(RunModel(implicitDefaults)) == Long(RunModel(same)), "a track's capacity equal to the network's changes nothing");
    }

    static void TestNetworkFactors()
    {
        var model = Grid(0, TrafficDeadlocks.Resolve, 3, horizon: 600);
        var keys = ModelParameterCatalog.ForNetwork(model).Select(p => p.Key).ToList();
        Check(keys.Contains("nodeCapacity") && keys.Contains("segmentCapacity"), "the network's own keys: " + string.Join(", ", keys));
        Check(ModelParameterCatalog.ForNetwork(model, "a0_0").Select(p => p.Key).SequenceEqual(new[] { "capacity" }), "a node's capacity (its coordinates are structural)");
        Check(ModelParameterCatalog.ForNetwork(model, "a0_0-a0_1").Select(p => p.Key).OrderBy(k => k).SequenceEqual(new[] { "bidirectional", "capacity", "length", "type" }),
              "a track's capacity, length, direction and type");
        Check(ModelParameterCatalog.Undecided(model).All(k => !k.StartsWith("network.")), "every network key is decided");
        var study = new Study(model) { Threads = 1, RunTime = 600 }
            .Factor("network:network.nodeCapacity", "0", "1").Factor("network:a0_0-a0_1.capacity", "0", "2").Factor("network:a1_1.capacity", "0", "1");
        study.Metric("passes", "traffic.idle_passes").Metric("waited", "traffic.wait_total");
        var check = study.Check();
        Check(check.Ok && study.ScenarioCount == 8, "the factors check and make 8 scenarios: " + string.Join(" | ", check.Errors));
        var set = study.Run();
        Check(set.Runs.All(r => r.Error == null), "every scenario runs: " + string.Join(" | ", set.Runs.Where(r => r.Error != null).Select(r => r.Error)));
        double Of(string level, string metric) => set.Runs.Where(r => r.Scenario.Contains("network:network.nodeCapacity=" + level)).Sum(r => r.Metrics[metric]);
        Check(Of("0", "passes") == 0 && Of("0", "waited") != Of("1", "waited"),
              $"nodeCapacity 1 reserves the nodes: time waited {Of("0", "waited")} → {Of("1", "waited")}, idle passes {Of("1", "passes")}");
        var applied = model.Clone();
        var p = (ConfigParameter)new Study(model).ParameterOf("network:a0_0-a0_1.capacity", "0", "3");
        p.Apply(applied, new Candidate(new SearchSpace().Add(p.Variable)).SetNumber(0, 3), 0);
        Check(applied.Network.Tracks.Find(t => t.From == "a0_0" && t.To == "a0_1").Capacity == 3, "a track's capacity written back");
        string x = new Study(model).Factor("network:a0_0.x", "0", "1").Validate();
        Check(x != null && x.Contains("is structural"), "a node's coordinate is refused naming why: " + x);
        string old = new Study(model).Factor("AMR Network.nodeCapacity", "0", "1").Validate();
        Check(old != null && old.Contains("network:network.nodeCapacity"), "the scene object's name points to the network scope: " + old);
    }
}
