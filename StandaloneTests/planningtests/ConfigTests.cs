// The planner as a setting of a team: built from the model, offered by the catalog, varied by a study and an optimiser.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimuLean.Data;
using SimuLean.Headless;
using SimuLean.Optimization;
using SimuLean.Planning;
using SimuLean.Resources;
using SimuLean.Results;
using SimuLean.Rules;
using SimuLean.Serialization;

/// <summary>Gives the oldest task to the last free member that may do it: not what the batch does.</summary>
public sealed class LastFirstForTest : IFleetPlanner
{
    [RuleParameter(Min = 1)] public int AtMost = 100;
    public void StartRun(PlannerRun run) { }
    public FleetPlan Plan(FleetSnapshot s)
    {
        var plan = new FleetPlan();
        var free = s.Members.Where(m => m.State == PlanMemberState.Free).Reverse().ToList();
        foreach (var t in s.Tasks)
        {
            var m = free.Find(x => t.Eligible.Contains(x.Id));
            if (m == null || plan.Members.Count >= AtMost) continue;
            plan.Give(m.Id, t.Id);
            free.Remove(m);
        }
        return plan;
    }
}

/// <summary>Plans as the batch does until the clock says otherwise.</summary>
public sealed class FailsForTest : IFleetPlanner
{
    [RuleParameter] public double After = 1e9;
    public void StartRun(PlannerRun run) { }
    public FleetPlan Plan(FleetSnapshot s) => s.Now >= After ? throw new InvalidOperationException("no more ideas") : new OptimalAssignment().Plan(s);
}

static partial class Program
{
    static SimulationConfig Planned(string planner, int seed = 4, Action<ResourceTeamConfig> set = null)
    {
        var c = Shop(seed, true, 2000);
        foreach (var t in c.ResourceTeams) { t.Planner = planner; t.LongestWait = 1e6; set?.Invoke(t); }
        return c;
    }

