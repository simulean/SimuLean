// Standalone tests of the out-of-editor runner: the model exchange format (ConfigJson) — every reference
// model round-trips exactly (same JSON, same results bit for bit), hand-written JSON needs no type tags, and unknown
// formats, kinds, members and types fail naming them.
// Run: dotnet run (from StandaloneTests/runnertests)
using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean;
using SimuLean.Data;
using SimuLean.Optimization;
using SimuLean.Results;
using SimuLean.Serialization;
using SimuLean.Testing;

static class Program
{
    static int passed, failed;

    static void Check(bool cond, string what)
    {
        if (cond) passed++;
        else { failed++; Console.WriteLine("  FAIL: " + what); }
    }

    static void Run(string name, Action test)
    {
        Console.WriteLine("- " + name);
        try { test(); }
        catch (Exception e) { failed++; Console.WriteLine("  FAIL (exception): " + e); }
    }

    static int Main()
    {
        Run("ConfigJson: every reference model round-trips (same JSON, same results bit for bit)", TestReferenceModelsRoundTrip);
        Run("ConfigJson: typed connections and downtimes round-trip; unknown members fail", TestBagTypes);
        Run("ConfigJson: unknown format, kind, member and type fail naming them", TestErrors);
        Run("StudySpec: a study file round-trips; a model file alone is a study of one run", TestStudyFile);
        Run("StudySpec: set, metrics, scenarios, where, derived — the same results as the Study API; the answer", TestStudySpecRuns);
        Run("StudySpec: a Queue a run filled at the default capacity is noted in warnings; no number changes", TestDefaultCapacityNote);
        Run("StudySpec: min / max over the replications with detail=full; compareTo gives paired differences on common seeds", TestPairedAndRange);
        Run("What was seen when a model was made is told by its check, its runs and their results, once, and does not make it another model", TestWarningsOfTheConfig);
        Run("StudySpec: the model's own warnings travel in the results and the answer gives each cause once, capped", TestModelWarnings);
        Run("StudySpec: metrics of a Source / Sink that are no KPIs, an expression as a metric, a constant derived metric, a range as a level are flagged", TestStudyMetricNotes);
        Run("StudySpec: factor levels echoed typed; a factor whose every level gives the same results is noted", TestStudyLevelNotes);
        Run("StudySpec: a factor on a reaction that only changes the items' look gives identical results, said to be expected", TestViewOnlyReactionLevelNote);
        Run("StudySpec: end reasons counted, the model block when a run stalled, every digit and every run with detail=full", TestCompactAnswer);
        Run("AnswerPages: a large answer is a table that says how to read the rest; walking its pages gives the whole answer", TestAnswerPages);
        Run("A full study answer gives the teams and lists; its pages still fit and walk to the whole answer", TestTeamsAndListsInFullAnswer);
        Run("A full study answer gives each element the KPIs of its type: a sink its input and time in system, no utilisation", TestElementKpisByType);
        Run("A full study answer and the export give an element's tallies and splits; a count with no value in a run is 0 there, as the metric reads it", TestTalliesInFullAnswerAndExport);
        Run("An optimisation set's read answer adds its best distinct candidates (orders by row id) and its history", TestOptimizationExtras);
        Run("AnswerPages: a large model description comes in pages that fit; joined, they are the whole description", TestModelPages);
        Run("Vocabulary: an index of the sections; the sections together are the whole vocabulary", TestVocabularySections);
        Run("StudyInputs: JSON and shorthand factors / metrics; bad input fails naming it", TestStudyInputs);
        Run("Runner: the build's engine fingerprint is the sources' (both algorithms agree); version", TestFingerprint);
        Run("Runner: run / validate a study file — the answer as the engine's, the format and engine in the envelope", TestRunnerRun);
        Run("Runner: downtime / preemption metrics and the 'no progress' end condition through a study file", TestRunnerDowntimeMetricsAndNoProgress);
        Run("Runner: bad commands, options, files and studies answer kind error with exit code 2", TestRunnerErrors);
        Run("ResultSetJson: a whole result set round-trips (series, timeline, candidates, extra tables, NaN, the date)", TestResultSetJson);
        Run("StudyBatch: the scenarios applied, from a file, run as the study; a level that fails keeps its error; the runner", TestStudyBatch);
        Run("BatchedObjective: an optimisation by batches (as to the runner) makes the same search as the classic one", TestBatchedObjective);
        Run("Runner --stream: each run on its own line as it ends, the set last; reassembled it is the study's", TestStreaming);
        Run("Runner serve: the editor's session — batches by id on the standard input, errors answered, exit", TestServe);
        Run("Runner serve: a model kept loaded, evaluated by points and saved", TestModelSession);
        Run("Runner: a designed experiment and a search over a text key and a number key give the same values as in process", TestRunnerTextAndNumberKeys);
        Run("Runner: every reference model's statistics out of process are the in-process ones", TestRunnerStatisticsOfEveryModel);
        Run("Runner: a study past its size limits is refused, counted, before anything runs", TestRunnerRefusesHugeStudy);
        Console.WriteLine();
        Console.WriteLine($"{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    static void TestReferenceModelsRoundTrip()
    {
        foreach (var kv in ReferenceModels.All())
        {
            string json = ConfigJson.Serialize(kv.Value);
            SimulationConfig back = ConfigJson.Deserialize(json);
            string again = ConfigJson.Serialize(back);
            Check(again == json, $"{kv.Key}: the JSON of the read model is the same");
            var a = ReferenceModelRunner.ToJson(ReferenceModelRunner.Run(kv.Key, kv.Value));
            var b = ReferenceModelRunner.ToJson(ReferenceModelRunner.Run(kv.Key, back));
            Check(a == b, $"{kv.Key}: the read model gives the same results");
        }
    }

    static void TestBagTypes()
    {
        // a connection's typed fields
        var c = new SimulationConfig();
        c.Connections.Add(new ConnectionConfig("L", "cmb", "PullFromList") { Input = 1, Query = "sku == P|age desc" });
        c.Connections.Add(new ConnectionConfig("sep", "out", "PortOutput") { Port = "empties" });
        var back = ConfigJson.Deserialize(ConfigJson.Serialize(c)).Connections;
        Check(back[0].Input == 1 && back[0].Query == "sku == P|age desc" && back[0].Port == null && back[1].Port == "empties" && back[1].Input == null,
              "a connection's port, input and query round-trip");

        // a downtime's typed settings: written under their paths, an unknown one refused
        var dc = new SimulationConfig();
        var dt = new DowntimeConfig("dt", "Timetable", "m");
        dt.Set("timeToFailure", "ExponentialMean~60"); dt.Set("mode", "AfterCurrent"); dt.Set("periodicUntil", 5.0);
        dt.Set("rows", new List<DowntimeIntervalSettings> { DowntimeIntervalSettings.Of("m", 10, 5, code: "PM") });
        dt.Set("repairBy.team", "mech");
        dc.Downtimes.Add(dt);
        var dback = ConfigJson.Deserialize(ConfigJson.Serialize(dc)).Downtimes[0];
        Check(dback.Get<SamplerSettings>("timeToFailure")?.ToString() == "ExponentialMean~60" && dback.Settings.Mode == StopMode.AfterCurrent
              && dback.Settings.PeriodicUntil == 5.0 && dback.Settings.Rows[0].Code == "PM" && dback.Settings.RepairBy.Team == "mech",
              "a downtime's typed settings round-trip");
        string derr = null;
        try { ConfigJson.Deserialize("{\"format\":2,\"kind\":\"model\",\"model\":{\"Downtimes\":[{\"Settings\":{\"ttf\":1}}]}}"); }
        catch (FormatException ex) { derr = ex.Message; }
        Check(derr != null && derr.Contains("ttf"), "an unknown downtime setting fails: " + derr);

        // an element's typed settings: written under their paths, read as the type's settings
        string hand = "{\"format\":2,\"kind\":\"model\",\"model\":{\"MaxSimulationTime\":100,\"Elements\":[" +
                      "{\"Id\":\"q\",\"Type\":\"Queue\",\"Name\":\"q\",\"Settings\":{\"capacity\":4,\"offerScan\":2.0}}," +
                      "{\"Id\":\"c\",\"Type\":\"Combiner\",\"Name\":\"c\",\"Settings\":{\"requirements\":[1,2],\"delayStrategy\":{\"strategyType\":\"Uniform\",\"uniformMin\":1,\"uniformMax\":3}}}]}}";
        var hc = ConfigJson.Deserialize(hand);
        Check(hc.MaxSimulationTime == 100 && hc.Elements.Count == 2, "a hand-written model reads");
        var hp = hc.Elements[0];
        Check(hp.Settings is QueueSettings qs && qs.Capacity == 4 && qs.OfferScan == 2, "the settings are the type's, an integer where one is wanted");
        Check(hc.Elements[1].Get<int[]>("requirements", null)?.SequenceEqual(new[] { 1, 2 }) == true, "[1, 2] is an int[]");
        Check(hc.Elements[1].Get<double>("delayStrategy.uniformMax", 0) == 3, "a nested group by its path");
        Check(ConfigJson.Serialize(ConfigJson.Deserialize(ConfigJson.Serialize(hc))) == ConfigJson.Serialize(hc), "typed settings round-trip");
        try { ConfigJson.Deserialize(hand.Replace("capacity", "capacty")); Check(false, "an unknown setting fails"); }
        catch (FormatException x) { Check(x.Message.Contains("capacty") && x.Message.Contains("capacity") && x.Message.Contains("'q'"), "an unknown setting names the element and the closest one: " + x.Message); }
        try { new ElementConfig("q", "Queue", "q").Set("delayStrategy.constantValue", 2); Check(false, "Set of an undeclared path fails"); }
        catch (ArgumentException x) { Check(x.Message.Contains("delayStrategy.constantValue"), "Set names the path: " + x.Message); }
        try { ConfigJson.Deserialize(hand.Replace("\"format\":2", "\"format\":1")); Check(false, "format 1 refused"); }
        catch (FormatException x) { Check(x.Message.Contains("older"), "an older format is refused: " + x.Message); }
    }

    static void TestStudyFile()
    {
        var model = ReferenceModels.All().First(m => m.Key == "basic_line").Value;
        var spec = new StudySpec { Horizon = 500, Replications = 3, Seed = 5, Factors = "{\"buffer.capacity\": [2, 4]}", Metrics = "out=sink.input", Detail = "metrics" };
        string json = StudySpec.Serialize(model, spec);
        var (m2, s2) = StudySpec.Deserialize(json);
        Check(StudySpec.Serialize(m2, s2) == json, "the study file round-trips");
        Check(s2.Replications == 3 && s2.Seed == 5 && s2.Factors == spec.Factors && s2.Detail == "metrics", "the spec's fields");
        var (m3, s3) = StudySpec.Deserialize(ConfigJson.Serialize(model));
        Check(m3.Elements.Count == model.Elements.Count && s3.Replications == 1 && s3.Horizon == -1, "a model file: the defaults");
        try { StudySpec.Deserialize("{\"format\":2,\"kind\":\"study\",\"model\":{},\"study\":{\"Replicas\":3}}"); Check(false, "unknown spec member"); }
        catch (FormatException e) { Check(e.Message.Contains("Replicas"), "an unknown spec member is named: " + e.Message); }
    }

    static void TestStudySpecRuns()
    {
        var model = ReferenceModels.All().First(m => m.Key == "basic_line").Value;
        string q = model.Elements.First(e => e.Type == "Queue").Name, k = model.Elements.First(e => e.Type == "Sink").Name;
        var spec = new StudySpec
        {
            Horizon = 300, Replications = 2, Seed = 3,
            Factors = "{\"" + q + ".capacity\": [1, 3, 5]}", Where = q + "_capacity > 1",
            Metrics = "{\"out\": \"" + k + ".input\"}", Derived = "half=out/2", Detail = "metrics",
        };
        var study = spec.Build(model, out var options, out var warnings);
        var results = study.Run();
        options.Finish(results);
        Check(results.Scenarios.Count == 2, $"where keeps 2 of the 3 levels ({results.Scenarios.Count})");
        // an empty scenario list beside factors is no scenarios (it was refused as "factors and scenarios both")
        var empty = new StudySpec { Horizon = 300, Factors = "{\"" + q + ".capacity\": [1, 3]}", Scenarios = "[]",
                                    Metrics = "{\"out\": \"" + k + ".input\"}" };
        Check(empty.Build(model, out _, out _).Run().Scenarios.Count == 2, "scenarios=[] with factors runs the factors");
        Check(results.MetricNames.Contains("out") && results.MetricNames.Contains("half"), "metric and derived metric");
        Check(results.Runs.All(r => r.Error == null && Math.Abs(r.Metrics["half"] - r.Metrics["out"] / 2) < 1e-12), "derived per run");

        // a derived metric reads the factors by their where names, each run at its scenario's level
        var withFactor = new StudySpec { Horizon = 300, Replications = 2, Seed = 3, Factors = "{\"" + q + ".capacity\": [1, 3]}",
                                         Metrics = "{\"out\": \"" + k + ".input\"}", Derived = "profit=10*out-100*" + q + "_capacity" };
        var fr = withFactor.Build(model, out var fo, out _).Run();
        fo.Finish(fr);
        var capOf = fr.Scenarios.ToDictionary(sc => sc.Name, sc => double.Parse(sc.Parameters[0].Value, System.Globalization.CultureInfo.InvariantCulture));
        Check(fr.Runs.Count == 4 && fr.Runs.All(r => r.Error == null && Math.Abs(r.Metrics["profit"] - (10 * r.Metrics["out"] - 100 * capOf[r.Scenario])) < 1e-9)
              && capOf.Values.Distinct().Count() == 2,
              "derived reads the scenario's factor level: " + string.Join(", ", fr.Runs.Select(r => $"{r.Scenario}: {r.Metrics["profit"]}")));
        try { new StudySpec { Factors = "{\"" + q + ".capacity\": [1, 3]}", Metrics = "{\"out\": \"" + k + ".input\"}", Derived = "y=out*nothing" }.Build(model, out _, out _); Check(false, "unknown name"); }
        catch (ArgumentException e) { Check(e.Message.Contains("unknown name nothing") && e.Message.Contains("the factors are " + q + "_capacity"), "the error lists the factors: " + e.Message); }

        // a scenario that omits a factor: refused, each missing factor named with the model's value to copy
        var probe = new Study(model);
        string qBase = probe.CurrentLevel(q + ".capacity"), sBase = probe.CurrentLevel("srv.capacity");
        Check(qBase == model.Elements.First(e => e.Name == q).Get<int>("capacity").ToString(System.Globalization.CultureInfo.InvariantCulture) && sBase != null,
              $"the model's value of a factor path ({qBase}, {sBase})");
        Check(probe.CurrentLevel("nowhere.capacity") == null && probe.CurrentLevel("srv.nokey") == null, "a path that names nothing has no value");
        try
        {
            new StudySpec { Horizon = 300, Scenarios = "[{\"name\": \"a\", \"" + q + ".capacity\": 2, \"srv.capacity\": 2}, {\"name\": \"b\"}]",
                            Metrics = "{\"out\": \"" + k + ".input\"}" }.Build(model, out _, out _);
            Check(false, "an incomplete scenario is refused");
        }
        catch (ArgumentException e)
        {
            Check(e.Message.Contains($"'b' gives no value for {q}.capacity (the model's value: {qBase}), srv.capacity ({sBase})")
                  && e.Message.Contains("every scenario gives every factor any of them gives"), "the missing factors with their values: " + e.Message);
        }

        var manual = new Study(model).WithRunTime(300).WithReplications(2).WithSeed(3);
        manual.Factor(q + ".capacity", "3", "5");
        manual.Metric("out", k + ".input");
        var m = manual.Run();
        var a = results.Runs.Select(r => r.Metrics["out"]).ToList();
        var b = m.Runs.Select(r => r.Metrics["out"]).ToList();
        Check(a.SequenceEqual(b), $"the same runs as the Study API ({string.Join(",", a)} vs {string.Join(",", b)})");

        var answer = StudySpec.Answer(results, spec.Full, warnings, StudySpec.Settings(study));
        string text = MiniJson.Serialize(answer);
        var back = (Dictionary<string, object>)MiniJson.Parse(text);
        var scenarios = ((List<object>)back["scenarios"]);
        var first = (Dictionary<string, object>)scenarios[0];
        var outMetric = (Dictionary<string, object>)((Dictionary<string, object>)first["metrics"])["out"];
        Check(scenarios.Count == 2 && outMetric.ContainsKey("mean") && outMetric.ContainsKey("halfWidth") && (long)outMetric["n"] == 2, "the answer: per scenario, mean ± half-width, n");
        Check(!first.ContainsKey("elements"), "detail=metrics: no element KPIs");
        var settings = ((Dictionary<string, object>)back["settings"]);
        Check((long)settings["replications"] == 2 && (string)settings["seeds"] == "3..4", "the settings");
        try { new StudySpec { Detail = "all" }.Build(model, out _, out _); Check(false, "bad detail"); }
        catch (ArgumentException e) { Check(e.Message.Contains("detail"), e.Message); }
        try { new StudySpec { Metrics = "x=nowhere.input" }.Build(model, out _, out _); Check(false, "bad metric"); }
        catch (ArgumentException e) { Check(e.Message.Contains("cannot run"), e.Message); }
    }

    static void TestDefaultCapacityNote()
    {
        // basic_line with a server twice as slow as the arrivals: its Queue (capacity 100, the default) fills
        var model = ReferenceModels.BasicLine();
        model.Elements.First(e => e.Name == "srv").Set("delayStrategy.exponentialRate", 0.5);
        var spec = new StudySpec { Horizon = 600, Replications = 2, Metrics = "out=sink.input;qmax=q.content_max" };
        var study = spec.Build(model, out var options, out var warnings);
        var results = study.Run();
        options.Finish(results);
        var with = StudySpec.Answer(results, spec.Full, warnings, StudySpec.Settings(study), study.Model);
        var without = StudySpec.Answer(results, spec.Full, warnings, StudySpec.Settings(study));
        var notes = ((List<object>)with["warnings"]).Cast<string>().Where(w => w.Contains("Queue 'q'")).ToList();
        Check(notes.Count == 1 && notes[0].Contains("capacity 100, the default") && notes[0].Contains("2 of 2 runs")
              && notes[0].Contains("unlimited"), "the full default-capacity Queue is noted once: " + string.Join(" | ", notes));
        Check(MiniJson.Serialize(with["scenarios"]) == MiniJson.Serialize(without["scenarios"]), "the note changes no number");
        Check(!((List<object>)without["warnings"]).Cast<string>().Any(w => w.Contains("Queue 'q'")), "no model given: no note");

        // a capacity the study sets is chosen, not the default: no note, even at 100
        var chosen = new StudySpec { Horizon = 600, Factors = "q.capacity=100|200", Metrics = "out=sink.input" };
        var cs = chosen.Build(model, out var co, out var cw);
        var cr = cs.Run();
        co.Finish(cr);
        Check(!((List<object>)StudySpec.Answer(cr, false, cw, null, cs.Model)["warnings"]).Cast<string>().Any(w => w.Contains("Queue 'q'")),
              "a capacity set by a factor is not noted");

        // the default capacity never reached (the original server keeps up): no note
        var calm = ReferenceModels.BasicLine();
        var ks = new StudySpec { Horizon = 600, Metrics = "out=sink.input" }.Build(calm, out var ko, out var kw);
        var kr = ks.Run();
        ko.Finish(kr);
        Check(StudySpec.DefaultCapacityNotes(ks.Model, kr).Count == 0, "a Queue that never filled is not noted");
    }

    static void TestWarningsOfTheConfig()
    {
        const string Old = "Walk grid 'Floor' was baked before something on its floor changed.";
        var model = ReferenceModels.BasicLine();
        string plain = ConfigJson.Serialize(model), print = ModelComparison.Fingerprint(model);
        Check(!plain.Contains("\"Warnings\""), "a model without them is written as before");
        model.Warnings.Add(Old);
        model.Warnings.Add(Old);
        Check(ConfigJson.Deserialize(ConfigJson.Serialize(model)).Warnings.Count == 2, "they travel in the model's file, to the runner");
        Check(ModelComparison.Fingerprint(model) == print && ModelComparison.Changes(ReferenceModels.BasicLine(), model).Count == 0, "the model is the same one");

        var study = new StudySpec { Horizon = 300, Replications = 2, Metrics = "out=sink.input" }.Build(model, out var options, out var warnings);
        Check(study.Check().Warnings.Count(w => w.Contains(Old)) == 1, "a check says it");
        var results = study.Run();
        options.Finish(results);
        Check(results.Runs.All(r => r.Results.Info.Warnings.Count(w => w.Text.Contains(Old)) == 1), "each run keeps it with its results");
        warnings = StudySpec.Checked(study);
        var told = ((List<object>)StudySpec.Answer(results, false, warnings)["warnings"]).Cast<string>().ToList();
        Check(told.Count(w => w.Contains(Old)) == 1, "the answer says it once: " + string.Join(" | ", told));

        // one layout of two: once too, after its name
        var two = new Study(ReferenceModels.BasicLine()) { RunTime = 300 };
        two.Layout("Near", model).Factor(Study.LayoutFactor, Study.BaseLayout, "Near").Metric("out", "sink.input");
        told = ((List<object>)StudySpec.Answer(two.Run(), false, StudySpec.Checked(two))["warnings"]).Cast<string>().Where(w => w.Contains(Old)).ToList();
        Check(told.Count == 1 && told[0].Contains("Near"), "of one layout: once, with its name: " + string.Join(" | ", told));
    }

    static void TestModelWarnings()
    {
        // basic_line routed by a label nothing sets: the model warns once per run, at the first item (a time per seed)
        var model = ReferenceModels.BasicLine();
        var srv = model.Elements.First(e => e.Name == "srv");
        srv.Set("outputStrategy.strategyType", "Expression");
        srv.Set("outputStrategy.routingExpression", "item.tpye == 'P' ? 0 : 0");
        var spec = new StudySpec { Horizon = 300, Replications = 3, Metrics = "out=sink.input" };
        var study = spec.Build(model, out var options, out var warnings);
        var results = study.Run();
        options.Finish(results);
        Check(results.Runs.Count == 3 && results.Runs.All(r => r.Results != null && r.Results.Info.Warnings.Count == 1
                                                               && r.Results.Info.Warnings[0].Text.Contains("'tpye' is not set")),
              "each run's results carry its model warning");
        var back = ResultSetJson.Deserialize(ResultSetJson.Serialize(results));
        Check(back.Runs.Select(r => string.Join("|", r.Results.Info.Warnings)).SequenceEqual(results.Runs.Select(r => string.Join("|", r.Results.Info.Warnings))),
              "the warnings travel in the result set's JSON (the runner's answer)");
        var notes = ((List<object>)StudySpec.Answer(results, false, warnings)["warnings"]).Cast<string>().Where(w => w.StartsWith("[SimuLean] t=")).ToList();
        Check(notes.Count == 1 && notes[0].Contains("'tpye' is not set") && (results.Runs.Select(r => r.Results.Info.Warnings[0].Text).Distinct().Count() == 1
                                                                           || notes[0].Contains("more run(s) of this answer")),
              "one line for the three runs: " + string.Join(" | ", notes));

        var calm = new StudySpec { Horizon = 300, Metrics = "out=sink.input" }.Build(ReferenceModels.BasicLine(), out var co, out var cw);
        var cr = calm.Run();
        co.Finish(cr);
        Check(StudySpec.ModelWarningNotes(cr).Count == 0 && cr.Runs.All(r => r.Results.Info.Warnings.Count == 0), "no warning, no line");

        // how often, after the runs; a command that also logged the text does not list it twice
        var often = new ResultSet();
        foreach (int seed in new[] { 1, 2 })
            often.Runs.Add(new ResultRun { Scenario = "s", Seed = seed, Warnings = new List<RunWarning> { new RunWarning($"[SimuLean] t={seed} 'M' warned", 10 * seed) } });
        string line = StudySpec.ModelWarningNotes(often).Single();
        Check(line.EndsWith("(and in 1 more run(s) of this answer, at other times) (it happened 10 times in the run)"), "one line for runs that differ in how often: " + line);
        Check(RunWarning.Says(new[] { "a (it happened 3 times in the run)" }, "a") && !RunWarning.Says(new[] { "ab" }, "a"), "the logged copy of a counted warning is the same warning");
        Check(RunWarning.Says(new[] { "Scenario 'A': a" }, "a") && RunWarning.Says(new[] { "Scenarios 'A', 'B' and 2 more: a (it happened 3 times in the run)" }, "a") && RunWarning.Says(new[] { "Layout 'U-line': a" }, "a"),
              "also when it is told of a scenario or a layout");
        Check(!RunWarning.Says(new[] { "Scenario 'A': b a", "Team 'T': a", "Scenario 'A': ab" }, "a"), "another warning that holds its text is not it");

        // what the check told of each scenario, with the number of each, is not told again for the runs together
        const string Few = "[SimuLean] 'Press' asks for 5 of team 'Crew', and the team has ";
        var lacking = new ResultSet();
        foreach (int members in new[] { 1, 2, 2 })
            lacking.Runs.Add(new ResultRun { Scenario = "Crew=" + members, Seed = 1, Warnings = new List<RunWarning> { new RunWarning(Few + members, members == 1 ? 1 : 7) } });
        List<string> Lacks(params string[] told) => ((List<object>)StudySpec.Answer(lacking, false, told.ToList())["warnings"]).Cast<string>().Where(w => w.Contains(Few)).ToList();
        var checkedBoth = new[] { "Scenario 'Crew=1': " + Few + 1, "Scenario 'Crew=2': " + Few + 2 };
        Check(Lacks(checkedBoth).SequenceEqual(checkedBoth), "each once: " + string.Join(" | ", Lacks(checkedBoth)));
        Check(Lacks(Few + 1, Few + 2).Count == 2, "also when they name no scenario: " + string.Join(" | ", Lacks(Few + 1, Few + 2)));
        Check(Lacks(checkedBoth[0]).Count == 2 && Lacks().Count == 1, "one that was not told of every number still is: " + string.Join(" | ", Lacks(checkedBoth[0])));

        // twelve causes in one run: the first ten, then a count; the same kind twice in a run (two elements) is two causes
        var set = new ResultSet();
        var run = new ResultRun { Scenario = "s", Results = new RunResults() };
        foreach (char c in "abcdefghijkl") run.Results.Info.Warnings.Add(new RunWarning("[SimuLean] t=1 '" + c + "' warned"));
        set.Runs.Add(run);
        var capped = StudySpec.ModelWarningNotes(set);
        Check(capped.Count == StudySpec.MaxModelWarnings + 1 && capped.Last().Contains("2 more model warning(s)"), "capped: " + string.Join(" | ", capped));
        var twice = new ResultSet();
        foreach (int seed in new[] { 1, 2 })
        {
            var r = new ResultRun { Scenario = "s", Seed = seed, Results = new RunResults() };
            r.Results.Info.Warnings.Add(new RunWarning($"[SimuLean] t={seed} 'M1' warned"));
            r.Results.Info.Warnings.Add(new RunWarning($"[SimuLean] t={seed} 'M2' warned"));
            twice.Runs.Add(r);
        }
        var two = StudySpec.ModelWarningNotes(twice);
        Check(two.Count == 2 && two.All(w => w.EndsWith("(and in 1 more run(s) of this answer, at other times)")), "per cause over the runs: " + string.Join(" | ", two));
    }

    static Dictionary<string, object> Metric(Dictionary<string, object> scenario, string block, string metric)
        => (Dictionary<string, object>)((Dictionary<string, object>)(block == null ? scenario : (Dictionary<string, object>)scenario[block])["metrics"])[metric];

    static double Num(object o) => Convert.ToDouble(o, System.Globalization.CultureInfo.InvariantCulture);

    static void TestPairedAndRange()
    {
        // two service rates of basic_line, 10 replications on the same seeds (common random numbers)
        var model = ReferenceModels.BasicLine();
        var spec = new StudySpec { Horizon = 500, Replications = 10, Factors = "srv.delayStrategy.exponentialRate=1.25|1.35",
                                   Metrics = "wait=q.stay_avg;out=sink.input", Detail = "full", CompareTo = "1" };
        var study = spec.Build(model, out var options, out var warnings);
        var results = study.Run();
        options.Finish(results);
        var answer = (Dictionary<string, object>)MiniJson.Parse(MiniJson.Serialize(
            StudySpec.Answer(results, spec.Full, warnings, StudySpec.Settings(study), study.Model, spec.CompareTo)));
        var scenarios = ((List<object>)answer["scenarios"]).Cast<Dictionary<string, object>>().ToList();
        Check(scenarios.Count == 2, "two scenarios");
        bool ordered = true;
        foreach (var sc in scenarios)
            foreach (var m in new[] { "wait", "out" })
            {
                var iv = Metric(sc, null, m);
                ordered &= iv.ContainsKey("min") && iv.ContainsKey("max") && Num(iv["min"]) <= Num(iv["mean"]) && Num(iv["mean"]) <= Num(iv["max"]);
            }
        Check(ordered, "detail=full: min <= mean <= max for every metric");
        Check(!scenarios[0].ContainsKey("paired") && scenarios[1].ContainsKey("paired"), "the reference has no paired block, the other has");
        var paired = (Dictionary<string, object>)scenarios[1]["paired"];
        Check((string)paired["to"] == (string)scenarios[0]["scenario"], "compareTo by position names the reference: " + paired["to"]);
        var pw = Metric(scenarios[1], "paired", "wait");
        var a = Metric(scenarios[0], null, "wait");
        var b = Metric(scenarios[1], null, "wait");
        Check(Num(pw["n"]) == 10 && Math.Abs(Num(pw["diff"]) - (Num(b["mean"]) - Num(a["mean"]))) < 1e-9,
              $"diff = the difference of the means over 10 pairs ({pw["diff"]})");
        double unpaired = Math.Sqrt(Num(a["halfWidth"]) * Num(a["halfWidth"]) + Num(b["halfWidth"]) * Num(b["halfWidth"]));
        Check(Num(pw["halfWidth"]) < unpaired, $"common seeds: the paired half-width {pw["halfWidth"]} < the unpaired {unpaired}");

        // detail=metrics: no range (smaller answers); a single run: no range either
        var small = new StudySpec { Horizon = 500, Replications = 3, Metrics = "wait=q.stay_avg" };
        var ss = small.Build(model, out var so, out var sw);
        var sr = ss.Run();
        so.Finish(sr);
        var sm = Metric((Dictionary<string, object>)((List<object>)StudySpec.Answer(sr, small.Full, sw)["scenarios"])[0], null, "wait");
        Check(!sm.ContainsKey("min") && !sm.ContainsKey("max"), "detail=metrics: mean, halfWidth, n only");
        Check(!StudySpec.IntervalOf(new[] { 4.0 }, 0.95, true).ContainsKey("min"), "one value: no range");

        // the reference by name (any case); an unknown one fails before any run, listing the scenarios
        var names = study.Plan().Select(p => p.Name).ToList();
        Check(StudySpec.ScenarioNamed(names, names[1].ToUpperInvariant()) == names[1], "by name, ignoring case");
        try { new StudySpec { Factors = "srv.delayStrategy.exponentialRate=1.25|1.35", Metrics = "out=sink.input", CompareTo = "Base" }.Build(model, out _, out _); Check(false, "unknown compareTo"); }
        catch (ArgumentException e) { Check(e.Message.Contains("compareTo") && e.Message.Contains("1 = '"), e.Message); }
        // the study file carries it (the runner answers the same)
        var back = StudySpec.Deserialize(StudySpec.Serialize(model, spec)).spec;
        Check(back.CompareTo == "1", "compareTo in the study file");
    }

    static void TestStudyMetricNotes()
    {
        var model = ReferenceModels.BasicLine();
        var spec = new StudySpec { Horizon = 200, Metrics = "srcStay=src.stay_avg;exitUtil=sink.utilization;exitStay=sink.stay_avg;wait=q.stay_avg;out=sink.input" };
        spec.Build(model, out _, out var warnings);
        Check(warnings.Exists(w => w.Contains("'srcStay'") && w.Contains("'src' is a Source") && w.Contains("src.state:BLOCKED")), "a Source's stay_avg: " + string.Join(" | ", warnings));
        Check(warnings.Exists(w => w.Contains("'exitUtil'") && w.Contains("'sink' is a Sink") && w.Contains("sink.tis_avg")), "a Sink's utilization points to tis_avg");
        Check(warnings.Exists(w => w.Contains("'exitStay'")), "a Sink's stay_avg");
        Check(!warnings.Exists(w => w.Contains("'wait'") || w.Contains("'out'")), "a Queue's stay and a Sink's input: no warning");

        // an expression is not a metric path: the error points to derived
        try { new StudySpec { Metrics = "L=q.content_avg+srv.content_avg" }.Build(model, out _, out _); Check(false, "an expression as a metric is refused"); }
        catch (ArgumentException e) { Check(e.Message.Contains("derived=L=a+b"), "the error points to derived: " + e.Message); }
        try { new StudySpec { Metrics = "L=(q.content_avg)" }.Build(model, out _, out _); Check(false, "a parenthesis is refused"); }
        catch (ArgumentException e) { Check(e.Message.Contains("derived"), "unknown scope or owner: points to derived: " + e.Message); }

        // a derived metric that reads nothing is the same constant in every run: a warning, not an error
        new StudySpec { Horizon = 200, Metrics = "out=sink.input", Derived = "stalls=0;twice=2*out" }.Build(model, out var options, out var w2);
        Check(w2.Exists(w => w.Contains("derived 'stalls' reads no metric")) && !w2.Exists(w => w.Contains("'twice'")), "a constant derived metric is noted: " + string.Join(" | ", w2));
        Check(options.Warnings.Count == 1, "the options carry it");
        new StudySpec { Horizon = 200, Factors = "q.capacity=5|10", Metrics = "out=sink.input", Derived = "cost=10*q_capacity" }.Build(model, out var o3, out _);
        Check(o3.Warnings.Count == 0, "a derived metric reading a factor is not constant");

        // a range lo..hi is the optimiser's: a study lists its levels
        try { new StudySpec { Factors = "q.capacity=1..10", Metrics = "out=sink.input" }.Build(model, out _, out _); Check(false, "a range level is refused"); }
        catch (Exception e) when (e is ArgumentException || e is FormatException) { Check(e.Message.Contains("lists its levels") && e.Message.Contains("simulean_optimize_start"), e.Message); }
    }

    static void TestStudyLevelNotes()
    {
        // the queue never holds 50: its capacity does not bind, and with common random numbers the levels give identical runs
        var model = ReferenceModels.BasicLine();
        var spec = new StudySpec { Horizon = 200, Replications = 2, Factors = "q.capacity=50|80;srv.delayStrategy.exponentialRate=1.25|1.4", Metrics = "out=sink.input;wait=q.stay_avg" };
        var study = spec.Build(model, out var options, out var warnings);
        var results = study.Run();
        options.Finish(results);
        var answer = (Dictionary<string, object>)MiniJson.Parse(MiniJson.Serialize(StudySpec.Answer(results, spec.Full, warnings, StudySpec.Settings(study), study.Model)));
        var notes = ((List<object>)answer["warnings"]).Cast<string>().ToList();
        Check(notes.Exists(n => n.StartsWith("Factor 'q.capacity': every level (50|80) gave the same results (q.content_max ") && n.Contains("never reached the smallest capacity, 50")),
              "the capacity that never binds is noted: " + string.Join(" | ", notes));
        Check(!notes.Exists(n => n.Contains("'srv.delayStrategy.exponentialRate'")), "a factor that changes the results is not");
        var first = (Dictionary<string, object>)((Dictionary<string, object>)((List<object>)answer["scenarios"])[0])["parameters"];
        Check(!(first["q.capacity"] is string) && Num(first["q.capacity"]) == 50, "a number level is echoed as a number: " + first["q.capacity"]?.GetType().Name);
        Check(StudySpec.TypedLevel("true") is bool b && b && StudySpec.TypedLevel("Fifo") as string == "Fifo" && StudySpec.TypedLevel("1,2") as string == "1,2",
              "a bool as a bool, an option or a list as its text");
    }

    static void TestCompactAnswer()
    {
        // three replications of basic_line: the end reasons counted, no model block, no null first error, short numbers
        var model = ReferenceModels.BasicLine();
        var spec = new StudySpec { Horizon = 300, Replications = 3, Metrics = "wait=q.stay_avg;out=sink.input" };
        var study = spec.Build(model, out var options, out var warnings);
        var results = study.Run();
        options.Finish(results);
        var compact = (Dictionary<string, object>)((List<object>)StudySpec.Answer(results, spec.Full, warnings, StudySpec.Settings(study), study.Model)["scenarios"])[0];
        var reasons = (Dictionary<string, object>)compact["endReasons"];
        Check(reasons.Count == 1 && (int)reasons["Horizon"] == 3, "the end reasons counted: " + MiniJson.Serialize(reasons));
        Check(!compact.ContainsKey("model") && !compact.ContainsKey("firstError") && !compact.ContainsKey("deadlocked") && !compact.ContainsKey("perRun"),
              "compact: no model block when no run stalled, no null field, no runs: " + string.Join(", ", compact.Keys));
        double raw = results.Runs.Average(r => r.Metrics["wait"]);
        double shown = Num(Metric(compact, null, "wait")["mean"]);
        Check(shown == StudySpec.Significant(raw, StudySpec.CompactDigits) && Math.Abs(shown - raw) <= 1e-5 * Math.Abs(raw) && shown.ToString("R", System.Globalization.CultureInfo.InvariantCulture).Length <= 8,
              $"compact: {StudySpec.CompactDigits} significant digits ({raw} -> {shown})");

        // detail=full: every digit, the model block, each run's end reason and metric values in seed order
        var full = (Dictionary<string, object>)((List<object>)StudySpec.Answer(results, true, warnings, StudySpec.Settings(study), study.Model)["scenarios"])[0];
        double fullMean = Num(Metric(full, null, "wait")["mean"]);
        Check(Math.Abs(fullMean - raw) < 1e-12 * Math.Max(1, Math.Abs(raw)) && fullMean != shown, $"full: the mean at full precision ({fullMean})");
        Check(full.ContainsKey("model") && full.ContainsKey("elements"), "full: the model block and the KPIs");
        var perRun = ((List<object>)full["perRun"]).Cast<Dictionary<string, object>>().ToList();
        Check(perRun.Count == 3 && perRun.Select(r => (int)r["seed"]).SequenceEqual(results.Runs.Select(r => r.Seed))
              && perRun.All(r => (string)r["endReason"] == "Horizon")
              && perRun.Select(r => Num(((Dictionary<string, object>)r["metrics"])["out"])).SequenceEqual(results.Runs.Select(r => r.Metrics["out"])),
              "full: perRun gives each run's seed, end reason and metric values");
        Check(MiniJson.Serialize(full["endReasons"]) == MiniJson.Serialize(compact["endReasons"]), "the counts in both");

        // a run that deadlocks (the end condition 'when empty'): the reason, the count of deadlocked runs, the model block
        var dead = ReferenceModels.DeadlockDeadEnd();
        dead.StopWhenEmpty = true;
        var ds = new StudySpec { Replications = 2, Metrics = "span=model.end_time" };
        var dstudy = ds.Build(dead, out var dopt, out var dw);
        var dres = dstudy.Run();
        dopt.Finish(dres);
        var stuck = (Dictionary<string, object>)((List<object>)StudySpec.Answer(dres, false, dw)["scenarios"])[0];
        var dreasons = (Dictionary<string, object>)stuck["endReasons"];
        bool deadlocked = dres.Runs.All(r => r.Results.Info.Deadlocked);
        Check(!deadlocked || ((int)stuck["deadlocked"] == 2 && stuck.ContainsKey("model")),
              "a deadlock: counted and the model block shown: " + MiniJson.Serialize(stuck));
        Check(deadlocked, "the reference model deadlocks: " + MiniJson.Serialize(dreasons));

        // a failed run: its error, and in perRun
        var set = new ResultSet { Name = "t" };
        set.MetricNames.Add("out");
        set.Scenarios.Add(new ResultScenario { Name = "A" });
        var good = new ResultRun { Scenario = "A", Replication = 1, Seed = 1 };
        good.Metrics["out"] = 10;
        set.Runs.Add(good);
        set.Runs.Add(new ResultRun { Scenario = "A", Replication = 2, Seed = 2, Error = "boom" });
        var withError = (Dictionary<string, object>)((List<object>)StudySpec.Answer(set, true, null)["scenarios"])[0];
        Check((string)withError["firstError"] == "boom" && ((List<object>)withError["perRun"]).Cast<Dictionary<string, object>>().Any(r => r.TryGetValue("error", out object x) && (string)x == "boom"),
              "a failed run: firstError and perRun carry it");
        // a run that ended without a value: the mean is of the others, and the answer says so
        List<string> Said() => ((List<object>)StudySpec.Answer(set, false, null)["warnings"]).Cast<string>().Where(w => w.Contains("'out' has a value in")).ToList();
        Check(Said().Count == 0, "every run that ended has its value: nothing said");
        set.Runs[1].Error = null;
        Check(Said().Count == 1 && Said()[0].Contains("in 1 of 2 runs"), "one of two runs without a value: " + string.Join(" | ", Said()));
    }

    // the arguments of a page's next: "… top=25 offset=50 sort=-out"
    static (int top, int offset, string sort) NextOf(string next)
    {
        int Int(string key) => int.Parse(System.Text.RegularExpressions.Regex.Match(next, @"\b" + key + @"=(\d+)").Groups[1].Value);
        var sort = System.Text.RegularExpressions.Regex.Match(next, @"\bsort=(\S+)");
        return (Int("top"), Int("offset"), sort.Success ? sort.Groups[1].Value : "");
    }

    static void TestElementKpisByType()
    {
        var spec = new StudySpec { Horizon = 300, Replications = 2, Detail = "full" };
        var study = spec.Build(ReferenceModels.OperatorPoolModel(), out var options, out var warnings);
        var results = study.Run();
        options.Finish(results);
        var answer = (Dictionary<string, object>)MiniJson.Parse(MiniJson.Serialize(StudySpec.Answer(results, spec.Full, warnings, StudySpec.Settings(study), study.Model)));
        var scenario = (Dictionary<string, object>)((List<object>)answer["scenarios"])[0];
        var stats = ((List<object>)scenario["elements"]).Cast<Dictionary<string, object>>()
            .ToDictionary(e => (string)e["name"], e => ((Dictionary<string, object>)e["stats"]).Keys.OrderBy(k => k, StringComparer.Ordinal).ToList());
        string Of(string name) => string.Join(",", stats[name]);
        Check(Of("sink") == "input,tis_avg", "a sink: its input and time in system only: " + Of("sink"));
        Check(Of("src") == "output", "a source: its output only: " + Of("src"));
        Check(!stats["q"].Contains("utilization") && stats["q"].Contains("stay_avg"), "a queue: its stays, no utilisation: " + Of("q"));
        Check(stats["a"].Contains("utilization") && stats["a"].Contains("stay_avg"), "a server: every KPI: " + Of("a"));
    }

    // The sink tallies each item's age split by a rare label that some replications never see (seeded: about 3 in 7 runs see
    // none, so 12 runs mix both): the full answer gives every tally statistic of the tally and of each split value under
    // the names a study metric takes, with the metric's mean — a split's count averaged with 0 for the runs without one,
    // its other statistics over the runs that have a value — and the result-set export (JSON round trip, long tables)
    // carries them with the same summary. A split by a label of many values lists the MaxTallySplits with the most
    // values and counts the others.
    static void TestTalliesInFullAnswerAndExport()
    {
        var model = ReferenceModels.BasicLine();
        model.Elements.Find(e => e.Name == "src").Set("exitLabels", new List<string> { "cut = pick(0.03, 'late', 0.97, 'early')" });
        var sink = model.Elements.Find(e => e.Name == "sink");
        sink.Set("tallies", new List<string> { "cycle = age" });
        sink.Set("tallySplit", "cut");
        const int reps = 12;
        var spec = new StudySpec { Horizon = 30, Replications = reps, Seed = 1, Detail = "full",
                                   Metrics = "late=sink.tally:cycle[late]:count;lateMean=sink.tally:cycle[late]:mean;p95=sink.tally:cycle:p95" };
        var study = spec.Build(model, out var options, out var warnings);
        var set = study.Run();
        options.Finish(set);
        var late = set.Runs.Where(r => r.Error == null).Select(r => r.Metrics["late"]).ToList();
        Check(late.Count == reps && late.Any(v => v == 0) && late.Any(v => v > 0), "some runs see a late item, some none: " + string.Join(", ", late));

        var answer = (Dictionary<string, object>)MiniJson.Parse(MiniJson.Serialize(StudySpec.Answer(set, spec.Full, warnings, StudySpec.Settings(study), study.Model)));
        var scenario = (Dictionary<string, object>)((List<object>)answer["scenarios"])[0];
        Dictionary<string, object> StatsOf(string element)
            => (Dictionary<string, object>)((List<object>)scenario["elements"]).Cast<Dictionary<string, object>>().First(e => (string)e["name"] == element)["stats"];
        var stats = StatsOf("sink");
        foreach (string stat in ResultMetrics.TallyStatistics)
            foreach (string split in new[] { null, "early", "late" })
                Check(stats.ContainsKey(ResultMetrics.Tally("cycle", stat, split)), $"the full answer gives {ResultMetrics.Tally("cycle", stat, split)}: " + string.Join(", ", stats.Keys));
        var tallyKeys = stats.Keys.Where(ResultMetrics.IsTally).ToList();
        Check(tallyKeys.Take(ResultMetrics.TallyStatistics.Count).All(k => !k.Contains("[")), "the tally's own statistics first, then its splits: " + string.Join(", ", tallyKeys));
        bool Same(object a, object b) => a != null && b != null && Math.Abs(Num(a) - Num(b)) <= 1e-9 * Math.Max(1, Math.Abs(Num(b)));
        Check(Same(stats["tally:cycle[late]:count"], Metric(scenario, null, "late")["mean"]) && Math.Abs(Num(stats["tally:cycle[late]:count"]) - late.Average()) < 1e-9,
              $"a split's count: the metric's mean, 0 in the runs without one ({stats["tally:cycle[late]:count"]} / {late.Average()})");
        Check(Same(stats["tally:cycle[late]:mean"], Metric(scenario, null, "lateMean")["mean"]), "a split's mean: the metric's mean over the runs with a value");
        Check(Same(stats["tally:cycle:p95"], Metric(scenario, null, "p95")["mean"]), "the tally's p95: the metric's mean");
        Check(!StatsOf("srv").Keys.Any(ResultMetrics.IsTally), "an element without tallies gives none");
        var compact = (Dictionary<string, object>)((List<object>)StudySpec.Answer(set, false, warnings)["scenarios"])[0];
        Check(!compact.ContainsKey("elements"), "detail=metrics: no elements block (the compact answer is unchanged)");

        var exported = ResultSetJson.FromJson(ResultSetJson.ToJson(set));
        var summary = exported.SummaryOf(exported.Scenarios[0].Name).Find(ResultScope.Element, "sink");
        Check(summary != null && summary.TryGet("tally:cycle[late]:count", out var count) && count.N == reps && Math.Abs(count.Mean - late.Average()) < 1e-9,
              "the export carries the split's count, summarised over every run");
        var row = set.SummaryTable().Rows.FirstOrDefault(r => (string)r[2] == "sink" && (string)r[5] == "tally:cycle[late]:count");
        Check(row != null && Convert.ToInt32(row[6]) == reps, "the summary table: one row per tally statistic, n = the runs");
        Check(set.ResultsTable().Rows.Count(r => (string)r[4] == "sink" && (string)r[7] == "tally:cycle:p95") == reps, "the results table: each run's tally statistics");

        var many = ReferenceModels.BasicLine();
        many.Elements.Find(e => e.Name == "src").Set("exitLabels", new List<string> { "code = floor(uniform(0, 30))" });
        var mSink = many.Elements.Find(e => e.Name == "sink");
        mSink.Set("tallies", new List<string> { "cycle = age" });
        mSink.Set("tallySplit", "code");
        var mSpec = new StudySpec { Horizon = 400, Replications = 2, Seed = 1, Detail = "full" };
        var mStudy = mSpec.Build(many, out var mOptions, out var mWarnings);
        var mSet = mStudy.Run();
        mOptions.Finish(mSet);
        var mAnswer = (Dictionary<string, object>)MiniJson.Parse(MiniJson.Serialize(StudySpec.Answer(mSet, mSpec.Full, mWarnings)));
        var mSinkEntry = ((List<object>)((Dictionary<string, object>)((List<object>)mAnswer["scenarios"])[0])["elements"]).Cast<Dictionary<string, object>>().First(e => (string)e["name"] == "sink");
        var mStats = (Dictionary<string, object>)mSinkEntry["stats"];
        var counts = mStats.Keys.Where(k => k.StartsWith("tally:cycle[", StringComparison.Ordinal) && k.EndsWith(":count", StringComparison.Ordinal)).ToList();
        var summarySink = mSet.SummaryOf(mSet.Scenarios[0].Name).Find(ResultScope.Element, "sink");
        var allCounts = summarySink.Metrics.Where(k => k.StartsWith("tally:cycle[", StringComparison.Ordinal) && k.EndsWith(":count", StringComparison.Ordinal)).ToList();
        double lowestShown = counts.Min(k => Num(mStats[k]));
        Check(allCounts.Count == 30 && counts.Count == StudySpec.MaxTallySplits && mStats.ContainsKey("tally:cycle:p95"),
              $"{allCounts.Count} split values: the answer lists {counts.Count} and the tally itself");
        Check(mSinkEntry.TryGetValue("tallySplitsLeftOut", out object left) && Num(((Dictionary<string, object>)left)["cycle"]) == allCounts.Count - StudySpec.MaxTallySplits,
              "the others are counted under tallySplitsLeftOut: " + MiniJson.Serialize(mSinkEntry.TryGetValue("tallySplitsLeftOut", out object l2) ? l2 : null));
        Check(allCounts.Where(k => !counts.Contains(k)).All(k => summarySink[k].Mean <= lowestShown), "the splits with the most values are the ones listed");
        Check(!ElementOf(scenario, "sink").ContainsKey("tallySplitsLeftOut"), "a tally within the limit counts nothing left out");
    }

    static Dictionary<string, object> ElementOf(Dictionary<string, object> scenario, string element)
        => ((List<object>)scenario["elements"]).Cast<Dictionary<string, object>>().First(e => (string)e["name"] == element);

    static void TestTeamsAndListsInFullAnswer()
    {
        foreach (var (model, factors, block) in new[]
        {
            (ReferenceModels.OperatorPoolModel(), "team:ops.members=1|2|3;q.capacity=50|100|150|200", "teams"),
            (ReferenceModels.ListCombiner(), "comb.delayStrategy.constantValue=1|1.25|1.5|1.75|2|2.25", "lists"),
        })
        {
            Dictionary<string, object> AnswerOf(string detail)
            {
                var spec = new StudySpec { Horizon = 300, Replications = 2, Detail = detail, Metrics = "out=sink.input", Factors = factors };
                var study = spec.Build(model, out var options, out var warnings);
                var results = study.Run();
                options.Finish(results);
                return (Dictionary<string, object>)MiniJson.Parse(MiniJson.Serialize(StudySpec.Answer(results, spec.Full, warnings, StudySpec.Settings(study), study.Model)));
            }
            var full = AnswerOf("full");
            var compact = AnswerOf("metrics");
            var all = ((List<object>)full["scenarios"]).Cast<Dictionary<string, object>>().ToList();
            Check(all.All(sc => sc.ContainsKey(block) && ((List<object>)sc[block]).Count > 0
                                && ((List<object>)sc[block]).Cast<Dictionary<string, object>>().All(o => o.ContainsKey("name") && ((Dictionary<string, object>)o["stats"]).Count > 0)),
                  $"detail=full: every scenario gives its {block} with their statistics");
            Check(((List<object>)compact["scenarios"]).Cast<Dictionary<string, object>>().All(sc => !sc.ContainsKey("teams") && !sc.ContainsKey("lists")),
                  "detail=metrics: no teams / lists (the compact answer is unchanged)");

            // the blocks count in the page size: a page fits, and walking the pages gives every scenario whole
            int limit = AnswerPages.SizeOf(full) / 3;
            var cut = AnswerPages.Study(full, more: "x", maxChars: limit);
            Check(AnswerPages.SizeOf(cut) <= limit && cut.ContainsKey("table"), $"{block}: the cut answer fits ({AnswerPages.SizeOf(cut)} <= {limit})");
            var (top, offset, sort) = NextOf((string)((Dictionary<string, object>)cut["page"])["next"]);
            var walked = new List<object>();
            for (int guard = 0; guard < 100; guard++)
            {
                var p = AnswerPages.Study(full, top, sort, offset, "x", limit);
                Check(AnswerPages.SizeOf(p) <= limit || ((List<object>)p["scenarios"]).Count == 1, $"{block}: a page fits ({AnswerPages.SizeOf(p)})");
                walked.AddRange((List<object>)p["scenarios"]);
                var pg = (Dictionary<string, object>)p["page"];
                if (!pg.ContainsKey("next")) break;
                (top, offset, sort) = NextOf((string)pg["next"]);
            }
            string Key(object sc) => (string)((Dictionary<string, object>)sc)["scenario"];
            var byName = all.ToDictionary(sc => (string)sc["scenario"], sc => MiniJson.Serialize(sc));
            Check(walked.Count == all.Count && walked.Select(Key).Distinct().Count() == all.Count && walked.All(sc => byName[Key(sc)] == MiniJson.Serialize(sc)),
                  $"{block}: the pages give every scenario once, whole ({walked.Count} of {all.Count})");
        }
    }

    static void TestOptimizationExtras()
    {
        var set = new ResultSet { Name = "GA", Source = "optimization" };
        set.Metadata.Add(new KeyValuePair<string, string>(StudySpec.SequenceRowsKey + "seq_T", "[\"A\",\"B\",\"C\"]"));
        void Candidate(double fitness, string members, string order, string error = null)
        {
            var c = new ResultCandidate { Fitness = fitness, Error = error };
            c.Parameters.Add(new KeyValuePair<string, string>("W_members", members));
            c.Parameters.Add(new KeyValuePair<string, string>("seq_T", order));
            c.Metrics["fin"] = -fitness;
            set.Candidates.Add(c);
        }
        Candidate(-12, "5", "0,1,2"); Candidate(-10, "4", "2,0,1"); Candidate(-10, "4", "2,0,1"); Candidate(-11, "6", "1,0,2");
        Candidate(double.NegativeInfinity, "9", "0,1,2", "boom"); Candidate(-9.5, "3", "0,2,1", "failed run");
        var history = new ResultTable("history", "iteration", "evaluations", "best_fitness", "elapsed_s");
        history.Add(0, 10, -12.0, 0.1); history.Add(1, 10, -12.0, 0.2); history.Add(1, 20, -10.0, 0.3);
        set.Extra.Add(history);

        var extras = StudySpec.OptimizationExtras(set, 2, true);
        var cands = ((List<object>)extras["candidates"]).Cast<Dictionary<string, object>>().ToList();
        Check(cands.Count == 2 && Num(cands[0]["fitness"]) == -10 && Num(cands[1]["fitness"]) == -11,
              "the best distinct valid candidates by fitness, as many as top: " + MiniJson.Serialize(cands));
        Check(MiniJson.Serialize(cands[0]["values"]) == "{\"W_members\":\"4\"}" && MiniJson.Serialize(((Dictionary<string, object>)cands[0]["orders"])["seq_T"]) == "[\"C\",\"A\",\"B\"]",
              "values without the sequences; each order by row id: " + MiniJson.Serialize(cands[0]));
        Check(((List<object>)StudySpec.OptimizationExtras(set, 0, true)["candidates"]).Count == 3, "top=0: every distinct valid one up to the default");
        var h = ((List<object>)extras["history"]).Cast<List<object>>().ToList();
        Check(h.Count == 2 && Num(h[1][1]) == 20 && Num(h[1][2]) == -10, "the history where it changed: " + MiniJson.Serialize(h));
        Check(StudySpec.OptimizationExtras(new ResultSet { Source = "study" }, 5, true).Count == 0, "another set adds nothing");

        // the order of the tasks of a large work: whole for the best, how it begins for the others
        var works = new ResultSet { Name = "GA", Source = "optimization" };
        string Order(int first) => string.Join(" > ", Enumerable.Range(first, 60).Select(i => "task " + i));
        for (int i = 0; i < 2; i++)
        {
            var c = new ResultCandidate { Fitness = -i };
            c.Parameters.Add(new KeyValuePair<string, string>("Site.taskOrder", Order(i)));
            works.Candidates.Add(c);
        }
        string OrderAt(bool full, int i) => (string)((Dictionary<string, object>)((Dictionary<string, object>)((List<object>)StudySpec.OptimizationExtras(works, 0, full)["candidates"])[i])["values"])["Site.taskOrder"];
        Check(OrderAt(false, 0) == Order(0), "the best order is whole");
        Check(OrderAt(false, 1).StartsWith("task 1 > task 2 > task 3 > …") && OrderAt(false, 1).Contains("60 tasks"), "another one tells how it begins: " + OrderAt(false, 1));
        Check(OrderAt(true, 1) == Order(1), "detail=full gives them all");
    }

    static void TestAnswerPages()
    {
        // 4 x 4 x 2 = 32 scenarios, two metrics; a small limit stands for the tool's
        var model = ReferenceModels.BasicLine();
        foreach (string detail in new[] { "metrics", "full" })
        {
            var spec = new StudySpec { Horizon = 200, Replications = 2, Detail = detail, Metrics = "out=sink.input;wait=q.stay_avg",
                                       Factors = "q.capacity=1|2|3|4;srv.delayStrategy.exponentialRate=1|1.1|1.2|1.3;src.interArrivalDistribution.exponentialRate=1|0.9" };
            var study = spec.Build(model, out var options, out var warnings);
            var results = study.Run();
            options.Finish(results);
            var whole = (Dictionary<string, object>)MiniJson.Parse(MiniJson.Serialize(StudySpec.Answer(results, spec.Full, warnings, StudySpec.Settings(study), study.Model)));
            var all = (List<object>)whole["scenarios"];
            Check(all.Count == 32, "32 scenarios: " + all.Count);
            int limit = detail == "full" ? 30000 : 6000;
            Check(AnswerPages.SizeOf(whole) > limit, $"{detail}: the whole answer is over the limit ({AnswerPages.SizeOf(whole)})");
            Check(ReferenceEquals(AnswerPages.Study(whole, maxChars: 10_000_000), whole), "an answer within the limit is answered as it is");

            // over the limit: a table of the first ones by the first metric, saying it is cut and how to read the rest
            var cut = AnswerPages.Study(whole, more: "simulean_results action=read resultSet=last", maxChars: limit);
            Check(AnswerPages.SizeOf(cut) <= limit, $"{detail}: the cut answer fits ({AnswerPages.SizeOf(cut)} <= {limit})");
            Check(!cut.ContainsKey("scenarios") && cut.ContainsKey("table") && cut.ContainsKey("settings") && cut.ContainsKey("warnings") && cut.ContainsKey("errors"),
                  "a table instead of the scenarios; settings, errors and warnings kept: " + string.Join(", ", cut.Keys));
            var page = (Dictionary<string, object>)cut["page"];
            string note = (string)page["note"];
            Check((bool)page["truncated"] && (int)page["scenarios"] == 32 && note.Contains("32 scenarios") && note.Contains("detail=full")
                  && note.Contains("simulean_results action=export") && note.Contains("sort="), "the note says it is cut and how to read the rest: " + note);
            var table = (Dictionary<string, object>)cut["table"];
            var rows = ((List<object>)table["rows"]).Cast<List<object>>().ToList();
            Check(((List<object>)table["columns"]).Cast<string>().SequenceEqual(new[] { "scenario", "out", "out ±", "wait", "wait ±" }), "the table's columns");
            var outs = rows.Select(r => Num(r[1])).ToList();
            Check(outs.SequenceEqual(outs.OrderBy(x => x)) && rows.Count == (int)page["shown"], "sorted by the first metric, ascending");
            Check(((string)page["next"]).StartsWith("simulean_results action=read resultSet=last top=") && ((string)page["next"]).Contains("offset=0 sort=out"),
                  "next: the exact arguments of the first page: " + page["next"]);

            // walking the pages from the table's next until a page has none gives every scenario once, whole
            foreach (string order in new[] { null, "-wait", "out desc" })
            {
                var (top, offset, sort) = order == null ? NextOf((string)page["next"]) : (7, 0, order);
                var walked = new List<object>();
                for (int guard = 0; guard < 100; guard++)
                {
                    var p = AnswerPages.Study(whole, top, sort, offset, "simulean_results action=read resultSet=last", limit);
                    Check(AnswerPages.SizeOf(p) <= limit || ((List<object>)p["scenarios"]).Count == 1, $"a page fits ({AnswerPages.SizeOf(p)})");
                    Check(MiniJson.Serialize(p["settings"]) == MiniJson.Serialize(whole["settings"]) && MiniJson.Serialize(p["warnings"]) == MiniJson.Serialize(whole["warnings"]),
                          "every page keeps the settings and warnings");
                    walked.AddRange((List<object>)p["scenarios"]);
                    var pg = (Dictionary<string, object>)p["page"];
                    if (!pg.ContainsKey("next")) break;
                    (top, offset, sort) = NextOf((string)pg["next"]);
                }
                string Key(object sc) => (string)((Dictionary<string, object>)sc)["scenario"];
                Check(walked.Count == 32 && walked.Select(Key).Distinct().Count() == 32, $"{detail} {order}: the pages give every scenario once ({walked.Count})");
                var byName = all.ToDictionary(Key, sc => MiniJson.Serialize(sc));
                Check(walked.All(sc => byName[Key(sc)] == MiniJson.Serialize(sc)), $"{detail} {order}: each scenario as the whole answer gives it");
            }
            // plan order: the pages concatenated are the whole list
            var plan = new List<object>();
            for (int off = 0; off < 32; off += 5) plan.AddRange((List<object>)AnswerPages.Study(whole, 5, "", off, "x", 10_000_000)["scenarios"]);
            Check(MiniJson.Serialize(plan) == MiniJson.Serialize(all), $"{detail}: pages in plan order concatenated = the whole scenarios list");
        }
        // a page past the end, a bad sort, a bad top
        var small = (Dictionary<string, object>)MiniJson.Parse(MiniJson.Serialize(StudySpec.Answer(
            new StudySpec { Horizon = 50, Metrics = "out=sink.input" }.Build(model, out var so, out var sw).Run(), false, sw)));
        var past = AnswerPages.Study(small, 5, "", 10);
        Check(((List<object>)past["scenarios"]).Count == 0 && ((string)((Dictionary<string, object>)past["page"])["note"]).Contains("past the last"), "a page past the end says so");
        try { AnswerPages.Study(small, 5, "outt"); Check(false, "an unknown sort metric"); }
        catch (ArgumentException e) { Check(e.Message.Contains("sort: no metric 'outt'") && e.Message.Contains("out"), e.Message); }
        try { AnswerPages.Study(small, -1); Check(false, "a negative top"); }
        catch (ArgumentException e) { Check(e.Message.StartsWith("top:"), e.Message); }
        Check(AnswerPages.SizeOf(new Dictionary<string, object> { ["a"] = new List<object> { 1, "x" } }) == "{\n  \"a\": [\n    1,\n    \"x\"\n  ]\n}".Length,
              "the size of an answer as a client indents it");
    }

    static void TestModelPages()
    {
        // every reference model, described compact and full, with and without parameters, and its logic: a small limit
        // stands for the tool's
        int paged = 0;
        foreach (var (name, model) in ReferenceModels.All().Select(kv => (kv.Key, kv.Value)))
            foreach (var answer in new[]
                     {
                         ModelDescription.Of(model), ModelDescription.Of(model, full: true), ModelDescription.Of(model, parameters: false),
                         SimuLean.Logic.ModelLogic.Of(model).ToData(),
                     })
            {
                string whole = MiniJson.Serialize(answer);
                Check(ReferenceEquals(AnswerPages.Parts(answer, 0, "simulean_model", 10_000_000), answer), $"{name}: an answer within the limit is answered as it is");
                int limit = Math.Max(600, AnswerPages.SizeOf(answer) / 3);
                if (AnswerPages.SizeOf(answer) <= limit) continue;
                paged++;
                var pages = new List<IDictionary<string, object>>();
                int offset = 0, parts = -1;
                for (int guard = 0; guard < 1000; guard++)
                {
                    var page = AnswerPages.Parts(answer, offset, "simulean_model detail=full", limit);
                    var info = (Dictionary<string, object>)page["page"];
                    Check(AnswerPages.SizeOf(page) <= limit || (int)info["shown"] == 1, $"{name}: a page fits ({AnswerPages.SizeOf(page)} <= {limit}) or holds one part");
                    Check((int)info["offset"] == offset && (int)info["shown"] > 0 && ((string)info["holds"]).Length > 0, $"{name}: the page says what it holds");
                    Check(parts < 0 || (int)info["parts"] == parts, "every page counts the same parts");
                    parts = (int)info["parts"];
                    Check(((Dictionary<string, object>)info["contents"]).Values.Sum(c => (int)c) == parts, "contents counts every part");
                    pages.Add(page);
                    if (!info.TryGetValue("next", out object next)) break;
                    Check(((string)next).StartsWith("simulean_model detail=full offset=") && ((string)info["note"]).Contains("next"), $"{name}: next and the note: {next}");
                    int to = int.Parse(System.Text.RegularExpressions.Regex.Match((string)next, @"offset=(\d+)").Groups[1].Value);
                    Check(to == offset + (int)info["shown"], "next starts after this page");
                    offset = to;
                }
                Check(pages.Count > 1, $"{name}: several pages ({pages.Count})");
                Check(MiniJson.Serialize(AnswerPages.Join(pages)) == whole, $"{name}: the pages joined are the whole answer");
                Check(MiniJson.Serialize(answer) == whole, "paging does not change the answer");
            }
        Check(paged > 20, "answers paged: " + paged);
        // a page past the end; a negative offset
        var basic = ModelDescription.Of(ReferenceModels.BasicLine());
        var past = (Dictionary<string, object>)AnswerPages.Parts(basic, 10_000, "simulean_model")["page"];
        Check((int)past["shown"] == 0 && ((string)past["note"]).Contains("past the last"), "a page past the end says so");
        try { AnswerPages.Parts(basic, -1); Check(false, "a negative offset"); }
        catch (ArgumentException e) { Check(e.Message.StartsWith("offset:"), e.Message); }
        // a part larger than a page: a page of its own, saying how to read it smaller
        var one = AnswerPages.Parts(basic, 0, "simulean_model", 100);
        var oneInfo = (Dictionary<string, object>)one["page"];
        Check((int)oneInfo["shown"] == 1 && ((string)oneInfo["note"]).Contains("object=<its name>"), "one part over the limit: " + oneInfo["note"]);
    }

    static void TestVocabularySections()
    {
        var whole = Vocabulary.Describe();
        var index = Vocabulary.Index(whole, 8000);
        var sections = ((List<object>)index["sections"]).Cast<Dictionary<string, object>>().ToList();
        Check(sections.Select(e => (string)e["section"]).SequenceEqual(whole.Keys) && sections.All(e => (int)e["size"] > 0 && ((string)e["holds"]).Length > 0),
              "the index lists every section with its size and what it holds");
        Check(Vocabulary.Sections.Select(x => x.name).SequenceEqual(whole.Keys), "every section of Describe is described");
        Check(((string)index["ask"]).Contains("section=all") && ((string)index["ask"]).Contains("section=<name>"), "the index says how to ask: " + index["ask"]);
        Check(AnswerPages.SizeOf(index) < AnswerPages.MaxChars, "the index is small: " + AnswerPages.SizeOf(index));
        // every section, merged, is the whole vocabulary; all is the whole
        var merged = new Dictionary<string, object>();
        foreach (string name in whole.Keys)
            foreach (var kv in Vocabulary.Section(whole, name)) merged[kv.Key] = kv.Value;
        Check(MiniJson.Serialize(merged) == MiniJson.Serialize(whole), "the sections together are the whole vocabulary");
        Check(ReferenceEquals(Vocabulary.Section(whole, "all"), whole), "section=all is the whole");
        var two = Vocabulary.Section(whole, "paths, Statistics");
        Check(two.Count == 2 && two.ContainsKey("paths") && two.ContainsKey("statistics"), "several, any case");
        // a large section lists its parts; the parts together are the section
        foreach (var e in sections.Where(e => e.ContainsKey("parts")))
        {
            string name = (string)e["section"];
            var parts = ((List<object>)e["parts"]).Cast<string>().ToList();
            var joined = Vocabulary.Section(whole, string.Join(",", parts.Select(x => name + "." + x)));
            Check(MiniJson.Serialize(joined[name]) == MiniJson.Serialize(whole[name]), $"the parts of {name} together are the section");
        }
        Check(sections.Any(e => e.ContainsKey("parts")), "a section over the limit lists its parts");
        var study = Vocabulary.Section(whole, "arguments.study");
        Check(((List<object>)study["arguments"]).Count == 1 && (string)((Dictionary<string, object>)((List<object>)study["arguments"])[0])["concept"] == "study", "a concept by name");
        try { Vocabulary.Section(whole, "statistic"); Check(false, "an unknown section"); }
        catch (ArgumentException e) { Check(e.Message.Contains("no section 'statistic'") && e.Message.Contains("statistics"), e.Message); }
        try { Vocabulary.Section(whole, "arguments.nothing"); Check(false, "an unknown part"); }
        catch (ArgumentException e) { Check(e.Message.Contains("no part 'nothing'") && e.Message.Contains("study"), e.Message); }
    }

    static void TestStudyInputs()
    {
        var f = StudyInputs.FactorsOf("{\"Src.tableSource\": \"sql: SELECT a; b\", \"Srv.capacity\": [1, 2.5], \"Q.flag\": true}");
        Check(f.Count == 3 && f[0].levels[0] == "sql: SELECT a; b" && f[1].levels.SequenceEqual(new[] { "1", "2.5" }) && f[2].levels[0] == "true", "JSON factors");
        Check(StudyInputs.FactorsOf("a.b=1|2;c.d=x").Count == 2, "shorthand factors");
        Check(StudyInputs.FactorsOf("[{\"path\": \"Srv.capacity\", \"values\": [3]}]")[0].levels[0] == "3", "array factors");
        Check(StudyInputs.MetricsOf("[{\"name\": \"out\", \"path\": \"Sink.input\"}]")[0] == ("out", "Sink.input"), "array metrics");
        // the shorthand splits at the first '=' outside brackets: a level may hold '=', a label filter keeps its own
        var tally = StudyInputs.FactorsOf("Exit.tallies=tis=age");
        Check(tally.Count == 1 && tally[0].path == "Exit.tallies" && tally[0].levels.SequenceEqual(new[] { "tis=age" }), "a level holding '=': " + tally[0].path);
        var team = StudyInputs.FactorsOf("team:W.members[skill=weld]=1|2");
        Check(team[0].path == "team:W.members[skill=weld]" && team[0].levels.SequenceEqual(new[] { "1", "2" }), "a label filter's '=' stays in the path");
        Check(StudyInputs.MetricsOf("late=wait>=60;eq=a==b")[0] == ("late", "wait>=60") && StudyInputs.MetricsOf("late=wait>=60;eq=a==b")[1] == ("eq", "a==b"),
              "a derived expression holding '=' (>=, ==)");
        Check(StudyInputs.MetricsOf("t=Exit.tally:tis[kind=A]:mean")[0] == ("t", "Exit.tally:tis[kind=A]:mean"), "a split value in a metric path");
        try { StudyInputs.FactorsOf("{\"a\": "); Check(false, "bad JSON"); }
        catch (ArgumentException e) { Check(e.Message.Contains("not valid JSON"), e.Message); }
        // metrics joined by ',' are named as such (read as one path they failed as an unknown statistic 'input,b=…')
        try { StudyInputs.MetricsOf("out=Exit.input,setups=Press.setups"); Check(false, "metrics joined by ','"); }
        catch (ArgumentException e) { Check(e.Message.Contains("separate them with ';'"), e.Message); }
        Check(StudyInputs.MetricsOf("u=team:W.members[skill=weld,shift=a].utilization")[0].Item2 == "team:W.members[skill=weld,shift=a].utilization",
              "a ',' inside a label filter is not two metrics");
    }

    static void TestViewOnlyReactionLevelNote()
    {
        var model = ReferenceModels.BasicLine();
        var look = new ReactionConfig("Look", "src");
        look.Set("signal", "ItemExited");
        look.AddAction("SetItemLook", color: "red", scale: 1.5);
        model.Reactions.Add(look);
        var spec = new StudySpec { Horizon = 200, Replications = 2, Factors = "reaction:Look.reactionEnabled=true|false", Metrics = "out=sink.input" };
        var study = spec.Build(model, out var options, out var warnings);
        var results = study.Run();
        options.Finish(results);
        var notes = StudySpec.IdenticalLevelNotes(results, study.Model);
        Check(notes.Count == 1 && notes[0].Contains("as expected") && notes[0].Contains("view only") && !notes[0].Contains("may not bind"),
              "a view-only reaction's factor: identical results are expected: " + string.Join(" | ", notes));
    }

    static string RepoRoot()
    {
        var d = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !System.IO.File.Exists(System.IO.Path.Combine(d.FullName, "CLAUDE.md"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Repository root (CLAUDE.md) not found.");
    }

    static (int code, Dictionary<string, object> json, string err) Cli(params string[] args)
    {
        var o = new System.IO.StringWriter();
        var e = new System.IO.StringWriter();
        int code = SimuLean.Runner.RunnerCli.Run(args, o, e);
        string text = o.ToString().Trim();
        return (code, text.StartsWith("{") ? (Dictionary<string, object>)MiniJson.Parse(text) : null, e.ToString());
    }

    static void TestFingerprint()
    {
        string sources = EngineFingerprint.OfSources(System.IO.Path.Combine(RepoRoot(), "Assets", "SimuLean.Net"),
                                                     System.IO.Path.Combine(RepoRoot(), "Assets", "SimuLean.UserLogic"),
                                                     System.IO.Path.Combine(RepoRoot(), "Assets", "SimuLean.Continuous", "Engine"));
        Check(sources == EngineBuild.Fingerprint, $"the build's fingerprint {EngineBuild.Fingerprint} = the sources' {sources}");
        Check(sources.Length == 16 && sources.All(c => "0123456789abcdef".IndexOf(c) >= 0), "16 hex digits");
        var (code, json, _) = Cli("version");
        Check(code == 0 && (string)json["kind"] == "version" && (string)json["engine"] == sources && (long)json["format"] == ConfigJson.FormatVersion, "version");
        foreach (string line in PrebuiltRunnerWarnings(sources)) Console.WriteLine("  WARNING: " + line);
    }

    /// <summary>The prebuilt runners under Tools/Runner/dist (publish.ps1's output, git-ignored) whose engine is not the
    /// sources': a warning here (the editor never uses them: it checks the fingerprint itself; the release builds its own
    /// and refuses one of another engine).</summary>
    static List<string> PrebuiltRunnerWarnings(string sources)
    {
        var warnings = new List<string>();
        string dist = System.IO.Path.Combine(RepoRoot(), "Tools", "Runner", "dist");
        if (!System.IO.Directory.Exists(dist)) return warnings;
        bool windows = System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows);
        foreach (string dir in System.IO.Directory.GetDirectories(dist))
        {
            // only this machine's runners can be asked their engine
            string exe = System.IO.Path.Combine(dir, windows ? "simulean.exe" : "simulean");
            string rid = System.IO.Path.GetFileName(dir);
            if (!System.IO.File.Exists(exe) || windows != rid.StartsWith("win", StringComparison.Ordinal)) continue;
            string engine = null;
            try
            {
                var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "version") { RedirectStandardOutput = true, UseShellExecute = false });
                string output = p.StandardOutput.ReadToEnd();
                p.WaitForExit(30000);
                if (MiniJson.Parse(output.Trim()) is Dictionary<string, object> o) engine = o.TryGetValue("engine", out object e) ? e as string : null;
            }
            catch (Exception e) { engine = "(does not answer: " + e.Message + ")"; }
            if (engine != sources)
                warnings.Add($"the prebuilt runner Tools/Runner/dist/{rid} was built from engine {engine ?? "?"}, the sources are {sources}: " +
                             "rebuild it with 'powershell -File Tools/Runner/publish.ps1' (or delete it).");
        }
        return warnings;
    }

    static void TestRunnerRun()
    {
        var model = ReferenceModels.All().First(m => m.Key == "basic_line").Value;
        string q = model.Elements.First(e => e.Type == "Queue").Name, k = model.Elements.First(e => e.Type == "Sink").Name;
        var spec = new StudySpec { Horizon = 300, Replications = 2, Factors = "{\"" + q + ".capacity\": [2, 4]}", Metrics = "out=" + k + ".input" };
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "simulean-runnertests-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        try
        {
            string file = System.IO.Path.Combine(dir, "study.json"), outFile = System.IO.Path.Combine(dir, "results.json");
            System.IO.File.WriteAllText(file, StudySpec.Serialize(model, spec));
            var (code, json, err) = Cli("run", file, "--quiet");
            Check(code == 0 && (string)json["kind"] == "results" && (string)json["engine"] == EngineBuild.Fingerprint, "run: kind results, engine: " + err);
            var scenarios = (List<object>)json["scenarios"];
            Check(scenarios.Count == 2, "two scenarios");

            var study = spec.Build(model, out var options, out var warnings);
            var direct = StudySpec.Answer(study.Run(), spec.Full, warnings, StudySpec.Settings(study));
            string Means(List<object> sc) => string.Join(",", sc.Select(x => MiniJson.Serialize(((Dictionary<string, object>)x)["metrics"])));
            Check(Means(scenarios) == Means((List<object>)MiniJson.Parse(MiniJson.Serialize(direct["scenarios"]))), "the same metrics as the engine's answer");

            var (code2, json2, _) = Cli("run", file, "--out", outFile, "--threads", "2", "--quiet");
            Check(code2 == 0 && json2 == null && System.IO.File.Exists(outFile), "--out writes the file, nothing on the output");
            var fromFile = (Dictionary<string, object>)MiniJson.Parse(System.IO.File.ReadAllText(outFile));
            Check(Means((List<object>)fromFile["scenarios"]) == Means(scenarios), "threads give the same results");

            var (code3, json3, _) = Cli("validate", file);
            Check(code3 == 0 && (string)json3["kind"] == "validation" && (long)json3["scenarios"] == 2 && (bool)json3["ok"], "validate");

            System.IO.File.WriteAllText(file, ConfigJson.Serialize(model));
            var (code4, json4, _) = Cli("run", file, "--quiet");
            Check(code4 == 0 && ((List<object>)json4["scenarios"]).Count == 1, "a model file runs as one scenario");
            Check((string)json4["simulean"] == SimuLeanVersion.Current && ((List<object>)json4["warnings"]).Count == 0, "an answer says the version; nothing to warn of");

            // what reading the file warns of is in the answer, not only on the standard error
            string Newer(string text) => text.Replace("\"simulean\":\"" + SimuLeanVersion.Current, "\"simulean\":\"99.0.0");
            bool Told(Dictionary<string, object> answer) => ((List<object>)answer["warnings"]).Any(w => ((string)w).Contains("made with SimuLean 99.0.0"));
            System.IO.File.WriteAllText(file, Newer(ConfigJson.Serialize(model)));
            Check(Told(Cli("run", file, "--quiet").json) && Told(Cli("validate", file).json), "a model of a newer version is told by run and validate");
            System.IO.File.WriteAllText(file, Newer(StudyBatch.Serialize(study.Batch())));
            Check(Told(Cli("run", file, "--quiet").json), "and a batch");
        }
        finally { System.IO.Directory.Delete(dir, true); }
    }

    static void TestRunnerDowntimeMetricsAndNoProgress()
    {
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "simulean-runnertests-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        try
        {
            string file = System.IO.Path.Combine(dir, "study.json");
            // repair crews and preemption: the metrics read in the runner as in the engine
            var crew = ReferenceModels.RepairCrew();
            var spec = new StudySpec { Horizon = 3000, Metrics = "rep=downtime:machineFail@m1.repairs;pre=team:mech.preemptions;jobs=m1.interruptions" };
            System.IO.File.WriteAllText(file, StudySpec.Serialize(crew, spec));
            var (code, json, err) = Cli("run", file, "--quiet");
            Check(code == 0 && (string)json["kind"] == "results", "run: " + err);
            var metrics = (Dictionary<string, object>)((Dictionary<string, object>)((List<object>)json["scenarios"])[0])["metrics"];
            var study = spec.Build(crew, out _, out _);
            var direct = study.Run().Runs[0].Metrics;
            foreach (string m in new[] { "rep", "pre", "jobs" })
                Check(Convert.ToDouble(((Dictionary<string, object>)metrics[m])["mean"]) == direct[m], $"{m}: the runner's value is the engine's ({direct[m]})");
            // a downtime on several targets read together is valid; a misspelt statistic is not
            System.IO.File.WriteAllText(file, StudySpec.Serialize(crew, new StudySpec { Metrics = "r=downtime:machineFail.repairs" }));
            var (okCode, okJson, _) = Cli("validate", file);
            Check(okCode == 0 && okJson != null && (string)okJson["kind"] == "validation", $"validate: a downtime on all its targets (exit {okCode})");
            System.IO.File.WriteAllText(file, StudySpec.Serialize(crew, new StudySpec { Metrics = "r=downtime:machineFail.repairz" }));
            var (vcode, vjson, _) = Cli("validate", file);
            Check(vcode == 2 && vjson != null && (string)vjson["kind"] == "error" && ((string)vjson["message"]).Contains("'repairs'"),
                  $"validate (the study checked on the built model) names the downtime's statistics (exit {vcode}): {(vjson == null ? "" : MiniJson.Serialize(vjson))}");

            // the no-progress end condition: in the model file and as a study option
            var dead = ReferenceModels.DeadlockDeadEnd();
            var tick = new ReactionConfig("tick");
            tick.Set("signal", "Every");
            tick.Set("period", 7.0);
            dead.Reactions.Add(tick);
            Check(ConfigJson.Deserialize(ConfigJson.Serialize(new SimulationConfig { StopWhenNoProgressFor = 25 })).StopWhenNoProgressFor == 25,
                  "the model file keeps the setting");
            string EndReason(StudySpec s)
            {
                System.IO.File.WriteAllText(file, StudySpec.Serialize(dead, s));
                var (c, j, e) = Cli("run", file, "--quiet");
                if (c != 0) return "error: " + e + (j != null ? MiniJson.Serialize(j) : "");
                var sc = (Dictionary<string, object>)((List<object>)j["scenarios"])[0];
                var reasons = (Dictionary<string, object>)sc["endReasons"];
                return reasons.Count == 1 ? reasons.Keys.First() : "several: " + MiniJson.Serialize(reasons);
            }
            string r;
            Check((r = EndReason(new StudySpec { Metrics = "span=model.end_time" })) == "Horizon", "off: the ticks hide the deadlock: " + r);
            Check((r = EndReason(new StudySpec { Metrics = "span=model.end_time", NoProgress = 50 })) == "NoProgress", "the study option ends the run: " + r);
            dead.StopWhenNoProgressFor = 50;
            Check((r = EndReason(new StudySpec { Metrics = "span=model.no_progress_time" })) == "NoProgress", "the model's setting ends the run: " + r);
            Check((r = EndReason(new StudySpec { Metrics = "span=model.end_time", NoProgress = 0 })) == "Horizon", "noProgress 0 switches it off: " + r);
        }
        finally { System.IO.Directory.Delete(dir, true); }
    }

    static void TestRunnerErrors()
    {
        void Fails(string what, string expected, params string[] args)
        {
            var (code, json, _) = Cli(args);
            Check(code == 2 && json != null && (string)json["kind"] == "error" && ((string)json["message"]).Contains(expected),
                  $"{what}: exit {code}, {(json == null ? "no JSON" : (string)json["message"])}");
        }
        Fails("unknown command", "Unknown command", "frobnicate");
        Fails("no file", "give the study file", "run");
        Fails("unknown option", "Unknown option", "run", "x.json", "--fast");
        Fails("missing file", "nowhere.json", "run", "nowhere.json");
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "simulean-runnertests-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        try
        {
            string file = System.IO.Path.Combine(dir, "bad.json");
            System.IO.File.WriteAllText(file, "{\"format\":9,\"kind\":\"study\",\"model\":{}}");
            Fails("a newer format", "format 9", "run", file);
            System.IO.File.WriteAllText(file, "{\"format\":9,\"kind\":\"study\",\"simulean\":\"99.0.0\",\"model\":{}}");
            Fails("a file of a newer version", "made with SimuLean 99.0.0", "run", file);
            var model = ReferenceModels.All().First(m => m.Key == "basic_line").Value;
            System.IO.File.WriteAllText(file, StudySpec.Serialize(model, new StudySpec { Metrics = "x=nowhere.input" }));
            Fails("a study that cannot run", "cannot run", "run", file);
        }
        finally { System.IO.Directory.Delete(dir, true); }
    }

    // the result set without what changes from run to run of the same work (wall-clock time, creation date)
    static string Comparable(ResultSet set)
    {
        var o = ResultSetJson.ToJson(set);
        o.Remove("created");
        foreach (Dictionary<string, object> r in (List<object>)o["runs"]) r.Remove("elapsed");
        return MiniJson.Serialize(o);
    }

    static void TestResultSetJson()
    {
        foreach (var kv in ReferenceModels.All().Take(8))
        {
            var st = new Study(kv.Value).WithRunTime(Math.Min(kv.Value.MaxSimulationTime, 400)).WithReplications(2);
            st.SeriesInterval = 50; st.RecordTimeline = true; st.Metric("end", "model.end_time");
            var set = st.Run();
            set.Candidates.Add(new ResultCandidate { Iteration = 1, Fitness = double.NaN, Error = "x" });
            set.Extra.Add(new ResultTable("history", "a", "b"));
            string json = ResultSetJson.Serialize(set);
            var back = ResultSetJson.Deserialize(json);
            Check(ResultSetJson.Serialize(back) == json, $"{kv.Key}: the set round-trips");
            Check(ResultExport.ToJson(back) == ResultExport.ToJson(set), $"{kv.Key}: every table the same");
            Check(back.Runs[0].Results.Series.Count == set.Runs[0].Results.Series.Count && back.Runs[0].Results.Timeline.Count == set.Runs[0].Results.Timeline.Count,
                  $"{kv.Key}: series and timeline");
            Check(double.IsNaN(back.Candidates[0].Fitness) && back.Created == set.Created, $"{kv.Key}: NaN and the date");
        }
    }

    static void TestStudyBatch()
    {
        var model = ReferenceModels.All().First(m => m.Key == "basic_line").Value;
        string q = model.Elements.First(e => e.Type == "Queue").Name, k = model.Elements.First(e => e.Type == "Sink").Name;
        var study = new Study(model).WithRunTime(300).WithReplications(2).WithSeed(4);
        study.Factor(q + ".capacity", "1", "3");
        study.Metric("out", k + ".input");
        study.SeriesInterval = 25;
        var direct = study.Run();
        var batch = StudyBatch.Deserialize(StudyBatch.Serialize(study.Batch()));
        Check(batch.Scenarios.Count == 2 && batch.Scenarios.All(s => s.Model != null && s.Replications == 2), "the batch: 2 scenarios applied");
        Check(Comparable(batch.Run()) == Comparable(direct), "a batch read from its file runs as the study");

        var bad = new Study(ReferenceModels.MultiServer3()) { Threads = 2 }.Factor("ms.capacity", 2, -1);   // -1 cannot be built
        var badBatch = bad.Batch();
        var badSet = StudyBatch.Deserialize(StudyBatch.Serialize(badBatch)).Run();
        Check(badSet.Runs.Count(r => r.Error != null) == 1 && badSet.Runs.Count(r => r.Error == null) == 1, "a run that fails is recorded with its error, the other kept");
        Check(Comparable(badSet) == Comparable(bad.Run()), "as the study records it");

        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "simulean-runnertests-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        try
        {
            string file = System.IO.Path.Combine(dir, "batch.json");
            System.IO.File.WriteAllText(file, StudyBatch.Serialize(study.Batch()));
            var (code, json, err) = Cli("run", file, "--quiet", "--threads", "3");
            Check(code == 0 && (string)json["kind"] == "resultset" && (string)json["engine"] == EngineBuild.Fingerprint, "runner: kind resultset " + err);
            var set = ResultSetJson.FromJson((Dictionary<string, object>)json[ResultSetJson.Key]);
            Check(Comparable(set) == Comparable(direct), "the runner's set is the study's (threads do not change it)");
        }
        finally { System.IO.Directory.Delete(dir, true); }
    }

    static void TestBatchedObjective()
    {
        SimulationObjective Objective() => new SimulationObjective(ReferenceModels.ResourceSharedTeam(),
            new ModelParameter[] { ConfigParameter.Of(ReferenceModels.ResourceSharedTeam(), ParameterScope.Team, "team", ModelParameterCatalog.TeamMembers, 1, 6) },
            new[] { new ModelMetric("done", MetricScope.Element, "sink", "input"), new ModelMetric("ops", MetricScope.Team, "team", "members") },
            "done - 100 * ops") { Replications = 2, RunTime = 800 };

        // the batch sent as a file (as to the runner), run, read back
        ResultSet ViaFile(StudyBatch b, System.Threading.CancellationToken t) =>
            ResultSetJson.Deserialize(ResultSetJson.Serialize(StudyBatch.Deserialize(StudyBatch.Serialize(b)).Run(t)));

        var settings = new OptimizationSettings { MaxEvaluations = 24, Parallelism = 3, Seed = 5 };
        var classic = OptimizationEngine.Run(Objective().BuildSpace(), Objective(), new GeneticOptimizer { PopulationSize = 8, Generations = 3 }, settings);
        var objective = Objective();
        var batched = OptimizationEngine.Run(objective.BuildSpace(), new BatchedObjective(objective, ViaFile),
                                            new GeneticOptimizer { PopulationSize = 8, Generations = 3 },
                                            new OptimizationSettings { MaxEvaluations = 24, Parallelism = 3, Seed = 5 });
        Check(classic.Evaluations == batched.Evaluations && classic.Candidates.Count == batched.Candidates.Count, $"the same number of evaluations ({classic.Evaluations} / {batched.Evaluations})");
        bool same = true;
        for (int i = 0; i < Math.Min(classic.Candidates.Count, batched.Candidates.Count); i++)
        {
            var a = classic.Candidates[i];
            var b = batched.Candidates[i];
            same &= a.Iteration == b.Iteration && a.Values.SequenceEqual(b.Values) && a.Evaluation.Fitness.Equals(b.Evaluation.Fitness)
                    && a.Evaluation.Metrics.OrderBy(kv => kv.Key).SequenceEqual(b.Evaluation.Metrics.OrderBy(kv => kv.Key));
        }
        Check(same, "the same candidates, in the same order, with the same evaluations: the same search");
        Check(classic.BestEvaluation.Fitness.Equals(batched.BestEvaluation.Fitness) && classic.Best.Key == batched.Best.Key, "the same best");

        // a candidate whose model cannot be built fails alone, with the error the classic evaluation gives
        var obj2 = Objective();
        var space = obj2.BuildSpace();
        var good = new Candidate(space).SetNumber(0, 2);
        var all = new BatchedObjective(obj2, ViaFile).EvaluateAll(new[] { good }, 1, default);
        Check(all[0].Error == null && all[0].Fitness.Equals(obj2.Evaluate(good).Fitness), "one candidate: the classic evaluation");
    }

    static void TestStreaming()
    {
        var model = ReferenceModels.All().First(m => m.Key == "operator_pool").Value;
        var study = new Study(model) { Threads = 4, SeriesInterval = 100, RecordTimeline = true }.WithReplications(5).WithSeed(2);
        study.Metric("end", "model.end_time");
        var direct = study.Run();
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "simulean-runnertests-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        try
        {
            string file = System.IO.Path.Combine(dir, "batch.json");
            System.IO.File.WriteAllText(file, StudyBatch.Serialize(study.Batch()));
            var o = new System.IO.StringWriter();
            int code = SimuLean.Runner.RunnerCli.Run(new[] { "run", file, "--stream", "--quiet" }, o, new System.IO.StringWriter());
            var lines = o.ToString().Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).ToList();
            Check(code == 0 && lines.Count == 6, $"5 run lines and the set ({lines.Count} lines)");
            var runs = lines.Take(5).Select(l => (Dictionary<string, object>)MiniJson.Parse(l)).ToList();
            Check(runs.All(r => (string)r["kind"] == "run"), "each run on its own line");
            var last = (Dictionary<string, object>)MiniJson.Parse(lines[5]);
            Check((string)last["kind"] == "resultset" && (long)last["runs"] == 5, "the set last, with the run count");
            var set = ResultSetJson.FromJson((Dictionary<string, object>)last[ResultSetJson.Key]);
            Check(set.Runs.Count == 0, "the set without its runs (they were sent)");
            foreach (var r in runs.OrderBy(r => (long)r["index"])) set.Runs.Add(ResultSetJson.RunFromJson((Dictionary<string, object>)r["run"]));
            Check(Comparable(set) == Comparable(direct), "reassembled in index order: the study's set (series, timeline)");
            long whole = ResultSetJson.Serialize(direct).Length;
            Check(whole > 0, $"compact set: {whole / 1024} KB for 5 runs");
        }
        finally { System.IO.Directory.Delete(dir, true); }
    }

