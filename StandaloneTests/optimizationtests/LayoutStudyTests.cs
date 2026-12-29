// The factor "layout" of a study: whole models given by name, compared as the levels of any other factor.
using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Optimization;
using SimuLean.Results;
using SimuLean.Serialization;
using SimuLean.Testing;

static partial class Program
{
    // the reference model with a buffer more at its end
    private static SimulationConfig WithSecondBuffer(double capacity = 3)
    {
        var m = ReferenceModels.MultiServer3();
        var q = m.Clone().Elements.First(e => e.Name == "q");
        q.Id = "q2"; q.Name = "q2";
        m.Elements.Add(q);
        string ms = m.Elements.First(e => e.Name == "ms").Id;
        foreach (var c in m.Connections.Where(c => c.SourceId == ms)) c.SourceId = "q2";
        m.Connections.Add(new ConnectionConfig { SourceId = ms, TargetId = "q2", ConnectionType = "General" });
        return m;
    }

    // everything a run answers, but its scenario's name and how long the computer took
    private static string Numbers(ResultRun r)
    {
        var o = ResultSetJson.RunToJson(r);
        o.Remove("scenario");
        o.Remove("elapsed");
        return MiniText(o);
    }

    static void TestLayoutsRunAsTheirModels()
    {
        Study Of(SimulationConfig m) => new Study(m) { Threads = 1, Replications = 3, RunTime = 400 }.Metric("wait", "q.stay_avg").Metric("out", "ms.output");
        var study = Of(ReferenceModels.MultiServer3()).Layout("Two buffers", WithSecondBuffer()).Factor("layout", "base", "Two buffers");
        Check(study.Check().Ok, "accepted: " + string.Join(" | ", study.Check().Errors));
        Check(study.ScenarioCount == 2 && study.RunCount == 6, "counted as any factor");
        var together = study.Run();
        var apart = new[] { Of(ReferenceModels.MultiServer3()).Run(), Of(WithSecondBuffer()).Run() };
        for (int i = 0; i < 2; i++)
        {
            var a = together.RunsOf(together.Scenarios[i].Name);
            Check(a.Count == 3 && a.Select(Numbers).SequenceEqual(apart[i].Runs.Select(Numbers)), $"scenario {i + 1}: every run as the model run apart, to the last digit");
        }
        Check(Numbers(together.Runs[0]) != Numbers(together.Runs[3]), "and the two layouts differ");
        // what the external runner receives and does
        var sent = StudyBatch.Deserialize(StudyBatch.Serialize(study.Batch())).Run();
        Check(sent.Runs.Select(Numbers).SequenceEqual(together.Runs.Select(Numbers)), "the batch written and read again gives the same");
    }

