using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean;
using SimuLean.Headless;
using SimuLean.Optimization;
using SimuLean.Planning;
using SimuLean.Resources;
using SimuLean.Serialization;
using SimuLean.Transport;

static partial class Program
{
    static void SpeedTests()
    {
        Run("A limit holds back a move on its track only, timed or under traffic control", TestLimitedMove);
        Run("The fastest way: the long road empty and the short slow one loaded; by distance always the short one", TestFastestWay);
        Run("A limit that holds nobody back changes neither a time nor a way, to the last bit", TestIdleLimits);
        Run("Of two roads between the same nodes, the length and the limit are of the one taken", TestParallelRoads);
        Run("A move back home cut short ends at the next node, when it gets there", TestCutShort);
        Run("A stop half way: what is left is driven afterwards", TestStopped);
        Run("The limits in m/s in a model in minutes, whatever the units of the team", TestUnits);
        Run("The deliveries of the reference model, worked by hand", TestRoadDeliveries);
        Run("A class of tracks: its limit, its factor over a track's own too; factors of a study", TestProfiles);
        Run("A planner is told the limits and times that keep to them; the message carries them", TestPlannerTold);
        Run("Round a closed crossing by the fastest way for a team that goes by time", TestRerouteByTime);
        Run("Round a closed crossing without limits: the same way by time and by distance", TestRerouteWithoutLimits);
        Run("A speed factor given as a percentage is told, one that speeds up a little is not", TestFactorTooHigh);
        Run("A limit that no road has, km/h typed as m/s, is told in one line for all; those of roads and trains are not, and none is refused", TestLimitTooHigh);
        Run("A class's limit does not reach the tracks with one of their own: a study says how many", TestClassLimitNotReached);
        Run("A team in straight lines between places of a drawing to scale is told; one over the tracks, or drawn at its size, is not", TestStraightOverScaledDrawing);
        Run("Roads of a map that hold one vehicle at a time are told; aisles, one vehicle, more room or a chosen capacity are not", TestOneVehiclePerRoad);
        Run("The checks of a team read the values that the study runs, also of a setting it varies", TestTeamSettingVaried);
        Run("A time or a speed of a team below 0 is refused, naming it", TestNegativeTeamTimes);
        Run("What cannot be: an unknown class, a negative limit, a name taken", TestBadLimits);
    }

    // A –600– S –600– B, slow (5 m/s); A –1000– L –1000– B, no limit
    static NetworkConfig TwoRoads(double slow = 5)
    {
        var n = new NetworkConfig();
        n.Nodes.Add(NetworkNodeConfig.Of("A", 0, 0, 0)); n.Nodes.Add(NetworkNodeConfig.Of("S", 600, 0, 0));
        n.Nodes.Add(NetworkNodeConfig.Of("B", 1200, 0, 0)); n.Nodes.Add(NetworkNodeConfig.Of("L", 600, 0, 800));
        n.Profiles.Add(NetworkProfileConfig.Of("street", slow));
        n.Tracks.Add(new NetworkTrackConfig { From = "A", To = "S", Length = 600, Profile = "street" });
        n.Tracks.Add(new NetworkTrackConfig { From = "S", To = "B", Length = 600, Profile = "street" });
        n.Tracks.Add(new NetworkTrackConfig { From = "A", To = "L", Length = 1000 });
        n.Tracks.Add(new NetworkTrackConfig { From = "L", To = "B", Length = 1000 });
        return n;
    }

    static TransportNetwork Net(NetworkConfig n) => TransportStorageConfigCodec.BuildNetwork(n);

    static (TaskExecutor v, SimClock clock) Truck(ITravelModel travel, string home = "A")
    {
        var clock = new SimClock(1);
        var v = new TaskExecutor("Truck", clock, ResourceMode.Spatial) { HomeNode = home, TravelModel = travel };
        v.Start();
        return (v, clock);
    }

    static void TestLimitedMove()
    {
        // the first half at 5 m/s (120 s), the second at the truck's 20 m/s (30 s)
        var n = TwoRoads();
        n.Tracks[1].Profile = null;
        foreach (bool traffic in new[] { false, true })
        {
            var net = Net(n);
            var travel = new NetworkTravel(net, 20);
            var (v, clock) = Truck(traffic ? (ITravelModel)new TrafficNetworkTravel(travel, new TrafficControl(net)) : travel);
            double there = double.NaN;
            v.Execute(new TaskSequence(TaskType.Transport).Travel("B").Callback(() => there = clock.GetSimulationTime()));
            var leg = v.CurrentLeg;
            clock.AdvanceClock(60);
            if (!traffic)
            {
                Check(leg.NodeTimes != null && leg.NodeTimes.SequenceEqual(new double[] { 0, 120, 150 }), "when each node is passed: " + string.Join(" ", leg.NodeTimes ?? new double[0]));
                Check(leg.StepAt(60, out int i, out double f) && i == 0 && Math.Abs(f - 0.5) < 1e-12, $"half way along the first track at 60 ({i}, {f})");
                Check(leg.StepAt(135, out i, out f) && i == 1 && Math.Abs(f - 0.5) < 1e-12, $"half way along the second at 135 ({i}, {f})");
                Check(leg.StepAt(150, out i, out f) && i == 1 && f == 1, $"at its end at 150 ({i}, {f})");
            }
            clock.AdvanceClock(1000);
            Near(there, 150, traffic ? "there, under traffic control" : "there");
            Near(v.DistanceEmpty, 1200, "the distance is the way's");
            Near(((ITravelTimes)v.TravelModel).TimeOf("A", "B", false), 150, "the time expected");
        }
    }

