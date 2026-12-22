// Traffic zones on models where zone control is the real rule of the floor: the crossings of an AMR grid (each a box of
// four nodes vehicles turn through), a block of narrow aisles one vehicle works in at a time, a one-lane bridge used both
// ways. Each runs with and without its zones, under Avoid and Resolve, on several seeds, watched every quarter second:
// the vehicles in each zone against its capacity, two working vehicles on one node, every vehicle's trips, the longest
// wait, the forced resolutions and the uncertified entries; and the run time against the same model without zones.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using SimuLean;
using SimuLean.Resources;
using SimuLean.Transport;

static partial class Program
{
    sealed class ZoneLayout
    {
        public TransportNetwork Net;
        public readonly List<(string id, string[] nodes, int capacity)> Zones = new List<(string, string[], int)>();
        // one per vehicle
        public string[] Homes;
        // the k-th trip of vehicle i: where to and the work there
        public Func<Random, int, int, (string node, double work)> Trip;
    }

    sealed class ZoneOutcome
    {
        public int Vehicles, TripsDone, TripsMin, Forced, Uncertified, Overlaps, OverCapacity, MaxIn, Entries, Finished;
        public double End, LongestWait, Ms;
        public bool AllDone => Finished == Vehicles;
        public string Waits;
        public override string ToString()
            => $"{(AllDone ? "all done" : $"STUCK ({Finished}/{Vehicles} done)")} at {End:F0}, trips {TripsDone} (min/vehicle {TripsMin}), forced {Forced}, uncertified {Uncertified}, " +
               $"max in a zone {MaxIn} (over capacity {OverCapacity} samples), overlaps {Overlaps}, longest wait {LongestWait:F0}, zone entries {Entries}";
    }

    // Runs the layout: each vehicle makes `trips` trips from its home, then drives home. watch: sampled every 0.25.
    static ZoneOutcome RunZones(ZoneLayout layout, bool withZones, TrafficDeadlocks mode, int seed, int trips,
                                double length = 0, double gap = 0, bool watch = true, double horizon = 200000,
                                Action<SimClock, TrafficControl, List<TaskExecutor>> extra = null)
    {
        var clock = new SimClock(seed);
        var traffic = new TrafficControl(layout.Net, 1, 1);
        if (withZones) foreach (var z in layout.Zones) traffic.DeclareZone(z.id, z.nodes, z.capacity);
        var model = new TrafficNetworkTravel(new NetworkTravel(layout.Net, 1), traffic) { Deadlocks = mode };
        var cars = new List<TaskExecutor>();
        for (int i = 0; i < layout.Homes.Length; i++)
        {
            var v = Car(clock, model, "V" + i, layout.Homes[i]);
            if (length > 0 || gap > 0) traffic.SetBody(v, length, gap);
            cars.Add(v);
        }
        Start(traffic, cars.ToArray());
        var o = new ZoneOutcome { Vehicles = cars.Count };
        var done = new int[cars.Count];
        var rnd = new Random(seed);
        for (int i = 0; i < cars.Count; i++)
        {
            var v = cars[i]; int me = i;
            var t = new TaskSequence(TaskType.Transport);
            for (int k = 0; k < trips; k++)
            {
                var (node, work) = layout.Trip(rnd, i, k);
                t.Travel(node);
                if (work > 0) t.Process(work);
                t.Callback(() => done[me]++);
            }
            t.Travel(layout.Homes[i]).Callback(() => { o.Finished++; o.End = clock.GetSimulationTime(); });
            Schedule(clock, rnd.NextDouble() * 5, () => v.Execute(t));
        }
        extra?.Invoke(clock, traffic, cars);
        if (watch)
        {
            var zoneSets = layout.Zones.Select(z => (z.capacity, set: new HashSet<string>(z.nodes))).ToList();
            void Look()
            {
                var held = cars.Select(c => (busy: !traffic.AgentOf(c).IsIdle, nodes: traffic.NodesHeldBy(c))).ToList();
                foreach (var (capacity, set) in zoneSets)
                {
                    int busyIn = held.Count(h => h.busy && h.nodes.Any(set.Contains));
                    o.MaxIn = Math.Max(o.MaxIn, busyIn);
                    if (busyIn > capacity) o.OverCapacity++;
                }
                var seen = new HashSet<string>();
                foreach (var h in held.Where(h => h.busy))
                    foreach (var n in h.nodes) if (!seen.Add(n)) o.Overlaps++;
                if (o.Finished < cars.Count) Schedule(clock, clock.GetSimulationTime() + 0.25, Look);
            }
            Schedule(clock, 0.25, Look);
        }
        var sw = Stopwatch.StartNew();
        clock.AdvanceClock(horizon);
        sw.Stop();
        o.Ms = sw.Elapsed.TotalMilliseconds;
        o.TripsDone = done.Sum();
        o.TripsMin = done.Min();
        o.Forced = traffic.DeadlocksResolved;
        o.Uncertified = traffic.UncertifiedEntries;
        o.LongestWait = traffic.LongestWait(clock.GetSimulationTime());
        if (withZones) o.Entries = traffic.ZoneStatistics(clock.GetSimulationTime()).Sum(z => z.entries);
        if (!o.AllDone) o.Waits = traffic.DescribeWaits() + " | " + string.Join(" | ", cars.Select(c => c.Name + " " + c.CurrentState + " " + string.Join(",", traffic.NodesHeldBy(c))));
        return o;
    }

