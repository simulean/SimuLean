// Resources: operators and teams at stations, work nodes, resources released at another element, return home.
using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean;
using SimuLean.Resources;

static partial class Program
{
    // ── #2 ───────────────────────────────────────────────────────────────────

    static void TestOperatorRelease()
    {
        var clock = new SimClock(1);
        var team = Team(clock, 1);
        var op = team.Members[0];
        var srcA = new ReleaseSource("SrcA", clock);
        var srcB = new ReleaseSource("SrcB", clock);
        var a = new MultiServer(new[] { Const(1) }, "A", clock) { Resources = new StationResources(team) { Release = ProcessRelease.ItemLeaves } };
        var b = new MultiServer(new[] { Const(1) }, "B", clock) { Resources = new StationResources(team) { Release = ProcessRelease.ItemLeaves } };
        var outA = new Collector(clock, "OutA") { Open = false };
        var outB = new Collector(clock, "OutB") { Open = false };
        GeneralLink.CreateLink(srcA, L(a)); GeneralLink.CreateLink(a, L(outA));
        GeneralLink.CreateLink(srcB, L(b)); GeneralLink.CreateLink(b, L(outB));
        foreach (var e in new Element[] { srcA, srcB, a, b, outA, outB }) e.Start();
        StartTeam(team);

        int maxAvailable = 0;
        void Sample() => maxAvailable = Math.Max(maxAvailable, team.Members.Count(m => m.IsAvailable));

        srcA.Enqueue(new Item(0)); srcB.Enqueue(new Item(0));
        clock.AdvanceClock(1.5); Sample();
        // A finished at t=1 but its output is closed: it keeps the only operator, B keeps waiting.
        Check(b.CurrentState == ElementState.WAITING_FOR_RESOURCE, $"B waits while A is blocked (B is {b.CurrentState.Name})");
        Check(op.CurrentState == ResourceStates.HELD, $"the operator is HELD by blocked A ({op.CurrentState.Name})");
        clock.AdvanceClock(5); Sample();
        Schedule(clock, 5, () => { outA.OpenNow(); outB.OpenNow(); });
        clock.AdvanceClock(10); Sample();
        Schedule(clock, 10, () => outB.OpenNow());
        clock.AdvanceClock(20); Sample();

        Check(maxAvailable <= 1, $"available never above the team size (max seen {maxAvailable})");
        Check(op.IsAvailable && op.TasksDone == 2, $"operator free again after two jobs (tasks {op.TasksDone})");
        Check(outA.Got.Count == 1 && outB.Got.Count == 1, $"both jobs delivered ({outA.Got.Count}, {outB.Got.Count})");
    }

#if !OLDAPI
    // ── resources on every station ──────────────────────────────────────

    static void TestAssemblyOperators()
    {
        var clock = new SimClock(1);
        var team = Team(clock, 1);
        var feeder = new Feeder(clock, 1, 1);
        var specs = new List<AssemblyTaskSpec>
        {
            new AssemblyTaskSpec { Id = "a", Duration = Const(2) },
            new AssemblyTaskSpec { Id = "b", Duration = Const(3) },
        };
        var asy = new AssemblyStation("Asy", clock, specs, workerCount: 2) { Resources = new StationResources(team) };
        var outp = new Collector(clock);
        GeneralLink.CreateLink(feeder, L(asy)); GeneralLink.CreateLink(asy, L(outp));
        foreach (var e in new Element[] { feeder, asy, outp }) e.Start();
        StartTeam(team);
        feeder.Begin();
        clock.AdvanceClock(4);
        Check(outp.Got.Count == 0, "two workers but one operator: tasks run one after the other");
        clock.AdvanceClock(6);
        Check(outp.Got.Count == 1, "job done at t = 5");
        Check(team.Members[0].IsAvailable && team.Members[0].TasksDone == 2, "operator returned after two tasks");
    }

    static void TestStackerOperators()
    {
        var clock = new SimClock(1);
        var team = Team(clock, 1);
        var feeder = new Feeder(clock, 1, 1);
        var st = new Stacker("St", clock, 1, 5) { CycleTime = Const(1), Resources = new StationResources(team) };
        var outp = new Collector(clock);
        GeneralLink.CreateLink(feeder, L(st)); GeneralLink.CreateLink(st, L(outp));
        foreach (var e in new Element[] { feeder, st, outp }) e.Start();
        StartTeam(team);
        var other = new StationResources(team);
        var held = other.Acquire(feeder, null, () => { });
        feeder.Begin();
        clock.AdvanceClock(3);
        Check(st.CurrentState == ElementState.WAITING_FOR_RESOURCE && st.ItemsStacked == 0,
              $"waits for the operator ({st.CurrentState.Name})");
        Schedule(clock, 5, () => other.ProcessEnded(held));
        clock.AdvanceClock(5.5);
        Check(st.ItemsStacked == 0, "cycle running after the operator was granted at t = 5");
        clock.AdvanceClock(7);
        Check(st.ItemsStacked == 1 && team.Members[0].IsAvailable, "placed at t = 6, operator back");
    }
#endif

