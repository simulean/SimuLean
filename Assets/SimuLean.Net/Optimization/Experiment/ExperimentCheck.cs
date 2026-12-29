using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using SimuLean.Serialization;

namespace SimuLean.Optimization
{
    /// <summary>What a lever is in its model (<see cref="LeverStatus.Kind"/>).</summary>
    public enum LeverKind
    {
        /// <summary>The path does not resolve (see the lever's errors).</summary>
        Unknown,
        /// <summary>A number between min and max (a count, a time, a factor).</summary>
        Number,
        /// <summary>One of the options (a catalog choice, a yes / no, a declared text setting).</summary>
        Choice,
        /// <summary>A data set: <c>data:T.from</c>, one of the model's tables replaces T's rows.</summary>
        DataSet,
        /// <summary>A table the user may load or replace (<c>data:T</c>, <c>load=true</c>).</summary>
        Table,
    }

    /// <summary>A lever record as its model reads it: the parsed record (null when it does not parse), its kind, the
    /// model's value (its base), the options a choice offers and its problems.</summary>
    public sealed class LeverStatus
    {
        public string Record { get; internal set; }
        public LeverRecord Lever { get; internal set; }
        public LeverKind Kind { get; internal set; }
        /// <summary>The model's value as a level is written (<c>4</c>, <c>Fifo</c>, a table's name); null for a table lever.</summary>
        public string Base { get; internal set; }
        /// <summary>True when the number is whole (the step defaults to 1).</summary>
        public bool Integer { get; internal set; }
        /// <summary>The options it offers (a choice: the record's, else the catalog's; a data set: the tables).</summary>
        public IReadOnlyList<string> Options { get; internal set; } = Array.Empty<string>();
        public List<string> Errors { get; } = new List<string>();
        public List<string> Warnings { get; } = new List<string>();
        public bool Ok => Errors.Count == 0;
        /// <summary>The step a number moves by: the record's, else 1 for a whole number, else NaN (continuous).</summary>
        public double Step => Lever == null ? double.NaN : !double.IsNaN(Lever.Step) ? Lever.Step : Integer ? 1 : double.NaN;
    }

    /// <summary>A scenario record as its model reads it: its values split, and its problems.</summary>
    public sealed class ScenarioStatus
    {
        public ScenarioConfig Scenario { get; internal set; }
        /// <summary>Its values as (path, value), in order; the ones that do not split are left out (an error says so).</summary>
        public List<KeyValuePair<string, string>> Values { get; } = new List<KeyValuePair<string, string>>();
        public List<string> Errors { get; } = new List<string>();
        public List<string> Warnings { get; } = new List<string>();
        public bool Ok => Errors.Count == 0;
    }

    /// <summary>The check of a model's experiment records: each lever and scenario with its problems, and every problem
    /// once, prefixed with the record it belongs to.</summary>
    public sealed class ExperimentReport
    {
        public List<LeverStatus> Levers { get; } = new List<LeverStatus>();
        public List<ScenarioStatus> Scenarios { get; } = new List<ScenarioStatus>();
        /// <summary>Problems of the records as a whole (two bases, the replications).</summary>
        public List<string> General { get; } = new List<string>();
        public int Replications { get; internal set; }

        public IEnumerable<string> Errors
            => General.Concat(Levers.SelectMany(l => l.Errors.Select(e => $"Lever '{l.Lever?.Path ?? l.Record}': {e}")))
                      .Concat(Scenarios.SelectMany(s => s.Errors.Select(e => $"Scenario '{s.Scenario?.Name}': {e}")));

        public IEnumerable<string> Warnings
            => Levers.SelectMany(l => l.Warnings.Select(e => $"Lever '{l.Lever?.Path ?? l.Record}': {e}"))
                     .Concat(Scenarios.SelectMany(s => s.Warnings.Select(e => $"Scenario '{s.Scenario?.Name}': {e}")));

        public bool Ok => !Errors.Any();

        /// <summary>The base scenario: the record marked base, else null (the model as built).</summary>
        public ScenarioConfig Base => Scenarios.Select(s => s.Scenario).FirstOrDefault(s => s != null && s.Base);
    }