    // ── the three floors ─────────────────────────────────────────────────

    // An AMR grid of cols × rows crossings of two-lane aisles (one lane each way). A crossing is a box of four nodes 1.5
    // apart the lanes go through — sw → se → ne → nw → sw — so a vehicle turns inside it; four vehicles in one box, each
    // wanting the next node, are a gridlock. Between boxes each lane has a node half way; the east- and westbound ones
    // have a station spur. Zones: each box, of capacity `boxCapacity`.
    static ZoneLayout AmrGrid(int cols, int rows, int vehicles, int boxCapacity = 1)
    {
        var net = new TransportNetwork();
        string B(int i, int j, string c) => $"b{i}_{j}{c}";
        var stations = new List<string>();
        var layout = new ZoneLayout { Net = net };
        for (int i = 0; i < cols; i++)
            for (int j = 0; j < rows; j++)
            {
                double x = 6 * i, z = 6 * j;
                net.AddNode(B(i, j, "sw"), x - 0.75, 0, z - 0.75); net.AddNode(B(i, j, "se"), x + 0.75, 0, z - 0.75);
                net.AddNode(B(i, j, "ne"), x + 0.75, 0, z + 0.75); net.AddNode(B(i, j, "nw"), x - 0.75, 0, z + 0.75);
                net.AddTrack(B(i, j, "sw"), B(i, j, "se"), 1.5, false); net.AddTrack(B(i, j, "se"), B(i, j, "ne"), 1.5, false);
                net.AddTrack(B(i, j, "ne"), B(i, j, "nw"), 1.5, false); net.AddTrack(B(i, j, "nw"), B(i, j, "sw"), 1.5, false);
                layout.Zones.Add(($"X{i}_{j}", new[] { B(i, j, "sw"), B(i, j, "se"), B(i, j, "ne"), B(i, j, "nw") }, boxCapacity));
            }
        for (int i = 0; i < cols; i++)
            for (int j = 0; j < rows; j++)
            {
                double x = 6 * i, z = 6 * j;
                if (i + 1 < cols)
                {
                    string e = $"e{i}_{j}", w = $"w{i}_{j}";
                    net.AddNode(e, x + 3, 0, z - 0.75); net.AddNode(w, x + 3, 0, z + 0.75);
                    net.AddTrack(B(i, j, "se"), e, 2.25, false); net.AddTrack(e, B(i + 1, j, "sw"), 2.25, false);
                    net.AddTrack(B(i + 1, j, "nw"), w, 2.25, false); net.AddTrack(w, B(i, j, "ne"), 2.25, false);
                    net.AddNode("st" + e, x + 3, 0, z - 2.25); net.AddTrack("st" + e, e, 1.5, true); stations.Add("st" + e);
                    net.AddNode("st" + w, x + 3, 0, z + 2.25); net.AddTrack("st" + w, w, 1.5, true); stations.Add("st" + w);
                }
                if (j + 1 < rows)
                {
                    string n = $"n{i}_{j}", s = $"s{i}_{j}";
                    net.AddNode(n, x + 0.75, 0, z + 3); net.AddNode(s, x - 0.75, 0, z + 3);
                    net.AddTrack(B(i, j, "ne"), n, 2.25, false); net.AddTrack(n, B(i, j + 1, "se"), 2.25, false);
                    net.AddTrack(B(i, j + 1, "sw"), s, 2.25, false); net.AddTrack(s, B(i, j, "nw"), 2.25, false);
                }
            }
        layout.Homes = stations.Take(vehicles).ToArray();
        layout.Trip = (rnd, i, k) => (stations[rnd.Next(stations.Count)], 3 + rnd.Next(6));
        return layout;
    }

