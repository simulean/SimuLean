// Standalone tests of a team's planner (ResourceDispatcher.Planning): the messages and the check of a plan, expected values
// that draw nothing, when a busy member will be free, a planner on the batch (the same run as the batch when it decides the
// same), work kept for a busy member, work left out too long, invalid plans, the identity of work that asks again, and the
// planners written in C#.
// Run: dotnet run  (from StandaloneTests/planningtests)
using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean;
using SimuLean.Collections;
using SimuLean.Expressions;
using SimuLean.Headless;
using SimuLean.Planning;
using SimuLean.Resources;
using SimuLean.Results;
using SimuLean.Rules;
using SimuLean.Serialization;
using SimuLean.Stochastics.Distributions;
using SimuLean.Stochastics.Streams;
using SimuLean.Transport;

// A planner given as a function, for one test (not found by the registry: no public constructor without arguments is offered).
sealed class Ask : IFleetPlanner
{
    private readonly Func<FleetSnapshot, FleetPlan> plan;
    public readonly List<FleetSnapshot> Seen = new List<FleetSnapshot>();
    public readonly List<PlannerRun> Runs = new List<PlannerRun>();
    public Ask(Func<FleetSnapshot, FleetPlan> plan) { this.plan = plan; }
    public void StartRun(PlannerRun run) => Runs.Add(run);
    public FleetPlan Plan(FleetSnapshot s) { Seen.Add(s); return plan(s); }
}

public sealed class NearestForTest : IFleetPlanner
{
    [RuleParameter(Min = 0, Max = 10)] public double Weight = 2;
    [RuleParameter] public int Depth = 1;
    public void StartRun(PlannerRun run) { }
    public FleetPlan Plan(FleetSnapshot s) => FleetPlan.None;
}