    /// <summary>
    /// Checks the experiment records of a model (<see cref="SimulationConfig.Levers"/>, <see cref="SimulationConfig.Scenarios"/>,
    /// <see cref="SimulationConfig.ExperimentReplications"/>) against the model, without building it: every path resolves as
    /// a study factor (the catalog's own errors: "did you mean", a structural key refused naming why), a lever's range and
    /// options are values its key takes, a data set covers what its table's readers need, a scenario's value applies and
    /// lies in its lever's range. Not run at every build: a typo in a scenario never stops the model from running. Its
    /// base values are the model's own (<see cref="BaseOf"/>).
    /// </summary>
    public static class ExperimentCheck
    {
        /// <summary>The largest number of replications a comparison may start with.</summary>
        public const int MaxReplications = 100;

        private static readonly Regex NamePattern = new Regex("^[A-Za-z0-9_-]+$");

        public static ExperimentReport Of(SimulationConfig model)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            var report = new ExperimentReport
            {
                Replications = model.ExperimentReplications > 0 ? model.ExperimentReplications : ScenarioConfig.DefaultReplications,
            };
            if (model.ExperimentReplications != 0 && (model.ExperimentReplications < 2 || model.ExperimentReplications > MaxReplications))   // one run has no interval
                report.General.Add($"Replications {model.ExperimentReplications}: give 2 to {MaxReplications} (0 = {ScenarioConfig.DefaultReplications}).");

            // the paths and levels are read on one copy (reading a catalog may complete an element's rule records)
            var read = model.Clone();
            var paths = new HashSet<string>(StringComparer.Ordinal);
            foreach (string record in model.Levers ?? new List<string>())
            {
                if (string.IsNullOrWhiteSpace(record)) continue;
                var status = new LeverStatus { Record = record };
                report.Levers.Add(status);
                try { status.Lever = LeverRecord.Parse(record); }
                catch (FormatException e) { status.Errors.Add(e.Message); continue; }
                if (!paths.Add(status.Lever.Path)) { status.Errors.Add("this path has another lever already."); continue; }
                CheckLever(read, status);
            }

            var names = new HashSet<string>(StringComparer.Ordinal);
            int bases = 0;
            foreach (var scenario in model.Scenarios ?? new List<ScenarioConfig>())
            {
                if (scenario == null) continue;
                var status = new ScenarioStatus { Scenario = scenario };
                report.Scenarios.Add(status);
                if (scenario.Base) bases++;
                if (string.IsNullOrWhiteSpace(scenario.Name) || !NamePattern.IsMatch(scenario.Name))
                    status.Errors.Add("its name is letters, digits, '_' and '-' (winter_peak).");
                else if (!names.Add(scenario.Name))
                    status.Errors.Add("another scenario has this name.");
                if (string.IsNullOrWhiteSpace(scenario.Title)) status.Errors.Add("give it a title (what the interface shows).");
                string description = scenario.Description ?? "";
                if (description.IndexOf('\n') >= 0 || description.IndexOf('\r') >= 0) status.Errors.Add("its description is one line.");
                if (description.Length > ScenarioConfig.MaxDescription)
                    status.Errors.Add($"its description has {description.Length} characters (at most {ScenarioConfig.MaxDescription}).");
                CheckScenario(read, status, report.Levers);
            }
            if (bases > 1)
                report.General.Add($"{bases} scenarios are marked base: at most one (none = the model as built is the base).");
            return report;
        }