    static void TestLayoutsWithOtherFactors()
    {
        // a derived metric that reads a factor its layout does not have gives no number
        var derived = new StudySpec { Factors = "layout=base|Two;q2.capacity=1|4", Metrics = "out=ms.output", Derived = "small=if(q2_capacity < 3, 1, 0)", Horizon = 100 };
        var priced = new Study(ReferenceModels.MultiServer3()) { Threads = 1 }.Layout("Two", WithSecondBuffer());
        var pricing = derived.ApplyTo(priced);
        var ran = priced.Run();
        pricing.Finish(ran);
        Check(double.IsNaN(ran.Runs[0].Metrics["small"]) && ran.Runs[1].Metrics["small"] == 1 && ran.Runs[2].Metrics["small"] == 0, "derived: n/a is no number, never 0");
        // the end condition: the same element whatever its id, another one refused
        SimulationConfig StopAt(string name, string id)
        {
            var m = ReferenceModels.MultiServer3();
            var e = m.Elements.First(x => x.Name == name);
            foreach (var c in m.Connections) { if (c.SourceId == e.Id) c.SourceId = id; if (c.TargetId == e.Id) c.TargetId = id; }
            e.Id = id;
            m.StopAt.Add(id); m.StopAtCount = 5;
            return m;
        }
        new Study(StopAt("q", "q_1")).Layout("Same", StopAt("q", "q_2"));
        bool refused = false;
        try { new Study(StopAt("q", "q_1")).Layout("Other", StopAt("ms", "ms_1")); }
        catch (ArgumentException e) { refused = e.Message.Contains("stop at (q -> ms)"); }
        Check(refused, "a layout that stops at another element is refused");

        var spec = new StudySpec { Factors = "layout=base|Two;q.capacity=1|2;q2.capacity=1|2|3", Metrics = "late=q2.stay_avg;out=ms.output", Horizon = 200 };
        var study = new Study(ReferenceModels.MultiServer3()) { Threads = 1 }.Layout("Two", WithSecondBuffer());
        var options = spec.ApplyTo(study);
        Check(study.ScenarioCount == 2 + 6 && study.Plan().Count == 8, $"a factor of what only one layout has: 2 + 6 scenarios ({study.ScenarioCount})");
        Check(study.Check().Ok, string.Join(" | ", study.Check().Errors));
        var plan = study.Plan();
        Check(plan.Count(s => s.Values[0] == "base" && s.Values[2] == "n/a") == 2 && plan.All(s => (s.Values[0] == "base") == (s.Values[2] == "n/a")), "n/a in the other");
        var set = study.Run();
        options.Finish(set);
        Check(set.Runs.Count == 8 && set.Runs.All(r => r.Error == null), string.Join(" | ", set.Runs.Select(r => r.Error).Where(e => e != null)));
        Check(set.Runs.Where(r => r.Scenario == set.Scenarios[0].Name).All(r => !r.Metrics.TryGetValue("late", out double v) || double.IsNaN(v)), "no value, not 0, for a metric of what is not there");
        Check(set.Runs.Last().Metrics.TryGetValue("late", out double there) && !double.IsNaN(there), "and one where it is");
        var answer = StudySpec.Answer(set, false, new List<string>(), StudySpec.Settings(study), study.Model);
        Check(MiniText(answer).Contains("Two"), "the settings name the layouts");

        List<StudyScenario> Kept(string where)
        {
            var some = new Study(ReferenceModels.MultiServer3()) { Threads = 1 }.Layout("Two", WithSecondBuffer());
            new StudySpec { Factors = "layout=base|Two;q2.capacity=1|2", Where = where, Horizon = 50 }.ApplyTo(some);
            return some.Plan();
        }
        Check(Kept("layout == 'base' || q2_capacity > 1").Count == 2, "a filter keeps a layout by its name");
        string told = "";
        try { Kept("q2_capacity > 1"); } catch (ArgumentException e) { told = e.Message; }
        Check(told.Contains("layout == 'X'"), "a filter that reads what a layout lacks says how to write it: " + told);
        var huge = new Study(ReferenceModels.MultiServer3()).Layout("Two", WithSecondBuffer()).Factor("layout", "base", "Two").Factor("q2.capacity", "1", "2").Factor("q.capacity", Enumerable.Range(1, 9000).Select(i => i.ToString()).ToArray());
        Check(huge.ScenarioCount == 9000 + 18000 && huge.SizeProblem() != null, "counted without listing them");
    }

