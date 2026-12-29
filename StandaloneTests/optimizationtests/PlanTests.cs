// The plan of a network of tasks as something to look for: the order in which they take their turns, how many crews, and by the end it can promise.
using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean;
using SimuLean.Optimization;
using SimuLean.Serialization;

static partial class Program
{
    static SimulationConfig Works(int crews, params (string id, double time, string after)[] tasks)
    {
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 1000 };
        var s = new ElementConfig("start", "Source", "start");
        s.Set("mode", "Schedule");
        s.Set("arrivalsTable", new Dictionary<string, List<string>> { ["Time"] = new List<string> { "0" }, ["Name"] = new List<string> { "Building" }, ["Q"] = new List<string> { "1" } });
        c.Elements.Add(s);
        var a = new ElementConfig("site", "AssemblyStation", "Site");
        a.Set("workerCount", 100);
        a.Set("tasks", tasks.Select(t =>
        {
            var x = AssemblyTaskSettings.Of(t.id, SamplerSettings.Constant(t.time));
            if (t.after != null) x.Predecessors = t.after.Split(',').ToList();
            x.ProcessBy = new TaskUseSettings { Requirements = new List<RequirementSettings> { RequirementSettings.Of(1, team: "crew") } };
            return x;
        }).ToList());
        c.Elements.Add(a);
        c.Elements.Add(new ElementConfig("out", "Sink", "out"));
        c.Connections.Add(new ConnectionConfig("start", "site", "General"));
        c.Connections.Add(new ConnectionConfig("site", "out", "General"));
        var team = new ResourceTeamConfig { Id = "crew", Name = "crew" };
        for (int i = 1; i <= crews; i++) team.Members.Add(new ResourceMemberConfig { Name = "crew" + i });
        c.ResourceTeams.Add(team);
        return c;
    }
    // two crews: 6 if the halves are {a, b} and {c, d, e}, and 7 with every simple rule
    static SimulationConfig FiveWorks() => Works(2, ("a", 3, null), ("b", 3, null), ("c", 2, null), ("d", 2, null), ("e", 2, null));
    static readonly ModelMetric[] End = { new ModelMetric("end", MetricScope.Model, "model", "makespan") };
    static SimulationObjective Plan(SimulationConfig model, string fitness, params (string, string[], bool)[] factors)
        => new SimulationObjective(model, new Study(model).SearchOver(factors), End, fitness);
    static (string, string[], bool) AnyOrder => ("Site.taskOrder", new[] { "*" }, false);
    static bool Fails(Action a, params string[] said)
    {
        try { a(); return false; }
        catch (Exception e) { bool all = said.All(e.Message.Contains); if (!all) Console.WriteLine("    " + e.Message); return all; }
    }

    static void TestTheOrderOfTheTasks()
    {
        var o = Plan(FiveWorks(), "-end", AnyOrder);
        var space = o.BuildSpace();
        var c = new Candidate(space);
        Check(c.Text(0) == "a > b > c > d > e", "written by its names: " + c.Text(0));
        c.SetText(0, "e > a\nd > c > b");
        Check(c.Vector(0).SequenceEqual(new[] { 4, 0, 3, 2, 1 }) && c.Text(0) == "e > a > d > c > b", "and read");
        Check(o.ConfigFor(c).Elements[1].SettingsAs<AssemblyStationSettings>().TaskOrder == c.Text(0), "it is the setting of the station");
        Check(Fails(() => c.SetText(0, "e > a > dd > c > b"), "'dd'") && Fails(() => c.SetText(0, "a > b"), "5 names") && Fails(() => c.SetText(0, "a > a > b > c > d"), "not a permutation"), "mistakes");

        double Of(string order) => -o.Evaluate(new Candidate(space).SetText(0, order)).Fitness;
        Check(Of("a > b > c > d > e") == 7 && Of("a > c > d > b > e") == 6, "the order changes the end");
        Check(space.Starts.Count == 2 && space.Starts.All(s => -o.Evaluate(new Candidate(space).SetValues(0, s.value)).Fitness == 7), "what it starts from: as written, and the shortest first");
        var r = OptimizationEngine.Run(space, o, new GeneticOptimizer { PopulationSize = 10, Generations = 10 }, new OptimizationSettings { Seed = 3 });
        Check(r.BestEvaluation.Fitness == -6, "the search finds what no rule does: " + r.Best);
        Check(r.Candidates[0].Values[0].Value == "a > b > c > d > e", "the first one tried is the plan as it is");

        // every start is tried, however few go at a time
        var starts = new SearchSpace().Add(DecisionVariable.Permutation("p", new[] { "a", "b", "c", "d", "e", "f", "g" }));
        for (int k = 1; k < 7; k++) starts.StartFrom(0, Enumerable.Range(0, 7).Select(i => (double)((i + k) % 7)).ToArray());
        foreach (int batchSize in new[] { 1, 4, 10 })
        {
            var tried = OptimizationEngine.Run(starts, new Stub(), new RandomSearch { Samples = 12, BatchSize = batchSize }, new OptimizationSettings { Seed = 2 }).Candidates.Take(6).Select(x => x.Values[0].Value);
            Check(tried.SequenceEqual(starts.Starts.Select(s => new Candidate(starts).SetValues(0, s.value).Text(0))), $"all the starts, {batchSize} at a time");
        }
        // the times multiplied change which way is the longest: the first one tried is still the plan as it is
        var slow = Works(1, ("x", 4, null), ("z", 15, null), ("y", 1, null));
        var set = slow.Elements[1].SettingsAs<AssemblyStationSettings>();
        set.Tasks[2].Relations = new List<TaskRelationSettings> { new TaskRelationSettings { Task = "x", Type = TaskRelationType.FinishToStart, Lag = 15 } };
        set.TaskRule = TaskRule.LongestPath; set.TaskTimeFactor = SamplerSettings.Constant(3);
        Check(new Candidate(Plan(slow, "-end", AnyOrder).BuildSpace()).SetValues(0, Plan(slow, "-end", AnyOrder).BuildSpace().Starts[0].value).Text(0) == "z > x > y", "with the factor of the times");

        // the present order of the station first, and the tasks of a table
        var model = FiveWorks();
        model.Elements[1].Set("taskOrder", "d > c");
        Check(Plan(model, "-end", AnyOrder).BuildSpace().Starts[0].value.SequenceEqual(new double[] { 3, 2, 0, 1, 4 }), "from the order it has");
        model = FiveWorks();
        model.Elements[1].Set("tasks", null); model.Elements[1].Set("tasksTable", "plan");
        model.Tables.Add(new DataTableConfig { Name = "plan", Columns = new Dictionary<string, List<string>> {
            ["task"] = new List<string> { "x", "y" }, ["duration"] = new List<string> { "1", "4" }, ["after"] = new List<string> { "", "" }, ["resources"] = new List<string> { "crew", "crew" } } });
        o = Plan(model, "-end", AnyOrder);
        Check(o.BuildSpace().Variables[0].Options.SequenceEqual(new[] { "x", "y" }) && o.Evaluate(new Candidate(o.BuildSpace())).Fitness == -4, "tasks from a table");
        Check(Fails(() => Plan(Works(1), "-end", AnyOrder), "no tasks"), "no tasks to order");
    }

    static void TestThePlanAndItsCrews()
    {
        var o = Plan(FiveWorks(), "-end - 2.5 * team_crew_members", AnyOrder, ("team:crew.members", new[] { "1", "4" }, false));
        var r = OptimizationEngine.Run(o.BuildSpace(), o, new GeneticOptimizer { PopulationSize = 20, Generations = 15 }, new OptimizationSettings { Seed = 1 });
        // 1: 12 + 2.5; 2: 6 + 5; 3: 5 + 7.5 (12 / 3 = 4 cannot be: the pieces are of 3 and 2)
        Check(r.Best.Number(1) == 2 && r.BestEvaluation.Metrics["end"] == 6, "two crews and their order: " + r.Best);
        // the rule is a choice as any other
        var rule = Plan(Works(1, ("a", 1, null), ("b", 1, null)), "-end", ("Site.taskRule", new[] { "Declared", "LongestPath", "Shortest" }, true));
        Check(rule.BuildSpace().Variables[0].Options.Count == 3, "the rules");
        var info = ModelParameterCatalog.ForElement(FiveWorks().Elements[1]);
        Check(info.Any(p => p.Key == "taskRule" && p.Options.Count == Enum.GetValues(typeof(TaskRule)).Length), "the rule is offered");
        Check(info.Any(p => p.Key == "taskOrder" && p.IsText), "and the order, though it has none");
    }

    static void TestOrdersInAStudy()
    {
        Study Of(params string[] orders) => new Study(FiveWorks()) { Threads = 1 }.Metric("end", "model.makespan").Factor("Site.taskOrder", orders);
        var study = Of("a > b", "a > c > d > b > e");
        Check(study.Check().Ok, string.Join(" | ", study.Check().Errors));
        Check(study.Run().Runs.Select(r => r.Metrics["end"]).SequenceEqual(new double[] { 7, 6 }), "a study compares the orders it is given, whole or not");
        var any = Of("*").Check();
        Check(!any.Ok && any.Errors.Any(e => e.Contains("optimiser")), "but looks for none: " + string.Join(" | ", any.Errors));
    }

    static void TestTheEndItCanPromise()
    {
        var model = Works(1, ("a", 0, null));
        model.Elements[1].SettingsAs<AssemblyStationSettings>().Tasks[0].Duration = SamplerSettings.Uniform(10, 20);
        SimulationObjective Of(string fitness, int n = 11) => new SimulationObjective(model, new Study(model).SearchOver(new[] { ("Site.workerCount", new[] { "1", "3" }, false) }), End, fitness) { Replications = n };
        var o = Of("-end_p80");
        var e = o.Evaluate(new Candidate(o.BuildSpace()));
        var ends = e.MetricValues["end"].OrderBy(x => x).ToList();
        Check(ends.Count == 11 && Math.Abs(e.Fitness + ends[8]) < 1e-12 && Math.Abs(e.Metrics["end_p80"] - ends[8]) < 1e-12, "the ninth of eleven ends: 80 of each 100 are not later");
        Check(Of("-end_p50").Evaluate(new Candidate(o.BuildSpace())).Fitness == -ends[5] && Of("end_p100 - end_p0").Evaluate(new Candidate(o.BuildSpace())).Fitness == ends[10] - ends[0], "the middle one, and the extremes");
        // as through the runner, from the runs of a batch
        var batch = o.BatchFor(new[] { new Candidate(o.BuildSpace()) });
        Check(o.EvaluationFrom(new Candidate(o.BuildSpace()), batch.Run().Runs).Fitness == e.Fitness, "the same outside the editor");
        Check(Fails(() => Of("-end_p101"), "'end_p101'") && Fails(() => Of("-start_p80"), "'start_p80'") && Fails(() => Of("-end_p"), "'end_p'"), "names that are nothing");
        Check(Of("-end", 1).TooFewReplications() == null && Of("-end_p80", 5).TooFewReplications() == null && Of("-end_p90", 9).TooFewReplications().Contains("at least 10")
              && Of("-end_p80", 1).TooFewReplications().Contains("only value"), "too few runs to tell are told");
        // a run that does not get to its end is no good plan
        model.MaxSimulationTime = 15;
        Check(Fails(() => Of("-end_p80").Evaluate(new Candidate(o.BuildSpace())), "not a number"), "nor is one that some runs do not finish");
    }

    static void TestSearchesWithoutStartsAsBefore()
    {
        var space = MixedSpace();
        var zero = new Stub();
        var seen = new List<string>();
        OptimizationEngine.Run(space, zero, new Probe { Do = run => seen = run.FirstCandidates(6).Select(c => c.Key).ToList() }, new OptimizationSettings { Seed = 9 });
        var random = new List<string>();
        OptimizationEngine.Run(space, zero, new Probe { Do = run => { for (int i = 0; i < 6; i++) random.Add(run.RandomCandidate().Key); } }, new OptimizationSettings { Seed = 9 });
        Check(seen.SequenceEqual(random), "a space that says nothing begins at random, draw by draw");
    }
    private sealed class Stub : IObjective { public Evaluation Evaluate(Candidate c) => new Evaluation(); }
    private sealed class Probe : IOptimizationAlgorithm
    {
        public Action<OptimizationRun> Do;
        public string Name => "probe";
        public void Run(OptimizationRun run) => Do(run);
    }
}
