using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimuLean.Optimization;
using SimuLean.Results;
using SimuLean.Results.Charts;
using SimuLean.Testing;

// a metric has the name its author gives it; a formula reads it by its word (StudyOptions.NameOf)
static partial class Program
{
    static void MetricNameTests()
    {
        Run("Metric names: any text, read in the fitness by its word", TestNamesInAFitness);
        Run("Metric names: two that are one word in a formula, or none, are refused with what to do", TestNamesRefused);
        Run("Metric names: a study's arguments, derived metrics, sort, split and absent ones", TestNamesInAStudy);
        Run("Metric names: files, the database, tables and charts keep them", TestNamesInResults);
    }

    static SimulationObjective Named(string fitness, string done, string busy, int reps = 5, string parameter = "operators")
        => new SimulationObjective(ReferenceModels.ResourceSharedTeam(), new[] { Members(parameter) },
               new[] { new ModelMetric(done, MetricScope.Element, "sink", "input"), new ModelMetric(busy, MetricScope.Team, "team", "utilization") }, fitness)
           { Replications = reps, RunTime = 1000 };

    static void TestNamesInAFitness()
    {
        Evaluation Of(SimulationObjective o) => o.Evaluate(new Candidate(o.BuildSpace()).SetNumber(0, 2));
        var words = Of(Named("Pick_1 - 10 * Busy_café + Pick_1_p80 - operators", "Pick_1", "Busy_café"));
        var shown = Named("Pick_1 - 10 * Busy_café + Pick_1_p80 - operators", "Pick 1", "Busy café");
        var e = Of(shown);
        Check(words.Fitness == e.Fitness && !double.IsNaN(e.Fitness), $"the same figure by either name ({words.Fitness}, {e.Fitness})");
        Check(string.Join("|", words.Metrics.Keys) == "Pick_1|Busy_café|Pick_1_p80", "a name with _ is kept as it was: " + string.Join("|", words.Metrics.Keys));
        Check(string.Join("|", e.Metrics.Keys) == "Pick 1|Busy café|Pick_1_p80" && e.MetricValues["Pick 1"].Count == 5, "and one with spaces as it is given: " + string.Join("|", e.Metrics.Keys));
        var c = new Candidate(shown.BuildSpace()).SetNumber(0, 2);
        Check(shown.EvaluationFrom(c, shown.BatchFor(new[] { c }).Run().Runs).Fitness == e.Fitness, "the same outside the editor");
        Check(Named("0", "Pick 1", "busy", 1).WithFitness("Pick_1").Evaluate(c).Fitness > 0, "with another fitness");
        Check(Of(Named("_2nd_line + Wait__min_", "2nd line", "Wait [min]")).Error == null, "a digit first and signs");
        Check(Of(Named("_", "_", "busy")).Error == null, "a name of _ alone is a word, as it was");
    }

    static void TestNamesRefused()
    {
        Check(Fails(() => Named("0", "Pick 1", "Pick_1"), "'Pick 1' and 'Pick_1'", "Pick_1 in a formula", "change one"), "two names with one word");
        Check(Fails(() => Named("0", "Pick 1", "Pick 1"), "'Pick 1' is defined twice"), "one name twice");
        Check(Fails(() => Named("0", "Team size", "busy", 1, "Team.size"), "'Team_size'", "a metric and a parameter", "the metric 'Team size' another name"), "a metric and a parameter");
        Check(Fails(() => Named("0", "", "busy"), "no name") && Fails(() => Named("0", null, "busy"), "no name") && Fails(() => Named("0", "  ", "busy"), "no name"), "no name");
        Check(Fails(() => Named("0", "%", "busy"), "'%'", "a letter or a digit"), "only signs");
        Check(Fails(() => Named("0", "Pick 1 ", "busy"), "'Pick 1 '", "space before or after") && Fails(() => Named("0", " Pick 1", "busy"), "space before or after"), "a space at an end");
        Check(Fails(() => Named("Pick 1 - 2", "Pick 1", "busy"), "'Pick 1' is written Pick_1"), "the name as shown, in the fitness");
        Check(Fails(() => Named("Wait-time", "Wait-time", "busy"), "'Wait' is not a metric", "'Wait-time' is written Wait_time"), "a name that reads as a subtraction");
        Check(Fails(() => Named("Pick_2", "Pick 1", "busy"), "'Pick_2' is not a metric"), "a word that is none");
    }