    static void TestLayoutsSayWhatTheyAre()
    {
        var wider = WithSecondBuffer();
        SimulationConfig Wide(int servers) { new Study(wider).Factor("ms.capacity", servers.ToString()).Scenario("A", servers.ToString()).Apply(wider, "A"); return wider; }
        var study = new Study(ReferenceModels.MultiServer3()) { Threads = 1, RunTime = 50 }.Layout("Two", Wide(7)).Factor("layout", "base", "Two").Factor("ms.capacity", "3", "7").Factor("q2.capacity", "1");
        study.Metric("out", "ms.output");
        string now = study.CurrentLevel("ms.capacity");
        study.Scenario("Now", "base", now, "n/a").Scenario("Undone", "Two", now, "1").Scenario("Kept", "Two", "7", "1");
        Check(!study.Applies("base", 2) && study.Applies("Two", 2) && study.Applies("base", 1), "a factor applies where the layout has what it varies");
        var back = study.LayoutValuesTakenBack();
        Check(back.Count == 1 && back[0].Contains("'Undone'") && study.Check().Warnings.Contains(back[0]), "a value that takes back what the layout changes is warned: " + string.Join(" | ", back));
        study.Model.WarmupTime = 5;   // the study's own run settings are not part of what a layout is
        var set = study.Run();
        string Of(string layout) => set.Metadata.Find(m => m.Key == Study.LayoutKey + layout).Value;
        Check(Of("base") == ModelComparison.Fingerprint(ReferenceModels.MultiServer3()) && Of("Two") == ModelComparison.Fingerprint(wider) && Of("base") != Of("Two"),
              "the results keep the fingerprint of each layout's model as given");
        Check(!new Study(ReferenceModels.MultiServer3()) { Threads = 1, RunTime = 50 }.Metric("out", "ms.output").Run().Metadata.Any(m => m.Key.StartsWith(Study.LayoutKey)), "none without layouts");
    }

    static void TestCompareToALayout()
    {
        Dictionary<string, object> Answered(string factors, string to, out string error, string scenarios = "")
        {
            var study = new Study(ReferenceModels.MultiServer3()) { Threads = 1 }.Layout("Two", WithSecondBuffer());
            var spec = new StudySpec { Factors = factors, Metrics = "out=ms.output", Horizon = 50, Replications = 2, CompareTo = to, Scenarios = scenarios };
            error = null;
            try { spec.ApplyTo(study); } catch (ArgumentException e) { error = e.Message; return null; }
            return StudySpec.Answer(study.Run(), false, new List<string>(), null, study.Model, to);
        }
        string PairedTo(Dictionary<string, object> answer) => answer == null ? null : string.Join(", ", ((List<object>)answer["scenarios"]).Cast<Dictionary<string, object>>()
            .Where(s => s.ContainsKey("paired")).Select(s => s["scenario"] + " to " + ((Dictionary<string, object>)s["paired"])["to"]));
        string told = PairedTo(Answered("layout=base|Two", "base", out string error));
        Check(told == "layout=Two to layout=base", "the base by its name: " + told + error);
        told = PairedTo(Answered("layout=base|Two", "two", out error));
        Check(told == "layout=base to layout=Two", "a layout by its name, in any case: " + told + error);
        told = PairedTo(Answered("layout=base|Two", "layout=base", out error));
        Check(told == "layout=Two to layout=base", "the scenario's whole name as before: " + told + error);
        told = PairedTo(Answered("layout=base|Two;ms.capacity=1|2", "Two", out error));
        Check(told == null && error.Contains("2 scenarios run the layout 'Two'") && error.Contains("'layout=Two · ms.capacity=1', 'layout=Two · ms.capacity=2'"), "two of them: " + error);
        told = PairedTo(Answered("ms.capacity=3;layout=base|Two", "Two", out error));
        Check(told == "ms.capacity=3 · layout=base to ms.capacity=3 · layout=Two", "with the layouts as another factor than the first: " + told + error);
        told = PairedTo(Answered("ms.capacity=1|2", "base", out error));
        Check(told == null && error.Contains("no scenario 'base'"), "a study without layouts: " + error);
        const string named = "[{\"name\":\"Now\"},{\"name\":\"New\",\"layout\":\"Two\"}]";
        told = PairedTo(Answered("", "Two", out error, named));
        Check(told == "Now to New", "the layout of a scenario with a name of its own: " + told + error);
        told = PairedTo(Answered("", "base", out error, named));
        Check(told == "New to Now", "the base, that a scenario runs without saying so: " + told + error);
        told = PairedTo(Answered("", "Two", out error, "[{\"name\":\"Two\"},{\"name\":\"New\",\"layout\":\"Two\"}]"));
        Check(told == "New to Two", "a scenario's own name goes before a layout's: " + told + error);
    }

