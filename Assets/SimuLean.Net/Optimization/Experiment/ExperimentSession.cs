using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Serialization;

namespace SimuLean.Optimization
{
    /// <summary>
    /// What the runtime interface's Experiment workspace edits, without any interface: a model's experiment records as
    /// <see cref="ExperimentCheck"/> reads them, the selection being edited (<see cref="Draft"/>) and the one last applied to
    /// the live run (<see cref="Applied"/>). A lever value that equals the chosen scenario's is no change: it is not kept.
    /// Held for a session, never saved. Numbers are read and written in the invariant culture.
    /// </summary>
    public sealed class ExperimentSession
    {
        /// <summary>The model as extracted (no selection applied).</summary>
        public SimulationConfig Model { get; }
        public ExperimentReport Report { get; }
        /// <summary>The selection being edited.</summary>
        public ExperimentSelection Draft { get; private set; } = new ExperimentSelection();
        /// <summary>The selection the live run was last built with (empty before any Apply).</summary>
        public ExperimentSelection Applied { get; private set; } = new ExperimentSelection();
        /// <summary>The scenarios ticked for a comparison (by name; <see cref="ScenarioComparison.AsBuilt"/> for the model as
        /// built). Every comparable scenario is ticked at first.</summary>
        public HashSet<string> Compared { get; } = new HashSet<string>(StringComparer.Ordinal);

        private readonly Dictionary<string, string> baseValues = new Dictionary<string, string>(StringComparer.Ordinal);

        public ExperimentSession(SimulationConfig model)
        {
            Model = model ?? throw new ArgumentNullException(nameof(model));
            Report = ExperimentCheck.Of(model);
            foreach (var s in Report.Scenarios) if (s.Ok && !string.IsNullOrWhiteSpace(s.Scenario.Name)) Compared.Add(s.Scenario.Name);
            if (BaseRecord == null) Compared.Add(ScenarioComparison.AsBuilt);
        }

        /// <summary>True when the model offers something to try (a lever or a scenario).</summary>
        public bool HasRecords => Report.Levers.Count > 0 || Report.Scenarios.Count > 0;

        /// <summary>The record marked base, or null (the model as built is the base).</summary>
        public ScenarioConfig BaseRecord => Report.Scenarios.Select(s => s.Scenario).FirstOrDefault(s => s.Base);

        /// <summary>The levers that can be used (those without errors), in record order.</summary>
        public IEnumerable<LeverStatus> UsableLevers => Report.Levers.Where(l => l.Ok && l.Lever != null);

        /// <summary>The scenario the draft runs (its record), or null for the model as built.</summary>
        public ScenarioConfig ChosenScenario => Draft.ScenarioOf(Model);

        /// <summary>Chooses the scenario to run (null or empty = the base) and drops the lever changes.</summary>
        public void ChooseScenario(string name)
        {
            if (!string.IsNullOrWhiteSpace(name) && name != ScenarioComparison.AsBuilt
                && !Report.Scenarios.Exists(s => s.Scenario.Name == name))
                throw new ArgumentException($"No scenario '{name}' in the model.");
            // without a base record, the model as built is the base: chosen as such (no change from the default)
            Draft.Scenario = string.IsNullOrWhiteSpace(name) || (name == ScenarioComparison.AsBuilt && BaseRecord == null) ? null : name;
            Draft.Levers.Clear();
        }

        /// <summary>True when the draft runs the model as built (no scenario record, or the as-built choice).</summary>
        public bool RunsAsBuilt => Draft.Scenario == ScenarioComparison.AsBuilt || (string.IsNullOrWhiteSpace(Draft.Scenario) && BaseRecord == null);

        /// <summary>The model's own value of a path (as a level is written), or null.</summary>
        public string BaseValue(string path)
        {
            if (!baseValues.TryGetValue(path, out string v))
            {
                try { v = ExperimentCheck.BaseOf(Model, path); }
                catch (Exception e) when (e is ArgumentException || e is FormatException || e is InvalidOperationException) { v = null; }
                baseValues[path] = v;
            }
            return v;
        }

        /// <summary>The chosen scenario's value of a path, else the model's.</summary>
        public string ScenarioValue(string path)
        {
            var record = RunsAsBuilt ? null : ChosenScenario;
            foreach (string text in record?.Values ?? new List<string>())
            {
                if (string.IsNullOrWhiteSpace(text)) continue;
                var (p, value) = ScenarioConfig.SplitValue(text);
                if (p == path) return value;
            }
            return BaseValue(path);
        }

