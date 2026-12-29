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

// Work that is not ready yet: who announces it, what a planner is told, and what a member kept for it does.
static partial class Program
{
    // The same as Ask, told also of announced work.
    sealed class AskAhead : IFleetPlanner, IPlannerReads
    {
        private readonly Func<FleetSnapshot, FleetPlan> plan;
        public readonly List<FleetSnapshot> Seen = new List<FleetSnapshot>();
        public AskAhead(Func<FleetSnapshot, FleetPlan> plan, PlannerReads reads = PlannerReads.Announced) { this.plan = plan; Reads = reads; }
        public PlannerReads Reads { get; }
        public void StartRun(PlannerRun run) { }
        public FleetPlan Plan(FleetSnapshot s) { Seen.Add(s); return plan(s); }
    }

    static void AheadTests()
    {
        Run("Sent ahead twice on the way, then given work: it does it, under traffic too", TestAheadTwiceOnTheWay);
        Run("Sent ahead: the fleet of a terminal under traffic goes on", TestAheadTerminalFlows);
        Run("Announced work: messages with it and with waits survive JSON; the check knows it", TestAheadJson);
        Run("Announced work (by hand): the vehicle is at the station when its job ends; without it, 85 s later", TestAheadByHand);
        Run("Announced work that is late: the wait ends when the plan said, and a later plan cannot make it longer", TestAheadLate);
        Run("Announced work that is early: collected as soon as the vehicle gets there; the expected time told, not the drawn one", TestAheadEarly);
        Run("Announced work withdrawn: told once, and the vehicle kept for it goes home", TestAheadWithdrawn);
        Run("A vehicle kept for work that never comes is given to other work after the longest wait: nothing stops for good", TestAheadNeverComes);
        Run("A stopped station: its work is not told until it goes on", TestAheadStopped);
        Run("A queue filled by another team announces its loads from when they set off; a storage, from when it is brought out", TestAheadFromCarriers);
        Run("Announced work in a container terminal: most of what its vehicles do is told before", TestAheadTerminal);
        Run("Being told changes nothing by itself: random times, stations, storage, preemption", TestAheadLookingChangesNothing);
        Run("Announced work keeps its id when it is asked for, and always closes", TestAheadIdentity);
        Run("Announced work that takes long, or whose carrier is stopped, is still coming: it is not withdrawn and keeps its id", TestAheadStillComing);
        Run("Without a planner that looks ahead, announcing costs no memory", TestAheadCostsNothing);
        Run("Python: a planner that looks ahead gives the same run as in this one", TestAheadPython);
    }