    static void TestResultsSayWhatLayoutsChange()
    {
        Study Of(params string[] names)
        {
            var seven = ReferenceModels.MultiServer3();
            new Study(seven).Factor("ms.capacity", "7").Scenario("A", "7").Apply(seven, "A");
            var s = new Study(ReferenceModels.MultiServer3()) { Threads = 1, RunTime = 50 }.Layout("Seven", seven).Layout("Two", WithSecondBuffer()).Layout("Same", ReferenceModels.MultiServer3());
            return s.Factor("layout", names).Metric("out", "ms.output").WithWarmup(5);
        }
        var set = Of("base", "Seven", "Two", "Same").Run();
        string Said(string layout) => set.Metadata.Find(m => m.Key == Study.LayoutChangesKey + layout).Value;
        Check(Said("Seven") != null && Said("Seven").Contains("[ms]") && Said("Seven").Contains("3 -> 7") && !Said("Seven").Contains(";"), "a value: " + Said("Seven"));
        Check(Said("Two") != null && Said("Two").Contains("[q2]: added"), "an element more: " + Said("Two"));
        Check(Said("Same") == "nothing that a run reads", "nothing: " + Said("Same"));
        Check(Said("base") == null, "of the base, nothing to say");
        var many = ReferenceModels.MultiServer3();
        for (int i = 0; i < 20; i++) many.Elements.Add(new ElementConfig("x" + i, "Sink", "x" + i));
        var large = new Study(ReferenceModels.MultiServer3()) { Threads = 1, RunTime = 50 }.Layout("Many", many).Factor("layout", "base", "Many").Metric("out", "ms.output").Run();
        string some = large.Metadata.Find(m => m.Key == Study.LayoutChangesKey + "Many").Value;
        Check(some.EndsWith("and 12 more") && some.Length < 700, "many: the first ones and how many more: " + some);
        Check(!set.Metadata.Any(m => m.Key.StartsWith(Study.LayoutKey) && m.Value.Contains("->")), "apart from the fingerprints");
    }

    static void TestReplicationsKept()
    {
        string Kept(params int[] each)
        {
            var study = new Study(ReferenceModels.MultiServer3()) { Threads = 1, RunTime = 20 }.Factor("ms.capacity", each.Select((_, i) => (i + 1).ToString()).ToArray()).Metric("out", "ms.output");
            for (int i = 0; i < each.Length; i++) study.Scenario("S" + i, each[i], (i + 1).ToString());
            return study.Run().Metadata.Find(m => m.Key == "replications").Value;
        }
        Check(Kept(3, 3) == "3", "the scenarios' own: " + Kept(3, 3));
        Check(Kept(1, 4, 2) == "1..4", "when they differ, the fewest and the most: " + Kept(1, 4, 2));
        var plain = new Study(ReferenceModels.MultiServer3()) { Threads = 1, RunTime = 20, Replications = 2 }.Factor("ms.capacity", "1", "2").Metric("out", "ms.output").Run();
        Check(plain.Metadata.Find(m => m.Key == "replications").Value == "2", "a factorial: the study's");
    }