    // A block of narrow aisles off a one-way ring R0 … R11 (3 apart): four dead-end aisles of five places (two-way
    // tracks, 2 apart) off R1, R4, R7 and R10. A vehicle picks in an aisle (10 to 25), takes the load to one of two depot
    // spurs (off R0 and R6), and so on; it parks on its own spur off the ring. Zones: each aisle, one vehicle at a time.
    // bays: each aisle's mouth has a way in and a way out of its own (R → H → A_0 → O → next R, one-way), so a vehicle
    // waiting for the aisle stands on H, off the ring, and the one coming out does not need its node.
    static ZoneLayout NarrowAisles(int vehicles, int aisleCapacity = 1, bool bays = false)
    {
        var net = new TransportNetwork();
        var layout = new ZoneLayout { Net = net };
        for (int i = 0; i < 12; i++) { double a = 2 * Math.PI * i / 12; net.AddNode("R" + i, 6 * Math.Cos(a), 0, 6 * Math.Sin(a)); }
        for (int i = 0; i < 12; i++) net.AddTrack("R" + i, "R" + (i + 1) % 12, 3, false);
        var aisles = new[] { 1, 4, 7, 10 };
        foreach (int r in aisles)
        {
            double a = 2 * Math.PI * r / 12;
            var places = new string[5];
            for (int d = 0; d < 5; d++)
            {
                places[d] = $"A{r}_{d}";
                net.AddNode(places[d], (8 + 2 * d) * Math.Cos(a), 0, (8 + 2 * d) * Math.Sin(a));
                if (d > 0 || !bays) net.AddTrack(d == 0 ? "R" + r : places[d - 1], places[d], 2, true);
            }
            if (bays)
            {
                string h = $"H{r}", o = $"O{r}";
                net.AddNode(h, 7 * Math.Cos(a - 0.1), 0, 7 * Math.Sin(a - 0.1)); net.AddNode(o, 7 * Math.Cos(a + 0.1), 0, 7 * Math.Sin(a + 0.1));
                net.AddTrack("R" + r, h, 1, false); net.AddTrack(h, places[0], 1, false);
                net.AddTrack(places[0], o, 1, false); net.AddTrack(o, "R" + (r + 1) % 12, 3, false);
            }
            layout.Zones.Add(("Aisle" + r, places, aisleCapacity));
        }
        foreach (int r in new[] { 0, 6 }) { net.AddNode("D" + r, 0, 0, 0.5 * r); net.AddTrack("D" + r, "R" + r, 2, true); }
        var parking = new[] { 2, 3, 5, 8, 9, 11, 2, 5 };
        layout.Homes = new string[vehicles];
        for (int i = 0; i < vehicles; i++)
        {
            string p = "P" + i;
            net.AddNode(p, 20 + i, 0, 20); net.AddTrack(p, "R" + parking[i % parking.Length], 2, true);
            layout.Homes[i] = p;
        }
        layout.Trip = (rnd, i, k) => k % 2 == 0
            ? ($"A{aisles[rnd.Next(4)]}_{rnd.Next(5)}", 10 + rnd.Next(16))
            : ("D" + (rnd.Next(2) == 0 ? 0 : 6), 3);
        return layout;
    }

