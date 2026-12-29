// Standalone tests of fleet allocation: who chooses between a team's free members and its waiting requests (task first,
// resource first, a batch), the assignment solver behind the batch, the request field "distance", an assignment rule, the
// team keys and their errors, and the members' distance counters. The defaults keep the dispatching before them (the
// reference baselines guard that).
// Run: dotnet run  (from StandaloneTests/allocationtests)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using SimuLean;
using SimuLean.Collections;
using SimuLean.Resources;
using SimuLean.Rules;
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
        Run("Solver: the batch never gives fewer pairs, nor a higher total cost, than the greedy order on the same snapshot", TestNeverWorseThanGreedy);
        Run("Solver: the optimum of small matrices (all permutations), rectangular both ways, pairs not allowed left out", TestOptimumAgainstBruteForce);
        Run("Solver: ties go to the earlier member for the earlier request (deterministic)", TestTies);
        Run("Solver: 80 members x 80 requests solved in well under a second", TestSolverCost);
        Run("Batch: the nearest member per task in request order sends both robots the long way; the batch the short way", TestBatchCutsEmptyDistanceHandChecked);
        Run("Batch: on a grid with a stream of tasks the batch cuts the empty distance per task", TestBatchCutsEmptyDistanceGrid);
        Run("Batch: the same seed gives the same run", TestBatchDeterministic);
        Run("Batch: what is asked for at the very instant of a tick is matched together", TestBatchAtItsTick);
        Run("Batch: with a period the requests wait for the next tick and are matched then; no tick while nothing waits", TestBatchPeriod);
        Run("Batch: requests for several members are served task first; a skill filter forbids a pair", TestBatchMultiAndFilters);
        Run("Batch: an assignment rule scores the pairs (higher = better); minus infinity forbids a pair", TestAssignmentRule);
        Run("Resource first: a freed member takes the nearest waiting request by the request field distance", TestResourceFirst);
        Run("Default: task first unchanged; the request field distance reads 0 when no member is matched", TestDefaults);
        Run("Members count their distance loaded and empty and their empty trips; warm-up and start reset them", TestDistanceCounters);
        Run("Results: a spatial member's distance, distance_loaded, distance_empty, empty_trips and its team's sums; none for an abstract team", TestDistanceResults);
        Run("Team keys: assignment, batchPeriod (physical units converted), assignmentRule; errors that name the team", TestTeamKeys);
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

    // Keeps the members given busy for a long while (a member given no task goes back to the free list at once).
    static void Busy(IReadOnlyList<TaskExecutor> members)
    {
        foreach (var m in members) m.Execute(new TaskSequence(TaskType.Other).Delay(1000));
    }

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

    static string Node(int c, int r) => $"n{c}_{r}";

    // A square grid of two-way tracks, 1.5 m apart.
    static TransportNetwork Grid(int n)
    {
        var net = new TransportNetwork();
        for (int c = 0; c < n; c++) for (int r = 0; r < n; r++) net.AddNode(Node(c, r), 1.5 * c, 0, 1.5 * r);
        for (int c = 0; c < n; c++)
            for (int r = 0; r < n; r++)
            {
                if (c + 1 < n) net.AddTrack(Node(c, r), Node(c + 1, r), 1.5, true, TrackType.TravelPath);
                if (r + 1 < n) net.AddTrack(Node(c, r), Node(c, r + 1), 1.5, true, TrackType.TravelPath);
            }
        return net;
    }

    static TaskExecutor Robot(SimClock clock, string name, string home, TransportNetwork net, double speed = 1)
        => new TaskExecutor(name, clock, ResourceMode.Spatial) { HomeNode = home, TravelModel = new NetworkTravel(net, speed) };

    // A pick-up at `pick` and a delivery at `drop`: empty to the pick-up, load, loaded to the drop, unload.
    static ResourceRequest Move(SimClock clock, string pick, string drop, Action<TaskExecutor> got = null, double handling = 1)
        => new ResourceRequest(null, TaskType.Transport, (q, g) =>
        {
            var item = new Item(clock.GetSimulationTime());
            got?.Invoke(g[0]);
            g[0].Execute(new TaskSequence(TaskType.Transport).Travel(pick).Load(item, () => handling).Travel(drop).Unload(item, () => handling));
        }) { Location = pick };

    static double[,] RandomMatrix(Random rng, int rows, int cols, double forbidden)
    {
        var m = new double[rows, cols];
        for (int i = 0; i < rows; i++)
            for (int j = 0; j < cols; j++)
                m[i, j] = rng.NextDouble() < forbidden ? double.PositiveInfinity : Math.Round(rng.NextDouble() * 20, rng.Next(3) == 0 ? 0 : 3);
        return m;
    }

    // ── the solver ───────────────────────────────────────────────────────

    static void TestNeverWorseThanGreedy()
    {
        var rng = new Random(7);
        int cases = 0, better = 0;
        for (int k = 0; k < 2000; k++)
        {
            int rows = 1 + rng.Next(12), cols = 1 + rng.Next(12);
            var cost = RandomMatrix(rng, rows, cols, k % 3 == 0 ? 0.3 : 0);
            var h = AssignmentCost.Of(cost, HungarianAssignment.Solve(cost));
            var g = AssignmentCost.Of(cost, GreedyAssignment.Instance.Assign(cost));
            cases++;
            if (h.Pairs < g.Pairs || (h.Pairs == g.Pairs && h.Total > g.Total + 1e-9))
            {
                Check(false, $"case {k} ({rows}x{cols}): batch {h.Pairs} pairs {h.Total}, greedy {g.Pairs} pairs {g.Total}");
                return;
            }
            if (h.Pairs > g.Pairs || h.Total < g.Total - 1e-9) better++;
        }
        Check(true, "never worse");
        Check(better > cases / 4, $"strictly better in many cases ({better} of {cases})");
    }

    static IEnumerable<int[]> Injections(int rows, int cols)
    {
        // every assignment of rows to distinct columns or none
        var cur = new int[rows];
        var used = new bool[cols];
        IEnumerable<int[]> Rec(int i)
        {
            if (i == rows) { yield return (int[])cur.Clone(); yield break; }
            cur[i] = -1;
            foreach (var x in Rec(i + 1)) yield return x;
            for (int j = 0; j < cols; j++)
            {
                if (used[j]) continue;
                used[j] = true; cur[i] = j;
                foreach (var x in Rec(i + 1)) yield return x;
                used[j] = false;
            }
        }
        return Rec(0);
    }

    static void TestOptimumAgainstBruteForce()
    {
        var rng = new Random(11);
        for (int k = 0; k < 300; k++)
        {
            int rows = 1 + rng.Next(5), cols = 1 + rng.Next(5);
            var cost = RandomMatrix(rng, rows, cols, 0.25);
            int bestPairs = -1; double bestTotal = 0;
            foreach (var a in Injections(rows, cols))
            {
                bool ok = true;
                for (int i = 0; i < rows; i++) if (a[i] >= 0 && double.IsInfinity(cost[i, a[i]])) ok = false;
                if (!ok) continue;
                var c = AssignmentCost.Of(cost, a);
                if (c.Pairs > bestPairs || (c.Pairs == bestPairs && c.Total < bestTotal)) { bestPairs = c.Pairs; bestTotal = c.Total; }
            }
            var sol = HungarianAssignment.Solve(cost);
            var h = AssignmentCost.Of(cost, sol);
            var distinct = sol.Where(j => j >= 0).ToList();
            if (h.Pairs != bestPairs || Math.Abs(h.Total - bestTotal) > 1e-9 || distinct.Distinct().Count() != distinct.Count
                || Enumerable.Range(0, rows).Any(i => sol[i] >= 0 && double.IsInfinity(cost[i, sol[i]])))
            {
                Check(false, $"case {k} ({rows}x{cols}): {h.Pairs} pairs {h.Total}, optimum {bestPairs} pairs {bestTotal}");
                return;
            }
        }
        Check(true, "optimal on 300 matrices");
        Check(HungarianAssignment.Solve(new double[0, 3]).Length == 0 && HungarianAssignment.Solve(new double[2, 0]).All(j => j == -1), "empty sides");
    }

    static void TestTies()
    {
        var zero = new double[4, 6];
        // eight requests at one place: every pairing has the same total, and the first request gets the nearest member, also when
        // the distances have no exact sums
        var far = new Random(5);
        for (int k = 0; k < 300; k++)
        {
            var d = Enumerable.Range(0, 8).Select(_ => 100 * far.NextDouble()).ToArray();
            var same = new double[8, 8];
            for (int i = 0; i < 8; i++) for (int j = 0; j < 8; j++) same[i, j] = d[j];
            if (d[HungarianAssignment.Solve(same)[0]] == d.Min()) continue;
            Check(false, $"equal totals, case {k}: the first request did not get the nearest member");
            break;
        }
        // a request that costs a lot everywhere ("send nobody if you can") hides no difference between the others
        foreach (double large in new[] { 1e6, 1e9, 1e12 })
        {
            int worse = 0;
            for (int k = 0; k < 300; k++)
            {
                var plain = new double[6, 6]; var heavy = new double[6, 6];
                for (int i = 0; i < 6; i++) for (int j = 0; j < 6; j++) { plain[i, j] = Math.Round(10 * far.NextDouble(), 1); heavy[i, j] = plain[i, j] + (i == 5 ? large : 0); }
                if (AssignmentCost.Of(plain, HungarianAssignment.Solve(heavy)).Total > AssignmentCost.Of(plain, HungarianAssignment.Solve(plain)).Total + 0.05) worse++;
            }
            Check(worse == 0, $"one row at {large}: {worse} of 300 not the best");
        }
        Check(string.Join(",", HungarianAssignment.Solve(zero)) == "0,1,2,3", "all equal: request i gets member i");
        var tall = new double[5, 3];
        var t = HungarianAssignment.Solve(tall);
        Check(t.Count(j => j >= 0) == 3 && t.Where(j => j >= 0).Distinct().Count() == 3, "more requests than members: every member matched once");
        var c = new double[,] { { 1, 1 }, { 1, 1 } };
        Check(string.Join(",", HungarianAssignment.Solve(c)) == string.Join(",", HungarianAssignment.Solve((double[,])c.Clone())), "same input, same answer");
    }

    static void TestSolverCost()
    {
        var rng = new Random(3);
        var cost = RandomMatrix(rng, 80, 80, 0);
        HungarianAssignment.Solve(cost);   // warm up the JIT
        const int runs = 20;
        var sw = Stopwatch.StartNew();
        for (int k = 0; k < runs; k++) HungarianAssignment.Solve(RandomMatrix(rng, 80, 80, 0.1));
        sw.Stop();
        double ms = sw.Elapsed.TotalMilliseconds / runs;
        Console.WriteLine($"  80 x 80: {ms:0.00} ms per solve (mean of {runs}, matrix built included)");
        Check(ms < 1000, $"80 x 80 under a second ({ms:0.0} ms)");
    }

    // ── batch in a run ───────────────────────────────────────────────────

    static void TestBatchCutsEmptyDistanceHandChecked()
    {
        // A - B - C - D, 10 m each. Robots at B and D; requests at C (first) and A, both waiting when the robots get free.
        double Run(AssignmentMode mode, out string who)
        {
            var clock = new SimClock(1);
            var net = Line("A", "B", "C", "D", "E");
            var d = new ResourceDispatcher("Fleet", clock) { Assignment = mode, ResourceOrder = ListQuery.All.OrderBy("distance") };
            var b = Robot(clock, "RB", "B", net);
            var dd = Robot(clock, "RD", "D", net);
            foreach (var r in new[] { b, dd }) { r.Start(); d.Add(r); }
            d.Start();
            var got = new Dictionary<string, string>();
            // both requests are made at once while the dispatcher waits (a batch at a tick); task first serves them in order
            d.BatchPeriod = mode == AssignmentMode.Batch ? 1 : 0;
            d.Request(Move(clock, "C", "E", m => got["C"] = m.Name));
            d.Request(Move(clock, "A", "E", m => got["A"] = m.Name));
            clock.AdvanceClock(100);
            who = $"C:{got.GetValueOrDefault("C")} A:{got.GetValueOrDefault("A")}";
            return b.DistanceEmpty + dd.DistanceEmpty;
        }
        double greedy = Run(AssignmentMode.TaskFirst, out string g), batch = Run(AssignmentMode.Batch, out string bt);
        // greedy: C takes RB (tie 10 / 10, the earlier), then A gets RD (30): 40; batch: RB → A (10), RD → C (10): 20
        Check(g == "C:RB A:RD", $"nearest per task in request order: {g}");
        Near(greedy, 40, "task first: empty distance");
        Check(bt == "C:RD A:RB", $"batch: {bt}");
        Near(batch, 20, "batch: empty distance");
    }

    sealed class FleetRun
    {
        public double Empty, Loaded, Wait;
        public int Tasks, Trips;
        public string PerMember;
    }

    static FleetRun RunGrid(AssignmentMode mode, double period, int seed, int tasks = 300)
    {
        var clock = new SimClock(seed);
        var net = Grid(8);
        var d = new ResourceDispatcher("Fleet", clock) { Assignment = mode, BatchPeriod = period, ResourceOrder = ListQuery.All.OrderBy("distance") };
        var robots = new List<TaskExecutor>();
        for (int i = 0; i < 10; i++) robots.Add(Robot(clock, "R" + i, Node((i * 3) % 8, (i * 5) % 8), net, 1.5));
        foreach (var r in robots) { r.Start(); d.Add(r); }
        d.Start();
        var rng = new Random(seed);
        double t = 0, waits = 0;
        int assigned = 0;
        for (int k = 0; k < tasks; k++)
        {
            t += -Math.Log(1 - rng.NextDouble()) * 1.6;
            string pick = Node(rng.Next(8), rng.Next(8)), drop = Node(rng.Next(8), rng.Next(8));
            double at = t;
            Schedule(clock, at, () =>
            {
                ResourceRequest req = null;
                req = Move(clock, pick, drop, m => { waits += clock.GetSimulationTime() - at; assigned++; }, 2);
                d.Request(req);
            });
        }
        clock.AdvanceClock(t + 2000);
        return new FleetRun
        {
            Empty = robots.Sum(r => r.DistanceEmpty), Loaded = robots.Sum(r => r.DistanceLoaded), Wait = assigned > 0 ? waits / assigned : 0,
            Tasks = robots.Sum(r => r.TasksDone), Trips = robots.Sum(r => r.EmptyTrips),
            PerMember = string.Join(";", robots.Select(r => $"{r.Name}:{r.TasksDone}:{r.DistanceEmpty:R}")),
        };
    }

    static void TestBatchCutsEmptyDistanceGrid()
    {
        var greedy = RunGrid(AssignmentMode.TaskFirst, 0, 5);
        var batch = RunGrid(AssignmentMode.Batch, 2, 5);
        var batch0 = RunGrid(AssignmentMode.Batch, 0, 5);
        Console.WriteLine($"  empty distance per task: nearest per task {greedy.Empty / greedy.Tasks:0.00} m, batch every 2 s {batch.Empty / batch.Tasks:0.00} m, " +
                          $"batch at every dispatch {batch0.Empty / batch0.Tasks:0.00} m; mean wait {greedy.Wait:0.00} / {batch.Wait:0.00} / {batch0.Wait:0.00}");
        Check(greedy.Tasks == 300 && batch.Tasks == 300 && batch0.Tasks == 300, $"every task done ({greedy.Tasks}, {batch.Tasks}, {batch0.Tasks})");
        Near(batch.Loaded, greedy.Loaded, "the loaded distance is the tasks' own", 1e-6);
        Check(batch.Empty < greedy.Empty, $"batch every 2 s cuts the empty distance ({batch.Empty:0.0} < {greedy.Empty:0.0})");
        Check(batch0.Empty <= greedy.Empty + 1e-9, $"batch at every dispatch is no worse ({batch0.Empty:0.0} <= {greedy.Empty:0.0})");
    }

    static void TestBatchDeterministic()
    {
        var a = RunGrid(AssignmentMode.Batch, 2, 9, 150);
        var b = RunGrid(AssignmentMode.Batch, 2, 9, 150);
        Check(a.PerMember == b.PerMember && a.Wait == b.Wait, "same seed: the same tasks and distances per member");
        var c = RunGrid(AssignmentMode.ResourceFirst, 0, 9, 150);
        var e = RunGrid(AssignmentMode.ResourceFirst, 0, 9, 150);
        Check(c.PerMember == e.PerMember, "resource first: the same run too");
    }

    static void TestBatchAtItsTick()
    {
        // asked for one after the other at the instant of a tick: matched together
        {
            var clock = new SimClock(1);
            var d = new ResourceDispatcher("Fleet", clock) { Assignment = AssignmentMode.Batch, BatchPeriod = 2 };
            int batches = 0;
            for (int i = 0; i < 2; i++) { var m = new TaskExecutor("M" + i, clock, ResourceMode.Abstract); d.Add(m); m.Start(); }
            d.Start();
            var asked = new List<ResourceRequest>();
            void Ask() => asked.Add(d.Request(new ResourceRequest(null, TaskType.Transport, (q, g) => g[0].Execute(new TaskSequence(TaskType.Transport).Delay(1)))));
            clock.ScheduleEvent(new At(() => { Ask(); clock.ScheduleEvent(new At(() => { batches = d.Batches; Ask(); }), 0); }), 4);
            clock.AdvanceClock(10);
            Check(batches == 0 && d.Batches == 1 && asked.TrueForAll(q => q.AssignTime == 4), $"one batch at 4 with both: {d.Batches}");
        }
    }

    static void TestBatchPeriod()
    {
        var clock = new SimClock(1);
        var net = Line("A", "B", "C");
        var d = new ResourceDispatcher("Fleet", clock) { Assignment = AssignmentMode.Batch, BatchPeriod = 2 };
        var r1 = Robot(clock, "R1", "A", net);
        var r2 = Robot(clock, "R2", "C", net);
        foreach (var r in new[] { r1, r2 }) { r.Start(); d.Add(r); }
        d.Start();
        var assignedAt = new List<double>();
        Schedule(clock, 0.5, () => d.Request(Move(clock, "C", "B", m => assignedAt.Add(clock.GetSimulationTime()))));
        Schedule(clock, 1.2, () => d.Request(Move(clock, "A", "B", m => assignedAt.Add(clock.GetSimulationTime()))));
        clock.AdvanceClock(1.9);
        Check(assignedAt.Count == 0 && d.Requests.Count == 2, "before the tick both wait");
        clock.AdvanceClock(2);
        Check(assignedAt.Count == 2 && assignedAt.All(x => x == 2), $"matched at the tick t = 2 ({string.Join(", ", assignedAt)})");
        Near(r1.DistanceEmpty + r2.DistanceEmpty, 0, "each robot took the request where it stands");
        Check(d.Batches == 1, $"one batch ({d.Batches})");
        clock.AdvanceClock(500);
        Check(d.Batches == 1 && clock.PendingEventCount == 0, "no ticks while nothing waits (the event list empties)");
        // a request made exactly at a tick time is matched at that time
        Schedule(clock, 504, () => d.Request(Move(clock, "B", "C", m => assignedAt.Add(clock.GetSimulationTime()))));
        clock.AdvanceClock(505);
        Check(assignedAt.Count == 3 && assignedAt[2] == 504, $"made at the tick time 504: matched then ({assignedAt.LastOrDefault()})");
    }

    static void TestBatchMultiAndFilters()
    {
        var clock = new SimClock(1);
        var net = Line("A", "B", "C", "D");
        var d = new ResourceDispatcher("Fleet", clock) { Assignment = AssignmentMode.Batch };
        var a = Robot(clock, "RA", "A", net);
        var b = Robot(clock, "RB", "B", net);
        var c = Robot(clock, "RC", "D", net);
        a.SetProperty("skill", "heavy");
        foreach (var r in new[] { a, b, c }) { r.Start(); d.Add(r); }
        d.Start();
        // a request for two members first: served task first with the two longest idle (RA, RB)
        IReadOnlyList<TaskExecutor> pair = null;
        d.Request(new ResourceRequest(null, TaskType.Process, (q, g) => { pair = g; Busy(g); }, new ResourceRequirement(2)) { Location = "D" });
        Check(pair != null && pair.Count == 2 && pair[0] == a && pair[1] == b, "two members: task first");
        // RC free at D; a heavy request it cannot serve waits, an ordinary one at A is matched with RC though far
        TaskExecutor heavy = null, any = null;
        d.Request(new ResourceRequest(null, TaskType.Process, (q, g) => { heavy = g[0]; Busy(g); },
                                      new ResourceRequirement(1, ListQuery.All.Where("skill", ListOp.Equal, "heavy"))) { Location = "D" });
        d.Request(new ResourceRequest(null, TaskType.Process, (q, g) => { any = g[0]; Busy(g); }) { Location = "A" });
        Check(heavy == null && any == c, $"the skill filter forbids RC for the heavy request; RC serves the other ({any?.Name})");
        Check(d.Requests.Count == 1, "the heavy request waits for RA");
    }

    [ChoiceRule("Avoid RB", Why = "a test: forbid one member and prefer the busiest otherwise")]
    public sealed class AvoidRb : IAssignmentRule
    {
        [RuleParameter("Weight")] public double Weight = 1;
        public double Score(in ChoiceContext context, in RequestView request, in MemberView member)
            => member.Name == "RB" ? double.NegativeInfinity : -Weight * member.Distance;
    }

    static void TestAssignmentRule()
    {
        var clock = new SimClock(1);
        var net = Line("A", "B", "C", "D");
        var d = new ResourceDispatcher("Fleet", clock) { Assignment = AssignmentMode.Batch };
        var a = Robot(clock, "RA", "A", net);
        var b = Robot(clock, "RB", "B", net);
        foreach (var r in new[] { a, b }) { r.Start(); d.Add(r); }
        d.AssignmentRule = new RuleAssignment(new AvoidRb(), d.Name);
        d.Start();
        TaskExecutor got = null;
        d.Request(new ResourceRequest(null, TaskType.Process, (q, g) => { got = g[0]; Busy(g); }) { Location = "B" });
        Check(got == a, $"RB forbidden by the rule: RA comes from A ({got?.Name})");
        TaskExecutor second = null;
        d.Request(new ResourceRequest(null, TaskType.Process, (q, g) => { second = g[0]; Busy(g); }) { Location = "B" });
        Check(second == null && d.Requests.Count == 1, "only RB is free and the rule forbids it: the request waits");
        Check(d.AssignmentRule.Decisions >= 1, $"the rule decided ({d.AssignmentRule.Decisions} batches)");
        // the rule is found by the registry for the assignment site, not for dispatch
        Check(ChoiceRules.Names(RuleSite.Assignment).Contains(nameof(AvoidRb)) && !ChoiceRules.Names(RuleSite.Dispatch).Contains(nameof(AvoidRb)),
              "registered for the assignment site");
    }

    static void TestResourceFirst()
    {
        double Run(AssignmentMode mode, out string first)
        {
            var clock = new SimClock(1);
            var net = Line("A", "B", "C", "D", "E");
            var d = new ResourceDispatcher("Fleet", clock) { Assignment = mode, RequestOrder = mode == AssignmentMode.ResourceFirst ? ListQuery.All.OrderBy("distance") : null };
            var r = Robot(clock, "R", "A", net);
            r.Start(); d.Add(r);
            d.Start();
            string f = null;
            // busy until 1; then the oldest request is at E, a newer one at B
            r.Execute(new TaskSequence(TaskType.Other).Delay(1));
            d.Request(Move(clock, "E", "D", m => f = f ?? "E"));
            d.Request(Move(clock, "B", "C", m => f = f ?? "B"));
            clock.AdvanceClock(300);
            first = f;
            return r.DistanceEmpty;
        }
        Run(AssignmentMode.TaskFirst, out string tf);
        Run(AssignmentMode.ResourceFirst, out string rf);
        Check(tf == "E", $"task first: the oldest request first ({tf})");
        Check(rf == "B", $"resource first with request order |distance: the nearest request first ({rf})");
    }

    static void TestDefaults()
    {
        var clock = new SimClock(1);
        var d = new ResourceDispatcher("Fleet", clock);
        Check(d.Assignment == AssignmentMode.TaskFirst && d.BatchPeriod == 0 && d.AssignmentRule == null, "a new team chooses task first");
        var tc = new ResourceTeamConfig { Id = "T" };
        Check(tc.Assignment == AssignmentMode.TaskFirst && tc.BatchPeriod == 0 && tc.AssignmentRule == "", "the team config's defaults");
        var a = RunGrid(AssignmentMode.TaskFirst, 0, 4, 120);
        Check(a.Tasks == 120, "task first serves every request");
        var r = new ResourceRequest(null, TaskType.Transport, (q, g) => { }) { Location = "A" };
        Near(r.GetListNumber("distance"), 0, "no member matched: distance 0");
    }

    static void TestDistanceCounters()
    {
        var clock = new SimClock(1);
        var net = Line("A", "B", "C");
        var d = new ResourceDispatcher("Fleet", clock);
        var agv = Robot(clock, "AGV", "C", net);
        agv.Start(); d.Add(agv);
        d.Start();
        d.Request(Move(clock, "A", "B"));
        clock.AdvanceClock(100);
        // C → A empty 20, A → B loaded 10
        Near(agv.DistanceEmpty, 20, "empty");
        Near(agv.DistanceLoaded, 10, "loaded");
        Near(agv.DistanceTravelled, 30, "in all");
        Check(agv.EmptyTrips == 1, $"one empty trip ({agv.EmptyTrips})");
        // a task at the robot's own place: no empty trip
        d.Request(Move(clock, "B", "C"));
        clock.AdvanceClock(200);
        Check(agv.EmptyTrips == 1, "already there: no empty trip");
        Near(agv.DistanceLoaded, 20, "loaded B → C added");
        agv.ResetStatistics();
        Check(agv.DistanceTravelled == 0 && agv.EmptyTrips == 0, "the warm-up forgets them");
        // walking back home counts as empty
        agv.ReturnHome = true;
        agv.HomeNode = "A";
        d.Request(Move(clock, "C", "B"));
        clock.AdvanceClock(400);
        Near(agv.DistanceEmpty, 10, "the walk back home (B → A) is empty distance");
        Check(agv.EmptyTrips == 1, "and one empty trip");
        agv.Start();
        Check(agv.DistanceTravelled == 0 && agv.EmptyTrips == 0, "start resets them");
    }

    static void TestDistanceResults()
    {
        var clock = new SimClock(3);
        var model = new SimuLean.Headless.HeadlessModelFactory(clock, enableLogging: false);
        model.BuildModel(SimuLean.Testing.ReferenceModels.ResourceWalkMatrix());
        model.StartModel();
        clock.AdvanceClock(400);
        var r = SimuLean.Results.RunResults.Capture(model, "resource_walk_matrix");
        var members = r.Objects.Where(o => o.Scope == SimuLean.Results.ResultScope.Resource).ToList();
        var team = r.Find(SimuLean.Results.ResultScope.Team, "ops");
        Check(members.Count == 2 && team != null, "two members and their team");
        double sumEmpty = 0, sumLoaded = 0, sumTrips = 0;
        foreach (var m in members)
        {
            var ex = model.Executors.First(x => x.Name == m.Name);
            Near(m[SimuLean.Results.ResultMetrics.DistanceEmpty], ex.DistanceEmpty, m.Name + " distance_empty = its counter");
            Near(m[SimuLean.Results.ResultMetrics.DistanceLoaded], ex.DistanceLoaded, m.Name + " distance_loaded = its counter");
            Near(m[SimuLean.Results.ResultMetrics.Distance], ex.DistanceEmpty + ex.DistanceLoaded, m.Name + " distance = loaded + empty");
            Near(m[SimuLean.Results.ResultMetrics.EmptyTrips], ex.EmptyTrips, m.Name + " empty_trips");
            sumEmpty += ex.DistanceEmpty; sumLoaded += ex.DistanceLoaded; sumTrips += ex.EmptyTrips;
        }
        Check(sumLoaded > 0 && sumEmpty > 0, $"the walking operators moved ({sumLoaded:0.0} loaded, {sumEmpty:0.0} empty)");
        Near(team[SimuLean.Results.ResultMetrics.DistanceEmpty], sumEmpty, "team distance_empty = the members' sum", 1e-6);
        Near(team[SimuLean.Results.ResultMetrics.DistanceLoaded], sumLoaded, "team distance_loaded = the members' sum", 1e-6);
        Near(team[SimuLean.Results.ResultMetrics.EmptyTrips], sumTrips, "team empty_trips = the members' sum");
        Check(SimuLean.Results.TeamMetrics.TryRead(model.Teams["ops"], SimuLean.Results.ResultMetrics.DistanceEmpty, clock.GetSimulationTime(), out _),
              "team('ops', 'distance_empty') reads it");
        // an abstract team has none
        var abs = new ResourceDispatcher("Abs", clock);
        var op = new TaskExecutor("Op", clock);
        op.Start(); abs.Add(op);
        Check(!SimuLean.Results.TeamMetrics.TryRead(abs, SimuLean.Results.ResultMetrics.DistanceEmpty, 0, out _), "an abstract team: no distance");
        Check(!SimuLean.Testing.ReferenceModelRunner.InBaseline(SimuLean.Results.ResultScope.Resource, SimuLean.Results.ResultMetrics.DistanceEmpty)
              && !SimuLean.Testing.ReferenceModelRunner.InBaseline(SimuLean.Results.ResultScope.Team, SimuLean.Results.ResultMetrics.Distance)
              && SimuLean.Testing.ReferenceModelRunner.InBaseline(SimuLean.Results.ResultScope.Element, SimuLean.Results.ResultMetrics.Distance),
              "left out of the resource and team baselines; a milk run's own distance kept");
    }

    static void TestTeamKeys()
    {
        var space = new ModelSpace { Network = Line("A", "B", "C") };
        ResourceDispatcher Build(ResourceTeamConfig tc, double secondsPerUnit = 1)
        {
            var clock = new SimClock(1);
            clock.Context.Calendar = SimCalendar.Undated(secondsPerUnit);
            return ResourceBuild.BuildTeam(tc, clock, new List<TaskExecutor>(), space);
        }
        ResourceTeamConfig Team(Action<ResourceTeamConfig> set)
        {
            var tc = new ResourceTeamConfig { Id = "Fleet", Travel = TravelKind.Network, HomeNode = "A" };
            tc.Members.Add(new ResourceMemberConfig());
            set(tc);
            return tc;
        }
        var d = Build(Team(t => { t.Set("assignment", "Batch"); t.Set("batchPeriod", 2.5); }));
        Check(d.Assignment == AssignmentMode.Batch && d.BatchPeriod == 2.5, "assignment and batchPeriod by their paths");
        d = Build(Team(t => { t.Assignment = AssignmentMode.Batch; t.BatchPeriod = 120; t.Units = ResourceUnits.Physical; }), 60);
        Near(d.BatchPeriod, 2, "physical units: 120 s with 60 s per time unit = 2");
        d = Build(Team(t => { t.Assignment = AssignmentMode.TaskFirst; t.BatchPeriod = 5; }));
        Check(d.BatchPeriod == 0, "a period without a batch is not used");
        d = Build(Team(t => { t.Assignment = AssignmentMode.Batch; t.AssignmentRule = nameof(AvoidRb); t.Rule = new List<PropertySettings> { PropertySettings.Number("Weight", 3) }; }));
        Check(d.AssignmentRule != null && ((AvoidRb)d.AssignmentRule.Rule).Weight == 3, "the assignment rule and its parameter from the rule records");
        d = Build(Team(t => { t.Assignment = AssignmentMode.ResourceFirst; t.RequestOrder = "|distance"; }));
        Check(d.Assignment == AssignmentMode.ResourceFirst && d.RequestOrder != null, "resource first may order the requests by distance");

        string Error(Action<ResourceTeamConfig> set)
        {
            try { Build(Team(set)); return null; }
            catch (Exception e) { return e.Message; }
        }
        string err = Error(t => t.RequestOrder = "|distance");
        Check(err != null && err.Contains("Fleet") && err.Contains("ResourceFirst"), $"task first + request order by distance fails: {err}");
        err = Error(t => { t.Assignment = AssignmentMode.Batch; t.RequestOrder = "|distance"; });
        Check(err != null && err.Contains("ResourceFirst"), "batch + request order by distance fails");
        err = Error(t => { t.Assignment = AssignmentMode.Batch; t.BatchPeriod = -1; });
        Check(err != null && err.Contains("batchPeriod"), $"a negative period fails: {err}");
        d = Build(Team(t => { t.AssignmentRule = nameof(AvoidRb); t.Rule = new List<PropertySettings> { PropertySettings.Number("Weight", 3) }; }));
        Check(d.AssignmentRule == null && d.Assignment == AssignmentMode.TaskFirst,
              "an assignment rule and its records kept while the team runs task first (a study comparing the modes) are not used");
        err = Error(t => { t.Assignment = AssignmentMode.Batch; t.AssignmentRule = "AvoidRbb"; });
        Check(err != null && err.Contains("AvoidRb"), $"an unknown rule fails with a suggestion: {err}");
        err = Error(t => { t.Assignment = AssignmentMode.Batch; t.Set("assignment", "Bach"); });
        Check(err != null, "an unknown assignment option fails");

        // the catalog: assignment is a choice of its options, batchPeriod a number, assignmentRule a choice of the assignment rules
        var schema = SimuLean.Optimization.ParameterSchema.Of(typeof(ResourceTeamConfig));
        Check(SimuLean.Optimization.ParameterSchema.Undecided(typeof(ResourceTeamConfig)).Count == 0, "no team key undecided");
        Check(schema.Find("assignmentRule") != null && schema.Find("assignment") != null, "the new keys are in the catalog");
    }
}