    static void TestPairedInALargeAnswer()
    {
        var spec = new StudySpec { Horizon = 100, Replications = 3, Detail = "full", Factors = "ms.capacity=1|2|3|4;q.capacity=2|5|9", Metrics = "out=ms.output" };
        Dictionary<string, object> Whole(string to, string metrics)
        {
            spec.Metrics = metrics;
            var study = spec.Build(ReferenceModels.MultiServer3(), out _, out var warnings);
            return StudySpec.Answer(study.Run(), true, warnings, null, study.Model, to);
        }
        string reference = "ms.capacity=1 · q.capacity=2";
        var whole = Whole(reference, "out=ms.output");
        var cut = AnswerPages.Study(whole, maxChars: 8000);
        var table = (Dictionary<string, object>)cut["table"];
        Check(((List<object>)table["columns"]).SequenceEqual(new object[] { "scenario", "out", "out ±", "out diff", "out diff ±" }), "the columns: " + MiniText(table["columns"]));
        var rows = ((List<object>)table["rows"]).Cast<List<object>>().ToList();
        var last = rows.Find(r => !Equals(r[0], reference));
        var paired = (Dictionary<string, object>)((Dictionary<string, object>)((List<object>)whole["scenarios"]).Cast<Dictionary<string, object>>().First(s => Equals(s["scenario"], last[0]))["paired"])["metrics"];
        Check(last[3] is double d && d == StudySpec.Significant((double)((Dictionary<string, object>)paired["out"])["diff"], StudySpec.CompactDigits), "each row's difference: " + MiniText(last));
        Check(rows.Where(r => Equals(r[0], reference)).All(r => r[3] == null), "none of the reference with itself");
        Check(((string)((Dictionary<string, object>)cut["page"])["note"]).Contains($"paired difference with '{reference}'"), "the note says with which");
        var plain = (Dictionary<string, object>)AnswerPages.Study(Whole(null, "out=ms.output"), maxChars: 8000)["table"];
        Check(((List<object>)plain["columns"]).Count == 3, "no reference: the table as before");
        bool Told(Dictionary<string, object> a) => ((List<object>)a["warnings"]).Any(w => ((string)w).StartsWith("compareTo: the study has no named metric"));
        Check(Told(Whole(reference, "")) && !Told(whole) && !Told(Whole(null, "")), "no metric to compare is told, and only then");
    }

    static void TestALayoutCalledByANumberAndAPosition()
    {
        string Named(string given, string more = "", string layouts = "base|3|2")
        {
            var s = new Study(ReferenceModels.MultiServer3()) { Threads = 1 };
            foreach (string l in layouts.Split('|')) if (l != "base") s.Layout(l, WithSecondBuffer(int.Parse(l)));
            try { new StudySpec { Factors = "layout=" + layouts + more, Metrics = "out=ms.output", Horizon = 50, CompareTo = given }.ApplyTo(s); return "accepted"; }
            catch (ArgumentException e) { return e.Message; }
        }
        string said = Named("2");
        Check(said.Contains("'2' is the position of 'layout=3' and also the layout of 'layout=2'"), "both readings: " + said);
        Check(Named("layout=2") == "accepted" && Named("layout=3") == "accepted", "either by its name");
        said = Named("2", ";q.capacity=5|6");
        Check(said.Contains("is the position of 'layout=base · q.capacity=6' and also the layout of 'layout=2 · q.capacity=5', 'layout=2 · q.capacity=6'"), "several run that layout: " + said);
        // the legitimate uses beside it
        Check(Named("1") == "accepted" && Named("base") == "accepted", "a position that is no layout, a layout that is no number");
        Check(Named("2", layouts: "base|2|3") == "accepted", "the position of the scenario that runs that layout");
        var names = new[] { "A", "B", "C" };
        Check(StudySpec.ScenarioNamed(names, "7", new[] { null, "7", "3" }) == "B", "a layout past the positions");
        Check(StudySpec.ScenarioNamed(names, "2", new string[3]) == "B" && StudySpec.ScenarioNamed(names, "2") == "B", "a study without layouts");
    }

