using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimuLean;
using SimuLean.Planning;
using SimuLean.Resources;
using SimuLean.Serialization;
using SimuLean.Transport;

// The network and its traffic, as a planner is told of them.
static partial class Program
{
    // Told of the traffic; keeps nothing (a snapshot of a large network is large).
    sealed class SeesTraffic : IFleetPlanner, IPlannerReads
    {
        private readonly Func<FleetSnapshot, FleetPlan> plan;
        public SeesTraffic(Func<FleetSnapshot, FleetPlan> plan, PlannerReads reads = PlannerReads.Traffic) { this.plan = plan; Reads = reads; }
        public PlannerReads Reads { get; }
        public void StartRun(PlannerRun run) { }
        public FleetPlan Plan(FleetSnapshot s) => plan(s);
    }

    sealed class Barrier : ICrossingUser
    {
        public void CrossingClear(LevelCrossing crossing) { }
        public bool AwaitsCrossings(List<LevelCrossing> into) => false;
    }

    static void TrafficTests()
    {
        Run("Traffic (by hand): tracks, crossings, zones, and where each vehicle is, another team's too", TestTrafficByHand);
        Run("Waits per track (by hand): of the last ten that asked for it, each way, and of those still waiting; a warm-up keeps them", TestWaitsByHand);
        Run("Waits per track: one that goes another way waited for the track it gave up", TestWaitGivenUp);
        Run("Traffic: told only to who reads it, and in a team that drives under it", TestTrafficNotRead);
        Run("Traffic in a terminal: at every question each vehicle is on the tracks it is said to be on; looking changes nothing", TestTrafficTerminal);
        Run("Python: a planner that reads the traffic gives the same run as in this one", TestTrafficPython);
    }

    // A - B - C - D - E, 10 m each, and F beside D. V carries from A to C (1 m/s, 0.5 loaded, 1 s to load; its body and gap 4 m); V2
    // stands at F; W, of another team, wants to go from E to C and D is a closed crossing.
    static List<FleetSnapshot> TrafficByHand(out TrafficControl traffic)
    {
        var clock = new SimClock(1);
        var net = Line("A", "B", "C", "D", "E");
        net.AddNode("F", 30, 0, 10);
        net.AddNode("alone", 90, 0, 0);
        net.AddTrack("D", "F", 10, true, TrackType.TravelPath);
        net.AddTrack("A", "B", 15, true, TrackType.TravelPath);    // a longer one beside the first
        net.AddTrack("A", "C", 1, true, TrackType.Conveyor);       // not for vehicles
        net.AddTrack("B", "F", 50, false, TrackType.TravelPath);   // one way
        traffic = new TrafficControl(net, 1, 1);
        traffic.DeclareZone("middle", new[] { "C", "B" }, 2);
        var crossing = traffic.DeclareCrossing("D");
        var control = traffic;
        TaskExecutor Vehicle(string name, string home, double speed, double loaded)
        {
            var v = Robot(clock, name, home, net);
            v.TravelModel = new TrafficNetworkTravel(new NetworkTravel(net, speed) { SpeedLoaded = loaded }, control);
            control.AddMember(v);
            return v;
        }
        TaskExecutor v1 = Vehicle("V", "A", 1, 0.5), v2 = Vehicle("V2", "F", 1, 0.5), w = Vehicle("V", "E", 2, 0);
        traffic.SetBody(v1, 3, 1);
        var seen = new List<FleetSnapshot>();
        var team = Team(clock, new SeesTraffic(s => { seen.Add(s); return seen.Count == 1 ? new OptimalAssignment().Plan(s) : new FleetPlan(); }), 0, 1000, v1, v2);
        w.Start();
        traffic.Reset();
        traffic.Close(crossing, new Barrier());
        Schedule(clock, 0, () => team.Request(Move(clock, "A", "C")));
        Schedule(clock, 0, () => w.Execute(new TaskSequence(TaskType.Transport).Travel("C")));
        Schedule(clock, 5, () => team.Request(Move(clock, "F", "B")));
        Schedule(clock, 12, () => v1.Stop(new StopRequest { Mode = StopMode.Immediate }));
        Schedule(clock, 13, () => team.Request(Move(clock, "F", "B")));
        clock.AdvanceClock(14);
        return seen;
    }