        /// <summary>The value a lever has in the draft: its change, else the scenario's, else the model's.</summary>
        public string Value(string path) => Draft.Levers.TryGetValue(path, out string v) ? v : ScenarioValue(path);

        /// <summary>True when the draft changes this lever from the chosen scenario's value.</summary>
        public bool Changed(string path) => Draft.Levers.ContainsKey(path);

        /// <summary>How many levers the draft changes from the chosen scenario.</summary>
        public int Changes => Draft.Levers.Count;

        /// <summary>Why <paramref name="value"/> is not a value of the lever on <paramref name="path"/> (outside its range, not
        /// one of its options, not a number), or null.</summary>
        public string ValueProblem(string path, string value)
        {
            var lever = Report.Levers.Find(l => l.Lever?.Path == path);
            if (lever == null) return $"'{path}' is no lever of the model.";
            if (!lever.Ok) return string.Join(" ", lever.Errors);
            string v = (value ?? "").Trim();
            switch (lever.Kind)
            {
                case LeverKind.Number:
                    if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) || double.IsNaN(d) || double.IsInfinity(d))
                        return $"'{value}' is not a number (write a point for decimals: 2.5).";
                    if (d < lever.Lever.Min || d > lever.Lever.Max)
                        return $"{v} is outside {LeverRecord.Fmt(lever.Lever.Min)} – {LeverRecord.Fmt(lever.Lever.Max)}.";
                    if (lever.Integer && d != Math.Floor(d)) return $"{v} is not a whole number.";
                    return null;
                case LeverKind.Choice:
                case LeverKind.DataSet:
                    return lever.Options.Contains(v, StringComparer.OrdinalIgnoreCase) ? null : $"'{v}' is not one of {string.Join(", ", lever.Options)}.";
                default:
                    return "This lever is a table: load or replace it in Data.";
            }
        }

        /// <summary>Sets a lever in the draft (a value equal to the scenario's removes the change). A value that is not the
        /// lever's fails, naming why.</summary>
        public void SetLever(string path, string value)
        {
            string problem = ValueProblem(path, value);
            if (problem != null) throw new ArgumentException($"{LabelOf(path)}: {problem}");
            string v = Normalised(path, value.Trim());
            if (Same(v, ScenarioValue(path))) Draft.Levers.Remove(path);
            else Draft.Levers[path] = v;
        }

        /// <summary>Puts a lever back to the chosen scenario's value.</summary>
        public void ResetLever(string path) => Draft.Levers.Remove(path);

        /// <summary>Back to what was applied last.</summary>
        public void Discard() => Draft = Applied.Clone();

        /// <summary>True when the draft differs from what was applied (the live run would change at the next reset).</summary>
        public bool Pending => !Draft.SameAs(Applied);

        /// <summary>Takes the draft as the applied selection and returns a copy for the run to build with.</summary>
        public ExperimentSelection Apply()
        {
            Applied = Draft.Clone();
            return Applied.Clone();
        }

        /// <summary>The draft as one line: "Winter peak · 2 changes", "Model as built", "Today (base)".</summary>
        public string Describe()
        {
            string name = RunsAsBuilt ? "Model as built" : TitleOf(ChosenScenario) + (ChosenScenario.Base ? " (base)" : "");
            int n = Changes + Draft.Tables.Count;
            return n == 0 ? name : $"{name} · {n} {(n == 1 ? "change" : "changes")}";
        }

        // ── tables ───────────────────────────────────────────────────────────

        /// <summary>The tables the user may load or replace: those of a usable <c>data:T load=true</c> lever.</summary>
        public IEnumerable<string> LoadableTables => UsableLevers.Where(l => l.Kind == LeverKind.Table).Select(l => l.Lever.Path.Substring(5));

        /// <summary>True when the user may load or replace <paramref name="table"/>.</summary>
        public bool CanLoad(string table) => LoadableTables.Contains(table);

        /// <summary>The table <paramref name="table"/> is a data set of (a lever <c>data:T.from</c> offers it, or a scenario
        /// picks it), or null.</summary>
        public string DataSetOf(string table)
        {
            if (string.IsNullOrWhiteSpace(table)) return null;
            foreach (var l in UsableLevers)
                if (l.Kind == LeverKind.DataSet && l.Options.Contains(table))
                {
                    string t = TableOfDataSet(l.Lever.Path);
                    if (t != null && t != table) return t;
                }
            foreach (var s in Report.Scenarios)
                foreach (string text in s.Scenario?.Values ?? new List<string>())
                {
                    if (string.IsNullOrWhiteSpace(text)) continue;
                    var (p, v) = ScenarioConfig.SplitValue(text);
                    string t = TableOfDataSet(p);
                    if (t != null && v == table && t != table) return t;
                }
            return null;
        }

        private static string TableOfDataSet(string path)
            => path != null && path.StartsWith("data:", StringComparison.Ordinal) && path.EndsWith(".from", StringComparison.Ordinal) && path.Length > 10
               ? path.Substring(5, path.Length - 10) : null;

        /// <summary>
        /// Why <paramref name="columns"/> cannot replace <paramref name="table"/> (empty when they can): the table is not
        /// loadable, has no rows, a reader of it misses a column it needs (<see cref="DataSourceReport"/>), or the model
        /// does not build with it (with the draft's scenario, levers and other loaded tables — a cell that does not read as
        /// a number fails here, named). <paramref name="with"/> is the selection to build with (default the draft): pass a
        /// copy taken on the main thread when checking on a worker while the draft may change.
        /// </summary>
        public List<string> CheckTable(string table, Dictionary<string, List<string>> columns, ExperimentSelection with = null)
        {
            var problems = new List<string>();
            if (!CanLoad(table)) { problems.Add($"'{table}' is not a table this model lets you load."); return problems; }
            if (columns == null || columns.Count == 0 || columns.Values.All(c => c == null || c.Count == 0))
            { problems.Add("The file has no rows."); return problems; }
            var candidate = new LoadedTable { Columns = columns };
            var config = Model.Clone();
            ExperimentSelection.ApplyTables(config, new[] { new KeyValuePair<string, LoadedTable>(table, candidate) });
            var info = DataSourceReport.Describe(config).FirstOrDefault(t => t.Name == table);
            foreach (var r in info?.Readers ?? Array.Empty<DataReader>())
                if (r.Missing.Count > 0) problems.Add($"{r.Owner} ({r.Setting}) needs the column{(r.Missing.Count == 1 ? "" : "s")} {string.Join(", ", r.Missing)}.");
            if (problems.Count > 0) return problems;
            try
            {
                var trial = (with ?? Draft).Clone();
                trial.Tables[table] = candidate;
                var built = Model.Clone();
                trial.Apply(built);
                new SimuLean.Headless.HeadlessModelFactory(new SimClock(1), enableLogging: false).BuildModel(built);
            }
            catch (Exception e) { problems.Add("The model does not build with it: " + e.Message); }
            return problems;
        }

        /// <summary>Puts <paramref name="loaded"/> in place of <paramref name="table"/> in the draft (checked first:
        /// <see cref="CheckTable"/>).</summary>
        public void LoadTable(string table, LoadedTable loaded)
        {
            if (!CanLoad(table)) throw new ArgumentException($"'{table}' is not a table this model lets you load.");
            Draft.Tables[table] = loaded ?? throw new ArgumentNullException(nameof(loaded));
        }

        /// <summary>Back to the model's own rows of <paramref name="table"/> (in the draft).</summary>
        public void UnloadTable(string table) => Draft.Tables.Remove(table);

        /// <summary>The draft's loaded tables become the applied ones (the lever and scenario changes stay pending): what a
        /// table load does, so the next reset builds with it. Returns a copy for the run to build with.</summary>
        public ExperimentSelection ApplyTables()
        {
            var next = Applied.Clone();
            next.Tables.Clear();
            foreach (var kv in Draft.Tables) next.Tables[kv.Key] = kv.Value;
            Applied = next;
            return Applied.Clone();
        }

        /// <summary>A lever's label (its path when it has none).</summary>
        public string LabelOf(string path) => Report.Levers.Find(l => l.Lever?.Path == path)?.Lever?.Label ?? path;

        private static string TitleOf(ScenarioConfig s) => string.IsNullOrWhiteSpace(s?.Title) ? s?.Name ?? "" : s.Title;

        // a number written as a level is (invariant, shortest form); an option as the lever offers it
        private string Normalised(string path, string value)
        {
            var lever = Report.Levers.Find(l => l.Lever?.Path == path);
            if (lever?.Kind == LeverKind.Number) return LeverRecord.Fmt(double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture));
            return lever?.Options.FirstOrDefault(o => string.Equals(o, value, StringComparison.OrdinalIgnoreCase)) ?? value;
        }

        private static bool Same(string a, string b)
        {
            if (a == null || b == null) return a == b;
            if (double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
                && double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out double y)) return x == y;
            return string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }
}
