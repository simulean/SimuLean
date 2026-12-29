// Standalone tests of traffic on the network beyond the track-only case of resourcetests (traffic zones and their
// validation floors — AMR crossings, narrow aisles, a one-lane bridge — in Zones.cs; ways a planner chose in Ways.cs): a track's own capacity, node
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

static partial class Program
{
    static int passed, failed;

    static void Check(bool cond, string what)
    {
        if (cond) passed++;
        else { failed++; Console.WriteLine("  FAIL: " + what); }
    }

    static void Near(double actual, double expected, string what, double tol = 1e-9)
        => Check(Math.Abs(actual - expected) <= tol, $"{what}: expected {expected}, got {actual}");

    static string only;

    static int Main(string[] args)
    {
        only = args.Length > 0 ? args[0] : null;   // (a part of a test's name: only those)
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
        Run("A 22 × 14 floor with station loops and 36 vehicles over two hours on 5 seeds: a forced resolution only after an uncertified entry, and few of both", TestLargeFloor);
        Run("A saturated floor (36 vehicles on 12 × 8): a forced resolution only after an uncertified entry, and few of them", TestSaturatedFloor);
        Run("A floor of two-way tracks is outside the guarantee: reported, and every deadlock counted", TestTwoWayFloorIsOutside);
        Run("Ways a planner chose, any valid ones: avoidance forces nothing where it forces nothing with the shortest", TestAvoidanceWithAnyWays);
        Run("The same seed gives the same run; another seed another", TestDeterminism);
        Run("Speed when loaded: network (with and without traffic), matrix and straight travel; physical units", TestSpeedLoaded);
        Run("Turn time: 90° and 180° at a node, none straight on; the node is held while turning; a bidirectional vehicle reverses without turning", TestTurnTime);
        Run("Track statistics: traversals, waits, time waited, mean occupancy; restarted by the warm-up", TestSegmentStatistics);
        Run("Results: the segments table, idle_passes only where nodes are reserved, JSON and store round trip", TestResults);
        Run("Traffic counts are study metrics and KPI display paths (traffic.deadlocks_resolved with a target of 0)", TestTrafficMetricPaths);
        Run("Settings: the team's traffic keys are parameters of a network team; defaults written out change nothing", TestSettings);
        Run("The network's capacities and traffic patience are study factors (network scope): nodeCapacity, trafficPatience, a node's, a track's; coordinates are structural", TestNetworkFactors);
        Run("Vehicle length: a vehicle holds the nodes its body and gap cover, gives each up as its tail clears it; the follower stops nose to tail", TestVehicleBody);
        Run("Vehicle length with Avoid: two bodies meeting in a one-way block — the second waits outside, every entry certified", TestBodiesInABlock);
        Run("Vehicle length with Avoid: on rings at full demand and the one-way grid a forced resolution only after an uncertified entry", TestBodiesStayCertified);
        Run("Level crossings: a crane's legs close them, vehicles wait (CROSSING_WAIT), the crane waits for one to clear, no vehicle stops on one", TestLevelCrossing);
        Run("A crane waiting for a crossing to clear closes none of its move's free crossings meanwhile", TestWaitingCraneClosesNothingElse);
        Run("A wait cycle through a crane's closure (vehicle at its closed crossing, crane waiting for a vehicle behind it) is found and resolved", TestKnotThroughACraneIsResolved);
        Run("A vehicle locked out by the crane that waits for it takes its way round; one that waits for a crane at work does not", TestVehicleLockedOutByTheCraneItServes);
        Run("A crane that waits for its stretch of rail stands for good only while the whole rail does", TestCraneWaitingForANeighbourStandsOnlyWhileTheRailDoes);
        Run("Vehicle length, gap, crossings and legs: keys by path, catalog, errors, defaults change nothing, a study factor", TestBodyAndCrossingSettings);
        Run("A wait cycle through a step across an open crossing is found: head-on, Resolve forces it, Avoid lets the held-back vehicle in; both arrive", TestKnotThroughACrossingIsResolved);
        Run("Re-routing: a vehicle whose way meets a closed crossing takes the other lane round it, counted", TestRerouteAroundAClosedCrossing);
        Run("Re-routing over a track longer than the way it avoids: it takes the track's own time and distance, also when it is taken on the way", TestRerouteOverALongTrack);
        Run("Re-routing: with no way round it waits at the crossing (CROSSING_WAIT) and goes when it opens; the retry time looks again", TestRerouteWaitsWithNoAlternative);
        Run("Re-routing: a crossing opening and closing again does not swing a vehicle back and forth", TestRerouteDoesNotOscillate);
        Run("Re-routing: a vehicle queued at a branch behind one waiting at a closed crossing takes the other lane once it opens", TestRerouteFromAQueue);
        Run("Re-routing under Avoid with crossings toggling: every lap done, a forced resolution only after an uncertified entry", TestRerouteKeepsCertification);
        Run("Re-routing settings and results: keys, a study factor, reroutes per member and team only where a team re-routes", TestRerouteSettingsAndResults);
        Run("Following a riding element: a vehicle bound for a crane's platform follows it when the crane moves before it arrives", TestVehicleFollowsTheRidingPlatform);
        Run("Following a riding element: the crane moving back and forth re-targets the vehicle once per move, and it delivers", TestFollowingDoesNotOscillate);
        Run("Following a riding element: loads go through the links; settings and results (retargets only where a team follows)", TestFollowingSettingsAndResults);
        Run("Traffic zones: long vehicles entering and leaving one station loop through a zone of capacity 1 force nothing; the capacity holds; every vehicle gets its turns", TestZoneOnALoop);
        Run("Traffic zones: settings by path and as study factors, errors, results traffic.zone:<id>:<statistic>, defaults change nothing", TestZoneSettingsAndResults);
        Run("Traffic zones at an AMR grid's crossings (boxes of four nodes): the capacity holds, every vehicle finishes; boxes of capacity 3 keep every entry certified, boxes of capacity 1 few uncertified", TestZonesAtAmrCrossings);
        Run("Avoid's careful play lets a vehicle into a zone only when it can drive through it: the entries it cannot certify on an AMR grid and a bridge with bodies stay few", TestCarefulPlayDrivesThroughZones);
        Run("Traffic zones on a block of narrow aisles (one vehicle working in an aisle at a time): the capacity holds, every vehicle finishes; with a waiting bay off the ring at each mouth Avoid certifies every entry", TestZonesInNarrowAisles);
        Run("A two-way stretch inside a traffic zone of capacity 1 is no head-on risk for the network check (simulean_validate)", TestZoneOfCapacityOneCoversItsTwoWayTracks);
        Run("A traffic zone on a one-lane bridge used both ways: the capacity holds, nobody meets head-on, every vehicle finishes", TestZoneOnAOneLaneBridge);
        Run("Traffic zones: a wait under way at the warm-up counts from it; one ended by a preemption counts up to it", TestZoneWaitStatistics);
        Run("Traffic zones, edge cases: zones that touch or share nodes, a bridge of capacity 2, a vehicle working or standing idle in a zone", TestZoneEdgeCases);
        Run("Work that comes in the instant a vehicle sets off to park: it has not left", TestWorkInTheInstantItParks);
        Run("More urgent work while a cut move drives to its node goes first", TestMoreUrgentWhileItsMoveIsCut);
        Run("A vehicle taken while it waits where it stands has driven nothing", TestTakenBeforeItLeft);
        Run("Batch with a period: with the free ones off duty, urgent work takes a busy vehicle at once", TestStoppedMemberIsNobodyFree);
        Run("A cycle of waits that closes at a closed crossing is opened, whoever waits last", TestKnotAtACrossing);
        Run("A move cut short on its way over a crossing ends past it", TestCutPastACrossing);
        Run("A vehicle whose break begins as its task ends is driven past, like one stopped later", TestBreakThatBeginsAtTheEnd);
        Run("A move taken back does not fill a zone over its capacity", TestTakenBackIntoAZone);
        Run("A wait that ends because the move does is counted", TestWaitCutShort);
        Run("The times of the track it is on after a stop, for whoever plans", TestTrackTimesAfterAStop);
        Run("A first move taken back leaves no heading", TestHeadingTakenBack);
        Run("A vehicle does not go back on a level crossing that closed as it left", TestNotBackOnAClosedCrossing);
        Run("Two cranes on one crossing: the knot is opened when the one that works leaves", TestKnotWithTwoRailUsers);
        Run("A vehicle that a stop leaves with nothing to do is driven past at once", TestDrivenPastWhoeverTheStopLeavesFree);
        Run("The times of a track given during a stop", TestTrackGivenDuringAStop);
        EndOfRunTests();
        Run("The traffic started again listens to each vehicle once", TestTrafficStartedAgain);
        Run("After a break that began with its last delivery a member takes the work that waits, however the team gives it out", TestWorkBeforeTheWalkHome);
        Run("The loads in the model with a stopped station, and with a carrier that stays with its load", TestLoadsInTheModel);
        Run("A vehicle that stands with its body over a level crossing is told of", TestStandingOverACrossing);
        Run("Moves cut short at random: every load arrives and nothing stays held", TestCutShortAtRandom);
        Console.WriteLine($"\n{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    static void Run(string name, Action test)
    {
        if (only != null && name.IndexOf(only, StringComparison.OrdinalIgnoreCase) < 0) return;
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
                                 int cols = 6, int rows = 4, int fleet = 8, double spurLength = -1)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = seed, MaxSimulationTime = horizon };
        c.Network = new NetworkConfig { NodeCapacity = nodeCapacity };
        string A(int r, int k) => "a" + r + "_" + k;
        void Node(string id, double x, double z) => c.Network.Nodes.Add(NetworkNodeConfig.Of(id, x, 0, z));
        void Way(string from, string to) => c.Network.Tracks.Add(NetworkTrackConfig.Of(from, to, -1, false, TrackType.TravelPath));
        void Spur(string id, string at, double x, double z) { Node(id, x, z); c.Network.Tracks.Add(NetworkTrackConfig.Of(id, at, spurLength, true, TrackType.TravelPath)); }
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
    static (TrafficControl traffic, bool arrived) RingOf(int n, TrafficDeadlocks mode, bool andBack, double body = 0, double spur = 4)
    {
        var clock = new SimClock(1);
        var net = new TransportNetwork();
        for (int i = 0; i < n; i++)
        {
            double a = 2 * Math.PI * i / n;
            net.AddNode("N" + i, 10 * Math.Cos(a), 0, 10 * Math.Sin(a)); net.AddNode("S" + i, 14 * Math.Cos(a), 0, 14 * Math.Sin(a));
        }
        for (int i = 0; i < n; i++) { net.AddTrack("N" + i, "N" + (i + 1) % n, 5, false); net.AddTrack("S" + i, "N" + i, spur, true); }
        var traffic = new TrafficControl(net, 1, 1);
        var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic) { Deadlocks = mode };
        var log = new List<(string, double)>();
        var cars = new List<TaskExecutor>();
        for (int i = 0; i < n; i++) cars.Add(Car(clock, model, "V" + i, "S" + i));
        if (body > 0) foreach (var v in cars) traffic.SetBody(v, body, 0);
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
    static (TrafficControl traffic, TaskExecutor v1, TaskExecutor v2, SimClock clock) HeldOnTheWay(ElementState holding, double patience, double releaseAt = -1)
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
        if (releaseAt >= 0) Schedule(clock, releaseAt, () => { there = true; v1.Continue(); });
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

        // a wait that ended before the patience did leaves nothing to happen behind it
        var (free, front, behind, c3) = HeldOnTheWay(ResourceStates.HELD, 100000, releaseAt: 50);
        c3.AdvanceClock(40);
        Check(behind.CurrentState == ResourceStates.TRAFFIC_WAIT && c3.PendingEventCount > 0, "it waits, and its patience counts");
        c3.AdvanceClock(1000);
        Check(behind.Location == "B" && front.Location == "Q" && free.DeadlocksResolved + free.UncertifiedEntries == 0, "it goes on when the way is clear");
        Check(c3.PendingEventCount == 0, $"and nothing is left to happen for its patience ({c3.PendingEventCount})");

        // another way tried meanwhile, and not free either: the patience it had goes on
        {
            var clock4 = new SimClock(1);
            var net = new TransportNetwork();
            net.AddNode("P", 0, 0, 0); net.AddNode("A", 10, 0, 0); net.AddNode("B", 20, 0, 0); net.AddNode("Q", 30, 0, 0); net.AddNode("D", 10, 0, 10);
            net.AddTrack("P", "A", 10, false); net.AddTrack("A", "B", 10, false); net.AddTrack("B", "Q", 10, false); net.AddTrack("A", "D", 10, false); net.AddTrack("D", "B", 14, false);
            var t4 = new TrafficControl(net, 1, 1) { Patience = 100 };
            var by = new TrafficNetworkTravel(new NetworkTravel(net, 1), t4) { Deadlocks = TrafficDeadlocks.Avoid };
            var ahead = Car(clock4, by, "V1", "B"); var waits = Car(clock4, by, "V2", "P"); var aside = Car(clock4, by, "V3", "D");
            Start(t4, ahead, waits, aside);
            foreach (var v in new[] { ahead, aside }) Schedule(clock4, 0, () => v.Execute(new TaskSequence(TaskType.Other).HoldUntil(() => false, ResourceStates.HELD)));
            Schedule(clock4, 1, () => waits.Execute(new TaskSequence(TaskType.Transport).Travel("B")));
            bool asked = false;
            Schedule(clock4, 50, () => { var m = t4.MoverOf(waits, waits.CurrentLeg); asked = m != null && m.IsWaiting; m?.ChangeWay(new[] { "A", "D", "B" }, _ => { }); });
            clock4.AdvanceClock(60);
            Check(asked && waits.CurrentState == ResourceStates.TRAFFIC_WAIT, "it waits still, its other way taken too");
            clock4.AdvanceClock(5000);
            Check(waits.Location == "B" && t4.DeadlocksResolved + t4.UncertifiedEntries >= 1, $"and its patience ends the wait ({waits.Location}, {t4.DeadlocksResolved} + {t4.UncertifiedEntries})");
        }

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
            Check(traffic.DeadlocksResolved == 0 || traffic.UncertifiedEntries > 0, $"seed {seed}: a forced resolution only after an entry without a certificate ({traffic.DeadlocksResolved}; uncertified entries {traffic.UncertifiedEntries})");
        }
        var resolve = RunModel(Grid(1, TrafficDeadlocks.Resolve, 1, 7200, 25, 22, 14, 36), out var forcedThrough);
        var same = RunModel(Grid(1, TrafficDeadlocks.Avoid, 1, 7200, 25, 22, 14, 36));
        Console.WriteLine($"  floor 22 x 14, 36 vehicles, 5 seeds x 2 h: forced {forced}, uncertified {uncertified}; seed 1 delivered / Resolve {Delivered(same) / Delivered(resolve):F3} (Resolve forced {forcedThrough.DeadlocksResolved})");
        // over 480 seeds: a forced one in a run of eight, 20 uncertified entries a run on average; the same with two other generators
        Check(uncertified <= 400, $"entries without a certificate are rare: {uncertified} in ten hours of 36 vehicles");
        Check(forced <= 5 && forced < 0.1 * forcedThrough.DeadlocksResolved, $"and forced resolutions rarer: {forced} in ten hours, where Resolve forces {forcedThrough.DeadlocksResolved} in two");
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