    // Two one-way rings, west W0 … W5 and east E0 … E5 (4 apart), joined by a one-lane bridge B0 … B3 (two-way, 4 apart).
    // The bridge's ends have a way on and a way off of their own (W2 → Win → B0 → Wout → W3, E5 → Ein → B3 → Eout → E0),
    // so a vehicle waiting for the bridge stands off the ring. Stations: two spurs on each side; vehicles park on spurs of
    // their home side and go back and forth. Zone: the bridge, one vehicle at a time (bridgeCapacity).
    static ZoneLayout OneLaneBridge(int vehicles, int bridgeCapacity = 1)
    {
        var net = new TransportNetwork();
        var layout = new ZoneLayout { Net = net };
        for (int i = 0; i < 6; i++)
        {
            double a = 2 * Math.PI * i / 6;
            net.AddNode("W" + i, -20 + 5 * Math.Cos(a), 0, 5 * Math.Sin(a));
            net.AddNode("E" + i, 20 + 5 * Math.Cos(a), 0, 5 * Math.Sin(a));
        }
        for (int i = 0; i < 6; i++) { net.AddTrack("W" + i, "W" + (i + 1) % 6, 4, false); net.AddTrack("E" + i, "E" + (i + 1) % 6, 4, false); }
        for (int b = 0; b < 4; b++) { net.AddNode("B" + b, -6 + 4 * b, 0, 0); if (b > 0) net.AddTrack("B" + (b - 1), "B" + b, 4, true); }
        net.AddNode("Win", -11, 0, 1); net.AddNode("Wout", -11, 0, -1); net.AddNode("Ein", 11, 0, -1); net.AddNode("Eout", 11, 0, 1);
        net.AddTrack("W2", "Win", 4, false); net.AddTrack("Win", "B0", 4, false); net.AddTrack("B0", "Wout", 4, false); net.AddTrack("Wout", "W3", 4, false);
        net.AddTrack("E5", "Ein", 4, false); net.AddTrack("Ein", "B3", 4, false); net.AddTrack("B3", "Eout", 4, false); net.AddTrack("Eout", "E0", 4, false);
        layout.Zones.Add(("Bridge", new[] { "B0", "B1", "B2", "B3" }, bridgeCapacity));
        var west = new[] { "SW0", "SW4" }; var east = new[] { "SE2", "SE4" };
        net.AddNode("SW0", -12, 0, 2); net.AddTrack("SW0", "W0", 2, true); net.AddNode("SW4", -20, 0, -7); net.AddTrack("SW4", "W4", 2, true);
        net.AddNode("SE2", 18, 0, 7); net.AddTrack("SE2", "E2", 2, true); net.AddNode("SE4", 20, 0, -7); net.AddTrack("SE4", "E4", 2, true);
        string[] westPark = { "W1", "W5", "W3" }, eastPark = { "E1", "E3", "E5" };
        layout.Homes = new string[vehicles];
        for (int i = 0; i < vehicles; i++)
        {
            bool w = i % 2 == 0;
            string p = (w ? "PW" : "PE") + i;
            net.AddNode(p, w ? -30 : 30, 0, i);
            net.AddTrack(p, (w ? westPark : eastPark)[(i / 2) % 3], 2, true);
            layout.Homes[i] = p;
        }
        layout.Trip = (rnd, i, k) =>
        {
            bool toEast = (i % 2 == 0) == (k % 2 == 0);
            var side = toEast ? east : west;
            return (side[rnd.Next(2)], 5);
        };
        return layout;
    }

    // ── tests ────────────────────────────────────────────────────────────

    static readonly int[] ZoneSeeds = { 1, 2, 3, 4, 5 };