    static void TestReturnHome()
    {
        (double busy, double done, IEnumerable<string> where) Run(bool returnHome)
        {
            var cfg = SimuLean.Testing.ReferenceModels.ResourceWalkMatrix();   // two operators, home H, stations S1 and S2
            cfg.ResourceTeams[0].ReturnHome = returnHome;
            var clock = new SimClock(cfg.Seed);
            var model = new SimuLean.Headless.HeadlessModelFactory(clock);
            model.BuildModel(cfg);
            model.StartModel();
            var ops = model.Executors.Where(x => x.Name.StartsWith("Op")).ToList();
            var away = new List<string>();
            foreach (var op in ops) op.BecameAvailable += r => { if (r.Location != "H") away.Add(r.Name + "@" + r.Location); };
            clock.AdvanceClock(cfg.MaxSimulationTime);
            var r = SimuLean.Results.RunResults.Capture(model);
            double busy = ops.Average(o => o.Utilization);
            return (busy, r.Find(SimuLean.Results.ResultScope.Element, "sink")[SimuLean.Results.ResultMetrics.Input], away);
        }
        var stay = Run(false);
        var back = Run(true);
        Check(stay.where.Any(), "without the option a member becomes free away from home");
        Check(!back.where.Any(), "with it a member becomes free only at home: " + string.Join(",", back.where.Take(3)));
        Check(back.busy > stay.busy, $"the walk back is busy time ({back.busy:F3} > {stay.busy:F3})");
        // the walks back (5–8 m at 1.2) saturate the two operators: fewer parts, but the line keeps working
        Check(back.done > 100 && back.done < stay.done, $"the line keeps working, slower ({back.done} vs {stay.done} done)");
    }