    static void TestTrafficByHand()
    {
        var seen = TrafficByHand(out _);
        Check(seen.All(s => PlanJson.Write(PlanJson.ReadSnapshot(PlanJson.Write(s))) == PlanJson.Write(s)), "written, read and written again: the same text");
        foreach (bool read in new[] { false, true })
        {
            var s = seen.First(x => x.Now == 5);
            if (read) s = PlanJson.ReadSnapshot(PlanJson.Write(s));
            var t = s.Traffic;
            string Track(string a, string b) { var w = t.Tracks.SingleOrDefault(x => x.From == a && x.To == b); return w == null ? "none" : $"{w.Length} {w.Capacity} {string.Join(",", w.Held)}"; }
            PlanNode Of(string id) => t.Nodes.Single(n => n.Id == id);
            Check(t.Tracks.Count == 11 && Track("A", "B") == "10 1 V" && Track("B", "A") == "10 1 V", $"one per direction, the shortest of two; both held ({t.Tracks.Count}, {Track("A", "B")}, {Track("B", "A")})");
            Check(Track("A", "C") == "none" && Track("B", "F") == "50 1 " && Track("F", "B") == "none", "only what a vehicle may drive");
            Check(string.Join(" ", t.Nodes.Select(n => n.Id)) == "A B C D E F" && t.Nodes.All(n => n.Capacity == 1) && Of("F").X == 30 && Of("F").Z == 10, "the nodes with tracks");
            Check(t.Nodes.Where(n => n.Closed).Single().Id == "D", "the closed crossing");
            Check(string.Join(" ", t.Nodes.Select(n => string.Join(",", n.Held))) == "V V   V#2 V2", $"who holds each node, bodies too ({string.Join(" ", t.Nodes.Select(n => string.Join(",", n.Held)))})");
            var z = t.Zones.Single();
            Check(z.Id == "middle" && z.Capacity == 2 && string.Join(",", z.Nodes) == "B,C" && z.Held.Single() == "V", "the zone");
            PlanVehicle v = t.Vehicle("V"), idle = t.Vehicle("V2"), other = t.Vehicle("V#2");
            Check(t.Vehicles.Count == 3 && v.State == PlanVehicleState.Driving && v.At == "A" && v.Next == "B" && string.Join(",", v.Way) == "B,C", "one that drives");
            Near(v.NextAt, 21, "loaded at 1, 10 m at 0.5");
            Check(v.Loaded && v.Speed == 1 && v.SpeedLoaded == 0.5 && v.Reach == 4, "its speeds and its body");
            Check(idle.State == PlanVehicleState.Idle && idle.At == "F" && idle.Next == null && idle.Way.Count == 0 && double.IsNaN(idle.NextAt) && !idle.Loaded, "one that stands");
            Check(s.Member("V#2") == null && other.State == PlanVehicleState.Waiting && other.At == "E" && other.Next == null && string.Join(",", other.Way) == "D,C" && other.SpeedLoaded == 2,
                "another team's, of the same name, before the closed crossing");
        }
        var stopped = seen.Last().Traffic;
        var held = stopped.Vehicle("V");
        Check(seen.Last().Now == 13 && held.State == PlanVehicleState.Stopped && held.At == "A" && held.Next == "B" && double.IsNaN(held.NextAt), "stopped on its way: when it arrives is not known");
        Check(stopped.Nodes[0].Held.Count == 0 && stopped.Nodes[1].Held.Single() == "V", "its body left A at 9");
        Check(PlanJson.ReadHello("{\"type\":\"hello\",\"version\":0,\"reads\":[\"traffic\"]}").Reads == PlannerReads.Traffic, "a program says it reads it");
    }