public sealed class KeepsStaticState : IFleetPlanner
{
    public static int Calls;
    public void StartRun(PlannerRun run) { }
    public FleetPlan Plan(FleetSnapshot s) { Calls++; return FleetPlan.None; }
}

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

    static int Main(string[] args)
    {
        if (args.Length > 1 && args[0] == "--planner") return BePlanner(args.Skip(1).ToArray());
        if (args.Length > 1 && args[0] == "--only") only = args[1];
        Run("Messages: a snapshot and a plan survive JSON; unknown is null; what is not understood is refused", TestJson);
        Run("Check: every kind of invalid plan is named", TestCheck);
        Run("Expected values: each distribution's mean is that of its draws; reading it draws nothing", TestMeans);
        Run("Expected values: an expression counts when it has no random function", TestExpressions);
        Run("Travel times: every model's expected time is the time it plans, empty and loaded", TestTravelTimes);
        Run("Busy members: with fixed times, when and where they get free is what then happens (moves and stations)", TestFreeAtExact);
        Run("Busy members: a random time under way is told by its mean, never by the time drawn", TestNoClairvoyance);
        Run("Optimal assignment as a planner: the same run as the batch, seed by seed", TestSameAsBatch);
        Run("Optimal assignment through JSON: the same run too (the messages hold what it needs)", TestSameThroughJson);
        Run("A planner that only looks changes nothing: random times, stations, storage with places kept, preemption", TestLookingChangesNothing);
        Run("A task kept for a busy member about to finish (by hand): picked up at 10 instead of 31", TestKeptForBusyMember);
        Run("Longest wait: work left out is given by the batch at the first tick after it, counted; then nothing ticks for ever", TestLongestWait);
        Run("Without a period: asked at every change, once for all that happens at that time; work left out is given on time", TestAtEveryChange);
        Run("Work no free member may do leaves no tick behind: the event list empties", TestNoEndlessTicks);
        Run("Asked once for the same: a planner that leaves everything is asked again only when something changed", TestAskedOnce);
        Run("An invalid plan, or a planner that fails, stops the run naming time, team and planner, with its snapshot", TestInvalidPlanStops);
        Run("No plan: that tick is the batch's own; counted", TestNoPlan);
        Run("Identity: a move whose vehicle is taken, and a job that gives its wait up, keep their id and their waiting time", TestIdentity);
        Run("Closed: done, cancelled, and given outside the plan are told once", TestClosed);
        Run("Requests for several members and preempting ones go as in a batch; a preempting one left out does not take a free member", TestMultiAndPreempting);
        Run("Longest wait: a due time a rounding above a tick does not repeat that tick for ever", TestLongestWaitRounding);
        Run("Work given before the planner was ever asked is counted as given outside the plan, and has its id", TestOutsideBeforeAsked);
        Run("A busy member that stops makes the planner think again: work kept for it goes to the free one", TestStoppedMemberAsksAgain);
        Run("A crew that sets a station up is not told the station's process time", TestSetupCrewTime);
        Run("Identity: a storage move and a stacker cycle whose crane is taken; a job whose station stops as it asks again", TestIdentityElsewhere);
        Run("Members of one name keep their ids whoever is free", TestSameNames);
        Run("Another program: an answer as long as a buffer is read when it comes", TestAnswerOfAFullBuffer);
        Run("Another program: it gives the run it gives in this one, seed by seed; a full error stream does not block it", TestOtherProgramSameRun);
        Run("Another program: what it does wrong stops the run naming it, in time, and leaves no process", TestOtherProgramFails);
        Run("Another program: one process per run, shared by its teams, used again by the next and never more than allowed", TestProcessesShared);
        Run("Another program: unused, forgotten or edited, its process ends", TestProcessesEnd);
        Run("Another program: its arguments arrive as given; only a full path is started", TestProgramArguments);
        Run("Another program: its parameters by their defaults and as given", TestOtherProgramParameters);
        Run("Programs of this machine: registered, found by a model's name, tried and removed", TestMachinePrograms);
        Run("Python: the batch written in it gives the batch's run; what a script prints does not break the exchange; its errors are told", TestPython);
        AheadTests();
        TimerTests();
        PlanTimeTests();
        DueTests();
        TrafficTests();
        WayTests();
        Run("Runs: the start of a run is told with a seed of its own; restarted, it gives the same run", TestRuns);
        Run("Settings that do not go together are refused: no batch, a period below 0, an assignment rule, no finite longest wait", TestRefused);
        Run("Classes: members with the same speeds share one; stopped members are told so", TestClassesAndStopped);
        Run("A team's settings: a planner chosen in the model gives the run it gives set by hand, through JSON too", TestConfiguredPlanner);
        Run("A team's settings: what a planner needs and does not go with is said by name; without a batch it is kept and not used", TestConfiguredWrongly);
        Run("The catalog: a planner's name takes any text, a class's parameters are listed; a study compares it with none", TestPlannerAsFactor);
        Run("A run's results: the plans and what was given outside them; which planner it was and its cost beside them, kept in every format", TestPlannerInResults);
        Run("A diagnosis says which waiting work a planner holds", TestHeldByPlanner);
        Run("The last plan is told by member: what each does next, cut with how many more, without what is over", TestLastPlanTold);
        Run("The last plan has under way what its own member has, not what the team gave to another", TestPlanToldWhenTheTeamGivesWork);
        Run("The last plan takes effect when it is the one awaited; an answer of no plan is told as such", TestPlanToldWhileTheNextIsAwaited);
        Run("The last plan is told without the announced work that was withdrawn", TestPlanToldWithoutWhatWasWithdrawn);
        Run("A request kept by the planner says so; when its destination opens is told apart; reading it changes no run", TestWhyARequestWaits);
        Run("An optimiser stops when a planner fails: it does not take the candidate for a bad one", TestSearchStops);
        Run("C# planners: found by name, parameters set and checked, contract problems named", TestRegistry);
        Console.WriteLine($"\n{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    static string only;   // --only <text>: the tests whose name has it, while working on them

    static void Run(string name, Action test)
    {
        if (only != null && name.IndexOf(only, StringComparison.OrdinalIgnoreCase) < 0) return;
        Console.WriteLine("- " + name);
        try { test(); }
        catch (Exception ex) { failed++; Console.WriteLine("  EXCEPTION: " + ex); }
    }

    static T Fails<T>(Action a, string what) where T : Exception
    {
        try { a(); }
        catch (T e) { passed++; return e; }
        catch (Exception e) { Check(false, $"{what}: {e.GetType().Name} instead of {typeof(T).Name}: {e.Message}"); return null; }
        Check(false, what + ": not refused");
        return null;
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

    static string Node(int c, int r) => $"n{c}_{r}";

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

    sealed class Times : IWorkEstimate
    {
        public string EndPlace { get; set; }
        public double? Load { get; set; }
        public double? Travel => null;
        public double? Unload { get; set; }
        public double Work { get; set; } = double.NaN;
    }

    // A pick-up at `pick` and a delivery at `drop`, its handling times told.
    static ResourceRequest Move(SimClock clock, string pick, string drop, Action<TaskExecutor> got = null, double handling = 1)
        => new ResourceRequest(null, TaskType.Transport, (q, g) =>
        {
            var item = new Item(clock.GetSimulationTime());
            got?.Invoke(g[0]);
            g[0].Execute(new TaskSequence(TaskType.Transport).Travel(pick).Load(item, () => handling).Expecting(handling)
                         .Travel(drop).Unload(item, () => handling).Expecting(handling));
        }) { Location = pick, Estimate = new Times { EndPlace = drop, Load = handling, Unload = handling } };

    static ResourceDispatcher Team(SimClock clock, IFleetPlanner planner, double period, double longestWait, params TaskExecutor[] members)
    {
        var d = new ResourceDispatcher("Fleet", clock) { Assignment = AssignmentMode.Batch, BatchPeriod = period };
        if (planner != null) d.Planning = new FleetPlanning(planner, null, longestWait);
        foreach (var r in members) { r.Start(); d.Add(r); }
        d.Start();
        return d;
    }

    // ── a configured shop: sources → stores carried by AMRs on a network → stations with operators → a sink ──

    static ElementConfig El(string id, string type) => new ElementConfig(id, type, id);
    static void Connect(SimulationConfig c, string a, string b) => c.Connections.Add(new ConnectionConfig(a, b, "General"));

    static ElementConfig Store(SimulationConfig c, string id, string node)
    {
        var e = El(id, "Queue");
        e.Set("capacity", 1000);
        e.Set("location", node);
        c.Elements.Add(e);
        return e;
    }

    static SimulationConfig Shop(int seed, bool random, double horizon = 4000)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = seed, MaxSimulationTime = horizon };
        c.Network = new NetworkConfig();
        for (int i = 0; i < 6; i++) c.Network.Nodes.Add(NetworkNodeConfig.Of("p" + i, 8 * i, 0, i % 2 == 0 ? 0 : 6));
        for (int i = 0; i < 5; i++) c.Network.Tracks.Add(NetworkTrackConfig.Of("p" + i, "p" + (i + 1), -1, true, TrackType.TravelPath));
        void Source(string id, string node, double gap, double start)
        {
            var table = new Dictionary<string, List<string>> { ["Time"] = new List<string>(), ["Name"] = new List<string>(), ["Q"] = new List<string>() };
            var rng = new Random(seed * 31 + id.GetHashCode(StringComparison.Ordinal) % 1);
            for (double t = start; t < horizon - 600; t += random ? gap * (0.2 + 1.6 * rng.NextDouble()) : gap)
            {
                table["Time"].Add(t.ToString("R", System.Globalization.CultureInfo.InvariantCulture)); table["Name"].Add("Part"); table["Q"].Add("1");
            }
            var e = El(id, "Source");
            e.Set("mode", "Schedule");
            e.Set("arrivalsTable", table);
            c.Elements.Add(e);
        }
        Source("inA", "p0", 47, 3); Source("inB", "p3", 61, 5.5);
        void Carry(ElementConfig e)
        {
            e.Set("transportBy.team", "amr");
            e.Set("transportBy.loadTime", random ? "Triangular~1~3~8" : "Constant~3");
            e.Set("transportBy.unloadTime", random ? "Exponential~0.25" : "Constant~4");
        }
        Carry(Store(c, "rackA", "p0")); Carry(Store(c, "rackB", "p3"));
        Store(c, "bufA", "p2"); Store(c, "bufB", "p5"); Carry(Store(c, "out", "p4")); Store(c, "ship", "p1");
        foreach (string k in new[] { "A", "B" })
        {
            var s = El("st" + k, "MultiServer");
            s.Set("capacity", 1);
            s.Set("location", k == "A" ? "p2" : "p5");
            s.Set("delayStrategy", random ? (k == "A" ? "Uniform~10~30" : "Normal~20~3") : "Constant~20");
            s.Set("processBy.team", "ops");
            c.Elements.Add(s);
        }
        c.Elements.Add(El("sink", "Sink"));
        Connect(c, "inA", "rackA"); Connect(c, "inB", "rackB"); Connect(c, "rackA", "bufA"); Connect(c, "rackB", "bufB");
        Connect(c, "bufA", "stA"); Connect(c, "bufB", "stB"); Connect(c, "stA", "out"); Connect(c, "stB", "out");
        Connect(c, "out", "ship"); Connect(c, "ship", "sink");
        ResourceTeamConfig Members(string id, int n, double speed)
        {
            var t = new ResourceTeamConfig { Id = id, Name = id, Travel = TravelKind.Network, Speed = speed, Assignment = AssignmentMode.Batch, BatchPeriod = 2 };
            for (int i = 1; i <= n; i++) t.Members.Add(new ResourceMemberConfig { Name = id + i, HomeNode = "p" + (i % 6) });
            return t;
        }
        c.ResourceTeams.Add(Members("amr", 3, 1.2));
        c.ResourceTeams.Add(Members("ops", 2, 1));
        return c;
    }

    static HeadlessModelFactory Build(SimulationConfig c, out SimClock clock, Action<HeadlessModelFactory> before = null)
    {
        clock = new SimClock(c.Seed);
        var f = new HeadlessModelFactory(clock, enableLogging: false);
        f.BuildModel(c);
        before?.Invoke(f);
        f.StartModel();
        return f;
    }

    static string Results(SimulationConfig c, Func<IFleetPlanner> planner, double longestWait = 1e6, string team = null, Action<HeadlessModelFactory> built = null)
    {
        var f = Build(c, out var clock, g =>
        {
            built?.Invoke(g);
            if (planner != null) foreach (var d in g.Teams.Values) if (team == null || d.Name == team) d.Planning = new FleetPlanning(planner(), null, longestWait);
        });
        clock.AdvanceClock(c.MaxSimulationTime);
        var r = RunResults.Capture(f, "shop");
        var sb = new System.Text.StringBuilder();
        foreach (var o in r.Objects)
            foreach (var m in o.Metrics)
                if (!ResultMetrics.Planning.Contains(m.Key))   // a planner's own counts, which a team without one does not have
                    sb.Append(o.Scope).Append('|').Append(o.Id).Append('|').Append(m.Key).Append('=').Append(m.Value.ToString("R")).Append('\n');
        return sb.ToString();
    }

    static string FirstDifference(string a, string b)
    {
        var x = a.Split('\n'); var y = b.Split('\n');
        for (int i = 0; i < Math.Min(x.Length, y.Length); i++) if (x[i] != y[i]) return $"{x[i]} / {y[i]}";
        return x.Length == y.Length ? "none" : "length";
    }

    static void Same(string a, string b, string what) => Check(a == b && a.Length > 500, $"{what}: first difference {FirstDifference(a, b)}");

    // ── messages ─────────────────────────────────────────────────────────

    static FleetSnapshot Sample()
    {
        var s = new FleetSnapshot { Number = 7, Now = 12.5, Period = 2, Last = new FleetPlan { Objective = 3 }.Give("V1", "T1", "T3") };
        s.Members.Add(new PlanMember { Id = "V1", Class = "C1", State = PlanMemberState.Free, FreeAt = 12.5, FreePlace = "A" });
        s.Members.Add(new PlanMember { Id = "V2", Class = "C1", State = PlanMemberState.Busy, FreeAt = 20, FreePlace = "C", InHand = { "T0" } });
        s.Members.Add(new PlanMember { Id = "V3", Class = "C1", State = PlanMemberState.Stopped });
        s.Tasks.Add(new PlanTask { Id = "T1", Kind = "Transport", Pickup = "A", Drop = "B", From = "rack", To = "buf", AskedAt = 3, Priority = 2, Eligible = { "V1", "V2" }, Load = 4, Unload = double.NaN });
        s.Tasks.Add(new PlanTask { Id = "T2", Kind = "Process", Pickup = "C", Drop = "C", AskedAt = 4, Priority = 1, Eligible = { "V2" }, Work = 9 });
        s.Closed.Add(new ClosedTask { Id = "T9", How = "done", OutsidePlan = true });
        double At(string a, string b, bool loaded) => (a == "A" && b == "C") ? double.PositiveInfinity : Math.Abs(a[0] - b[0]) * (loaded ? 2 : 1);
        s.Classes.Add(new PlanClass("C1", (a, b) => 10 * At(a, b, false), At) { Load = 1, Unload = 1.5 });
        return s;
    }

    static void TestJson()
    {
        string json = PlanJson.Write(Sample());
        var s = PlanJson.ReadSnapshot(json);
        Check(PlanJson.Write(s) == json, "written, read and written again: the same text");
        Check(s.Number == 7 && s.Now == 12.5 && s.Period == 2 && s.Last.TasksOf("V1").Count == 2 && s.Last.Objective == 3, "header and last plan");
        Check(double.IsNaN(s.Member("V3").FreeAt) && s.Member("V3").FreePlace == null && s.Member("V3").State == PlanMemberState.Stopped, "a stopped member: unknown, not 0");
        Check(json.Contains("\"freeAt\":null") && !json.Contains("NaN") && !json.Contains("Infinity"), "unknown is null in the text");
        Check(s.Task("T1").Load == 4 && double.IsNaN(s.Task("T1").Unload.Value) && s.Task("T1").Travel == null, "own times: known, unknown, the class's");
        var c = s.ClassOf(s.Member("V1"));
        Near(c.EmptyTime("B", "C"), 1, "empty time"); Near(c.LoadedTime("B", "C"), 2, "loaded time"); Near(c.Distance("B", "C"), 10, "distance");
        Near(c.EmptyTime("A", null), 0, "nowhere in particular is no way");
        Check(double.IsNaN(c.EmptyTime("A", "C")), "a place that cannot be reached has no time");
        Near(s.DurationOf(s.Member("V2"), s.Task("T2")), 9, "work takes its own time");
        Check(double.IsNaN(s.DurationOf(s.Member("V1"), s.Task("T1"))), "an unknown part makes the whole unknown");
        Check(s.Closed.Single().Id == "T9" && s.Closed.Single().OutsidePlan, "closed");

        var plan = new FleetPlan { Status = PlanStatus.Optimal, Objective = 65, Bound = 65, AskAgainAt = 80 }.Give("V1", "T1").Give("V2");
        plan.LeftOut.Add("T2");
        var p = PlanJson.ReadPlan(PlanJson.Write(plan, 7), 7);
        Check(p.Status == PlanStatus.Optimal && p.Objective == 65 && p.TasksOf("V1").Single() == "T1" && p.Members.Count == 2 && p.LeftOut.Single() == "T2" && p.AskAgainAt == 80, "plan");
        Check(PlanJson.ReadPlan("{\"type\":\"answer\",\"seq\":1,\"status\":\"NoPlan\"}", 1).Status == PlanStatus.NoPlan, "no plan needs nothing else");
        void Bad(string text, string part)
        {
            var e = Fails<FormatException>(() => PlanJson.ReadPlan(text, 1), text);
            if (e != null) Check(e.Message.Contains(part), $"{text}: '{e.Message}' names '{part}'");
        }
        Bad("hello", "not JSON");
        Bad("[1]", "object");
        Bad("{\"type\":\"plan\",\"seq\":1}", "answer");
        Bad("{\"type\":\"answer\",\"seq\":2,\"plan\":{}}", "snapshot 2");
        Bad("{\"type\":\"answer\",\"seq\":1,\"status\":\"Great\"}", "Great");
        Bad("{\"type\":\"answer\",\"seq\":1,\"plan\":[\"T1\"]}", "object");
        Bad("{\"type\":\"answer\",\"seq\":1,\"plan\":{\"V1\":\"T1\"}}", "V1");
        Bad("{\"type\":\"answer\",\"seq\":1,\"plan\":{\"V1\":[{\"task\":\"T1\",\"route\":[]}]}}", "this version");
        Bad("{\"type\":\"answer\",\"seq\":1,\"plan\":{\"V1\":[{\"waitUntil\":4}]}}", "'task'");
        Bad("{\"type\":\"answer\",\"seq\":1,\"status\":2}", "status '2'");
        Bad("{\"type\":\"answer\",\"seq\":1,\"plans\":{\"V1\":[\"T1\"]}}", "'plans'");
        Bad("{\"type\":\"answer\",\"seq\":1,\"plan\":{\"V1\":[\"T1\"],\"V1\":[]}}", "'V1' is said twice");
        Bad("{\"type\":\"answer\",\"seq\":1,\"plan\":{},\"leftOut\":\"T1\"}", "'leftOut' must be a list");
        Bad("{\"type\":\"answer\",\"seq\":1,\"plan\":{},\"objective\":\"best\"}", "'objective' must be a number");
        Bad("{\"type\":\"answer\",\"seq\":1,\"plan\":{},\"askAgainAt\":true}", "'askAgainAt' must be a number");
        Bad("{\"type\":\"answer\",\"seq\":\"one\"}", "'seq' must be a whole number");
        foreach (string cut in new[] { "{", "{\"type\":", "{\"type\":\"answer\",", "{\"type\":\"answer\",\"plan\":{\"V1\":[" }) Bad(cut, "in one line");
        foreach (var (hello, part) in new[] { ("\"reads\":\"rounds\"", "'reads' must be a list"), ("\"read\":[]", "'read'"), ("\"parameters\":{}", "'parameters' must be a list"), ("\"version\":\"0\"", "'version' must be a whole number") })
        {
            var e = Fails<FormatException>(() => PlanJson.ReadHello("{\"type\":\"hello\"," + hello + "}"), hello);
            if (e != null) Check(e.Message.Contains(part), $"{hello}: '{e.Message}' names '{part}'");
        }
        Bad("{\"type\":\"answer\",\"seq\":1,\"plan\":{\"V1\":[{\"task\":\"T1\",\"waitUntil\":\"soon\"}]}}", "waitUntil");
    }

    static void TestCheck()
    {
        void Bad(FleetPlan plan, string part)
        {
            string problem = PlanCheck.Problem(Sample(), plan);
            Check(problem != null && problem.Contains(part), $"'{problem}' names '{part}'");
        }
        Check(PlanCheck.Problem(Sample(), new FleetPlan().Give("V2", "T2", "T1").Give("V1")) == null, "a valid plan");
        Check(PlanCheck.Problem(Sample(), new FleetPlan()) == null, "an empty plan is valid: everything left for later");
        Check(PlanCheck.Problem(Sample(), FleetPlan.None) == null, "no plan is an answer");
        Bad(null, "no answer");
        Bad(new FleetPlan().Give("V7", "T1"), "V7");
        Bad(new FleetPlan().Give("V1", "T8"), "T8");
        Bad(new FleetPlan().Give("V1", "T1", "T1"), "twice");
        Bad(new FleetPlan().Give("V1", "T1").Give("V2", "T1"), "both 'V1' and 'V2'");
        Bad(new FleetPlan().Give("V1", "T2"), "may not do");
        var both = new FleetPlan().Give("V1", "T1"); both.LeftOut.Add("T1");
        Bad(both, "both leaves out");
        var unknown = new FleetPlan(); unknown.LeftOut.Add("T8");
        Bad(unknown, "T8");
    }

    // ── expected values ──────────────────────────────────────────────────

    // Counts what is drawn from it.
    sealed class Counting : IRandomEngine
    {
        private readonly DefaultRandomEngine inner;
        public int Draws;
        public Counting(int seed) { inner = new DefaultRandomEngine(seed); }
        public double NextDouble() { Draws++; return inner.NextDouble(); }
        public int NextInt(int minValue, int maxValue) { Draws++; return inner.NextInt(minValue, maxValue); }
        public void SetSeed(int seed) => inner.SetSeed(seed);
        public double NextStandardNormal() { Draws++; return inner.NextStandardNormal(); }
    }

    static void TestMeans()
    {
        var known = new IRandomSampler[]
        {
            new UniformDistribution(2, 6), new ExponentialDistribution(0.25), new NormalDistribution(10, 2), new TriangularDistribution(1, 3, 8),
            new LogNormalDistribution(1, 0.5), new GammaDistribution(2, 3), new BetaDistribution(2, 5), new WeibullDistribution(1.7, 4),
            new WeibullDistribution(0.8, 4), new ChiSquareDistribution(5), new FDistribution(5, 20), new StudentTDistribution(12),
            new PoissonDistribution(4), new BinomialDistribution(10, 0.3), new IntegerUniformDistribution(1, 6),
        };
        foreach (var d in known)
        {
            var engine = new Counting(11);
            ((IRandomStreamUser)d).SetRandomEngine(engine);
            double mean = ((IExpectedValue)d).Mean, told = Samplers.Expected(d, null, null);
            Check(engine.Draws == 0, $"{d.GetType().Name}: its mean draws nothing");
            Near(told, Math.Max(0, mean), d.GetType().Name + " told as a time");
            const int n = 40000;
            double sum = 0, sq = 0;
            for (int i = 0; i < n; i++) { double v = d.NextValue(); sum += v; sq += v * v; }
            double avg = sum / n, error = Math.Sqrt(Math.Max(0, sq / n - avg * avg) / n);
            Check(Math.Abs(avg - mean) < 5 * error, $"{d.GetType().Name}: mean {mean:0.###}, its draws {avg:0.###} ± {error:0.###}");
        }
        Near(Samplers.Expected(new ConstantRandomProcess(7), null, null), 7, "a constant");
        Near(Samplers.Expected(null, null, null), 0, "no sampler is no time");
        Check(double.IsNaN(Samplers.Expected(new FDistribution(5, 2), null, null)), "a distribution without a mean: unknown");
        Check(double.IsNaN(Samplers.Expected(new Silent(), null, null)), "a sampler that does not tell: unknown");
    }

    sealed class Silent : IRandomSampler { public double NextValue() => 1; }

    static void TestExpressions()
    {
        var clock = new SimClock(1);
        var element = new Sink("S", clock);
        var item = new Item(0);
        item.SetLabelValue("work", 12);
        var engine = new Counting(3);
        ExpressionSampler Of(string text) { var e = new ExpressionSampler(text); e.SetRandomEngine(engine); return e; }
        Near(Samplers.Expected(Of("item.work * 2 + 1"), item, element), 25, "a formula of the item");
        Near(Samplers.Expected(Of("item.work - 20"), item, element), 0, "a negative time counts as 0");
        foreach (string text in new[] { "item.work + rand()", "uniform(1, 3)", "item.work > 5 ? 2 : exponential(1)" })
            Check(double.IsNaN(Samplers.Expected(Of(text), item, element)), text + ": unknown");
        Check(engine.Draws == 0, "nothing drawn");
    }

    static void TestTravelTimes()
    {
        var net = Line("A", "B", "C");
        var clock = new SimClock(1);
        var matrix = new DistanceMatrix().Set("A", "C", 30).Set("A", "B", 10).Set("B", "C", 25);
        ITravelModel[] models =
        {
            new NetworkTravel(net, 2) { SpeedLoaded = 1 }, new MatrixTravel(matrix, 2) { SpeedLoaded = 1.5 }, new StraightTravel(net, 4),
            new AxisTravel(net, new double[] { 2, 1, 1 }, new double[] { 0.5, 0, 0 }), new FunctionTravel((a, b) => 9),
            new CalibratedTravel(new StraightTravel(net, 1), 3, 0.5, 2),
        };
        foreach (var model in models)
            foreach (bool loaded in new[] { false, true })
            {
                var m = new TaskExecutor("M", clock, ResourceMode.Spatial) { HomeNode = "A", TravelModel = model };
                m.Start();
                double start = double.NaN, end = double.NaN;
                var task = new TaskSequence(TaskType.Transport);
                if (loaded) task.Load(new Item(0), () => 0);
                double t0 = clock.GetSimulationTime();
                task.Callback(() => start = clock.GetSimulationTime()).Travel("C").Callback(() => end = clock.GetSimulationTime());
                m.Execute(task);
                clock.AdvanceClock(t0 + 200);
                Near(((ITravelTimes)model).TimeOf("A", "C", loaded), end - start, $"{model.GetType().Name}, {(loaded ? "loaded" : "empty")}");
            }
        Check(new NetworkTravel(net, 2).SameTimesAs(new NetworkTravel(net, 2)) && !new NetworkTravel(net, 2).SameTimesAs(new NetworkTravel(net, 3))
              && !new NetworkTravel(net, 2).SameTimesAs(new StraightTravel(net, 2)), "the same times: same network and speeds");
    }

    // Every forecast made for a busy member against when it then got free.
    static void TestFreeAtExact()
    {
        var c = Shop(3, random: false);
        var said = new List<(TaskExecutor m, double now, double at, string place)>();
        var freed = new Dictionary<TaskExecutor, List<(double t, string place)>>();
        int unknown = 0;
        var kinds = new HashSet<string>();
        var f = Build(c, out var clock, g =>
        {
            foreach (var d in g.Teams.Values)
            {
                var team = d;
                foreach (var m in team.Members) { var who = m; freed[who] = new List<(double, string)>(); }
                d.Planning = new FleetPlanning(new Ask(s =>
                {
                    foreach (var m in s.Members)
                    {
                        if (m.State != PlanMemberState.Busy) continue;
                        if (double.IsNaN(m.FreeAt)) { unknown++; continue; }
                        said.Add((team.Members.Single(x => x.Name == m.Id), s.Now, m.FreeAt, m.FreePlace));
                    }
                    return new OptimalAssignment().Plan(s);
                }), null, 1e6);
            }
        });
        // looked at every quarter of a second as well: in the middle of each kind of step
        void Look()
        {
            foreach (var m in f.Executors)
                if (!m.IsAvailable) { if (m.ExpectFree(out double at, out string place)) said.Add((m, clock.GetSimulationTime(), at, place)); else unknown++; }
            if (clock.GetSimulationTime() < 1500) clock.Schedule(Look, 0.25);
        }
        clock.Schedule(Look, 0.1);
        foreach (var m in f.Executors) m.BecameAvailable += r => freed[(TaskExecutor)r].Add((clock.GetSimulationTime(), r.Location));
        clock.AdvanceClock(c.MaxSimulationTime);
        int wrong = 0;
        string first = null;
        foreach (var x in said)
        {
            if (x.at > c.MaxSimulationTime) continue;   // the run ends before
            var then = freed[x.m].FirstOrDefault(e => e.t >= x.now - 1e-9);
            if (Math.Abs(then.t - x.at) < 1e-6 && then.place == x.place) continue;
            wrong++;
            first = first ?? $"{x.m.Name} at {x.now:0.##}: said {x.at:0.##} at {x.place}, was {then.t:0.##} at {then.place}";
        }
        foreach (var x in said) kinds.Add(x.m.Name.Substring(0, 3));
        Check(said.Count > 5000 && kinds.Count == 2, $"many forecasts, of both teams ({said.Count}; {string.Join(", ", kinds)})");
        Check(wrong == 0, $"{wrong} of {said.Count} wrong; the first: {first}");
        Check(unknown == 0, $"none unknown with fixed times ({unknown})");
    }

    static void TestNoClairvoyance()
    {
        // one vehicle loads for a random time of mean 10; the model draws 4 or 40, the forecast is the same
        foreach (double drawn in new[] { 4.0, 40.0 })
        {
            var clock = new SimClock(1);
            var m = Robot(clock, "V", "A", Line("A", "B"));
            m.Start();
            m.Execute(new TaskSequence(TaskType.Transport).Load(new Item(0), () => drawn).Expecting(10).Travel("B"));
            clock.AdvanceClock(3);
            Check(m.ExpectFree(out double at, out string place) && at == 20 && place == "B", $"drawn {drawn}: 10 from its start and 10 of travel (got {at} at {place})");
            if (drawn > 10)
            {
                clock.AdvanceClock(25);
                Check(m.ExpectFree(out at, out _) && at == 35, $"past its mean: as if it ended now (got {at})");
            }
        }
        var c2 = new SimClock(1);
        var n = Robot(c2, "V", "A", Line("A", "B"));
        n.Start();
        n.Execute(new TaskSequence(TaskType.Transport).Load(new Item(0), () => 5).Travel("B"));
        Check(!n.ExpectFree(out _, out _), "a time nobody told: unknown");
    }

    // ── a planner on the batch ───────────────────────────────────────────

    sealed class FleetRun { public string PerMember; public double Wait; public int Tasks, Plans; public double Empty; }

    static FleetRun RunGrid(IFleetPlanner planner, int seed, int tasks = 250, Action<SimClock, ResourceDispatcher> also = null, double period = 2, double latency = 0)
    {
        var clock = new SimClock(seed);
        var net = Grid(8);
        var d = new ResourceDispatcher("Fleet", clock) { Assignment = AssignmentMode.Batch, BatchPeriod = period, ResourceOrder = ListQuery.All.OrderBy("distance") };
        if (planner != null) d.Planning = new FleetPlanning(planner, null, 1e6, latency);
        var robots = new List<TaskExecutor>();
        for (int i = 0; i < 10; i++) robots.Add(Robot(clock, "R" + i, Node((i * 3) % 8, (i * 5) % 8), net, 1.5));
        foreach (var r in robots) { r.Start(); d.Add(r); }
        d.Start();
        var rng = new Random(seed);
        double t = 0, waits = 0;
        for (int k = 0; k < tasks; k++)
        {
            t += -Math.Log(1 - rng.NextDouble()) * 1.6;
            string pick = Node(rng.Next(8), rng.Next(8)), drop = Node(rng.Next(8), rng.Next(8));
            double at = t, priority = rng.Next(3);
            Schedule(clock, at, () =>
            {
                var q = Move(clock, pick, drop, m => waits += clock.GetSimulationTime() - at, 2);
                q.Priority = priority;
                d.Request(q);
            });
        }
        also?.Invoke(clock, d);
        clock.AdvanceClock(t + 2000);
        return new FleetRun
        {
            Wait = waits, Tasks = robots.Sum(r => r.TasksDone), Plans = d.Planning?.Plans ?? 0, Empty = robots.Sum(r => r.DistanceEmpty),
            PerMember = string.Join(";", robots.Select(r => $"{r.Name}:{r.TasksDone}:{r.DistanceEmpty:R}")),
        };
    }

    static void TestSameAsBatch()
    {
        foreach (int seed in new[] { 5, 9, 21, 33 })
        {
            var batch = RunGrid(null, seed);
            var planned = RunGrid(new OptimalAssignment(), seed);
            Check(batch.Tasks == 250 && batch.PerMember == planned.PerMember && batch.Wait == planned.Wait, $"seed {seed}: {batch.PerMember} / {planned.PerMember}");
            Check(planned.Plans > 50, $"it was asked ({planned.Plans} plans)");
        }
        foreach (bool random in new[] { false, true })
            Same(Results(Shop(4, random), null), Results(Shop(4, random), () => new OptimalAssignment()), $"the shop, {(random ? "random" : "fixed")} times");
    }

    static void TestSameThroughJson()
    {
        IFleetPlanner Remote() => new Ask(s =>
            PlanJson.ReadPlan(PlanJson.Write(new OptimalAssignment().Plan(PlanJson.ReadSnapshot(PlanJson.Write(s))), s.Number), s.Number));
        var batch = RunGrid(null, 9);
        var planned = RunGrid(Remote(), 9);
        Check(batch.PerMember == planned.PerMember && batch.Wait == planned.Wait, "the grid");
        Same(Results(Shop(6, true), null), Results(Shop(6, true), Remote), "the shop");
    }

    // A planner that reads everything a message holds and leaves every decision to the batch.
    static IFleetPlanner Looks() => new Ask(s => { PlanJson.Write(s); return FleetPlan.None; });

    static void TestLookingChangesNothing()
    {
        foreach (int seed in new[] { 1, 2, 3 }) Same(Results(Shop(seed, true), null), Results(Shop(seed, true), Looks), $"the shop, seed {seed}");
        Same(Results(LaneStore(2), null), Results(LaneStore(2), Looks), "loads delivered to the lane kept for them");
        Same(Results(Slots(2), null), Results(Slots(2), Looks), "a lane whose places are kept for the loads on their way");
        var urgent = Shop(5, true);
        urgent.Elements.Find(e => e.Id == "out").Set("transportBy.priority", "5");
        urgent.Elements.Find(e => e.Id == "out").Set("transportBy.preemption", "Resume");
        Same(Results(urgent, null), Results(urgent, Looks), "a preempting use");
    }

    static SimulationConfig LaneStore(int seed)
    {
        var c = Shop(seed, true);
        c.Elements.RemoveAll(e => e.Id == "bufA");
        c.Connections.RemoveAll(x => x.SourceId == "bufA" || x.TargetId == "bufA");
        var wh = El("bufA", "StorageSystem");
        wh.Set("location", "p2");
        wh.SettingsAs<StorageSystemSettings>().Lanes = new List<StorageLaneSettings>
            { StorageLaneSettings.Of("L1", 0, 0, 0, 40, node: "p1"), StorageLaneSettings.Of("L2", 8, 0, 0, 40, node: "p2"), StorageLaneSettings.Of("L3", 16, 0, 0, 40, node: "p4") };
        wh.Set("deliverToLane", true);
        wh.Set("transportBy.team", "amr");
        c.Elements.Add(wh);
        Connect(c, "rackA", "bufA");
        return c;
    }

    static SimulationConfig Slots(int seed)
    {
        var c = Shop(seed, true);
        c.Elements.Find(e => e.Id == "bufA").Set("capacity", 3);
        return c;
    }

    // A - B - C - D - E, 10 m each, speed 1, no handling time. V1 free at A; V2 on a move that ends at D at t = 10. At t = 0.5
    // a task waits at D (to E). The batch sends V1 (30 m) and it waits 0; the plan keeps it for V2, there at 10.
    static void TestKeptForBusyMember()
    {
        (double loadedAt, string who, double empty) RunOnce(IFleetPlanner planner)
        {
            var clock = new SimClock(1);
            var net = Line("A", "B", "C", "D", "E");
            var v1 = Robot(clock, "V1", "A", net); var v2 = Robot(clock, "V2", "C", net);
            var d = Team(clock, planner, 1, 1000, v1, v2);
            double loadedAt = double.NaN; string who = null;
            v2.Execute(new TaskSequence(TaskType.Transport).Travel("D"));
            Schedule(clock, 0.5, () => d.Request(new ResourceRequest(null, TaskType.Transport, (q, g) =>
            {
                who = g[0].Name;
                var item = new Item(0);
                g[0].Execute(new TaskSequence(TaskType.Transport).Travel("D").Load(item, () => 0, _ => loadedAt = clock.GetSimulationTime()).Travel("E").Unload(item, () => 0));
            }) { Location = "D", Estimate = new Times { EndPlace = "E", Load = 0, Unload = 0 } }));
            clock.AdvanceClock(200);
            return (loadedAt, who, v1.DistanceEmpty);
        }
        // whoever starts the task first, counting when the busy ones will be free
        var planned = new Ask(s =>
        {
            var plan = new FleetPlan();
            foreach (var t in s.Tasks)
            {
                var best = s.Members.Where(m => t.Eligible.Contains(m.Id) && !double.IsNaN(m.FreeAt))
                            .OrderBy(m => m.FreeAt + s.ClassOf(m).EmptyTime(m.FreePlace, t.Pickup)).First();
                plan.Give(best.Id, t.Id);
            }
            return plan;
        });
        var batch = RunOnce(null);
        var kept = RunOnce(planned);
        Check(batch.who == "V1" && batch.loadedAt == 31 && batch.empty == 30, $"the batch sends the free one from afar: {batch}");
        Check(kept.who == "V2" && kept.loadedAt == 10 && kept.empty == 0, $"the plan waits for the one about to get there: {kept}");
        Check(planned.Seen.Count == 2 && planned.Seen[0].Now == 1 && planned.Seen[1].Now == 10, $"asked at 1 and when V2 is free, at 10 ({string.Join(", ", planned.Seen.Select(s => s.Now))})");
        var first = planned.Seen[0];
        Check(first.Member("V2").FreeAt == 10 && first.Member("V2").FreePlace == "D" && first.Member("V2").State == PlanMemberState.Busy, "V2 told busy until 10, at D");
        Check(planned.Seen[1].Last != null && planned.Seen[1].Last.TasksOf("V2").Single() == "T1", "the last plan comes back");
    }

    static void TestLongestWait()
    {
        var clock = new SimClock(1);
        var net = Line("A", "B", "C");
        var v = Robot(clock, "V", "A", net);
        var leaves = new Ask(s => new FleetPlan());
        var d = Team(clock, leaves, 2, 25, v);
        var at = new List<double>();
        Schedule(clock, 1, () => d.Request(Move(clock, "A", "B", m => at.Add(clock.GetSimulationTime()))));
        Schedule(clock, 4, () => d.Request(Move(clock, "B", "C", m => at.Add(clock.GetSimulationTime()))));
        clock.AdvanceClock(400);
        // the first waits from 1: 26 is a tick. V is back at 38 (load 1, 10 m, unload 1); the second, from 4, is overdue then
        Check(string.Join(",", at) == "26,38", $"given at the first ticks 25 after they were asked for ({string.Join(",", at)})");
        Check(d.Planning.ServedOutside == 2, $"counted ({d.Planning.ServedOutside})");
        Check(clock.PendingEventCount == 0, "no tick left");
        Check(leaves.Seen.Last().Closed.Count == 0 || leaves.Seen.SelectMany(s => s.Closed).All(x => x.OutsidePlan), "told as given outside the plan");
    }

    static void TestAtEveryChange()
    {
        var clock = new SimClock(1);
        var net = Line("A", "B", "C");
        var v = Robot(clock, "V", "A", net); var w = Robot(clock, "W", "C", net);
        var nearest = new Ask(s => new OptimalAssignment().Plan(s));
        var d = Team(clock, nearest, 0, 1000, v, w);
        var got = new List<string>();
        void At(double t, string a, string b) => Schedule(clock, t, () => d.Request(Move(clock, a, b, m => got.Add(FormattableString.Invariant($"{m.Name}@{clock.GetSimulationTime()}")))));
        At(1.3, "C", "B"); At(1.3, "A", "B");   // both at once: seen together, each goes to who stands there
        At(4, "B", "A");                        // nobody is free: given when one is, not later
        clock.AdvanceClock(400);
        Check(string.Join(",", got) == "W@1.3,V@1.3,W@13.3", $"given when they are asked for ({string.Join(",", got)})");
        Check(nearest.Seen.Count == 2 && nearest.Seen[0].Tasks.Count == 2 && nearest.Seen[0].Period == 0, $"one question for the two ({nearest.Seen.Count})");
        Check(clock.PendingEventCount == 0, "nothing left to happen");

        // left out: given when its longest wait is over, also late in a long run, where a sum of times is rounded
        foreach (double start in new[] { 1.1, 12345678.9 })
        {
            var k = new SimClock(1);
            var alone = Robot(k, "V", "A", net);
            var leaves = new Ask(s => new FleetPlan());
            var team = Team(k, leaves, 0, 25.7, alone);
            double at = double.NaN;
            Schedule(k, start, () => team.Request(Move(k, "A", "B", m => at = k.GetSimulationTime())));
            k.AdvanceClock(start + 400);
            Near(at, start + 25.7, "given after its longest wait", 1e-7);
            Check(leaves.Seen.Count == 1 && k.EventsExecuted < 25 && k.PendingEventCount == 0, $"asked once, no idle events ({leaves.Seen.Count}, {k.EventsExecuted})");
        }

        var run = RunGrid(new OptimalAssignment(), 9, period: 0);
        Check(run.Tasks == 250 && run.Wait < RunGrid(new OptimalAssignment(), 9).Wait, "the grid: less wait than every 2 s");
    }

    static void TestNoEndlessTicks()
    {
        var clock = new SimClock(1);
        var v = Robot(clock, "V", "A", Line("A", "B"));
        var d = Team(clock, new OptimalAssignment(), 2, 30, v);
        var no = new ResourceRequest(null, TaskType.Transport, (q, g) => { }, new ResourceRequirement(1, ListQuery.All.Where("skill", ListOp.Equal, "none"))) { Location = "B" };
        Schedule(clock, 1, () => d.Request(no));
        clock.AdvanceClock(2000);
        Check(no.State == RequestState.Pending && clock.PendingEventCount == 0, "it waits, and nothing else is to happen");
        Check(clock.EventsExecuted < 10, $"few events ({clock.EventsExecuted})");
    }

    static void TestAskedOnce()
    {
        var clock = new SimClock(1);
        var v = Robot(clock, "V", "A", Line("A", "B"));
        var leaves = new Ask(s => new FleetPlan());
        var d = Team(clock, leaves, 2, 1000, v);
        var kept = Move(clock, "B", "A");
        Schedule(clock, 1, () => d.Request(kept));
        clock.AdvanceClock(100);
        Check(leaves.Seen.Count == 1, $"one question while nothing changes ({leaves.Seen.Count})");
        var other = Move(clock, "A", "B");
        Schedule(clock, 101, () => d.Request(other));
        clock.AdvanceClock(200);
        Check(leaves.Seen.Count == 2 && leaves.Seen[1].Tasks.Count == 2, "asked again when another task comes, for both");
        Schedule(clock, 201, () => d.Cancel(other));
        clock.AdvanceClock(300);
        Check(leaves.Seen.Count == 3 && leaves.Seen[2].Tasks.Count == 1 && leaves.Seen[2].Closed.Single().How == "cancelled", "and when one is withdrawn, told as cancelled");
    }

    static void TestInvalidPlanStops()
    {
        PlannerException Stop(Func<FleetSnapshot, FleetPlan> plan)
        {
            var clock = new SimClock(1);
            var d = Team(clock, new Ask(plan), 2, 1000, Robot(clock, "V", "A", Line("A", "B")));
            Schedule(clock, 1, () => d.Request(Move(clock, "B", "A")));
            return Fails<PlannerException>(() => clock.AdvanceClock(50), "the run stops");
        }
        var bad = Stop(s => new FleetPlan().Give("V", "T99"));
        if (bad != null)
        {
            Check(bad.Time == 2 && bad.Team == "Fleet" && bad.Planner == "Ask" && bad.Message.Contains("T99") && bad.Message.Contains("t = 2"), bad.Message);
            var again = PlanJson.ReadSnapshot(bad.Snapshot);
            Check(again.Tasks.Single().Id == "T1" && again.Member("V") != null, "its snapshot can be read again");
        }
        var thrown = Stop(s => throw new InvalidOperationException("solver not found"));
        if (thrown != null) Check(thrown.Message.Contains("solver not found") && thrown.InnerException != null, thrown.Message);
        Stop(s => null);
    }

    static void TestNoPlan()
    {
        var batch = RunGrid(null, 7, 120);
        IBatchPlanning planning = null;
        int n = 0;
        var some = RunGrid(new Ask(s => n++ % 3 == 0 ? FleetPlan.None : new OptimalAssignment().Plan(s)), 7, 120, (c, d) => planning = d.Planning);
        Check(batch.PerMember == some.PerMember && batch.Wait == some.Wait, "with the batch where it has none: the same run");
        Check(planning.NoPlans > 10 && planning.ServedOutside > 10 && planning.NoPlans < planning.Plans, $"counted ({planning.NoPlans} of {planning.Plans}; {planning.ServedOutside} given outside)");
    }

    // ── identity ─────────────────────────────────────────────────────────

    sealed class Feeder : Element
    {
        private readonly List<Item> held = new List<Item>();
        public Feeder(string name, SimClock clock) : base(name, clock) { }
        public Item Send(double now)
        {
            var it = new Item(now);
            held.Add(it);
            if (GetOutput().SendItem(it, this)) held.Remove(it);
            return it;
        }
        public override bool SendHeldItem(Item item)
        {
            if (!held.Contains(item) || !GetOutput().SendItem(item, this)) return false;
            held.Remove(item);
            return true;
        }
        public override bool Unblock() => false;
        public override int GetQueueLength() => held.Count;
        public override int GetFreeCapacity() => 0;
        public override bool CheckAvailability(Item i) => false;
        public override bool Receive(Item i) => false;
    }

    static void TestIdentity()
    {
        // a vehicle on its way, empty, to a pick-up is taken by work of higher priority: the move asks again as the same task
        var c = Shop(8, random: false, horizon: 2500);
        c.ResourceTeams.Find(t => t.Id == "amr").Members.RemoveRange(1, 2);
        c.Elements.Find(e => e.Id == "out").Set("transportBy.priority", "5");
        c.Elements.Find(e => e.Id == "out").Set("transportBy.preemption", "Resume");
        var idOf = new Dictionary<object, HashSet<string>>();
        ResourceDispatcher team = null;
        var f = Build(c, out var clock, g =>
        {
            team = g.Teams["amr"];
            team.Planning = new FleetPlanning(new Ask(s =>
            {
                // the tasks come in the order of the requests
                var waiting = team.Requests.Ordered(team.RequestOrder).Select(e => (ResourceRequest)e.Value).ToList();
                for (int i = 0; i < waiting.Count; i++)
                {
                    var r = waiting[i];
                    if (!idOf.TryGetValue(r.Item, out var ids)) idOf[r.Item] = ids = new HashSet<string>();
                    ids.Add(r.Requester.Name + ":" + s.Tasks[i].Id);
                }
                return new OptimalAssignment().Plan(s);
            }), null, 1e6);
        });
        clock.AdvanceClock(c.MaxSimulationTime);
        int taken = f.Executors.Where(m => m.Name.StartsWith("amr")).Sum(m => m.Preemptions);
        Check(taken > 3, $"vehicles were taken on their way ({taken})");
        Check(idOf.Count > 20 && idOf.Values.All(ids => ids.GroupBy(x => x.Split(':')[0]).All(g => g.Count() == 1)), "one id for each move of an item, however often it asked: "
              + string.Join(" | ", idOf.Where(kv => kv.Value.GroupBy(x => x.Split(':')[0]).Any(g => g.Count() > 1)).Take(4).Select(kv => string.Join(",", kv.Value))));

        // a job that gives its wait up asks again behind the others, as the same task waiting since the first time
        var k = new SimClock(1);
        var ops = new ResourceDispatcher("Ops", k) { Assignment = AssignmentMode.Batch, BatchPeriod = 2 };
        var op = new TaskExecutor("Op", k);
        ops.Add(op);
        var leaves = new Ask(s => new FleetPlan());
        ops.Planning = new FleetPlanning(leaves, null, 40);
        var station = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(3) }, "S", k)
            { Resources = new StationResources(ops) { MaxWait = new WaitLimit(7, TimeoutAction.GiveUp) } };
        var feeder = new Feeder("F", k); var sink = new Sink("K", k);
        GeneralLink.CreateLink(feeder, new List<Element> { station });
        GeneralLink.CreateLink(station, new List<Element> { sink });
        foreach (var e in new Element[] { feeder, station, sink, op }) e.Start();
        ops.Start();
        Schedule(k, 1, () => feeder.Send(1));
        k.AdvanceClock(200);
        Check(leaves.Seen.Count >= 4 && leaves.Seen.All(s => s.Tasks.Single().Id == "T1" && s.Tasks.Single().AskedAt == 1), $"T1, asked at 1, in every snapshot ({leaves.Seen.Count})");
        Near(leaves.Seen[0].Tasks[0].Work.Value, 3, "its expected work: the station's time");
        Near(sink.StatsCollector.LastEntryTime, 45, "given at 42, the first tick 40 after it first asked");
    }

    static void TestClosed()
    {
        var told = new List<ClosedTask>();
        int n = 0;
        var planning = new Ask(s => { told.AddRange(s.Closed); return n++ % 5 == 0 ? FleetPlan.None : new OptimalAssignment().Plan(s); });
        RunGrid(planning, 13, 150);
        Check(told.Select(x => x.Id).Distinct().Count() == told.Count, "each once");
        Check(told.Count > 100 && told.All(x => x.How == "done") && told.Any(x => x.OutsidePlan) && told.Any(x => !x.OutsidePlan), $"done, by the plan and outside it ({told.Count})");
        var hands = planning.Seen.SelectMany(s => s.Members.Where(m => m.State == PlanMemberState.Busy)).ToList();
        Check(hands.Count > 0 && hands.All(m => m.InHand.Count == 1), "every busy member has its task in hand");
    }

    static void TestMultiAndPreempting()
    {
        var net = Line("A", "B", "C");
        // two members at once: served by the team, not told to the planner
        var clock = new SimClock(1);
        var ask = new Ask(s => new OptimalAssignment().Plan(s));
        var d = Team(clock, ask, 2, 1000, Robot(clock, "V1", "A", net), Robot(clock, "V2", "B", net));
        double pairAt = double.NaN;
        Schedule(clock, 1, () => d.Request(new ResourceRequest(null, TaskType.Other, (q, g) =>
        {
            pairAt = clock.GetSimulationTime();
            foreach (var m in g) m.Execute(new TaskSequence(TaskType.Other).Delay(5));
        }, new ResourceRequirement(2)) { Location = "A" }));
        Schedule(clock, 2.5, () => d.Request(Move(clock, "C", "A")));
        clock.AdvanceClock(100);
        Check(pairAt == 1, $"a request for two is served at once ({pairAt})");
        Check(ask.Seen.Count == 1 && ask.Seen[0].Tasks.Count == 1, "the planner sees the single one only");

        // a preempting request left out while a member is free takes nobody; with none free it takes a busy one
        foreach (bool bothBusy in new[] { false, true })
        {
            var k = new SimClock(1);
            var v1 = Robot(k, "V1", "A", net); var v2 = Robot(k, "V2", "B", net);
            // gives the ordinary work, leaves the urgent one
            var t = Team(k, new Ask(s =>
            {
                var plan = new FleetPlan();
                var free = s.Members.Where(m => m.State == PlanMemberState.Free).ToList();
                foreach (var w in s.Tasks.Where(x => x.Priority < 5 && free.Count > 0).ToList()) { plan.Give(free[0].Id, w.Id); free.RemoveAt(0); }
                return plan;
            }), 2, 30, v1, v2);
            void Occupy() => t.Request(new ResourceRequest(null, TaskType.Other, (q, g) => g[0].Execute(new TaskSequence(TaskType.Other) { Priority = 0 }.Delay(100))) { Location = "A", Priority = 0 });
            Occupy();
            if (bothBusy) Occupy();
            double servedAt = double.NaN; string who = null;
            Schedule(k, 1, () => t.Request(new ResourceRequest(null, TaskType.Other, (q, g) =>
            {
                servedAt = k.GetSimulationTime(); who = g[0].Name;
                g[0].Execute(new TaskSequence(TaskType.Other) { Priority = 9 }.Delay(5));
            }) { Location = "A", Priority = 5, Preempt = PreemptMode.Abort }));
            k.AdvanceClock(60);
            if (bothBusy) Check(servedAt == 1 && v1.Preemptions + v2.Preemptions == 1, $"nobody free: it takes one at once ({who} at {servedAt})");
            else Check(servedAt == 32 && who == "V2" && v1.Preemptions == 0, $"left out: the free one, after its longest wait ({who} at {servedAt})");
        }
    }

    static void TestLongestWaitRounding()
    {
        var clock = new SimClock(1);
        var v = Robot(clock, "V", "A", Line("A", "B"));
        var d = Team(clock, new Ask(s => new FleetPlan()), 60, 59.00000005, v);
        double at = double.NaN;
        Schedule(clock, 1, () => d.Request(Move(clock, "B", "A", m => at = clock.GetSimulationTime())));
        clock.AdvanceClock(300);
        Check(at == 60 || at == 120, $"given at the tick, or at the next ({at})");
        // well above the rounding: the next tick
        clock = new SimClock(1);
        d = Team(clock, new Ask(s => new FleetPlan()), 60, 59.001, Robot(clock, "V", "A", Line("A", "B")));
        at = double.NaN;
        Schedule(clock, 1, () => d.Request(Move(clock, "B", "A", m => at = clock.GetSimulationTime())));
        clock.AdvanceClock(300);
        Check(at == 120, $"due at 60.001: given at 120 ({at})");
    }

    static void TestOutsideBeforeAsked()
    {
        var clock = new SimClock(1);
        var v = Robot(clock, "V", "A", Line("A", "B"));
        var ask = new Ask(s => new FleetPlan());
        var d = Team(clock, ask, 2, 10, v);
        v.Execute(new TaskSequence(TaskType.Other).Delay(50));   // busy for longer than the longest wait
        Schedule(clock, 1, () => d.Request(Move(clock, "B", "A")));
        Schedule(clock, 52, () => d.Request(Move(clock, "A", "B")));
        clock.AdvanceClock(200);
        Check(d.Planning.ServedOutside == 2, $"both given outside the plan ({d.Planning.ServedOutside})");
        Check(v.TasksDone == 3, $"and done ({v.TasksDone})");
    }

    // V1 free at A, V2 on its way to D until 30; T1 at D is kept for V2, which breaks down at 5 for 1000.
    static void TestStoppedMemberAsksAgain()
    {
        var clock = new SimClock(1);
        var net = Line("A", "B", "C", "D");
        var v1 = Robot(clock, "V1", "A", net); var v2 = Robot(clock, "V2", "A", net);
        var ask = new Ask(s =>
        {
            var plan = new FleetPlan();
            foreach (var t in s.Tasks)
            {
                var known = s.Members.Where(m => !double.IsNaN(m.FreeAt)).ToList();
                plan.Give((known.FirstOrDefault(m => m.State == PlanMemberState.Busy) ?? known[0]).Id, t.Id);
            }
            return plan;
        });
        var d = Team(clock, ask, 2, 5000, v1, v2);
        v2.Execute(new TaskSequence(TaskType.Transport).Travel("D"));
        string who = null; double at = double.NaN;
        Schedule(clock, 1, () => d.Request(Move(clock, "D", "A", m => { who = m.Name; at = clock.GetSimulationTime(); })));
        Schedule(clock, 5, () => v2.Stop(new StopRequest(ElementState.STOPPED)));
        clock.AdvanceClock(900);
        Check(who == "V1" && at == 6, $"given to V1 at the first tick after the stop ({who} at {at})");
        Check(ask.Seen.Count == 2 && ask.Seen[0].Member("V2").State == PlanMemberState.Busy && ask.Seen[1].Member("V2").State == PlanMemberState.Stopped, $"asked at 2 and at 6 ({ask.Seen.Count})");
    }

    static void TestSetupCrewTime()
    {
        var clock = new SimClock(1);
        var ops = new ResourceDispatcher("Ops", clock); var setters = new ResourceDispatcher("Setters", clock) { Assignment = AssignmentMode.Batch, BatchPeriod = 1 };
        var op = new TaskExecutor("Op", clock); var setter = new TaskExecutor("Setter", clock);
        ops.Add(op); setters.Add(setter);
        var ask = new Ask(s => new OptimalAssignment().Plan(s));
        setters.Planning = new FleetPlanning(ask, null, 1000);
        var station = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(60) }, "S", clock)
            { Resources = new StationResources(ops), Setup = new StationSetup { When = SetupWhen.EachItem, Time = new ConstantRandomProcess(2), Resources = new StationResources(setters) { Task = TaskType.Setup } } };
        var feeder = new Feeder("F", clock); var sink = new Sink("K", clock);
        GeneralLink.CreateLink(feeder, new List<Element> { station });
        GeneralLink.CreateLink(station, new List<Element> { sink });
        foreach (var e in new Element[] { feeder, station, sink, op, setter }) e.Start();
        ops.Start(); setters.Start();
        Schedule(clock, 0.5, () => feeder.Send(0.5));
        clock.AdvanceClock(2);
        Check(ask.Seen.Count == 1 && ask.Seen[0].Tasks[0].Kind == "Setup" && double.IsNaN(ask.Seen[0].Tasks[0].Work.Value), $"the setup: unknown, not the 60 of the process ({ask.Seen.Count}, {ask.Seen.FirstOrDefault()?.Tasks[0].Work})");
        Check(!setter.IsAvailable && !setter.ExpectFree(out _, out _), "when the setter is free: unknown");
        clock.AdvanceClock(20);
        Check(op.ExpectFree(out double at, out _) && at == 63, $"the operator: the process's 60 from 3 ({at})");
    }

    static void TestIdentityElsewhere()
    {
        // a storage move, then a stacker cycle: the crane is taken at 5 on its empty way by urgent work
        foreach (string what in new[] { "storage", "stacker" })
        {
            var clock = new SimClock(1);
            var net = Line("X", "Y", "D", "L1");
            var crane = Robot(clock, "Crane", "X", net);
            var ask = new Ask(s => new OptimalAssignment().Plan(s));
            var d = new ResourceDispatcher("Cranes", clock) { Assignment = AssignmentMode.Batch, BatchPeriod = 1, Planning = new FleetPlanning(ask, null, 1e6) };
            d.Add(crane);
            var urgent = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(2) }, "Urgent", clock)
                { Location = "X", Resources = new StationResources(d) { Priority = _ => 5, Preempt = PreemptMode.Resume } };
            var up = new Feeder("Up", clock); var urgentSink = new Sink("UrgentSink", clock); var sink = new Sink("Sink", clock);
            GeneralLink.CreateLink(up, new List<Element> { urgent });
            GeneralLink.CreateLink(urgent, new List<Element> { urgentSink });
            Element host;
            Action go;
            if (what == "storage")
            {
                var storage = new SimuLean.Storage.StorageSystem("Store", clock) { Location = "D", Transport = new StationResources(d) };
                storage.AddLane(new SimuLean.Storage.StorageLane("lane1", new SimuLean.Storage.Coordinate(10, 0, 0), 2,
                                SimuLean.Storage.AccessDiscipline.Lifo, SimuLean.Storage.SkuConstraint.Mixed, "L1"));
                GeneralLink.CreateLink(storage, new List<Element> { sink });
                host = storage;
                go = () => { var item = new Item(0); storage.Receive(item); storage.RequestRetrieval(ListQuery.All, null); };
            }
            else
            {
                var st = new Stacker("St", clock, 1, 10) { PickLocation = "L1", Resources = new StationResources(d) };
                st.Positions[0].Location = "D";
                GeneralLink.CreateLink(new Feeder("UpSt", clock), new List<Element> { st });
                GeneralLink.CreateLink(st, new List<Element> { sink });
                host = st;
                go = () => st.Receive(new Item(0));
            }
            foreach (var e in new[] { up, urgent, urgentSink, sink, host, crane }) e.Start();
            d.Start();
            go();
            Schedule(clock, 5, () => up.Send(5));
            clock.AdvanceClock(300);
            var ids = ask.Seen.SelectMany(s => s.Tasks).Where(t => t.From == host.Name).Select(t => t.Id).ToList();
            Check(crane.Preemptions == 1 && ids.Count == 2 && ids[0] == ids[1], $"{what}: told twice with one id ({string.Join(", ", ids)}; {crane.Preemptions} taken)");
            Check(ask.Seen.SelectMany(s => s.Closed).All(c => c.How == "done"), $"{what}: never told as cancelled");
        }

        // a job that gives its wait up at 8 and asks again; its station stops at 8.5 and runs again at 21
        var k = new SimClock(1);
        var ops = new ResourceDispatcher("Ops", k) { Assignment = AssignmentMode.Batch, BatchPeriod = 2 };
        var op = new TaskExecutor("Op", k);
        ops.Add(op);
        var leaves = new Ask(s => new FleetPlan());
        ops.Planning = new FleetPlanning(leaves, null, 1000);
        MultiServer Station(string name, WaitLimit limit)
        {
            var m = new MultiServer(new IRandomSampler[] { new ConstantRandomProcess(3) }, name, k) { Resources = new StationResources(ops) { MaxWait = limit } };
            var f = new Feeder("F" + name, k); var z = new Sink("K" + name, k);
            GeneralLink.CreateLink(f, new List<Element> { m });
            GeneralLink.CreateLink(m, new List<Element> { z });
            foreach (var e in new Element[] { f, m, z }) e.Start();
            Schedule(k, name == "S" ? 1 : 9, () => f.Send(k.GetSimulationTime()));   // the other one makes the planner be asked meanwhile
            return m;
        }
        var station = Station("S", new WaitLimit(7, TimeoutAction.GiveUp));
        Station("O", null);
        op.Start();
        ops.Start();
        StopToken stop = null;
        Schedule(k, 8.5, () => stop = station.Stop(new StopRequest(ElementState.STOPPED)));
        Schedule(k, 21, () => station.Resume(stop));
        k.AdvanceClock(30);
        var told = leaves.Seen.Where(s => s.Tasks.Any(t => t.From == "S")).Select(s => s.Tasks.First(t => t.From == "S")).ToList();
        Check(leaves.Seen.Any(s => s.Now == 10 && s.Tasks.All(t => t.From != "S")), "while its station is stopped it is not told");
        Check(told.Last().Id == told[0].Id && told.Last().AskedAt == 1, $"told again after it with the same id, waiting since 1 ({told[0].Id}, {told.Last().Id}, {told.Last().AskedAt})");
        Check(leaves.Seen.All(s => s.Closed.Count == 0), "never told as cancelled");
    }

    static void TestSameNames()
    {
        var clock = new SimClock(1);
        var net = Line("A", "B", "C");
        var first = Robot(clock, "V", "A", net); var second = Robot(clock, "V", "C", net);
        var ask = new Ask(s => new FleetPlan());
        var d = Team(clock, ask, 2, 1000, first, second);
        Schedule(clock, 1, () => d.Request(Move(clock, "B", "A")));
        Schedule(clock, 3, () => { first.Execute(new TaskSequence(TaskType.Other).Delay(50)); d.Request(Move(clock, "B", "A")); });
        clock.AdvanceClock(10);
        Check(ask.Seen.Count == 2 && ask.Seen[0].Member("V").FreePlace == "A" && ask.Seen[1].Member("V").State == PlanMemberState.Busy
              && ask.Seen[1].Member("V#2").State == PlanMemberState.Free && ask.Seen[1].Member("V#2").FreePlace == "C", "'V' is the first of the team, free or busy");
    }

    static void TestRuns()
    {
        var clock = new SimClock(77);
        var draws = new List<double>();
        var ask = new Ask(s => new OptimalAssignment().Plan(s));
        var v = Robot(clock, "V", "A", Line("A", "B"));
        var d = Team(clock, ask, 2, 100, v);
        d.Start();
        Check(ask.Runs.Count == 2 && ask.Runs[0].Team == "Fleet" && ask.Runs[0].Seed == ask.Runs[1].Seed && ask.Runs[0].Random != null, "told at each start, with the same seed for the same model seed");
        int Seed(int model) { var a = new Ask(s => null); var c = new SimClock(model); Team(c, a, 2, 100, Robot(c, "V", "A", Line("A", "B"))); return a.Runs[0].Seed; }
        Check(Seed(77) == ask.Runs[0].Seed && Seed(78) != ask.Runs[0].Seed, "another for another model seed");
        // the memory of a run is forgotten: ids start again
        Schedule(clock, 1, () => d.Request(Move(clock, "B", "A")));
        clock.AdvanceClock(60);
        foreach (var m in d.Members) m.Start();
        d.Start();
        Schedule(clock, 61, () => d.Request(Move(clock, "B", "A")));
        clock.AdvanceClock(120);
        Check(ask.Seen.Count == 2 && ask.Seen[1].Tasks[0].Id == "T1" && ask.Seen[1].Number == 1 && ask.Seen[1].Last == null && ask.Seen[1].Closed.Count == 0, "a new run knows nothing of the last");
        // one planner for replications in any order
        var one = new OptimalAssignment();
        var forth = new[] { 1, 2, 3 }.ToDictionary(s => s, s => RunGrid(one, s, 80).PerMember);
        var back = new[] { 3, 2, 1 }.ToDictionary(s => s, s => RunGrid(one, s, 80).PerMember);
        Check(forth.All(kv => back[kv.Key] == kv.Value), "replications in any order give the same");
    }

    static void TestRefused()
    {
        var clock = new SimClock(1);
        ResourceDispatcher With(AssignmentMode mode, double period)
            => new ResourceDispatcher("Fleet", clock) { Assignment = mode, BatchPeriod = period, Planning = new FleetPlanning(new OptimalAssignment(), "mine", 60) };
        var e = Fails<InvalidOperationException>(() => With(AssignmentMode.TaskFirst, 2).Start(), "no batch");
        if (e != null) Check(e.Message.Contains("Fleet") && e.Message.Contains("mine") && e.Message.Contains("Batch"), e.Message);
        Fails<InvalidOperationException>(() => With(AssignmentMode.Batch, -1).Start(), "a period below 0");
        var both = With(AssignmentMode.Batch, 2);
        both.AssignmentRule = new RuleAssignment(new Far(), "Fleet");
        Fails<InvalidOperationException>(() => both.Start(), "a rule as well");
        foreach (double w in new[] { 0, -1, double.PositiveInfinity, double.NaN })
            Fails<ArgumentOutOfRangeException>(() => new FleetPlanning(new OptimalAssignment(), null, w), "longest wait " + w);
    }

    sealed class Far : IAssignmentRule { public double Score(in ChoiceContext c, in RequestView r, in MemberView m) => m.Distance; }

    static void TestClassesAndStopped()
    {
        var clock = new SimClock(1);
        var net = Line("A", "B", "C");
        var ask = new Ask(s => new OptimalAssignment().Plan(s));
        var fast = Robot(clock, "V3", "C", net, 3);
        var off = Robot(clock, "V4", "C", net);
        var twin = Robot(clock, "V1", "C", net);
        var d = Team(clock, ask, 2, 100, Robot(clock, "V1", "A", net), Robot(clock, "V2", "A", net), fast, off, twin);
        off.Stop(new StopRequest(ElementState.STOPPED));
        Schedule(clock, 1, () => d.Request(Move(clock, "B", "A")));
        clock.AdvanceClock(50);
        var s0 = ask.Seen[0];
        Check(s0.Members.Count == 5 && s0.Member("V1#2") != null, "two members of one name are told apart");
        Check(s0.Classes.Count == 2 && s0.Member("V1").Class == s0.Member("V2").Class && s0.Member("V3").Class != s0.Member("V1").Class, "one class per speed");
        Near(s0.ClassOf(s0.Member("V3")).EmptyTime("A", "C"), 20.0 / 3, "its own times");
        Check(s0.Member("V4").State == PlanMemberState.Stopped && double.IsNaN(s0.Member("V4").FreeAt) && s0.Members.Last().Id == "V4", "a stopped member: last, unknown when it comes back");
        Check(s0.Tasks[0].Eligible.Contains("V4"), "it may do the task once it is back");
    }

    // ── planners in C# ───────────────────────────────────────────────────

    static void TestRegistry()
    {
        Check(!FleetPlanners.Names().Contains(nameof(ExternalPlanner)) && FleetPlanners.Names().Contains("OptimalAssignment") && FleetPlanners.Names().Contains("NearestForTest"), string.Join(", ", FleetPlanners.Names()));
        var p = (NearestForTest)FleetPlanners.Create("NearestForTest", new[] { PropertySettings.Number("Weight", 4.5), PropertySettings.Number("Depth", 3) }, "Team 'Fleet'");
        Check(p.Weight == 4.5 && p.Depth == 3, "parameters set");
        void Bad(string name, PropertySettings r, string part)
        {
            var e = Fails<Exception>(() => FleetPlanners.Create(name, r == null ? null : new[] { r }, "Team 'Fleet'"), name + " " + part);
            if (e != null) Check(e.Message.Contains(part) && e.Message.Contains("Team 'Fleet'"), e.Message);
        }
        Bad("OptimalAsignment", null, "OptimalAssignment");
        Bad("NearestForTest", PropertySettings.Number("Wieght", 1), "Weight");
        Bad("NearestForTest", PropertySettings.Number("Weight", 11), "maximum");
        Bad("KeepsStaticState", null, "static");
    }
}