    // A file of registered programs of its own while the test runs.
    static void WithRegistry(Action test, params PlannerProgram[] programs)
    {
        string folder = Path.Combine(Path.GetTempPath(), "simulean-planners-" + Guid.NewGuid().ToString("N"));
        PlannerRegistry.FileInstead = Path.Combine(folder, "planners.json");
        try
        {
            foreach (var p in programs) PlannerRegistry.Add(p);
            test();
        }
        finally
        {
            PlannerRegistry.FileInstead = null;
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    static void TestConfiguredPlanner() => WithRegistry(() =>
    {
        string batch = Results(Shop(4, true, 2000), null);
        Same(Results(Planned(nameof(OptimalAssignment)), null), batch, "a class");
        // one that decides otherwise: a planner lost on the way would show
        var own = Planned(nameof(LastFirstForTest), 4, t => t.PlannerParameters = new List<PropertySettings> { PropertySettings.Number("AtMost", 1) });
        string by = Results(own, null);
        Check(by != batch && by == Results(Shop(4, true, 2000), () => new LastFirstForTest { AtMost = 1 }) && by != Results(Planned(nameof(LastFirstForTest)), null), "one of its own, with its parameter");
        Same(Results(ConfigJson.Deserialize(ConfigJson.Serialize(own)), null), by, "through JSON");
        using (var f = new SimuLean.Headless.HeadlessModelFactory(new SimuLean.SimClock(4), enableLogging: false))
        {
            f.BuildModel(Planned("good"));
            f.StartModel();
            f.Clock.AdvanceClock(2000);
            var planning = (FleetPlanning)f.Teams["amr"].Planning;
            Check(planning.Name == "good" && planning.Plans > 20 && planning.LongestWait == 1e6 && PlannerProcesses.Count == 1, $"a program of this machine, one for the two teams ({planning.Plans} plans)");
        }
        EndAll();

        var hourly = Planned(nameof(OptimalAssignment), 4, t => { t.Units = ResourceUnits.Physical; t.BatchPeriod = 120; t.LongestWait = 600; }).ResourceTeams[0];
        var units = ResourceBuild.InModelUnits(hourly, 60);
        Check(units.LongestWait == 10 && units.BatchPeriod == 2, "times in seconds");
    }, Other("good"));

    static void TestConfiguredWrongly() => WithRegistry(() =>
    {
        void Bad(string part, Action<ResourceTeamConfig> set, string planner = nameof(OptimalAssignment))
        {
            var e = Fails<Exception>(() => Build(Planned(planner, 4, set), out _), part);
            if (e != null) Check(e.Message.Contains(part) && e.Message.Contains("amr") && e.Message.Contains(planner), $"names '{part}': {e.Message}");
        }
        Bad("longestWait", t => t.LongestWait = 0);
        Bad("assignmentRule", t => t.AssignmentRule = nameof(Far));
        Bad("on this machine", null, "milp_of_somebody_else");
        Bad("no parameter 'Wieght'", t => t.PlannerParameters = new List<PropertySettings> { PropertySettings.Number("Wieght", 1) }, nameof(NearestForTest));
        Check(Fails<PlannerException>(() => Build(Planned("milp_of_somebody_else"), out _), "not on this machine") != null, "told apart from a mistake in the model");
        var other = Planned("milp_of_somebody_else", 4, t => { t.Assignment = AssignmentMode.TaskFirst; t.LongestWait = 0; });
        Check(Build(other, out _).Teams["amr"].Planning == null, "not used without a batch");
    });

    static void TestPlannerAsFactor() => WithRegistry(() =>
    {
        var model = Planned(nameof(NearestForTest));
        var keys = ModelParameterCatalog.ForAll(model, ParameterScope.Team, "amr");
        Check(keys.Single(k => k.Key == "planner").IsText && keys.Single(k => k.Key == "planner").CurrentText == nameof(NearestForTest), "its name, a text");
        Check(keys.Single(k => k.Key == "plannerParameters.Weight").Current == 2 && keys.Any(k => k.Key == "longestWait"), "the parameters of a class at their own values");
        Check(ModelParameterCatalog.ForAll(Shop(4, true), ParameterScope.Team, "amr").Single(k => k.Key == "planner").CurrentText == "", "offered too while there is none");
        var foreignKeys = ModelParameterCatalog.ForAll(Planned("milp_of_somebody_else", 4, t => t.PlannerParameters = new List<PropertySettings> { PropertySettings.Number("gap", 0.1) }), ParameterScope.Team, "amr");
        Check(foreignKeys.Single(k => k.Key == "plannerParameters.gap").Current == 0.1, "a program's: those the model gives");

        var none = new Study(Shop(4, true)).Factor("team:amr.planner", "", nameof(NearestForTest)).Factor("team:amr.plannerParameters.Weight", "1", "2").Metric("moved", "sink.input");
        Check(none.Validate()?.Contains("once the team of the model itself names it") == true, "how to vary them: " + none.Validate());
        var misspelt = new Study(Planned(nameof(NearestForTest))).Factor("team:amr.plannerParameters.Wieght", "1", "2").Metric("moved", "sink.input");
        Check(misspelt.Validate()?.Contains("plannerParameters.Weight") == true, "a typo: " + misspelt.Validate());
        // those of a planner the model names and does not use: another one takes only the ones it has
        var unused = Planned("", 4, t => { t.Assignment = AssignmentMode.TaskFirst; t.PlannerParameters = new List<PropertySettings> { PropertySettings.Number("Weight", 0.5) }; t.PlannerParametersOf = nameof(NearestForTest); });
        var turned = new Study(unused).Factor("team:amr.assignment", "Batch").Factor("team:amr.planner", nameof(OptimalAssignment)).Metric("moved", "sink.input").Run().Runs;
        Check(turned.Count == 1 && turned.All(r => r.Error == null), string.Join("; ", turned.Select(r => r.Error)));

        Study Compare(params string[] planners)
        {
            var c = Shop(4, true, 2000);
            foreach (var t in c.ResourceTeams) t.LongestWait = 1e6;
            return new Study(c) { Threads = 2, Replications = 2 }.Factor("team:amr.planner", planners).Metric("moved", "sink.input").Metric("empty", "team:amr.distance_empty");
        }
        var study = Compare("", nameof(OptimalAssignment));
        Check(study.Validate() == null && study.CurrentLevel("team:amr.planner") == "", "a study of it: " + study.Validate());
        var runs = study.Run().Runs;
        Check(runs.Count == 4 && runs.All(r => r.Error == null), string.Join("; ", runs.Select(r => r.Error)));
        var by = runs.GroupBy(r => r.Replication).ToList();
        Check(by.All(g => g.Select(r => r.Metrics["empty"]).Distinct().Count() == 1 && g.First().Metrics["empty"] > 0), "the batch written as a planner: the same in every replication");

        // two planners with parameters of their own, and none: each takes those it has
        string foundBefore = ConfigJson.Serialize(model);
        ModelParameterCatalog.ForAll(model, ParameterScope.Team, "amr");
        Check(ConfigJson.Serialize(model) == foundBefore && model.ResourceTeams[0].PlannerParameters == null, "the catalog changes nothing in the model");
        Study Two(string first, params PropertySettings[] given)
        {
            var c = Planned(first, 4, t => t.PlannerParameters = given.Length > 0 ? given.ToList() : null);
            return new Study(c) { Threads = 2, Replications = 1 }.Metric("empty", "team:amr.distance_empty");
        }
        foreach (var given in new[] { new PropertySettings[0], new[] { PropertySettings.Number("AtMost", 1) } })
        {
            var two = Two(nameof(LastFirstForTest), given).Factor("team:amr.planner", nameof(LastFirstForTest), nameof(OptimalAssignment), "").Run().Runs;
            Check(two.Count == 3 && two.All(r => r.Error == null), string.Join("; ", two.Select(r => r.Error)));
            Check(two[0].Metrics["empty"] != two[1].Metrics["empty"], "and it is another decision");
        }
        foreach (bool plannerFirst in new[] { true, false })   // in whichever order the factors are written
        {
            var s = Two(nameof(LastFirstForTest));
            if (plannerFirst) s.Factor("team:amr.planner", nameof(LastFirstForTest), nameof(OptimalAssignment));
            s.Factor("team:amr.plannerParameters.AtMost", "1", "100");
            if (!plannerFirst) s.Factor("team:amr.planner", nameof(LastFirstForTest), nameof(OptimalAssignment));
            var four = s.Run().Runs;
            Check(four.Count == 4 && four.All(r => r.Error == null) && four.Select(r => r.Metrics["empty"]).Distinct().Count() == 3, "its parameter moves its own runs only: " + string.Join("; ", four.Select(r => r.Error ?? r.Metrics["empty"].ToString())));
        }
        var typo = Two(nameof(LastFirstForTest), PropertySettings.Number("AtMots", 1)).Factor("team:amr.planner", nameof(LastFirstForTest), "").Run().Runs;
        // (the other team keeps the planner, so without one here it is the one that says so)
        Check(typo.Count == 2 && typo.All(r => r.Error?.Contains("AtMots") == true) && typo.Count(r => r.Error.Contains("'amr'")) == 1, "one the model's own planner does not have is still an error: " + string.Join("; ", typo.Select(r => r.Error ?? "ran")));
        PlannerRegistry.Add(Other("good"));
        var program = Two("good", PropertySettings.Number("weight", 2)).Factor("team:amr.planner", "good", nameof(LastFirstForTest)).Run().Runs;
        Check(program.All(r => r.Error == null), "a program's: " + string.Join("; ", program.Select(r => r.Error)));
        var toProgram = Two(nameof(LastFirstForTest), PropertySettings.Number("AtMost", 1)).Factor("team:amr.planner", "good", nameof(LastFirstForTest)).Run().Runs;
        Check(toProgram.All(r => r.Error == null), "and for a program: " + string.Join("; ", toProgram.Select(r => r.Error)));
        Check(PlannerProcesses.Count > 0, "programs kept ready");
        ExternalPlanner.CloseUnused();
        Check(PlannerProcesses.Count == 0, "closed, and ended when the call returns");

        // one this machine does not have: accepted as a level, told by its run
        var foreign = Compare("", "milp_of_somebody_else");
        Check(foreign.Validate() == null, "the machine that runs it may have it: " + foreign.Validate());
        var ran = foreign.Run().Runs;
        Check(ran.Count(r => r.Error == null) == 2 && ran.Count(r => r.Error != null && r.Error.StartsWith("PlannerException: ") && r.Error.Contains("on this machine")) == 2, "the runs without it are the others");
    });

    static void TestPlannerInResults() => WithRegistry(() =>
    {
        // a folder of its own: the files of its kind beside a script count as its source
        string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "simulean-planner-" + Guid.NewGuid().ToString("N"))).FullName;
        string script = Path.Combine(folder, "script.txt");
        File.WriteAllText(script, "one\r\ntwo\n");
        try
        {
            PlannerRegistry.Add(Other("good", script));
            foreach (bool kept in new[] { true, false })
            {
                var c = Shop(4, true, 2000);
                foreach (var t in c.ResourceTeams) t.LongestWait = 1e6;
                var set = new Study(c) { Threads = 2, Replications = 1, RecordStatistics = kept }.Factor("team:amr.planner", "", nameof(OptimalAssignment), "good")
                    .Metric("plans", "team:amr.plans").Metric("outside", "team:amr.served_outside_plan").Run();
                Check(set.Runs.All(r => r.Error == null), string.Join("; ", set.Runs.Select(r => r.Error)));
                Check(set.Runs[0].Metrics["plans"] == 0 && set.Runs[0].Planners.Count == 0, "a team without one: no plans, in a study that compares it");
                Check(set.Runs[1].Metrics["plans"] > 20 && set.Runs[2].Metrics["plans"] == set.Runs[1].Metrics["plans"] && set.Runs[1].Metrics["outside"] == 0, "plans asked for");
                var own = set.Runs[1].Planners.Single();
                var program = set.Runs[2].Planners.Single();
                Check(own.Team == "amr" && own.Planner == nameof(OptimalAssignment) && own.SolvingSeconds > 0, "a class: whose, which, its cost");
                Check(program.Planner == "good" && program.Version.Length > 0 && program.SourceHash.Length == 8 && program.SolvingSeconds > 0, $"a program: its version and its files ({program.Version}, {program.SourceHash})");
                if (kept) Check(set.Runs[2].Results.Objects.All(o => o.Metrics.All(m => !m.Key.Contains("solving"))), "a cost, not a statistic");

                var back = ResultSetJson.FromJson((Dictionary<string, object>)SimuLean.Data.MiniJson.Parse(SimuLean.Data.MiniJson.Serialize(ResultSetJson.ToJson(set))));
                string Rows(ResultSet s) => string.Join("\n", s.PlannersTable().Rows.Select(r => string.Join("|", r)));
                Check(Rows(back) == Rows(set) && set.PlannersTable().RowCount == 2 && (back.Runs[2].Results?.Info.Planners.Count ?? 1) == 1, "through JSON");
                Check(set.Tables().Any(t => t.Name == "planners") && Rows(ResultSet.Compare(new[] { set })) == Rows(set), "in the tables, compared sets too");
                var answer = (List<object>)StudySpec.Answer(set, false, null)["scenarios"];
                var told = ((List<object>)((Dictionary<string, object>)answer[2])["planners"]).Cast<Dictionary<string, object>>().Single();
                Check((string)told["planner"] == "good" && (string)told["source"] == program.SourceHash && told.ContainsKey(ResultMetrics.Plans) == kept
                      && !((Dictionary<string, object>)answer[0]).ContainsKey("planners"), "in a study's answer, where there is one");
            }
            string before = Other("good", script).SourceHash();
            File.WriteAllText(script, "one\ntwo\n");
            Check(Other("good", script).SourceHash() == before, "line ends do not count");
            File.WriteAllText(script, "one\ntwo!\n");
            Check(Other("good", script).SourceHash() != before && Other("good").SourceHash() != before, "its text does");
            // a compiled solver given a data file: another build of it is another planner
            string solver = Path.Combine(folder, "solver.exe");
            File.WriteAllText(solver, "build 1");
            var compiled = new PlannerProgram { Name = "solver", Executable = solver, Arguments = { script } };
            string first = compiled.SourceHash();
            File.WriteAllText(solver, "build 2");
            Check(compiled.SourceHash() != first, "so does its executable");
            compiled.Folder = folder;
            PlannerRegistry.Add(compiled);
            File.Delete(solver);
            var gone = Fails<PlannerException>(() => Build(Planned("solver"), out _), "not on this machine");
            Check(gone != null && gone.Message.Contains("solver.exe") && !gone.Message.Contains(folder), "a run's error does not tell where it was: " + gone?.Message);

            // a class's source, from the user's folder; one that cannot be read fails no run
            string sources = SimuLean.Rules.ChoiceRules.SourceFolder;
            try
            {
                SimuLean.Rules.ChoiceRules.SourceFolder = folder;
                File.WriteAllText(Path.Combine(folder, nameof(NearestForTest) + ".cs"), "class NearestForTest { }");
                Check(new FleetPlanning(new NearestForTest(), null, 1).SourceHash == SimuLean.Rules.ChoiceRules.SourceHash(typeof(NearestForTest)), "a class has the hash of a rule");
                string busy = Path.Combine(folder, "Other.cs");
                using (var held = new FileStream(busy, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                    Check(new FleetPlanning(new FailsForTest(), null, 1).SourceHash == null, "its folder in use: not known");
            }
            finally { SimuLean.Rules.ChoiceRules.SourceFolder = sources; }

            // two teams of one name are two in the answer
            var twins = Planned(nameof(OptimalAssignment));
            foreach (var t in twins.ResourceTeams) t.Name = "same";
            var alike = new Study(twins) { Threads = 1, Replications = 1 }.Metric("moved", "sink.input").Run();
            if (alike.Runs[0].Error == null)
            {
                var entries = (List<object>)((Dictionary<string, object>)((List<object>)StudySpec.Answer(alike, false, null)["scenarios"])[0])["planners"];
                Check(entries.Count == 2 && entries.Cast<Dictionary<string, object>>().Select(e => Convert.ToDouble(e[ResultMetrics.Plans])).Distinct().Count() == 2, "each with its own plans");
            }
            else Check(alike.Runs[0].Error.Contains("same"), alike.Runs[0].Error);

            // a run made to fit its times gives the process back: with one process, the second would find none
            var only = Other("good"); only.Name = "only"; only.MaxProcesses = 1;
            PlannerRegistry.Add(only);
            for (int i = 0; i < 2; i++)
                Check(SimuLean.Stochastics.Fitting.RunData.Collect(Planned("only"), "sink", SimuLean.Stochastics.Fitting.RunQuantity.InterArrival, 500, 1).Count > 0, "times collected");
            ExternalPlanner.CloseUnused();
            Check(PlannerProcesses.Count == 0, "none left lent");
        }
        finally { EndAll(); Directory.Delete(folder, true); }
    });

    static void TestLastPlanTold()
    {
        // everything that waits to the first free member, in the order it was asked for
        FleetPlan ToOne(FleetSnapshot s)
        {
            var plan = new FleetPlan();
            var free = s.Members.FirstOrDefault(m => m.State == PlanMemberState.Free);
            if (free != null) foreach (var t in s.Tasks) if (t.Eligible.Contains(free.Id)) plan.Give(free.Id, t.Id);
            return plan;
        }
        SimulationConfig Model() => Planned(nameof(OptimalAssignment));
        void Plan(HeadlessModelFactory g) { foreach (var d in g.Teams.Values) d.Planning = new FleetPlanning(new Ask(ToOne), "one", 1e6); }
        using var f = Build(Model(), out var clock, Plan);
        var amr = f.Teams["amr"];
        Check(amr.Planning.Told() == null, "no plan yet: nothing to tell");
        ToldPlan told = null;
        int seen = 0, cut = 0;
        for (double t = 10; t <= 2000; t += 10)
        {
            clock.AdvanceClock(t);
            told = amr.Planning.Told(2);
            var all = amr.Planning.Told(1000);
            if (told == null) continue;
            var planning = (FleetPlanning)amr.Planning;
            Check(told.MadeAt == planning.LastPlanTime && told.Status == "Feasible" && double.IsNaN(told.TakesEffectAt), "when it was made");
            foreach (var (m, whole) in told.Members.Zip(all.Members))
            {
                seen += whole.Next.Count;
                if (m.Next.Count > 2 || m.Next.Count + m.More != whole.Next.Count || !whole.Next.Take(2).SequenceEqual(m.Next)) Check(false, $"t = {t}: cut to two, the rest counted");
                if (m.More > 0) { cut++; if (!m.Text().EndsWith($" and {m.More} more")) Check(false, "says how many more: " + m.Text()); }
                // no task twice, and none that is over
                foreach (string step in whole.Next)
                    if (!System.Text.RegularExpressions.Regex.IsMatch(step, @"^T\d+ Part #\d+: \w+ → \w+( \(under way\))?$")) Check(false, "a step in words: " + step);
                if (whole.Next.Count(x => x.EndsWith("(under way)")) > 1) Check(false, "one at a time: " + whole.Text());
            }
        }
        Check(seen > 0 && cut > 0, $"steps told ({seen}), cut ({cut})");

        // the diagnosis gives the same
        var team = ((List<object>)SimuLean.Headless.ModelDiagnosis.Of(f, clock)["teams"]).Cast<Dictionary<string, object>>().Single(x => (string)x["team"] == "amr");
        var last = (Dictionary<string, object>)((Dictionary<string, object>)team["planner"])["lastPlan"];
        var rows = ((List<object>)last["members"]).Cast<Dictionary<string, object>>().ToList();
        var now = amr.Planning.Told();
        Check((double)last["madeAt"] == now.MadeAt && rows.Select(r => (string)r["member"] + string.Join("|", (List<object>)r["next"])).SequenceEqual(now.Members.Select(m => m.Name + string.Join("|", m.Next))), "simulean_diagnose: the same plan");
        MiniJson.Serialize(last);   // it can be written
    }

    static void TestPlanToldWhenTheTeamGivesWork()
    {
        // the whole queue planned for one member; what waits longer than 30 the team gives to whoever is free
        FleetPlan ToOne(FleetSnapshot s)
        {
            var plan = new FleetPlan();
            var free = s.Members.FirstOrDefault(m => m.State == PlanMemberState.Free);
            if (free != null) foreach (var t in s.Tasks) if (t.Eligible.Contains(free.Id)) plan.Give(free.Id, t.Id);
            return plan;
        }
        using var f = Build(Planned(nameof(OptimalAssignment)), out var clock, g => { foreach (var d in g.Teams.Values) d.Planning = new FleetPlanning(new Ask(ToOne), "one", 30); });
        var amr = f.Teams["amr"];
        int own = 0, twice = 0, others = 0;
        for (double t = 1; t <= 1500; t++)
        {
            clock.AdvanceClock(t);
            foreach (var m in amr.Planning.Told(1000)?.Members ?? new List<ToldMember>())
            {
                var going = m.Next.Where(x => x.EndsWith("(under way)")).ToList();
                if (going.Count > 1) twice++;
                var has = amr.Members.Single(x => x.Name == m.Name).CurrentTask?.Steps.Select(x => x.Item).FirstOrDefault(x => x != null);
                foreach (string step in going) if (has != null && step.Contains(" #" + has.GetId() + ":")) own++; else others++;
            }
        }
        Check(own > 0 && twice == 0 && others == 0, $"under way: its own {own}, two at once {twice}, another's {others}");
    }

    static void TestPlanToldWhileTheNextIsAwaited()
    {
        // plans take 5; the planner answers with a plan or with none
        bool none = false;
        FleetPlan Now(FleetSnapshot s) => none ? new FleetPlan { Status = PlanStatus.NoPlan } : new OptimalAssignment().Plan(s);
        using var f = Build(Planned(nameof(OptimalAssignment)), out var clock, g => { foreach (var d in g.Teams.Values) d.Planning = new FleetPlanning(new Ask(Now), "some", 1e6, 5); });
        var planning = (FleetPlanning)f.Teams["amr"].Planning;
        int to = 0, noneAwaited = 0;
        double madeAt = double.NaN;
        for (double t = 1; t <= 2000; t++)
        {
            int before = planning.NoPlans;
            none = t > 1000;
            clock.AdvanceClock(t);
            var told = planning.Told();
            if (told == null) continue;
            if (!none)
            {
                if (!double.IsNaN(told.TakesEffectAt)) { to++; if (Math.Abs(told.TakesEffectAt - told.MadeAt - 5) > 1e-9) Check(false, $"t = {t}: made at {told.MadeAt}, takes effect at {told.TakesEffectAt}"); }
                if (!double.IsNaN(told.NoPlanAt)) Check(false, "every answer was a plan");
                madeAt = told.MadeAt;
            }
            else if (planning.NoPlans > 0)
            {
                if (planning.PlanDueAt < double.PositiveInfinity) noneAwaited++;
                if (!double.IsNaN(told.TakesEffectAt)) Check(false, $"t = {t}: the older plan does not take effect at {told.TakesEffectAt}");
                if (!(told.NoPlanAt > told.MadeAt)) Check(false, $"t = {t}: the last answer was no plan ({told.NoPlanAt})");
            }
        }
        Check(to > 0 && noneAwaited > 0, $"a plan awaited {to}, no plan awaited {noneAwaited}");
        var team = ((List<object>)SimuLean.Headless.ModelDiagnosis.Of(f, clock)["teams"]).Cast<Dictionary<string, object>>().Single(x => (string)x["team"] == "amr");
        Check((double)((Dictionary<string, object>)((Dictionary<string, object>)team["planner"])["lastPlan"])["noPlanAt"] == planning.Told().NoPlanAt, "simulean_diagnose tells it too");

        // no plan at all yet, only such answers
        using var never = Build(Planned(nameof(OptimalAssignment)), out var c2, g => { foreach (var d in g.Teams.Values) d.Planning = new FleetPlanning(new Ask(s => new FleetPlan { Status = PlanStatus.NoPlan }), "none", 1e6); });
        c2.AdvanceClock(500);
        var only = never.Teams["amr"].Planning.Told();
        Check(only != null && double.IsNaN(only.MadeAt) && only.NoPlanAt > 0 && only.Members.Count == 0, "an answer of no plan is told though there is no plan");
        MiniJson.Serialize(SimuLean.Headless.ModelDiagnosis.Of(never, c2)["teams"]);
    }

    static void TestPlanToldWithoutWhatWasWithdrawn()
    {
        var planner = new AskAhead(s => StationFirst(s, 1e9));
        ToldPlan before = null, after = null;
        RunExample(Example("Constant~400"), planner, until: 200, also: (f, clock) =>
        {
            var team = f.Teams.Values.First(t => t.Name == "carts");
            Schedule(clock, 150, () => before = team.Planning.Told());
            Schedule(clock, 151, () =>
            {
                var station = f.GetAllElements()["station"];
                station.RaiseItemExited(((SimuLean.MultiServer)station).GetItems().First());
                after = team.Planning.Told();
            });
        });
        Check(before != null && before.Members.Any(m => m.Next.Any(x => x.EndsWith("(not ready yet)"))), "announced work is told: " + string.Join(" / ", before?.Members.Select(m => m.Text()) ?? new string[0]));
        Check(after != null && !after.Members.Any(m => m.Next.Any(x => x.EndsWith("(not ready yet)"))), "not once it is withdrawn: " + string.Join(" / ", after?.Members.Select(m => m.Text()) ?? new string[0]));
    }

    static void TestWhyARequestWaits()
    {
        void Lazy(HeadlessModelFactory g) { foreach (var d in g.Teams.Values) d.Planning = new FleetPlanning(new Ask(s => new FleetPlan()), "lazy", 40); }
        string Run(bool read)
        {
            using var f = Build(Planned(nameof(OptimalAssignment)), out var clock, Lazy);
            int kept = 0;
            for (double t = 5; t <= 1500; t += 5)
            {
                clock.AdvanceClock(t);
                if (!read) continue;
                f.Teams["amr"].Planning.Told();
                foreach (var w in RequestWait.OfPlannedTeams(clock.Context, r => r.Item != null))
                {
                    if (RequestWait.KeptBy(w.Key, w.Value) is string by) { kept++; if (by != "lazy") Check(false, "names the planner: " + by); }
                    if (!double.IsNaN(RequestWait.OpensAt(w.Value, t))) Check(false, "no opening time");
                }
            }
            if (read) Check(kept > 0, "orders kept were found by their load");
            return string.Join(" ", f.GetAllElements().Values.Select(e => e.Name + ":" + e.StatsCollector?.TotalOutput + ":" + e.StatsCollector?.AvgStayTime.ToString("R")));
        }
        Check(Run(false) == Run(true), "a run that is read is the same run");

        using var one = Build(Planned(nameof(OptimalAssignment)), out var c1, Lazy);
        c1.AdvanceClock(20);
        var first = RequestWait.OfPlannedTeams(c1.Context, r => true).First().Value;
        first.NotBefore = 500;
        Check(RequestWait.OpensAt(first, 20) == 500 && double.IsNaN(RequestWait.OpensAt(first, 500)), "until it opens, not after");

        using var plain = Build(Shop(4, true, 2000), out var c2);
        c2.AdvanceClock(300);
        Check(!RequestWait.OfPlannedTeams(c2.Context, r => true).Any(), "a team without a planner tells nothing");
    }

    static void TestHeldByPlanner()
    {
        using var f = Build(Planned(nameof(OptimalAssignment)), out var clock, g =>
        {
            foreach (var d in g.Teams.Values) d.Planning = new FleetPlanning(new Ask(s => new FleetPlan()), "lazy", 1e6);
        });
        clock.AdvanceClock(300);
        var held = SimuLean.Headless.ModelDiagnosis.Of(f, clock);
        var team = ((List<object>)held["teams"]).Cast<Dictionary<string, object>>().Single(t => (string)t["team"] == "amr");
        var pending = ((List<object>)team["pending"]).Cast<Dictionary<string, object>>().ToList();
        var planner = (Dictionary<string, object>)team["planner"];
        Check(pending.Count > 0 && pending.All(r => (string)r["heldBy"] == "planner lazy") && (int)planner["leftOut"] == pending.Count, "every request it left out");
        Check(((List<string>)held["notes"]).Any(n => n.Contains("'amr'") && n.Contains("held by planner 'lazy'")), "in words: " + string.Join(" / ", (List<string>)held["notes"]));

        // not held: nobody free to do it, or no plan at all (the team decided)
        int freeNow = 0, busyNow = 0;
        using var g2 = Build(Planned(nameof(OptimalAssignment)), out var clock2, g =>
        {
            foreach (var d in g.Teams.Values) d.Planning = new FleetPlanning(new Ask(s => new FleetPlan()), "lazy", 30);
        });
        for (double t = 10; t <= 1500; t += 10)
        {
            clock2.AdvanceClock(t);
            var fleet = g2.Teams["amr"];
            var its = ((List<object>)SimuLean.Headless.ModelDiagnosis.Of(g2, clock2)["teams"]).Cast<Dictionary<string, object>>().Single(x => (string)x["team"] == "amr");
            bool any = (int)((Dictionary<string, object>)its["planner"])["leftOut"] > 0;
            if (fleet.Members.Any(m => m.IsAvailable)) { if (any) freeNow++; }
            else if (((List<object>)its["pending"]).Count > 0) { busyNow++; if (any) Check(false, $"t = {t}: held with nobody free"); }
        }
        Check(freeNow > 0 && busyNow > 0, $"both were seen ({freeNow}, {busyNow})");
        using var g3 = Build(Planned(nameof(OptimalAssignment)), out var clock3, g =>
        {
            foreach (var d in g.Teams.Values) d.Planning = new FleetPlanning(new Ask(s => new FleetPlan { Status = PlanStatus.NoPlan }), "none", 1e6);
        });
        clock3.AdvanceClock(300);
        Check(((List<object>)SimuLean.Headless.ModelDiagnosis.Of(g3, clock3)["teams"]).Cast<Dictionary<string, object>>()
              .All(x => (int)((Dictionary<string, object>)x["planner"])["leftOut"] == 0), "no plan: nothing is the planner's");

        using var b = Build(Shop(4, true, 2000), out var other);
        other.AdvanceClock(300);
        var plain = ((List<object>)SimuLean.Headless.ModelDiagnosis.Of(b, other)["teams"]).Cast<Dictionary<string, object>>();
        Check(plain.All(t => !t.ContainsKey("planner")), "a team without one: as before");
    }

    static void TestSearchStops() => WithRegistry(() =>
    {
        SimulationObjective Objective(string planner, double after)
        {
            var c = Planned(planner, 4, t => { if (planner == nameof(FailsForTest)) t.PlannerParameters = new List<PropertySettings> { PropertySettings.Number("After", after) }; });
            return new SimulationObjective(c, new ModelParameter[] { ConfigParameter.Of(c, ParameterScope.Team, "amr", "batchPeriod", 1, 4) },
                                           new[] { new ModelMetric("done", MetricScope.Element, "sink", "input") }, "done") { RunTime = 600 };
        }
        OptimizationResult Search(SimulationObjective o, int threads, bool batched)
            => OptimizationEngine.Run(o.BuildSpace(), batched ? new BatchedObjective(o, (b, t) => b.Run(t)) : (IObjective)o, new RandomSearch { Samples = 4, BatchSize = 4 },
                                      new OptimizationSettings { Parallelism = threads, Seed = 2 });
        Check(Search(Objective(nameof(FailsForTest), 1e9), 2, false).BestEvaluation.Error == null, "a planner that works: a search like any other");
        foreach (bool batched in new[] { false, true })
            foreach (int threads in new[] { 1, 3 })
            {
                var e = Fails<InvalidOperationException>(() => Search(Objective(nameof(FailsForTest), 100), threads, batched), $"{threads} at once, batched {batched}");
                if (e != null) Check(e.Message.Contains("no more ideas") && e.Message.Contains("batchPeriod") && e.Message.Contains("amr"), e.Message);
            }
        var none = Fails<InvalidOperationException>(() => Search(Objective("milp_of_somebody_else", 0), 1, false), "not on this machine");
        Check(none != null && none.Message.Contains("on this machine"), none?.Message);
        Directory.CreateDirectory(Path.GetDirectoryName(PlannerRegistry.DefaultFile));
        File.WriteAllText(PlannerRegistry.DefaultFile, "{ \"format\": 1, ");
        var broken = Fails<InvalidOperationException>(() => Search(Objective("mine", 0), 1, false), "a file that cannot be read");
        Check(broken != null && broken.Message.Contains("planners.json"), broken?.Message);
    });
}