    static void TestAFactorThatReplacesWhatALayoutSets()
    {
        Study Crossed(string[] servers, string where = "", string layouts = "base|Seven", string more = "")
        {
            var seven = ReferenceModels.MultiServer3();
            new Study(seven).Factor("ms.capacity", "7").Scenario("A", "7").Apply(seven, "A");
            var s = new Study(ReferenceModels.MultiServer3()) { Threads = 1 }.Layout("Seven", seven);
            new StudySpec { Factors = $"layout={layouts};{(servers.Length > 0 ? "ms.capacity=" + string.Join("|", servers) : "q.capacity=5|6")}{more}", Where = where, Metrics = "out=ms.output", Horizon = 50 }.ApplyTo(s);
            return s;
        }
        List<string> Told(Study s) { var c = s.Check(); Check(c.Ok, string.Join(" | ", c.Errors)); return c.Warnings.Where(w => w.Contains("'Seven'")).ToList(); }
        var study = Crossed(new[] { "1", "2" });
        var told = Told(study);
        Check(told.Count == 1 && told[0].Contains("Layout 'Seven' sets ms.capacity = 7 (the base has 3)") && told[0].Contains("replaces it by 1 and 2"), "told once, with the values: " + string.Join(" | ", told));
        string kept = study.Run().Metadata.Find(m => m.Key == Study.LayoutValuesKey).Value;
        Check(kept == told[0], "and kept with the results: " + kept);
        told = Told(Crossed(new[] { "3", "7" }));
        Check(told.Count == 1 && told[0].Contains("replaces it by 3."), "of levels that have the layout's own, the others: " + string.Join(" | ", told));
        told = Told(Crossed(new[] { "1", "3", "7" }, "layout == 'base' || ms_capacity < 7"));
        Check(told.Count == 1 && told[0].Contains("replaces it by 1 and 3."), "through a filter too, once: " + string.Join(" | ", told));
        // the legitimate use beside it
        Check(Told(Crossed(new string[0])).Count == 0, "a factor that no layout sets says nothing");
        Check(Told(Crossed(new[] { "7" })).Count == 0, "nor the layout's own value given to all");
        Check(Told(Crossed(new[] { "3", "7" }, "layout == 'base' || ms_capacity == 7")).Count == 0, "nor a filter that keeps the layout with its own value");
        Check(Told(Crossed(new[] { "1", "2" }, layouts: "base")).Count == 0, "nor a layout that does not run");
        Check(!Crossed(new string[0]).Run().Metadata.Any(m => m.Key == Study.LayoutValuesKey), "and the results have no such line");
    }

    static string MiniText(object o) => SimuLean.Data.MiniJson.Serialize(o);

    static void TestLayoutsRefused()
    {
        string Said(Action a) { try { a(); return ""; } catch (Exception e) when (e is ArgumentException || e is InvalidOperationException) { return e.Message; } }
        var other = WithSecondBuffer();
        other.MaxSimulationTime *= 2;
        string s = Said(() => new Study(ReferenceModels.MultiServer3()).Layout("Longer", other));
        Check(s.Contains("horizon"), "another horizon would not compare: " + s);
        s = Said(() => new Study(ReferenceModels.MultiServer3()).Layout("Base", WithSecondBuffer()));
        Check(s.Contains("already"), "the base's name is taken: " + s);
        var unknown = new Study(ReferenceModels.MultiServer3()).Layout("Two", WithSecondBuffer()).Factor("layout", "base", "Tow");
        s = string.Join(" ", unknown.Check().Errors);
        Check(s.Contains("Two"), "an unknown layout with the closest name: " + s);
        Study Designed(string factor) => new Study(ReferenceModels.MultiServer3()) { Threads = 1, RunTime = 50, Design = StudyDesign.Parse("fractional:III") }
            .Layout("Two", WithSecondBuffer()).Factor("layout", "base", "Two").Factor("ms.capacity", "1", "2").Factor(factor, "2", "3");
        var set = Designed("q.capacity").Run();
        Check(set.Scenarios.Count == 4 && set.Runs.All(r => r.Error == null), $"a screening design takes the layouts as a factor of two levels ({set.Scenarios.Count})");
        s = string.Join(" ", Designed("q2.capacity").Check().Errors);
        Check(s.Contains("layout 'base'"), "but not with a factor that one of them lacks: " + s);
        s = string.Join(" ", new Study(ReferenceModels.MultiServer3()).Layout("Two", WithSecondBuffer()).Factor("q3.capacity", "1").Check().Errors);
        Check(s.Length > 0, "what no layout has is still an error: " + s);
    }
}
