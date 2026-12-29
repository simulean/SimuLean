using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Results;
using SimuLean.Results.Live;
using SimuLean.Serialization;

namespace SimuLean.Optimization
{
    /// <summary>How a scenario's KPI compares with the base's on common random numbers.</summary>
    public enum ComparisonVerdict
    {
        /// <summary>Nothing to judge: the base, too few pairs for an interval, or a clear difference in a KPI without a direction.</summary>
        None,
        Better,
        Worse,
        /// <summary>The interval of the difference includes 0.</summary>
        NoClearDifference,
    }

    /// <summary>One scenario's value of one KPI: its mean over the replications, the half-width of its interval, and — for a
    /// scenario other than the base — the paired difference with the base and its verdict.</summary>
    public sealed class ComparisonCell
    {
        public string Scenario { get; internal set; }
        public double Mean { get; internal set; } = double.NaN;
        public double HalfWidth { get; internal set; } = double.NaN;
        /// <summary>Runs with a value.</summary>
        public int N { get; internal set; }
        public double Difference { get; internal set; } = double.NaN;
        public double DifferenceHalfWidth { get; internal set; } = double.NaN;
        public int Pairs { get; internal set; }
        public KpiStatus Status { get; internal set; }
        public ComparisonVerdict Verdict { get; internal set; }
        /// <summary>The mean as shown (the display's format and unit), "±" its half-width.</summary>
        public string Text { get; internal set; } = "";
        /// <summary>The difference as shown ("+1.2 ± 0.4"); empty for the base.</summary>
        public string DifferenceText { get; internal set; } = "";
    }

    /// <summary>One KPI across the compared scenarios.</summary>
    public sealed class ComparisonRow
    {
        public string Metric { get; internal set; }
        public string Label { get; internal set; }
        public string Unit { get; internal set; }
        public List<ComparisonCell> Cells { get; } = new List<ComparisonCell>();
    }

    /// <summary>One compared scenario: its name, title and how its runs went.</summary>
    public sealed class ComparisonScenario
    {
        public string Name { get; internal set; }
        public string Title { get; internal set; }
        public bool IsBase { get; internal set; }
        public int Runs { get; internal set; }
        public int FailedRuns { get; internal set; }
        /// <summary>The first failed run's error (empty when none failed).</summary>
        public string FirstError { get; internal set; } = "";
    }

    /// <summary>
    /// The comparison of a model's scenarios: <see cref="StudyFor"/> builds the study (the chosen scenarios, the base
    /// first, every path any of them sets — a scenario that does not set one takes the model's value; the KPIs as metrics;
    /// common random numbers), and <see cref="Of"/> reads its result set into the table the Results workspace shows: per
    /// KPI, each scenario's mean ± half-width and, against the base, the paired difference ± half-width with its verdict.
    /// Reads results only; adds no statistic.
    /// </summary>
    public sealed class ScenarioComparison
    {
        /// <summary>The name of the model as built when no scenario is marked base.</summary>
        public const string AsBuilt = "as_built";
        /// <summary>The name of the live settings compared as a scenario of their own.</summary>
        public const string Current = "current";

        public string Base { get; private set; }
        public double Confidence { get; private set; }
        public int Replications { get; private set; }
        public List<ComparisonScenario> Scenarios { get; } = new List<ComparisonScenario>();
        public List<ComparisonRow> Rows { get; } = new List<ComparisonRow>();

        /// <summary>
        /// The study comparing <paramref name="scenarios"/> (record names; null = all, empty = none but the base) of <paramref name="model"/>, plus the
        /// live selection <paramref name="current"/> as the scenario <see cref="Current"/> when given. The base — the record
        /// marked base, else the model as built (<see cref="AsBuilt"/>) — comes first. Metrics: the KPI display records
        /// shown (a KPI of the model as <c>model.kpi:name</c>, else the path as written), else the model's KPIs. Only the
        /// metrics are recorded. Its size is checked before anything is enumerated (<see cref="Study.EnsureSize"/>).
        /// </summary>
        public static Study StudyFor(SimulationConfig model, IEnumerable<string> scenarios, int replications, int baseSeed,
                                     ExperimentSelection current = null)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            var records = model.Scenarios ?? new List<ScenarioConfig>();
            // the base is always compared: naming it (or the model as built) adds nothing
            var wanted = scenarios?.Where(n => !string.IsNullOrWhiteSpace(n) && n != AsBuilt).ToList();
            foreach (string n in wanted ?? new List<string>())
                if (!records.Exists(s => s?.Name == n))
                    throw new ArgumentException($"No scenario '{n}' in the model (scenarios: {string.Join(", ", records.Select(s => s?.Name))}).");
            var baseRecord = records.FirstOrDefault(s => s != null && s.Base);
            var chosen = new List<(string name, List<KeyValuePair<string, string>> values)>();
            chosen.Add(baseRecord != null ? (baseRecord.Name, ValuesOf(baseRecord)) : (AsBuilt, new List<KeyValuePair<string, string>>()));
            foreach (var r in records)
                if (r != null && r != baseRecord && (wanted == null || wanted.Contains(r.Name))) chosen.Add((r.Name, ValuesOf(r)));
            if (current != null) chosen.Add((Current, current.ValuesFor(model)));