    // Every seed under `mode` with and without the zones: the totals printed; returns the outcomes with zones.
    static List<ZoneOutcome> CompareZones(string name, Func<ZoneLayout> build, TrafficDeadlocks mode, int trips, double length = 0, double gap = 0)
    {
        var with = new List<ZoneOutcome>();
        var without = new List<ZoneOutcome>();
        foreach (int seed in ZoneSeeds)
        {
            with.Add(RunZones(build(), true, mode, seed, trips, length, gap));
            without.Add(RunZones(build(), false, mode, seed, trips, length, gap));
        }
        string Sum(List<ZoneOutcome> l) =>
            $"done {l.Count(x => x.AllDone)}/{l.Count}, makespan avg {l.Average(x => x.End):F0}, forced {l.Sum(x => x.Forced)}, uncertified {l.Sum(x => x.Uncertified)}, " +
            $"max in a zone {l.Max(x => x.MaxIn)} (over capacity {l.Sum(x => x.OverCapacity)} samples), overlaps {l.Sum(x => x.Overlaps)}, longest wait {l.Max(x => x.LongestWait):F0}, min trips {l.Min(x => x.TripsMin)}";
        Console.WriteLine($"  {name}, {mode}: with zones    {Sum(with)}");
        Console.WriteLine($"  {name}, {mode}: without zones {Sum(without)}");
        return with;
    }

    // The run time of the layout with zones against without (no watching), the best of three per seed.
    static (double with, double without) ZoneCost(Func<ZoneLayout> build, TrafficDeadlocks mode, int trips, double length = 0, double gap = 0)
    {
        double w = 0, wo = 0;
        foreach (int seed in ZoneSeeds)
        {
            w += Enumerable.Range(0, 3).Min(_ => RunZones(build(), true, mode, seed, trips, length, gap, watch: false).Ms);
            wo += Enumerable.Range(0, 3).Min(_ => RunZones(build(), false, mode, seed, trips, length, gap, watch: false).Ms);
        }
        return (w, wo);
    }

    // What holds on every floor: every vehicle makes all its trips and gets home (no deadlock left standing, nobody
    // starved); a zone holds more working vehicles than its capacity, or two working vehicles one node, only through a
    // forced resolution; under Avoid a resolution is forced only after an uncertified entry. certified: inside the
    // guarantee — nothing forced, every entry certified.
    static void CheckZoneRuns(string name, List<ZoneOutcome> runs, int trips, TrafficDeadlocks mode, bool certified)
    {
        for (int s = 0; s < runs.Count; s++)
        {
            var o = runs[s];
            string at = $"{name} ({mode}), seed {ZoneSeeds[s]}";
            Check(o.AllDone && o.TripsMin == trips, $"{at}: every vehicle makes its {trips} trips and gets home — {o} {o.Waits}");
            Check(o.Forced > 0 || (o.OverCapacity == 0 && o.Overlaps == 0), $"{at}: no zone over its capacity, no two working vehicles on a node, without a forced resolution — {o}");
            if (mode == TrafficDeadlocks.Avoid)
                Check(o.Forced == 0 || o.Uncertified > 0, $"{at}: a forced resolution only after an uncertified entry — {o}");
            if (certified)
                Check(o.Forced == 0 && o.Uncertified == 0, $"{at}: nothing forced, every entry certified — {o}");
        }
    }

    static readonly TrafficDeadlocks[] BothModes = { TrafficDeadlocks.Avoid, TrafficDeadlocks.Resolve };

