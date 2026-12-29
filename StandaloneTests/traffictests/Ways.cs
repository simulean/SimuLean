using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SimuLean;
using SimuLean.Headless;
using SimuLean.Planning;
using SimuLean.Resources;
using SimuLean.Results;
using SimuLean.Serialization;

// Traffic along ways that a planner chose, not the shortest: avoidance plays forward whatever way each vehicle has.
static partial class Program
{
    sealed class WayChooser : IFleetPlanner, IPlannerReads
    {
        private readonly Random rng;   // null: says no ways
        private readonly bool changes;   // and others to those on the move, at every question
        public WayChooser(int? seed, bool changes) { rng = seed.HasValue ? new Random(seed.Value) : null; this.changes = changes; }
        public PlannerReads Reads => PlannerReads.Traffic;
        public void StartRun(PlannerRun run) { }
        public FleetPlan Plan(FleetSnapshot s)
        {
            var plan = new OptimalAssignment().Plan(s);
            if (rng != null)
                foreach (string m in plan.Members)
                    foreach (string id in plan.TasksOf(m))
                    {
                        var t = s.Task(id);
                        plan.Through(id, AnyWay(s.Traffic, s.Member(m).FreePlace, t.Pickup, rng), AnyWay(s.Traffic, t.Pickup, t.Drop, rng));
                    }
            if (changes)
                foreach (var m in s.Members)
                {
                    var v = s.Traffic.Vehicle(m.Id);
                    if (v.Way.Count > 0 && AnyWay(s.Traffic, v.Next ?? v.At, v.Way[v.Way.Count - 1], rng) is string[] way) plan.Reroute(m.Id, way);
                }
            return plan;
        }
    }

    // A way from one node to another that repeats none, drawn at random: it wanders until it gets there, and turns back out
    // of what does not lead there.
    static string[] AnyWay(PlanTraffic t, string from, string to, Random rng)
    {
        if (from == null || to == null || from == to) return null;
        var outOf = t.Tracks.ToLookup(w => w.From, w => w.To);
        var way = new List<string> { from };
        var seen = new HashSet<string> { from };
        var left = new Stack<List<string>>();
        left.Push(outOf[from].ToList());
        while (way.Count > 0)
        {
            if (way[way.Count - 1] == to) return way.ToArray();
            var next = left.Peek();
            if (next.Count == 0) { left.Pop(); way.RemoveAt(way.Count - 1); continue; }
            int i = rng.Next(next.Count);
            string n = next[i];
            next.RemoveAt(i);
            if (!seen.Add(n)) continue;
            way.Add(n);
            left.Push(outOf[n].ToList());
        }
        return null;
    }

    static (RunResults run, (ResourceDispatcher Team, int WaysTaken, int WaysNotTaken) planning, TrafficControl traffic) RunWithWays(SimulationConfig c, int? ways, bool changes = false)
    {
        var team = c.ResourceTeams.Single();
        team.Assignment = AssignmentMode.Batch;
        team.BatchPeriod = 0;
        var clock = new SimClock(c.Seed);
        var f = new HeadlessModelFactory(clock, enableLogging: false);
        f.BuildModel(c);
        var planning = new FleetPlanning(new WayChooser(ways, changes), null, 1e6);
        var fleet = f.Teams.Values.Single();
        fleet.Planning = planning;
        f.StartModel();
        clock.AdvanceClock(c.MaxSimulationTime);
        return (RunResults.Capture(f, "ways"), (fleet, planning.WaysTaken, planning.WaysNotTaken), f.Space.Traffic);
    }

    static void TestAvoidanceWithAnyWays()
    {
        const int seeds = 12;
        // per floor: the shortest, any ways, any ways without avoidance, and any ways changed on the move at every question
        // (on the large floor 36 vehicles wander over 400 m each: no order is found for some entries, which are made and counted)
        var report = new string[4 * (seeds + 1)];
        var forced = new long[report.Length];
        var uncertified = new long[report.Length];
        var metres = new double[report.Length];
        var ok = new bool[report.Length];
        Parallel.For(0, report.Length, new ParallelOptions { MaxDegreeOfParallelism = 6 }, k =>
        {
            int seed = k / 4 + 1, what = k % 4;
            bool large = seed > seeds;
            var mode = what == 2 ? TrafficDeadlocks.Resolve : TrafficDeadlocks.Avoid;
            var c = large ? Grid(1, mode, 1, 1800, 25, 22, 14, 36) : Grid(1, mode, seed);
            var (run, planning, traffic) = RunWithWays(c, what > 0 ? seed : (int?)null, what == 3);
            double stalled = run.Find(ResultScope.Model, "model")[ResultMetrics.Stalled];
            forced[k] = traffic.DeadlocksResolved;
            metres[k] = 1.0 / Delivered(run) * planning.Team.Members.Sum(m => m.DistanceTravelled);
            report[k] = $"{(large ? "22 x 14" : "seed " + seed)}, {new[] { "shortest", "any ways", "any ways, not avoiding", "changed on the move" }[what]}: {Delivered(run)} delivered, {metres[k]:0} m each, "
                      + $"forced {forced[k]}, uncertified {traffic.UncertifiedEntries}, ways {planning.WaysTaken} + {planning.WaysNotTaken}";
            uncertified[k] = traffic.UncertifiedEntries;
            ok[k] = what == 2 || (forced[k] == 0 || what != 0 && uncertified[k] > 0) && (uncertified[k] == 0 || what != 0) && !run.Info.Deadlocked && stalled == 0 && Delivered(run) > 30 && (planning.WaysTaken > 100) == (what > 0);
        });
        for (int k = 0; k < report.Length; k++) { Console.WriteLine("    " + report[k]); Check(ok[k], report[k]); }
        // a planner's long ways leave a run in thirty with an entry no order is found for (7 of 200 seeds), forced or not
        var small = Enumerable.Range(0, 4 * seeds).Where(k => k % 4 == 1 || k % 4 == 3).ToArray();
        Check(small.Count(k => uncertified[k] > 0) <= 4 && small.Sum(k => forced[k]) <= 2,
              $"on the small floors such entries are rare: in {small.Count(k => uncertified[k] > 0)} of {small.Length} runs, {small.Sum(k => forced[k])} forced");
        Check(Enumerable.Range(0, seeds + 1).All(i => forced[4 * i + 2] > 0), "without avoidance the same choice blocks on every floor");
        Check(Enumerable.Range(0, seeds + 1).All(i => metres[4 * i + 1] > 1.3 * metres[4 * i]), "and its ways are longer than the shortest");
    }
}
