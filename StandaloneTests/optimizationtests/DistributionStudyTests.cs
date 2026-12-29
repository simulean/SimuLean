// The type of a distribution varied with the keys of its types: which scenarios exist, and what is told.
using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Optimization;
using SimuLean.Results;
using SimuLean.Serialization;
using SimuLean.Testing;

static partial class Program
{
    private const string MsType = "ms.delayStrategy.strategyType", MsMin = "ms.delayStrategy.uniformMin", MsMax = "ms.delayStrategy.uniformMax";

    private static Study OnServer(SimulationConfig model = null)
        => new Study(model ?? ReferenceModels.MultiServer3()) { Threads = 1, RunTime = 200 }.Metric("out", "ms.output");

    static void TestTypeAndItsKeys()
    {
        Study Make() => OnServer().Factor(MsType, "Triangular", "Uniform").Factor(MsMin, "1", "2").Factor(MsMax, "3");
        var check = Make().Check();
        Check(check.Ok, "accepted: " + string.Join(" | ", check.Errors));
        Check(check.Info.Any(i => i.Contains("With ms.delayStrategy.strategyType = Triangular") && i.Contains(MsMin) && i.Contains("n/a there")), "says which keys Triangular does not use: " + string.Join(" | ", check.Info));
        var set = Make().Run();
        Check(set.Runs.Count == 3 && set.Runs.All(r => r.Error == null), $"Triangular once, Uniform per level: {set.Runs.Count} " + set.Runs.Select(r => r.Error).FirstOrDefault(e => e != null));
        if (set.Scenarios.Count != 3) return;
        Check(string.Join(",", set.Scenarios[0].Parameters.Select(p => p.Value)) == "Triangular,n/a,n/a", "n/a where not used: " + string.Join(",", set.Scenarios[0].Parameters.Select(p => p.Value)));
        // the same numbers as a model that has the distribution
        var own = ReferenceModels.MultiServer3();
        own.Elements.Find(e => e.Name == "ms").Set("delayStrategy", "Uniform~2~3");
        Check(OnServer(own).Run().Runs[0].Metrics["out"] == set.Runs[2].Metrics["out"], "the Uniform scenario runs as the model with that Uniform");
        Check(OnServer().Run().Runs[0].Metrics["out"] == set.Runs[0].Metrics["out"], "and the Triangular one as the model as it is");
        // the runner's batch
        var sent = StudyBatch.Deserialize(StudyBatch.Serialize(Make().Batch())).Run();
        Check(sent.Runs.Select(r => r.Metrics["out"]).SequenceEqual(set.Runs.Select(r => r.Metrics["out"])), "the batch gives the same");
        // a filter that reads a key n/a in some scenarios says how to write it
        string error = null;
        try { var s = OnServer(); new StudySpec { Factors = MsType + "=Triangular|Uniform;" + MsMin + "=1|2;" + MsMax + "=3", Metrics = "out=ms.output", Where = "ms_delayStrategy_uniformMin < 2" }.ApplyTo(s); }
        catch (Exception e) { error = e.Message; }
        Check(error != null && error.Contains("does not use"), "where over an unused key is told: " + error);
    }

    static void TestTheCheckOfParametersMadeInCode()
    {
        // an Experimenter's parameters come as objects, without a factor path
        var model = ReferenceModels.MultiServer3();
        var check = OnServer(model).Factor(ConfigParameter.Of(model, ParameterScope.Element, "q", "capacity", 5, 9)).Scenario("small", 1, "5").Scenario("large", 1, "9").Check();
        Check(check.Ok && check.Warnings.Count == 0, "a parameter made in code is checked as a run takes it: " + string.Join(" | ", check.Errors.Concat(check.Warnings)));
    }

    static void TestTypesCounted()
    {
        var study = OnServer().Factor(MsType, "Triangular", "Uniform", "Constant").Factor(MsMin, "1", "2").Factor(MsMax, "3", "4").Factor("ms.delayStrategy.constantValue", "1", "2", "3").Factor("q.capacity", "5", "9");
        Check(study.ScenarioCount == (1 + 4 + 3) * 2, $"counted by type: {study.ScenarioCount}");
        var plan = study.Plan();
        Check(plan.Count == study.ScenarioCount && plan.Select(s => string.Join("|", s.Values)).Distinct().Count() == plan.Count, $"as many listed, all different: {plan.Count}");
        var many = Enumerable.Range(1, 2000).Select(i => i.ToString()).ToArray();
        var huge = OnServer().Factor(MsType, "Triangular", "Uniform").Factor(MsMin, many).Factor(MsMax, many).Factor("q.capacity", many);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Check(huge.ScenarioCount == (1L + 2000L * 2000L) * 2000L && huge.Check().Errors.Count > 0 && watch.ElapsedMilliseconds < 5000, $"a huge one is counted and refused at once: {huge.ScenarioCount}");
    }