    // Boxes of capacity 1 add waits the look-ahead often cannot certify (a vehicle waits inside a box for the node after
    // it); boxes of capacity 3 keep the grid inside the guarantee.
    static void TestZonesAtAmrCrossings()
    {
        foreach (var mode in BothModes)
            CheckZoneRuns("AMR grid, boxes of capacity 1", CompareZones("AMR grid 4 × 3, boxes of capacity 1, 12 point vehicles", () => AmrGrid(4, 3, 12), mode, 20), 20, mode, false);
        CheckZoneRuns("AMR grid with bodies", CompareZones("AMR grid 4 × 3, boxes of capacity 1, 12 vehicles 1.2 long, gap 0.3", () => AmrGrid(4, 3, 12), TrafficDeadlocks.Avoid, 20, 1.2, 0.3), 20, TrafficDeadlocks.Avoid, false);
        foreach (var mode in BothModes)
            CheckZoneRuns("AMR grid, boxes of capacity 3", CompareZones("AMR grid 4 × 3, boxes of capacity 3, 16 point vehicles", () => AmrGrid(4, 3, 16, 3), mode, 20), 20, mode, mode == TrafficDeadlocks.Avoid);
        var (w, wo) = ZoneCost(() => AmrGrid(4, 3, 12), TrafficDeadlocks.Avoid, 20);
        Console.WriteLine($"  AMR grid run time (boxes of capacity 1, Avoid, 5 seeds): with zones {w:F0} ms, without {wo:F0} ms ({w / Math.Max(1, wo):F2} ×)");
        (w, wo) = ZoneCost(() => AmrGrid(4, 3, 16, 3), TrafficDeadlocks.Avoid, 20);
        Console.WriteLine($"  AMR grid run time (boxes of capacity 3, Avoid, 5 seeds): with zones {w:F0} ms, without {wo:F0} ms ({w / Math.Max(1, wo):F2} ×)");
    }

    // A vehicle that went into a zone and stood there waiting for the node past it keeps the whole zone, and the vehicles
    // queued for it with it: the careful play lets a vehicle in only when it can drive on through. Without that rule the
    // AMR grid of boxes of capacity 1 had 1 207 uncertified entries in five seeds (6 forced), the bridge with bodies 330.
    static void TestCarefulPlayDrivesThroughZones()
    {
        int grid = 0, gridForced = 0, bridge = 0;
        foreach (int seed in ZoneSeeds)
        {
            var o = RunZones(AmrGrid(4, 3, 12), true, TrafficDeadlocks.Avoid, seed, 20, watch: false);
            grid += o.Uncertified; gridForced += o.Forced;
            bridge += RunZones(OneLaneBridge(6), true, TrafficDeadlocks.Avoid, seed, 20, 5, 1, watch: false).Uncertified;
        }
        Check(grid <= 300 && gridForced <= 2, $"AMR grid, boxes of capacity 1 (Avoid, 5 seeds): few entries uncertified ({grid}, forced {gridForced})");
        Check(bridge <= 30, $"one-lane bridge with bodies 5 long (Avoid, 5 seeds): few entries uncertified ({bridge})");
    }

    // Dead-end aisles entered from the ring itself are outside the guarantee with or without zones: a vehicle at work
    // deep in an aisle comes out through its mouth, a move the look-ahead cannot see while it works, and one waiting for
    // the aisle on the ring node at the mouth blocks it. With a waiting bay off the ring and a way out of its own at each
    // mouth, the zones keep every entry certified (without them vehicles still meet in the aisles).
    static void TestZonesInNarrowAisles()
    {
        foreach (var mode in BothModes)
            CheckZoneRuns("narrow aisles", CompareZones("narrow aisles, 6 point vehicles", () => NarrowAisles(6), mode, 20), 20, mode, false);
        CheckZoneRuns("narrow aisles with bodies", CompareZones("narrow aisles, 6 vehicles 2.5 long, gap 0.5", () => NarrowAisles(6), TrafficDeadlocks.Avoid, 20, 2.5, 0.5), 20, TrafficDeadlocks.Avoid, false);
        foreach (var mode in BothModes)
            CheckZoneRuns("narrow aisles with bays", CompareZones("narrow aisles with a waiting bay at each mouth, 6 point vehicles", () => NarrowAisles(6, bays: true), mode, 20), 20, mode, mode == TrafficDeadlocks.Avoid);
        var (w, wo) = ZoneCost(() => NarrowAisles(6), TrafficDeadlocks.Avoid, 20);
        Console.WriteLine($"  narrow aisles run time (Avoid, 5 seeds): with zones {w:F0} ms, without {wo:F0} ms ({w / Math.Max(1, wo):F2} ×)");
    }