    static void TestNamesInAStudy()
    {
        Study Of(StudySpec spec, out StudyOptions options)
        {
            var study = new Study(ReferenceModels.MultiServer3()) { Threads = 1 };
            options = spec.ApplyTo(study);
            return study;
        }
        ResultSet RunOf(StudySpec spec)
        {
            var study = Of(spec, out var options);
            Check(study.Check().Ok, string.Join(" | ", study.Check().Errors));
            var set = study.Run();
            options.Finish(set);
            return set;
        }
        const string Factors = "q.capacity=1|4";
        var words = RunOf(new StudySpec { Factors = Factors, Metrics = "Pick_1=ms.output;wait=q.stay_avg", Derived = "Per_place=Pick_1 / q_capacity;twice=2 * Per_place", Horizon = 200 });
        var shown = RunOf(new StudySpec { Factors = Factors, Metrics = "Pick 1=ms.output;Mean wait, café=q.stay_avg", Derived = "Per place=Pick_1 / q_capacity;twice=2 * Per_place", Horizon = 200 });
        Check(string.Join("|", shown.MetricNames) == "Pick 1|Mean wait, café|Per place|twice", string.Join("|", shown.MetricNames));
        Check(words.Runs.Zip(shown.Runs, (a, b) => a.Metrics.Values.SequenceEqual(b.Metrics.Values)).All(x => x) && shown.Runs.All(r => r.Metrics["twice"] > 0), "the same figures, the derived ones too");

        var json = RunOf(new StudySpec { Metrics = "{\"Out; a = b\": \"ms.output\"}", Horizon = 50 });
        Check(json.Runs[0].Metrics["Out; a = b"] > 0, "a name with ; and = goes in JSON");
        Check(Fails(() => Of(new StudySpec { Metrics = "Out; total=ms.output" }, out _), "'Out' is not 'name=value'", "goes in JSON"), "and the short form says so");
        Check(Fails(() => Of(new StudySpec { Metrics = "Pick 1=ms.output", Derived = "Pick_1=2" }, out _), "'Pick 1' and 'Pick_1'"), "a derived one with the word of a metric");
        Check(Fails(() => Of(new StudySpec { Metrics = "Pick 1=ms.output", Derived = "x=Pick 1 * 2" }, out _), "is written Pick_1"), "the name as shown, in a derived one");
        var both = Of(new StudySpec { Metrics = "Pick 1=ms.output;Pick_1=q.stay_avg" }, out _).Check();
        Check(!both.Ok && both.Errors.Any(x => x.Contains("change one of the two names")), "validate tells two that are one word: " + string.Join(" | ", both.Errors));

        // a bracket in a name is not a split's
        var laid = new Study(ReferenceModels.MultiServer3()) { Threads = 1 }.Layout("Two", WithSecondBuffer());
        new StudySpec { Factors = "layout=base|Two", Metrics = "Wait [min]=q2.stay_avg;out=ms.output", Horizon = 100 }.ApplyTo(laid);
        var answer = StudySpec.Answer(laid.Run(), false, new List<string>(), null, laid.Model);
        var first = (Dictionary<string, object>)((List<object>)answer["scenarios"])[0];
        Check(first.ContainsKey("notPresent") && ((List<object>)first["notPresent"]).Contains("Wait [min]"), "a metric that a layout does not have is told whatever its name");

        // sorted by a name that ends as an order does; the next call keeps it in one piece
        var sorted = RunOf(new StudySpec { Factors = "ms.capacity=1|2|3", Metrics = "Time desc=q.stay_avg", Horizon = 200 });
        Dictionary<string, object> Page(string sort) => AnswerPages.Study(StudySpec.Answer(sorted, false, new List<string>(), null, null), 1, sort);
        string First(string sort) => (string)((Dictionary<string, object>)((List<object>)Page(sort)["scenarios"])[0])["scenario"];
        Check(First("Time desc") != First("Time desc desc") && First("Time desc desc") == First("-Time desc"), "a name, its order given or not");
        Check(((string)((Dictionary<string, object>)Page("Time desc")["page"])["next"]).Contains("sort='Time desc'"), "the call of the next page");
    }

    static void TestNamesInResults()
    {
        var names = new[] { "Pick 1", "Mean wait", "a, b; \"c\" = d", "Cost / café [€]" };
        var study = new Study(ReferenceModels.MultiServer3()) { Threads = 1, Replications = 2 }.WithRunTime(100);
        foreach (string n in names) study.Metric(n, "ms.output");
        var set = study.Run();
        Check(set.Runs.All(r => r.Error == null && names.All(n => r.Metrics[n] > 0)), "every one measured");

        bool Same(ResultSet back) => back.MetricNames.SequenceEqual(names) && back.Runs.Zip(set.Runs, (a, b) => names.All(n => a.Metrics[n] == b.Metrics[n])).All(x => x);
        string folder = Path.Combine(Path.GetTempPath(), "simulean_names_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            Check(Same(ResultSetJson.Deserialize(ResultSetJson.Serialize(set))), "JSON, written and read");
            using (var db = new SimuLean.Data.ProjectDatabase(Path.Combine(folder, "r.db")))
            {
                var store = new ResultStore(db);
                Check(Same(store.Load(store.Save(set))), "the database");
            }
            string file = Path.Combine(folder, "r.xlsx");
            ResultExport.WriteExcel(set, file);
            using (var zip = System.IO.Compression.ZipFile.OpenRead(file))
            {
                string all = string.Concat(zip.Entries.Where(x => x.FullName.EndsWith(".xml")).Select(x => { using var s = new StreamReader(x.Open()); return s.ReadToEnd(); }));
                Check(all.Contains("Mean wait") && all.Contains("Cost / café [€]"), "Excel");
            }
        }
        finally { Directory.Delete(folder, true); }
        string csv = set.MetricsTable().ToCsv();
        Check(csv.Contains("\"a, b; \"\"c\"\" = d\"") && csv.Contains(",Pick 1,"), "CSV, with quotes where it needs them");
        var tables = set.Tables().ToDictionary(t => t.Name);
        foreach (string n in names)
        {
            var y = ChartValue.Parse(n, set);
            var data = ChartBuilder.Build(new ChartQuery { Kind = ChartKind.Bar, GroupBy = ChartGroup.Scenario, Y = y }, tables);
            Check(y.Source == ChartSource.Metric && string.IsNullOrEmpty(data.Message) && !data.IsEmpty, $"a chart of '{n}': {data.Message}");
        }
    }
}