        // either end first: the about-faces are reversals (no turn), the 90° turns as before
        var clock3 = new SimClock(1);
        var t3 = new TrafficControl(net, 1, 1);
        var m3 = new TrafficNetworkTravel(new NetworkTravel(net, 1), t3) { TurnTime = 2, Bidirectional = true };
        var log3 = new List<(string, double)>();
        var u = Car(clock3, m3, "U", "A");
        Start(t3, u);
        Schedule(clock3, 0, () => u.Execute(Go(clock3, "U", log3, "C", "B", "E", "A")));
        clock3.AdvanceClock(200);
        Near(TimeOf(log3, "U@C"), 22, "bidirectional: 90° at B (2) as before");
        Near(TimeOf(log3, "U@B"), 32, "bidirectional: backs out of C without turning round (0) + 10");
        Near(TimeOf(log3, "U@E"), 44, "bidirectional: from B to E, 90° (2) + 10");
        Near(TimeOf(log3, "U@A"), 64, "bidirectional: back to A without turning round, straight through B: 20");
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

        string onTeam = MetricCatalog.Problem(Study.MetricOf("x", $"team:{cfg.ResourceTeams[0].Name}.traffic.deadlocks_resolved"), r);
        Check(onTeam != null && onTeam.Contains("write 'traffic.deadlocks_resolved'"), "written on a team, it says how it is written: " + onTeam);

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
        Check(!po.TryGet(ResultMetrics.IdlePasses, out _) && po.Metrics.Count == 4, "nodes not reserved: the traffic has no more than its four statistics");
        double most = po[ResultMetrics.WaitMax], mean = po[ResultMetrics.WaitTotal] / po[ResultMetrics.Waits];
        Check(po[ResultMetrics.Waits] > 1 && most > 0 && most >= mean - 1e-9 && most <= po[ResultMetrics.WaitTotal] + 1e-9, $"with nodes not reserved the longest wait is told too: {most:0.###}, of a mean of {mean:0.###}");
        Check(MetricCatalog.Read(Study.MetricOf("w", "traffic.wait_max"), plain) == most
              && SimuLean.Results.Live.MetricPath.TryParse("traffic.wait_max", null, out var wp) && wp.Read(plain) == most, "a study metric and a tile read it");
        var one = Grid(0, null, 3, 1200);
        one.ResourceTeams[0].Members.RemoveRange(1, one.ResourceTeams[0].Members.Count - 1);
        var alone = RunModel(one).Find(ResultScope.Traffic, "traffic");
        Check(alone[ResultMetrics.Waits] == 0 && alone[ResultMetrics.WaitMax] == 0, "one vehicle waits for nobody: 0");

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
        Check(ModelParameterCatalog.ForNetwork(model, "a0_0-a0_1").Select(p => p.Key).OrderBy(k => k).SequenceEqual(new[] { "bidirectional", "capacity", "length", "maxSpeed", "type" }),
              "a track's capacity, length, direction, type and speed limit");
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
        // the traffic's patience: a network key, built into the model's traffic control
        Check(keys.Contains("trafficPatience"), "trafficPatience is a network key");
        var patient = model.Clone();
        var pp = (ConfigParameter)new Study(model).ParameterOf("network:network.trafficPatience", "0", "120");
        pp.Apply(patient, new Candidate(new SearchSpace().Add(pp.Variable)).SetNumber(0, 45), 0);
        Check(patient.Network.TrafficPatience == 45, "the patience written back: " + patient.Network.TrafficPatience);
        var built = new HeadlessModelFactory(new SimClock(1));
        built.BuildModel(patient);
        Check(built.Space.Traffic.Patience == 45, "the model's traffic control waits that long: " + built.Space.Traffic.Patience);
        var none = new HeadlessModelFactory(new SimClock(1));
        none.BuildModel(model.Clone());
        Check(none.Space.Traffic.Patience == 0, "no patience by default");
    }

    // ── vehicle bodies and level crossings ───────────────────────────────

    // A line A … F, 10 apart, nodes reserved. V1 (from B) and V2 (from A) both drive to F; each is 14.5 long and keeps a
    // gap of 2: it holds the nodes within 16.5 behind it, so V2 can follow only 16.5 behind V1 and stops two nodes short
    // of it (20 apart, not 10). Point vehicles stop on adjacent nodes.
    static void TestVehicleBody()
    {
        (TrafficControl traffic, TaskExecutor v1, TaskExecutor v2, List<(string, double)> log, SimClock clock) Setup(double length, double gap)
        {
            var clock = new SimClock(1);
            var net = Line("A", "B", "C", "D", "E", "F");
            var traffic = new TrafficControl(net, 1, 1);
            var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic);
            var v1 = Car(clock, model, "V1", "B"); var v2 = Car(clock, model, "V2", "A");
            traffic.SetBody(v1, length, gap); traffic.SetBody(v2, length, gap);
            var log = new List<(string, double)>();
            Start(traffic, v1, v2);
            // (the leader stays at work at F: an idle one would be driven past)
            Schedule(clock, 0, () => v1.Execute(Go(clock, "V1", log, "F").Delay(1000)));
            Schedule(clock, 0, () => v2.Execute(Go(clock, "V2", log, "F")));
            return (traffic, v1, v2, log, clock);
        }
        string Held(TrafficControl t, TaskExecutor v) => string.Join(",", t.NodesHeldBy(v));

        var (traffic, v1, v2, log, clock) = Setup(14.5, 2);
        Near(traffic.ReachOf(v1), 16.5, "its reach is its length and its gap");
        Schedule(clock, 5, () =>
        {
            Check(Held(traffic, v1) == "B,C", "driving off B its body still covers B: " + Held(traffic, v1));
            Check(v2.CurrentState == ResourceStates.TRAFFIC_WAIT, "the follower waits for B");
        });
        Schedule(clock, 17, () =>
        {
            Check(Held(traffic, v1) == "C,D", "B given up once the tail and the gap cleared it (16.5 on): " + Held(traffic, v1));
            Check(v2.CurrentState == ResourceStates.TRAVELING_EMPTY, "the follower set off then");
        });
        clock.AdvanceClock(200);
        Check(TimeOf(log, "V1@F") == 40 && double.IsNaN(TimeOf(log, "V2@F")), "the leader is at F, the follower still on its way");
        Check(Held(traffic, v1) == "E,F" && Held(traffic, v2) == "C,D", $"they stand nose to tail: V1 on F over E, V2 on D over C ({Held(traffic, v1)} / {Held(traffic, v2)})");
        Check(v2.CurrentState == ResourceStates.TRAFFIC_WAIT && traffic.DeadlocksResolved == 0, "the follower waits for E, nothing forced");
        Check(Math.Abs(traffic.TotalWait - 16.5) < 1e-6, $"it waited only for the leader's body to clear B ({traffic.TotalWait})");
        clock.AdvanceClock(2000);
        Check(TimeOf(log, "V2@F") > 1000 && Held(traffic, v2) == "E,F", "once the leader has gone the follower reaches F: " + Held(traffic, v2));

        var (points, p1, p2, plog, pclock) = Setup(0, 0);
        pclock.AdvanceClock(200);
        Check(Held(points, p1) == "F" && Held(points, p2) == "E", $"points stop on adjacent nodes ({Held(points, p1)} / {Held(points, p2)})");

        // a gap alone keeps the distance too, a stop pauses the release with the drive, an error names the vehicle
        var (gapOnly, g1, g2, _, gclock) = Setup(0, 12);
        gclock.AdvanceClock(200);
        Check(Held(gapOnly, g1) == "E,F" && Held(gapOnly, g2) == "C,D", $"a gap of 12 alone keeps them 20 apart too ({Held(gapOnly, g1)} / {Held(gapOnly, g2)})");
        bool refused = false;
        try { gapOnly.SetBody(g1, -1, 0); } catch (ArgumentException e) { refused = e.Message.Contains("V1"); }
        Check(refused, "a negative length fails naming the vehicle");
    }

    // Two vehicles with bodies 1.5 tracks long meet in a 2 × 2 one-way block (P → Q → R → S → P, 2 apart): V1 comes in at R
    // bound out past Q, V2 comes in at P bound out past R. Once both were in the block each would need the node under the
    // other's body: Avoid keeps V2 out until V1 is through — nothing forced, every entry certified. Resolve lets it in.
    static void TestBodiesInABlock()
    {
        foreach (var mode in new[] { TrafficDeadlocks.Avoid, TrafficDeadlocks.Resolve })
        {
            var clock = new SimClock(1);
            var net = new TransportNetwork();
            net.AddNode("P", 0, 0, 0); net.AddNode("Q", 2, 0, 0); net.AddNode("R", 2, 0, 2); net.AddNode("S", 0, 0, 2);
            net.AddTrack("P", "Q", 2, false); net.AddTrack("Q", "R", 2, false); net.AddTrack("R", "S", 2, false); net.AddTrack("S", "P", 2, false);
            net.AddNode("R0", 4, 0, 2); net.AddNode("R00", 6, 0, 2); net.AddTrack("R00", "R0", 2, false); net.AddTrack("R0", "R", 2, false);
            net.AddNode("E0", -2, 0, 0); net.AddNode("E00", -4, 0, 0); net.AddTrack("E00", "E0", 2, false); net.AddTrack("E0", "P", 2, false);
            net.AddNode("O1", 2, 0, -2); net.AddNode("O11", 2, 0, -4); net.AddTrack("Q", "O1", 2, false); net.AddTrack("O1", "O11", 2, false);
            net.AddNode("O2", 2, 0, 4); net.AddNode("O22", 2, 0, 6); net.AddTrack("R", "O2", 2, false); net.AddTrack("O2", "O22", 2, false);
            var traffic = new TrafficControl(net, 1, 1);
            var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic) { Deadlocks = mode };
            var v1 = Car(clock, model, "V1", "R00"); var v2 = Car(clock, model, "V2", "E00");
            traffic.SetBody(v1, 3, 0); traffic.SetBody(v2, 3, 0);
            var log = new List<(string, double)>();
            Start(traffic, v1, v2);
            Schedule(clock, 0, () => v1.Execute(Go(clock, "V1", log, "O11")));
            Schedule(clock, 2.5, () => v2.Execute(Go(clock, "V2", log, "O22")));
            clock.AdvanceClock(200);
            Check(log.Count == 2, $"{mode}: both get through ({log.Count})");
            if (mode == TrafficDeadlocks.Avoid)
                Check(traffic.DeadlocksResolved == 0 && traffic.UncertifiedEntries == 0 && TimeOf(log, "V2@O22") > TimeOf(log, "V1@O11"),
                      $"Avoid: V2 waits outside, nothing forced ({traffic.DeadlocksResolved}), every entry certified ({traffic.UncertifiedEntries})");
            else
                Check(traffic.DeadlocksResolved > 0, $"Resolve: the two meet in the block and one is let through by force ({traffic.DeadlocksResolved})");
        }
    }

    // With bodies the guarantee is the same theorem — a forced resolution only after an uncertified entry — on rings at full
    // demand (each vehicle holds the ring node behind it: a ring holds half as many moving) and on the one-way grid. Where
    // the floor is dense, fewer entries can be certified: the look-ahead does not replay what follows once a vehicle
    // standing at work leaves, and bodies hold more nodes. The rates are printed.
    static void TestBodiesStayCertified()
    {
        int ringForced = 0, ringUncertified = 0;
        for (int n = 4; n <= 8; n++)
            foreach (bool andBack in new[] { false, true })
            {
                var (avoid, all) = RingOf(n, TrafficDeadlocks.Avoid, andBack, body: 5.5, spur: 6);
                ringForced += avoid.DeadlocksResolved; ringUncertified += avoid.UncertifiedEntries;
                Check(all && (avoid.DeadlocksResolved == 0 || avoid.UncertifiedEntries > 0),
                      $"ring of {n}{(andBack ? ", there and back" : "")} with bodies: all arrive ({all}); a forced resolution ({avoid.DeadlocksResolved}) only after an uncertified entry ({avoid.UncertifiedEntries})");
            }
        Console.WriteLine($"  rings of 4 to 8 at full demand with bodies: forced {ringForced}, uncertified {ringUncertified}");
        // the one-way grid, every vehicle 2.5 long with a gap of 0.5 (the node behind it held: nodes are 2 apart), its cells
        // and parking places spurs 3.5 long (a vehicle in one is clear of the aisle)
        double forced = 0, uncertified = 0, delivered = 0, points = 0, resolveForced = 0;
        for (int seed = 1; seed <= 10; seed++)
        {
            var cfg = Grid(1, TrafficDeadlocks.Avoid, seed, 1800, spurLength: 3.5);
            cfg.ResourceTeams[0].VehicleLength = 2.5; cfg.ResourceTeams[0].VehicleGap = 0.5;
            var r = RunModel(cfg, out var traffic);
            forced += traffic.DeadlocksResolved; uncertified += traffic.UncertifiedEntries; delivered += Delivered(r);
            points += Delivered(RunModel(Grid(1, TrafficDeadlocks.Avoid, seed, 1800, spurLength: 3.5)));
            var rc = Grid(1, TrafficDeadlocks.Resolve, seed, 1800, spurLength: 3.5);
            rc.ResourceTeams[0].VehicleLength = 2.5; rc.ResourceTeams[0].VehicleGap = 0.5;
            RunModel(rc, out var resolved);
            resolveForced += resolved.DeadlocksResolved;
            Check(traffic.DeadlocksResolved == 0 || traffic.UncertifiedEntries > 0, $"seed {seed}: a forced resolution only after an uncertified entry");
            Check(!r.Info.Deadlocked && r.Find(ResultScope.Model, "model")[ResultMetrics.Stalled] == 0, $"seed {seed}: the run neither deadlocks nor stalls");
        }
        Console.WriteLine($"  grid 6 x 4 with bodies, 10 seeds: Avoid forced {forced}, uncertified {uncertified}; Resolve forced {resolveForced}; delivered / points {delivered / points:F3}");
        Check(forced < resolveForced, $"Avoid forces fewer than Resolve ({forced} against {resolveForced})");
        Check(delivered > 0.5 * points, $"the floor keeps working with bodies ({delivered} against {points} with points)");
    }

    // A one-way loop of two lanes along z (x = 30 up, x = 40 down, nodes 10 apart) crosses a crane rail along x at z = 0:
    // nodes X1 and X2 are its level crossings. Three AGVs 14.5 long with a gap of 2 drive laps. A crane with land legs at
    // −12 … −10 and 10 … 12 from its position starts at x = −20 (its legs clear of both) and, as soon as an AGV holds X1,
    // is sent to x = 35 (between its legs both lanes pass under it) and then to x = 100.
    static SimulationConfig CrossingModel(bool avoid = true)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 1000 };
        c.Network = new NetworkConfig { NodeCapacity = 1 };
        void Node(string id, double x, double z) => c.Network.Nodes.Add(NetworkNodeConfig.Of(id, x, 0, z));
        void Way(string a, string b) => c.Network.Tracks.Add(NetworkTrackConfig.Of(a, b, -1, false, TrackType.TravelPath));
        string U(int i) => i == 4 ? "X1" : "U" + i;
        string D(int i) => i == 4 ? "X2" : "D" + i;
        for (int i = 0; i <= 8; i++) { Node(U(i), 30, -40 + 10 * i); Node(D(i), 40, -40 + 10 * i); }
        for (int i = 0; i < 8; i++) { Way(U(i), U(i + 1)); Way(D(i + 1), D(i)); }
        Way("U8", "D8"); Way("D0", "U0");
        Node("Rm20", -20, 0); Node("R35", 35, 0); Node("R100", 100, 0);
        var agv = new ResourceTeamConfig
        {
            Id = "AGVs", Name = "AGVs", Travel = TravelKind.Network, Speed = 2, Traffic = true,
            TrafficDeadlocks = avoid ? TrafficDeadlocks.Avoid : TrafficDeadlocks.Resolve, VehicleLength = 14.5, VehicleGap = 2,
        };
        foreach (var (name, home) in new[] { ("agv1", "U0"), ("agv2", "D6"), ("agv3", "D2") })
            agv.Members.Add(new ResourceMemberConfig { Name = name, HomeNode = home });
        var crane = new ResourceTeamConfig { Id = "Cranes", Name = "Cranes", Travel = TravelKind.Axes, AxisSpeed = new double[] { 1, 0, 0 } };
        crane.Members.Add(new ResourceMemberConfig { Name = "sts1", HomeNode = "Rm20" });
        crane.Set("rail.gap", 20.0);
        crane.Set("rail.crossings", new List<string> { "X1", "X2" });
        crane.Set("rail.legs", new double[] { -12, -10, 10, 12 });
        c.ResourceTeams.Add(agv);
        c.ResourceTeams.Add(crane);
        return c;
    }

    static void TestLevelCrossing()
    {
        var cfg = CrossingModel();
        var clock = new SimClock(1);
        var f = new HeadlessModelFactory(clock, enableLogging: false);
        f.BuildModel(cfg);
        f.StartModel();
        var traffic = f.Space.Traffic;
        var x1 = traffic.CrossingAt("X1"); var x2 = traffic.CrossingAt("X2");
        Check(x1 != null && x2 != null && traffic.ReservesNodes, "the rail's crossings are declared on the traffic, reserved");
        var crane = f.Executors.First(e => e.Name == "sts1");
        var rail = crane.Rail;
        Check(rail.Crossings.Count == 2 && rail.LegsOf(crane).SequenceEqual(new double[] { -12, -10, 10, 12 }), "the rail has its crossings and legs");
        Check(!x1.IsClosed && !x2.IsClosed, "the crane's legs start clear of both crossings");
        var agvs = f.Executors.Where(e => e.Name.StartsWith("agv")).ToList();
        Check(agvs.All(a => Math.Abs(traffic.ReachOf(a) - 16.5) < 1e-9), "the AGVs' reach is their length and gap");
        var log = new List<(string, double)>();
        foreach (var a in agvs)
        {
            var v = a;
            var t = new TaskSequence(TaskType.Transport);
            for (int lap = 0; lap < 4; lap++) t.Travel("U8").Travel("D0");
            t.Callback(() => log.Add((v.Name + "@done", clock.GetSimulationTime())));
            v.Execute(t);
        }
        bool sent = false, craneWaited = false, agvWaited = false;
        int onClosed = 0, stoppedOnCrossing = 0, samples = 0;
        double craneSentAt = double.NaN;
        void Watch()
        {
            samples++;
            if (!sent && x1.Vehicles > 0)
            {
                sent = true; craneSentAt = clock.GetSimulationTime();
                var t = new TaskSequence(TaskType.Transport).Travel("R35").Travel("R100");
                t.Callback(() => log.Add(("crane@done", clock.GetSimulationTime())));
                crane.Execute(t);
            }
            if (crane.CurrentState == ResourceStates.CROSSING_WAIT) craneWaited = true;
            if (agvs.Any(a => a.CurrentState == ResourceStates.CROSSING_WAIT)) agvWaited = true;
            // a crane moving with a leg over a crossing: no vehicle on it
            if (crane.CurrentState == ResourceStates.TRAVELING_EMPTY)
                foreach (var c in rail.CrossingsOf(crane)) if (c.Vehicles > 0) onClosed++;
            // keep clear: a vehicle that waits holds no crossing
            foreach (var a in agvs)
                if ((a.CurrentState == ResourceStates.TRAFFIC_WAIT || a.CurrentState == ResourceStates.CROSSING_WAIT)
                    && traffic.NodesHeldBy(a).Any(n => n == "X1" || n == "X2")) stoppedOnCrossing++;
            if (clock.GetSimulationTime() < 900) Schedule(clock, clock.GetSimulationTime() + 0.25, Watch);
        }
        Schedule(clock, 0, Watch);
        clock.AdvanceClock(cfg.MaxSimulationTime);
        Check(sent && craneWaited, $"the crane, sent while an AGV held X1 (at {craneSentAt}), waited for the crossing to clear (CROSSING_WAIT)");
        Check(agvWaited, "AGVs waited at a crossing the crane's legs closed (CROSSING_WAIT)");
        Check(onClosed == 0, $"no vehicle on a crossing while the crane's moving legs covered it ({onClosed} of {samples} samples)");
        Check(stoppedOnCrossing == 0, $"no waiting vehicle stood on a crossing ({stoppedOnCrossing})");
        Check(log.Count(e => e.Item1.EndsWith("@done")) == 4 && crane.Location == "R100", "every AGV made its laps, the crane reached x = 100");
        Check(traffic.DeadlocksResolved == 0 && traffic.UncertifiedEntries == 0, $"nothing forced ({traffic.DeadlocksResolved}), nothing uncertified ({traffic.UncertifiedEntries})");
        Check(!x1.IsClosed && !x2.IsClosed, "at x = 100 the legs are clear of both crossings again");
        Check(traffic.DescribeWaits().Length >= 0 && rail.Describe().Contains("sts1"), "the diagnostics read");

        // the waits feed the state shares: team metrics and KPI display paths
        var r = RunResults.Capture(f, "crossing");
        foreach (string team in new[] { "AGVs", "Cranes" })
        {
            string path = $"team:{team}.state:CROSSING_WAIT";
            var m = Study.MetricOf(team, path);
            Check(MetricCatalog.Problem(m, r) == null && MetricCatalog.Read(m, r) > 0, $"{path} is a metric, above 0 ({MetricCatalog.Read(m, r)})");
            Check(SimuLean.Results.Live.MetricPath.TryParse(path, null, out var p) && p.Read(r) > 0, $"{path} is a display path");
        }
    }

    static void TestBodyAndCrossingSettings()
    {
        var model = Grid(1, TrafficDeadlocks.Avoid, 3, 600);
        var team = model.ResourceTeams[0];
        var offered = ModelParameterCatalog.ForTeam(team);
        ParameterInfo Find(IReadOnlyList<ParameterInfo> list, string key) => list.FirstOrDefault(p => (p.ConfigKey ?? p.Key) == key);
        Check(Find(offered, "vehicleLength") != null && Find(offered, "vehicleGap") != null, "a network team offers its vehicle length and gap");
        Check(Find(ModelParameterCatalog.ForTeam(new ResourceTeamConfig { Id = "m", Travel = TravelKind.Matrix }), "vehicleLength") == null, "a matrix team does not");
        team.Set("vehicleLength", 1.5); team.Set("vehicleGap", 0.5); team.Set("members[0].vehicleLength", 3.0);
        Check(team.VehicleLength == 1.5 && team.VehicleGap == 0.5 && team.Members[0].VehicleLength == 3.0, "written by path");
        var cranes = CrossingModel().ResourceTeams[1];
        Check(cranes.Rail.Crossings.SequenceEqual(new[] { "X1", "X2" }) && cranes.Rail.Legs.Length == 4, "rail.crossings and rail.legs by path");
        cranes.Set("members[0].legs", new double[] { -5, 5 });
        Check(cranes.Members[0].Legs.SequenceEqual(new double[] { -5, 5 }), "members[i].legs by path");
        Check(ModelParameterCatalog.Undecided(model).Count == 0 && ModelParameterCatalog.Undecided(CrossingModel()).Count == 0,
              "every key is decided: " + string.Join("; ", ModelParameterCatalog.Undecided(CrossingModel())));

        // the built team carries them: the member's own length goes first
        var f = new HeadlessModelFactory(new SimClock(1), enableLogging: false);
        f.BuildModel(model);
        var traffic = f.Space.Traffic;
        Check(Math.Abs(traffic.ReachOf(f.Executors[0]) - 3.5) < 1e-9 && Math.Abs(traffic.ReachOf(f.Executors[1]) - 2.0) < 1e-9,
              $"reach: the member's own length + gap, else the team's ({traffic.ReachOf(f.Executors[0])}, {traffic.ReachOf(f.Executors[1])})");
        var mf = new HeadlessModelFactory(new SimClock(1), enableLogging: false);
        var withOwnLegs = CrossingModel();
        withOwnLegs.ResourceTeams[1].Set("members[0].legs", new double[] { -3, 3 });
        mf.BuildModel(withOwnLegs);
        var sts = mf.Executors.First(e => e.Name == "sts1");
        Check(sts.Rail.LegsOf(sts).SequenceEqual(new double[] { -3, 3 }), "a member's own legs go before the team's");

        // errors name what is wrong
        string Error(Action<SimulationConfig> change)
        {
            var c = CrossingModel(); change(c);
            try { new HeadlessModelFactory(new SimClock(1), enableLogging: false).BuildModel(c); return null; }
            catch (Exception e) { return e.Message; }
        }
        string e1 = Error(c => c.ResourceTeams[1].Set("rail.crossings", new List<string> { "nowhere" }));
        Check(e1 != null && e1.Contains("nowhere") && e1.Contains("rail.crossings"), "a crossing that is no node: " + e1);
        string e2 = Error(c => c.ResourceTeams[1].Set("rail.legs", new double[] { 1, 2, 3 }));
        Check(e2 != null && e2.Contains("pairs"), "legs not in pairs: " + e2);
        string e3 = Error(c => c.ResourceTeams[1].Set("rail.legs", new double[] { 2, 1 }));
        Check(e3 != null && e3.Contains("leg 1"), "a leg running backwards: " + e3);

        // the defaults written out change nothing
        var implicitDefaults = Grid(1, TrafficDeadlocks.Avoid, 7, 1500);
        var written = Grid(1, TrafficDeadlocks.Avoid, 7, 1500);
        written.ResourceTeams[0].VehicleLength = 0; written.ResourceTeams[0].VehicleGap = 0;
        foreach (var m in written.ResourceTeams[0].Members) m.VehicleLength = 0;
        Check(Long(RunModel(implicitDefaults)) == Long(RunModel(written)), "vehicle length and gap 0 change nothing");

        // as study factors
        var study = new Study(Grid(1, TrafficDeadlocks.Avoid, 3, 600)) { Threads = 1, RunTime = 600 }.Factor("team:fleet.vehicleLength", "0", "2.5");
        study.Metric("waited", "traffic.wait_total");
        var check = study.Check();
        Check(check.Ok && study.ScenarioCount == 2, "vehicleLength is a study factor: " + string.Join(" | ", check.Errors));
        var set = study.Run();
        Check(set.Runs.All(x => x.Error == null) && set.Runs[0].Metrics["waited"] != set.Runs[1].Metrics["waited"],
              "the two levels run and differ: " + string.Join(" | ", set.Runs.Select(x => x.Error ?? x.Metrics["waited"].ToString())));
    }

    // Two vehicles meet head-on on a two-way line L0 – L1 – X – R1 – R0 whose middle node X is a level crossing, open (no
    // rail closes it). A step onto X reserves the way past it (keep clear): each vehicle waits for the node beyond X, which
    // the other holds, while its next track and node are free. The cycle (Resolve) and the "nothing else can move" look
    // (Avoid: a held-back vehicle goes in) must follow the whole step, or the two wait for good.
    static void TestKnotThroughACrossingIsResolved()
    {
        foreach (var mode in new[] { TrafficDeadlocks.Resolve, TrafficDeadlocks.Avoid })
            foreach (double body in new[] { 0.0, 12.0 })
            {
                var clock = new SimClock(1);
                var net = Line("L0", "L1", "X", "R1", "R0");
                var traffic = new TrafficControl(net, 1, 1);
                traffic.DeclareCrossing("X");
                var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic) { Deadlocks = mode };
                var a = Car(clock, model, "A", "L0"); var b = Car(clock, model, "B", "R0");
                if (body > 0) { traffic.SetBody(a, body, 0); traffic.SetBody(b, body, 0); }
                var log = new List<(string, double)>();
                Start(traffic, a, b);
                Schedule(clock, 0, () => a.Execute(Go(clock, "A", log, "R0")));
                Schedule(clock, 0, () => b.Execute(Go(clock, "B", log, "L0")));
                clock.AdvanceClock(1000);
                string what = $"{mode}, body {body}";
                Check(!double.IsNaN(TimeOf(log, "A@R0")) && !double.IsNaN(TimeOf(log, "B@L0")),
                      $"{what}: both arrive (A {TimeOf(log, "A@R0")}, B {TimeOf(log, "B@L0")}); waits: {traffic.DescribeWaits()}");
                if (mode == TrafficDeadlocks.Resolve)
                    Check(traffic.DeadlocksResolved > 0, $"{what}: the cycle is found and forced ({traffic.DeadlocksResolved})");
            }
    }

    // ── re-routing round closed crossings ────────────────────────────────

    sealed class Gate : ICrossingUser
    {
        public void CrossingClear(LevelCrossing crossing) { }
        public bool AwaitsCrossings(List<LevelCrossing> into) => false;
    }

    // Two one-way lanes from S to E: A (S → A1 → X1 → A2 → E, 10 a track) and the longer B (S → B1 → X2 → B2 → E, 15 a
    // track); X1 and X2 level crossings closed and opened by hand. Back from E to S by R (20 a track), for laps.
    static (TransportNetwork net, TrafficControl traffic, TrafficNetworkTravel model) TwoLanes(TrafficDeadlocks mode = TrafficDeadlocks.Resolve, bool reroute = true)
    {
        var net = new TransportNetwork();
        net.AddNode("S", 0, 0, 0); net.AddNode("E", 40, 0, 0);
        net.AddNode("A1", 10, 0, 5); net.AddNode("X1", 20, 0, 5); net.AddNode("A2", 30, 0, 5);
        net.AddNode("B1", 10, 0, -5); net.AddNode("X2", 20, 0, -5); net.AddNode("B2", 30, 0, -5);
        net.AddNode("R1", 30, 0, 20); net.AddNode("R2", 10, 0, 20);
        net.AddTrack("S", "A1", 10, false); net.AddTrack("A1", "X1", 10, false); net.AddTrack("X1", "A2", 10, false); net.AddTrack("A2", "E", 10, false);
        net.AddTrack("S", "B1", 15, false); net.AddTrack("B1", "X2", 15, false); net.AddTrack("X2", "B2", 15, false); net.AddTrack("B2", "E", 15, false);
        net.AddTrack("E", "R1", 20, false); net.AddTrack("R1", "R2", 20, false); net.AddTrack("R2", "S", 20, false);
        var traffic = new TrafficControl(net, 1, 1);
        traffic.DeclareCrossing("X1"); traffic.DeclareCrossing("X2");
        var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic) { Deadlocks = mode, Reroute = reroute };
        return (net, traffic, model);
    }

    static void TestRerouteAroundAClosedCrossing()
    {
        foreach (bool reroute in new[] { true, false })
        {
            var clock = new SimClock(1);
            var (net, traffic, model) = TwoLanes(reroute: reroute);
            var v = Car(clock, model, "V", "S");
            Start(traffic, v);
            var gate = new Gate();
            traffic.Close(traffic.CrossingAt("X1"), gate);
            var log = new List<(string, double)>();
            var route = new List<string>();
            v.TravelStarted += (e, leg) => route.Clear();
            Schedule(clock, 0, () => v.Execute(Go(clock, "V", log, "E")));
            Schedule(clock, 30, () => { if (v.CurrentLeg != null) route.AddRange(v.CurrentLeg.Route); });
            clock.AdvanceClock(500);
            if (reroute)
            {
                Near(TimeOf(log, "V@E"), 60, "it takes lane B (4 × 15) at once");
                Check(route.Contains("X2") && !route.Contains("X1"), "its leg's route is lane B: " + string.Join(" ", route));
                Check(v.Reroutes == 1 && traffic.Reroutes == 1, $"one re-route counted ({v.Reroutes}, {traffic.Reroutes})");
                Near(v.DistanceEmpty, 60, "the distance driven is lane B's");
            }
            else
            {
                Check(double.IsNaN(TimeOf(log, "V@E")) && v.CurrentState == ResourceStates.CROSSING_WAIT, "off: it waits at the closed crossing");
                Check(v.Reroutes == 0 && !v.ReroutesAtCrossings, "off: no re-route");
            }
        }
    }

    sealed class GivesWay : ITaskInterruption
    {
        public bool CanInterrupt(TaskSequence task, TaskStep step, PreemptMode mode) => true;
        public bool InterruptsOnStop(TaskSequence task, TaskStep step) => false;
        public void Interrupted(TaskSequence task, TaskExecutor executor, PreemptMode mode, bool byStop) { }
        public void Paused(TaskSequence task, TaskExecutor executor, bool paused) { }
    }

    // From A to B through a crossing at X (5 + 5), or by a track of their own, 30 long.
    static void TestRerouteOverALongTrack()
    {
        foreach (bool taken in new[] { false, true })
        {
            var clock = new SimClock(1);
            var net = new TransportNetwork();
            net.AddNode("A", 0, 0, 0); net.AddNode("X", 5, 0, 0); net.AddNode("B", 10, 0, 0); net.AddNode("C", 20, 0, 0);
            net.AddTrack("A", "X", 5, false); net.AddTrack("X", "B", 5, false); net.AddTrack("A", "B", 30, false); net.AddTrack("B", "C", 10, false);
            var traffic = new TrafficControl(net, 1, 1);
            traffic.DeclareCrossing("X");
            var v = Car(clock, new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic) { Reroute = true }, "V", "A");
            Start(traffic, v);
            traffic.Close(traffic.CrossingAt("X"), new Gate());
            var log = new List<(string, double)>();
            if (taken)
            {
                // taken for other work while it is on the long track: the move ends at B, and counts up to there
                Schedule(clock, 0, () => { var t = Go(clock, "V", log, "C"); t.Interruption = new GivesWay(); v.Execute(t); });
                Schedule(clock, 12, () => v.Preempt(PreemptMode.Resume));
                clock.AdvanceClock(100);
                Near(v.DistanceEmpty, 30, "taken on the way: the distance to B");
                Check(v.Location == "B", $"it stands at B ({v.Location})");
                continue;
            }
            Schedule(clock, 0, () => v.Execute(Go(clock, "V", log, "C")));
            clock.AdvanceClock(100);
            Check(v.Reroutes == 1, $"one re-route ({v.Reroutes})");
            Near(TimeOf(log, "V@C"), 40, "30 on the long track, 10 more");
            Near(v.DistanceEmpty, 40, "the distance driven");
        }
    }

    static void TestRerouteWaitsWithNoAlternative()
    {
        foreach (double retry in new[] { 0.0, 25.0 })
        {
            var clock = new SimClock(1);
            var (net, traffic, model) = TwoLanes();
            model.RerouteRetry = retry;
            var v = Car(clock, model, "V", "S");
            Start(traffic, v);
            var gate1 = new Gate(); var gate2 = new Gate();
            traffic.Close(traffic.CrossingAt("X1"), gate1);
            traffic.Close(traffic.CrossingAt("X2"), gate2);
            var log = new List<(string, double)>();
            Schedule(clock, 0, () => v.Execute(Go(clock, "V", log, "E")));
            Schedule(clock, 40, () =>
            {
                Check(v.CurrentState == ResourceStates.CROSSING_WAIT && traffic.NodesHeldBy(v).SequenceEqual(new[] { "A1" }),
                      $"retry {retry}: no way round: it waits at A1 before X1 ({v.CurrentState}, {string.Join(",", traffic.NodesHeldBy(v))})");
                traffic.Open(traffic.CrossingAt("X1"), gate1);
            });
            clock.AdvanceClock(500);
            Near(TimeOf(log, "V@E"), 70, $"retry {retry}: it goes the moment X1 opens (40 + 3 × 10)");
            Check(v.Reroutes == 0, $"retry {retry}: no re-route ({v.Reroutes})");
        }
    }

    static void TestRerouteDoesNotOscillate()
    {
        var clock = new SimClock(1);
        var (net, traffic, model) = TwoLanes();
        var v = Car(clock, model, "V", "S");
        Start(traffic, v);
        var gate = new Gate();
        var x1 = traffic.CrossingAt("X1");
        traffic.Close(x1, gate);
        var log = new List<(string, double)>();
        Schedule(clock, 0, () => v.Execute(Go(clock, "V", log, "E")));
        // X1 opens and closes again every 4 while V drives lane B
        for (int k = 1; k <= 12; k++) { int i = k; Schedule(clock, 4 * i, () => { if (i % 2 == 1) traffic.Open(x1, gate); else traffic.Close(x1, gate); }); }
        clock.AdvanceClock(500);
        Near(TimeOf(log, "V@E"), 60, "it keeps lane B to the end");
        Check(v.Reroutes == 1, $"one re-route, never back ({v.Reroutes})");
    }

    static void TestRerouteKeepsCertification()
    {
        foreach (int seed in new[] { 1, 2, 3 })
        {
            var clock = new SimClock(seed);
            var (net, traffic, model) = TwoLanes(TrafficDeadlocks.Avoid);
            var cars = new List<TaskExecutor>();
            string[] homes = { "S", "R1", "R2", "E" };
            for (int i = 0; i < homes.Length; i++) cars.Add(Car(clock, model, "V" + i, homes[i]));
            Start(traffic, cars.ToArray());
            var log = new List<(string, double)>();
            foreach (var c in cars)
            {
                var t = new TaskSequence(TaskType.Transport);
                for (int lap = 0; lap < 15; lap++) t.Travel("E").Travel("S");
                string name = c.Name;
                t.Callback(() => log.Add((name + "@done", clock.GetSimulationTime())));
                Schedule(clock, 0, () => c.Execute(t));
            }
            // the crossings close and open on their own beats (a rail's legs coming and going)
            var g1 = new Gate(); var g2 = new Gate();
            var rnd = new Random(seed);
            for (double t = 7; t < 4000; t += 10 + rnd.Next(30))
            {
                var c = rnd.Next(2) == 0 ? traffic.CrossingAt("X1") : traffic.CrossingAt("X2");
                var g = c.Node == "X1" ? g1 : g2;
                Schedule(clock, t, () => traffic.Close(c, g));
                Schedule(clock, t + 5 + rnd.Next(20), () => traffic.Open(c, g));
            }
            clock.AdvanceClock(20000);
            Check(log.Count == cars.Count, $"seed {seed}: every vehicle makes its 15 laps ({log.Count} of {cars.Count}); {traffic.DescribeWaits()}");
            Check(traffic.DeadlocksResolved == 0 || traffic.UncertifiedEntries > 0,
                  $"seed {seed}: a forced resolution ({traffic.DeadlocksResolved}) only after an uncertified entry ({traffic.UncertifiedEntries})");
            Check(traffic.Reroutes > 0 && cars.Sum(c => c.Reroutes) == traffic.Reroutes, $"seed {seed}: re-routes made and counted per vehicle ({traffic.Reroutes})");
        }
    }

    static void TestRerouteSettingsAndResults()
    {
        var model = CrossingModel();
        var team = model.ResourceTeams[0];
        var offered = ModelParameterCatalog.ForTeam(team);
        Check(offered.Any(p => (p.ConfigKey ?? p.Key) == "rerouteAtCrossings") && offered.Any(p => (p.ConfigKey ?? p.Key) == "rerouteRetry"),
              "a network team offers rerouteAtCrossings and rerouteRetry");
        team.Set("rerouteAtCrossings", true); team.Set("rerouteRetry", 30.0);
        Check(team.RerouteAtCrossings && team.RerouteRetry == 30, "written by path");
        var clock = new SimClock(1);
        var f = new HeadlessModelFactory(clock, enableLogging: false);
        f.BuildModel(model);
        var travel = (TrafficNetworkTravel)f.Executors.First(e => e.Name == "agv1").TravelModel;
        Check(travel.Reroute && travel.RerouteRetry == 30, "the built team re-routes");
        f.StartModel();
        clock.AdvanceClock(100);
        var r = RunResults.Capture(f, "crossing");
        Check(r.Find(ResultScope.Team, "AGVs").TryGet(ResultMetrics.Reroutes, out _) && !r.Find(ResultScope.Team, "Cranes").TryGet(ResultMetrics.Reroutes, out _),
              "team reroutes only for the team that re-routes");
        Check(r.Objects.Any(o => o.Scope == ResultScope.Resource && o.Name == "agv1" && o.TryGet(ResultMetrics.Reroutes, out _)), "and per member");
        Check(SimuLean.Results.Live.MetricPath.TryParse("team:AGVs.reroutes", null, out var p) && p.Read(r) >= 0, "team:AGVs.reroutes is a display path");
        var plain = RunModel(Grid(1, TrafficDeadlocks.Avoid, 3, 300));
        Check(!plain.Objects.Any(o => o.TryGet(ResultMetrics.Reroutes, out _)), "a model that does not re-route has no reroutes");
        var study = new Study(CrossingModel()) { Threads = 1, RunTime = 300 }.Factor("team:AGVs.rerouteAtCrossings", "false", "true");
        study.Metric("waited", "traffic.wait_total");
        Check(study.Check().Ok && study.ScenarioCount == 2, "rerouteAtCrossings is a study factor");
    }

    // Both crossings closed. V1 drives lane A and waits before X1 at A1; V2 sets off from S after it, bound for E by A, and
    // queues at S for A1. At 50 X2 opens: V2, at the branch, takes lane B; V1, past the branch, waits until X1 opens at 200.
    static void TestRerouteFromAQueue()
    {
        var clock = new SimClock(1);
        var (net, traffic, model) = TwoLanes();
        var v1 = Car(clock, model, "V1", "S"); var v2 = Car(clock, model, "V2", "R2");
        Start(traffic, v1, v2);
        var g1 = new Gate(); var g2 = new Gate();
        traffic.Close(traffic.CrossingAt("X1"), g1); traffic.Close(traffic.CrossingAt("X2"), g2);
        var log = new List<(string, double)>();
        Schedule(clock, 0, () => v1.Execute(Go(clock, "V1", log, "E")));
        Schedule(clock, 15, () => v2.Execute(Go(clock, "V2", log, "E")));
        Schedule(clock, 45, () => Check(v2.CurrentState == ResourceStates.TRAFFIC_WAIT && traffic.NodesHeldBy(v2).Contains("S"),
                                        $"V2 queues at S behind V1 ({v2.CurrentState}, {string.Join(",", traffic.NodesHeldBy(v2))})"));
        Schedule(clock, 50, () => traffic.Open(traffic.CrossingAt("X2"), g2));
        Schedule(clock, 200, () => traffic.Open(traffic.CrossingAt("X1"), g1));
        clock.AdvanceClock(1000);
        Near(TimeOf(log, "V2@E"), 110, "V2 goes by lane B the moment X2 opens (50 + 4 × 15)");
        Near(TimeOf(log, "V1@E"), 230, "V1 goes when X1 opens (200 + 3 × 10)");
        Check(v2.Reroutes == 1 && v1.Reroutes == 0, $"V2 re-routed once, V1 not ({v2.Reroutes}, {v1.Reroutes})");
    }

    // ── following a riding element ───────────────────────────────────────

    // riding_follow with one box at 0 and the crane driven by hand (the platform hands its boxes straight on)
    static (HeadlessModelFactory f, SimClock clock, TaskExecutor crane, List<(double t, string at)> deliveries) RiderRun(bool follow, params double[] craneMoves)
        => RiderRun(follow, null, craneMoves);

    // (jumps: the crane put at a point at a time, as a stand-in for a move that ends then)
    static (HeadlessModelFactory f, SimClock clock, TaskExecutor crane, List<(double t, string at)> deliveries) RiderRun(bool follow, (double t, string at)[] jumps, params double[] craneMoves)
    {
        var c = SimuLean.Testing.ReferenceModels.RidingFollow();
        c.ResourceTeams[0].FollowRiders = follow;
        c.ResourceTeams[1].ReturnHome = false;   // (the crane stays where it is sent)
        var boxes = c.Elements.First(e => e.Id == "boxes");
        boxes.Set("mode", "Schedule");
        boxes.Set("arrivalsTable", new Dictionary<string, List<string>> { ["Time"] = new List<string> { "0" }, ["Name"] = new List<string> { "box" }, ["Q"] = new List<string> { "1" } });
        c.Elements.First(e => e.Id == "plat").Set("transportBy.team", "");
        var clock = new SimClock(1);
        var f = new HeadlessModelFactory(clock, enableLogging: false);
        f.BuildModel(c);
        var deliveries = new List<(double, string)>();
        var plat = f.GetElement("plat");
        f.StartModel();
        var crane = f.Executors.First(e => e.Name == "c1");
        plat.ItemEntered += (e, it) => deliveries.Add((clock.GetSimulationTime(), plat.Ride.CurrentNode()));
        foreach (var (t, at) in jumps ?? new (double, string)[0]) { string to = at; Schedule(clock, t, () => crane.Location = to); }
        for (int i = 0; i < craneMoves.Length; i++)
        {
            string to = i % 2 == 0 ? "BA" : "H";
            Schedule(clock, craneMoves[i], () => crane.Execute(new TaskSequence(TaskType.Transport).Travel(to)));
        }
        clock.AdvanceClock(1000);
        return (f, clock, crane, deliveries);
    }

    static void TestVehicleFollowsTheRidingPlatform()
    {
        // the crane leaves for the block at 20 and is there at 40: the platform's place is P1 from then; the AGV, loaded at
        // the yard at about 37, is on its way to P0
        var (on, onClock, _, onDel) = RiderRun(true, 20);
        var (off, offClock, _, offDel) = RiderRun(false, 20);
        var agvOn = on.Executors.First(e => e.Name.StartsWith("agv") && e.Retargets > 0);
        Check(onDel.Count == 1 && offDel.Count == 1, $"the box reaches the platform in both ({onDel.Count}, {offDel.Count})");
        Check(agvOn.Retargets == 1 && agvOn.Location == "P1", $"on: re-targeted once, it delivered at P1 ({agvOn.Retargets}, {agvOn.Location})");
        Check(onDel[0].t < 90 && onDel[0].t < offDel[0].t - 30, $"on: it went straight to P1 ({onDel[0].t:F1}); off: to P0 first, then round the loop ({offDel[0].t:F1})");
        Check(off.Executors.All(e => e.Retargets == 0), "off: no re-target");
        var t = on.Space.Traffic;
        Check(t.Retargets == 1 && t.DeadlocksResolved == 0, $"counted on the traffic too ({t.Retargets}); nothing forced");
    }

    static void TestFollowingDoesNotOscillate()
    {
        // the platform's place: P1 at 40, P0 at 61, P1 at 82, P0 at 103, P1 at 124
        var (f, clock, _, del) = RiderRun(true, 20, 41, 62, 83, 104);
        var agv = f.Executors.Where(e => e.Name.StartsWith("agv")).OrderByDescending(e => e.Retargets).First();
        Check(del.Count == 1 && del[0].at == "P1", $"the box is delivered where the platform is ({string.Join(" ", del.Select(d => d.at + "@" + d.t.ToString("0.0")))})");
        Check(agv.Retargets >= 1 && agv.Retargets <= 5, $"at most one re-target per move of the crane ({agv.Retargets})");
        Check(f.Space.Traffic.DeadlocksResolved == 0 && f.Space.Traffic.HeldBack == 0, "nothing forced, nobody left held back");

        // there and straight back within one track of the vehicle (on Y → J from about 36.5 to 44): it keeps its way to P0
        var (g, _, _, back) = RiderRun(true, new[] { (38.0, "BA"), (40.0, "H") });
        var a = g.Executors.Where(e => e.Name.StartsWith("agv")).OrderByDescending(e => e.Retargets).First();
        Check(back.Count == 1 && back[0].at == "P0" && back[0].t < 90, $"the platform back at P0 before the vehicle got anywhere: delivered at P0 soon ({string.Join(" ", back.Select(d => d.at + "@" + d.t.ToString("0.0")))}; re-targets {a.Retargets})");
    }

    static void TestFollowingSettingsAndResults()
    {
        var model = SimuLean.Testing.ReferenceModels.RidingFollow();
        var team = model.ResourceTeams[0];
        Check(ModelParameterCatalog.ForTeam(team).Any(p => (p.ConfigKey ?? p.Key) == "followRiders"), "a team offers followRiders");
        team.Set("followRiders", false);
        Check(!team.FollowRiders, "written by path");
        team.Set("followRiders", true);
        var r = RunModel(model, out var traffic);
        double yardOut = r.Find(ResultScope.Element, "yard")[ResultMetrics.Output], platIn = r.Find(ResultScope.Element, "plat")[ResultMetrics.Input];
        Check(platIn > 10 && yardOut >= platIn && yardOut <= platIn + 3, $"every box the AGVs took from the yard entered the platform through its link, but those still on board ({yardOut} / {platIn})");
        var o = r.Find(ResultScope.Team, "AGV");
        Check(o.TryGet(ResultMetrics.Retargets, out double rt) && rt == traffic.Retargets && rt > 0, $"team retargets = the traffic's ({rt}, {traffic.Retargets})");
        Check(!r.Find(ResultScope.Team, "Crane").TryGet(ResultMetrics.Retargets, out _), "a team that does not follow has none");
        Check(r.Objects.Count(x => x.Scope == ResultScope.Resource && x.TryGet(ResultMetrics.Retargets, out _)) == 3, "per member, the three AGVs");
        Check(SimuLean.Results.Live.MetricPath.TryParse("team:AGV.retargets", null, out var path) && path.Read(r) == rt, "team:AGV.retargets is a display path");
        var plain = RunModel(Grid(1, TrafficDeadlocks.Avoid, 3, 300));
        Check(!plain.Objects.Any(x => x.TryGet(ResultMetrics.Retargets, out _)), "a model that does not follow has no retargets");
        var study = new Study(SimuLean.Testing.ReferenceModels.RidingFollow()) { Threads = 1, RunTime = 600 }.Factor("team:AGV.followRiders", "false", "true");
        study.Metric("out", "stacked.input");
        Check(study.Check().Ok && study.ScenarioCount == 2, "followRiders is a study factor");
    }
    // The crossing model's crane is sent while an AGV holds X1; while it waits for X1 to clear, X2 (also under its sweep,
    // no vehicle on it) stays open: a closure taken early could stop the vehicles the crane waits for.
    static void TestWaitingCraneClosesNothingElse()
    {
        var cfg = CrossingModel();
        var clock = new SimClock(1);
        var f = new HeadlessModelFactory(clock, enableLogging: false);
        f.BuildModel(cfg);
        f.StartModel();
        var traffic = f.Space.Traffic;
        var x1 = traffic.CrossingAt("X1"); var x2 = traffic.CrossingAt("X2");
        var crane = f.Executors.First(e => e.Name == "sts1");
        foreach (var a in f.Executors.Where(e => e.Name.StartsWith("agv")))
        {
            var t = new TaskSequence(TaskType.Transport);
            for (int lap = 0; lap < 4; lap++) t.Travel("U8").Travel("D0");
            a.Execute(t);
        }
        bool sent = false, waited = false;
        int early = 0;
        void Watch()
        {
            if (!sent && x1.Vehicles > 0 && x2.Vehicles == 0)
            {
                sent = true;
                crane.Execute(new TaskSequence(TaskType.Transport).Travel("R35").Travel("R100"));
            }
            if (crane.CurrentState == ResourceStates.CROSSING_WAIT)
            {
                waited = true;
                foreach (var c in new[] { x1, x2 }) if (c.IsClosed && c.Vehicles == 0 && c.VehiclesWaiting > 0) early++;
            }
            if (clock.GetSimulationTime() < 900) Schedule(clock, clock.GetSimulationTime() + 0.25, Watch);
        }
        // (sampled between the events' instants: a crossing cleared at an instant is told so by an event of that instant)
        Schedule(clock, 0.1, Watch);
        clock.AdvanceClock(cfg.MaxSimulationTime);
        Check(sent && waited, "the crane waited for X1 to clear");
        Check(early == 0, $"no vehicle waited at a free crossing the waiting crane had closed ({early} samples)");
        Check(crane.Location == "R100" && traffic.DeadlocksResolved == 0, "the crane got through; nothing forced");
    }

    // A rail user standing in for a crane whose move waits for crossing Xa to clear while it already closes Xb.
    sealed class WaitingCrane : ICrossingUser
    {
        public LevelCrossing Waits, Closes;
        public bool Done;
        public void CrossingClear(LevelCrossing crossing)
        {
            if (crossing != Waits) return;
            // clear: it moves through and leaves both
            Done = true;
            crossing.Traffic.Open(Waits, this); crossing.Traffic.Open(Closes, this);
        }
        public bool AwaitsCrossings(List<LevelCrossing> into)
        {
            if (Done || !Waits.Traffic.CrossingAt(Waits.Node).IsClosed) return false;
            into.Add(Waits);
            return true;
        }
    }

    // A one-way ring R0 → R1 → R2 → R3 → R0 whose R0 and R2 are level crossings. V2 stands on R0, V1 on R1. The crane closes
    // R2 and waits for R0 to clear (V2 is on it). V1 is sent past R2 and waits at the closed crossing; V2 is sent to R2 and
    // needs R1, which V1 holds: V2 → V1 → the crane → V2. Without following the crane's wait the two wait for good.
    static void TestKnotThroughACraneIsResolved()
    {
        foreach (var mode in new[] { TrafficDeadlocks.Resolve, TrafficDeadlocks.Avoid })
        {
            var clock = new SimClock(1);
            var net = new TransportNetwork();
            for (int i = 0; i < 4; i++) net.AddNode("R" + i, 10 * i, 0, 0);
            for (int i = 0; i < 4; i++) net.AddTrack("R" + i, "R" + (i + 1) % 4, 10, false);
            var traffic = new TrafficControl(net, 1, 1);
            var xa = traffic.DeclareCrossing("R0"); var xb = traffic.DeclareCrossing("R2");
            var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic) { Deadlocks = mode };
            var v1 = Car(clock, model, "V1", "R1"); var v2 = Car(clock, model, "V2", "R0");
            var log = new List<(string, double)>();
            Start(traffic, v1, v2);
            var crane = new WaitingCrane { Waits = xa, Closes = xb };
            Schedule(clock, 0, () => { traffic.Close(xb, crane); traffic.Close(xa, crane); });
            Schedule(clock, 1, () => v1.Execute(Go(clock, "V1", log, "R3")));
            Schedule(clock, 2, () => v2.Execute(Go(clock, "V2", log, "R2")));
            clock.AdvanceClock(500);
            Check(crane.Done && !double.IsNaN(TimeOf(log, "V1@R3")) && !double.IsNaN(TimeOf(log, "V2@R2")),
                  $"{mode}: the crane went through and both vehicles arrived ({crane.Done}, {TimeOf(log, "V1@R3")}, {TimeOf(log, "V2@R2")}); {traffic.DescribeWaits()}");
            if (mode == TrafficDeadlocks.Resolve)
                Check(traffic.DeadlocksResolved > 0, $"Resolve: the cycle through the crane is found and forced ({traffic.DeadlocksResolved})");
        }
    }

    // A crane that stands on a crossing: at work (it opens it by itself later), or until its load comes, with no end in sight.
    sealed class StandingCrane : ICrossingUser, IRailStander
    {
        public bool Stands { get; set; }
        public void CrossingClear(LevelCrossing crossing) { }
        public bool AwaitsCrossings(List<LevelCrossing> into) => false;
    }

    // Z → A → B → X → T, X a crossing, and round it B → C → D → T; E → D → A → W. V1, long (it holds two nodes behind it), brings the
    // crane on X its load to T, and waits at B. V2 is bound for W and waits at D for A, under V1. With V1 at C each would wait
    // for the other, so its way round is not certified, and the crane waits for V1.
    static void TestVehicleLockedOutByTheCraneItServes()
    {
        foreach (var (waits, repair) in new[] { (true, false), (false, false), (true, true) })
        {
            var clock = new SimClock(1);
            var net = new TransportNetwork();
            foreach (var (id, x, z) in new[] { ("Z", 0, 0), ("A", 10, 0), ("B", 20, 0), ("X", 30, 0), ("T", 70, 0), ("C", 20, 10), ("D", 10, 10), ("E", 0, 10), ("W", 10, -40), ("Y", 0, 40) }) net.AddNode(id, x, 0, z);
            foreach (var (a, b, l) in new[] { ("Z", "A", 10), ("A", "B", 10), ("B", "X", 10), ("X", "T", 40), ("B", "C", 10), ("C", "D", 10), ("D", "T", 60), ("D", "A", 10), ("A", "W", 40), ("E", "D", 10) })
                net.AddTrack(a, b, l, false);
            var traffic = new TrafficControl(net, 1, 1);
            var x1 = traffic.DeclareCrossing("X");
            var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic) { Deadlocks = TrafficDeadlocks.Avoid, Reroute = true, RerouteRetry = 30 };
            var v1 = Car(clock, model, "V1", "Z"); var v2 = Car(clock, model, "V2", "E");
            var v3 = Car(clock, model, "V3", "Y");   // it stands in a task, and breaks down there: it goes on once it is repaired
            traffic.SetBody(v1, 23, 2);
            var log = new List<(string, double)>();
            Start(traffic, v1, v2, v3);
            if (repair) Schedule(clock, 0, () => v3.Execute(new TaskSequence(TaskType.Other).HoldUntil(() => false, ResourceStates.HELD)));
            if (repair) { StopToken stop = null; Schedule(clock, 10, () => stop = v3.Stop(new StopRequest())); Schedule(clock, 400, () => v3.Resume(stop)); }
            var crane = new StandingCrane { Stands = waits };
            Schedule(clock, 0, () => traffic.Close(x1, crane));
            Schedule(clock, 1, () => v1.Execute(Go(clock, "V1", log, "T")));
            Schedule(clock, 2, () => v2.Execute(Go(clock, "V2", log, "W")));
            if (!waits) Schedule(clock, 400, () => traffic.Open(x1, crane));
            clock.AdvanceClock(1000);
            double t1 = TimeOf(log, "V1@T"), t2 = TimeOf(log, "V2@W");
            if (repair) Check(t1 > 400 && t2 > 400 && t1 < 700 && t2 < 700, $"a vehicle under repair will move again: V1 looks for its way after it ({t1}, {t2})");
            else Check(waits ? t1 < 300 && t2 < 300 && traffic.Reroutes == 1 && traffic.UncertifiedEntries == 1 : t1 > 400 && t2 > 400 && traffic.Reroutes == 0 && traffic.UncertifiedEntries == 0,
                  $"{(waits ? "it waits for V1: V1 goes round" : "at work: V1 waits for it")} (V1 {t1}, V2 {t2}, ways round {traffic.Reroutes}, uncertified {traffic.UncertifiedEntries}, forced {traffic.DeadlocksResolved}); {traffic.DescribeWaits()}");
        }
    }

    // Crane A stands on a crossing and waits for the stretch of rail that crane B holds: while B works, B will leave it by itself.
    static void TestCraneWaitingForANeighbourStandsOnlyWhileTheRailDoes()
    {
        var cfg = CrossingModel();
        cfg.Network.Nodes.Add(NetworkNodeConfig.Of("R42", 42, 0, 0));
        cfg.ResourceTeams[1].Members.Add(new ResourceMemberConfig { Name = "sts2", HomeNode = "R100" });
        var clock = new SimClock(1);
        var f = new HeadlessModelFactory(clock, enableLogging: false);
        f.BuildModel(cfg);
        f.StartModel();
        TaskExecutor a = f.Executors.First(e => e.Name == "sts1"), b = f.Executors.First(e => e.Name == "sts2");
        var x1 = f.Space.Traffic.CrossingAt("X1");
        Schedule(clock, 0, () => b.Execute(new TaskSequence(TaskType.Other).Delay(200).HoldUntil(() => false, ResourceStates.HELD)));
        Schedule(clock, 1, () => a.Execute(new TaskSequence(TaskType.Transport).Travel("R42").Travel("R100")));
        clock.AdvanceClock(150);
        Check(a.Location == "R42" && a.CurrentState == ResourceStates.ZONE_WAIT && x1.IsClosed, $"A waits on the crossing for the rail ({a.Location}, {a.CurrentState})");
        Check(!x1.Closers.Exists(u => u is IRailStander s && s.Stands), "B is at work: A does not stand for good");
        clock.AdvanceClock(300);
        Check(x1.Closers.TrueForAll(u => u is IRailStander s && s.Stands), "B stands too, with no end in sight: so does A");
    }

    // ── traffic zones ────────────────────────────────────────────────────

    // A one-way ring R0 … R7 (10 apart) with a station loop off it: R2 → L1 → L2 (the bay) → L3 → R4. Vehicles 14.5 long
    // with a gap of 2 (each holds the node behind it too) go round the ring to the bay and back, ten times each, under Avoid.
    // zone: the loop L1, L2, L3 a traffic zone of capacity 1.
    static (TrafficControl traffic, List<TaskExecutor> cars, int done, int maxIn, Dictionary<string, int> visits) LoopRun(bool zone, int vehicles, int seed, string exit = "R4")
    {
        var clock = new SimClock(seed);
        var net = new TransportNetwork();
        for (int i = 0; i < 8; i++) net.AddNode("R" + i, 10 * i, 0, 0);
        for (int i = 0; i < 8; i++) net.AddTrack("R" + i, "R" + (i + 1) % 8, 10, false);
        net.AddNode("L1", 20, 0, 10); net.AddNode("L2", 30, 0, 10); net.AddNode("L3", 40, 0, 10);
        net.AddTrack("R2", "L1", 10, false); net.AddTrack("L1", "L2", 10, false); net.AddTrack("L2", "L3", 10, false); net.AddTrack("L3", exit, 10, false);
        var traffic = new TrafficControl(net, 1, 1);
        if (zone) traffic.DeclareZone("Loop", new[] { "L1", "L2", "L3" }, 1);
        var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic) { Deadlocks = TrafficDeadlocks.Avoid };
        var cars = new List<TaskExecutor>();
        string[] homes = { "R0", "R6", "R4", "R2" };
        for (int i = 0; i < vehicles; i++) { var v = Car(clock, model, "V" + i, homes[i]); traffic.SetBody(v, 14.5, 2); cars.Add(v); }
        Start(traffic, cars.ToArray());
        int done = 0, maxIn = 0;
        var visits = new Dictionary<string, int>();
        var rnd = new Random(seed);
        foreach (var c in cars)
        {
            var v = c; visits[v.Name] = 0;
            var t = new TaskSequence(TaskType.Transport);
            for (int k = 0; k < 10; k++)
            {
                t.Travel("L2").Process(5 + rnd.Next(10)).Callback(() => visits[v.Name]++).Travel("R" + (2 * rnd.Next(4)));
            }
            t.Callback(() => done++);
            Schedule(clock, rnd.Next(5), () => v.Execute(t));
        }
        // (an idle vehicle in the zone is driven past, as on a node: the capacity counts the others)
        for (double time = 0.5; time < 20000; time += 0.5)
            Schedule(clock, time, () => maxIn = Math.Max(maxIn, cars.Count(c => !traffic.AgentOf(c).IsIdle && traffic.NodesHeldBy(c).Any(n => n.StartsWith("L")))));
        clock.AdvanceClock(20000);
        return (traffic, cars, done, maxIn, visits);
    }

    static void TestZoneOnALoop()
    {
        int forcedWith = 0, uncertifiedWith = 0, forcedWithout = 0;
        foreach (int seed in new[] { 1, 2, 3, 4, 5 })
        {
            var (traffic, cars, done, maxIn, visits) = LoopRun(true, 3, seed);
            forcedWith += traffic.DeadlocksResolved; uncertifiedWith += traffic.UncertifiedEntries;
            Check(done == cars.Count && visits.Values.All(n => n == 10), $"seed {seed}: every vehicle makes its ten visits ({string.Join(", ", visits.Select(kv => kv.Key + " " + kv.Value))}) " + traffic.DescribeWaits() + string.Join(" | ", cars.Select(c => c.Name + " " + c.CurrentState + " " + string.Join(",", traffic.NodesHeldBy(c)))));
            Check(maxIn <= 1, $"seed {seed}: never more than one vehicle at work in the zone ({maxIn})");
            Check(traffic.DeadlocksResolved == 0, $"seed {seed}: nothing forced ({traffic.DeadlocksResolved}; uncertified {traffic.UncertifiedEntries})");
            var without = LoopRun(false, 3, seed).traffic;
            forcedWithout += without.DeadlocksResolved;
        }
        Console.WriteLine($"  station loop, 3 long vehicles, 5 seeds: with the zone forced {forcedWith} (uncertified {uncertifiedWith}); without it forced {forcedWithout}");
        var stats = LoopRun(true, 3, 1).traffic.ZoneStatistics(20000)[0];
        Check(stats.entries >= 30 && stats.occupancyMax >= 1 && stats.occupancyAvg > 0 && stats.waits > 0 && stats.waitTotal > 0,
              $"the zone's statistics: {stats.entries} entries, {stats.waits} waits ({stats.waitTotal:F1}), mean {stats.occupancyAvg:F3}, max {stats.occupancyMax}");
    }

    static void TestZoneSettingsAndResults()
    {
        var model = Grid(1, TrafficDeadlocks.Avoid, 3, 900);
        model.Network.Zones.Add(NetworkZoneConfig.Of("StA", 1, "stA_q1", "stA_q2", "stA", "stA_e1", "stA_e2", "stA_e3"));
        Check(ModelParameterCatalog.ForNetwork(model, "StA").Select(p => p.Key).SequenceEqual(new[] { "capacity" }), "a zone's capacity is a factor (its nodes structural)");
        Check(ModelParameterCatalog.Undecided(model).Count == 0, "every key decided: " + string.Join("; ", ModelParameterCatalog.Undecided(model)));
        var study = new Study(model) { Threads = 1, RunTime = 900 }.Factor("network:StA.capacity", "1", "2");
        study.Metric("in", "traffic.zone:StA:occupancy_avg");
        var check = study.Check();
        Check(check.Ok && study.ScenarioCount == 2, "network:StA.capacity is a study factor, traffic.zone:StA:occupancy_avg a metric: " + string.Join(" | ", check.Errors));
        var set = study.Run();
        Check(set.Runs.All(r => r.Error == null) && set.Runs.All(r => r.Metrics["in"] > 0), "both levels run: " + string.Join(" | ", set.Runs.Select(r => r.Error ?? r.Metrics["in"].ToString("F3"))));

        var r = RunModel(model, out var traffic);
        var o = r.Find(ResultScope.Traffic, "traffic");
        Check(ResultMetrics.ZoneStatistics.All(s => o.TryGet(ResultMetrics.Zone("StA", s), out _)), "the traffic object carries the zone's statistics");
        Check(o[ResultMetrics.Zone("StA", "occupancy_max")] <= 1, "the zone held one vehicle at most");
        Check(SimuLean.Results.Live.MetricPath.TryParse("traffic.zone:StA:waits", null, out var path) && path.Read(r) == o[ResultMetrics.Zone("StA", "waits")],
              "traffic.zone:StA:waits is a display path");
        Check(r.Find(ResultScope.Team, "fleet")[ResultMetrics.State("TRAFFIC_ZONE_WAIT")] >= 0, "the zone wait is a state of the vehicles");
        Check(!RunModel(Grid(1, TrafficDeadlocks.Avoid, 3, 300)).Find(ResultScope.Traffic, "traffic").Metrics.Any(m => ResultMetrics.IsZone(m.Key)), "no zone, no zone statistics");

        string Error(Action<SimulationConfig> change)
        {
            var c = Grid(1, TrafficDeadlocks.Avoid, 3, 300); change(c);
            try { new HeadlessModelFactory(new SimClock(1), enableLogging: false).BuildModel(c); return null; }
            catch (Exception e) { return e.Message; }
        }
        string e1 = Error(c => c.Network.Zones.Add(NetworkZoneConfig.Of("Z", 1, "nowhere")));
        Check(e1 != null && e1.Contains("nowhere"), "a node that is not in the network: " + e1);
        string e2 = Error(c => c.Network.Zones.Add(NetworkZoneConfig.Of("Z", 0, "a0_0")));
        Check(e2 != null && e2.Contains("capacity"), "a capacity under 1: " + e2);
        string e3 = Error(c => c.Network.Zones.Add(NetworkZoneConfig.Of("a.b", 1, "a0_0")));
        Check(e3 != null && e3.Contains("'.'"), "an id with a dot: " + e3);
        string e4 = Error(c => c.Network.Zones.Add(NetworkZoneConfig.Of("a0_0", 1, "a0_0")));
        Check(e4 != null && e4.Contains("node or a track"), "a node's name: " + e4);
        Check(Long(RunModel(Grid(1, TrafficDeadlocks.Avoid, 7, 900))) == Long(RunModel(Grid(1, TrafficDeadlocks.Avoid, 7, 900))), "no zone: the run as before");
    }
}