    // The line of the worked example: A 0, B 40, C 60, D 100 m; carts at 2 m/s, 1 m/s loaded, 5 s to load and to unload. A load waits at A
    // from t = 100 (to B); a station at D starts a job at t = 100 (its load goes to C).
    static SimulationConfig Example(string process, int seed = 1, string home = "C", bool returnHome = false, bool atA = true)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = seed, MaxSimulationTime = 2000, Network = new NetworkConfig() };
        foreach (var (id, x) in new[] { ("A", 0), ("B", 40), ("C", 60), ("D", 100) }) c.Network.Nodes.Add(NetworkNodeConfig.Of(id, x, 0, 0));
        foreach (var (a, b) in new[] { ("A", "B"), ("B", "C"), ("C", "D") }) c.Network.Tracks.Add(NetworkTrackConfig.Of(a, b, -1, true, TrackType.TravelPath));
        void Source(string id, double t)
        {
            var e = El(id, "Source");
            e.Set("mode", "Schedule");
            e.Set("arrivalsTable", new Dictionary<string, List<string>> { ["Time"] = new List<string> { t.ToString(System.Globalization.CultureInfo.InvariantCulture) }, ["Name"] = new List<string> { id }, ["Q"] = new List<string> { "1" } });
            c.Elements.Add(e);
        }
        void Carried(ElementConfig e)
        {
            e.Set("transportBy.team", "carts");
            e.Set("transportBy.loadTime", "Constant~5");
            e.Set("transportBy.unloadTime", "Constant~5");
        }
        Source("inA", 100); Source("inD", 100);
        Carried(Store(c, "rack", "A"));
        var s = El("station", "MultiServer");
        s.Set("capacity", 1);
        s.Set("location", "D");
        s.Set("delayStrategy", process);
        Carried(s);
        c.Elements.Add(s);
        Store(c, "atB", "B"); Store(c, "atC", "C");
        if (atA) Connect(c, "inA", "rack");
        else c.Elements.RemoveAll(e => e.Id == "inA");
        Connect(c, "rack", "atB"); Connect(c, "inD", "station"); Connect(c, "station", "atC");
        var t1 = new ResourceTeamConfig { Id = "carts", Name = "carts", Travel = TravelKind.Network, Speed = 2, Assignment = AssignmentMode.Batch, BatchPeriod = 0, ReturnHome = returnHome };
        t1.SpeedLoaded = 1;
        t1.Members.Add(new ResourceMemberConfig { Name = "V1", HomeNode = home });
        c.ResourceTeams.Add(t1);
        return c;
    }

    sealed class ExampleRun { public double AtRack = double.NaN, AtStation = double.NaN, Drawn, Empty; public string Place; public HeadlessModelFactory Model; public SimClock Clock; public ResourceDispatcher Team; }

    static ExampleRun RunExample(SimulationConfig c, IFleetPlanner planner, double until = 2000, double longestWait = 1000, Action<HeadlessModelFactory, SimClock> also = null)
    {
        var run = new ExampleRun();
        run.Model = Build(c, out var clock, f =>
        {
            run.Team = f.Teams.Values.First(t => t.Name == "carts");
            if (planner != null) run.Team.Planning = new FleetPlanning(planner, null, longestWait);
        });
        run.Clock = clock;
        run.Model.GetAllElements()["rack"].ItemExited += (e, i) => run.AtRack = clock.GetSimulationTime();
        run.Model.GetAllElements()["station"].ItemExited += (e, i) => run.AtStation = clock.GetSimulationTime();
        run.Model.GetAllElements()["station"].ItemProcessStarted += (e, i, d) => run.Drawn = d;
        also?.Invoke(run.Model, clock);
        clock.AdvanceClock(until);
        var v = (TaskExecutor)run.Team.Members[0];
        run.Empty = v.DistanceEmpty;
        run.Place = v.Location;
        return run;
    }

    // First the load of the station, waiting until `until` (NaN: not said), then the rack's.
    static FleetPlan StationFirst(FleetSnapshot s, double until)
    {
        var plan = new FleetPlan();
        var ahead = s.Announced.Concat(s.Tasks).FirstOrDefault(t => t.From == "station");
        if (ahead != null) { if (double.IsNaN(until)) plan.Give("V1", ahead.Id); else plan.Wait("V1", ahead.Id, until); }
        foreach (var t in s.Tasks) if (t != ahead) plan.Give("V1", t.Id);
        return plan;
    }

    static void TestAheadJson()
    {
        var s = Sample();
        s.Announced.Add(new PlanTask { Id = "T7", Kind = "Transport", Pickup = "D", From = "st", AskedAt = double.NaN, ReadyAt = 40, Travel = double.NaN, Eligible = { "V1" } });
        s.Last.Wait("V2", "T7", 60);
        string json = PlanJson.Write(s);
        var r = PlanJson.ReadSnapshot(json);
        Check(PlanJson.Write(r) == json, "written, read and written again: the same text");
        var t = r.Announced.Single();
        Check(t.ReadyAt == 40 && double.IsNaN(t.AskedAt) && t.Drop == null && r.Task("T7") == t && double.IsNaN(r.Task("T1").ReadyAt), "announced work");
        Check(r.Last.WaitUntil("T7") == 60 && double.IsNaN(r.Last.WaitUntil("T1")), "until when a member waits");
        Near(r.ClassOf(r.Member("V1")).EmptyTime("A", "D"), 3, "its place is in the times");
        Check(!PlanJson.Write(Sample()).Contains("announced") && !PlanJson.Write(Sample()).Contains("readyAt"), "a planner that is not told sees the message as it was");
        Check(PlanCheck.Problem(r, new FleetPlan().Wait("V1", "T7", 50)) == null, "it may be given");
        Check(PlanCheck.Problem(r, new FleetPlan().Give("V2", "T7"))?.Contains("may not") == true, "to who may do it");
        Check(PlanJson.ReadHello("{\"type\":\"hello\",\"version\":0,\"reads\":[\"announced\"]}").Reads == PlannerReads.Announced, "a program says it reads it");
        Fails<FormatException>(() => PlanJson.ReadHello("{\"type\":\"hello\",\"version\":0,\"reads\":[\"weather\"]}"), "what this version does not tell");
    }

    static void TestAheadByHand()
    {
        var planner = new AskAhead(s => StationFirst(s, 140));
        var run = RunExample(Example("Constant~25"), planner);
        var first = planner.Seen[0];
        Check(first.Now == 100 && first.Tasks.Count == 1 && first.Announced.Count == 1, $"both seen at 100 ({first.Now}, {first.Tasks.Count}, {first.Announced.Count})");
        var t = first.Announced[0];
        Check(t.ReadyAt == 125 && t.Pickup == "D" && t.Drop == "C" && t.To == "atC" && double.IsNaN(t.AskedAt) && t.Eligible.Single() == "V1", "what is told of it");
        Near(run.AtStation, 130, "loaded at 125, there since 120");
        Near(run.AtRack, 210, "then the other: loaded at 205");
        Near(run.Empty, 100, "empty distance");
        var without = new Ask(s => new OptimalAssignment().Plan(s));
        var today = RunExample(Example("Constant~25"), without);
        Near(today.AtRack, 135, "without it, the one that waits first"); Near(today.AtStation, 215, "and the station's 85 s after it was ready"); Near(today.Empty, 120, "more empty distance");
        Check(without.Seen.All(s => s.Announced.Count == 0) && without.Seen.Count == 2, $"a planner that does not read it is neither told nor asked more ({without.Seen.Count})");
    }

    static int SeedWhere(Func<double, bool> drawn)
    {
        for (int seed = 1; seed < 500; seed++) if (drawn(RunExample(Example("Uniform~0~50", seed), null, 101).Drawn)) return seed;
        throw new InvalidOperationException("no such seed");
    }

    static void TestAheadLate()
    {
        int seed = SeedWhere(x => x > 45);
        // the plan asks for more and more; what it said first holds
        double until = 132;
        var planner = new AskAhead(s => StationFirst(s, until += 8));
        var run = RunExample(Example("Uniform~0~50", seed), planner);
        Check(planner.Seen[0].Announced[0].ReadyAt == 125, "expected by its mean");
        Near(run.AtRack, 140 + 50 + 5, "at 140 it leaves D for A");
        Check(run.AtStation > run.AtRack, "the late one after it");
        Check(planner.Seen.Any(s => s.Now == 140), "asked again when the wait ends");
        // without an end in the plan: the longest wait after the time it was expected at
        var silent = RunExample(Example("Uniform~0~50", seed), new AskAhead(s => StationFirst(s, double.NaN)), longestWait: 60);
        Near(silent.AtStation, 100 + silent.Drawn + 5, "it is still there when the job ends");
        var capped = RunExample(Example("Uniform~0~50", seed), new AskAhead(s => StationFirst(s, 1e6)), longestWait: 10);
        Check(capped.AtRack < capped.AtStation, "a plan cannot wait longer than the team allows");
    }

    static void TestAheadEarly()
    {
        int seed = SeedWhere(x => x < 5);
        var planner = new AskAhead(s => StationFirst(s, 140));
        var run = RunExample(Example("Uniform~0~50", seed), planner);
        Check(planner.Seen[0].Announced[0].ReadyAt == 125, "expected by its mean, not by its draw");
        Near(run.AtStation, 125, "there at 120, loaded at once");
        Near(run.Empty, 100, "the way it had done counts");
    }

    static void TestAheadWithdrawn()
    {
        var planner = new AskAhead(s => StationFirst(s, double.NaN));
        double home = double.NaN;
        var run = RunExample(Example("Constant~400", returnHome: true, atA: false), planner, 300, also: (f, clock) => Schedule(clock, 150, () =>
        {
            var st = f.GetAllElements()["station"];
            var v = f.Teams.Values.First().Members[0];
            Check(v.Location == "D" && v.IsAvailable, "it waits there, free");
            v.TravelStarted += (e, leg) => { if (leg.To == "C") home = clock.GetSimulationTime(); };
            st.RaiseItemExited(((MultiServer)st).GetItems().First());
        }));
        Near(home, 150, "it leaves for its home");
        Check(run.Place == "C", $"and gets there ({run.Place})");
        Check(planner.Seen.SelectMany(s => s.Closed).Count(x => x.How == "withdrawn") <= 1, "told at most once");
    }

    static void TestAheadNeverComes()
    {
        // the plan keeps the only vehicle for a job that takes for ever, and never names the other load
        var stubborn = new AskAhead(s =>
        {
            var plan = new FleetPlan();
            foreach (var t in s.Announced) plan.Wait("V1", t.Id, 1e9);
            return plan;
        });
        var run = RunExample(Example("Constant~100000"), stubborn, longestWait: 200);
        Near(run.AtRack, 300 + 50 + 5, "given 200 after it was asked for");
        Check(run.Clock.PendingEventCount <= 2, $"then nothing but the job and the end of the wait for it is left to happen ({run.Clock.PendingEventCount})");
    }

    static void TestAheadStopped()
    {
        var planner = new AskAhead(s => StationFirst(s, double.NaN));
        var run = RunExample(Example("Constant~25"), planner, also: (f, clock) =>
        {
            StopToken stop = null;
            Schedule(clock, 110, () => stop = f.GetAllElements()["station"].Stop(new StopRequest()));
            Schedule(clock, 700, () => f.GetAllElements()["station"].Resume(stop));
        });
        Check(run.AtRack < 700 && run.AtStation > 700, $"the vehicle works meanwhile ({run.AtRack}, {run.AtStation})");
    }

    static void TestAheadFromCarriers()
    {
        // a second team takes the rack's load from A to a queue at B, from where the carts take it to C
        var c = Example("Constant~25");
        var rack = c.Elements.Find(e => e.Id == "rack");
        rack.Set("transportBy.team", "cranes");
        var atB = c.Elements.Find(e => e.Id == "atB");
        atB.Set("transportBy.team", "carts");
        atB.Set("transportBy.loadTime", "Constant~5");
        Store(c, "end", "C");
        Connect(c, "atB", "end");
        var cranes = new ResourceTeamConfig { Id = "cranes", Name = "cranes", Travel = TravelKind.Network, Speed = 1 };
        cranes.Members.Add(new ResourceMemberConfig { Name = "K1", HomeNode = "A" });
        c.ResourceTeams.Add(cranes);
        var planner = new AskAhead(s =>
        {
            var plan = new FleetPlan();
            var t = s.Tasks.Concat(s.Announced).FirstOrDefault(x => x.From == "atB");
            if (t != null) plan.Give("V1", t.Id);
            return plan;
        });
        var loaded = double.NaN;
        RunExample(c, planner, also: (f, clock) => f.GetAllElements()["atB"].ItemExited += (e, i) => loaded = clock.GetSimulationTime());
        var told = planner.Seen.SelectMany(s => s.Announced).First(t => t.From == "atB");
        Near(told.ReadyAt, 100 + 5 + 40 + 5, "when the crane will have put it down");
        Check(told.Pickup == "B" && told.To == "end", "from the queue on");
        Near(loaded, 155, "the cart is there already");

        // a storage with its lane at A whose own vehicles bring the load out to B and take it on from there
        c.Elements.RemoveAll(e => e.Id == "rack" || e.Id == "atB");
        c.Connections.RemoveAll(x => x.SourceId == "atB" || x.TargetId == "atB");
        var wh = El("rack", "StorageSystem");
        wh.Set("location", "B");
        wh.SettingsAs<StorageSystemSettings>().Lanes = new List<StorageLaneSettings> { StorageLaneSettings.Of("L1", 0, 0, 0, 10, node: "A") };
        wh.Set("releaseAfterDwell", true);
        wh.Set("transportBy.team", "carts");
        c.Elements.Add(wh);
        Connect(c, "rack", "end");
        c.ResourceTeams.First(t => t.Id == "carts").Members.Add(new ResourceMemberConfig { Name = "V2", HomeNode = "D" });   // free: there is somebody to plan for
        var fifo = new AskAhead(s => { var plan = new FleetPlan(); if (s.Tasks.Count > 0) plan.Give("V1", s.Tasks[0].Id); return plan; });
        RunExample(c, fifo);
        told = fifo.Seen.SelectMany(s => s.Announced).First(t => t.From == "rack");
        Near(told.ReadyAt, fifo.Seen.SelectMany(s => s.Tasks).First(t => t.Id == told.Id).AskedAt, "from a storage: when it will have been brought out");
    }

    static void TestAheadStillComing()
    {
        // asked often, so that it would be seen to forget
        void Often(SimClock clock, ResourceDispatcher team, double to)
        {
            for (double t = 110; t < to; t += 7) Schedule(clock, t, () => team.Request(Move(clock, "C", "C", null, 0.1)));
        }
        void OneId(AskAhead planner, string from, string what)
        {
            var ids = planner.Seen.SelectMany(s => s.Announced.Concat(s.Tasks)).Where(t => t.From == from).Select(t => t.Id).Distinct().ToList();
            Check(ids.Count == 1, $"{what}: one id ({string.Join(",", ids)})");
            Check(!planner.Seen.SelectMany(s => s.Closed).Any(x => x.How == "withdrawn"), $"{what}: never withdrawn");
        }
        AskAhead Waiting() => new AskAhead(s => { var p = new FleetPlan(); foreach (var t in s.Tasks) p.Give("V1", t.Id); return p; });

        foreach (string type in new[] { "MultiServer", "Combiner" })
        {
            int seed = 1;
            for (; seed <= 60; seed++)
            {
                var c = Example("Exponential~0.04", seed, atA: false);
                if (type == "Combiner")
                {
                    var n = El("station", "Combiner");
                    n.Set("requirements", new[] { 1 });
                    n.Set("location", "D");
                    n.Set("delayStrategy", "Exponential~0.04");
                    n.Set("inputOrder", new List<string> { "inD", "inE" });
                    n.Set("transportBy.team", "carts");
                    n.Set("transportBy.loadTime", "Constant~5");
                    c.Elements[c.Elements.FindIndex(e => e.Id == "station")] = n;
                    var part = El("inE", "Source");
                    part.Set("mode", "Schedule");
                    part.Set("arrivalsTable", new Dictionary<string, List<string>> { ["Time"] = new List<string> { "100" }, ["Name"] = new List<string> { "E" }, ["Q"] = new List<string> { "1" } });
                    c.Elements.Add(part);
                    Connect(c, "inE", "station");
                }
                var planner = Waiting();
                var run = RunExample(c, planner, longestWait: 20, also: (f, clock) => Often(clock, f.Teams.Values.First(), 400));
                if (run.Drawn < 70 || run.Drawn > 250) continue;   // far longer than its mean of 25 and the longest wait of 20
                OneId(planner, "station", type);
                break;
            }
            Check(seed <= 60, $"{type}: a long job found");
        }

        // the crane that brings the load is stopped from 120 to 200, longer than the longest wait
        var k = Example("Constant~25");
        k.Elements.Find(e => e.Id == "rack").Set("transportBy.team", "cranes");
        var atB = k.Elements.Find(e => e.Id == "atB");
        atB.Set("transportBy.team", "carts");
        atB.Set("transportBy.loadTime", "Constant~5");
        Store(k, "end", "C");
        Connect(k, "atB", "end");
        var cranes = new ResourceTeamConfig { Id = "cranes", Name = "cranes", Travel = TravelKind.Network, Speed = 0.1 };
        cranes.Members.Add(new ResourceMemberConfig { Name = "K1", HomeNode = "A" });
        k.ResourceTeams.Add(cranes);
        var stopped = Waiting();
        RunExample(k, stopped, longestWait: 30, also: (f, clock) =>
        {
            StopToken stop = null;
            var crane = (TaskExecutor)f.Teams["cranes"].Members[0];
            Schedule(clock, 120, () => stop = crane.Stop(new StopRequest()));
            Schedule(clock, 200, () => crane.Resume(stop));
            Often(clock, f.Teams["carts"], 700);
        });
        OneId(stopped, "atB", "a stopped crane");
    }

    static void TestAheadCostsNothing()
    {
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var sink = new Sink("s", new SimClock(1));
        var item = new Item(0);
        var started = (Action<Item, double>)typeof(Element).GetMethod("RaiseProcessStarted", flags).CreateDelegate(typeof(Action<Item, double>), sink);
        double Bytes(Action call)
        {
            call();
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) call();
            return (GC.GetAllocatedBytesForCurrentThread() - before) / 1000.0;
        }
        double a = Bytes(() => started(item, 1)), b = Bytes(() => sink.AnnounceArrival(item, null));
        Check(a < 1 && b < 1, $"a job's start {a}, a load's arrival {b} bytes");
    }

    // A terminal: its vehicles collect from what cranes put down, so nearly all their work can be told before.
    // Sent to one place, then to another before the first stretch ends, then given work: under traffic and without it.
    static void TestAheadTwiceOnTheWay()
    {
        foreach (bool traffic in new[] { false, true })
        {
            var clock = new SimClock(1);
            var net = Line("A", "B", "C", "D");
            var v = Robot(clock, "V", "A", net);
            if (traffic) v.TravelModel = new TrafficNetworkTravel(new NetworkTravel(net, 1), new TrafficControl(net, 1, 1));
            var d = Team(clock, new Ask(s => new OptimalAssignment().Plan(s)), 0, 1000, v);
            var done = new List<double>();
            Schedule(clock, 1, () => v.KeepFor("one", "D"));
            Schedule(clock, 4, () => v.KeepFor("two", "C"));
            Schedule(clock, 6, () => d.Request(Move(clock, "C", "D", m => done.Add(clock.GetSimulationTime()))));
            clock.AdvanceClock(200);
            // at B at 11, at C at 21, loaded at 22, at D at 32
            Check(v.TasksDone == 1 && v.Location == "D" && v.IsAvailable, $"traffic {traffic}: the work is done ({v.TasksDone} at {v.Location})");
        }
    }

    // Each task, ready or not, to the member that would be there first: a member sent ahead often changes its mind on the way.
    static FleetPlan SoonestThere(FleetSnapshot s)
    {
        var plan = new FleetPlan();
        var taken = new HashSet<string>();
        foreach (var t in s.Tasks.Concat(s.Announced))
        {
            var best = s.Members.Where(m => !double.IsNaN(m.FreeAt) && !taken.Contains(m.Id) && t.Eligible.Contains(m.Id))
                                .OrderBy(m => m.FreeAt + s.ClassOf(m).EmptyTime(m.FreePlace, t.Pickup)).FirstOrDefault();
            if (best != null && taken.Add(best.Id)) plan.Give(best.Id, t.Id);
        }
        return plan;
    }

    static void TestAheadTerminalFlows()
    {
        double Moves(IFleetPlanner planner)
        {
            var c = SimuLean.Testing.ReferenceModels.All().First(m => m.Key == "container_terminal").Value;
            ResourceDispatcher team = null;
            Build(c, out var clock, f =>
            {
                team = f.Teams["AGV"];
                team.Assignment = AssignmentMode.Batch;
                team.BatchPeriod = 0;
                if (planner != null) team.Planning = new FleetPlanning(planner, null, 600);
            });
            clock.AdvanceClock(3600);
            return team.Members.Sum(m => m.TasksDone);
        }
        double batch = Moves(null), ahead = Moves(new AskAhead(SoonestThere));
        Console.WriteLine($"    moves in an hour: {batch} by the batch, {ahead} looking ahead");
        Check(ahead > 0.8 * batch, $"the fleet goes on ({ahead} of {batch})");
    }

    static void TestAheadTerminal()
    {
        var c = SimuLean.Testing.ReferenceModels.All().First(m => m.Key == "container_terminal").Value;
        var planner = new AskAhead(s => new OptimalAssignment().Plan(s));
        Build(c, out var clock, f =>
        {
            var team = f.Teams["AGV"];
            team.Assignment = AssignmentMode.Batch;
            team.BatchPeriod = 0;
            team.Planning = new FleetPlanning(planner, null, 1e6);
        });
        clock.AdvanceClock(4 * 3600);
        var ready = new Dictionary<string, double>();
        var asked = new Dictionary<string, PlanTask>();
        foreach (var s in planner.Seen)
        {
            foreach (var t in s.Announced) ready.TryAdd(t.Id, t.ReadyAt - s.Now);
            foreach (var t in s.Tasks) asked.TryAdd(t.Id, t);
        }
        foreach (var g in asked.Values.GroupBy(t => t.From.Substring(t.From.Length - 4)))
            Console.WriteLine($"    {g.Key}: {g.Count()} asked for, {g.Count(t => ready.ContainsKey(t.Id))} told before, {g.Where(t => ready.ContainsKey(t.Id)).Select(t => ready[t.Id]).DefaultIfEmpty().Average():0} s before");
        Check(asked.Count > 50 && asked.Keys.Count(ready.ContainsKey) > 0.8 * asked.Count, $"{asked.Count} asked for, {asked.Keys.Count(ready.ContainsKey)} told before");
    }

    // The shop with its stations emptied by the vehicles too: their jobs are announced, and so are the loads on their way.
    static SimulationConfig CarriedShop(int seed, bool random)
    {
        var c = Shop(seed, random);
        foreach (string id in new[] { "stA", "stB" })
        {
            var e = c.Elements.Find(x => x.Id == id);
            e.Set("transportBy.team", "amr");
            e.Set("transportBy.loadTime", random ? "Triangular~1~3~8" : "Constant~3");
        }
        return c;
    }

    static void TestAheadLookingChangesNothing()
    {
        int told = 0;
        IFleetPlanner Looks() => new AskAhead(s => { PlanJson.Write(s); told += s.Announced.Count; return FleetPlan.None; });
        foreach (int seed in new[] { 1, 2, 3 }) Same(Results(CarriedShop(seed, true), null), Results(CarriedShop(seed, true), Looks), $"stations emptied by the team, seed {seed}");
        Same(Results(CarriedShop(4, false), null), Results(CarriedShop(4, false), Looks), "the same, fixed times");
        Check(told > 200, $"it was told of work ({told})");
        foreach (int seed in new[] { 1, 2, 3 }) Same(Results(Shop(seed, true), null), Results(Shop(seed, true), Looks), $"the shop, seed {seed}");
        Same(Results(Shop(4, false), null), Results(Shop(4, false), Looks), "fixed times");
        Same(Results(LaneStore(2), null), Results(LaneStore(2), Looks), "loads delivered to the lane kept for them");
        Same(Results(Slots(2), null), Results(Slots(2), Looks), "a lane whose places are kept for the loads on their way");
        var urgent = Shop(5, true);
        urgent.Elements.Find(e => e.Id == "out").Set("transportBy.priority", "5");
        urgent.Elements.Find(e => e.Id == "out").Set("transportBy.preemption", "Resume");
        Same(Results(urgent, null), Results(urgent, Looks), "a preempting use");
    }

    static void TestAheadIdentity()
    {
        int announcedOnes = 0, asked = 0, withdrawn = 0;
        foreach (int seed in new[] { 1, 2 })
        {
            var planner = new AskAhead(s => new OptimalAssignment().Plan(s));
            var c = CarriedShop(seed, true);
            Build(c, out var clock, f => f.Teams["amr"].Planning = new FleetPlanning(planner, null, 1e6));
            clock.AdvanceClock(c.MaxSimulationTime);
            var open = new Dictionary<string, string>();
            foreach (var s in planner.Seen)
            {
                foreach (var t in s.Announced) { Check(t.ReadyAt >= s.Now && s.Tasks.All(x => x.Id != t.Id), "announced, not yet asked for"); if (open.TryAdd(t.Id, t.From)) announcedOnes++; }
                foreach (var t in s.Tasks.Where(t => open.ContainsKey(t.Id))) Check(open[t.Id] == t.From, "the same work");
                foreach (var x in s.Closed.Where(x => open.Remove(x.Id))) { if (x.How == "withdrawn") withdrawn++; else asked++; }
            }
            Check(open.Count <= 10, $"seed {seed}: none is left open but what is under way at the end ({string.Join(", ", open)})");
        }
        Check(announcedOnes > 60 && asked > 0.9 * announcedOnes && withdrawn == 0, $"{announcedOnes} announced, {asked} done, {withdrawn} withdrawn");
    }

    static void TestAheadPython()
    {
        string python = Python();
        if (python == null) { Console.WriteLine("  skipped: no Python 3 on this machine"); return; }
        string root = AppContext.BaseDirectory;
        while (root != null && !File.Exists(Path.Combine(root, "Tools", "Planner", "simulean_planner.py"))) root = Path.GetDirectoryName(root);
        string folder = Path.Combine(Path.GetTempPath(), "simulean-ahead-" + Guid.NewGuid().ToString("N")), script = Path.Combine(folder, "ahead.py");
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(script, $@"
import sys
sys.path.insert(0, r'{Path.Combine(root, "Tools", "Planner")}')
from simulean_planner import Wait, serve
def ahead(state):
    first = [t for t in state.announced + state.tasks if t.source == 'station']
    for t in state.announced: assert t.ready_at >= state.now and t.asked_at is None and state.task(t.id) is t
    assert all(isinstance(t, str) for given in state.last.values() for t in given)
    return {{'V1': [Wait(t, 140) for t in first[:1]] + [t for t in state.tasks if t not in first[:1]]}}
serve(ahead, reads=['announced'])
");
            var planner = new ExternalPlanner(new PlannerProgram { Name = "ahead", Executable = python, Arguments = new List<string> { script } });
            var there = RunExample(Example("Uniform~0~50", 3), planner);
            there.Team.Planning.EndRun();
            var here = RunExample(Example("Uniform~0~50", 3), new AskAhead(s => StationFirst(s, 140)));
            Check(there.AtStation == here.AtStation && there.AtRack == here.AtRack && there.Empty == here.Empty && there.Team.Planning.Plans == here.Team.Planning.Plans,
                $"the same run ({there.AtStation}, {there.AtRack}, {there.Empty} / {here.AtStation}, {here.AtRack}, {here.Empty})");
        }
        finally { PlannerProcesses.CloseUnused(5); Directory.Delete(folder, true); }
    }
}