    // What is told of the traffic at `times`: a member that stands apart is offered work, which is left out.
    static Dictionary<double, PlanTraffic> TrafficAt(SimClock clock, TransportNetwork net, TrafficControl traffic, params double[] times)
    {
        var seen = new Dictionary<double, PlanTraffic>();
        net.AddNode("apart", 0, 0, 50);
        net.AddNode("apart2", 0, 0, 60);
        net.AddTrack("apart", "apart2", 10, true, TrackType.TravelPath);
        var looks = Robot(clock, "looks", "apart", net);
        looks.TravelModel = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic);
        var team = Team(clock, new SeesTraffic(s => { seen[s.Now] = PlanJson.ReadSnapshot(PlanJson.Write(s)).Traffic; return new FleetPlan(); }), 0, 1e6, looks);
        foreach (double t in times) Schedule(clock, t, () => team.Request(Move(clock, "apart", "apart2")));
        return seen;
    }

    static void Waits(PlanTraffic t, string from, string to, double wait, double at, string what)
    {
        var w = t.Tracks.Single(x => x.From == from && x.To == to);
        Check((double.IsNaN(wait) ? double.IsNaN(w.Wait) : Math.Abs(w.Wait - wait) < 1e-9) && (double.IsNaN(at) ? double.IsNaN(w.WaitAt) : w.WaitAt == at),
            $"{what}: {from} to {to} waits {w.Wait} as of {w.WaitAt}, expected {wait} as of {at}");
    }

    // Three vehicles at A for C at t = 0, one at a time on a track (10 s each): they wait 0, 10 and 20 for A - B.
    static void TestWaitsByHand()
    {
        var clock = new SimClock(1);
        var net = Line("A", "B", "C");
        var traffic = new TrafficControl(net);
        var seen = TrafficAt(clock, net, traffic, 5, 15, 25, 1000);
        var v = Enumerable.Range(1, 3).Select(i => Robot(clock, "V" + i, "A", net)).ToList();
        foreach (var x in v) { x.TravelModel = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic); x.Start(); }
        void Go(TaskExecutor x, string to) => x.Execute(new TaskSequence(TaskType.Transport).Travel(to));
        Schedule(clock, 0, () => v.ForEach(x => Go(x, "C")));
        Schedule(clock, 12, () => traffic.ResetStatistics());
        for (int trip = 0; trip < 10; trip++)
        {
            Schedule(clock, 100 + 60 * trip, () => Go(v[0], "A"));
            Schedule(clock, 130 + 60 * trip, () => Go(v[0], "C"));
        }
        clock.AdvanceClock(1001);
        Waits(seen[5], "A", "B", 10.0 / 3, 5, "one entered at once and two wait since 0");
        Waits(seen[5], "B", "A", double.NaN, double.NaN, "nobody asked for it that way");
        Waits(seen[15], "A", "B", 25.0 / 3, 15, "0, 10, and one that waits since 0, before the warm-up");
        Waits(seen[25], "A", "B", 10, 20, "0, 10 and 20");
        Waits(seen[1000], "A", "B", 0, 670, "ten since then that did not wait: the old ones are forgotten");
        Waits(seen[1000], "B", "A", 0, 650, "the other way");
    }

    // From S to E over X1 (10 + 10) or X2 (15 + 15), both closed; X2 opens at 7.
    static void TestWaitGivenUp()
    {
        var clock = new SimClock(1);
        var net = new TransportNetwork();
        foreach (var (id, x, z) in new[] { ("S", 0, 0), ("X1", 10, 0), ("X2", 10, 10), ("E", 20, 0) }) net.AddNode(id, x, 0, z);
        foreach (var (a, b, l) in new[] { ("S", "X1", 10), ("X1", "E", 10), ("S", "X2", 15), ("X2", "E", 15) }) net.AddTrack(a, b, l, false, TrackType.TravelPath);
        var traffic = new TrafficControl(net);
        LevelCrossing x1 = traffic.DeclareCrossing("X1"), x2 = traffic.DeclareCrossing("X2");
        var seen = TrafficAt(clock, net, traffic, 5, 30);
        var v = Robot(clock, "V", "S", net);
        v.TravelModel = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic) { Reroute = true };
        v.Start();
        var barrier = new Barrier();
        traffic.Close(x1, barrier);
        traffic.Close(x2, barrier);
        Schedule(clock, 0, () => v.Execute(new TaskSequence(TaskType.Transport).Travel("E")));
        Schedule(clock, 7, () => traffic.Open(x2, barrier));
        clock.AdvanceClock(40);
        Waits(seen[5], "S", "X1", 5, 5, "it waits for the crossing on its way");
        Waits(seen[5], "S", "X2", double.NaN, double.NaN, "the other way is not asked for");
        Waits(seen[30], "S", "X1", 7, 7, "it gave it up");
        Waits(seen[30], "S", "X2", 0, 7, "and entered the other at once");
        Check(v.Reroutes == 1 && v.Location == "E", $"it went round ({v.Reroutes}, {v.Location})");
    }

    static void TestTrafficNotRead()
    {
        int asked = 0;
        Results(Shop(1, false), () => new SeesTraffic(s => { asked++; Check(s.Traffic == null && !PlanJson.Write(s).Contains("traffic"), "a network without traffic control"); return FleetPlan.None; }));
        var c = Shop(1, false);
        foreach (var t in c.ResourceTeams) t.Traffic = true;
        Results(c, () => new SeesTraffic(s => { asked++; Check(s.Traffic == null && !PlanJson.Write(s).Contains("traffic"), "not read"); return FleetPlan.None; }, PlannerReads.Announced));
        Check(asked > 20, $"asked {asked} times");
    }

    static SimulationConfig Terminal(double horizon)
    {
        var c = SimuLean.Testing.ReferenceModels.All().First(m => m.Key == "container_terminal").Value;
        var agv = c.ResourceTeams.Single(t => t.Name == "AGV");
        agv.Assignment = AssignmentMode.Batch;
        agv.BatchPeriod = 0;
        c.MaxSimulationTime = horizon;
        return c;
    }

    // What is wrong with what is told (null: nothing).
    static string WrongTraffic(FleetSnapshot s)
    {
        var t = s.Traffic;
        if (t == null) return "none";
        if (t.Vehicles.Select(v => v.Id).Distinct().Count() != t.Vehicles.Count) return "two vehicles of one id";
        if (s.Members.Any(m => t.Vehicle(m.Id) == null)) return "a member that is not among the vehicles";
        var tracks = t.Tracks.ToDictionary(w => (w.From, w.To));
        var nodes = t.Nodes.ToDictionary(n => n.Id);
        foreach (var v in t.Vehicles)
        {
            if (v.At == null || !nodes.ContainsKey(v.At)) return $"{v.Id} is nowhere ({v.At})";
            string at = v.At;
            foreach (string n in v.Way) { if (!tracks.ContainsKey((at, n))) return $"{v.Id}: no track from {at} to {n}"; at = n; }
            if (v.Next != null && (v.Way.Count == 0 || v.Way[0] != v.Next)) return $"{v.Id}: its next node is not the first of its way";
            if (v.State != PlanVehicleState.Driving) { if (v.State == PlanVehicleState.Waiting && v.Way.Count == 0) return $"{v.Id} waits for nothing"; continue; }
            if (!(v.NextAt >= s.Now - 1e-9)) return $"{v.Id} should have arrived at {v.NextAt}";
            if (!tracks[(v.At, v.Next)].Held.Contains(v.Id)) return $"{v.Id} is not on its track";
            if (nodes[v.Next].Capacity > 0 && !nodes[v.Next].Held.Contains(v.Id)) return $"{v.Id} has not reserved {v.Next}";
        }
        foreach (var w in t.Tracks)
            if (!double.IsNaN(w.Wait) && !(w.Wait >= 0 && w.WaitAt <= s.Now)) return $"{w.From} to {w.To}: waits {w.Wait} as of {w.WaitAt}";
        foreach (var w in t.Tracks)
            if (w.Held.Count > w.Capacity || w.Held.Any(id => t.Vehicle(id) == null)) return $"{w.From} to {w.To}: {string.Join(",", w.Held)} of {w.Capacity}";
        return null;
    }

    static void TestTrafficTerminal()
    {
        const double horizon = 3 * 3600;
        int asked = 0, driving = 0, waiting = 0, closed = 0, size = 0, waits = 0;
        double took = 0;
        string wrong = null;
        string told = Results(Terminal(horizon), () => new SeesTraffic(s =>
        {
            asked++;
            if (WrongTraffic(s) is string w) wrong ??= $"t = {s.Now}: {w}";
            driving += s.Traffic.Vehicles.Count(v => v.State == PlanVehicleState.Driving);
            waiting += s.Traffic.Vehicles.Count(v => v.State == PlanVehicleState.Waiting);
            closed += s.Traffic.Nodes.Count(n => n.Closed);
            waits = s.Traffic.Tracks.Count(w => w.Wait > 0);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            size = Math.Max(size, PlanJson.Write(s).Length);
            took += watch.Elapsed.TotalMilliseconds;
            return FleetPlan.None;
        }), team: "AGV");
        Console.WriteLine($"    {asked} questions, up to {size / 1024} KB each, {took / Math.Max(1, asked):0.0} ms to write one");
        Check(wrong == null, wrong);
        Check(asked > 50 && driving > 50 && waiting > 5 && closed > 5 && waits > 5, $"{asked} questions: {driving} driving, {waiting} waiting, {closed} crossings closed, {waits} tracks waited for");
        Same(Results(Terminal(horizon), () => new SeesTraffic(s => FleetPlan.None, PlannerReads.None), team: "AGV"), told, "the same run as with a planner that does not read it");
        SimulationConfig EveryTwoSeconds() { var c = Terminal(3600); c.ResourceTeams.Single(t => t.Name == "AGV").BatchPeriod = 2; return c; }
        Same(Results(EveryTwoSeconds(), null), Results(EveryTwoSeconds(), () => new SeesTraffic(s => { PlanJson.Write(s); return FleetPlan.None; }), team: "AGV"), "in batches, the same run as without a planner");
    }

    static void TestTrafficPython()
    {
        string python = Python();
        if (python == null) { Console.WriteLine("  skipped: no Python 3 on this machine"); return; }
        string root = AppContext.BaseDirectory;
        while (root != null && !File.Exists(Path.Combine(root, "Tools", "Planner", "simulean_planner.py"))) root = Path.GetDirectoryName(root);
        string folder = Path.Combine(Path.GetTempPath(), "simulean-traffic-" + Guid.NewGuid().ToString("N")), script = Path.Combine(folder, "traffic.py");
        Directory.CreateDirectory(folder);
        try
        {
            // each task to the free member with fewest vehicles between them on its way there, by a search of its own
            File.WriteAllText(script, $@"
import sys
sys.path.insert(0, r'{Path.Combine(root, "Tools", "Planner")}')
from simulean_planner import serve
def quiet(state):
    t = state.traffic
    assert all(m.id in t.vehicles for m in state.members)
    for v in t.vehicles.values():
        for a, b in zip([v.at] + v.way, v.way): assert t.tracks[a][b]['length'] > 0 and (t.tracks[a][b]['wait'] or 0) >= 0
        assert v.next is None or v.next == v.way[0]
    busy = sum(v.state in ('driving', 'waiting') for v in t.vehicles.values()) + sum(n['closed'] for n in t.nodes.values())
    free = [m for m in state.members if m.free]
    plan = {{}}
    for task in state.tasks:
        able = [m for m in free if m.id in task.eligible]
        if able:
            m = able[busy % len(able)]
            plan[m.id] = [task.id]
            free.remove(m)
    return plan
serve(quiet, reads=['traffic'])
");
            FleetPlan Quiet(FleetSnapshot s)
            {
                int busy = s.Traffic.Vehicles.Count(v => v.State == PlanVehicleState.Driving || v.State == PlanVehicleState.Waiting) + s.Traffic.Nodes.Count(n => n.Closed);
                var free = s.Members.Where(m => m.State == PlanMemberState.Free).ToList();
                var plan = new FleetPlan();
                foreach (var t in s.Tasks)
                {
                    var able = free.Where(m => t.Eligible.Contains(m.Id)).ToList();
                    if (able.Count == 0) continue;
                    var m = able[busy % able.Count];
                    plan.Give(m.Id, t.Id);
                    free.Remove(m);
                }
                return plan;
            }
            var there = new ExternalPlanner(new PlannerProgram { Name = "traffic", Executable = python, Arguments = new List<string> { script } });
            string run;
            try { run = Results(Terminal(2400), () => there, team: "AGV"); }
            finally { there.EndRun(); }   // (its process is given back, so that it can be closed)
            Same(run, Results(Terminal(2400), () => new SeesTraffic(Quiet), team: "AGV"), "the same run");
        }
        finally { PlannerProcesses.CloseUnused(5); Directory.Delete(folder, true); }
    }
}