    // The check behind simulean_validate's warning (two-way tracks between junctions, where vehicles can meet head-on)
    // leaves out a two-way stretch inside a zone of capacity 1, and only that.
    static void TestZoneOfCapacityOneCoversItsTwoWayTracks()
    {
        List<string> Outside(int? capacity)
        {
            var layout = OneLaneBridge(6);
            var traffic = new TrafficControl(layout.Net, 1, 1);
            if (capacity is int c) traffic.DeclareZone("Bridge", layout.Zones[0].nodes, c);
            return traffic.NodesOutsideAvoidance();
        }
        var none = Outside(null);
        Check(none.Contains("B0") && none.Contains("B3"), $"a one-lane bridge without a zone: its ends are outside the avoidance ({string.Join(",", none)})");
        var one = Outside(1);
        Check(one.Count == 0, $"the bridge as a zone of capacity 1: no node outside the avoidance ({string.Join(",", one)})");
        var two = Outside(2);
        Check(two.Contains("B0") && two.Contains("B3"), $"the bridge as a zone of capacity 2: its ends are still outside ({string.Join(",", two)})");
    }

    static void TestZoneOnAOneLaneBridge()
    {
        foreach (var mode in BothModes)
        {
            var runs = CompareZones("one-lane bridge, 6 point vehicles", () => OneLaneBridge(6), mode, 20);
            CheckZoneRuns("one-lane bridge", runs, 20, mode, true);
            if (mode == TrafficDeadlocks.Resolve)
            {
                int without = ZoneSeeds.Sum(seed => RunZones(OneLaneBridge(6), false, mode, seed, 20, watch: false).Forced);
                Check(without > 0, $"one-lane bridge without its zone (Resolve): vehicles meet head-on and are forced through ({without})");
            }
        }
        var bodies = CompareZones("one-lane bridge, 6 vehicles 5 long, gap 1", () => OneLaneBridge(6), TrafficDeadlocks.Avoid, 20, 5, 1);
        CheckZoneRuns("one-lane bridge with bodies", bodies, 20, TrafficDeadlocks.Avoid, false);
        Check(bodies.Sum(o => o.Forced) == 0, $"one-lane bridge with bodies (Avoid): nothing forced ({bodies.Sum(o => o.Forced)}; uncertified {bodies.Sum(o => o.Uncertified)})");
        var (w, wo) = ZoneCost(() => OneLaneBridge(6), TrafficDeadlocks.Avoid, 20);
        Console.WriteLine($"  one-lane bridge run time (Avoid, 5 seeds): with zones {w:F0} ms, without {wo:F0} ms ({w / Math.Max(1, wo):F2} ×)");
    }