    static void TestTypesRefused()
    {
        string Of(Study s) => string.Join(" | ", s.Check().Errors);
        string none = Of(OnServer().Factor(MsType, "Uniform").Factor(MsMin, "2").Factor(MsMax, "3").Factor("ms.delayStrategy.normalMean", "2"));
        Check(none.Contains("'normalMean' is a key of") && none.Contains("only takes Uniform"), "a key of no type tried: " + none);
        string lacks = Of(OnServer().Factor(MsType, "Triangular", "Uniform").Factor(MsMin, "2"));
        Check(lacks.Contains("Uniform needs uniformMax") && lacks.Contains("ms.delayStrategy.uniformMax=") && !lacks.Contains("uniformMin and"), "a type that lacks a number: " + lacks);
        Check(OnServer().Factor(MsType, "Uniform").Validate() is string v && v.Contains("uniformMin and uniformMax"), "validate tells it too");
        Check(OnServer().Factor(MsType, "Triangular").Check().Ok, "the model's own type needs nothing more");
        string alone = Of(OnServer().Factor(MsMin, "2"));
        Check(alone.Contains("belongs to another distribution") && alone.Contains("Triangular"), "a key without its type: " + alone);
        // the scenarios of an open layout, which has no factor of its own
        Study Open(params string[] types)
        {
            var s = OnServer().AsLayout("Two").Factor(MsType, types);
            foreach (string type in types) s.Scenario(type, 1, type);
            return s;
        }
        string open = Of(Open("Triangular", "Uniform"));
        Check(open.Contains("Uniform needs uniformMin and uniformMax"), "in an open layout too: " + open);
        Check(Open("Triangular", "Uniform").Validate() != null && Open("Triangular").Check().Ok, "and its own type needs nothing more");
    }

    private const string MsFormula = "ms.delayStrategy.expression", MsConstant = "ms.delayStrategy.constantValue";

    private static SimulationConfig ServerWith(string time)
    {
        var model = ReferenceModels.MultiServer3();
        model.Elements.Find(e => e.Name == "ms").Set("delayStrategy", time);
        return model;
    }

    static void TestDesignOverTypes()
    {
        Study Make(string design)
        {
            var s = OnServer(ServerWith("Constant~2")).Factor(MsType, "Constant", "Expression").Factor(MsFormula, "3", "4").Factor("ms.capacity", "2", "3");
            s.Design = StudyDesign.Parse(design);
            return s;
        }
        var check = Make("fractional:III").Check();
        Check(check.Ok, "accepted: " + string.Join(" | ", check.Errors));
        Check(check.Warnings.Any(w => w.Contains(MsFormula) && w.Contains("is not used with") && w.Contains("Constant") && w.Contains("mixed")), "warns whose effects are mixed: " + string.Join(" | ", check.Warnings));
        Check(!check.Info.Any(i => i.Contains("not run once per level")), "and does not say that they are not repeated");
        var set = Make("fractional:III").Run();
        var plan = Make("fractional:III").Plan();
        Check(set.Runs.Count == 4 && set.Runs.All(r => r.Error == null) && set.Scenarios.Select(s => s.Name).Distinct().Count() == 4, "its four scenarios run: " + set.Runs.Count);
        foreach (var (s, run) in plan.Zip(set.Runs))
        {
            var alone = ServerWith(s.Values[0] == "Constant" ? "Constant~2" : "Expression~" + s.Values[1]);
            alone.Elements.Find(e => e.Name == "ms").Set("capacity", int.Parse(s.Values[2]));
            Check(OnServer(alone).Run().Runs[0].Metrics["out"] == run.Metrics["out"], "as the model written so: " + s.Name);
        }
        var plain = OnServer().Factor("q.capacity", "5", "9").Factor("ms.capacity", "2", "3");
        plain.Design = StudyDesign.Parse("fractional:III");
        Check(!plain.Check().Warnings.Any(w => w.Contains("mixed")), "a design without types is quiet");
    }

