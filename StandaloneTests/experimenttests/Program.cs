// Standalone tests of a model's experiment records (SimuLean.Optimization.Experiment): lever records, named scenarios and
// how a value is split, the check against the model, the selection written through the study code, the data-set factor
// (data:T.from) and the scenario comparison (its study, common random numbers, the paired table).
// Run: dotnet run  (from StandaloneTests/experimenttests)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Optimization;
using SimuLean.Results;
using SimuLean.Results.Live;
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

    static string Fails(Action a)
    {
        try { a(); return null; }
        catch (Exception e) { return e.Message; }
    }

    static int Main()
    {
        Run("A scenario value splits at the first '=' outside brackets; malformed values fail naming them", TestSplitValue);
        Run("Lever records: keys, defaults, errors, a path given twice, written back", TestLeverRecords);
        Run("The records travel with the model: copy and exchange format", TestRecordsTravel);
        Run("Check: levers of every kind resolve with the model's value as their base", TestLeversResolve);
        Run("Check: lever problems are named (unknown key, structural key, bounds, options, data sets, duplicates)", TestLeverProblems);
        Run("Check: scenario problems are named (name, title, description, bases, values, ranges, data sets)", TestScenarioProblems);
        Run("Data set factor: data:T.from copies another table's rows; T itself is as built; an unknown table is named", TestDataSetFactor);
        Run("Selection: loaded tables, then the scenario, then the levers — written as the study writes the same factors", TestSelection);
        Run("A scenario may give a distribution another type with its keys; the others have no value there", TestScenarioWithAnotherDistribution);
        Run("Comparison study: the base first, missing paths at the model's value, KPI display metrics, size counted", TestComparisonStudy);
        Run("Comparison table: common seeds, paired differences, verdicts, failed runs", TestComparisonTable);
        Run("The records change no run: a model runs the same with and without them", TestRecordsAreInert);
        Run("Session: the draft and the applied selection, lever values against the scenario's, checks, changes", TestSession);
        Run("Session tables: loadable tables, data sets, a file checked against the readers and a build, applied", TestSessionTables);
        Run("A study that overrides the horizon and the warm-up reads the healthcare models' KPIs as if they were built so", TestHorizonOverride);
        Console.WriteLine();
        Console.WriteLine($"{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    static void Run(string name, Action test)
    {
        Console.WriteLine("- " + name);
        try { test(); }
        catch (Exception e) { failed++; Console.WriteLine("  FAIL (exception): " + e); }
    }

    // ── models ───────────────────────────────────────────────────────────

    // basic_line (src → q → srv → sink) with a team whose members carry a shift label and a data table read by a setup
    // matrix, plus its two variants
    static SimulationConfig Model()
    {
        var c = ReferenceModels.SetupMatrixGrouping();
        c.ResourceTeams.Add(new ResourceTeamConfig
        {
            Id = "ops", Name = "ops",
            Members =
            {
                new ResourceMemberConfig { Name = "ops_1", Properties = new List<string> { "shift='Day'" } },
                new ResourceMemberConfig { Name = "ops_2", Properties = new List<string> { "shift='Day'" } },
                new ResourceMemberConfig { Name = "ops_3", Properties = new List<string> { "shift='Night'" } },
            },
        });
        c.Tables.Add(new DataTableConfig
        {
            Name = "changeovers_fast",
            Columns = new Dictionary<string, List<string>>
            {
                ["from"] = new List<string> { "", "*" }, ["to"] = new List<string> { "*", "*" }, ["time"] = new List<string> { "1", "0.5" },
            },
        });
        c.Tables.Add(new DataTableConfig
        {
            Name = "no_time_column",
            Columns = new Dictionary<string, List<string>> { ["from"] = new List<string> { "*" }, ["to"] = new List<string> { "*" } },
        });
        c.KpiDisplay.Add("sink.input: label=\"Jobs out\" format=N0 better=higher");
        c.KpiDisplay.Add("cell.utilization: label=Busy format=P0 better=none");
        return c;
    }

    static string Number(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    // ── tests ────────────────────────────────────────────────────────────

    static void TestSplitValue()
    {
        void Ok(string text, string path, string value)
        {
            var (p, v) = ScenarioConfig.SplitValue(text);
            Check(p == path && v == value, $"'{text}' → ('{path}', '{value}'), got ('{p}', '{v}')");
        }
        Ok("team:Cleaners.members[cluster=C1]=0", "team:Cleaners.members[cluster=C1]", "0");
        Ok("team:ED Doctors.members[roster=Day]=5", "team:ED Doctors.members[roster=Day]", "5");
        Ok("Box 1.capacity=3", "Box 1.capacity", "3");
        Ok("data:Lists.from=Lists_LongestFirst", "data:Lists.from", "Lists_LongestFirst");
        Ok("Triage.label=a=b", "Triage.label", "a=b");
        Ok("  q.capacity = 7 ", "q.capacity", "7");
        Ok("team:T.members[name='a]=b']=2", "team:T.members[name='a]=b']", "2");
        foreach (string bad in new[] { "x[a=1=2", "=3", "path=", "nothing", "x]=1" })
            Check(Fails(() => ScenarioConfig.SplitValue(bad))?.Contains(bad.Trim()) == true, $"'{bad}' fails naming it: {Fails(() => ScenarioConfig.SplitValue(bad))}");
    }

    static void TestLeverRecords()
    {
        var l = LeverRecord.Parse("team:ED Doctors.members[roster=Day]: label=\"Doctors, day shift\" unit=doctors min=2 max=6 group=Staff");
        Check(l.Path == "team:ED Doctors.members[roster=Day]" && l.Label == "Doctors, day shift" && l.Unit == "doctors"
              && l.Min == 2 && l.Max == 6 && double.IsNaN(l.Step) && l.Group == "Staff" && !l.Load, "a full record");
        var bare = LeverRecord.Parse("Box 1.capacity");
        Check(bare.Path == "Box 1.capacity" && bare.Label == "Box 1.capacity" && !bare.HasRange && bare.Options.Count == 0, "a bare path: its label is the path");
        var o = LeverRecord.Parse("data:Arrivals.from: options=\"Arrivals|Arrivals Winter\" group=Demand");
        Check(o.Options.SequenceEqual(new[] { "Arrivals", "Arrivals Winter" }), "options split at '|', a quoted value may hold blanks");
        Check(LeverRecord.Parse("data:WardBeds: load=true").Load, "load=true");
        Check(LeverRecord.Parse("f.demandFactor: min=1.0 max=1.2 step=0.1").Step == 0.1, "a decimal step (invariant culture)");
        foreach (var (rec, needle) in new[]
                 {
                     ("x.capacity: min=3 max=3", "not below"), ("x.capacity: min=1", "both min and max"), ("x.capacity: colour=red", "unknown key"),
                     ("x.capacity: min=1 max=4 options=a|b", "not both"), ("x.capacity: step=1", "needs min and max"),
                     ("x.capacity: min=1 max=4 step=0", "not above 0"), ("x.capacity: min=a max=4", "not a number"),
                     ("x.capacity: min=1,5 max=4", "not a number"), ("x.capacity: label=\"open", "not closed"),
                     ("x.capacity: options=a||b", "empty option"), ("x.capacity: options=a|a", "twice"), ("x.capacity: min=1 min=2 max=3", "twice"),
                     ("x.capacity: load=yes", "true or false"), (": label=x", "start with the factor path"),
                 })
            Check(Fails(() => LeverRecord.Parse(rec))?.Contains(needle) == true, $"'{rec}' fails naming the problem ({needle}): {Fails(() => LeverRecord.Parse(rec))}");
        Check(Fails(() => LeverRecord.ParseAll(new[] { "a.b: min=1 max=2", "a.b" }))?.Contains("twice") == true, "a path given twice fails");
        Check(LeverRecord.ParseAll(new[] { "", " " }).Count == 0 && LeverRecord.ParseAll(null).Count == 0, "no records: empty");
        foreach (string rec in new[] { "team:ED Doctors.members[roster=Day]: label=\"Doctors, day shift\" unit=doctors min=2 max=6 group=Staff",
                                       "data:A.from: options=\"A|A B\"", "x.y: min=0.5 max=1.5 step=0.25", "data:T: load=true" })
        {
            var a = LeverRecord.Parse(rec);
            var b = LeverRecord.Parse(a.ToString());
            Check(a.ToString() == b.ToString() && b.Path == a.Path && b.Label == a.Label && b.Options.SequenceEqual(a.Options) && b.Min.Equals(a.Min) && b.Step.Equals(a.Step),
                  $"written back and read again: '{rec}' → '{a}'");
        }
    }

    static void TestRecordsTravel()
    {
        var c = Model();
        c.Levers.Add("cell.capacity: min=1 max=3");
        c.Scenarios.Add(new ScenarioConfig { Name = "two", Title = "Two cells", Description = "One more", Base = false, Values = { "cell.capacity=2", "team:ops.members[shift=Day]=3" } });
        c.Scenarios.Add(new ScenarioConfig { Name = "base", Title = "Today", Base = true });
        c.ExperimentReplications = 7;
        var copy = c.Clone();
        Check(copy.Levers.SequenceEqual(c.Levers) && !ReferenceEquals(copy.Levers, c.Levers), "the copy carries the levers");
        Check(copy.Scenarios.Count == 2 && !ReferenceEquals(copy.Scenarios[0], c.Scenarios[0]) && !ReferenceEquals(copy.Scenarios[0].Values, c.Scenarios[0].Values)
              && copy.Scenarios[0].Values.SequenceEqual(c.Scenarios[0].Values) && copy.Scenarios[1].Base && copy.ExperimentReplications == 7,
              "the copy carries the scenarios (a deep copy of their values)");
        var back = ConfigJson.Deserialize(ConfigJson.Serialize(c));
        Check(back.Levers.SequenceEqual(c.Levers) && back.Scenarios.Count == 2 && back.Scenarios[0].Title == "Two cells"
              && back.Scenarios[0].Values.SequenceEqual(c.Scenarios[0].Values) && back.Scenarios[1].Base && back.ExperimentReplications == 7,
              "the model exchange format round-trips the records");
    }

    static void TestLeversResolve()
    {
        var c = Model();
        string choice = ModelParameterCatalog.For(c, ParameterScope.Element, "q").FirstOrDefault(p => p.Kind == VariableKind.Choice && !p.IsText)?.Key;
        c.Levers.AddRange(new[]
        {
            "cell.capacity: label=Cells min=1 max=3 group=Plant",
            "srcA.demandFactor: min=0.8 max=1.2 step=0.1",
            "team:ops.members[shift=Day]: min=1 max=4",
            "data:changeovers.from: options=changeovers|changeovers_fast",
            "data:changeovers: load=true",
        });
        if (choice != null) c.Levers.Add("q." + choice);
        var r = ExperimentCheck.Of(c);
        Check(r.Ok, "every lever resolves: " + string.Join(" / ", r.Errors));
        var cell = r.Levers[0];
        Check(cell.Kind == LeverKind.Number && cell.Integer && cell.Base == "1" && cell.Step == 1, $"a capacity: a whole number, base 1, step 1 ({cell.Kind}, {cell.Base}, {cell.Step})");
        var factor = r.Levers[1];
        Check(factor.Kind == LeverKind.Number && !factor.Integer && factor.Base == "1" && factor.Step == 0.1, $"a demand factor: a real number, base 1 ({factor.Base})");
        var members = r.Levers[2];
        Check(members.Kind == LeverKind.Number && members.Integer && members.Base == "2", $"labelled members: their count is the base ({members.Base})");
        var data = r.Levers[3];
        Check(data.Kind == LeverKind.DataSet && data.Base == "changeovers" && data.Options.Count == 2, "a data set: the table itself is the base");
        Check(r.Levers[4].Kind == LeverKind.Table, "a loadable table");
        if (choice != null)
        {
            var ch = r.Levers[5];
            Check(ch.Kind == LeverKind.Choice && ch.Options.Count > 1 && ch.Options.Contains(ch.Base, StringComparer.OrdinalIgnoreCase),
                  $"a choice without options offers the catalog's, the model's among them ({ch.Base})");
        }
        else Check(false, "the model has a choice key on its queue");
        Check(ExperimentCheck.BaseOf(c, "team:ops.members") == "3", "a team's members: its count");
        c.Levers.Clear();
        c.Levers.Add("cell.capacity: min=2 max=3");
        var w = ExperimentCheck.Of(c);
        Check(w.Ok && w.Warnings.Any(x => x.Contains("outside")), "a base outside the range is a warning, not an error");
    }

    static void TestLeverProblems()
    {
        var model = Model();
        string structural = model.Elements.Find(e => e.Name == "cell").Values().Select(v => v.path)
                                 .FirstOrDefault(k => ModelParameterCatalog.IsStructural(model.Elements.Find(e => e.Name == "cell"), k) && !k.Contains("["));
        void Bad(string record, string needle)
        {
            var c = Model();
            c.Levers.Add(record);
            var r = ExperimentCheck.Of(c);
            string all = string.Join(" / ", r.Errors);
            Check(r.Levers.Count == 1 && !r.Levers[0].Ok && all.Contains(needle), $"'{record}' is refused naming the problem ({needle}): {all}");
        }
        Bad("cell.capacty: min=1 max=3", "capacity");                      // did you mean
        Bad("nobody.capacity: min=1 max=3", "nobody");
        Bad("cell.capacity: min=1.5 max=3", "whole");
        Bad("cell.capacity: min=-1 max=3", "below 0");
        Bad("cell.capacity", "min and max");
        Bad("cell.capacity: options=a|b", "not a number");
        Bad("data:changeovers.from: options=changeovers|nowhere", "nowhere");
        Bad("data:changeovers.from: options=changeovers|no_time_column", "time");
        Bad("data:changeovers.from", "give its data sets");
        Bad("data:changeovers", "load=true");
        Bad("data:changeovers.file: options=a.csv", "from");
        Bad("data:nothing.from: options=x", "no data table 'nothing'");
        Bad("cell.capacity: min=1 max=3 load=true", "load");
        string choice = ModelParameterCatalog.For(model, ParameterScope.Element, "q").FirstOrDefault(p => p.Kind == VariableKind.Choice && !p.IsText)?.Key;
        if (choice != null) Bad($"q.{choice}: options=NoSuchOption", "NoSuchOption");
        if (structural != null) Bad($"cell.{structural}: options=x|y", "structural");
        else Check(false, "the cell has a structural key to test with");
        var two = Model();
        two.Levers.Add("cell.capacity: min=1 max=3");
        two.Levers.Add("cell.capacity: min=1 max=4");
        Check(ExperimentCheck.Of(two).Errors.Any(e => e.Contains("another lever")), "a path with two levers is refused");
        var unparsed = Model();
        unparsed.Levers.Add("cell.capacity: min=3 max=1");
        var ur = ExperimentCheck.Of(unparsed);
        Check(ur.Levers.Count == 1 && ur.Levers[0].Lever == null && ur.Errors.Any(e => e.Contains("not below")), "a record that does not parse keeps its error, with its text");
    }

    static void TestScenarioProblems()
    {
        ExperimentReport With(params ScenarioConfig[] scenarios)
        {
            var c = Model();
            c.Levers.Add("cell.capacity: min=1 max=3");
            c.Levers.Add("data:changeovers.from: options=changeovers|changeovers_fast");
            c.Scenarios.AddRange(scenarios);
            return ExperimentCheck.Of(c);
        }
        ScenarioConfig S(string name, string title, params string[] values)
        {
            var s = new ScenarioConfig { Name = name, Title = title, Description = "x" };
            s.Values.AddRange(values);
            return s;
        }
        var ok = With(S("base", "Today"), S("two_cells", "Two cells", "cell.capacity=2", "data:changeovers.from=changeovers_fast", "team:ops.members[shift=Day]=3"));
        Check(ok.Ok, "valid scenarios pass: " + string.Join(" / ", ok.Errors));
        Check(ok.Scenarios[1].Values.Count == 3 && ok.Scenarios[1].Values[2].Key == "team:ops.members[shift=Day]", "a scenario's values are split");
        void Bad(string needle, params ScenarioConfig[] scenarios)
        {
            string all = string.Join(" / ", With(scenarios).Errors);
            Check(all.Contains(needle), $"refused naming the problem ({needle}): {all}");
        }
        Bad("letters, digits", S("winter peak", "Winter"));
        Bad("another scenario has this name", S("a", "A"), S("a", "B"));
        Bad("title", S("a", " "));
        Bad("characters", new ScenarioConfig { Name = "a", Title = "A", Description = new string('x', 141) });
        Bad("one line", new ScenarioConfig { Name = "a", Title = "A", Description = "two\nlines" });
        Bad("marked base", new ScenarioConfig { Name = "a", Title = "A", Base = true }, new ScenarioConfig { Name = "b", Title = "B", Base = true });
        Bad("outside its lever's range", S("a", "A", "cell.capacity=5"));
        Bad("capacity", S("a", "A", "cell.capacty=2"));
        Bad("set twice", S("a", "A", "cell.capacity=2", "cell.capacity=3"));
        Bad("not closed", S("a", "A", "team:ops.members[shift=Day=3"));
        Bad("nowhere", S("a", "A", "data:changeovers.from=nowhere"));
        Bad("time", S("a", "A", "data:changeovers.from=no_time_column"));
        Bad("does not load a table", S("a", "A", "data:changeovers=changeovers_fast"));
        var c = Model();
        c.ExperimentReplications = 101;
        Check(ExperimentCheck.Of(c).Errors.Any(e => e.Contains("Replications")), "replications beyond the limit are refused");
        c.ExperimentReplications = 1;
        Check(ExperimentCheck.Of(c).Errors.Any(e => e.Contains("Replications")), "one replication (no interval) is refused");
        c.ExperimentReplications = 0;
        Check(ExperimentCheck.Of(c).Ok && ExperimentCheck.Of(c).Replications == ScenarioConfig.DefaultReplications, "0 replications = the default");
    }

    static void TestDataSetFactor()
    {
        var c = Model();
        var p = new Study(c).ParameterOf("data:changeovers.from", "changeovers", "changeovers_fast");
        Check(p is DataTableParameter d && d.Key == DataTableParameter.FromKey, "data:T.from is a data table factor");
        var config = c.Clone();
        new Study(c).Factor("data:changeovers.from", "changeovers_fast").Scenario("s", "changeovers_fast").Apply(config, "s");
        var t = config.Tables.Find(x => x.Name == "changeovers");
        Check(t.Columns["time"].SequenceEqual(new[] { "1", "0.5" }) && t.Source == DataSourceKind.Inline, "the variant's rows replace the table's");
        Check(!ReferenceEquals(t.Columns["time"], config.Tables.Find(x => x.Name == "changeovers_fast").Columns["time"]), "copied, not shared");
        var same = c.Clone();
        new Study(c).Factor("data:changeovers.from", "changeovers").Scenario("s", "changeovers").Apply(same, "s");
        Check(same.Tables.Find(x => x.Name == "changeovers").Columns["time"].SequenceEqual(c.Tables.Find(x => x.Name == "changeovers").Columns["time"]),
              "the table itself as level: as built");
        string err = Fails(() => new Study(c).Factor("data:changeovers.from", "nowhere").Scenario("s", "nowhere").Apply(c.Clone(), "s"));
        Check(err?.Contains("nowhere") == true && err.Contains("changeovers_fast"), "an unknown table is named, with the tables: " + err);
        Check(new Study(c).CurrentLevel("data:changeovers.from") == "changeovers", "its current level is the table itself");
        string run = new Study(c).Factor("data:changeovers.from", "changeovers", "changeovers_fast").Metric("out", "sink.input").Validate();
        Check(run == null, "a study over the data sets validates: " + run);
        var set = new Study(c).Factor("data:changeovers.from", "changeovers", "changeovers_fast").Metric("out", "sink.input").WithRunTime(400).Run();
        Check(set.Runs.All(r => r.Error == null) && set.Runs[0].Metrics["out"] != set.Runs[1].Metrics["out"],
              "the data set changes the run (faster changeovers, more out)");
    }

    static void TestSessionTables()
    {
        var c = Model();
        c.Levers.Add("data:changeovers: label=Changeovers load=true");
        c.Scenarios.Add(new ScenarioConfig { Name = "fast", Title = "Fast", Values = { "data:changeovers.from=changeovers_fast" } });
        var s = new ExperimentSession(c);
        Check(s.LoadableTables.SequenceEqual(new[] { "changeovers" }), "a load=true lever makes its table loadable");
        Check(s.DataSetOf("changeovers_fast") == "changeovers" && s.DataSetOf("changeovers") == null, "a table a scenario picks is a data set of the table it replaces");

        var own = c.Tables.Find(t => t.Name == "changeovers").Columns;
        var good = own.ToDictionary(kv => kv.Key, kv => kv.Value.Select(v => v).ToList());
        Check(s.CheckTable("changeovers", good).Count == 0, "the model's own rows pass: " + string.Join("; ", s.CheckTable("changeovers", good)));
        var missing = good.Where(kv => kv.Key != "time").ToDictionary(kv => kv.Key, kv => kv.Value);
        var why = s.CheckTable("changeovers", missing);
        Check(why.Count == 1 && why[0].Contains("time"), "a reader's missing column is named: " + string.Join("; ", why));
        Check(s.CheckTable("changeovers", new Dictionary<string, List<string>>()).Single().Contains("no rows"), "an empty file is refused");
        Check(s.CheckTable("changeovers_fast", good).Single().Contains("not a table"), "a table without a load lever is refused");

        var nine = good.ToDictionary(kv => kv.Key, kv => kv.Value.Select(v => kv.Key == "time" ? "9" : v).ToList());
        s.LoadTable("changeovers", new LoadedTable { Columns = nine, Origin = "loaded from nine.csv" });
        Check(s.Pending && s.Describe().EndsWith("1 change"), "a loaded table is a pending change: " + s.Describe());
        var applied = s.ApplyTables();
        Check(applied.Tables.ContainsKey("changeovers") && !s.Pending, "applying the tables makes them the live run's");
        s.UnloadTable("changeovers");
        Check(s.Pending && s.Draft.Tables.Count == 0, "back to bundled: pending until applied");
    }

    static void TestSession()
    {
        var c = Model();
        c.Levers.Add("cell.capacity: label=Cells min=1 max=4");
        c.Levers.Add("data:changeovers.from: label=Changeovers options=changeovers|changeovers_fast");
        c.Scenarios.Add(new ScenarioConfig { Name = "today", Title = "Today", Base = true });
        c.Scenarios.Add(new ScenarioConfig { Name = "two", Title = "Two cells", Values = { "cell.capacity=2" } });
        var s = new ExperimentSession(c);
        Check(s.HasRecords && s.UsableLevers.Count() == 2, "two usable levers");
        Check(s.Compared.SetEquals(new[] { "today", "two" }), "every scenario ticked for comparison: " + string.Join(",", s.Compared));
        Check(s.Describe() == "Today (base)" && !s.Pending, "the base, nothing pending: " + s.Describe());
        Check(s.Value("cell.capacity") == "1" && s.BaseValue("cell.capacity") == "1", "the model's value");

        s.ChooseScenario("two");
        Check(s.Value("cell.capacity") == "2" && !s.Changed("cell.capacity") && s.Pending, "a scenario's value, pending");
        s.SetLever("cell.capacity", "2.0");
        Check(!s.Changed("cell.capacity"), "a value equal to the scenario's is no change");
        s.SetLever("cell.capacity", "3");
        s.SetLever("data:changeovers.from", "CHANGEOVERS_FAST");
        Check(s.Changes == 2 && s.Value("data:changeovers.from") == "changeovers_fast", "an option as the lever offers it");
        Check(s.Describe() == "Two cells · 2 changes", s.Describe());
        Check(Fails(() => s.SetLever("cell.capacity", "5"))?.Contains("outside 1 – 4") == true, "outside the range: named");
        Check(Fails(() => s.SetLever("cell.capacity", "2,5"))?.Contains("not a number") == true, "a decimal comma is not a number (invariant culture)");
        Check(Fails(() => s.SetLever("cell.capacity", "2.5"))?.Contains("whole number") == true, "a count is whole");
        Check(Fails(() => s.SetLever("data:changeovers.from", "nope"))?.Contains("not one of") == true, "not an option");

        var applied = s.Apply();
        Check(!s.Pending && applied.Scenario == "two" && applied.Levers["cell.capacity"] == "3", "applied: a copy of the draft");
        var config = c.Clone();
        applied.Apply(config);
        Check(config.Elements.Find(e => e.Name == "cell").Get<int>("capacity") == 3
              && config.Tables.Find(t => t.Name == "changeovers").Columns["time"].SequenceEqual(c.Tables.Find(t => t.Name == "changeovers_fast").Columns["time"]),
              "the applied selection writes the run's config");
        s.ResetLever("cell.capacity");
        Check(s.Pending && s.Value("cell.capacity") == "2", "reset to the scenario's value: pending again");
        s.Discard();
        Check(!s.Pending && s.Value("cell.capacity") == "3", "discard: back to what was applied");

        s.ChooseScenario(ScenarioComparison.AsBuilt);
        Check(s.RunsAsBuilt && s.Describe() == "Model as built" && s.Changes == 0, "the model as built, the changes dropped");
        var asBuilt = c.Clone();
        s.Apply().Apply(asBuilt);
        Check(asBuilt.Elements.Find(e => e.Name == "cell").Get<int>("capacity") == 1, "as built: no record applied");
        Check(Fails(() => s.ChooseScenario("nope")) != null, "an unknown scenario fails");

        var bad = Model();
        bad.Levers.Add("cell.nope: min=1 max=2");
        var withBad = new ExperimentSession(bad);
        withBad.ChooseScenario(ScenarioComparison.AsBuilt);
        Check(!withBad.Pending, "without a base record, choosing the model as built changes nothing");
        Check(withBad.UsableLevers.Count() == 0 && withBad.Compared.SetEquals(new[] { ScenarioComparison.AsBuilt }), "a lever with an error is not usable; no records: as built compared");
    }

    static void TestSelection()
    {
        var c = Model();
        c.Scenarios.Add(new ScenarioConfig { Name = "fast", Title = "Fast", Values = { "data:changeovers.from=changeovers_fast", "cell.capacity=2" } });
        c.Scenarios.Add(new ScenarioConfig { Name = "today", Title = "Today", Base = true, Values = { "team:ops.members[shift=Day]=1" } });

        var none = new ExperimentSelection();
        Check(none.ScenarioOf(c)?.Name == "today", "no choice: the base record");
        var plain = c.Clone();
        plain.Scenarios.ForEach(s => s.Base = false);
        Check(new ExperimentSelection().IsEmpty(plain), "no base, no levers, no tables: empty");

        var sel = new ExperimentSelection { Scenario = "fast" };
        sel.Levers["cell.capacity"] = "3";
        sel.Levers["team:ops.members"] = "4";
        var applied = c.Clone();
        sel.Apply(applied);
        Check(applied.Elements.Find(e => e.Name == "cell").Get<int>("capacity") == 3, "a lever overrides the scenario for its path");
        Check(applied.Tables.Find(t => t.Name == "changeovers").Columns["time"].SequenceEqual(new[] { "1", "0.5" }), "the scenario's data set applies");
        Check(applied.ResourceTeams.Find(t => t.Name == "ops").Members.Count == 4, "a lever on a team's members applies");
        Check(c.Elements.Find(e => e.Name == "cell").Get<int>("capacity") == 1, "the model itself is unchanged");

        // the same values as study factors write the same config (one writer)
        var byStudy = c.Clone();
        new Study(c).Factor("data:changeovers.from", "changeovers_fast").Factor("cell.capacity", "3").Factor("team:ops.members", "4")
            .Scenario("s", "changeovers_fast", "3", "4").Apply(byStudy, "s");
        Check(ConfigJson.Serialize(byStudy) == ConfigJson.Serialize(applied), "the selection writes what a study of the same factors writes");

        var baseSel = c.Clone();
        new ExperimentSelection().Apply(baseSel);
        Check(baseSel.ResourceTeams.Find(t => t.Name == "ops").Members.Count(m => m.Properties.Contains("shift='Day'")) == 1, "the base record's values apply");

        var loaded = new ExperimentSelection { Scenario = "fast" };
        loaded.Tables["changeovers"] = new LoadedTable { Origin = "loaded from mine.csv", Columns = { ["from"] = new List<string> { "*" }, ["to"] = new List<string> { "*" }, ["time"] = new List<string> { "9" } } };
        var withTable = c.Clone();
        loaded.Apply(withTable);
        Check(withTable.Tables.Find(t => t.Name == "changeovers").Columns["time"].SequenceEqual(new[] { "1", "0.5" }),
              "a scenario's data set of a loaded table still uses its data set");
        var tableOnly = new ExperimentSelection { Scenario = "today" };
        tableOnly.Tables["changeovers"] = loaded.Tables["changeovers"];
        var withLoaded = c.Clone();
        tableOnly.Apply(withLoaded);
        Check(withLoaded.Tables.Find(t => t.Name == "changeovers").Columns["time"].SequenceEqual(new[] { "9" }), "a loaded table replaces the model's rows");

        Check(Fails(() => new ExperimentSelection { Scenario = "nope" }.Apply(c.Clone()))?.Contains("nope") == true, "an unknown scenario is named");
        var badLever = new ExperimentSelection();
        badLever.Levers["cell.capacty"] = "2";
        Check(Fails(() => badLever.Apply(c.Clone()))?.Contains("capacity") == true, "a lever value that does not apply fails, with the catalog's did-you-mean");
        var badTable = new ExperimentSelection();
        badTable.Tables["nope"] = new LoadedTable();
        Check(Fails(() => badTable.Apply(c.Clone()))?.Contains("nope") == true, "a loaded table the model does not have is named");
    }

    static void TestScenarioWithAnotherDistribution()
    {
        SimulationConfig With(params string[] values)
        {
            var m = Model();
            m.Elements.Find(e => e.Name == "cell").Set("delayStrategy", "Constant~2");
            var s = new ScenarioConfig { Name = "spread", Title = "Spread", Description = "x" };
            s.Values.AddRange(values);
            m.Scenarios.Add(s);
            m.Scenarios.Add(new ScenarioConfig { Name = "two", Title = "Two cells", Description = "x", Values = { "cell.capacity=2" } });
            return m;
        }
        string type = "cell.delayStrategy.strategyType=Uniform", min = "cell.delayStrategy.uniformMin=1", max = "cell.delayStrategy.uniformMax=3";
        var c = With(min, type, max);
        Check(ExperimentCheck.Of(c).Ok, "accepted, in any order: " + string.Join(" / ", ExperimentCheck.Of(c).Errors));
        var study = ScenarioComparison.StudyFor(c, null, 2, 1);
        Check(study.Validate() == null, "the comparison validates: " + study.Validate());
        Check(study.Scenarios[0].Values.Count(v => v == "n/a") == 2 && study.Scenarios[1].Values.All(v => v != "n/a") && study.Scenarios[2].Values.Count(v => v == "n/a") == 2, "n/a where the model's own type runs");
        Check(study.Run().Runs.All(r => r.Error == null), "and it runs");
        string lacks = string.Join(" / ", ExperimentCheck.Of(With(type, min)).Errors);
        Check(lacks.Contains("Uniform needs uniformMax"), "a number it lacks is told: " + lacks);
        string alone = string.Join(" / ", ExperimentCheck.Of(With(min)).Errors);
        Check(alone.Contains("belongs to another distribution"), "a key without its type: " + alone);
        // a lever moves the numbers of the distribution that the model has: with a scenario of another type, it does nothing
        var lever = With(type, min, max);
        lever.Levers.Add("cell.delayStrategy.constantValue: min=1 max=5");
        var applied = new ExperimentSelection { Scenario = "spread" };
        applied.Levers["cell.delayStrategy.constantValue"] = "4";
        var config = lever.Clone();
        applied.Apply(config);
        Check(config.Elements.Find(e => e.Name == "cell").Get<SamplerSettings>("delayStrategy")?.ToString() == "Uniform~1~3", "the scenario's type wins: " + config.Elements.Find(e => e.Name == "cell").Get<SamplerSettings>("delayStrategy"));
        var types = With();
        types.Levers.Add("cell.delayStrategy.strategyType:");
        var offered = ExperimentCheck.Of(types).Levers[0];
        Check(offered.Ok && offered.Options.SequenceEqual(new[] { "Constant" }), "a lever on the type offers those the model has the numbers of: " + string.Join("|", offered.Options ?? new string[0]));
        Check(offered.Warnings.Any(w => w.Contains("Uniform") && w.Contains("left out") && w.Contains("numbers")), "and says which it leaves out, and why: " + string.Join(" / ", offered.Warnings));
        types.Levers[0] = "cell.delayStrategy.strategyType: options=Constant|Uniform";
        Check(ExperimentCheck.Of(types).Errors.Any(e => e.Contains("Uniform needs uniformMin and uniformMax")), "one that it lacks is told");
        types.Levers[0] = "cell.delayStrategy.strategyType: options=Constant";
        Check(!ExperimentCheck.Of(types).Levers[0].Warnings.Any(w => w.Contains("left out")), "not when the options are given");
        var formula = With();
        formula.Elements.Find(e => e.Name == "cell").Set("delayStrategy", "Expression~2");
        formula.Levers.Add("cell.delayStrategy.strategyType:");
        string none = string.Join(" / ", ExperimentCheck.Of(formula).Errors);
        Check(none.Contains("numbers of no distribution"), "a formula has no type to offer: " + none);
        // a scenario that gives its type a value it does not use
        var spare = With("cell.delayStrategy.strategyType=Constant", "cell.delayStrategy.expression=5");
        Check(ExperimentCheck.Of(spare).Ok && ScenarioComparison.StudyFor(spare, null, 1, 1).Run().Runs.All(r => r.Error == null), "a value its type does not use stops nothing: " + string.Join(" / ", ExperimentCheck.Of(spare).Errors));
        var other = With();
        other.Levers.Add("cell.delayStrategy.uniformMin: min=1 max=5");
        string refused = string.Join(" / ", ExperimentCheck.Of(other).Errors);
        Check(refused.Contains("a lever moves the keys of the distribution that the model has"), "a lever on another type's key: " + refused);
    }

    static void TestComparisonStudy()
    {
        var c = Model();
        c.Scenarios.Add(new ScenarioConfig { Name = "fast", Title = "Fast", Values = { "data:changeovers.from=changeovers_fast" } });
        c.Scenarios.Add(new ScenarioConfig { Name = "two", Title = "Two cells", Values = { "cell.capacity=2" } });
        var study = ScenarioComparison.StudyFor(c, null, 3, 11);
        Check(study.Scenarios.Select(s => s.Name).SequenceEqual(new[] { ScenarioComparison.AsBuilt, "fast", "two" }), "no base record: the model as built first");
        Check(study.FactorLabels.SequenceEqual(new[] { "data:changeovers.from", "cell.capacity" }), "the factors: every path a scenario sets");
        Check(study.Scenarios[1].Values.SequenceEqual(new[] { "changeovers_fast", "1" }) && study.Scenarios[0].Values.SequenceEqual(new[] { "changeovers", "1" }),
              "a path a scenario does not set takes the model's value");
        Check(study.Metrics.Select(m => m.Name).SequenceEqual(new[] { "sink_input", "cell_utilization" }), "the metrics: the KPI display records (their names as identifiers)");
        Check(!study.RecordStatistics && study.Replications == 3 && study.BaseSeed == 11, "metrics only, the replications and the seed given");
        Check(study.Validate() == null, "the study validates: " + study.Validate());
        Check(ExperimentCheck.BuildProblems(c).Count == 0, "every scenario builds: " + string.Join("; ", ExperimentCheck.BuildProblems(c)));

        c.Scenarios[1].Base = true;
        var withBase = ScenarioComparison.StudyFor(c, new[] { "fast" }, 2, 1);
        Check(withBase.Scenarios.Select(s => s.Name).SequenceEqual(new[] { "two", "fast" }), "the base record first; only the chosen others");
        var cur = new ExperimentSelection();
        cur.Levers["cell.capacity"] = "3";
        var withCurrent = ScenarioComparison.StudyFor(c, new[] { "fast" }, 2, 1, cur);
        Check(withCurrent.Scenarios.Last().Name == ScenarioComparison.Current && withCurrent.Scenarios.Last().Values.Contains("3"),
              "the live settings as a scenario of their own");
        var onlyCurrent = ScenarioComparison.StudyFor(c, new string[0], 2, 1, cur);
        Check(onlyCurrent.Scenarios.Select(s => s.Name).SequenceEqual(new[] { "two", ScenarioComparison.Current }),
              "no scenario ticked: the base and the live settings only (null is every scenario)");
        Check(Fails(() => ScenarioComparison.StudyFor(c, new[] { "nope" }, 2, 1))?.Contains("nope") == true, "an unknown scenario is named");
        Check(Fails(() => ScenarioComparison.StudyFor(c, null, 200000, 1)) != null, "a comparison past the run limit is refused before it is enumerated");
        var noKpi = Model();
        noKpi.KpiDisplay.Clear();
        Check(Fails(() => ScenarioComparison.MetricsOf(noKpi))?.Contains("KPI") == true, "no KPIs and no display records: refused, saying what to add");
        noKpi.Kpis.Add("_helper = 1");
        noKpi.Kpis.Add("busy = 2");
        Check(ScenarioComparison.MetricsOf(noKpi).SequenceEqual(new[] { ("busy", "model.kpi:busy") }), "no display records: the model's KPIs, helpers left out");
        var hidden = Model();
        hidden.KpiDisplay.Add("_x: show=none");
        Check(ScenarioComparison.MetricsOf(hidden).Count == 2, "a record shown nowhere is left out");
    }

    static void TestComparisonTable()
    {
        var c = Model();
        c.Scenarios.Add(new ScenarioConfig { Name = "fast", Title = "Fast changeovers", Values = { "data:changeovers.from=changeovers_fast" } });
        c.Scenarios.Add(new ScenarioConfig { Name = "same", Title = "Same", Values = { "cell.capacity=1" } });
        var study = ScenarioComparison.StudyFor(c, null, 4, 21);
        study.RunTime = 400;
        var set = study.Run();
        var seeds = set.Runs.GroupBy(r => r.Scenario).Select(g => string.Join(",", g.OrderBy(r => r.Replication).Select(r => r.Seed))).Distinct().ToList();
        Check(seeds.Count == 1 && seeds[0] == "21,22,23,24", "replication r runs with seed base + r − 1 in every scenario: " + string.Join(" | ", seeds));

        var displays = KpiDisplay.ParseAll(c.KpiDisplay);
        var titles = c.Scenarios.ToDictionary(s => s.Name, s => s.Title);
        var table = ScenarioComparison.Of(set, ScenarioComparison.AsBuilt, displays, titles);
        Check(table.Scenarios.Select(s => s.Name).SequenceEqual(new[] { ScenarioComparison.AsBuilt, "fast", "same" }) && table.Scenarios[0].IsBase
              && table.Scenarios[0].Title == "Model as built" && table.Scenarios[1].Title == "Fast changeovers", "the scenarios, the base first, with their titles");
        Check(table.Replications == 4 && table.Rows.Count == 2 && table.Rows[0].Label == "Jobs out", "one row per KPI, labelled by its display");
        var outRow = table.Rows[0];
        double Out(string s, int rep) => set.Runs.First(r => r.Scenario == s && r.Replication == rep).Metrics["sink_input"];
        double expected = Enumerable.Range(1, 4).Select(i => Out("fast", i) - Out(ScenarioComparison.AsBuilt, i)).Average();
        var fast = outRow.Cells[1];
        Check(Math.Abs(fast.Difference - expected) < 1e-9 && fast.Pairs == 4, $"the paired difference is the mean of the differences on the same seed ({fast.Difference} vs {expected})");
        Check(Math.Abs(outRow.Cells[0].Mean - Enumerable.Range(1, 4).Select(i => Out(ScenarioComparison.AsBuilt, i)).Average()) < 1e-9 && outRow.Cells[0].N == 4, "the base's mean");
        Check(double.IsNaN(outRow.Cells[0].Difference) && outRow.Cells[0].DifferenceText == "", "the base has no difference");
        var same = outRow.Cells[2];
        Check(same.Difference == 0 && same.Verdict == ComparisonVerdict.NoClearDifference, $"the same model on the same seeds: no difference ({same.Difference}, {same.Verdict})");
        Check(fast.Verdict == ComparisonVerdict.Better || fast.Verdict == ComparisonVerdict.NoClearDifference, "a verdict in the KPI's direction: " + fast.Verdict);
        Check(table.Rows[1].Cells[1].Verdict != ComparisonVerdict.Better && table.Rows[1].Cells[1].Verdict != ComparisonVerdict.Worse, "better=none never judges");
        Check(fast.Text.Contains("±") && !fast.Text.Contains(","), "a mean shown with its half-width, invariant: " + fast.Text);

        Check(ScenarioComparison.VerdictOf(2, 1, KpiBetter.Higher) == ComparisonVerdict.Better && ScenarioComparison.VerdictOf(2, 1, KpiBetter.Lower) == ComparisonVerdict.Worse
              && ScenarioComparison.VerdictOf(-2, 1, KpiBetter.Lower) == ComparisonVerdict.Better && ScenarioComparison.VerdictOf(0.5, 1, KpiBetter.Higher) == ComparisonVerdict.NoClearDifference
              && ScenarioComparison.VerdictOf(2, double.NaN, KpiBetter.Higher) == ComparisonVerdict.None && ScenarioComparison.VerdictOf(2, 1, KpiBetter.None) == ComparisonVerdict.None,
              "verdicts: the interval against 0, in the KPI's direction");

        set.Runs.First(r => r.Scenario == "fast" && r.Replication == 2).Error = "boom";
        var withFailure = ScenarioComparison.Of(set, ScenarioComparison.AsBuilt, displays, titles);
        Check(withFailure.Scenarios[1].FailedRuns == 1 && withFailure.Scenarios[1].FirstError == "boom" && withFailure.Rows[0].Cells[1].N == 3
              && withFailure.Rows[0].Cells[1].Pairs == 3, "a failed run is counted and kept out of the means and the pairs");
    }

    static void TestRecordsAreInert()
    {
        foreach (var (name, make) in new (string, Func<SimulationConfig>)[] { ("basic_line", ReferenceModels.BasicLine), ("setup_matrix_grouping", ReferenceModels.SetupMatrixGrouping) })
        {
            var plain = make();
            var withRecords = make();
            withRecords.Levers.Add("x.y: min=1 max=2");
            withRecords.Scenarios.Add(new ScenarioConfig { Name = "s", Title = "S", Values = { "sink.nothing=1" } });
            withRecords.ExperimentReplications = 5;
            ResultSet Run(SimulationConfig m) => new Study(m).Metric("out", "sink.input").Metric("ct", "sink.tis_avg").WithReplications(2).WithSeed(3).WithRunTime(500).Run();
            var a = Run(plain);
            var b = Run(withRecords);
            Check(a.Runs.Zip(b.Runs, (x, y) => x.Metrics["out"] == y.Metrics["out"] && x.Metrics["ct"].Equals(y.Metrics["ct"])).All(v => v),
                  $"{name}: the same results with and without records (even broken ones)");
        }
    }

    // a comparison (the HUD's) may run a model at another horizon and warm-up than it was built for: its KPIs and arrivals
    // must follow the run's window, so the overridden study equals the model built at those values, shorter or longer
    static void TestHorizonOverride()
    {
        foreach (var (name, make, horizon, warmup) in new (string, Func<double, double, SimulationConfig>, double, double)[]
                 {
                     ("emergency_department", (h, w) => ReferenceModels.EmergencyDepartment(h, w), 3 * 1440, 1440),
                     ("surgical_block", (h, w) => ReferenceModels.SurgicalBlock(h, w), 9 * 1440, 2 * 1440),
                 })
        {
            Dictionary<string, double> Kpis(SimulationConfig m)
            {
                var study = new Study(m).WithReplications(1).WithSeed(5).WithRunTime(horizon);
                study.Model.WarmupTime = warmup;
                foreach (string k in m.Kpis.Select(r => r.Split('=')[0].Trim()).Where(k => !k.StartsWith("_")))
                    study.Metric(k, "model.kpi:" + k);
                var run = study.Run().Runs.Single();
                Check(run.Error == null, $"{name}: the run fails: {run.Error}");
                return run.Metrics;
            }
            var built = Kpis(make(horizon, warmup));
            foreach (var (label, h, w) in new[] { ("shorter", 1440.0, 0.0), ("longer", horizon * 3, warmup * 2) })
            {
                var overridden = Kpis(make(h, w));
                var differ = built.Where(kv => !overridden.TryGetValue(kv.Key, out double v) || Math.Abs(v - kv.Value) > 1e-9 * Math.Max(1, Math.Abs(kv.Value)))
                                  .Select(kv => $"{kv.Key} {kv.Value} vs {(overridden.TryGetValue(kv.Key, out double v2) ? v2.ToString(CultureInfo.InvariantCulture) : "missing")}").ToList();
                Check(built.Count > 5 && differ.Count == 0, $"{name}: built {label} and overridden, the KPIs differ: {string.Join("; ", differ)}");
            }
        }
        var sb = ReferenceModels.SurgicalBlock(9 * 1440, 2 * 1440);
        var touch = new Study(sb).WithReplications(1).WithSeed(5).Metric("touch", "model.kpi:touch_utilization").Run().Runs.Single().Metrics["touch"];
        Check(touch > 0.5 && touch < 1, "surgical_block: touch utilisation over its own window is a share of the session: " + touch);
    }
}