            var paths = new List<string>();
            foreach (var (_, values) in chosen)
                foreach (var kv in values)
                    if (!paths.Contains(kv.Key)) paths.Add(kv.Key);
            var levels = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string p in paths)
                levels[p] = ExperimentCheck.BaseOf(model, p)
                            // (a key of another type of its distribution has none in the scenarios that keep the model's)
                            ?? (paths.Exists(t => t != p && DistributionKeys.SameDistribution(t, p) && DistributionKeys.TypePathOf(t) == null) ? Study.NotApplicable
                                : throw new ArgumentException($"'{p}': the model has no value of its own to compare with (set it in every scenario)."));

            var config = model;
            if (current != null && current.Tables.Count > 0)
            {
                // the loaded tables are the model's data in every scenario (a scenario's data set still replaces them)
                config = model.Clone();
                ExperimentSelection.ApplyTables(config, current.Tables);
            }
            var study = new Study(config)
            {
                Name = "Comparison", Replications = Math.Max(1, replications), BaseSeed = baseSeed,
                RecordStatistics = false, SeriesInterval = 0, RecordTimeline = false,
            };
            var rows = chosen.Select(x =>
            {
                SimulationConfig own = null;
                string Level(string p)
                {
                    string given = x.values.Find(kv => kv.Key == p).Value;
                    if (DistributionKeys.Idle(p, type => paths.Contains(type) ? x.values.Find(kv => kv.Key == type).Value ?? levels[type] : null)) return Study.NotApplicable;
                    if (given != null || x.values.Count == 0 || !OfARule(p, model)) return given ?? levels[p];
                    // the parameter of a rule or a planner: what it is worth with those of this scenario, as when it runs alone
                    if (own == null) ExperimentSelection.ApplyValues(own = config.Clone(), x.values);
                    return ExperimentCheck.BaseOf(own, p) ?? levels[p];
                }
                return (x.name, values: paths.Select(Level).ToArray());
            }).ToList();
            // each factor with every level its scenarios take (a data set's options are its levels)
            for (int i = 0; i < paths.Count; i++) study.Factor(paths[i], rows.Select(r => r.values[i]).Distinct(StringComparer.Ordinal).ToArray());
            foreach (var (name, values) in rows) study.Scenario(name, values);
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (name, path) in MetricsOf(model))
            {
                string id = MetricName(name);
                for (int k = 2; !used.Add(id); k++) id = MetricName(name) + "_" + k;   // two names alike (a.b, a_b)
                study.Metric(id, path);
            }
            study.EnsureSize();
            return study;
        }

        private static bool OfARule(string path, SimulationConfig model)
        {
            string key = Study.Split(path, model).key;
            return key.StartsWith(SimuLean.Rules.ChoiceRules.Key + ".", StringComparison.Ordinal) || key.StartsWith("plannerParameters.", StringComparison.Ordinal);
        }

        /// <summary>The study's metric name of a KPI display name (a metric name is an identifier: <c>sink.input</c> →
        /// <c>sink_input</c>).</summary>
        public static string MetricName(string display)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char ch in display ?? "") sb.Append(char.IsLetterOrDigit(ch) && ch < 128 ? ch : '_');
            if (sb.Length == 0 || char.IsDigit(sb[0])) sb.Insert(0, 'k');
            return sb.ToString();
        }

        /// <summary>The metrics a comparison reads, (KPI display name, path): the KPI display records shown (not <c>show=none</c>, not a
        /// helper whose name starts with '_'), else the model's KPIs. A model with neither fails.</summary>
        public static List<(string name, string path)> MetricsOf(SimulationConfig model)
        {
            var kpis = new HashSet<string>((model.Kpis ?? new List<string>())
                .Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => (k.Contains("=") ? k.Substring(0, k.IndexOf('=')) : k).Trim()), StringComparer.Ordinal);
            var list = new List<(string, string)>();
            foreach (var d in KpiDisplay.ParseAll(model.KpiDisplay) ?? new List<KpiDisplay>())
            {
                if (d.Show == KpiShow.None || d.Name.StartsWith("_", StringComparison.Ordinal)) continue;
                list.Add((d.Name, kpis.Contains(d.Name) ? "model.kpi:" + d.Name : d.Name));
            }
            if (list.Count == 0)
                foreach (string k in kpis) if (!k.StartsWith("_", StringComparison.Ordinal)) list.Add((k, "model.kpi:" + k));
            if (list.Count == 0)
                throw new ArgumentException("A comparison reads the model's KPIs: give the model KPIs or KPI display records (simulean_hud display=…).");
            return list;
        }

        /// <summary>
        /// The comparison table of <paramref name="set"/> (a result set of <see cref="StudyFor"/>'s study):
        /// <paramref name="baseScenario"/> is the reference of the paired differences; <paramref name="displays"/> label,
        /// format and judge each KPI (its <c>better</c>); <paramref name="titles"/> name the scenarios (by name).
        /// </summary>
        public static ScenarioComparison Of(ResultSet set, string baseScenario, IList<KpiDisplay> displays = null,
                                            IDictionary<string, string> titles = null)
        {
            if (set == null) throw new ArgumentNullException(nameof(set));
            double confidence = set.Confidence > 0 && set.Confidence < 1 ? set.Confidence : 0.95;
            var c = new ScenarioComparison { Base = baseScenario, Confidence = confidence };
            var names = set.Scenarios.Select(s => s.Name).ToList();
            foreach (var r in set.Runs) if (!names.Contains(r.Scenario)) names.Add(r.Scenario);
            if (baseScenario != null && names.Remove(baseScenario)) names.Insert(0, baseScenario);
            foreach (string n in names)
            {
                var runs = set.Runs.Where(r => r.Scenario == n).ToList();
                var failed = runs.Where(r => r.Error != null).ToList();
                c.Scenarios.Add(new ComparisonScenario
                {
                    Name = n, IsBase = n == baseScenario, Runs = runs.Count, FailedRuns = failed.Count, FirstError = failed.FirstOrDefault()?.Error ?? "",
                    Title = titles != null && titles.TryGetValue(n, out string t) && !string.IsNullOrWhiteSpace(t) ? t
                          : n == AsBuilt ? "Model as built" : n == Current ? "Current settings" : n,
                });
                c.Replications = Math.Max(c.Replications, runs.Count);
            }
            var reference = new Dictionary<int, ResultRun>();
            foreach (var r in set.Runs.Where(r => r.Scenario == baseScenario && r.Error == null)) reference[r.Seed] = r;

            foreach (string metric in set.MetricNames)
            {
                var d = displays?.FirstOrDefault(x => x.Name == metric || MetricName(x.Name) == metric);
                var row = new ComparisonRow { Metric = metric, Label = d?.Label ?? metric, Unit = d?.Unit ?? "" };
                foreach (string n in names)
                {
                    var runs = set.Runs.Where(r => r.Scenario == n && r.Error == null).ToList();
                    var interval = StudySpec.IntervalOf(runs.Select(r => r.Metrics.TryGetValue(metric, out double v) ? v : double.NaN), confidence);
                    var cell = new ComparisonCell
                    {
                        Scenario = n, Mean = Number(interval["mean"]), HalfWidth = Number(interval["halfWidth"]), N = (int)interval["n"],
                    };
                    cell.Status = d?.StatusOf(cell.Mean) ?? KpiStatus.None;
                    cell.Text = Show(cell.Mean, cell.HalfWidth, d, false);
                    if (n != baseScenario && baseScenario != null)
                    {
                        var paired = StudySpec.PairedOf(runs, reference, metric, confidence);
                        cell.Difference = Number(paired["diff"]);
                        cell.DifferenceHalfWidth = Number(paired["halfWidth"]);
                        cell.Pairs = (int)paired["n"];
                        cell.Verdict = VerdictOf(cell.Difference, cell.DifferenceHalfWidth, d?.Better ?? KpiBetter.None);
                        cell.DifferenceText = Show(cell.Difference, cell.DifferenceHalfWidth, d, true);
                    }
                    row.Cells.Add(cell);
                }
                c.Rows.Add(row);
            }
            return c;
        }

        /// <summary>No clear difference when the difference's interval includes 0; otherwise better / worse in the KPI's
        /// better direction, none when the KPI has no direction. None without an interval.</summary>
        public static ComparisonVerdict VerdictOf(double difference, double halfWidth, KpiBetter better)
        {
            if (double.IsNaN(difference) || double.IsNaN(halfWidth)) return ComparisonVerdict.None;
            if (Math.Abs(difference) <= halfWidth) return ComparisonVerdict.NoClearDifference;
            if (better == KpiBetter.None) return ComparisonVerdict.None;
            bool up = difference > 0;
            return up == (better == KpiBetter.Higher) ? ComparisonVerdict.Better : ComparisonVerdict.Worse;
        }

        private static List<KeyValuePair<string, string>> ValuesOf(ScenarioConfig s)
        {
            var list = new List<KeyValuePair<string, string>>();
            foreach (string text in s.Values ?? new List<string>())
            {
                if (string.IsNullOrWhiteSpace(text)) continue;
                var (path, value) = ScenarioConfig.SplitValue(text);
                list.RemoveAll(kv => kv.Key == path);
                list.Add(new KeyValuePair<string, string>(path, value));
            }
            return list;
        }

        private static double Number(object o) => o == null ? double.NaN : Convert.ToDouble(o, CultureInfo.InvariantCulture);

        // a value as the display formats it (percent formats show ×100), "± half-width" when there is one
        private static string Show(double value, double halfWidth, KpiDisplay d, bool signed)
        {
            if (double.IsNaN(value)) return "–";
            string format = d?.Format ?? "";
            string text = KpiDisplay.FormatNumber(value, format);
            if (signed && value > 0) text = "+" + text;
            if (!double.IsNaN(halfWidth)) text += " ± " + KpiDisplay.FormatNumber(halfWidth, format);
            string unit = d?.Unit ?? "";
            return unit.Length == 0 ? text : text + " " + unit;
        }
    }
}