    static void TestTypeOfAFormula()
    {
        var model = ServerWith("Expression~3 + 1");
        Study Make(params string[] types) => OnServer(model).Factor(MsType, types);
        double Out(string time) => OnServer(ServerWith(time)).Run().Runs[0].Metrics["out"];
        var study = Make("Constant").Factor(MsConstant, "3");
        var check = study.Check();
        Check(check.Ok, "a formula varied to a number: " + string.Join(" | ", check.Errors));
        var set = Make("Constant").Factor(MsConstant, "3").Run();
        Check(set.Runs[0].Error == null && set.Runs[0].Metrics["out"] == Out("Constant~3"), "runs as the model with that number: " + set.Runs[0].Error);
        set = Make("Expression", "Constant", "Uniform").Factor(MsConstant, "3").Factor(MsMin, "1").Factor(MsMax, "2").Run();
        Check(set.Runs.Select(r => r.Error == null ? r.Metrics["out"] : -1).SequenceEqual(new[] { Out("Expression~4"), Out("Constant~3"), Out("Uniform~1~2") }), "with its own formula among them: " + string.Join(" | ", set.Runs.Select(r => r.Scenario + " " + (r.Error ?? r.Metrics["out"].ToString())).Concat(new[] { Out("Expression~4") + "", Out("Constant~3") + "", Out("Uniform~1~2") + "" })));
        string lacks = string.Join(" | ", Make("Constant").Check().Errors);
        Check(lacks.Contains("Constant needs constantValue"), "its number is asked for: " + lacks);
        Check(ModelParameterCatalog.ForElement(model.Elements.Find(e => e.Name == "ms")).All(p => p.Key != MsType.Substring(3)), "the catalog offers no type to swap a formula by itself");
    }

    static void TestTypesInGivenScenarios()
    {
        Study Given(params string[][] rows)
        {
            var s = OnServer().Factor(MsType, "Triangular", "Uniform").Factor(MsMin, "1", "2").Factor(MsMax, "2", "3");
            for (int i = 0; i < rows.Length; i++) s.Scenario("s" + (i + 1), 1, rows[i]);
            return s;
        }
        var good = Given(new[] { "Triangular", "n/a", "n/a" }, new[] { "Uniform", "1", "2" });
        Check(good.Check().Ok && good.ScenariosAlike().Count == 0, "types with what they use, in quiet: " + string.Join(" | ", good.Check().Errors));
        var given = Given(new[] { "Triangular", "1", "2" }, new[] { "Uniform", "1", "2" });
        var told = given.Check();
        Check(told.Ok && told.Info.Any(i => i.Contains($"Scenario 's1': its distribution (Triangular) does not use {MsMin}, {MsMax}, so the values are not used")), "a value its type does not use is told: " + string.Join(" | ", told.Errors.Concat(told.Info)));
        Check(!told.Info.Any(i => i.Contains("'s2'")) && !good.Check().Info.Any(i => i.Contains("so the value")), "only that one");
        Check(string.Join(",", given.Plan()[0].Values) == "Triangular,n/a,n/a" && string.Join(",", given.Run().Scenarios[0].Parameters.Select(p => p.Value)) == "Triangular,n/a,n/a", "and is n/a, in the results too");
        // a formula beside a constant, every scenario with every value, as such studies are saved
        var saved = OnServer(ServerWith("Constant~4"));
        new StudySpec { Scenarios = "[{\"name\":\"A\",\"" + MsType + "\":\"Constant\",\"" + MsFormula + "\":\"5\"},{\"name\":\"B\",\"" + MsType + "\":\"Expression\",\"" + MsFormula + "\":\"5\"}]" }.ApplyTo(saved);
        double Out(string time) => OnServer(ServerWith(time)).Run().Runs[0].Metrics["out"];
        var runs = saved.Run().Runs;
        Check(runs.All(r => r.Error == null) && runs[0].Metrics["out"] == Out("Constant~4") && runs[1].Metrics["out"] == Out("Constant~5"), "a constant with a formula given runs as the constant");
        var none = OnServer(ServerWith("Constant~4")).Factor(MsType, "Constant").Factor(MsFormula, "5").Scenario("A", 1, "Constant", "5");
        Check(none.Check().Ok && none.Run().Runs[0].Error == null, "though no scenario uses the formula: " + string.Join(" | ", none.Check().Errors));
        string missing = string.Join(" | ", Given(new[] { "Triangular", "n/a", "n/a" }, new[] { "Uniform", "1", "n/a" }).Check().Errors);
        Check(missing.Contains($"Scenario 's2' gives no value for '{MsMax}', which its distribution (Uniform) uses"), "a value its type uses, left out: " + missing);
        var s2 = OnServer().Factor(MsType, "Triangular", "Uniform").Factor(MsMin, "1", "2").Factor(MsMax, "2", "3");
        s2.Scenario("low", 1, s2.WhereTheyApply(new[] { "Triangular", "1", "2" })).Scenario("high", 1, s2.WhereTheyApply(new[] { "Triangular", "2", "3" })).Scenario("other", 1, "Uniform", "1", "2");
        Check(s2.ScenariosAlike().Count == 1 && s2.ScenariosAlike()[0].Contains("'low', 'high' are the same"), "the same scenario twice is told: " + string.Join(" | ", s2.ScenariosAlike()));
        Check(s2.Check().Warnings.Any(w => w.Contains("are the same")), "and by the check");
        Check(s2.WhyNotApplicable(s2.Scenarios[0], 1) == $"its distribution (Triangular) does not use {MsMin}", "the reason of an n/a: " + s2.WhyNotApplicable(s2.Scenarios[0], 1));
    }