    static void TestFastestWay()
    {
        // empty at 20: 1200 / 5 = 240 s against 2000 / 20 = 100; loaded at 8: 240 against 250
        foreach (bool traffic in new[] { false, true })
        {
            var net = Net(TwoRoads());
            var travel = new NetworkTravel(net, 20) { SpeedLoaded = 8, RouteBy = RouteCriterion.Time };
            var model = traffic ? (ITravelModel)new TrafficNetworkTravel(travel, new TrafficControl(net)) : travel;
            var times = (ITravelTimes)model;
            Near(times.TimeOf("A", "B", false), 100, "empty, by the long road");
            Near(times.TimeOf("A", "B", true), 240, "loaded, by the short one");
            Near(model.Distance("A", "B"), 2000, "the distance is that of the way driven empty");
            var (v, clock) = Truck(model);
            var said = new List<string>();
            v.TravelStarted += (e, leg) => said.Add(string.Join(",", leg.Route));
            var at = new List<double>();
            v.Execute(new TaskSequence(TaskType.Transport).Travel("B").Callback(() => at.Add(clock.GetSimulationTime()))
                .Load(new Item(0), () => 0).Travel("A").Callback(() => at.Add(clock.GetSimulationTime())));
            clock.AdvanceClock(1000);
            Check(said.SequenceEqual(new[] { "A,L,B", "B,S,A" }), "the ways taken: " + string.Join(" | ", said));
            Check(at.Count == 2 && Math.Abs(at[0] - 100) < 1e-9 && Math.Abs(at[1] - 340) < 1e-9, "when it got there: " + string.Join(" ", at));
            Check(v.DistanceEmpty == 2000 && v.DistanceLoaded == 1200, $"distances {v.DistanceEmpty}, {v.DistanceLoaded}");

            travel = new NetworkTravel(net, 20) { SpeedLoaded = 8 };
            Near(travel.TimeOf("A", "B", false), 240, "by distance: the short road, held back");
            Near(travel.Distance("A", "B"), 1200, "and its distance");
            Check(!travel.SameTimesAs(new NetworkTravel(net, 20) { SpeedLoaded = 8, RouteBy = RouteCriterion.Time }), "two criteria are two classes of vehicle");
        }
    }

    static void TestIdleLimits()
    {
        // an uneven grid; every length a value that rounds
        NetworkConfig Grid(double limit)
        {
            var n = new NetworkConfig();
            n.Profiles.Add(NetworkProfileConfig.Of("any", limit));
            for (int x = 0; x < 7; x++)
                for (int z = 0; z < 7; z++)
                {
                    n.Nodes.Add(NetworkNodeConfig.Of($"N{x}_{z}", x / 3.0, 0, z / 7.0));
                    double k = 1 + ((x * 5 + z * 3) % 4) / 10.0;
                    if (x > 0) n.Tracks.Add(new NetworkTrackConfig { From = $"N{x - 1}_{z}", To = $"N{x}_{z}", Length = k, Profile = "any" });
                    if (z > 0) n.Tracks.Add(new NetworkTrackConfig { From = $"N{x}_{z - 1}", To = $"N{x}_{z}", Length = k, Profile = "any" });
                }
            return n;
        }
        TransportNetwork free = Net(Grid(0)), limited = Net(Grid(3));
        var plain = new NetworkTravel(free, 3) { SpeedLoaded = 1.7 };
        int apart = 0, pairs = 0;
        foreach (var by in new[] { RouteCriterion.Distance, RouteCriterion.Time })
        {
            var same = new NetworkTravel(limited, 3) { SpeedLoaded = 1.7, RouteBy = by };
            foreach (var a in free.Nodes)
                foreach (var b in free.Nodes)
                {
                    if (a == b) continue;
                    pairs++;
                    TravelPlan p = plain.Plan(null, a.Id, b.Id), q = same.Plan(null, a.Id, b.Id);
                    if (p.Duration != q.Duration || p.Distance != q.Distance || q.NodeTimes != null || !p.Route.SequenceEqual(q.Route)
                        || p.Duration != free.GetRoute(a.Id, b.Id).Distance / 3 || plain.TimeOf(a.Id, b.Id, true) != same.TimeOf(a.Id, b.Id, true)) apart++;
                }
        }
        Check(apart == 0 && pairs == 2 * 49 * 48, $"{apart} of {pairs} moves differ");
        // and with limits that hold back, the way of least time is that of a plain search over every way
        var mixed = Grid(3);
        for (int i = 0; i < mixed.Tracks.Count; i++) mixed.Tracks[i].MaxSpeed = i % 3 == 0 ? 0.5 : i % 3 == 1 ? 1.1 : 0;
        var net = Net(mixed);
        var fast = new NetworkTravel(net, 2, null) { RouteBy = RouteCriterion.Time };
        var least = new Dictionary<string, double> { ["N0_0"] = 0 };
        for (bool changed = true; changed;)
        {
            changed = false;
            foreach (var t in net.Tracks)
                foreach (var (from, to) in new[] { (t.FromId, t.ToId), (t.ToId, t.FromId) })
                    if (least.TryGetValue(from, out double d) && (!least.TryGetValue(to, out double old) || d + t.TimeAt(2) < old - 1e-12)) { least[to] = d + t.TimeAt(2); changed = true; }
        }
        Check(net.Nodes.Where(x => x.Id != "N0_0").All(x => Math.Abs(fast.TimeOf("N0_0", x.Id, false) - least[x.Id]) < 1e-9), "every least time found");
    }