        /// <summary>
        /// Builds the model with each scenario record applied (as the runtime interface would run it) and returns why one does
        /// not build: <c>Scenario 'x': …</c>. Records the check refuses are left to it. Builds only; nothing runs.
        /// </summary>
        public static List<string> BuildProblems(SimulationConfig model, ExperimentReport report = null)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            report = report ?? Of(model);
            var problems = new List<string>();
            foreach (var status in report.Scenarios)
            {
                if (!status.Ok || string.IsNullOrWhiteSpace(status.Scenario?.Name)) continue;
                try
                {
                    var config = model.Clone();
                    new ExperimentSelection { Scenario = status.Scenario.Name }.Apply(config);
                    new SimuLean.Headless.HeadlessModelFactory(new SimClock(1), enableLogging: false).BuildModel(config);
                }
                catch (Exception e) { problems.Add($"Scenario '{status.Scenario.Name}': the model does not build with it: {e.Message}"); }
            }
            return problems;
        }

        /// <summary>
        /// The model's value of a factor path as a level is written: a number, an option, a text; for a data set
        /// (<c>data:T.from</c>) the table itself; for labelled members the count that carries the label. Null when the
        /// path has no value to show (a table, a source's file) or names nothing.
        /// </summary>
        public static string BaseOf(SimulationConfig model, string path) => new Study(model).CurrentLevel(path);

        // ── levers ───────────────────────────────────────────────────────────

        private static void CheckLever(SimulationConfig model, LeverStatus status)
        {
            var lever = status.Lever;
            string path = lever.Path;
            if (path.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                CheckDataLever(model, status);
                return;
            }
            if (lever.Load) status.Errors.Add("load is for a data table (data:Table: load=true).");

            (string scope, string owner, string key) parts;
            try { parts = Study.Split(path, model); }
            catch (ArgumentException e) { status.Errors.Add(e.Message); return; }
            if (!Study.TryScope(parts.scope, out ParameterScope scope))
            {
                status.Errors.Add($"unknown scope '{parts.scope}' ({Study.ScopeNames<ParameterScope>()}).");
                return;
            }
            status.Base = SafeBase(model, path);

            // labelled members: a count
            if (scope == ParameterScope.Team && parts.key.Contains("["))
            {
                status.Kind = LeverKind.Number;
                status.Integer = true;
                CheckNumber(model, status);
                return;
            }

            ParameterInfo info = null;
            bool text = false;
            try { text = ModelParameterCatalog.IsTextSetting(model, scope, parts.owner, parts.key); }
            catch (ArgumentException e) { status.Errors.Add(e.Message); return; }
            if (!text)
            {
                if (ModelParameterCatalog.InactiveSamplerKey(model, scope, parts.owner, parts.key) is string used)
                {
                    status.Errors.Add($"'{parts.key}' belongs to another distribution: '{parts.owner}' uses {used}, and a lever moves the keys of the distribution that the model has. " +
                                      "Give the model that type, or write the type and its keys in a scenario.");
                    return;
                }
                try { info = ConfigParameter.Of(model, scope, parts.owner, parts.key).Info; }
                catch (ArgumentException e) { status.Errors.Add(e.Message); return; }
            }
            else
            {
                // a text setting the catalog also offers as a number or a choice while its value is one
                try { info = ConfigParameter.Of(model, scope, parts.owner, parts.key).Info; } catch (ArgumentException) { }
            }

            if (info != null && info.IsNumber && (lever.HasRange || lever.Options.Count == 0))
            {
                status.Kind = LeverKind.Number;
                status.Integer = info.Kind == VariableKind.Integer;
                CheckNumber(model, status);
                if (Study.ClassFactor(path, out string id, out string of))
                {
                    if (NetworkCheck.Unused(model.Network, id, of) is string unused) status.Warnings.Add($"it changes nothing: {unused}.");
                    else if (NetworkCheck.PartlyUsed(model.Network, id, of) is string some) status.Warnings.Add(some + ".");
                }
                return;
            }
            if (info != null && info.Length > 1)
            {
                status.Errors.Add($"'{path}' holds {info.Length} numbers: a lever sets one value. Vary it in a study instead.");
                return;
            }
            status.Kind = LeverKind.Choice;
            if (lever.HasRange) { status.Errors.Add("a choice takes options (options=a|b), not min and max."); return; }
            IReadOnlyList<string> options = lever.Options;
            if (options.Count == 0)
            {
                if (info != null && info.Kind == VariableKind.Choice)
                {
                    options = info.Options;
                    if (ModelParameterCatalog.IsDistributionType(model, scope, parts.owner, parts.key))
                    {
                        // of a distribution's types, those whose numbers the model has: another would run with numbers nobody gave
                        const string Way = "To try one, write it with its numbers in a scenario.";
                        options = DistributionKeys.TypesHeld(model, scope, parts.owner, parts.key);
                        if (options.Count == 0) { status.Errors.Add($"the model has the numbers of no distribution to change '{status.Base}' for, and a lever moves the type alone. {Way}"); return; }
                        var left = info.Options.Except(options).ToList();
                        if (left.Count > 0)
                            status.Warnings.Add($"it offers {string.Join(", ", options)}; left out, because the model does not have their numbers: {string.Join(", ", left)}. {Way}");
                    }
                }
                else if (info != null && info.Kind == VariableKind.Binary) options = new[] { "false", "true" };
                else { status.Errors.Add($"a text setting needs its options (options=a|b; now '{status.Base}')."); return; }
            }
            status.Options = options;
            string problem = Levels(model, path, options);
            if (problem != null) status.Errors.Add(problem);
            else if (status.Base != null && !options.Contains(status.Base, info != null && info.Kind == VariableKind.Choice ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal))
                status.Warnings.Add($"the model's value '{status.Base}' is not one of its options ({string.Join(", ", options)}).");
        }

        private static void CheckNumber(SimulationConfig model, LeverStatus status)
        {
            var lever = status.Lever;
            if (!lever.HasRange) { status.Errors.Add($"a number needs min and max (now {status.Base ?? "?"})."); return; }
            if (lever.Options.Count > 0) { status.Errors.Add("a number takes min and max, not options."); return; }
            if (status.Integer)
            {
                if (lever.Min != Math.Floor(lever.Min) || lever.Max != Math.Floor(lever.Max))
                    status.Errors.Add($"'{lever.Path}' is a whole number: min and max are whole ({LeverRecord.Fmt(lever.Min)}, {LeverRecord.Fmt(lever.Max)}).");
                if (!double.IsNaN(lever.Step) && lever.Step != Math.Floor(lever.Step))
                    status.Errors.Add($"'{lever.Path}' is a whole number: its step is whole ({LeverRecord.Fmt(lever.Step)}).");
                if (lever.Min < 0) status.Errors.Add($"a count cannot be below 0 (min {LeverRecord.Fmt(lever.Min)}).");
            }
            if (!status.Ok) return;
            string problem = Levels(model, lever.Path, new[] { LeverRecord.Fmt(lever.Min), LeverRecord.Fmt(lever.Max) });
            if (problem != null) { status.Errors.Add(problem); return; }
            if (status.Base != null && double.TryParse(status.Base, NumberStyles.Float, CultureInfo.InvariantCulture, out double b)
                && (b < lever.Min || b > lever.Max))
                status.Warnings.Add($"the model's value {status.Base} is outside [{LeverRecord.Fmt(lever.Min)}, {LeverRecord.Fmt(lever.Max)}].");
        }

        private static void CheckDataLever(SimulationConfig model, LeverStatus status)
        {
            var lever = status.Lever;
            string rest = lever.Path.Substring("data:".Length).Trim();
            // the whole table (load / replace) when the rest names a table
            var whole = model.Tables.Find(t => t.Name == rest);
            if (whole != null)
            {
                status.Kind = LeverKind.Table;
                if (!lever.Load) status.Errors.Add($"a lever on table '{rest}' itself lets the user load it: add load=true (or vary data:{rest}.from).");
                if (lever.HasRange || lever.Options.Count > 0) status.Errors.Add("a table lever takes no range and no options.");
                return;
            }
            (string scope, string owner, string key) parts;
            try { parts = Study.Split(lever.Path, model); }
            catch (ArgumentException e) { status.Errors.Add(e.Message); return; }
            if (!model.Tables.Exists(t => t.Name == parts.owner))
            {
                status.Errors.Add($"no data table '{parts.owner}' in the model (tables: " +
                                  $"{(model.Tables.Count == 0 ? "none" : string.Join(", ", model.Tables.Select(t => t.Name)))}).");
                return;
            }
            if (lever.Load) status.Errors.Add($"load is for the table itself (data:{parts.owner}: load=true).");
            if (parts.key.Trim().ToLowerInvariant() != DataTableParameter.FromKey)
            {
                status.Errors.Add($"a data table's lever is data:{parts.owner}.from (bundled data sets) or data:{parts.owner} with load=true; " +
                                  "a file or a query per level is a study's (it reads a file or the project database at run time).");
                return;
            }
            status.Kind = LeverKind.DataSet;
            status.Base = parts.owner;
            if (lever.HasRange) { status.Errors.Add("a data set takes options (the tables), not min and max."); return; }
            if (lever.Options.Count == 0) { status.Errors.Add($"give its data sets: options={parts.owner}|{parts.owner}_Winter (tables of the model)."); return; }
            status.Options = lever.Options;
            foreach (string option in lever.Options)
            {
                string problem = DataSetProblem(model, parts.owner, option);
                if (problem != null) status.Errors.Add(problem);
            }
            if (!lever.Options.Contains(parts.owner))
                status.Warnings.Add($"its options leave out '{parts.owner}' itself (the data as built).");
        }

        /// <summary>Why table <paramref name="variant"/> cannot replace table <paramref name="table"/>'s rows (it is missing,
        /// not read, or lacks columns a reader of <paramref name="table"/> needs), or null.</summary>
        public static string DataSetProblem(SimulationConfig model, string table, string variant)
        {
            if (variant == table) return null;
            var v = model.Tables.Find(t => t.Name == variant);
            if (v == null)
                return $"data set '{variant}' is no data table of the model (tables: {string.Join(", ", model.Tables.Select(t => t.Name))}).";
            if (v.Columns == null) return $"data set '{variant}' has no rows read (its rows must be in the model).";
            var copy = model.Clone();
            var target = copy.Tables.Find(t => t.Name == table);
            if (target == null) return $"no data table '{table}' in the model.";
            target.Columns = v.Columns;
            var info = DataSourceReport.Describe(copy).Find(t => t.Name == table);
            var missing = info?.Readers.Where(r => r.Missing.Count > 0).ToList();
            if (missing == null || missing.Count == 0) return null;
            return $"data set '{variant}' lacks columns that readers of '{table}' need: " +
                   string.Join("; ", missing.Select(r => $"{r} needs {string.Join(", ", r.Missing)}")) + ".";
        }

        // ── scenarios ────────────────────────────────────────────────────────

        private static void CheckScenario(SimulationConfig model, ScenarioStatus status, List<LeverStatus> levers)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string text in status.Scenario.Values ?? new List<string>())
            {
                if (string.IsNullOrWhiteSpace(text)) continue;
                (string path, string value) v;
                try { v = ScenarioConfig.SplitValue(text); }
                catch (FormatException e) { status.Errors.Add(e.Message); continue; }
                if (!seen.Add(v.path)) { status.Errors.Add($"'{v.path}' is set twice."); continue; }
                status.Values.Add(new KeyValuePair<string, string>(v.path, v.value));
            }
            foreach (var kv in status.Values)
            {
                string path = kv.Key, value = kv.Value;
                var lever = levers.Find(l => l.Lever?.Path == path);
                if (path.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && model.Tables.Exists(t => "data:" + t.Name == path))
                {
                    status.Errors.Add($"'{path}': a scenario picks a data set (data:{path.Substring(5)}.from=<table>), it does not load a table.");
                    continue;
                }
                // a distribution's type and the keys of that type are read together; what the type does not use, not at all
                bool Idle(string p) => DistributionKeys.Idle(p, type => status.Values.Where(v => v.Key == type).Select(v => v.Value).FirstOrDefault());
                if (Idle(path))
                {
                    string type = DistributionKeys.TypePathOf(path);
                    status.Warnings.Add($"its distribution ({status.Values.First(v => v.Key == type).Value}) does not use {path}, so the value is not used.");
                    continue;
                }
                string problem = Levels(model, path, new[] { value }, status.Values.Where(v => v.Key != path && DistributionKeys.SameDistribution(v.Key, path) && !Idle(v.Key)));
                if (problem != null) { if (!status.Errors.Contains(problem)) status.Errors.Add(problem); continue; }
                if (path.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        var parts = Study.Split(path, model);
                        if (parts.key.Trim().ToLowerInvariant() == DataTableParameter.FromKey)
                        {
                            string data = DataSetProblem(model, parts.owner, value);
                            if (data != null) { status.Errors.Add(data); continue; }
                        }
                    }
                    catch (ArgumentException) { }
                }
                if (lever == null || !lever.Ok) continue;
                if (lever.Kind == LeverKind.Number && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)
                    && (d < lever.Lever.Min || d > lever.Lever.Max))
                    status.Errors.Add($"'{path}' = {value} is outside its lever's range [{LeverRecord.Fmt(lever.Lever.Min)}, {LeverRecord.Fmt(lever.Lever.Max)}].");
                else if ((lever.Kind == LeverKind.Choice || lever.Kind == LeverKind.DataSet) && lever.Options.Count > 0
                         && !lever.Options.Contains(value, StringComparer.OrdinalIgnoreCase))
                    status.Errors.Add($"'{path}' = {value} is not one of its lever's options ({string.Join(", ", lever.Options)}).");
            }
        }

        // ── shared ───────────────────────────────────────────────────────────

        // the levels read as a study factor reads them (the catalog's own errors: a structural key, did you mean…)
        private static string Levels(SimulationConfig model, string path, IEnumerable<string> levels, IEnumerable<KeyValuePair<string, string>> beside = null)
        {
            try
            {
                var study = Study.Reading(model).Factor(path, levels.ToArray());
                foreach (var kv in beside ?? new KeyValuePair<string, string>[0]) study.Factor(kv.Key, kv.Value);
                return study.Validate();
            }
            catch (Exception e) when (e is ArgumentException || e is FormatException || e is InvalidOperationException) { return e.Message; }
        }

        private static string SafeBase(SimulationConfig model, string path)
        {
            try { return Study.Reading(model).CurrentLevel(path); }
            catch (Exception e) when (e is ArgumentException || e is FormatException || e is InvalidOperationException) { return null; }
        }
    }
}