    // Edge cases on the bridge: two zones that touch (B0 B1 | B2 B3) and two that share nodes (B0 B1 B2 | B1 B2 B3), a
    // bridge of capacity 2 (two can meet head-on: under Resolve they are forced through), a vehicle stopping to work on
    // the bridge for a long time, a vehicle whose task ends on the bridge (it stands idle there and is driven past).
    static void TestZoneEdgeCases()
    {
        ZoneLayout Split(string[] a, string[] b)
        {
            var l = OneLaneBridge(6);
            l.Zones.Clear();
            l.Zones.Add(("Half1", a, 1)); l.Zones.Add(("Half2", b, 1));
            return l;
        }
        foreach (var mode in BothModes)
        {
            bool avoid = mode == TrafficDeadlocks.Avoid;
            CheckZoneRuns("bridge as two touching zones", CompareZones("bridge as two touching zones", () => Split(new[] { "B0", "B1" }, new[] { "B2", "B3" }), mode, 20), 20, mode, avoid);
            CheckZoneRuns("bridge as two zones sharing nodes", CompareZones("bridge as two zones sharing B1 B2", () => Split(new[] { "B0", "B1", "B2" }, new[] { "B1", "B2", "B3" }), mode, 20), 20, mode, avoid);
            CheckZoneRuns("bridge of capacity 2", CompareZones("bridge of capacity 2", () => OneLaneBridge(6, 2), mode, 20), 20, mode, avoid);
        }

        // a vehicle working 300 on the middle of the bridge: the others wait at its ends (TRAFFIC_ZONE_WAIT), nothing forced
        foreach (var mode in BothModes)
        {
            int zoneWaiters = 0;
            var o = RunZones(OneLaneBridge(6), true, mode, 1, 6, extra: (clock, traffic, cars) =>
            {
                var stopper = Car(clock, (TrafficNetworkTravel)cars[0].TravelModel, "Stopper", "SW0");
                stopper.Start();
                Schedule(clock, 30, () => stopper.Execute(new TaskSequence(TaskType.Process).Travel("B1").Process(300).Travel("SW0")));
                Schedule(clock, 200, () => zoneWaiters = cars.Count(c => c.CurrentState == ResourceStates.TRAFFIC_ZONE_WAIT));
            });
            Check(o.AllDone && o.Forced == 0 && o.OverCapacity == 0 && o.Overlaps == 0,
                  $"a vehicle working 300 on the bridge ({mode}): the others wait and all finish, nothing forced — {o} {o.Waits}");
            Check(zoneWaiters > 0, $"a vehicle working on the bridge ({mode}): vehicles wait at its ends in TRAFFIC_ZONE_WAIT ({zoneWaiters})");
        }

        // a vehicle whose task ends on the bridge stands there idle: the others are driven past it, as on a node
        {
            int besideIdle = 0;
            var o = RunZones(OneLaneBridge(6), true, TrafficDeadlocks.Avoid, 1, 6, extra: (clock, traffic, cars) =>
            {
                var idle = Car(clock, (TrafficNetworkTravel)cars[0].TravelModel, "Idle", "SW0");
                idle.Start();
                Schedule(clock, 30, () => idle.Execute(new TaskSequence(TaskType.Process).Travel("B2")));
                for (double t = 60; t < 2000; t += 0.25)
                    Schedule(clock, t, () => { if (traffic.ZoneOccupancy("Bridge") > 1) besideIdle++; });
            });
            Check(o.AllDone && o.Forced == 0, $"a vehicle standing idle on the bridge: the others finish, nothing forced — {o} {o.Waits}");
            Check(besideIdle > 0, $"a vehicle standing idle on the bridge is driven past: another vehicle on the bridge beside it ({besideIdle} samples)");
        }
    }

    // A zone's wait_total: a wait under way at the warm-up counts from it; a wait whose move is taken away (preempted)
    // still counts up to then. Line A - B - C - D, the zone {B, C}; S works 300 on C, V queues at A for the zone from 10.
    static void TestZoneWaitStatistics()
    {
        (TrafficControl traffic, TaskExecutor v) Floor(SimClock clock)
        {
            var net = Line("A", "B", "C", "D");
            var traffic = new TrafficControl(net, 1, 1);
            traffic.DeclareZone("Z", new[] { "B", "C" }, 1);
            var model = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic) { Deadlocks = TrafficDeadlocks.Resolve };
            var s = Car(clock, model, "S", "C");
            var v = Car(clock, model, "V", "A");
            Start(traffic, s, v);
            Schedule(clock, 0, () => s.Execute(new TaskSequence(TaskType.Process).Process(300)));
            Schedule(clock, 10, () => v.Execute(new TaskSequence(TaskType.Transport).Travel("D")));
            return (traffic, v);
        }
        {
            var clock = new SimClock(1);
            var (traffic, v) = Floor(clock);
            Schedule(clock, 100, () => traffic.ResetStatistics());
            clock.AdvanceClock(1000);
            var z = traffic.ZoneStatistics(1000)[0];
            Near(z.waitTotal, 200, "a zone wait under way at the warm-up counts from it (300 - 100)", 1e-6);
            Check(v.Location == "D", "V got through once S was done: " + v.Location);
        }
        {
            var clock = new SimClock(1);
            var (traffic, v) = Floor(clock);
            Schedule(clock, 50, () => v.Preempt(PreemptMode.None));
            clock.AdvanceClock(1000);
            var z = traffic.ZoneStatistics(1000)[0];
            Check(z.waits == 1, $"V's wait at the zone is counted once ({z.waits})");
            Near(z.waitTotal, 40, "a zone wait ended by a preemption counts up to it (50 - 10)", 1e-6);
        }
    }
}