    static void TestTypesEverywhere()
    {
        int tried = 0;
        foreach (var model in ReferenceModels.All())
        {
            var owners = model.Value.Elements.Select(e => (ParameterScope.Element, e.Name, e.Name + "."))
                .Concat(model.Value.ResourceTeams.Select(t => (ParameterScope.Team, t.Name, "team:" + t.Name + ".")))
                .Concat(model.Value.Downtimes.Select(d => (ParameterScope.Downtime, d.Id, "downtime:" + d.Id + ".")));
            foreach (var (scope, owner, path) in owners.ToList())
                foreach (var type in ModelParameterCatalog.For(model.Value, scope, owner).Where(p => ModelParameterCatalog.IsDistributionType(model.Value, scope, owner, p.Key)).ToList())
                {
                    string at = path + type.Key.Substring(0, type.Key.LastIndexOf('.') + 1);
                    string error = new Study(model.Value).Factor(path + type.Key, "Constant", "Uniform").Factor(at + "constantValue", "1").Factor(at + "uniformMin", "1").Factor(at + "uniformMax", "2").Validate();
                    if (error != null) Check(false, $"{model.Key} {path}{type.Key}: {error}");
                    tried++;
                }
        }
        Check(tried > 50, $"the distributions of the reference models: {tried}");
    }

    static void TestTypesSearched()
    {
        var study = OnServer();
        var given = new List<(string, string[], bool)> { (MsType, new[] { "Triangular", "Uniform" }, true), (MsMin, new[] { "1", "2" }, true), (MsMax, new[] { "3", "4" }, true) };
        var objective = new SimulationObjective(ReferenceModels.MultiServer3(), study.SearchOver(given), new[] { Study.MetricOf("out", "ms.output") }, "out");
        var space = objective.BuildSpace();
        Candidate Of(string type, string min) => new Candidate(space).SetText(0, type).SetText(1, min).SetText(2, "3");
        Check(Of("Triangular", "1").Key == Of("Triangular", "2").Key && Of("Uniform", "1").Key != Of("Uniform", "2").Key, "one point where the type does not use it, two where it does");
        Check(Of("Triangular", "1").Text(1) == "n/a" && Of("Uniform", "1").Text(1) == "1", "told as n/a: " + Of("Triangular", "1").Text(1));
        var config = ReferenceModels.MultiServer3();
        var uniform = Of("Uniform", "2");
        for (int i = 0; i < objective.Parameters.Count; i++) objective.Parameters[i].Apply(config, uniform, i);
        Check(config.Elements.Find(e => e.Name == "ms").Get<SamplerSettings>("delayStrategy")?.ToString() == "Uniform~2~3", "the candidate is applied: " + config.Elements.Find(e => e.Name == "ms").Get<SamplerSettings>("delayStrategy"));
        string error = null;
        try { study.SearchOver(new List<(string, string[], bool)> { (MsType, new[] { "Triangular", "Uniform" }, true) }); } catch (ArgumentException e) { error = e.Message; }
        Check(error != null && error.Contains("uniformMin and uniformMax"), "a type that lacks its numbers is told before the search: " + error);
    }

    static void TestOptionalSamplerFields()
    {
        foreach (string field in SamplerSpec.Optional) Check(SamplerSpec.Fields.Values.Any(f => f.Contains(field)), field + " is a field");
        foreach (string text in new[] { "Beta~2~3", "StudentT~5", "Discrete~1~2" })
            Check(SamplerSpec.Parse(text) != null, text + " is read without them");
    }
}