    static void TestParallelRoads()
    {
        var n = new NetworkConfig();
        n.Nodes.Add(NetworkNodeConfig.Of("A", 0, 0, 0)); n.Nodes.Add(NetworkNodeConfig.Of("B", 100, 0, 0));
        n.Tracks.Add(new NetworkTrackConfig { From = "A", To = "B", Length = 100, MaxSpeed = 2 });
        n.Tracks.Add(new NetworkTrackConfig { From = "B", To = "A", Length = 150 });
        foreach (bool traffic in new[] { false, true })
            foreach (var (by, time, length) in new[] { (RouteCriterion.Distance, 50.0, 100.0), (RouteCriterion.Time, 15.0, 150.0) })
            {
                var net = Net(n);
                var travel = new NetworkTravel(net, 10) { RouteBy = by };
                var (v, clock) = Truck(traffic ? (ITravelModel)new TrafficNetworkTravel(travel, new TrafficControl(net)) : travel);
                double there = double.NaN;
                v.Execute(new TaskSequence(TaskType.Transport).Travel("B").Callback(() => there = clock.GetSimulationTime()));
                clock.AdvanceClock(100);
                Near(there, time, $"{by}, traffic {traffic}: its time");
                Near(v.DistanceEmpty, length, $"{by}, traffic {traffic}: its length");
            }
        // by time, empty by the long one and loaded by the short: the way a planner writes has the length of the one taken
        n.Tracks[0].MaxSpeed = 10; n.Tracks[0].Length = 1000; n.Tracks[1].Length = 1500;
        var roads = Net(n);
        var model = new TrafficNetworkTravel(new NetworkTravel(roads, 30) { SpeedLoaded = 12, RouteBy = RouteCriterion.Time }, new TrafficControl(roads));
        Near(model.PlanAlong(new[] { "A", "B" }, "A", "B", false).Value.Distance, 1500, "a planner's way, empty");
        Near(model.PlanAlong(new[] { "A", "B" }, "A", "B", true).Value.Distance, 1000, "and loaded");
    }

    static void TestCutShort()
    {
        // back home from B by S at 20 m/s: B–S free (30 s), S–A at 5 (120 s). Called at 10: at S at 40, not half way in time
        var n = TwoRoads();
        n.Tracks[1].Profile = null;
        var clock = new SimClock(1);
        var team = new ResourceDispatcher("Trucks", clock);
        var v = new TaskExecutor("Truck", clock, ResourceMode.Spatial) { HomeNode = "A", ReturnHome = true, ParkWhenIdle = true, Parking = new ParkingPool(new[] { "A" }), TravelModel = new NetworkTravel(Net(n), 20) };
        team.Add(v);
        v.Start(); team.Start();
        var log = new List<string>();
        void Ask(string where) => team.Request(new ResourceRequest(null, TaskType.Transport, (q, g) =>
            g[0].Execute(new TaskSequence(TaskType.Transport).Travel(where).Callback(() => log.Add(where + "@" + clock.GetSimulationTime())))) { Location = where });
        Ask("B");                                                     // 150 s, then home
        clock.Schedule(() => Ask("S"), 160);
        clock.AdvanceClock(400);
        Check(log.SequenceEqual(new[] { "B@150", "S@180" }), "to B, and stopped at S on its way home: " + string.Join(" ", log));
        Near(v.DistanceEmpty, 1200 + 600 + 600, "what it drove: there, half way back, home from S");
    }

    static void TestStopped()
    {
        var n = TwoRoads();
        n.Tracks[1].Profile = null;
        foreach (bool traffic in new[] { false, true })
        {
            var net = Net(n);
            var travel = new NetworkTravel(net, 20);
            var (v, clock) = Truck(traffic ? (ITravelModel)new TrafficNetworkTravel(travel, new TrafficControl(net)) : travel);
            double there = double.NaN;
            v.Execute(new TaskSequence(TaskType.Transport).Travel("B").Callback(() => there = clock.GetSimulationTime()));
            StopToken stop = null;
            clock.Schedule(() => stop = v.Stop(new StopRequest(ElementState.STOPPED, StopMode.Immediate)), 60);
            clock.Schedule(() =>
            {
                if (!traffic) Check(v.CurrentLeg.StepAt(80, out int i, out double f) && i == 0 && Math.Abs(f - 0.5) < 1e-12, $"stands half way along the first track ({i}, {f})");
                v.Resume(stop);
            }, 90);
            clock.AdvanceClock(1000);
            Near(there, 180, "30 s later");
        }
    }