    static void TestServe()
    {
        var model = ReferenceModels.All().First(m => m.Key == "operator_pool").Value;
        var a = new Study(model) { Threads = 2 }.WithReplications(3).WithSeed(1);
        a.Metric("end", "model.end_time");
        var b = new Study(ReferenceModels.All().First(m => m.Key == "basic_line").Value) { Threads = 2 }.WithReplications(2).WithSeed(4);
        b.Metric("end", "model.end_time");
        string input = StudyBatch.Serialize(a.Batch(), "a") + "\n" + "{\"kind\":\"nonsense\",\"id\":\"x\"}\n{\"kind\":\"release\"}\n" +
                       StudyBatch.Serialize(b.Batch(), "b") + "\n{\"kind\":\"exit\"}\n";
        var o = new System.IO.StringWriter();
        int code = SimuLean.Runner.RunnerCli.Run(new[] { "serve" }, new System.IO.StringReader(input), o, new System.IO.StringWriter());
        var lines = o.ToString().Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => (Dictionary<string, object>)MiniJson.Parse(l.Trim())).ToList();
        Check(code == 0 && (string)lines[0]["kind"] == "ready" && (string)lines[0]["engine"] == EngineBuild.Fingerprint, "ready first, with the engine");
        ResultSet Of(string id)
        {
            var mine = lines.Where(l => l.TryGetValue("id", out object i) && (string)i == id).ToList();
            var last = mine.Last();
            if ((string)last["kind"] != "resultset") return null;
            var set = ResultSetJson.FromJson((Dictionary<string, object>)last[ResultSetJson.Key]);
            foreach (var r in mine.Where(l => (string)l["kind"] == "run").OrderBy(l => (long)l["index"]))
                set.Runs.Add(ResultSetJson.RunFromJson((Dictionary<string, object>)r["run"]));
            return set;
        }
        var sa = Of("a");
        var sb = Of("b");
        Check(sa != null && Comparable(sa) == Comparable(a.Run()), "batch a, answered with its id: the study's set");
        Check(sb != null && Comparable(sb) == Comparable(b.Run()), "batch b in the same session: the study's set");
        Check(lines.Count(l => (string)l["kind"] == "released") == 1, "asked to end the planners' programs, it says when it has");
        var bad = lines.FirstOrDefault(l => l.TryGetValue("id", out object i) && (string)i == "x");
        Check(bad != null && (string)bad["kind"] == "error" && ((string)bad["message"]).Contains("nonsense"), "an unknown request answers an error and the session goes on");
    }

    static List<Dictionary<string, object>> Serve(params string[] requests)
    {
        var o = new System.IO.StringWriter();
        SimuLean.Runner.RunnerCli.Run(new[] { "serve" }, new System.IO.StringReader(string.Join("\n", requests) + "\n{\"kind\":\"exit\"}\n"), o, new System.IO.StringWriter());
        return o.ToString().Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => (Dictionary<string, object>)MiniJson.Parse(l.Trim())).ToList();
    }

    static void TestModelSession()
    {
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "simulean-session-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(folder);
        try
        {
            var model = new SimulationConfig { MaxSimulationTime = 500 };
            ElementConfig El(string type, string name) { var e = new ElementConfig(name, type, name); model.Elements.Add(e); return e; }
            void Exponential(ElementConfig e, string key, double rate) { e.Set(key + ".strategyType", "Exponential"); e.Set(key + ".exponentialRate", rate); }
            var arrivals = El("Source", "In"); arrivals.Set("mode", "InterArrival"); Exponential(arrivals, "interArrivalDistribution", 1);
            El("Queue", "Wait").Set("capacity", 5);
            var work = El("MultiServer", "Work"); work.Set("capacity", 1); Exponential(work, "delayStrategy", 0.4);
            El("Sink", "Out");
            foreach (var (from, to) in new[] { ("In", "Wait"), ("Wait", "Work"), ("Work", "Out") }) model.Connections.Add(new ConnectionConfig(from, to, "General"));
            string file = System.IO.Path.Combine(folder, "model.json"), saved = System.IO.Path.Combine(folder, "results.json");
            System.IO.File.WriteAllText(file, "{\"engine\":\"abc\"," + ConfigJson.Serialize(model).Substring(1));
            string load = "{\"kind\":\"load\",\"id\":\"l\",\"file\":" + MiniJson.Serialize(file) + "}";
            string Ask(string id, string points, string metrics = "{\"out\":\"Out.input\"}", string more = "")
                => "{\"kind\":\"evaluate\",\"id\":\"" + id + "\",\"replications\":3,\"seed\":4,\"metrics\":" + metrics + ",\"points\":" + points + more + "}";
            var lines = Serve(Ask("early", "[{}]"), load,
                              Ask("a", "[{\"Work.capacity\":2},{\"Work.capacity\":2.3},{\"Work.capacity\":3.0},{}]"),
                              Ask("alone", "[{\"Work.capacity\":2.3}]"), Ask("path", "[{\"Wrok.capacity\":2}]"), Ask("metric", "[{}]", "{\"out\":\"Uot.input\"}"),
                              Ask("seeds", "[{}]").Replace("\"seed\":4", "\"seed\":3000000000"),
                              "{\"kind\":\"describe\",\"id\":\"d\"}",
                              Ask("s", "[{\"Work.capacity\":2},{\"Work.capacity\":2}]", more: ",\"file\":" + MiniJson.Serialize(saved)).Replace("\"evaluate\"", "\"save\""));
            List<Dictionary<string, object>> Of(string id) => lines.Where(l => l.TryGetValue("id", out object i) && (string)i == id).ToList();
            string Message(string id) => Of(id).Last()["message"] as string ?? "";
            Check(Message("early").Contains("load"), "a point before the model: told to load one");
            Check((string)Of("l").Single()["writtenBy"] == "abc" && Convert.ToDouble(Of("l").Single()["horizon"]) == 500, "loaded: the engine that wrote the file and the horizon");

            var study = new Study(model).WithReplications(3).WithSeed(4).Factor("Work.capacity", "2", "3").Metric("out", "Out.input");
            var expected = study.Run();
            Check(expected.Runs.All(r => r.Error == null), "the study runs: " + expected.Runs.FirstOrDefault(r => r.Error != null)?.Error);
            List<double> Values(List<Dictionary<string, object>> of, int point) => of.Where(l => (string)l["kind"] == "evaluation" && (long)l["point"] == point)
                .OrderBy(l => (long)l["replication"]).Where(l => l.ContainsKey("values")).Select(l => Convert.ToDouble(((List<object>)l["values"])[0])).ToList();
            var a = Of("a");
            foreach (var (point, scenario) in new[] { (0, 0), (2, 1) })
                Check(Values(a, point).SequenceEqual(expected.RunsOf(expected.Scenarios[scenario].Name).Select(r => r.Metrics["out"])), "point " + point + ": each replication as a study gives it");
            var refused = a.Where(l => (string)l["kind"] == "evaluation" && (long)l["point"] == 1).ToList();
            Check(refused.Count == 3 && refused.All(l => ((string)l["error"]).Contains("whole numbers")), "a number of servers that is not whole is refused, whatever it is sent with");
            Check(Of("alone").Where(l => (string)l["kind"] == "evaluation").All(l => ((string)l["error"]).Contains("whole numbers")), "and alone, with the same words");
            Check(Values(a, 3).Count == 3 && (string)a.Last()["kind"] == "evaluated" && Math.Abs(Convert.ToDouble(a.First()["t"]) - 4.3027) < 1e-3, "the other points are run, each run with the quantile of the interval");
            Check(Message("path").Contains("Work") && Message("metric").Contains("Out"), "an unknown name refuses the request and suggests the closest");

            Check(Message("seeds").Contains("2147483647"), "seeds past the last are refused, not all taken for it");

            var described = Of("d").Single();
            var parameters = ((List<object>)described["parameters"]).Cast<Dictionary<string, object>>().ToDictionary(p => (string)p["path"]);
            Check((string)parameters["Work.capacity"]["kind"] == "integer" && Convert.ToDouble(parameters["Work.capacity"]["value"]) == 1, "what can be set, with its kind and value");
            var metrics = ((List<object>)described["metrics"]).Cast<Dictionary<string, object>>().Select(m => (string)m["path"]).ToList();
            Check(metrics.Contains("Out.input") && metrics.Contains("model.end_time"), "what can be read");
            foreach (string path in metrics) { study.Metrics.Clear(); study.Metric("m", path); }   // every path listed is one a study takes
            Check(study.Check().Ok, "a listed path is one a study takes");

            var tables = (Dictionary<string, object>)((Dictionary<string, object>)MiniJson.Parse(System.IO.File.ReadAllText(saved)))["tables"];
            var runs = ((List<object>)tables["runs"]).Cast<Dictionary<string, object>>().ToList();
            Check(runs.Count == 6 && runs.Select(r => (string)r["scenario"]).Distinct().Count() == 2, "saved: every run, the same point twice under two names");
        }
        finally { System.IO.Directory.Delete(folder, true); }
    }

    static void TestErrors()
    {
        void Fails(string json, string expected, string what)
        {
            try { ConfigJson.Deserialize(json); Check(false, what + ": no error"); }
            catch (FormatException ex) { Check(ex.Message.Contains(expected), $"{what}: '{ex.Message}' names '{expected}'"); }
        }
        Fails("{\"format\":3,\"kind\":\"model\",\"model\":{}}", "format 3", "a newer format");
        Fails("{\"kind\":\"model\",\"model\":{}}", "\"format\"", "no format");
        Fails("{\"format\":2,\"kind\":\"study\",\"model\":{}}", "\"study\"", "another kind");
        Fails("{\"format\":2,\"kind\":\"model\",\"model\":{\"MaxTime\":5}}", "\"MaxTime\"", "an unknown member");
        Fails("{\"format\":2,\"kind\":\"model\",\"model\":{\"MaxSimulationTime\":\"long\"}}", "MaxSimulationTime", "a wrong value type");
        Fails("{\"format\":2,\"kind\":\"model\",\"model\":{\"Connections\":[{\"Parameters\":{\"port\":1}}]}}", "Parameters", "a connection's old parameter bag");
        Fails("{\"format\":2,\"kind\":\"model\",\"model\":{\"Elements\":[{\"Type\":\"Gadget\",\"Settings\":{}}]}}", "Gadget", "an unknown element type");
    }

    // a batch through the runner's command line (written as the editor writes it, its answer read back)
    static ResultSet ViaRunner(StudyBatch batch)
    {
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "simulean-runnertests-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        try
        {
            string file = System.IO.Path.Combine(dir, "batch.json");
            System.IO.File.WriteAllText(file, StudyBatch.Serialize(batch));
            var (code, json, err) = Cli("run", file, "--quiet");
            if (code != 0 || json == null) throw new InvalidOperationException("the runner failed: " + err + (json != null ? MiniJson.Serialize(json) : ""));
            return ResultSetJson.FromJson((Dictionary<string, object>)json[ResultSetJson.Key]);
        }
        finally { try { System.IO.Directory.Delete(dir, true); } catch { } }
    }

    static string Values(ResultSet set)
        => string.Join(";", set.Runs.OrderBy(r => r.Scenario).ThenBy(r => r.Replication)
                               .Select(r => r.Scenario + "#" + r.Replication + ":" + string.Join(",", r.Metrics.OrderBy(kv => kv.Key).Select(kv => kv.Key + "=" + kv.Value.ToString("R")))));

    static void TestRunnerTextAndNumberKeys()
    {
        // a designed experiment (explicit scenarios, as the Experimenter builds them): a text key and a number key
        Study Make() => new Study(ReferenceModels.ResourceRequestPriority()) { Threads = 2 }.WithRunTime(300).WithReplications(2).WithSeed(7)
            .Factor("high.processBy.priority", "prio", "1").Factor("high.capacity", "1", "2")
            .Scenario("text", "prio", "1").Scenario("number", "1", "2").Scenario("both", "1", "1")
            .Metric("out", "sink.input");
        var inProcess = Make().Run();
        var runner = ViaRunner(Make().Batch());
        Check(inProcess.Runs.All(r => r.Error == null) && inProcess.Runs.Count == 6, "the experiment runs in process: " + inProcess.Runs.FirstOrDefault(r => r.Error != null)?.Error);
        Check(Values(inProcess) == Values(runner), "the runner gives the same values: " + Values(runner));
        // a search over the same two keys (the optimiser): its generations through the runner, the same search
        SimulationObjective Objective()
        {
            var study = new Study(ReferenceModels.ResourceRequestPriority());
            return new SimulationObjective(study.Model, new[] { study.OptionsOf("high.processBy.priority", "prio", "1"), study.ParameterOf("high.capacity", "1", "3") },
                                           new[] { new ModelMetric("out", MetricScope.Element, "sink", "input") }, "out") { Replications = 2, RunTime = 300 };
        }
        var classic = OptimizationEngine.Run(Objective().BuildSpace(), Objective(), new GeneticOptimizer { PopulationSize = 3, Generations = 2 },
                                             new OptimizationSettings { MaxEvaluations = 6, Parallelism = 2, Seed = 3 });
        var o = Objective();
        var batched = OptimizationEngine.Run(o.BuildSpace(), new BatchedObjective(o, (b, t) => ViaRunner(b)), new GeneticOptimizer { PopulationSize = 3, Generations = 2 },
                                             new OptimizationSettings { MaxEvaluations = 6, Parallelism = 2, Seed = 3 });
        Check(classic.Candidates.Count > 0 && classic.Candidates.Count == batched.Candidates.Count && classic.Candidates.Zip(batched.Candidates, (a, b) =>
                  a.Values.SequenceEqual(b.Values) && a.Evaluation.Fitness.Equals(b.Evaluation.Fitness)).All(x => x),
              "the search through the runner is the in-process search");
    }

    static void TestRunnerStatisticsOfEveryModel()
    {
        // every reference model as a scenario of one batch, every statistic recorded
        var batch = new StudyBatch { Name = "models", BaseSeed = 1, RecordStatistics = true, Threads = 4 };
        foreach (var kv in ReferenceModels.All())
            batch.Scenarios.Add(new StudyBatch.Scenario { Name = kv.Key, Replications = 1, Model = kv.Value });
        var inProcess = batch.Run();
        var runner = ViaRunner(batch);
        int compared = 0, differ = 0;
        foreach (var a in inProcess.Runs)
        {
            var b = runner.Runs.FirstOrDefault(r => r.Scenario == a.Scenario);
            if (b?.Results == null || a.Results == null) { differ++; Console.WriteLine("  missing run: " + a.Scenario + " " + a.Error); continue; }
            foreach (ResultScope scope in Enum.GetValues(typeof(ResultScope)))
                foreach (var o in a.Results.Of(scope))
                    foreach (var m in o.Metrics)
                    {
                        compared++;
                        var other = b.Results.Find(scope, o.Id) ?? b.Results.Find(scope, o.Name);
                        double v = double.NaN;
                        if (other == null || !other.TryGet(m.Key, out v) || !v.Equals(m.Value))
                        { if (differ++ < 5) Console.WriteLine($"  {a.Scenario}: {scope} {o.Name}.{m.Key} in process {m.Value}, runner {v}"); }
                    }
        }
        Check(differ == 0 && compared > 1000, $"{compared} statistics compared, {differ} differ");
    }

    static void TestRunnerRefusesHugeStudy()
    {
        var model = ReferenceModels.MultiServer3();
        var spec = new StudySpec { Horizon = 50, Factors = string.Join(";", Enumerable.Range(0, 32).Select(i => (i % 2 == 0 ? "q" : "ms") + ".capacity=1|2")) };
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "simulean-runnertests-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        try
        {
            string file = System.IO.Path.Combine(dir, "study.json");
            System.IO.File.WriteAllText(file, StudySpec.Serialize(model, spec));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            foreach (string command in new[] { "validate", "run" })
            {
                var (code, json, _) = Cli(command, file, "--quiet");
                Check(code == 2 && json != null && (string)json["kind"] == "error" && ((string)json["message"]).Contains("4,294,967,296 scenarios"),
                      $"{command}: refused, exit code 2: " + (json != null ? json["message"] : code.ToString()));
            }
            Check(watch.ElapsedMilliseconds < 5000, $"at once ({watch.ElapsedMilliseconds} ms)");
            var batch = new StudyBatch { MaxRuns = 3 };
            batch.Scenarios.Add(new StudyBatch.Scenario { Name = "a", Replications = 4, Model = model });
            string batchFile = System.IO.Path.Combine(dir, "batch.json");
            System.IO.File.WriteAllText(batchFile, StudyBatch.Serialize(batch));
            var (bc, bj, _) = Cli("run", batchFile, "--quiet");
            Check(bc != 0 && bj != null && ((string)bj["message"]).Contains("over the limit of 3 runs"), "a batch past its run limit: " + (bj != null ? bj["message"] : bc.ToString()));
        }
        finally { try { System.IO.Directory.Delete(dir, true); } catch { } }
    }
}