    static void TestStoppedStationKeepsNoResource()
    {
        // One specialist for two stations. B's first job holds him 0..6; A's patient arrives at 1 and waits for him; A
        // stops at 3 (off shift, Immediate) until 100. B's second patient arrives at 10.
        SimuLean.Serialization.SimulationConfig Model()
        {
            var c = new SimuLean.Serialization.SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 200 };
            SimuLean.Serialization.ElementConfig Src(string id, params string[] times)
            {
                var e = new SimuLean.Serialization.ElementConfig(id, "Source", id);
                e.Set("mode", "Schedule");
                e.Set("arrivalsTable", new Dictionary<string, List<string>>
                {
                    ["Time"] = new List<string>(times), ["Name"] = times.Select(_ => id).ToList(), ["Q"] = times.Select(_ => "1").ToList(),
                });
                return e;
            }
            SimuLean.Serialization.ElementConfig Station(string id, double time)
            {
                var e = new SimuLean.Serialization.ElementConfig(id, "MultiServer", id);
                e.Set("capacity", 1); e.Set("delayStrategy.strategyType", "Constant"); e.Set("delayStrategy.constantValue", time);
                e.Set("processBy.team", "staff");
                return e;
            }
            c.Elements.Add(Src("srcA", "1")); c.Elements.Add(Src("srcB", "0", "10"));
            c.Elements.Add(Station("A", 4)); c.Elements.Add(Station("B", 6));
            c.Elements.Add(new SimuLean.Serialization.ElementConfig("outA", "Sink", "outA"));
            c.Elements.Add(new SimuLean.Serialization.ElementConfig("outB", "Sink", "outB"));
            foreach (var (f, t) in new[] { ("srcA", "A"), ("srcB", "B"), ("A", "outA"), ("B", "outB") })
                c.Connections.Add(new SimuLean.Serialization.ConnectionConfig(f, t, "General"));
            var team = new SimuLean.Serialization.ResourceTeamConfig { Id = "staff", Name = "staff" };
            team.Members.Add(new SimuLean.Serialization.ResourceMemberConfig { Name = "Specialist" });
            c.ResourceTeams.Add(team);
            var shift = new SimuLean.Serialization.DowntimeConfig("offShift", "Timetable", "A");
            shift.Set("mode", "Immediate");
            shift.Set("rows", new List<SimuLean.Serialization.DowntimeIntervalSettings>
            {
                SimuLean.Serialization.DowntimeBuilder.IntervalOf("", new SimuLean.Downtime.DowntimeInterval(3, 97, ElementState.STOPPED)),
            });
            c.Downtimes.Add(shift);
            return c;
        }
        var clock = new SimClock(1);
        var model = new SimuLean.Headless.HeadlessModelFactory(clock);
        model.BuildModel(Model());
        var exits = new Dictionary<string, List<double>> { ["outA"] = new List<double>(), ["outB"] = new List<double>() };
        foreach (var sink in exits.Keys.ToList())
        {
            string s = sink;
            model.Find(s).ItemEntered += (el, it) => exits[s].Add(clock.GetSimulationTime());
        }
        model.StartModel();
        clock.AdvanceClock(200);
        Check(exits["outB"].Count == 2 && exits["outB"][1] == 16,
              $"B's second patient is served at once (10 + 6 = 16), the specialist not kept by the stopped A ({string.Join(", ", exits["outB"])})");
        Check(exits["outA"].Count == 1 && exits["outA"][0] == 104,
              $"A's patient is served when A runs again (100 + 4 = 104) ({string.Join(", ", exits["outA"])})");
    }

    static void TestWorkNodes()
    {
        SimuLean.Serialization.SimulationConfig Model(bool withWorkNodes)
        {
            var c = new SimuLean.Serialization.SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 100 };
            var table = new Dictionary<string, List<string>> { ["Time"] = new List<string> { "0", "50" }, ["Name"] = new List<string> { "src", "src" }, ["Q"] = new List<string> { "1", "1" } };
            var src = new SimuLean.Serialization.ElementConfig("src", "Source", "src");
            src.Set("mode", "Schedule"); src.Set("arrivalsTable", table);
            var st = new SimuLean.Serialization.ElementConfig("st", "MultiServer", "st");
            st.Set("capacity", 1); st.Set("delayStrategy.strategyType", "Constant"); st.Set("delayStrategy.constantValue", 10.0);
            st.Set("location", "st");
            if (withWorkNodes) st.Set("workNodes", new List<string> { "w1", "w2" });
            st.Set("processBy.team", "welders");
            st.Set("processBy.requirements", new List<SimuLean.Serialization.RequirementSettings> { SimuLean.Serialization.RequirementSettings.Of(2, "", "weld") });
            var sink = new SimuLean.Serialization.ElementConfig("sink", "Sink", "sink");
            c.Elements.Add(src); c.Elements.Add(st); c.Elements.Add(sink);
            c.Connections.Add(new SimuLean.Serialization.ConnectionConfig("src", "st", "General"));
            c.Connections.Add(new SimuLean.Serialization.ConnectionConfig("st", "sink", "General"));
            c.TravelMatrices.Add(new SimuLean.Serialization.TravelMatrixConfig { Id = "m", Entries = new List<SimuLean.Serialization.TravelMatrixEntryConfig> { SimuLean.Serialization.TravelMatrixEntryConfig.Of("home", "st", 10), SimuLean.Serialization.TravelMatrixEntryConfig.Of("home", "w1", 12), SimuLean.Serialization.TravelMatrixEntryConfig.Of("home", "w2", 14), SimuLean.Serialization.TravelMatrixEntryConfig.Of("st", "w1", 2), SimuLean.Serialization.TravelMatrixEntryConfig.Of("st", "w2", 2), SimuLean.Serialization.TravelMatrixEntryConfig.Of("w1", "w2", 3) } });
            var team = new SimuLean.Serialization.ResourceTeamConfig { Id = "welders", Name = "welders", Travel = SimuLean.Serialization.TravelKind.Matrix, Matrix = "m", HomeNode = "home", Speed = 1 };
            team.Members.Add(new SimuLean.Serialization.ResourceMemberConfig { Name = "w_a" });
            team.Members.Add(new SimuLean.Serialization.ResourceMemberConfig { Name = "w_b" });
            c.ResourceTeams.Add(team);
            return c;
        }
        (List<string> at, double firstDone) Run(bool withWorkNodes)
        {
            var clock = new SimClock(1);
            var model = new SimuLean.Headless.HeadlessModelFactory(clock);
            model.BuildModel(Model(withWorkNodes));
            double done = double.NaN;
            model.GetAllElements()["sink"].ItemEntered += (e, it) => { if (double.IsNaN(done)) done = clock.GetSimulationTime(); };
            model.StartModel();
            clock.AdvanceClock(30);
            var at = model.Executors.Select(x => x.Location).ToList();
            return (at, done);
        }
        var plain = Run(false);
        Check(plain.at.All(l => l == "st") && plain.firstDone == 20, $"no work nodes: both stand on the item point (at {string.Join(",", plain.at)}; done at {plain.firstDone} = walk 10 + 10)");
        var work = Run(true);
        Check(work.at.OrderBy(x => x).SequenceEqual(new[] { "w1", "w2" }), $"work nodes: one welder at each free work point (at {string.Join(",", work.at)})");
        Check(work.firstDone == 24, $"the process starts when both arrived: walk 14 (the farther point) + 10 = 24 (got {work.firstDone})");
        bool threw = false;
        try { var bad = Model(true); bad.Elements[1].Set("workNodes", new List<string> { "nowhere" }); new SimuLean.Headless.HeadlessModelFactory(new SimClock(1)).BuildModel(bad); }
        catch (ArgumentException) { threw = true; }
        Check(threw, "a work node that is not a location fails the build");
    }

    // Two home monitors (a team without travel) are handed out at the delivery desk and come back when the
    // patient enters the return desk after the home test (a Delay of 10). Patients arrive every 1: about two
    // patients per 10.1 time units get through; released at the end of the delivery, all of them would.
    // a member held with its item (release AtElement) is known, read-only, as travelling with it until it is released
    static void TestTravelingWithItsItem()
    {
        var c = new SimuLean.Serialization.SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 50 };
        var src = new SimuLean.Serialization.ElementConfig("src", "Source", "src");
        src.Set("mode", "Schedule");
        src.Set("arrivalsTable", new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>>
            { ["Time"] = new() { "0" }, ["Name"] = new() { "Patient" }, ["Q"] = new() { "1" } });
        var crew = new SimuLean.Serialization.ElementConfig("crew", "MultiServer", "crew");
        crew.Set("capacity", 1); crew.Set("delayStrategy.strategyType", "Constant"); crew.Set("delayStrategy.constantValue", 1.0);
        crew.Set("processBy.team", "paramedics");
        crew.Set("processBy.release", "AtElement");
        crew.Set("processBy.releaseAt", "done");
        var wait = new SimuLean.Serialization.ElementConfig("wait", "Delay", "wait");
        wait.Set("delayStrategy.strategyType", "Constant"); wait.Set("delayStrategy.constantValue", 10.0);
        var done = new SimuLean.Serialization.ElementConfig("done", "Queue", "done");
        done.Set("capacity", 10);
        c.Elements.Add(src); c.Elements.Add(crew); c.Elements.Add(wait); c.Elements.Add(done);
        foreach (var (f, t) in new[] { ("src", "crew"), ("crew", "wait"), ("wait", "done") })
            c.Connections.Add(new SimuLean.Serialization.ConnectionConfig(f, t, "General"));
        var team = new SimuLean.Serialization.ResourceTeamConfig { Id = "paramedics", Name = "paramedics" };
        team.Members.Add(new SimuLean.Serialization.ResourceMemberConfig { Name = "p1" });
        c.ResourceTeams.Add(team);
        var clock = new SimClock(1);
        var model = new SimuLean.Headless.HeadlessModelFactory(clock, enableLogging: false);
        model.BuildModel(c);
        model.StartModel();
        var member = model.Executors[0];
        var uses = ((SimuLean.Resources.IResourceUser)model.Find("crew")).Resources;
        clock.AdvanceClock(5);
        var with = uses.TravelingWith(member);
        Check(with != null && model.Find("wait").GetQueueLength() == 1, "held with the patient while it waits elsewhere");
        clock.AdvanceClock(20);
        Check(uses.TravelingWith(member) == null, "released where the patient arrives: travels with nothing");
    }

    static void TestReleaseAtElement()
    {
        (int done, double maxInUse) Run(string release)
        {
            var c = new SimuLean.Serialization.SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 200 };
            var src = new SimuLean.Serialization.ElementConfig("src", "Source", "src");
            src.Set("mode", "InterArrival");
            src.Set("interArrivalDistribution.strategyType", "Constant");
            src.Set("interArrivalDistribution.constantValue", 1.0);
            var q = new SimuLean.Serialization.ElementConfig("waiting", "Queue", "waiting");
            q.Set("capacity", 100000);
            var desk = new SimuLean.Serialization.ElementConfig("delivery", "MultiServer", "delivery");
            desk.Set("capacity", 5); desk.Set("delayStrategy.strategyType", "Constant"); desk.Set("delayStrategy.constantValue", 0.1);
            desk.Set("processBy.team", "devices");
            desk.Set("processBy.release", release);
            desk.Set("processBy.releaseAt", "return");
            var home = new SimuLean.Serialization.ElementConfig("home", "Delay", "home");
            home.Set("delayStrategy.strategyType", "Constant"); home.Set("delayStrategy.constantValue", 10.0);
            var ret = new SimuLean.Serialization.ElementConfig("return", "Queue", "return");
            ret.Set("capacity", 100000);
            c.Elements.Add(src); c.Elements.Add(q); c.Elements.Add(desk); c.Elements.Add(home); c.Elements.Add(ret);
            c.Elements.Add(new SimuLean.Serialization.ElementConfig("sink", "Sink", "sink"));
            foreach (var (f, t) in new[] { ("src", "waiting"), ("waiting", "delivery"), ("delivery", "home"), ("home", "return"), ("return", "sink") })
                c.Connections.Add(new SimuLean.Serialization.ConnectionConfig(f, t, "General"));
            var team = new SimuLean.Serialization.ResourceTeamConfig { Id = "devices", Name = "devices" };
            team.Members.Add(new SimuLean.Serialization.ResourceMemberConfig { Name = "poly1" });
            team.Members.Add(new SimuLean.Serialization.ResourceMemberConfig { Name = "poly2" });
            c.ResourceTeams.Add(team);
            var clock = new SimClock(1);
            var model = new SimuLean.Headless.HeadlessModelFactory(clock);
            model.BuildModel(c);
            model.StartModel();
            double maxInUse = 0;
            for (double t = 0.5; t <= 200; t += 0.5)
            {
                clock.AdvanceClock(t);
                maxInUse = Math.Max(maxInUse, model.Find("home").GetQueueLength());
            }
            return ((int)model.Find("sink").GetStatsInputCount(), maxInUse);
        }
        var (lent, inUse) = Run("AtElement");
        Check(lent >= 35 && lent <= 40, $"two devices for 10.1 each: about 2 patients per 10.1 over 200 ({lent})");
        Check(inUse <= 2, $"never more patients at home than devices ({inUse})");
        var (free, _) = Run("EndOfProcess");
        Check(free >= 185, $"released at the desk: no limit ({free})");
        bool failed = false;
        try
        {
            var c = new SimuLean.Serialization.SimulationConfig();
            var e = new SimuLean.Serialization.ElementConfig("d", "MultiServer", "d");
            e.Set("processBy.team", "t");
            e.Set("processBy.release", "AtElement");
            e.Set("processBy.releaseAt", "nowhere");
            c.Elements.Add(e);
            var tc = new SimuLean.Serialization.ResourceTeamConfig { Id = "t", Name = "t" };
            tc.Members.Add(new SimuLean.Serialization.ResourceMemberConfig { Name = "m" });
            c.ResourceTeams.Add(tc);
            new SimuLean.Headless.HeadlessModelFactory(new SimClock(1)).BuildModel(c);
        }
        catch (FormatException) { failed = true; }
        Check(failed, "an unknown release element fails the build");
    }

    // The home-monitor model of #66 with a cancellation: the delivery desk sends every other patient (round robin) to a
    // 'cancelled' sink instead of home. A device lent to a cancelled patient comes back when the patient leaves the model —
    // it used to stay HELD for good, and the desk ran out of devices after two cancellations.
    // With 'through', a cancelled patient passes that element before the sink, still with the device.
    static SimuLean.Serialization.SimulationConfig CancelModel(bool cancel, string through = null)
    {
        var c = new SimuLean.Serialization.SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 200 };
        var src = new SimuLean.Serialization.ElementConfig("src", "Source", "src");
        src.Set("mode", "InterArrival");
        src.Set("interArrivalDistribution.strategyType", "Constant");
        src.Set("interArrivalDistribution.constantValue", 1.0);
        var q = new SimuLean.Serialization.ElementConfig("waiting", "Queue", "waiting");
        q.Set("capacity", 100000);
        var desk = new SimuLean.Serialization.ElementConfig("delivery", "MultiServer", "delivery");
        desk.Set("capacity", 5); desk.Set("delayStrategy.strategyType", "Constant"); desk.Set("delayStrategy.constantValue", 0.1);
        desk.Set("processBy.team", "devices");
        desk.Set("processBy.release", "AtElement");
        desk.Set("processBy.releaseAt", "return");
        if (cancel) desk.Set("outputStrategy.strategyType", "RoundRobin");
        var home = new SimuLean.Serialization.ElementConfig("home", "Delay", "home");
        home.Set("delayStrategy.strategyType", "Constant"); home.Set("delayStrategy.constantValue", 10.0);
        var ret = new SimuLean.Serialization.ElementConfig("return", "Queue", "return");
        ret.Set("capacity", 100000);
        c.Elements.Add(src); c.Elements.Add(q); c.Elements.Add(desk); c.Elements.Add(home); c.Elements.Add(ret);
        c.Elements.Add(new SimuLean.Serialization.ElementConfig("sink", "Sink", "sink"));
        c.Elements.Add(new SimuLean.Serialization.ElementConfig("cancelled", "Sink", "cancelled"));
        var links = new List<(string, string)> { ("src", "waiting"), ("waiting", "delivery"), ("delivery", "home") };
        if (cancel) links.Add(("delivery", through ?? "cancelled"));
        if (through != null)
        {
            var on = SimuLean.Serialization.ConfigCloner.DeepClone(home);
            on.Id = on.Name = through;
            c.Elements.Add(on);
            links.Add((through, "cancelled"));
        }
        links.AddRange(new[] { ("home", "return"), ("return", "sink") });
        foreach (var (f, t) in links) c.Connections.Add(new SimuLean.Serialization.ConnectionConfig(f, t, "General"));
        var team = new SimuLean.Serialization.ResourceTeamConfig { Id = "devices", Name = "devices" };
        team.Members.Add(new SimuLean.Serialization.ResourceMemberConfig { Name = "poly1" });
        team.Members.Add(new SimuLean.Serialization.ResourceMemberConfig { Name = "poly2" });
        c.ResourceTeams.Add(team);
        return c;
    }

    static void TestReleaseWhenItemLeavesModel()
    {
        var clock = new SimClock(1);
        var model = new SimuLean.Headless.HeadlessModelFactory(clock);
        model.BuildModel(CancelModel(true));
        model.StartModel();
        int heldWithoutPatient = 0;
        for (double t = 0.5; t <= 200; t += 0.5)
        {
            clock.AdvanceClock(t);
            // every device in use is with a patient at the desk or at home
            int inUse = model.Executors.Count(m => !m.IsAvailable);
            int patients = model.Find("home").GetQueueLength() + model.Find("delivery").GetQueueLength();
            if (inUse > patients) heldWithoutPatient++;
        }
        double returned = model.Find("sink").GetStatsInputCount(), cancelled = model.Find("cancelled").GetStatsInputCount();
        // a returned patient takes a device for 10.1, a cancelled one for 0.1: two devices serve about 2 patients per 5.1
        Check(cancelled >= 30 && returned >= 30, $"cancelled patients give their device back: {returned} returned, {cancelled} cancelled");
        Check(heldWithoutPatient == 0, $"no device stays HELD without its patient ({heldWithoutPatient} samples)");
        var r = SimuLean.Results.RunResults.Capture(model);
        Check(!r.Info.Deadlocked, "no deadlock");

        // validate: the cancellation is a way out of the desk that does not pass the release element
        var lines = SimuLean.Optimization.Study.ReleasesOffSomePath(CancelModel(true, "leaving"));
        Check(lines.Count == 1 && lines[0].Contains("'delivery'") && lines[0].Contains("'return'") && lines[0].Contains("(delivery → leaving → cancelled)"),
              $"validate warns of the way that skips the release element ({string.Join(" | ", lines)})");
        Check(SimuLean.Optimization.Study.ReleasesOffSomePath(CancelModel(false)).Count == 0, "every way passes the release element: no warning");
        // several stations with one way out that skips it: one warning, with how many and one of the ways
        SimuLean.Serialization.SimulationConfig Desks(int n, bool ownReturn, bool ownEnd)
        {
            var c = CancelModel(true, "leaving");
            for (int i = 2; i <= n; i++)
            {
                var desk = SimuLean.Serialization.ConfigCloner.DeepClone(c.Elements.Find(e => e.Id == "delivery"));
                desk.Id = desk.Name = "delivery" + i;
                string back = ownReturn ? "return" + i : "return", end = ownEnd ? "lost" + i : "leaving";
                desk.Set("processBy.releaseAt", back);
                c.Elements.Add(desk);
                if (ownReturn) { c.Elements.Add(new SimuLean.Serialization.ElementConfig(back, "Queue", back)); c.Connections.Add(new SimuLean.Serialization.ConnectionConfig(back, "sink", "General")); }
                if (ownEnd) c.Elements.Add(new SimuLean.Serialization.ElementConfig(end, "Queue", end));   // and there they stay
                foreach (var (f, t) in new[] { ("waiting", desk.Id), (desk.Id, back), (desk.Id, end) }) c.Connections.Add(new SimuLean.Serialization.ConnectionConfig(f, t, "General"));
            }
            return c;
        }
        foreach (var (ownReturn, ownEnd) in new[] { (false, false), (true, false), (false, true) })
        {
            lines = SimuLean.Optimization.Study.ReleasesOffSomePath(Desks(7, ownReturn, ownEnd));
            Check(lines.Count == 1 && lines[0].StartsWith("7 stations ('delivery', 'delivery2'") && lines[0].Contains("and 2 more") && lines[0].Contains("'return'") && lines[0].Contains("→ cancelled"),
                  $"seven stations, one cause, one warning ({string.Join(" | ", lines)})");
        }
        lines = SimuLean.Optimization.Study.ReleasesOffSomePath(Desks(2, true, true));
        Check(lines.Count == 2 && lines.All(l => l.Contains("releases its processBy members at")), $"two causes: one warning each ({string.Join(" | ", lines)})");
        var check = new SimuLean.Optimization.Study(CancelModel(true, "leaving")) { Threads = 1 }.Check();
        Check(check.Ok && check.Warnings.Exists(w => w.Contains("releases its processBy members at 'return'")),
              $"simulean_validate lists it as a warning ({string.Join(" | ", check.Warnings)})");
    }

    static void TestASinkRightAfterTheStationHoldsNobody()
    {
        List<string> Told(SimuLean.Serialization.SimulationConfig c) => SimuLean.Optimization.Study.ReleasesOffSomePath(c);
        Check(Told(CancelModel(true)).Count == 0, "the device is free as the cancelled patient leaves the desk: " + string.Join(" | ", Told(CancelModel(true))));
        // beside such a sink, a way that does hold them is still found, and it is the example
        var both = CancelModel(true, "leaving");
        both.Elements.Add(new SimuLean.Serialization.ElementConfig("gone", "Sink", "gone"));
        both.Connections.Insert(0, new SimuLean.Serialization.ConnectionConfig("delivery", "gone", "General"));
        var lines = Told(both);
        Check(lines.Count == 1 && lines[0].Contains("(delivery → leaving → cancelled)"), "the example is a way that holds them: " + string.Join(" | ", lines));
        // walking to the sink, the patient keeps the device on the way
        var walks = CancelModel(true);
        walks.Elements.Find(e => e.Id == "delivery").Set("walkBy.speed", 1.0);
        lines = Told(walks);
        Check(lines.Count == 1 && lines[0].Contains("(delivery → cancelled)"), "held while it walks there: " + string.Join(" | ", lines));
    }

    // A station asking for more members at a time than its team has took its first item and never served it, in silence.
    static void TestWorkAskingForMoreMembersThanTheTeamHas()
    {
        SimuLean.Serialization.SimulationConfig Model((int count, string query)[] asks, bool ownTeam = false)
        {
            var c = new SimuLean.Serialization.SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 50 };
            var src = new SimuLean.Serialization.ElementConfig("src", "Source", "src");
            src.Set("mode", "InterArrival");
            src.Set("interArrivalDistribution.strategyType", "Constant");
            src.Set("interArrivalDistribution.constantValue", 5.0);
            var st = new SimuLean.Serialization.ElementConfig("draw", "MultiServer", "draw");
            st.Set("delayStrategy.strategyType", "Constant"); st.Set("delayStrategy.constantValue", 1.0);
            st.Set("processBy.team", "nurses");
            st.Set("processBy.requirements", asks.Select(a => SimuLean.Serialization.RequirementSettings.Of(a.count, a.query)).ToList());
            c.Elements.Add(src); c.Elements.Add(st);
            c.Elements.Add(new SimuLean.Serialization.ElementConfig("sink", "Sink", "sink"));
            c.Connections.Add(new SimuLean.Serialization.ConnectionConfig("src", "draw"));
            c.Connections.Add(new SimuLean.Serialization.ConnectionConfig("draw", "sink"));
            var team = new SimuLean.Serialization.ResourceTeamConfig { Id = "nurses", Name = "nurses" };
            team.Members.Add(new SimuLean.Serialization.ResourceMemberConfig { Name = "n1", Properties = new List<string> { "skill = 'a'" } });
            team.Members.Add(new SimuLean.Serialization.ResourceMemberConfig { Name = "n2", Properties = new List<string> { "skill = 'b'" } });
            c.ResourceTeams.Add(team);
            if (ownTeam) st.Set("processBy.requirements[0].team", "nurses");   // named by the requirement, not taken from the use
            return c;
        }
        (List<string> warnings, double served) RunOf(SimuLean.Serialization.SimulationConfig c)
        {
            var clock = new SimClock(1);
            var model = new SimuLean.Headless.HeadlessModelFactory(clock);
            model.BuildModel(c); model.StartModel(); clock.AdvanceClock(50);
            var r = SimuLean.Results.RunResults.Capture(model);
            return (r.Info.Warnings.Select(w => w.Text).Where(w => w.Contains("its work never starts")).ToList(), model.Find("sink").GetStatsInputCount());
        }
        foreach (var (asks, what) in new[]
        {
            (new[] { (3, "") }, "needs 3 members of team 'nurses' at a time and the team has 2"),
            (new[] { (2, ""), (1, "") }, "needs 3 members of team 'nurses' at a time and the team has 2"),
            (new[] { (2, "skill == 'a'") }, "needs 2 members of team 'nurses' with 'skill == 'a'' at a time and the team has 1"),
        })
        {
            var (warnings, served) = RunOf(Model(asks));
            Check(served == 0 && warnings.Count == 1 && warnings[0].Contains("'draw'") && warnings[0].Contains(what), $"the run says '{what}' ({string.Join(" | ", warnings)}; served {served})");
            var check = new SimuLean.Optimization.Study(Model(asks)) { Threads = 1 }.Check();
            Check(check.Ok && check.Warnings.Exists(w => w.Contains(what)), $"validate too, as a warning ({string.Join(" | ", check.Warnings)})");
        }
        var named = RunOf(Model(new[] { (2, "skill == 'a'") }, ownTeam: true));
        Check(named.served == 0 && named.warnings.Count == 1 && named.warnings[0].Contains("with 'skill == 'a''"), $"a requirement that names its team too ({string.Join(" | ", named.warnings)})");
        foreach (var asks in new[] { new[] { (2, "") }, new[] { (1, "skill == 'a'"), (1, "skill == 'b'") }, new[] { (1, "tasks >= 0") } })
        {
            var (warnings, served) = RunOf(Model(asks));
            Check(warnings.Count == 0 && served >= 9, $"enough members: no warning ({string.Join(" | ", warnings)}; served {served})");
        }
    }

    // A requirement query with '||' was read as 'field == value' and compared the member's field with the literal text
    // "'a' || skill == 'b'": no member matched and the job waited for ever. It is a build error naming the query (validate
    // lists it); an unknown member field too. In a list of items the same condition is an expression, so OR works there.
    static void TestRequirementQueryThatMatchesNothingFails()
    {
        SimuLean.Serialization.SimulationConfig Model(string query)
        {
            var c = new SimuLean.Serialization.SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 50 };
            var src = new SimuLean.Serialization.ElementConfig("src", "Source", "src");
            src.Set("mode", "InterArrival");
            src.Set("interArrivalDistribution.strategyType", "Constant");
            src.Set("interArrivalDistribution.constantValue", 5.0);
            var st = new SimuLean.Serialization.ElementConfig("clean", "MultiServer", "clean");
            st.Set("delayStrategy.strategyType", "Constant"); st.Set("delayStrategy.constantValue", 1.0);
            st.Set("processBy.team", "staff");
            st.Set("processBy.requirements", new List<SimuLean.Serialization.RequirementSettings> { SimuLean.Serialization.RequirementSettings.Of(1, query) });
            c.Elements.Add(src); c.Elements.Add(st);
            c.Elements.Add(new SimuLean.Serialization.ElementConfig("sink", "Sink", "sink"));
            c.Connections.Add(new SimuLean.Serialization.ConnectionConfig("src", "clean"));
            c.Connections.Add(new SimuLean.Serialization.ConnectionConfig("clean", "sink"));
            var team = new SimuLean.Serialization.ResourceTeamConfig { Id = "staff", Name = "staff" };
            team.Members.Add(new SimuLean.Serialization.ResourceMemberConfig { Name = "c1", Properties = new List<string> { "skill = 'a'", "pool_c = 1" } });
            team.Members.Add(new SimuLean.Serialization.ResourceMemberConfig { Name = "c2", Properties = new List<string> { "skill = 'b'", "pool_c = 1" } });
            c.ResourceTeams.Add(team);
            return c;
        }
        string BuildError(string query)
        {
            try { new SimuLean.Headless.HeadlessModelFactory(new SimClock(1)).BuildModel(Model(query)); return null; }
            catch (FormatException e) { return e.Message; }
        }
        foreach (string bad in new[] { "skill == 'a' || skill == 'b'", "skill == 'a' && pool_c == 1", "skil == 'a'" })
        {
            string error = BuildError(bad);
            Check(error != null && error.Contains("'clean'") && error.Contains(bad), $"'{bad}' fails the build naming the station and the query ({error})");
            var check = new SimuLean.Optimization.Study(Model(bad)) { Threads = 1 }.Check();
            Check(!check.Ok && check.Errors.Exists(e => e.Contains(bad)), $"'{bad}': simulean_validate gives an error naming it ({string.Join(" | ", check.Errors)})");
        }
        Check((BuildError("skill == 'a' || skill == 'b'") ?? "").Contains("pool_c = 1"), "the error says how to ask for either of two kinds");
        foreach (string good in new[] { "skill == 'a'", "pool_c == 1", "skill == 'a || b'", "skill != b" })
            Check(BuildError(good) == null, $"'{good}' builds ({BuildError(good)})");
        // the members marked by a property: both serve
        var clock = new SimClock(1);
        var model = new SimuLean.Headless.HeadlessModelFactory(clock);
        model.BuildModel(Model("pool_c == 1"));
        model.StartModel();
        clock.AdvanceClock(50);
        Check(model.Find("sink").GetStatsInputCount() >= 9, $"the pooled members serve ({model.Find("sink").GetStatsInputCount()})");

        // in a list of items, the condition with '||' is one expression over the entry
        var spec = SimuLean.Collections.ListQuerySpec.Decode("kind == 'a' || kind == 'b'; prio > 1");
        Check(spec.conditions.Count == 2 && SimuLean.Collections.ListQuerySpec.IsExpression(spec.conditions[0].field)
              && spec.conditions[0].field == "kind == 'a' || kind == 'b'" && spec.conditions[1].field == "prio",
              $"a list condition with '||' is an expression, the next condition a field ({string.Join("; ", spec.conditions.Select(x => x.field + " " + x.op + " " + x.value))})");
    }
}