    static SimulationConfig Model(NetworkConfig n, ResourceUnits units, double speed, double unitSeconds)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 1000, TimeUnitSeconds = unitSeconds, Network = n };
        var t = new ResourceTeamConfig { Id = "Trucks", Name = "Trucks", Travel = TravelKind.Network, Speed = speed, Units = units, RouteBy = RouteCriterion.Time };
        t.Members.Add(new ResourceMemberConfig { Name = "T1", HomeNode = "A" });
        c.ResourceTeams.Add(t);
        return c;
    }

    static HeadlessModelFactory Built(SimulationConfig c, out SimClock clock)
    {
        clock = new SimClock(1);
        var f = new HeadlessModelFactory(clock, enableLogging: false);
        f.BuildModel(c);
        return f;
    }

    static void TestRoadDeliveries()
    {
        // minutes at each limit in km/h: the lorries' own 80 on the motorway, 35 on the road of the works, 50 on the approach to the east
        double At(double metres, double kmPerHour) => metres / kmPerHour * 0.06;
        double main = At(1803, 70), north = main + At(4031, 35) + At(1601, 30), east = main + At(7000, 80) + At(1953, 50);
        var clock = new SimClock(1);
        var f = new HeadlessModelFactory(clock, enableLogging: false);
        f.BuildModel(SimuLean.Testing.ReferenceModels.RoadDeliveries());
        f.StartModel();
        clock.AdvanceClock(480);
        foreach (var (team, south, metres) in new[] { ("Fast", main + At(7000, 80) + At(3202, 70), 12005.0), ("Short", main + At(4925, 30), 6728.0) })
        {
            var lorries = f.Executors.Where(e => e.Name.StartsWith(team, StringComparison.Ordinal)).ToList();
            var travel = (NetworkTravel)lorries[0].TravelModel;
            Near(travel.TimeOf("Depot", "North", true), north, team + ", to the north"); Near(travel.TimeOf("Depot", "East", true), east, "to the east");
            Near(travel.TimeOf("Depot", "South", true), south, "to the south");
            int n = lorries.Count; double[] done = new[] { "North", "East", "South" }.Select(c => (double)f.Find(team + " " + c).GetStatsInputCount()).ToArray();
            double loaded = lorries.Sum(e => e.DistanceLoaded), said = done[0] * 7435 + done[1] * 10756 + done[2] * metres;
            Check(n == 3 && done.Min() > 5 && loaded >= said - 1 && loaded <= said + n * 12005, $"the metres loaded are those of its {done.Sum()} deliveries and of the ones under way: {loaded} and {said}");
        }
    }

    static void TestUnits()
    {
        // 1200 m at 5 m/s = 4 min; 2000 m at 6 m/s = 5.56 min
        foreach (var (units, speed) in new[] { (ResourceUnits.Physical, 6.0), (ResourceUnits.Model, 360.0) })
        {
            var f = Built(Model(TwoRoads(), units, speed, 60), out _);
            Near(((ITravelTimes)f.Executors.First().TravelModel).TimeOf("A", "B", false), 4, $"{units}: minutes by the street");
        }
    }

    static void TestProfiles()
    {
        var n = TwoRoads();
        n.Tracks[0].MaxSpeed = 10;                       // its own goes first
        n.Profiles[0].SpeedFactor = 0.5;                 // and the class's factor over both
        var net = Net(n);
        Check(net.Tracks[0].MaxSpeed == 5 && net.Tracks[1].MaxSpeed == 2.5 && net.Tracks[2].MaxSpeed == 0, "limits: " + string.Join(" ", net.Tracks.Select(t => t.MaxSpeed)));

        var c = Model(TwoRoads(), ResourceUnits.Model, 20, 1);
        c.ResourceTeams[0].RouteBy = RouteCriterion.Distance;
        var study = new Study(c) { Threads = 1, RunTime = 10 }.Factor("network:street.speedFactor", "1", "0.5").Factor("network:A-S.maxSpeed", "0", "10")
                                                              .Factor("team:Trucks.routeBy", "Distance", "Time");
        Check(study.Check().Ok && study.ScenarioCount == 8, "factors of a study: " + string.Join("; ", study.Check().Errors));
        var offered = ModelParameterCatalog.ForNetwork(c, "street");
        Check(offered.Select(p => p.Key).OrderBy(k => k).SequenceEqual(new[] { "maxSpeed", "speedFactor" }), "a class offers: " + string.Join(", ", offered.Select(p => p.Key)));
        Check(ModelParameterCatalog.Undecided(c).Count == 0, "every key decided: " + string.Join(", ", ModelParameterCatalog.Undecided(c)));
        var back = SimuLean.Data.MiniJson.Serialize(SimuLean.Optimization.ModelDescription.Of(c));
        Check(back.Contains("street: max 5 m/s, 2 tracks") && back.Contains("[street]"), "the model says it: " + back.Substring(Math.Max(0, back.IndexOf("network", StringComparison.Ordinal)), 300));
    }

    static List<string> WarningsOf(SimulationConfig c, params (string path, string[] levels)[] factors)
    {
        var study = new Study(c) { Threads = 1, RunTime = 10 };
        foreach (var (path, levels) in factors) study.Factor(path, levels);
        var check = study.Check();
        Check(check.Ok, "accepted: " + string.Join("; ", check.Errors));
        return check.Warnings;
    }

    static string Refused(SimulationConfig c, string path, params string[] levels)
        => string.Join(" | ", new Study(c) { Threads = 1, RunTime = 10 }.Factor(path, levels).Check().Errors);

    static void TestLimitTooHigh()
    {
        List<string> Told(double first, double second, double ofClass, double factor = 1)
        {
            var c = Model(TwoRoads(), ResourceUnits.Physical, 20, 1);
            c.Network.Tracks[0].MaxSpeed = first; c.Network.Tracks[1].MaxSpeed = second;
            c.Network.Profiles[0].MaxSpeed = ofClass; c.Network.Profiles[0].SpeedFactor = factor;
            return WarningsOf(c).Where(w => w.Contains("speed limit")).ToList();
        }
        var one = Told(80, 0, 5);
        Check(one.Count == 1 && one[0].Contains("80 m/s") && one[0].Contains("288 km/h") && one[0].Contains("22.2"), "80 for 22.2: " + string.Join(" | ", one));
        var both = Told(80, 800, 5);
        Check(both.Count == 1 && both[0].Contains("2 track(s)") && both[0].Contains("2880 km/h"), "two of them, one line: " + string.Join(" | ", both));
        Check(Told(0, 0, 80).Count == 1, "the class's: " + string.Join(" | ", Told(0, 0, 80)));
        foreach (var (a, b, k) in new[] { (0.0, 0.0, 0.0), (120 / 3.6, 0.0, 5.0), (0.0, 200 / 3.6, 130 / 3.6) })
            Check(Told(a, b, k).Count == 0, $"{a}, {b}, class {k}: as roads are: " + string.Join(" | ", Told(a, b, k)));
        Check(Told(20, 25, 80).Count == 0, "a class's limit that no track takes");
    }

    static void TestFactorTooHigh()
    {
        SimulationConfig Model80() => Model(TwoRoads(), ResourceUnits.Physical, 20, 1);
        List<string> Told(params string[] levels) => WarningsOf(Model80(), ("network:street.speedFactor", levels)).Where(w => w.Contains("speed factor")).ToList();
        var told = Told("0.8", "1", "80");
        Check(told.Count == 1 && told[0].Contains("'street'") && told[0].Contains("80 times") && told[0].Contains("0.8"), "80 for 0.8 is told: " + string.Join(" | ", told));
        Check(Told("0.5", "1", "1.1", "1.5", "2").Count == 0, "slower, and a little faster, is as meant: " + string.Join(" | ", Told("0.5", "1", "1.1", "1.5", "2")));
        // the limits the tracks have, not the one of the class that they do not take; whole km/h
        var c = Model80();
        c.Network.Profiles[0].SpeedFactor = 80;
        string Limits(double a, double b, double ofClass)
        {
            c.Network.Tracks[0].MaxSpeed = a / 3.6; c.Network.Tracks[1].MaxSpeed = b / 3.6; c.Network.Profiles[0].MaxSpeed = ofClass / 3.6;
            var bare = new NetworkConfig { Profiles = c.Network.Profiles, Tracks = null };
            Check(NetworkCheck.HighFactors(bare).Count() == 1, "a network without its list of tracks is told too");
            return NetworkCheck.HighFactors(c.Network).Single();
        }
        Check(Limits(70, 80, 50).Contains("(limits of 70 to 80 km/h become 5600 to 6400)"), "its tracks' own: " + Limits(70, 80, 50));
        Check(Limits(70, 0, 50).Contains("(limits of 50 to 70 km/h become 4000 to 5600)"), "one of its own, one of the class: " + Limits(70, 0, 50));
        Check(Limits(0, 0, 50).Contains("(50 km/h become 4000)"), "the class's alone: " + Limits(0, 0, 50));
        Check(!Limits(0, 0, 0).Contains("km/h"), "no limit: " + Limits(0, 0, 0));
        // the model's own value too, in a run's results
        c = Model80();
        c.Network.Profiles[0].SpeedFactor = 67;
        var f = Built(c, out _);
        f.StartModel();
        Check(SimuLean.Results.RunResults.Capture(f).Info.Warnings.Count(w => w.Text.Contains("67 times")) == 1, "a run carries it");
    }

    static void TestClassLimitNotReached()
    {
        var c = Model(TwoRoads(), ResourceUnits.Physical, 20, 1);
        List<string> Told(string path, params string[] levels) => WarningsOf(c, (path, levels)).Where(w => w.Contains(path)).ToList();
        Check(Told("network:street.maxSpeed", "10").Count == 0, "every track of the class takes it: " + string.Join(" | ", Told("network:street.maxSpeed", "10")));
        c.Network.Tracks[0].MaxSpeed = 8;
        var some = Told("network:street.maxSpeed", "10");
        Check(some.Count == 1 && some[0].Contains("1 of the 2 tracks") && some[0].Contains("speedFactor"), "one keeps its own: " + string.Join(" | ", some));
        c.Network.Tracks[1].MaxSpeed = 8;
        string none = Refused(c, "network:street.maxSpeed", "10");   // one level alone
        Check(none.Contains("changes nothing") && none.Contains("speedFactor"), "all keep their own, refused: " + none);
        Check(Told("network:street.speedFactor", "0.8").Count == 0, "the factor multiplies theirs");
        c.Levers = new List<string> { "network:street.maxSpeed: min=5 max=10", "network:street.speedFactor: min=0.5 max=1" };
        var levers = ExperimentCheck.Of(c);
        c.WarmupTime = 2 * c.MaxSimulationTime;
        Check(ExperimentCheck.Of(c).Levers.All(l => !string.Join(" ", l.Errors).Contains("warm-up")), "a lever is not refused for the model's warm-up");
        c.WarmupTime = 0;
        Check(levers.Ok && levers.Warnings.Count() == 1 && levers.Warnings.Single().Contains("maxSpeed") && levers.Warnings.Single().Contains("changes nothing"),
              "a lever on it too: " + string.Join(" | ", levers.Errors.Concat(levers.Warnings)));
        c.Levers.Clear();
        // the same for a class with nothing to multiply
        c.Network.Tracks[0].MaxSpeed = c.Network.Tracks[1].MaxSpeed = c.Network.Profiles[0].MaxSpeed = 0;
        none = Refused(c, "network:street.speedFactor", "0.8");
        Check(none.Contains("changes nothing"), "no limit to multiply: " + none);
        Check(WarningsOf(c, ("network:street.speedFactor", new[] { "0.8" }), ("network:street.maxSpeed", new[] { "10" })).All(w => !w.Contains("changes nothing")), "with a limit from another factor there is");
    }

    static void TestStraightOverScaledDrawing()
    {
        List<string> Told(double drawn, TravelKind travel, NetworkConfig n = null)
        {
            if (n == null)
            {
                n = TwoRoads();
                foreach (var node in n.Nodes) { node.X /= drawn; node.Z /= drawn; }
            }
            var c = Model(n, ResourceUnits.Physical, 20, 1);
            c.ResourceTeams[0].Travel = travel;
            c.Elements.Add(new ElementConfig("from", "Queue", "from")); c.Elements.Add(new ElementConfig("to", "Sink", "to"));
            c.Elements[0].Set("location", "A"); c.Elements[0].Set("transportBy.team", "Trucks"); c.Elements[1].Set("location", "B");
            c.Connections.Add(new ConnectionConfig("from", "to", "General"));
            return WarningsOf(c).Where(w => w.Contains("as drawn")).ToList();
        }
        var told = Told(100, TravelKind.Straight);
        Check(told.Count == 1 && told[0].Contains("'Trucks'") && told[0].Contains("100 times") && told[0].Contains("travel = Network"), "drawn at 1:100: " + string.Join(" | ", told));
        Check(Told(100, TravelKind.Network).Count == 0, "over the tracks the lengths are theirs");
        Check(Told(1, TravelKind.Straight).Count == 0, "drawn at its size a straight line is what it says");

        // imported places that lie on the road: what joins them to it has no length, drawn or real
        NetworkConfig Imported(double scale) => new Drawn().Road("highway=primary", 0, 0, 4000, 0, 8000, 0).Place("A", 0, 0).Place("B", 8000, 0).Import(s => s.Scale = scale).Network;
        told = Told(0, TravelKind.Straight, Imported(100));
        Check(told.Count == 1 && told[0].Contains("100 times"), "places on the road of a map at 1:100: " + string.Join(" | ", told));
        Check(Told(0, TravelKind.Network, Imported(100)).Count == 0 && Told(0, TravelKind.Straight, Imported(1)).Count == 0, "over the roads, or the map at its size");
        // only its home on the network, chosen; its stations where they are drawn
        List<string> HomeOnly(NetworkConfig n, string homeNode)
        {
            n.Nodes.Add(NetworkNodeConfig.Of("P", 5, 0, 5)); n.Nodes.Add(NetworkNodeConfig.Of("Q", 25, 0, 5));
            var c = Model(n, ResourceUnits.Physical, 20, 1);
            c.ResourceTeams[0].Travel = TravelKind.Straight;
            c.ResourceTeams[0].Members[0].HomeNode = homeNode;
            c.Elements.Add(new ElementConfig("from", "Queue", "from")); c.Elements.Add(new ElementConfig("to", "Sink", "to"));
            c.Elements[0].Set("location", "P"); c.Elements[0].Set("transportBy.team", "Trucks"); c.Elements[1].Set("location", "Q");
            c.Connections.Add(new ConnectionConfig("from", "to", "General"));
            return WarningsOf(c).Where(w => w.Contains("as drawn")).ToList();
        }
        string chosen = Imported(100).Tracks[0].From;
        told = HomeOnly(Imported(100), chosen);
        Check(told.Count == 1 && told[0].Contains($"its home '{chosen}'") && told[0].Contains("100 times"), "its home alone on the map: " + string.Join(" | ", told));
        Check(HomeOnly(Imported(1), chosen).Count == 0 && HomeOnly(Imported(100), "P").Count == 0, "the map at its size, or a home beside its stations");

        // no home chosen, and one station alone on the network
        List<string> StationOnly(NetworkConfig n, string location)
        {
            n.Nodes.Insert(0, NetworkNodeConfig.Of("P", 5, 0, 5)); n.Nodes.Add(NetworkNodeConfig.Of("Q", 25, 0, 5));
            var c = Model(n, ResourceUnits.Physical, 20, 1);
            c.ResourceTeams[0].Travel = TravelKind.Straight;
            c.ResourceTeams[0].Members[0].HomeNode = null;
            c.Elements.Add(new ElementConfig("from", "Queue", "from")); c.Elements.Add(new ElementConfig("to", "Sink", "to"));
            c.Elements[0].Set("location", location); c.Elements[0].Set("transportBy.team", "Trucks"); c.Elements[1].Set("location", "Q");
            c.Connections.Add(new ConnectionConfig("from", "to", "General"));
            return WarningsOf(c).Where(w => w.Contains("as drawn")).ToList();
        }
        told = StationOnly(Imported(100), chosen);
        Check(told.Count == 1 && told[0].Contains($"'{chosen}'") && told[0].Contains("100 times") && !told[0].Contains("home '"), "a station alone on the map: " + string.Join(" | ", told));
        Check(StationOnly(Imported(1), chosen).Count == 0 && StationOnly(Imported(100), "P").Count == 0, "the map at its size, or no place of the team on it");

        // one place on the way of another's road, and two that nothing joins
        var far = TwoRoads();
        far.Nodes.Add(NetworkNodeConfig.Of("X", 0, 0, 900));
        far.Tracks.RemoveAll(t => t.To == "B");
        Check(NetworkCheck.ScaleAt(far, new[] { "A", "B" }) == 0 && NetworkCheck.ScaleAt(far, new[] { "A", "S", "none" }) == 1, "places that no track joins are not compared");
    }

    // One lorry per road of kilometres makes the others wait behind it: right in an aisle, hardly ever on a map.
    static void TestOneVehiclePerRoad()
    {
        List<string> Told(double drawn, int vehicles, Action<SimulationConfig> set = null)
        {
            var n = TwoRoads();
            foreach (var node in n.Nodes) { node.X /= drawn; node.Z /= drawn; }
            var c = Model(n, ResourceUnits.Physical, 20, 1);
            c.ResourceTeams[0].Traffic = true;
            for (int i = 2; i <= vehicles; i++) c.ResourceTeams[0].Members.Add(new ResourceMemberConfig { Name = "T" + i, HomeNode = i % 2 == 0 ? "B" : "S" });
            c.Elements.Add(new ElementConfig("from", "Queue", "from")); c.Elements.Add(new ElementConfig("to", "Sink", "to"));
            c.Elements[0].Set("location", "A"); c.Elements[0].Set("transportBy.team", "Trucks"); c.Elements[1].Set("location", "B");
            c.Connections.Add(new ConnectionConfig("from", "to", "General"));
            set?.Invoke(c);
            return WarningsOf(c).Where(w => w.Contains("segmentCapacity")).ToList();
        }
        var told = Told(100, 2);
        Check(told.Count == 1 && told[0].Contains("'Trucks'") && told[0].Contains("100 times") && told[0].Contains("one vehicle at a time") && told[0].Contains("traffic = false"), "a map at 1:100: " + string.Join(" | ", told));
        told = Told(100, 2, c =>
        {
            var more = new ResourceTeamConfig { Id = "Vans", Name = "Vans", Travel = TravelKind.Network, Speed = 20, Traffic = true };
            more.Members.Add(new ResourceMemberConfig { Name = "V1", HomeNode = "S" });
            c.ResourceTeams.Add(more);
        });
        Check(told.Count == 1 && told[0].Contains("'Trucks', 'Vans'"), "two teams on it, told once: " + string.Join(" | ", told));
        void OnePlace(SimulationConfig c)
        {
            foreach (var m in c.ResourceTeams[0].Members) m.HomeNode = "A";
            c.Elements[1] = new ElementConfig("to", "Queue", "to");
            c.Elements[1].Set("location", "B"); c.Elements[1].Set("slotLabel", "at"); c.Elements[1].Set("workNodes", new List<string> { "B" });
        }
        told = Told(100, 2, OnePlace);
        Check(told.Count == 1 && told[0].Contains("100 times"), "where the loads go is chosen load by load: " + string.Join(" | ", told));
        Check(Told(1, 2, OnePlace).Count == 0, "the same in aisles");
        Check(Told(1, 2).Count == 0, "aisles drawn at their size: one at a time is what they are");
        Check(Told(100, 1).Count == 0, "one lorry waits for nobody");
        Check(Told(100, 2, c => c.Network.SegmentCapacity = 2).Count == 0, "with room for all");
        Check(Told(100, 2, c => c.ResourceTeams[0].Traffic = false).Count == 0, "without traffic");
        Check(Told(100, 2, c => c.Network.Tracks.ForEach(t => t.Capacity = 1)).Count == 0, "chosen for each track, as the sections of a railway");
    }

    static void TestTeamSettingVaried()
    {
        var c = Model(TwoRoads(), ResourceUnits.Physical, 20, 1);
        c.ResourceTeams[0].Members.Add(new ResourceMemberConfig { Name = "T2", HomeNode = "A" });
        c.ResourceTeams[0].TurnTime = 5;
        c.Elements.Add(new ElementConfig("from", "Queue", "from")); c.Elements.Add(new ElementConfig("to", "Sink", "to"));
        c.Elements[0].Set("location", "A"); c.Elements[0].Set("transportBy.team", "Trucks"); c.Elements[1].Set("location", "B");
        c.Connections.Add(new ConnectionConfig("from", "to", "General"));
        List<string> Of(params string[] traffic) => WarningsOf(c, ("team:Trucks.traffic", traffic)).Where(w => w.Contains("'Trucks'")).ToList();
        bool Queue(List<string> w) => w.Count(t => t.Contains("2 members start on node 'A'")) == 1;
        bool Ignored(List<string> w) => w.Count(t => t.Contains("turn time")) == 1;
        var both = Of("false", "true");
        Check(Queue(both) && Ignored(both), "each level's own: " + string.Join(" | ", both));
        Check(!Queue(Of("false", "false")) && !Ignored(Of("true", "true")), "and none of a value the study does not run");
        // a value that some scenarios have: which; one that all have: as in a run
        Check(both.Single(t => t.Contains("turn time")).StartsWith("Scenario '") && both.Single(t => t.Contains("turn time")).Contains("false"), "what one scenario says names it: " + string.Join(" | ", both));
        Check(Of("false").Single(t => t.Contains("turn time")).StartsWith("Team '"), "what all say names none: " + string.Join(" | ", Of("false")));
    }

    static void TestNegativeTeamTimes()
    {
        SimulationConfig With(Action<ResourceTeamConfig> set) { var c = Model(TwoRoads(), ResourceUnits.Physical, 20, 1); c.ResourceTeams[0].Traffic = true; set(c.ResourceTeams[0]); return c; }
        foreach (var (key, set) in new (string, Action<ResourceTeamConfig>)[] { ("turnTime", t => t.TurnTime = -5), ("turnTime", t => t.TurnTime = double.NaN), ("rerouteRetry", t => t.RerouteRetry = -1), ("speedLoaded", t => t.SpeedLoaded = -2) })
        {
            string why = string.Join(" | ", new Study(With(set)) { Threads = 1, RunTime = 10 }.Check().Errors);
            Check(why.Contains("'Trucks'") && why.Contains(key) && why.Contains("0 or more"), $"{key} below 0 is refused, naming it: {why}");
        }
        Check(Refused(With(_ => { }), "team:Trucks.turnTime", "0", "-5").Contains("turnTime"), "as a level too");
        Check(WarningsOf(With(t => { t.TurnTime = 0; t.RerouteRetry = 0; t.SpeedLoaded = 0; })).Count == 0 && WarningsOf(With(t => { t.TurnTime = 5; t.RerouteRetry = 30; t.SpeedLoaded = 15; })).Count == 0, "0 and more: in silence");
    }

    static void TestPlannerTold()
    {
        var t = new PlanTraffic();
        t.Tracks.Add(new PlanTrack { From = "A", To = "S", Length = 600, MaxSpeed = 5 });
        t.Tracks.Add(new PlanTrack { From = "S", To = "B", Length = 600 });
        Near(t.TimeOf(new[] { "A", "S", "B" }, 20), 150, "along a way");
        Near(t.TimeOf(new[] { "S", "B" }, 7), 600 / 7.0, "with no limit on it", 0);
        Check(double.IsNaN(t.TimeOf(new[] { "A", "B" }, 20)), "a step with no track");
    }

    private sealed class Gate : ICrossingUser 
    {
        public void CrossingClear(LevelCrossing crossing) { }
        public bool AwaitsCrossings(List<LevelCrossing> into) => false;
    }

    static void TestRerouteByTime()
    {
        // A – C1 – B is closed at C1; round it, the short slow way by S or the long free one by L
        foreach (var (by, time) in new[] { (RouteCriterion.Distance, 240.0), (RouteCriterion.Time, 100.0) })
        {
            var n = TwoRoads();
            n.Nodes.Add(NetworkNodeConfig.Of("C1", 500, 0, -100));
            n.Tracks.Add(new NetworkTrackConfig { From = "A", To = "C1", Length = 500 });
            n.Tracks.Add(new NetworkTrackConfig { From = "C1", To = "B", Length = 500 });
            var net = Net(n);
            var traffic = new TrafficControl(net, 1, 1);
            traffic.DeclareCrossing("C1");
            var (v, clock) = Truck(new TrafficNetworkTravel(new NetworkTravel(net, 20) { RouteBy = by }, traffic) { Reroute = true });
            traffic.Close(traffic.CrossingAt("C1"), new Gate());
            double there = double.NaN;
            v.Execute(new TaskSequence(TaskType.Transport).Travel("B").Callback(() => there = clock.GetSimulationTime()));
            clock.AdvanceClock(1000);
            Near(there, time, $"round it by {by}");
            Check(v.Reroutes == 1, "re-routed once");
        }
    }

    // With no limit, the way round is the same by time as by distance, also between ways of one length.
    static void TestRerouteWithoutLimits()
    {
        var n = new NetworkConfig();
        for (int x = 0; x < 6; x++)
            for (int z = 0; z < 6; z++)
            {
                n.Nodes.Add(NetworkNodeConfig.Of($"N{x}_{z}", x, 0, z));
                double k = 1 + ((x * 5 + z * 3) % 4) / 10.0;
                if (x > 0) n.Tracks.Add(new NetworkTrackConfig { From = $"N{x - 1}_{z}", To = $"N{x}_{z}", Length = k });
                if (z > 0) n.Tracks.Add(new NetworkTrackConfig { From = $"N{x}_{z - 1}", To = $"N{x}_{z}", Length = k });
            }
        string Driven(RouteCriterion by, string from, string to, out int reroutes)
        {
            var net = Net(n);
            var traffic = new TrafficControl(net, 1, 1);
            foreach (string c in new[] { "N2_2", "N3_3", "N2_3" }) { traffic.DeclareCrossing(c); traffic.Close(traffic.CrossingAt(c), new Gate()); }
            var (v, clock) = Truck(new TrafficNetworkTravel(new NetworkTravel(net, 1.3) { RouteBy = by }, traffic) { Reroute = true }, from);
            TravelLeg last = null;
            v.TravelStarted += (e, leg) => last = leg;
            v.Execute(new TaskSequence(TaskType.Transport).Travel(to));
            clock.AdvanceClock(1000);
            reroutes = v.Reroutes;
            return string.Join(",", last.Route) + " " + v.Location;
        }
        int apart = 0, round = 0;
        foreach (var a in n.Nodes)
            foreach (var b in n.Nodes)
            {
                if (a == b || "N2_2 N3_3 N2_3".Contains(a.Id) || "N2_2 N3_3 N2_3".Contains(b.Id)) continue;
                if (Driven(RouteCriterion.Distance, a.Id, b.Id, out int r) != Driven(RouteCriterion.Time, a.Id, b.Id, out _)) apart++;
                round += r;
            }
        Check(apart == 0 && round > 50, $"{apart} moves differ, {round} re-routes");
    }

    static void TestBadLimits()
    {
        var n = TwoRoads(); n.Tracks[2].Profile = "stret";
        Throws<FormatException>(() => Net(n), "street", "an unknown class, with the name it may be");
        n = TwoRoads(); n.Tracks[2].MaxSpeed = -1;
        Throws<FormatException>(() => Net(n), "A-L", "a negative limit");
        n = TwoRoads(); n.Profiles[0].SpeedFactor = 0;
        Throws<FormatException>(() => Net(n), "street", "a factor of 0 would stop everything");
        n = TwoRoads(); n.Profiles.Add(NetworkProfileConfig.Of("A", 3));
        Throws<FormatException>(() => Net(n), "node", "the name of a node");
        n = TwoRoads(); n.Profiles.Add(NetworkProfileConfig.Of("A-S", 3));
        Throws<FormatException>(() => Net(n), "a track", "the name of a track");
        n = TwoRoads(); n.Profiles.Add(NetworkProfileConfig.Of("network", 3));
        Throws<FormatException>(() => Net(n), "network itself", "the network's own name");
        n = TwoRoads(); n.Profiles.Add(NetworkProfileConfig.Of("street", 3));
        Throws<FormatException>(() => Net(n), "two", "twice");
    }
}
